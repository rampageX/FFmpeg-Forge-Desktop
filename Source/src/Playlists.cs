using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace FFmpegForge
{
    /// 4.2: one entry of the Forge Player queue: a file or a stream, with its title (from a playlist) and group.
    public class MediaItem
    {
        public string Url, Title, Group, Logo;
        public bool IsStream { get { return Playlists.IsUrl(Url); } }
        public string Display { get { return !string.IsNullOrEmpty(Title) ? Title : IsStream ? Url : Path.GetFileName(Url); } }
        public MediaItem() { }
        public MediaItem(string url, string title = null, string group = null) { Url = url; Title = title; Group = group; }
    }

    /// 4.2: playlists: M3U / M3U8 (extended M3U with #EXTINF titles, IPTV attributes), PLS, ASX and XSPF, local or online.
    /// An HLS playlist (#EXT-X-...) is a stream, not a list: it is played as it is.
    public static class Playlists
    {
        public static readonly string[] Extensions = { ".m3u", ".m3u8", ".pls", ".asx", ".wax", ".wvx", ".xspf" };
        public static bool IsPlaylistPath(string p)
        {
            string e = "";
            try { e = Path.GetExtension(IsUrl(p) ? new Uri(p).AbsolutePath : p); } catch { }
            return Extensions.Contains(e, StringComparer.OrdinalIgnoreCase);
        }
        public static bool IsUrl(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            int k = s.IndexOf("://", StringComparison.Ordinal);
            return k > 1 && k < 12 && !s.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
        }

        public static string Download(string url, int maxBytes = 64 << 20)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }   // TLS 1.2 / 1.3
            catch { try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { } }
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "FFmpegForge/" + AppInfo.Version;
            req.Timeout = 30000; req.ReadWriteTimeout = 60000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var resp = req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                var buf = new byte[65536]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > maxBytes) throw new IOException("The list is too large."); }
                return Decode(ms.ToArray());
            }
        }

        static string Decode(byte[] b)
        {
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(b); } catch { return Encoding.GetEncoding(1252).GetString(b); }
        }

        /// The entries of a playlist file or URL; null when the text is an HLS stream (play the URL itself).
        public static List<MediaItem> Load(string pathOrUrl)
        {
            string text = IsUrl(pathOrUrl) ? Download(pathOrUrl) : Decode(File.ReadAllBytes(pathOrUrl));
            return Parse(text, pathOrUrl);
        }

        public static List<MediaItem> Parse(string text, string source)
        {
            string t = (text ?? "").TrimStart('﻿', ' ', '\t', '\r', '\n');
            if (t.Contains("#EXT-X-TARGETDURATION") || t.Contains("#EXT-X-STREAM-INF") || t.Contains("#EXT-X-MEDIA-SEQUENCE")) return null;   // HLS
            if (t.StartsWith("[playlist]", StringComparison.OrdinalIgnoreCase)) return ParsePls(t, source);
            if (t.StartsWith("<")) return t.IndexOf("<asx", StringComparison.OrdinalIgnoreCase) >= 0 ? ParseAsx(t, source) : ParseXspf(t, source);
            return ParseM3u(t, source);
        }

        static string Resolve(string entry, string source)
        {
            entry = entry.Trim();
            if (entry.Length == 0) return null;
            if (IsUrl(entry)) return entry;
            if (entry.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) { try { return new Uri(entry).LocalPath; } catch { return null; } }
            try
            {
                if (IsUrl(source)) return new Uri(new Uri(source), entry).ToString();
                if (Path.IsPathRooted(entry)) return entry;
                return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source)) ?? "", entry));
            }
            catch { return entry; }
        }

        static readonly Regex Attr = new Regex("([A-Za-z0-9-]+)=\"([^\"]*)\"", RegexOptions.Compiled);

        static List<MediaItem> ParseM3u(string t, string source)
        {
            var l = new List<MediaItem>();
            string title = null, group = null, logo = null;
            foreach (var raw in t.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = LastTopLevelComma(line);
                    title = comma >= 0 ? line.Substring(comma + 1).Trim() : null;
                    foreach (Match m in Attr.Matches(comma >= 0 ? line.Substring(0, comma) : line))
                    {
                        string k = m.Groups[1].Value.ToLowerInvariant();
                        if (k == "group-title") group = m.Groups[2].Value;
                        else if (k == "tvg-logo") logo = m.Groups[2].Value;
                        else if (k == "tvg-name" && string.IsNullOrEmpty(title)) title = m.Groups[2].Value;
                    }
                    continue;
                }
                if (line.StartsWith("#EXTGRP:", StringComparison.OrdinalIgnoreCase)) { group = line.Substring(8).Trim(); continue; }
                if (line.StartsWith("#")) continue;
                string url = Resolve(line, source);
                if (url != null) l.Add(new MediaItem(url, title, group) { Logo = logo });
                title = null; group = null; logo = null;
            }
            return l;
        }

        // the title follows the last comma that is not inside quotes
        static int LastTopLevelComma(string line)
        {
            bool q = false; int last = -1;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == '"') q = !q;
                else if (line[i] == ',' && !q) { last = i; break; }
            }
            return last;
        }

        static List<MediaItem> ParsePls(string t, string source)
        {
            var files = new SortedDictionary<int, MediaItem>();
            foreach (var raw in t.Split('\n'))
            {
                string line = raw.Trim(); int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                Match m = Regex.Match(k, @"^(File|Title)(\d+)$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                int n = int.Parse(m.Groups[2].Value);
                MediaItem it; if (!files.TryGetValue(n, out it)) files[n] = it = new MediaItem();
                if (m.Groups[1].Value.Equals("File", StringComparison.OrdinalIgnoreCase)) it.Url = Resolve(v, source); else it.Title = v;
            }
            return files.Values.Where(x => !string.IsNullOrEmpty(x.Url)).ToList();
        }

        static XmlDocument Xml(string t)
        {
            var d = new XmlDocument { XmlResolver = null };
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using (var r = XmlReader.Create(new StringReader(t), settings)) d.Load(r);
            return d;
        }

        // ASX (Windows Media): tag names are case-insensitive, so they are read in lower case
        static List<MediaItem> ParseAsx(string t, string source)
        {
            var l = new List<MediaItem>();
            XmlDocument d;
            try { d = Xml(Regex.Replace(t, @"<(/?)([A-Za-z]+)", m => "<" + m.Groups[1].Value + m.Groups[2].Value.ToLowerInvariant())); }
            catch { return l; }
            foreach (XmlNode e in d.GetElementsByTagName("entry"))
            {
                string title = null;
                foreach (XmlNode c in e.ChildNodes) if (c.Name == "title") title = c.InnerText.Trim();
                foreach (XmlNode c in e.ChildNodes)
                    if (c.Name == "ref" && c.Attributes != null)
                    {
                        var h = c.Attributes.Cast<XmlAttribute>().FirstOrDefault(a => a.Name.Equals("href", StringComparison.OrdinalIgnoreCase));
                        if (h != null) { string u = Resolve(h.Value, source); if (u != null) { l.Add(new MediaItem(u, title)); break; } }
                    }
            }
            foreach (XmlNode e in d.GetElementsByTagName("entryref"))
            {
                var h = e.Attributes != null ? e.Attributes.Cast<XmlAttribute>().FirstOrDefault(a => a.Name.Equals("href", StringComparison.OrdinalIgnoreCase)) : null;
                if (h != null) { string u = Resolve(h.Value, source); if (u != null) l.Add(new MediaItem(u)); }
            }
            return l;
        }

        static List<MediaItem> ParseXspf(string t, string source)
        {
            var l = new List<MediaItem>();
            XmlDocument d;
            try { d = Xml(t); } catch { return l; }
            foreach (XmlNode tr in d.GetElementsByTagName("track"))
            {
                string loc = null, title = null;
                foreach (XmlNode c in tr.ChildNodes) { if (c.LocalName == "location" && loc == null) loc = c.InnerText; if (c.LocalName == "title") title = c.InnerText; }
                string u = loc != null ? Resolve(Uri.UnescapeDataString(loc), source) : null;
                if (u != null) l.Add(new MediaItem(u, title));
            }
            return l;
        }

        /// Extended M3U of the queue (titles kept), UTF-8.
        public static void SaveM3u(string path, IEnumerable<MediaItem> items)
        {
            var sb = new StringBuilder("#EXTM3U\r\n");
            foreach (var it in items)
            {
                sb.Append("#EXTINF:-1");
                if (!string.IsNullOrEmpty(it.Group)) sb.Append(" group-title=\"" + it.Group.Replace("\"", "'") + "\"");
                if (!string.IsNullOrEmpty(it.Logo)) sb.Append(" tvg-logo=\"" + it.Logo.Replace("\"", "'") + "\"");
                sb.Append("," + (it.Title ?? (it.IsStream ? it.Url : Path.GetFileNameWithoutExtension(it.Url))) + "\r\n");
                sb.Append(it.Url + "\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
