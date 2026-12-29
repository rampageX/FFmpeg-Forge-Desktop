using System;
using System.Linq;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("FFmpeg Forge")]
[assembly: System.Reflection.AssemblyDescription("Universal Video / Audio / Image converter powered by FFmpeg")]
[assembly: System.Reflection.AssemblyProduct("FFmpeg Forge")]
[assembly: System.Reflection.AssemblyCompany("FFmpeg Forge contributors")]
[assembly: System.Reflection.AssemblyCopyright("Copyright \u00A9 2026 FFmpeg Forge contributors. Licensed under the GNU GPL v3.")]
[assembly: System.Reflection.AssemblyConfiguration("Release")]
[assembly: System.Runtime.InteropServices.ComVisible(false)]
[assembly: System.Resources.NeutralResourcesLanguage("en")]
#if FORGE_LEGACY
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.0", FrameworkDisplayName = ".NET Framework 4")]
#else
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.5", FrameworkDisplayName = ".NET Framework 4.5")]
#endif
[assembly: System.Reflection.AssemblyVersion("2027.0.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("2027.0.1.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("2027.01")]

namespace FFmpegForge
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // 4.1 Forge CLI: FFmpegForge.exe --cli <command> … (forge.cmd), no window
#if FORGE_LEGACY
            LegacyOs.Init();     // legacy edition: Windows XP SP3 to 10, the FFmpeg build of this Windows
#endif
            if (args.Length >= 1 && args[0] == "--cli") { Environment.ExitCode = ForgeCli.Execute(args.Skip(1).ToArray()); return; }
            // 4.2 Download a video on its own (also ForgeDownloader.exe): FFmpegForge.exe --download [link]
            // FFmpeg Forge Photoshop: ForgePhotoshop.exe is this same program; --photoshop is the engine of the plug-in, without argument it is the setup
            if (PsSetup.Mine(args)) { PsSetup.Main_(args); return; }
            if (args.Length >= 1 && args[0] == "--download") { Environment.ExitCode = DownloaderApp.Run(args.Skip(1).ToArray(), null); return; }
#if !FORGE_LEGACY
            // the code used at the start is compiled in advance on another core (profile written by the previous starts)
            try { string pr = System.IO.Path.Combine(AppPaths.DataDir, "startup"); System.IO.Directory.CreateDirectory(pr); System.Runtime.ProfileOptimization.SetProfileRoot(pr); System.Runtime.ProfileOptimization.StartProfile(args.Length > 0 && args[0].StartsWith("--") ? args[0].Trim('-') + ".prof" : "main.prof"); } catch { }
#endif
            // never close silently: any unexpected error is shown and written to FFmpegForge-error.log
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Report(e.Exception, false);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Report(e.ExceptionObject as Exception, true);
            try
            {
                // DPI awareness is declared in the application manifest (app.manifest), as Microsoft recommends
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                // started from inside an archive (WinRAR / 7-Zip / Windows "compressed folder"): only the .exe was unpacked
                string low = dir.ToLowerInvariant();
                if (low.Contains("\\rar$ex") || low.Contains("\\7zo") || low.Contains("\\temp1_") || low.Contains(".zip\\") || low.Contains(".rar\\"))
                    MessageBox.Show("FFmpeg Forge is running from inside the archive, so its files (FFmpeg in bin\\, settings…) are not available.\n\n" +
                                    "Extract the whole archive first (right-click → Extract here), then start FFmpegForge.exe from the extracted folder.",
                                    AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                // Explorer right-click menu: FFmpegForge.exe --quick <preset> <file…>  (small progress window, no main window)
                if (args.Length >= 3 && args[0] == "--quick") { QuickConvert.Run(args[1], args.Skip(2).ToArray()); return; }
                // 4.1 Explorer menu "Audio Demucs": FFmpegForge.exe --demucs 71|716 <file…>  (small window, no main window)
                // 4.2 Forge Player on its own: FFmpegForge.exe --play [files…]
                if (args.Length >= 1 && args[0] == "--play") { Application.Run(new PlayerForm(args.Skip(1))); return; }
                // 5.0 Forge Studio on its own: FFmpegForge.exe --studio [project or media…], or a double-clicked .forgeproject
                if (args.Length >= 1 && (args[0] == "--studio" || args[0].EndsWith(".forgeproject", StringComparison.OrdinalIgnoreCase)))
                {
                    AiRun.Init(); System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { GpuEngine.Apply(); } catch { } }); RenderQueue.Load(); var media = args.Where(a => a != "--studio").ToArray(); var st = new ForgeStudioForm(null); if (media.Length > 0) st.Shown += (s, e) => st.Import(media, true); Application.Run(st); RenderManagerForm.WaitAll(); return;
                }
                if (args.Length >= 1 && args[0] == "--stems") { StemForm.Run(args.Length > 1 ? args[1] : null); return; }      // 2027.0
                if (args.Length >= 3 && args[0] == "--demucs") { DemucsQuickForm.Run(args[1], args.Skip(2).ToArray()); return; }
                if (args.Length >= 1 && (args[0] == "--register-shell" || args[0] == "--unregister-shell"))
                {
                    // Explorer starts one copy per selected file: only the first one removes the menu and answers
                    bool firstCopy;
                    using (var once = new System.Threading.Mutex(true, @"Local\FFmpegForge.ShellMenu", out firstCopy))
                    {
                        if (!firstCopy) return;
                        if (args[0] == "--unregister-shell" && args.Contains("--from-menu") && !QuickConvert.IsRegistered) return;   // already removed
                        try
                        {
                            if (args[0] == "--register-shell") QuickConvert.Register(); else QuickConvert.Unregister();
                            MessageBox.Show(args[0] == "--register-shell"
                                ? "\"" + QuickConvert.MenuTitle + "\" was added to the Windows Explorer right-click menu."
                                : "\"" + QuickConvert.MenuTitle + "\" was removed from the Windows Explorer right-click menu.\n\n" +
                                  "To add it again, open " + AppInfo.Name + " and tick \"Explorer right-click menu\" on the OUTPUT page.",
                                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        catch (Exception ex) { MessageBox.Show(ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                    }
                    return;
                }
                var f = new MainForm();
#if FORGE_LEGACY
                f.Shown += (s, e) => LegacyOs.Notice(AppPaths.DataDir);
#endif
                // 4.1 Explorer menu: FFmpegForge.exe --autopilot <video>
                if (args.Length >= 2 && args[0] == "--autopilot") { var ap = args.Skip(1).ToArray(); f.Shown += (s, e) => f.AddForAutoPilot(ap); }
                else if (args.Length > 0) f.Shown += (s, e) => f.AddFromCommandLine(args);
                Application.Run(f);
            }
            catch (Exception ex) { Report(ex, true); }
        }

        static void Report(Exception ex, bool fatal)
        {
            string text = AppInfo.NameAndVersion + " — " + (fatal ? "fatal error" : "error") + " — " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" +
                          "Folder: " + AppDomain.CurrentDomain.BaseDirectory + "\r\n" +
                          "Windows: " + Environment.OSVersion + "  .NET: " + Environment.Version + "\r\n\r\n" + (ex != null ? ex.ToString() : "(unknown)") + "\r\n\r\n";
            string log = null;
            foreach (var d in new[] { AppDomain.CurrentDomain.BaseDirectory, System.IO.Path.GetTempPath() })
            {
                try { log = System.IO.Path.Combine(d, "FFmpegForge-error.log"); System.IO.File.AppendAllText(log, text); break; }
                catch { log = null; }
            }
            try
            {
                MessageBox.Show((ex != null ? ex.GetType().Name + ": " + ex.Message : "Unknown error") +
                                (log != null ? "\n\nDetails were saved in:\n" + log : ""),
                                AppInfo.Name + " — error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }
}
