//! forge-engine - the process engine of FFmpeg Forge 4.2, written in Rust.
//!
//! FFmpegForge.exe (the interface) asks this program to run FFmpeg and the other command-line tools (ffprobe,
//! yt-dlp...). The engine starts the tool, reads its output, turns FFmpeg's progress into a fraction, keeps the
//! error lines, and stops the tool - and every process the tool started - on cancel or when FFmpeg Forge closes.
//!
//! Usage:
//!   forge-engine version
//!   forge-engine run  --exe <tool> --args-file <file> [--expected <seconds>] [--raw]
//!   forge-engine sha256 <file>
//!   forge-engine split <file>            (test helper: prints the arguments read from a command-line file)
//!
//! `run` reads the tool's command line (UTF-8, one line, Windows quoting) from --args-file, so that any length and
//! any character reach the tool exactly as FFmpeg Forge wrote them.
//!
//! Output protocol (stdout, UTF-8, one message per line):
//!   P <fraction>   progress 0..1            (FFmpeg -progress out_time / progress=end, or "time=" on stderr)
//!   S <line>       an FFmpeg statistics line such as "fps=59.94"
//!   O <line>       a stdout line of the tool (--raw mode)
//!   L <line>       a stderr line of the tool
//!   X <code>       the tool exited with this code (last message)
//!   C              cancelled (last message)
//!   E <message>    the tool could not be started (last message)
//! Input (stdin): a line "cancel", or the end of the input (FFmpeg Forge closed), stops the tool.

mod cmdline;
mod sha256;
mod sys;

use std::io::{self, BufRead, Read, Write};
use std::process::{Command, Stdio};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::Duration;

pub const VERSION: &str = env!("CARGO_PKG_VERSION");

/// One output channel shared by the reader threads; every message is flushed at once.
#[derive(Clone)]
struct Out(Arc<Mutex<io::Stdout>>);

impl Out {
    fn send(&self, kind: &str, text: &str) {
        // a message is one line: line breaks inside a text are replaced by spaces
        let clean: String = text.chars().map(|c| if c == '\n' || c == '\r' { ' ' } else { c }).collect();
        let mut o = self.0.lock().unwrap_or_else(|e| e.into_inner());
        let _ = if clean.is_empty() { writeln!(o, "{}", kind) } else { writeln!(o, "{} {}", kind, clean) };
        let _ = o.flush();
    }
}

/// Reads a stream and calls `f` for every line. Lines end with \n, \r or \r\n (FFmpeg rewrites its status line with \r).
fn read_lines<R: Read, F: FnMut(&str)>(mut r: R, mut f: F) {
    let mut buf = [0u8; 8192];
    let mut line: Vec<u8> = Vec::with_capacity(256);
    let mut last_cr = false;
    loop {
        let n = match r.read(&mut buf) {
            Ok(0) => break,
            Ok(n) => n,
            Err(ref e) if e.kind() == io::ErrorKind::Interrupted => continue,
            Err(_) => break,
        };
        for &b in &buf[..n] {
            if b == b'\n' && last_cr {
                last_cr = false;
                continue;
            }
            last_cr = b == b'\r';
            if b == b'\n' || b == b'\r' {
                f(&String::from_utf8_lossy(&line));
                line.clear();
            } else {
                line.push(b);
            }
        }
    }
    if !line.is_empty() {
        f(&String::from_utf8_lossy(&line));
    }
}

/// "time=00:01:02.50" anywhere in a line -> seconds
fn parse_time(l: &str) -> Option<f64> {
    let i = l.find("time=")?;
    let s = l[i + 5..].trim_start();
    let end = s.find(|c: char| !(c.is_ascii_digit() || c == ':' || c == '.')).unwrap_or(s.len());
    let parts: Vec<&str> = s[..end].split(':').collect();
    if parts.len() != 3 || parts[0].is_empty() || parts[1].is_empty() || parts[2].is_empty() {
        return None;
    }
    let h: f64 = parts[0].parse().ok()?;
    let m: f64 = parts[1].parse().ok()?;
    let sec: f64 = parts[2].parse().ok()?;
    if !parts[0].bytes().all(|b| b.is_ascii_digit()) || !parts[1].bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    Some(h * 3600.0 + m * 60.0 + sec)
}

fn fraction(x: f64) -> String {
    format!("{:.6}", x.clamp(0.0, 1.0))
}

struct RunOpts {
    exe: String,
    args_line: String,
    expected: f64,
    raw: bool,
}

fn parse_run(args: &[String]) -> Result<RunOpts, String> {
    let mut exe = None;
    let mut file = None;
    let mut expected: f64 = 0.0;
    let mut raw = false;
    let mut i = 0;
    while i < args.len() {
        match args[i].as_str() {
            "--exe" if i + 1 < args.len() => { exe = Some(args[i + 1].clone()); i += 1; }
            "--args-file" if i + 1 < args.len() => { file = Some(args[i + 1].clone()); i += 1; }
            "--expected" if i + 1 < args.len() => { expected = args[i + 1].parse().unwrap_or(0.0); i += 1; }
            "--raw" => raw = true,
            other => return Err(format!("unknown option {}", other)),
        }
        i += 1;
    }
    let exe = exe.ok_or("--exe is missing")?;
    let file = file.ok_or("--args-file is missing")?;
    let bytes = std::fs::read(&file).map_err(|e| format!("cannot read {}: {}", file, e))?;
    let mut args_line = String::from_utf8_lossy(&bytes).into_owned();
    if args_line.starts_with('\u{feff}') {
        args_line.remove(0);
    }
    let args_line = args_line.trim_end_matches(['\r', '\n']).to_string();
    Ok(RunOpts { exe, args_line, expected: if expected.is_finite() && expected > 0.0 { expected } else { 0.0 }, raw })
}

fn run(o: RunOpts) -> i32 {
    let out = Out(Arc::new(Mutex::new(io::stdout())));
    let job = sys::Job::new();               // every process started by the tool is stopped with it

    let mut cmd = Command::new(&o.exe);
    cmd.stdin(Stdio::null()).stdout(Stdio::piped()).stderr(Stdio::piped());
    cmdline::set_args(&mut cmd, &o.args_line);
    let mut child = match cmd.spawn() {
        Ok(c) => c,
        Err(e) => {
            out.send("E", &format!("{}: {}", o.exe, e));
            return 2;
        }
    };
    if let Some(j) = &job {
        j.assign(&child);
    }

    // stdout: FFmpeg's -progress key=value lines (or raw lines)
    let so = child.stdout.take().unwrap();
    let out1 = out.clone();
    let (expected, raw) = (o.expected, o.raw);
    let t_out = thread::spawn(move || {
        read_lines(so, |l| {
            if raw {
                out1.send("O", l);
                return;
            }
            if l.starts_with("fps=") {
                out1.send("S", l);
            }
            if expected > 0.0 && (l.starts_with("out_time_us=") || l.starts_with("out_time_ms=")) {
                // FFmpeg writes microseconds in both keys
                if let Ok(us) = l[12..].trim().parse::<i64>() {
                    if us > 0 {
                        out1.send("P", &fraction(us as f64 / 1e6 / expected));
                    }
                }
            } else if l == "progress=end" {
                out1.send("P", "1");
            }
        })
    });

    // stderr: messages and errors, or "time=" progress of tools that print FFmpeg-style statistics
    let se = child.stderr.take().unwrap();
    let out2 = out.clone();
    let t_err = thread::spawn(move || {
        read_lines(se, |l| {
            if raw {
                out2.send("L", l);
                return;
            }
            if l.trim().is_empty() {
                return;
            }
            if expected > 0.0 {
                if let Some(t) = parse_time(l) {
                    out2.send("P", &fraction(t / expected));
                    return;
                }
            }
            out2.send("L", l);
        })
    });

    // stdin: "cancel", or the end of the input when FFmpeg Forge closes
    let stop = Arc::new(AtomicBool::new(false));
    let stop2 = stop.clone();
    thread::spawn(move || {
        let stdin = io::stdin();
        let mut lines = stdin.lock().lines();
        loop {
            match lines.next() {
                Some(Ok(l)) if l.trim().eq_ignore_ascii_case("cancel") => break,
                Some(Ok(_)) => continue,
                _ => break,
            }
        }
        stop2.store(true, Ordering::SeqCst);
    });

    let status = loop {
        match child.try_wait() {
            Ok(Some(s)) => break Some(s),
            Ok(None) => {}
            Err(_) => break None,
        }
        if stop.load(Ordering::SeqCst) {
            let _ = child.kill();
            let _ = child.wait();
            if let Some(j) = &job {
                j.terminate();
            }
            let _ = t_out.join();
            let _ = t_err.join();
            out.send("C", "");
            return 1;
        }
        thread::sleep(Duration::from_millis(50));
    };
    let _ = t_out.join();
    let _ = t_err.join();
    let code = status.and_then(|s| sys::exit_code(&s)).unwrap_or(-1);
    out.send("X", &code.to_string());
    0
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let code = match args.get(1).map(|s| s.as_str()) {
        Some("version") | Some("--version") => {
            println!("forge-engine {} (Rust, {} {})", VERSION, std::env::consts::OS, std::env::consts::ARCH);
            0
        }
        Some("run") => match parse_run(&args[2..]) {
            Ok(o) => run(o),
            Err(e) => {
                println!("E {}", e);
                2
            }
        },
        Some("sha256") if args.len() == 3 => match sha256::file(&args[2]) {
            Ok(h) => {
                println!("{}", h);
                0
            }
            Err(e) => {
                eprintln!("{}", e);
                1
            }
        },
        Some("split") if args.len() == 3 => {
            let s = std::fs::read_to_string(&args[2]).unwrap_or_default();
            for a in cmdline::split(s.trim_end_matches(['\r', '\n'])) {
                println!("[{}]", a);
            }
            0
        }
        _ => {
            eprintln!("forge-engine {} - process engine of FFmpeg Forge.\nusage: forge-engine version | run --exe <tool> --args-file <file> [--expected <s>] [--raw] | sha256 <file>", VERSION);
            2
        }
    };
    std::process::exit(code);
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn time_parse() {
        assert_eq!(parse_time("frame= 10 fps=0.0 q=-0.0 size= 1kB time=00:01:02.50 bitrate"), Some(62.5));
        assert_eq!(parse_time("time= 01:00:00.00"), Some(3600.0));
        assert_eq!(parse_time("time=N/A"), None);
        assert_eq!(parse_time("no time here"), None);
    }

    #[test]
    fn lines_cr_lf() {
        let mut v = Vec::new();
        read_lines(&b"a\r\nb\rc\nd"[..], |l| v.push(l.to_string()));
        assert_eq!(v, vec!["a", "b", "c", "d"]);
    }
}
