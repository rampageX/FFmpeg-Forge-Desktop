using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace FFmpegForge
{
    /// 4.2: bridge to forge-engine, the process engine written in Rust (Source\engine, bin\forge-engine.exe).
    /// Every FFmpeg run of the conversions, and the yt-dlp / FFmpeg runs of Download a video, go through it: the engine
    /// starts the tool, reads its progress, and stops the tool and every process it started on cancel or when FFmpeg Forge
    /// closes. If the engine is missing or cannot start, the built-in C# runner is used, as in earlier versions.
    /// FORGE_ENGINE=csharp forces the C# runner.
    public static class RustEngine
    {
        static bool failed;
        static string version;

        public static string Exe
        {
            get
            {
                foreach (var dir in new[] { Path.Combine(AppPaths.AppDir, "bin"), AppPaths.AppDir })
                {
                    string p = Path.Combine(dir, AppPaths.ExeName("forge-engine"));
                    if (File.Exists(p)) return p;
                }
                return null;
            }
        }

        public static bool Available
        {
            get
            {
                if (failed) return false;
                if (string.Equals(Environment.GetEnvironmentVariable("FORGE_ENGINE"), "csharp", StringComparison.OrdinalIgnoreCase)) return false;
                return Exe != null;
            }
        }

        /// "forge-engine 4.2.0 (Rust, windows x86_64)", or null
        public static string Version()
        {
            if (version != null) return version.Length > 0 ? version : null;
            version = "";
            if (Exe == null) return null;
            try
            {
                var psi = new ProcessStartInfo(Exe, "version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    string v = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(5000);
                    if (v.StartsWith("forge-engine")) version = v;
                }
            }
            catch { }
            return version.Length > 0 ? version : null;
        }

        public static string Describe()
        {
            bool forced = string.Equals(Environment.GetEnvironmentVariable("FORGE_ENGINE"), "csharp", StringComparison.OrdinalIgnoreCase);
            string v = Available ? Version() : null;
            if (v != null) return v;
            return "C# runner" + (forced ? " (FORGE_ENGINE=csharp)" : Exe == null ? " (forge-engine not found)" : " (forge-engine could not start)");
        }

        /// Runs a tool through the engine. Returns false when the engine could not be used: the caller then runs the
        /// tool itself. onMessage gets (kind, text): P progress, S statistics, O stdout line, L stderr line.
        public static bool TryRun(string exe, string args, double expected, bool raw, Dictionary<string, string> env,
                                  Action<char, string> onMessage, Func<bool> cancelled, Action<Process> started, out int exitCode, out bool wasCancelled)
        {
            exitCode = -1; wasCancelled = false;
            if (!Available) return false;
            string argFile = null;
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "FFmpegForge", "engine");
                Directory.CreateDirectory(dir);
                argFile = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".args");
                File.WriteAllText(argFile, args ?? "", new UTF8Encoding(false));
                var psi = new ProcessStartInfo(Exe, "run --exe " + Installers.QuoteArg(exe) + " --args-file " + Installers.QuoteArg(argFile) +
                                                    (expected > 0 ? " --expected " + expected.ToString("R", CultureInfo.InvariantCulture) : "") + (raw ? " --raw" : ""))
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                if (env != null) foreach (var kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value;
                Process p;
                try { p = Process.Start(psi); }
                catch (Win32Exception) { failed = true; return false; }        // blocked or not made for this processor: C# runner
                using (p)
                {
                    if (started != null) started(p);
                    var stdin = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };
                    string startError = null; int code = int.MinValue; bool canc = false, any = false;
                    var done = new ManualResetEvent(false);
                    var reader = new Thread(() =>
                    {
                        try
                        {
                            string line;
                            while ((line = p.StandardOutput.ReadLine()) != null)
                            {
                                if (line.Length == 0) continue;
                                char k = line[0];
                                string text = line.Length > 2 ? line.Substring(2) : "";
                                switch (k)
                                {
                                    case 'X': int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out code); break;
                                    case 'C': canc = true; break;
                                    case 'E': startError = text; break;
                                    default: any = true; try { onMessage(k, text); } catch { } break;
                                }
                            }
                        }
                        catch { }
                        done.Set();
                    }) { IsBackground = true };
                    reader.Start();
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginErrorReadLine();
                    bool sent = false;
                    while (!p.WaitForExit(200))
                    {
                        if (!sent && cancelled())
                        {
                            sent = true;
                            try { stdin.WriteLine("cancel"); } catch { }
                            if (!p.WaitForExit(5000)) try { p.Kill(); } catch { }
                            break;
                        }
                    }
                    p.WaitForExit();
                    done.WaitOne(5000);
                    try { stdin.Close(); } catch { }
                    if (sent || canc) { wasCancelled = true; exitCode = -1; return true; }
                    if (startError != null && !any)
                    {
                        // the tool itself could not be started: report it like the C# runner would (exception)
                        throw new Win32Exception(startError);
                    }
                    if (code == int.MinValue)
                    {
                        if (!any) { failed = true; return false; }          // the engine stopped before the tool: C# runner
                        exitCode = -1;
                        onMessage('L', "forge-engine stopped unexpectedly (exit code " + p.ExitCode + ").");
                        return true;
                    }
                    exitCode = code;
                    return true;
                }
            }
            finally { try { if (argFile != null) File.Delete(argFile); } catch { } }
        }
    }
}
