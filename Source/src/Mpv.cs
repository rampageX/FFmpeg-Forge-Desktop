using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FFmpegForge
{
    /// 4.2: libmpv (the mpv media player as a library, GPL / LGPL, mpv.io) loaded at run time from bin\mpv\libmpv-2.dll
    /// (Windows x64 or ARM64), libmpv.so.2 on Linux, libmpv.2.dylib on macOS. Only the C client API is used: options,
    /// commands and properties as text, events from a background thread. The video is drawn by mpv into a window
    /// handle (its GPU renderer: shaders on Direct3D 11 / Vulkan / OpenGL).
    public sealed class Mpv : IDisposable
    {
        // ---------------------------------------------------------------- native library
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr FnCreate();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FnHandle(IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void FnVoidHandle(IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FnSetString(IntPtr h, byte[] name, byte[] value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FnCommand(IntPtr h, IntPtr[] args);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr FnGetString(IntPtr h, byte[] name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void FnFree(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr FnWaitEvent(IntPtr h, double timeout);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr FnErrorString(int e);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint FnApiVersion();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FnRequestLog(IntPtr h, byte[] level);

        static FnCreate create; static FnHandle initialize; static FnVoidHandle terminateDestroy, wakeup;
        static FnSetString setOption, setProperty; static FnCommand command; static FnGetString getProperty;
        static FnFree free; static FnWaitEvent waitEvent; static FnErrorString errorString; static FnApiVersion apiVersion;
        static FnRequestLog requestLog;
        static IntPtr lib;
        static string loadError;
        static readonly object loadLock = new object();

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);
        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)] static extern IntPtr GetProcAddress(IntPtr h, string name);
        [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32", SetLastError = true)] static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);
        [DllImport("libdl.so.2", EntryPoint = "dlopen")] static extern IntPtr DlOpenLinux(string file, int mode);
        [DllImport("libdl.so.2", EntryPoint = "dlsym")] static extern IntPtr DlSymLinux(IntPtr h, string name);
        [DllImport("libSystem.dylib", EntryPoint = "dlopen")] static extern IntPtr DlOpenMac(string file, int mode);
        [DllImport("libSystem.dylib", EntryPoint = "dlsym")] static extern IntPtr DlSymMac(IntPtr h, string name);

        /// Folder of the Windows DLL: bin\mpv next to FFmpegForge.exe.
        public static string Folder { get { return Path.Combine(AppPaths.AppDir, "bin", "mpv"); } }

        /// "ARM64" or "x64" (Windows): the machine of this process (an AnyCPU program runs natively on ARM64 with .NET 4.8.1).
        public static string ProcessArch
        {
            get
            {
                if (!AppPaths.IsWindows) return IntPtr.Size == 8 ? "64-bit" : "32-bit";
                try
                {
                    ushort pm, nm;
                    if (IsWow64Process2(GetCurrentProcess(), out pm, out nm))
                    {
                        if (pm == 0 && nm == 0xAA64)    // not WOW64 on an ARM64 Windows: native ARM64, or x64 emulation
                            return IsArm64Image() ? "ARM64" : "x64 (emulated on ARM64)";
                        if (pm != 0) return "x86";
                    }
                }
                catch { }
                return IntPtr.Size == 8 ? "x64" : "x86";
            }
        }

        // the loaded ntdll of an emulated x64 process is an x64 image; in a native ARM64 process it is ARM64
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        static bool IsArm64Image()
        {
            try
            {
                IntPtr m = GetModuleHandleW("ntdll.dll");
                if (m == IntPtr.Zero) return false;
                int pe = Marshal.ReadInt32(m, 0x3C);
                return (ushort)Marshal.ReadInt16(m, pe + 4) == 0xAA64;
            }
            catch { return false; }
        }

        public static bool Available { get { Load(); return lib != IntPtr.Zero; } }
        public static string LoadError { get { Load(); return loadError; } }
        public static string LibraryPath { get; private set; }

        static T Fn<T>(string name) where T : class
        {
            IntPtr p = AppPaths.IsWindows ? GetProcAddress(lib, name) : AppPaths.IsMac ? DlSymMac(lib, name) : DlSymLinux(lib, name);
            if (p == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        static void Load()
        {
            lock (loadLock)
            {
                if (lib != IntPtr.Zero || loadError != null) return;
                try
                {
                    if (AppPaths.IsWindows)
                    {
                        string dll = Path.Combine(Folder, "libmpv-2.dll");
                        if (!File.Exists(dll)) { loadError = "libmpv-2.dll was not found in bin\\mpv."; return; }
                        // LOAD_WITH_ALTERED_SEARCH_PATH: its own folder first
                        lib = LoadLibraryExW(dll, IntPtr.Zero, 0x00000008);
                        if (lib == IntPtr.Zero)
                        {
                            int e = Marshal.GetLastWin32Error();
                            loadError = e == 193 ? "bin\\mpv\\libmpv-2.dll is not made for this processor (" + ProcessArch + "): use the FFmpeg Forge package of this architecture."
                                      : e == 126 ? "libmpv-2.dll needs vulkan-1.dll, which the graphics driver installs: update the graphics driver."
                                      : "libmpv-2.dll could not be loaded (Windows error " + e + ").";
                            return;
                        }
                        LibraryPath = dll;
                    }
                    else
                    {
                        foreach (var n in AppPaths.IsMac ? new[] { "libmpv.2.dylib", "/opt/homebrew/lib/libmpv.2.dylib", "/usr/local/lib/libmpv.2.dylib" }
                                                         : new[] { "libmpv.so.2", "libmpv.so.1", "libmpv.so" })
                        {
                            lib = AppPaths.IsMac ? DlOpenMac(n, 2) : DlOpenLinux(n, 2);
                            if (lib != IntPtr.Zero) { LibraryPath = n; break; }
                        }
                        if (lib == IntPtr.Zero) { loadError = "libmpv was not found (install mpv / libmpv)."; return; }
                    }
                    create = Fn<FnCreate>("mpv_create");
                    initialize = Fn<FnHandle>("mpv_initialize");
                    terminateDestroy = Fn<FnVoidHandle>("mpv_terminate_destroy");
                    wakeup = Fn<FnVoidHandle>("mpv_wakeup");
                    setOption = Fn<FnSetString>("mpv_set_option_string");
                    setProperty = Fn<FnSetString>("mpv_set_property_string");
                    command = Fn<FnCommand>("mpv_command");
                    getProperty = Fn<FnGetString>("mpv_get_property_string");
                    free = Fn<FnFree>("mpv_free");
                    waitEvent = Fn<FnWaitEvent>("mpv_wait_event");
                    errorString = Fn<FnErrorString>("mpv_error_string");
                    apiVersion = Fn<FnApiVersion>("mpv_client_api_version");
                    requestLog = Fn<FnRequestLog>("mpv_request_log_messages");
                }
                catch (Exception ex) { lib = IntPtr.Zero; loadError = "libmpv: " + ex.Message; }
            }
        }

        static byte[] U8(string s) { var b = Encoding.UTF8.GetBytes(s ?? ""); Array.Resize(ref b, b.Length + 1); return b; }
        static string FromU8(IntPtr p)
        {
            if (p == IntPtr.Zero) return null;
            int n = 0; while (Marshal.ReadByte(p, n) != 0) n++;
            var b = new byte[n]; Marshal.Copy(p, b, 0, n);
            return Encoding.UTF8.GetString(b);
        }

        public static string ApiVersion { get { Load(); if (apiVersion == null) return ""; uint v = apiVersion(); return (v >> 16) + "." + (v & 0xFFFF); } }

        // ---------------------------------------------------------------- instance
        IntPtr h;
        Thread events;
        volatile bool closing;
        public event Action<string> FileLoaded;             // path
        public event Action<int, string> EndFile;            // reason (0 eof, 2 stop, 3 quit, 4 error), error text
        public event Action<string> Log;
        public event Action VideoReconfig, AudioReconfig, Shutdown;

        public Mpv()
        {
            Load();
            if (lib == IntPtr.Zero) throw new InvalidOperationException(loadError);
            h = create();
            if (h == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed.");
        }

        /// Options are set before Initialize (window, renderer, decoding), properties at any time.
        public bool SetOption(string name, string value) { return h != IntPtr.Zero && setOption(h, U8(name), U8(value)) >= 0; }

        public void Initialize()
        {
            int e = initialize(h);
            if (e < 0) throw new InvalidOperationException("mpv_initialize: " + FromU8(errorString(e)));
            requestLog(h, U8("warn"));
            events = new Thread(EventLoop) { IsBackground = true, Name = "mpv events" };
            events.Start();
        }

        public int Command(params string[] args)
        {
            if (h == IntPtr.Zero) return -1;
            var ptrs = new IntPtr[args.Length + 1];
            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    var b = U8(args[i]);
                    ptrs[i] = Marshal.AllocHGlobal(b.Length);
                    Marshal.Copy(b, 0, ptrs[i], b.Length);
                }
                return command(h, ptrs);
            }
            finally { for (int i = 0; i < args.Length; i++) if (ptrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(ptrs[i]); }
        }

        public bool Set(string name, string value) { return h != IntPtr.Zero && setProperty(h, U8(name), U8(value)) >= 0; }
        public bool Set(string name, double value) { return Set(name, value.ToString("0.######", CultureInfo.InvariantCulture)); }
        public bool Set(string name, bool value) { return Set(name, value ? "yes" : "no"); }

        public string Get(string name)
        {
            if (h == IntPtr.Zero) return null;
            IntPtr p = getProperty(h, U8(name));
            if (p == IntPtr.Zero) return null;
            string s = FromU8(p);
            free(p);
            return s;
        }
        public double GetDouble(string name, double def = double.NaN)
        {
            double v; string s = Get(name);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }
        public bool GetFlag(string name) { return Get(name) == "yes"; }

        [StructLayout(LayoutKind.Sequential)] struct Event { public int Id; public int Error; public ulong Reply; public IntPtr Data; }
        [StructLayout(LayoutKind.Sequential)] struct EventEndFile { public int Reason; public int Error; }
        [StructLayout(LayoutKind.Sequential)] struct EventLog { public IntPtr Prefix, Level, Text; public int LogLevel; }

        void EventLoop()
        {
            string loaded = null;
            while (!closing)
            {
                IntPtr p = waitEvent(h, 0.5);
                if (p == IntPtr.Zero) continue;
                var ev = (Event)Marshal.PtrToStructure(p, typeof(Event));
                try
                {
                    switch (ev.Id)
                    {
                        case 1: if (Shutdown != null) Shutdown(); return;
                        case 2:
                            if (ev.Data != IntPtr.Zero && Log != null)
                            {
                                var l = (EventLog)Marshal.PtrToStructure(ev.Data, typeof(EventLog));
                                Log("[" + FromU8(l.Prefix) + "] " + (FromU8(l.Text) ?? "").TrimEnd());
                            }
                            break;
                        case 7:
                            if (EndFile != null)
                            {
                                var ef = ev.Data != IntPtr.Zero ? (EventEndFile)Marshal.PtrToStructure(ev.Data, typeof(EventEndFile)) : new EventEndFile();
                                EndFile(ef.Reason, ef.Reason == 4 ? FromU8(errorString(ef.Error)) : null);
                            }
                            break;
                        case 8: loaded = Get("path"); if (FileLoaded != null) FileLoaded(loaded); break;
                        case 17: if (VideoReconfig != null) VideoReconfig(); break;
                        case 18: if (AudioReconfig != null) AudioReconfig(); break;
                    }
                }
                catch { }
            }
        }

        public void Dispose()
        {
            if (h == IntPtr.Zero) return;
            closing = true;
            try { wakeup(h); } catch { }
            if (events != null) events.Join(3000);
            IntPtr x = h; h = IntPtr.Zero;
            try { terminateDestroy(x); } catch { }
        }

        // ---------------------------------------------------------------- helpers
        /// Audio outputs as (name, description), from mpv's audio-device-list (JSON text).
        public List<KeyValuePair<string, string>> AudioDevices()
        {
            var l = new List<KeyValuePair<string, string>>();
            string j = Get("audio-device-list");
            if (string.IsNullOrEmpty(j)) return l;
            // [{"name":"auto","description":"Autoselect device"},{"name":"wasapi/{...}","description":"Speakers (Realtek)"}]
            int i = 0;
            while ((i = j.IndexOf("\"name\"", i, StringComparison.Ordinal)) >= 0)
            {
                string name = JsonString(j, ref i);
                int d = j.IndexOf("\"description\"", i, StringComparison.Ordinal);
                int next = j.IndexOf("\"name\"", i, StringComparison.Ordinal);
                string desc = d >= 0 && (next < 0 || d < next) ? JsonString(j, ref d) : name;
                if (name != null) l.Add(new KeyValuePair<string, string>(name, desc ?? name));
                if (d > i) i = d;
            }
            return l;
        }

        static string JsonString(string j, ref int i)
        {
            int c = j.IndexOf(':', i); if (c < 0) return null;
            int q = j.IndexOf('"', c + 1); if (q < 0) return null;
            var sb = new StringBuilder();
            int k = q + 1;
            for (; k < j.Length; k++)
            {
                char ch = j[k];
                if (ch == '\\' && k + 1 < j.Length)
                {
                    char n = j[++k];
                    if (n == 'u' && k + 4 < j.Length) { sb.Append((char)Convert.ToInt32(j.Substring(k + 1, 4), 16)); k += 4; }
                    else sb.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n);
                }
                else if (ch == '"') break;
                else sb.Append(ch);
            }
            i = k + 1;
            return sb.ToString();
        }
    }
}
