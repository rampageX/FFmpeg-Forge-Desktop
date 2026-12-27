using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2: "Download a video" on its own, without the main window: ForgeDownloader.exe (next to FFmpegForge.exe), or
    /// FFmpegForge.exe --download [link]. Same window, same settings, same yt-dlp / Deno in Tools\yt-dlp as the option
    /// of the Tools menu, which is unchanged.
    public static class DownloaderApp
    {
        public static int Run(string[] args, Stream icon)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Report(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Report(e.ExceptionObject as Exception);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (icon != null) AppIcon.Use(icon);
#if FORGE_LEGACY
            LegacyOs.Init();
            if (LegacyOs.Current != LegacyOs.Level.Modern)
            {
                MessageBox.Show("Download a video needs Windows 10 or 11: yt-dlp and Deno do not run on " + LegacyOs.Name + ".",
                                "FFmpeg Forge Downloader", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
#endif
            if (!QuickConvert.InitFFmpeg())
            {
                MessageBox.Show("FFmpeg was not found.\n\nKeep ForgeDownloader.exe in the FFmpeg Forge folder, next to FFmpegForge.exe and the bin folder.",
                                "FFmpeg Forge Downloader", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
            try { FormatCatalog.Load(); } catch { }        // greys out the codecs this FFmpeg does not have
            string url = (args ?? new string[0]).FirstOrDefault(a => YtDlp.LooksLikeUrl(a));
            var f = new DownloadForm(url, null, null);
            f.Text = "FFmpeg Forge Downloader - YouTube and other sites";
            f.StartPosition = FormStartPosition.CenterScreen;
            Application.Run(f);
            return 0;
        }

        static void Report(Exception ex)
        {
            string text = AppInfo.NameAndVersion + " Downloader - error - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + (ex != null ? ex.ToString() : "(unknown)") + "\r\n\r\n";
            string log = null;
            foreach (var d in new[] { AppDomain.CurrentDomain.BaseDirectory, Path.GetTempPath() })
            {
                try { log = Path.Combine(d, "FFmpegForge-error.log"); File.AppendAllText(log, text); break; }
                catch { log = null; }
            }
            try { MessageBox.Show((ex != null ? ex.GetType().Name + ": " + ex.Message : "Unknown error") + (log != null ? "\n\nDetails were saved in:\n" + log : ""), "FFmpeg Forge Downloader - error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            catch { }
        }
    }
}
