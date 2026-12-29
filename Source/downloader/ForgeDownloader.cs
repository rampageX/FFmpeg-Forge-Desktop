using System;

[assembly: System.Reflection.AssemblyTitle("FFmpeg Forge Downloader")]
[assembly: System.Reflection.AssemblyDescription("Download a video (YouTube and other sites) with FFmpeg Forge, without the main window")]
[assembly: System.Reflection.AssemblyProduct("FFmpeg Forge")]
[assembly: System.Reflection.AssemblyCompany("FFmpeg Forge contributors")]
[assembly: System.Reflection.AssemblyCopyright("Copyright © 2026 FFmpeg Forge contributors. Licensed under the GNU GPL v3.")]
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

namespace FFmpegForgeDownloader
{
    /// 4.2: ForgeDownloader.exe - "Download a video" of FFmpeg Forge as its own program. It must stay next to
    /// FFmpegForge.exe: it uses its window, its settings, bin\ffmpeg.exe, bin\forge-engine.exe and Tools\yt-dlp.
    /// ForgeDownloader.exe [link]
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            try { return Start(args); }
            catch (System.IO.FileNotFoundException)
            {
                System.Windows.Forms.MessageBox.Show("FFmpegForge.exe was not found.\n\nForgeDownloader.exe must stay in the FFmpeg Forge folder, next to FFmpegForge.exe.",
                    "FFmpeg Forge Downloader", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                return 1;
            }
        }

        // separate method: FFmpegForge.exe is loaded only when this runs, so a missing file is caught above
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Start(string[] args)
        {
            using (var ico = typeof(Program).Assembly.GetManifestResourceStream("downloader.ico"))
                return FFmpegForge.DownloaderApp.Run(args, ico);
        }
    }
}
