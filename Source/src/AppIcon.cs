using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.2: the program logo on every window and on the taskbar. The icon (src\app.ico, also the icon of
    /// FFmpegForge.exe) is embedded in the program with classic bitmap frames from 16 to 128 pixels plus a 256-pixel
    /// frame, and both the small (title bar) and the large (taskbar, Alt+Tab) icons are given to Windows at the size
    /// it uses for the current display scaling.
    public static class AppIcon
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        const int WM_SETICON = 0x80, SM_CXICON = 11, SM_CXSMICON = 49;
        static Icon big, small;

        static byte[] custom;

        /// 4.2: a program built on FFmpeg Forge (ForgeDownloader.exe) shows its own logo: call before creating any window
        public static void Use(System.IO.Stream ico)
        {
            if (ico == null) return;
            using (var ms = new System.IO.MemoryStream()) { ico.CopyTo(ms); custom = ms.ToArray(); }
            big = small = null;
        }

        static Icon Load(int size)
        {
            if (custom != null) using (var ms = new System.IO.MemoryStream(custom)) return new Icon(ms, size, size);
            using (var st = typeof(AppIcon).Assembly.GetManifestResourceStream("app.ico"))
                return st == null ? null : new Icon(st, size, size);
        }

        public static Icon Big
        {
            get
            {
                if (big == null)
                {
                    int s = 32;
                    if (AppPaths.IsWindows) try { s = Math.Max(32, GetSystemMetrics(SM_CXICON)); } catch { }
                    try { big = Load(s); } catch { }
                    if (big == null) try { big = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                }
                return big;
            }
        }

        public static Icon Small
        {
            get
            {
                if (small == null)
                {
                    int s = 16;
                    if (AppPaths.IsWindows) try { s = Math.Max(16, GetSystemMetrics(SM_CXSMICON)); } catch { }
                    try { small = Load(s); } catch { }
                    if (small == null) small = Big;
                }
                return small;
            }
        }

        /// sets the window icon; on Windows also sends the small and the large icon explicitly
        public static void Apply(Form f)
        {
            DarkNative.AttachScrollbars(f);
            try
            {
                var b = Big; if (b == null) return;
                f.Icon = b;
                if (!AppPaths.IsWindows) return;
                Action send = () =>
                {
                    try
                    {
                        var s = Small;
                        if (s != null) SendMessage(f.Handle, WM_SETICON, (IntPtr)0, s.Handle);
                        SendMessage(f.Handle, WM_SETICON, (IntPtr)1, b.Handle);
                    }
                    catch { }
                };
                if (f.IsHandleCreated) send();
                f.HandleCreated += (s2, e2) => send();
            }
            catch { }
        }
    }
}
