using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FFmpegForge
{
    /// 2027.0: the upscaling and restoration models of OpenModelDB (openmodeldb.info), for videos and pictures. The catalogue is embedded
    /// (openmodeldb\openmodeldb.json, made from the public database, GPL-3.0); a model is downloaded from the address its author gave when it
    /// is used for the first time, and kept only when its SHA-256 is the one of the database. Nothing else is shipped.
    public static class OpenModelDb
    {
        public class File_ { public string Ext, Sha; public long Size; public string[] Urls; }
        public class M
        {
            public string Id, Name, Author, License, Desc, Date, Arch; public string[] Tags; public int Scale, InCh; public List<File_> Files;
            public string Key { get { return Prefix + Id; } }
            public string Page { get { return "https://openmodeldb.info/models/" + Id; } }
            public File_ Main { get { return Files[0]; } }
            public string Group { get { return GroupOf(this); } }
            /// Free for commercial use, as far as the licence of the database tells: null when it does not.
            public bool? Commercial { get { return License == "" ? (bool?)null : !License.Contains("-NC"); } }
            string find; public string Find { get { return find ?? (find = (Id + " " + Name + " " + Author + " " + Arch + " " + string.Join(" ", Tags) + " " + Desc + " x" + Scale + " " + Scale + "x").ToLowerInvariant().Replace('-', ' ')); } }
        }
        public const string Prefix = "omdb~", Site = "https://openmodeldb.info/";
        static List<M> all; static Dictionary<string, M> byId; static readonly object key = new object();
        public static bool Is(string k) { return k != null && k.StartsWith(Prefix, StringComparison.Ordinal); }
        public static M Get(string k) { if (!Is(k)) return null; Load(); M m; return byId.TryGetValue(k.Substring(Prefix.Length), out m) ? m : null; }
        public static List<M> All { get { Load(); return all; } }

        static void Load()
        {
            lock (key)
            {
                if (all != null) return; string t; using (var s = typeof(OpenModelDb).Assembly.GetManifestResourceStream("openmodeldb.json")) using (var r = new StreamReader(s, Encoding.UTF8)) t = r.ReadToEnd();
                var l = new List<M>(); foreach (var o in (List<object>)((Dictionary<string, object>)MiniJson.Parse(t))["models"])
                {
                    var d = (Dictionary<string, object>)o; var m = new M { Id = MiniJson.Str(d, "i"), Name = MiniJson.Str(d, "n"), Author = MiniJson.Str(d, "a"), License = MiniJson.Str(d, "l") ?? "", Desc = MiniJson.Str(d, "d") ?? "", Date = MiniJson.Str(d, "y"), Arch = MiniJson.Str(d, "k"), Scale = (int)MiniJson.Num(d, "s", 1), InCh = (int)MiniJson.Num(d, "c", 3), Tags = ((List<object>)d["t"]).Cast<string>().ToArray(), Files = new List<File_>() };
                    foreach (List<object> f in (List<object>)d["f"]) m.Files.Add(new File_ { Ext = (string)f[0], Size = Convert.ToInt64(f[1], CultureInfo.InvariantCulture), Sha = (string)f[2], Urls = ((List<object>)f[3]).Cast<string>().ToArray() });
                    m.Files = m.Files.OrderBy(f => Host(f) ? 0 : 1).ToList(); l.Add(m);
                }
                byId = l.ToDictionary(m => m.Id); all = l;
            }
        }

        // ---- subjects, in the order they are shown
        public static readonly string[] Groups = { "Photos and faces", "Videos", "Anime and cartoons", "Manga and comics", "Games and textures", "All-round", "Repair at the same size (×1)", "For training (raw)" };
        static string GroupOf(M m)
        {
            Func<string, bool> t = x => m.Tags.Contains(x); if (t("pretrained")) return Groups[7]; if (m.Scale == 1) return Groups[6]; if (t("manga")) return Groups[3]; if (t("anime") || t("cartoon")) return Groups[2];
            if (t("game-textures") || t("pixel-art") || t("game-screenshots") || t("dds")) return Groups[4]; if (t("video-frame") || m.Arch == "SOFVSR" || m.Arch == "TSCUNet") return Groups[1]; if (t("photo") || t("faces")) return Groups[0]; return Groups[5];
        }
        /// Every word must be found. subject and scale: 0 = all.
        public static IEnumerable<M> Search(string words, int subject, int scale, bool installed, bool commercial)
        {
            var w = (words ?? "").ToLowerInvariant().Replace('-', ' ').Replace("×", "x").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); return All.Where(m => (subject <= 0 || m.Group == Groups[subject - 1]) && (scale <= 0 || m.Scale == scale) && (!commercial || m.Commercial == true) && w.All(m.Find.Contains) && (!installed || Installed(m) != null));
        }
        public static string Use(M m) { return string.Join(", ", m.Tags.Where(t => t != "pretrained").Take(4).Select(t => t == "photo" ? "photos" : t.Replace('-', ' ')).ToArray()); }

        // ---- files
        public static string Dir { get { return Path.Combine(CustomAi.LibraryDir, "OpenModelDB"); } }
        static string PathOf(M m, File_ f) { return Path.Combine(Dir, m.Id + "." + f.Ext); }
        public static string Installed(M m) { foreach (var f in m.Files) { string p = PathOf(m, f); try { var i = new FileInfo(p); if (i.Exists && i.Length == f.Size) return p; } catch { } } return null; }
        public static List<M> InstalledModels() { try { if (!Directory.Exists(Dir)) return new List<M>(); return All.Where(m => Installed(m) != null).ToList(); } catch { return new List<M>(); } }
        public static string Remove(M m) { try { foreach (var f in m.Files) { string p = PathOf(m, f); if (File.Exists(p)) File.Delete(p); } return null; } catch (Exception ex) { return ex.Message; } }

        /// The model for the engines of AiUpscale (spandrel and forge_omdb_arch.py; ONNX files: forge_custom_ai.py).
        public static AiUpscale.Model ToModel(string k)
        {
            var m = Get(k); if (m == null) return null; string p = Installed(m); bool onnx = (p != null ? Path.GetExtension(p).TrimStart('.') : m.Main.Ext) == "onnx";
            string n = Regex.Replace(m.Name, "[\\\\/:*?\"<>|]", " ").Trim(); return new AiUpscale.Model { Key = k, File = m.Id + "." + m.Main.Ext, Scale = m.Scale, Short = n + " " + m.Scale + "x", Label = m.Name + " ×" + m.Scale + " (" + m.Arch + ", " + m.Author + ")", License = m.License == "" ? "no licence stated" : m.License, Url = m.Page, Engine = onnx ? "omdbx" : null, Sha = new[] { m.Main.Sha } };
        }

        // ---- Python packages: SRFormer needs spandrel_extra_arches, the newest architectures a recent spandrel
        static string Site_ { get { string a = Path.Combine(AiDenoise.Root, "venv", "Lib", "site-packages"); if (Directory.Exists(a)) return a; string l = Path.Combine(AiDenoise.Root, "venv", "lib"); return Directory.Exists(l) ? Directory.GetDirectories(l).Select(x => Path.Combine(x, "site-packages")).FirstOrDefault(Directory.Exists) : null; } }
        static bool Old() { string s = Site_; if (s == null) return false; foreach (var d in Directory.GetDirectories(s, "spandrel-*.dist-info")) { Version v; if (Version.TryParse(Path.GetFileName(d).Split('-')[1].Replace(".dist", ""), out v) && v >= new Version(0, 4, 2)) return false; } return true; }
        static string Packages(M m, Action<string, double> progress, Func<bool> cancel)
        {
            string s = Site_; if (s == null) return null; bool extra = !Directory.Exists(Path.Combine(s, "spandrel_extra_arches")); if (!Old() && !(extra && m.Arch == "SRFormer")) return null;
            string uv = Path.Combine(AiDenoise.Root, "uv", AppPaths.ExeName("uv")); if (!File.Exists(uv)) uv = "uv"; progress("Updating the model loader (spandrel)", 0);
            try
            {
                var psi = new ProcessStartInfo(uv, "pip install --python \"" + AiDenoise.Python + "\" --no-deps \"spandrel>=0.4.2\" spandrel_extra_arches") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = AiDenoise.Root };
                using (var p = Process.Start(psi)) { var e = p.StandardError.ReadToEndAsync(); p.StandardOutput.ReadToEndAsync(); while (!p.WaitForExit(300)) if (cancel()) { try { p.Kill(); } catch { } return "Cancelled."; } return p.ExitCode == 0 ? null : "the model loader could not be updated: " + e.Result.Trim(); }
            }
            catch (Exception ex) { return "the model loader could not be updated: " + ex.Message; }
        }

        // ---- download
        static readonly object gate = new object();
        /// The file of the model, downloaded and checked when needed. null + error on failure.
        public static string Ensure(M m, Action<string, double> progress, Func<bool> cancel, out string error, bool runtime = true)
        {
            error = null; progress = progress ?? ((a, b) => { }); cancel = cancel ?? (() => false);
            lock (gate)
            {
                if (runtime) { error = Packages(m, progress, cancel); if (error != null) { if (Installed(m) == null || cancel()) return null; error = null; } }
                string have = Installed(m); if (have != null) return have; Directory.CreateDirectory(Dir); string why = null; bool any = false; RunStatus.Begin("Connecting to the server");
                try
                {
                    try { var di = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Dir))); if (di.AvailableFreeSpace < m.Main.Size * 2 + (200L << 20)) { error = "there is not enough free space on " + di.Name + "."; return null; } } catch { }
                    foreach (var f in m.Files)
                    {
                        string dest = PathOf(m, f), tmp = dest + ".download"; if (f == m.Main) CleanUp(tmp);
                        // the copy kept by OpenModelDB itself is tried last: it does not have every model
                        foreach (var u in f.Urls.Concat(new[] { "https://objectstorage.us-phoenix-1.oraclecloud.com/n/ax6ygfvpvzka/b/open-modeldb-files/o/" + m.Id + "." + f.Ext }).Distinct())
                        {
                            if (cancel()) { error = "Cancelled."; return null; } if (Manual(u)) continue; any = true;
                            try { if (Fetch(u, f, tmp, m.Name, progress, cancel)) { progress("Checking the file", 1); if (Good(tmp, f)) { if (File.Exists(dest)) File.Delete(dest); File.Move(tmp, dest); return dest; } why = "the file found at " + new Uri(u).Host + " is not the one of the database (SHA-256): deleted, not used"; } else why = why ?? new Uri(u).Host + " does not have the file any more"; }
                            catch (OperationCanceledException) { error = "Cancelled."; return null; }
                            catch (Exception ex) { why = SafeHost(u) + ": " + ex.Message; }
                            finally { CleanUp(tmp); }
                        }
                    }
                }
                finally { RunStatus.End(); }
                error = (any ? "the model could not be downloaded (" + why + ")." : "the author's site only lets a browser download this model.") + " Get it by hand: FFmpeg Forge > OpenModelDB > " + m.Name + " > \"Download in the browser\"."; return null;
            }
        }
        static string SafeHost(string u) { try { return new Uri(u).Host; } catch { return u; } }
        static void CleanUp(string p) { foreach (var x in new[] { p, p + ".part" }) try { if (File.Exists(x)) File.Delete(x); } catch { } }
        static bool Good(string p, File_ f) { return new FileInfo(p).Length == f.Size && YtDlpSetup.Sha256(p).Equals(f.Sha, StringComparison.OrdinalIgnoreCase); }
        /// Sites with a page to click through (no direct address).
        static bool Manual(string u) { string h = SafeHost(u); return h.Contains("proton.me") || h.Contains("icedrive.net") || h.Contains("1fichier") || h.Contains("zippyshare") || h.Contains("lbry.tv"); }
        static bool Host(File_ f) { return f.Urls.Any(u => !Manual(u)); }
        public static bool ByHand(M m) { return !m.Files.Any(Host); }

        /// A file the user downloaded: accepted when it is the one of the database. Returns the installed path or null.
        public static string Import(M m, string file)
        {
            try { long n = new FileInfo(file).Length; foreach (var f in m.Files) if (n == f.Size && Good(file, f)) { Directory.CreateDirectory(Dir); string d = PathOf(m, f); File.Copy(file, d, true); return d; } if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) foreach (var f in m.Files) { string t = PathOf(m, f) + ".download"; if (Unzip(file, f, t)) { string d = PathOf(m, f); if (File.Exists(d)) File.Delete(d); File.Move(t, d); return d; } } } catch { }
            return null;
        }
        static bool Unzip(string zip, File_ f, string dest)
        {
            using (var z = System.IO.Compression.ZipFile.OpenRead(zip)) foreach (var e in z.Entries) if (e.Length == f.Size) { using (var i = e.Open()) using (var o = File.Create(dest)) i.CopyTo(o); if (Good(dest, f)) return true; File.Delete(dest); }
            return false;
        }

        static readonly Random rnd = new Random();
        static string Text(HttpWebRequest r) { using (var a = r.GetResponse()) using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd(); }
        static string Text(string u) { return Text(YtDlpSetup.Req(u)); }
        static string Post(string u, string body) { var r = YtDlpSetup.Req(u); r.Method = "POST"; r.ContentType = "application/json"; var b = Encoding.UTF8.GetBytes(body); using (var s = r.GetRequestStream()) s.Write(b, 0, b.Length); return Text(r); }
        static long L(object o, string k) { return (long)MiniJson.Num(o as Dictionary<string, object>, k, -1); }

        /// One address of the database -> the file in tmp. false: nothing usable there.
        static bool Fetch(string u, File_ f, string tmp, string name, Action<string, double> progress, Func<bool> cancel)
        {
            var x = new Uri(u); string h = x.Host.ToLowerInvariant(), p = x.AbsolutePath; Func<string, bool> get = a => Direct(a, f, tmp, name, progress, cancel, null, null);
            if (h == "github.com")
            {
                var t = Regex.Match(p, @"^/([^/]+)/([^/]+)/releases/tag/(.+)$");
                if (t.Success) { var d = MiniJson.Parse(Text("https://api.github.com/repos/" + t.Groups[1] + "/" + t.Groups[2] + "/releases/tags/" + t.Groups[3])) as Dictionary<string, object>; if (d != null) foreach (var a in (List<object>)d["assets"]) if (L(a, "size") == f.Size && get(MiniJson.Str((Dictionary<string, object>)a, "browser_download_url"))) return true; return false; }
                t = Regex.Match(p, @"^/([^/]+)/([^/]+)/tree/([^/]+)/?(.*)$");
                if (t.Success) { var l = MiniJson.Parse(Text("https://api.github.com/repos/" + t.Groups[1] + "/" + t.Groups[2] + "/contents/" + t.Groups[4] + "?ref=" + t.Groups[3])) as List<object>; if (l != null) foreach (var a in l) if (L(a, "size") == f.Size && get(MiniJson.Str((Dictionary<string, object>)a, "download_url"))) return true; return false; }
                return get(u.Replace("/blob/", "/raw/"));
            }
            if (h == "huggingface.co") return get(u.Replace("/blob/", "/resolve/"));
            if (h.EndsWith("dropbox.com")) return get(u.Contains("dl=0") ? u.Replace("dl=0", "dl=1") : u + (u.Contains("?") ? "&" : "?") + "dl=1");
            if (h == "drive.google.com")
            {
                var i = Regex.Match(u, @"(?:/file/d/|[?&]id=)([\w-]{20,})"); if (i.Success) return get(Drive(i.Groups[1].Value)); i = Regex.Match(u, @"/folders/([\w-]{20,})"); return i.Success && DriveFolder(i.Groups[1].Value, f, name, get, 0, cancel);
            }
            if (h.EndsWith("mediafire.com"))
            {
                string t = Text(u); var i = Regex.Match(t, "data-scrambled-url=\"([A-Za-z0-9+/=]+)\""); if (i.Success && get(Encoding.UTF8.GetString(Convert.FromBase64String(i.Groups[1].Value)))) return true; i = Regex.Match(t, "href=\"(https?://download[^\"]+)\""); return i.Success && get(WebUtility.HtmlDecode(i.Groups[1].Value));
            }
            if (h.EndsWith("pcloud.link"))
            {
                var c = Regex.Match(u, @"[?&]code=([\w-]+)"); if (!c.Success) return false; string api = h.StartsWith("e") ? "https://eapi.pcloud.com/" : "https://api.pcloud.com/"; var d = MiniJson.Parse(Text(api + "showpublink?code=" + c.Groups[1])) as Dictionary<string, object>; if (d == null || !d.ContainsKey("metadata")) return false;
                foreach (var n in Nodes(d["metadata"])) if (L(n, "size") == f.Size) { var g = MiniJson.Parse(Text(api + "getpublinkdownload?code=" + c.Groups[1] + "&fileid=" + L(n, "fileid"))) as Dictionary<string, object>; if (g != null && g.ContainsKey("hosts") && get("https://" + ((List<object>)g["hosts"])[0] + MiniJson.Str(g, "path"))) return true; }
                return false;
            }
            if (h == "1drv.ms") return get("https://api.onedrive.com/v1.0/shares/u!" + Convert.ToBase64String(Encoding.UTF8.GetBytes(u)).TrimEnd('=').Replace('/', '_').Replace('+', '-') + "/root/content");
            if (h == "mega.nz") return Mega.Fetch(u, f.Size, (a, k, iv) => Direct(a, f, tmp, name, progress, cancel, k, iv));
            return get(u);
        }
        static IEnumerable<object> Nodes(object m) { var d = m as Dictionary<string, object>; if (d == null) yield break; object c; if (d.TryGetValue("contents", out c) && c is List<object>) { foreach (var x in (List<object>)c) foreach (var y in Nodes(x)) yield return y; } else yield return d; }
        static string Drive(string id) { return "https://drive.usercontent.google.com/download?id=" + id + "&export=download&confirm=t"; }
        static bool DriveFolder(string id, File_ f, string name, Func<string, bool> get, int depth, Func<bool> cancel)
        {
            string t = Text("https://drive.google.com/embeddedfolderview?id=" + id + "#list"); Func<string, string> n = s => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", ""); string want = n(name);
            var l = Regex.Matches(t, "href=\"https://drive\\.google\\.com/(file/d|drive/folders)/([\\w-]+)[^\"]*\".*?flip-entry-title\">([^<]*)<", RegexOptions.Singleline).Cast<Match>().Select(m => new { Dir = m.Groups[1].Value != "file/d", Id = m.Groups[2].Value, Name = WebUtility.HtmlDecode(m.Groups[3].Value) }).ToList();
            // the size is checked before anything is downloaded, so a few wrong names cost nothing
            foreach (var e in l.Where(e => !e.Dir && (e.Name.EndsWith(f.Ext, StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))).OrderByDescending(e => n(e.Name).Contains(want) ? 2 : want.Length > 4 && n(e.Name).Contains(want.Substring(0, 5)) ? 1 : 0).Take(40)) { if (cancel()) throw new OperationCanceledException(); try { if (get(Drive(e.Id))) return true; } catch (WebException) { } }
            if (depth < 2) foreach (var e in l.Where(e => e.Dir).OrderByDescending(e => n(e.Name).Contains(want) ? 1 : 0).Take(12)) if (DriveFolder(e.Id, f, name, get, depth + 1, cancel)) return true; return false;
        }

        /// Downloads when the size announced by the server is the expected one (or unknown, or an archive). k, iv: AES-CTR of MEGA.
        static bool Direct(string url, File_ f, string tmp, string name, Action<string, double> progress, Func<bool> cancel, byte[] k, byte[] iv)
        {
            string part = tmp + ".part"; bool zip = false; var rq = YtDlpSetup.Req(url); if (url.Contains("mediafire")) rq.Referer = "https://www.mediafire.com/";
            using (var rs = (HttpWebResponse)rq.GetResponse())
            {
                string ct = rs.ContentType ?? ""; long total = rs.ContentLength; zip = Regex.IsMatch(rs.ResponseUri.AbsolutePath + " " + rs.Headers["Content-Disposition"], @"\.zip\b", RegexOptions.IgnoreCase) || ct.Contains("application/zip") || url.Split('?')[0].EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                if (ct.StartsWith("text/html") || (total > 0 && total != f.Size && !zip)) return false; if (total <= 0) total = zip ? 0 : f.Size;
                using (var ctr = k == null ? null : new Ctr(k, iv)) using (var s = rs.GetResponseStream()) using (var o = File.Create(part))
                {
                    var b = new byte[1 << 16]; int n; long done = 0, mark = 0; double speed = 0; var w = Stopwatch.StartNew(); var ui = Stopwatch.StartNew(); if (cancel()) throw new OperationCanceledException();
                    while ((n = s.Read(b, 0, b.Length)) > 0)
                    {
                        if (cancel()) throw new OperationCanceledException(); if (ctr != null) ctr.Do(b, n); o.Write(b, 0, n); done += n; if (!zip && done > f.Size) return false;
                        if (w.ElapsedMilliseconds > 700) { double v = (done - mark) / w.Elapsed.TotalSeconds; speed = speed <= 0 ? v : speed * 0.75 + v * 0.25; mark = done; w.Restart(); RunStatus.Download(name, done, total, speed); } if (ui.ElapsedMilliseconds > 200) { ui.Restart(); progress("Downloading " + name + "  " + (done / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB", total > 0 ? (double)done / total : 0); }
                    }
                }
            }
            if (zip && !(new FileInfo(part).Length == f.Size)) { bool ok = Unzip(part, f, tmp); File.Delete(part); return ok; } if (File.Exists(tmp)) File.Delete(tmp); File.Move(part, tmp); return true;
        }

        class Ctr : IDisposable
        {
            readonly Aes a = Aes.Create(); readonly ICryptoTransform t; readonly byte[] c = new byte[16], k = new byte[16]; int at = 16;
            public Ctr(byte[] key, byte[] iv) { a.Mode = CipherMode.ECB; a.Padding = PaddingMode.None; a.Key = key; t = a.CreateEncryptor(); Array.Copy(iv, c, 8); }
            public void Do(byte[] b, int n) { for (int i = 0; i < n; i++) { if (at == 16) { t.TransformBlock(c, 0, 16, k, 0); at = 0; for (int j = 15; j >= 0 && ++c[j] == 0; j--) { } } b[i] ^= k[at++]; } }
            public void Dispose() { t.Dispose(); a.Dispose(); }
        }

        /// Public links of mega.nz: the file is encrypted with the key that stands in the link.
        static class Mega
        {
            public static string Api = "https://g.api.mega.co.nz/cs";
            static byte[] B64(string s) { s = s.Replace('-', '+').Replace('_', '/').Replace(",", ""); return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4)); }
            static object Call(string q, string body) { int id; lock (rnd) id = rnd.Next(1, int.MaxValue); var r = MiniJson.Parse(Post(Api + "?id=" + id + q, body)) as List<object>; return r != null && r.Count > 0 ? r[0] : null; }
            static byte[] Dec(byte[] d, byte[] key) { using (var a = Aes.Create()) { a.Mode = CipherMode.ECB; a.Padding = PaddingMode.None; a.Key = key; using (var t = a.CreateDecryptor()) return t.TransformFinalBlock(d, 0, d.Length); } }
            static bool Get(object r, byte[] k, long size, Func<string, byte[], byte[], bool> get)
            {
                var d = r as Dictionary<string, object>; string g = MiniJson.Str(d, "g"); if (g == null || k.Length < 32) return false; var key = new byte[16]; for (int i = 0; i < 16; i++) key[i] = (byte)(k[i] ^ k[i + 16]); return get(g.Replace("http://", "https://"), key, k.Skip(16).Take(8).ToArray());
            }
            public static bool Fetch(string u, long size, Func<string, byte[], byte[], bool> get)
            {
                var m = Regex.Match(u, @"/file/([\w-]+)#([\w-]+)"); if (!m.Success) m = Regex.Match(u, @"#!([\w-]+)!([\w-]+)"); if (m.Success) return Get(Call("", "[{\"a\":\"g\",\"g\":1,\"ssl\":2,\"p\":\"" + m.Groups[1] + "\"}]"), B64(m.Groups[2].Value), size, get);
                m = Regex.Match(u, @"/folder/([\w-]+)#([\w-]+)"); if (!m.Success) m = Regex.Match(u, @"#F!([\w-]+)!([\w-]+)"); if (!m.Success) return false; string q = "&n=" + m.Groups[1].Value; var fk = B64(m.Groups[2].Value); var d = Call(q, "[{\"a\":\"f\",\"c\":1,\"r\":1,\"ca\":1}]") as Dictionary<string, object>; if (d == null || !d.ContainsKey("f")) return false;
                foreach (var n in (List<object>)d["f"]) { if (L(n, "t") != 0 || L(n, "s") != size) continue; string k = MiniJson.Str((Dictionary<string, object>)n, "k"); if (k == null) continue; k = k.Split('/')[0]; var key = Dec(B64(k.Substring(k.IndexOf(':') + 1)), fk); if (Get(Call(q, "[{\"a\":\"g\",\"g\":1,\"ssl\":2,\"n\":\"" + MiniJson.Str((Dictionary<string, object>)n, "h") + "\"}]"), key, size, get)) return true; }
                return false;
            }
        }
    }
}
