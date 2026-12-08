using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    /// 4.1 Forge Toolbox back end: FFmpeg / ffprobe measurements and the commands of the toolbox tools
    /// (scenes, silences, crop, chapters, metadata, GIF / WebP / stickers, contact sheets, thumbnails,
    /// proxies, audio sync, VR / 3D, EXR / DPX, reports, broadcast compliance). Everything runs FFmpeg.
    public static class MiniJson
    {
        public static object Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length > 1048576) return null;
            try {
                var js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 24 };
                return Normalize(js.DeserializeObject(s));
            } catch { return null; }
        }
        static object Normalize(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null) return d.ToDictionary(x => x.Key, x => Normalize(x.Value));
            var a = o as object[];
            if (a != null) return a.Select(Normalize).ToList();
            return o;
        }

        public static string Write(object o, bool pretty = false) { var sb = new StringBuilder(); W(sb, o, pretty, 0); return sb.ToString(); }

        static void W(StringBuilder sb, object o, bool pretty, int lv)
        {
            string nl = pretty ? "\n" + new string(' ', (lv + 1) * 2) : "", end = pretty ? "\n" + new string(' ', lv * 2) : "";
            if (o == null) { sb.Append("null"); return; }
            if (o is string) { Str(sb, (string)o); return; }
            if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
            if (o is double || o is float) { double d = Convert.ToDouble(o); sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture)); return; }
            if (o is int || o is long || o is short || o is uint || o is ulong) { sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture)); return; }
            var d2 = o as System.Collections.IDictionary;
            if (d2 != null)
            {
                sb.Append('{'); bool first = true;
                foreach (System.Collections.DictionaryEntry kv in d2) { if (!first) sb.Append(','); first = false; sb.Append(nl); Str(sb, kv.Key.ToString()); sb.Append(pretty ? ": " : ":"); W(sb, kv.Value, pretty, lv + 1); }
                if (!first) sb.Append(end); sb.Append('}'); return;
            }
            var en = o as System.Collections.IEnumerable;
            if (en != null)
            {
                sb.Append('['); bool first = true;
                foreach (var x in en) { if (!first) sb.Append(','); first = false; sb.Append(nl); W(sb, x, pretty, lv + 1); }
                if (!first) sb.Append(end); sb.Append(']'); return;
            }
            Str(sb, o.ToString());
        }

        static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break; case '\\': sb.Append("\\\\"); break; case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break; case '\t': sb.Append("\\t"); break;
                    default: if (c < 32) sb.Append("\\u" + ((int)c).ToString("x4")); else sb.Append(c); break;
                }
            }
            sb.Append('"');
        }

        public static string Str(object d, string key) { var m = d as Dictionary<string, object>; object v; return m != null && m.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null; }
        public static double Num(object d, string key, double def) { var m = d as Dictionary<string, object>; object v; if (m != null && m.TryGetValue(key, out v) && v != null) { try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { } } return def; }
    }
}
