//! The tool's command line. FFmpeg Forge builds Windows command lines (the quoting of CommandLineToArgvW and of the
//! Microsoft C runtime). On Windows the line is handed to the tool unchanged (raw_arg), exactly as before; on Linux and
//! macOS it is split with the same rules.

use std::process::Command;

#[cfg(windows)]
pub fn set_args(cmd: &mut Command, line: &str) {
    use std::os::windows::process::CommandExt;
    if !line.trim().is_empty() {
        cmd.raw_arg(line);
    }
}

#[cfg(not(windows))]
pub fn set_args(cmd: &mut Command, line: &str) {
    cmd.args(split(line));
}

/// Splits a Windows command line into arguments:
///   spaces and tabs separate arguments outside double quotes;
///   2n backslashes + quote -> n backslashes and the quote opens / closes quoting;
///   2n+1 backslashes + quote -> n backslashes and a literal quote;
///   backslashes not followed by a quote are literal;
///   "" inside quotes -> a literal quote.
pub fn split(line: &str) -> Vec<String> {
    let c: Vec<char> = line.chars().collect();
    let mut out = Vec::new();
    let mut i = 0;
    loop {
        while i < c.len() && (c[i] == ' ' || c[i] == '\t') {
            i += 1;
        }
        if i >= c.len() {
            break;
        }
        let mut arg = String::new();
        let mut quoted = false;
        while i < c.len() {
            let ch = c[i];
            if ch == '\\' {
                let mut n = 0;
                while i < c.len() && c[i] == '\\' {
                    n += 1;
                    i += 1;
                }
                if i < c.len() && c[i] == '"' {
                    for _ in 0..n / 2 {
                        arg.push('\\');
                    }
                    if n % 2 == 1 {
                        arg.push('"');
                        i += 1;
                    }
                } else {
                    for _ in 0..n {
                        arg.push('\\');
                    }
                }
                continue;
            }
            if ch == '"' {
                if quoted && i + 1 < c.len() && c[i + 1] == '"' {
                    arg.push('"');
                    i += 2;
                    continue;
                }
                quoted = !quoted;
                i += 1;
                continue;
            }
            if !quoted && (ch == ' ' || ch == '\t') {
                break;
            }
            arg.push(ch);
            i += 1;
        }
        out.push(arg);
    }
    out
}

#[cfg(test)]
mod tests {
    use super::split;

    #[test]
    fn rules() {
        assert_eq!(split(r#"-i "C:\My Videos\a.mp4" -vf "scale=1920:1080,format=yuv420p" out.mkv"#),
                   vec!["-i", r"C:\My Videos\a.mp4", "-vf", "scale=1920:1080,format=yuv420p", "out.mkv"]);
        assert_eq!(split(r#"a\\\"b "c d\\" e"#), vec![r#"a\"b"#, r"c d\", "e"]);
        assert_eq!(split(r#"--progress-template "download:FFPROG %(progress._percent_str)s""#),
                   vec!["--progress-template", "download:FFPROG %(progress._percent_str)s"]);
        assert_eq!(split(r#""a""b" x"#), vec![r#"a"b"#, "x"]);
        assert_eq!(split("  "), Vec::<String>::new());
        assert_eq!(split(r"C:\path\ x"), vec![r"C:\path\", "x"]);
    }
}
