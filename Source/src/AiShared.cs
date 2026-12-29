using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FFmpegForge
{
    /// 5.0 — one download cache and one Python for every AI engine. PyTorch (about 2.5 GB to download, 5 GB on the disk) is downloaded
    /// once; the environment of each engine then points to the same files with NTFS hard links, which take no more room.
    /// An engine can still be removed alone: Windows keeps a file as long as one engine uses it.
    public static class AiShared
    {
        public static string Root
        {
            get
            {
                if (AppPaths.Portable) return Path.Combine(AppPaths.AppDir, "AI-Shared");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "AI-Shared");
            }
        }
        public static string Cache { get { return Path.Combine(Root, "cache"); } }
        public static string Python { get { return Path.Combine(Root, "python"); } }

        /// The line that tells an installer where the shared folder is (written into the copy of the script that is run). Next to the
        /// engine's folder it is written as a relative path, so that accents in the path cannot be misread by cmd.exe.
        public static string BatchLine(string engine)
        {
            string r = Root; try { if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(engine).TrimEnd('\\', '/')), Path.GetDirectoryName(Path.GetFullPath(r)), StringComparison.OrdinalIgnoreCase)) return "for %%I in (\"%~dp0..\\" + Path.GetFileName(r) + "\") do set \"FORGE_SHARED=%%~fI\""; } catch { }
            return "set \"FORGE_SHARED=" + r.Replace("%", "%%") + "\"";
        }

        public static void Env(ProcessStartInfo psi)
        {
            psi.EnvironmentVariables["UV_PYTHON_INSTALL_DIR"] = Python; psi.EnvironmentVariables["UV_CACHE_DIR"] = Cache; psi.EnvironmentVariables["UV_LINK_MODE"] = "hardlink";
        }

        /// Folders of the engines installed by FFmpeg Forge (its uv and its installer are inside). A ComfyUI or a WanGP that the
        /// user installed and only pointed to is never touched.
        public static List<string> Engines()
        {
            var l = new List<string>(); Action<Func<string>> add = f => { try { string d = f(); if (!string.IsNullOrEmpty(d) && Directory.Exists(d) && File.Exists(Path.Combine(d, "uv", AppPaths.IsWindows ? "uv.exe" : "uv")) && Directory.GetFiles(d, "install_*").Length > 0) { d = Path.GetFullPath(d).TrimEnd('\\', '/'); if (!l.Contains(d, StringComparer.OrdinalIgnoreCase)) l.Add(d); } } catch { } };
            add(() => AiDenoise.Root); add(() => SeedEngine.Dir); add(() => SeedEngine.DefaultInstallDir); add(() => KandinskyEngine.Root); add(() => KandinskyImageSR.Root); add(() => VisionBuiltin.Root); add(() => RazorBuiltin.Root);
            add(() => OptiBuiltin.Root); add(() => DiffusionVsr.Root); add(() => RecaVsr.Root); add(() => LtxEngine.Root); add(() => AudioTools.AudioSrRoot); add(() => Qtgmc.Root); add(() => ColorTools.Root); return l;
        }

        static bool UvRuns { get { try { return Process.GetProcessesByName("uv").Length > 0; } catch { return false; } } }
        static bool SameDrive(string a, string b) { return !AppPaths.IsWindows || string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase); }

        /// The download caches that earlier versions kept in every engine become the shared one: what was already downloaded is used
        /// again. Files are moved (same drive), nothing is copied.
        public static void Adopt()
        {
            if (UvRuns) return;
            foreach (var e in Engines()) { string c = Path.Combine(e, "cache"); try { if (IsUvCache(c) && SameDrive(c, Root)) { Directory.CreateDirectory(Root); Merge(c, Cache); Directory.Delete(c, true); } } catch { } }
        }
        public static bool IsUvCache(string d) { try { return Directory.Exists(d) && (File.Exists(Path.Combine(d, "CACHEDIR.TAG")) || Directory.GetDirectories(d, "archive-v*").Length > 0); } catch { return false; } }

        static void Merge(string from, string to)
        {
            if (!Directory.Exists(to)) { Directory.Move(from, to); Directory.CreateDirectory(from); return; }
            foreach (var d in Directory.GetDirectories(from)) { string t = Path.Combine(to, Path.GetFileName(d)); if (IsLink(d)) { if (!Directory.Exists(t) && !File.Exists(t)) Directory.Move(d, t); } else if (!Directory.Exists(t)) Directory.Move(d, t); else if (!Path.GetFileName(from).StartsWith("archive-v")) Merge(d, t); }     // an archive is moved whole or not at all
            foreach (var f in Directory.GetFiles(from)) { string t = Path.Combine(to, Path.GetFileName(f)); if (!File.Exists(t)) File.Move(f, t); }
        }
        static bool IsLink(string p) { try { return (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0; } catch { return false; } }

        // ------------------------------------------------------------------ the same file stored once
        [StructLayout(LayoutKind.Sequential)] struct INFO { public uint attr, c1, c2, a1, a2, w1, w2, vol, sizeHi, sizeLo, links, idHi, idLo; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, out INFO i);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateHardLinkW(string link, string file, IntPtr sec);
        [DllImport("libc", EntryPoint = "link", SetLastError = true)] static extern int link_(string file, string link);

        /// Identity of a file on its drive (null: unknown) and the number of names it has.
        static string Id(string f, out int links)
        {
            links = 1; if (!AppPaths.IsWindows) return null;
            try { using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { INFO i; if (!GetFileInformationByHandle(s.SafeFileHandle, out i)) return null; links = (int)i.links; return i.vol + ":" + i.idHi + ":" + i.idLo; } } catch { return null; }
        }
        const long Big = 1 << 20;      // only files of 1 MB or more: they are 95 % of an environment

        /// Size of a folder; shared = the part used by other engines too.
        public static long Size(string dir, out long shared)
        {
            long all = 0; shared = 0; var seen = new HashSet<string>(); if (!Directory.Exists(dir)) return 0;
            foreach (var f in Files(dir))
                try { long n = new FileInfo(f).Length; if (n >= Big) { int k; string id = Id(f, out k); if (k > 1) { if (id != null && !seen.Add(id)) continue; shared += n; } } all += n; } catch { }
            return all;
        }

        /// Every file under a folder; links to other folders are not followed.
        static IEnumerable<string> Files(string dir)
        {
            var q = new Stack<string>(); q.Push(dir);
            while (q.Count > 0)
            {
                string d = q.Pop(); string[] fs = null, ds = null; try { fs = Directory.GetFiles(d); ds = Directory.GetDirectories(d); } catch { }
                if (fs != null) foreach (var f in fs) yield return f; if (ds != null) foreach (var s in ds) if (!IsLink(s)) q.Push(s);
            }
        }

        static string Hash(string f, Func<bool> cancel)
        {
            using (var h = SHA256.Create()) using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            {
                var b = new byte[1 << 20]; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { if (cancel()) throw new OperationCanceledException(); h.TransformBlock(b, 0, n, null, 0); } h.TransformFinalBlock(b, 0, 0); return BitConverter.ToString(h.Hash);
            }
        }

        /// Libraries that are identical (same size, same SHA-256) in several engines are stored once. Only the packages of the Python
        /// environments made by FFmpeg Forge are looked at; every engine keeps all its files. Returns the bytes given back.
        public static long Dedupe(Action<string> log, Action<double> prog, Func<bool> cancel, out int count)
        {
            count = 0; long freed = 0; Adopt(); var dirs = Engines().Select(e => Path.Combine(e, "venv")).Where(Directory.Exists).ToList(); if (Directory.Exists(Cache)) dirs.Insert(0, Cache);
            log("Looking for identical files…"); var all = new List<KeyValuePair<string, long>>();
            foreach (var d in dirs) foreach (var f in Files(d)) { if (cancel()) return 0; string x = Path.GetExtension(f).ToLowerInvariant(); if (x == ".py" || x == ".pyc" || x == ".json" || x == ".txt") continue; try { long n = new FileInfo(f).Length; if (n >= Big && !IsLink(f)) all.Add(new KeyValuePair<string, long>(f, n)); } catch { } }
            var groups = all.GroupBy(a => a.Value + "|" + Path.GetPathRoot(a.Key).ToUpperInvariant() + "|" + Path.GetFileName(a.Key).ToLowerInvariant()).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList(); double total = Math.Max(1, groups.Sum(g => (double)g.Count * g[0].Value)), done = 0;
            foreach (var g in groups)
            {
                // files that are already one and the same are read once
                var ids = new Dictionary<string, string>(); var byHash = new Dictionary<string, string>(); var idOf = new Dictionary<string, string>();
                foreach (var a in g)
                {
                    if (cancel()) return freed; string f = a.Key;
                    try
                    {
                        int k; string id = Id(f, out k), h; if (id == null || !ids.TryGetValue(id, out h)) { log("Checking " + Path.GetFileName(f)); h = Hash(f, cancel); if (id != null) ids[id] = h; }
                        string first; if (!byHash.TryGetValue(h, out first)) { byHash[h] = f; idOf[h] = id; } else if (id == null || idOf[h] != id) { if (Replace(f, first)) { count++; if (k <= 1) freed += a.Value; } }
                    }
                    catch (OperationCanceledException) { return freed; }
                    catch { }
                    done += a.Value; prog(done / total);
                }
            }
            return freed;
        }

        /// file becomes a second name of master. The old file is only given up once the link exists; a file in use is left as it is.
        static bool Replace(string file, string master)
        {
            string tmp = file + ".forge-link", old = file + ".forge-old"; try { if (File.Exists(tmp)) File.Delete(tmp); } catch { return false; }
            bool ok = AppPaths.IsWindows ? CreateHardLinkW(tmp, master, IntPtr.Zero) : link_(master, tmp) == 0; if (!ok) return false;
            try { File.Move(file, old); } catch { try { File.Delete(tmp); } catch { } return false; }
            try { File.Move(tmp, file); } catch { try { File.Move(old, file); File.Delete(tmp); } catch { } return false; }
            try { File.Delete(old); return true; } catch { }
            // loaded by a running program: the original comes back
            try { File.Delete(file); File.Move(old, file); } catch { } return false;
        }
    }
}
