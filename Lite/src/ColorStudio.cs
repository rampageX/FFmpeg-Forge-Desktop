using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.1 Color Studio: one grade (wheels, curves, HSL, LUT, colour management / ACES, colour match).
    public class GradeSettings
    {
        public bool Enabled;
        public string Name = "A";
        /// Lift, Gamma, Gain, Offset: [wheel][R, G, B, master] (0 = neutral).
        public double[][] Wheels = { new double[4], new double[4], new double[4], new double[4] };
        public double Saturation = 1, Contrast = 1, Temperature;      // temperature -1 (cool) .. 1 (warm)
        public string CurveM = "", CurveR = "", CurveG = "", CurveB = "";   // FFmpeg curves points "x/y x/y"
        /// HSL: [band r, y, g, c, b, m][hue °, saturation -1..1, lightness -1..1]
        public double[][] Hsl = { new double[3], new double[3], new double[3], new double[3], new double[3], new double[3] };
        public string Lut;                 // .cube / .3dl / .dat / .m3d / .csp
        public string CmIn = "auto", CmOut = "auto";     // colour management (zscale)
        public int Aces;                   // 0 off, 1 built-in ACES (Hill fit RRT/ODT), 2 ACES through OpenColorIO
        public string OcioConfig, OcioIn, OcioOut, OcioDisplay, OcioView;   // OpenColorIO (baked into LUTs)
        public bool OcioOn;
        public string MatchLut;            // Auto Color Match (whole list)
        public int HdrMaxCll, HdrMaxFall;  // written into H.265 encodes when > 0

        public GradeSettings Clone()
        {
            var g = (GradeSettings)MemberwiseClone();
            g.Wheels = Wheels.Select(w => (double[])w.Clone()).ToArray();
            g.Hsl = Hsl.Select(w => (double[])w.Clone()).ToArray();
            return g;
        }

        public bool IsNeutral
        {
            get
            {
                return Wheels.All(w => w.All(v => Math.Abs(v) < 1e-6)) && Math.Abs(Saturation - 1) < 1e-6 && Math.Abs(Contrast - 1) < 1e-6 && Math.Abs(Temperature) < 1e-6 &&
                       string.IsNullOrEmpty(CurveM + CurveR + CurveG + CurveB) && Hsl.All(b => b.All(v => Math.Abs(v) < 1e-6)) && string.IsNullOrEmpty(Lut) &&
                       CmIn == "auto" && CmOut == "auto" && Aces == 0 && !OcioOn && string.IsNullOrEmpty(MatchLut);
            }
        }

        static string D(double[] a) { return string.Join(";", a.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture)).ToArray()); }
        static double[] P(string s, int n) { var o = new double[n]; var p = (s ?? "").Split(';'); for (int i = 0; i < n && i < p.Length; i++) double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out o[i]); return o; }

        public string Serialize()
        {
            var d = new Dictionary<string, string>
            {
                { "w0", D(Wheels[0]) }, { "w1", D(Wheels[1]) }, { "w2", D(Wheels[2]) }, { "w3", D(Wheels[3]) },
                { "sat", Saturation.ToString(CultureInfo.InvariantCulture) }, { "con", Contrast.ToString(CultureInfo.InvariantCulture) }, { "tmp", Temperature.ToString(CultureInfo.InvariantCulture) },
                { "cm", CurveM }, { "cr", CurveR }, { "cg", CurveG }, { "cb", CurveB }, { "lut", Lut ?? "" }, { "cmin", CmIn }, { "cmout", CmOut }, { "aces", Aces.ToString() },
                { "ocon", OcioOn ? "1" : "0" }, { "occ", OcioConfig ?? "" }, { "oci", OcioIn ?? "" }, { "oco", OcioOut ?? "" }, { "ocd", OcioDisplay ?? "" }, { "ocv", OcioView ?? "" },
                { "en", Enabled ? "1" : "0" }, { "name", Name }, { "cll", HdrMaxCll.ToString() }, { "fall", HdrMaxFall.ToString() }
            };
            for (int i = 0; i < 6; i++) d["h" + i] = D(Hsl[i]);
            return string.Join("|", d.Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value ?? "")).ToArray());
        }

        public static GradeSettings Parse(string s)
        {
            var g = new GradeSettings();
            if (string.IsNullOrEmpty(s)) return g;
            var d = new Dictionary<string, string>();
            foreach (var part in s.Split('|')) { int i = part.IndexOf('='); if (i > 0) d[part.Substring(0, i)] = Uri.UnescapeDataString(part.Substring(i + 1)); }
            Func<string, string> G = k => d.ContainsKey(k) ? d[k] : null;
            for (int i = 0; i < 4; i++) g.Wheels[i] = P(G("w" + i), 4);
            for (int i = 0; i < 6; i++) g.Hsl[i] = P(G("h" + i), 3);
            double v;
            if (double.TryParse(G("sat"), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) g.Saturation = v;
            if (double.TryParse(G("con"), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) g.Contrast = v;
            if (double.TryParse(G("tmp"), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) g.Temperature = v;
            g.CurveM = G("cm") ?? ""; g.CurveR = G("cr") ?? ""; g.CurveG = G("cg") ?? ""; g.CurveB = G("cb") ?? "";
            g.Lut = string.IsNullOrEmpty(G("lut")) ? null : G("lut");
            g.CmIn = G("cmin") ?? "auto"; g.CmOut = G("cmout") ?? "auto";
            int a; int.TryParse(G("aces"), out a); g.Aces = a;
            g.OcioOn = G("ocon") == "1"; g.OcioConfig = G("occ"); g.OcioIn = G("oci"); g.OcioOut = G("oco"); g.OcioDisplay = G("ocd"); g.OcioView = G("ocv");
            g.Enabled = G("en") == "1"; g.Name = G("name") ?? "A";
            int.TryParse(G("cll"), out g.HdrMaxCll); int.TryParse(G("fall"), out g.HdrMaxFall);
            return g;
        }
    }

    public static class ColorGrade
    {
        public static readonly string[] SpaceKeys = { "auto", "709", "srgb", "p3", "2020sdr", "pq", "hlg" };
        public static readonly string[] SpaceNames = { "As the file (no conversion)", "Rec.709 (HD video)", "sRGB", "Display P3 (D65)", "Rec.2020 SDR", "Rec.2020 PQ — HDR10", "Rec.2020 HLG" };
        public static readonly string[] BandNames = { "Reds", "Yellows", "Greens", "Cyans", "Blues", "Magentas" };
        static readonly string[] BandKeys = { "r", "y", "g", "c", "b", "m" };

        static string F(double v) { return v.ToString("0.#####", CultureInfo.InvariantCulture); }

        static void Space(string k, out string p, out string t, out string m)
        {
            switch (k)
            {
                case "srgb": p = "709"; t = "iec61966-2-1"; m = "709"; break;
                case "p3": p = "smpte432"; t = "iec61966-2-1"; m = "709"; break;
                case "2020sdr": p = "2020"; t = "709"; m = "2020_ncl"; break;
                case "pq": p = "2020"; t = "smpte2084"; m = "2020_ncl"; break;
                case "hlg": p = "2020"; t = "arib-std-b67"; m = "2020_ncl"; break;
                default: p = "709"; t = "709"; m = "709"; break;
            }
        }

        public static bool IsHdr(string k) { return k == "pq" || k == "hlg"; }

        /// Colour space of the file (from its transfer / size), as one of SpaceKeys.
        public static string SourceSpace(Job job)
        {
            string tr = job != null ? job.ColorTransfer ?? "" : "";
            if(tr.Contains("2084"))return "pq";
            if(tr.Contains("b67"))return "hlg";
            if(job!=null&&job.ColorPrimaries=="bt2020"&&job.ColorSpace=="bt2020nc")return "2020sdr";
            return tr.Contains("2020")?"2020sdr":"709";
        }

        /// Colour-management conversion between two spaces (zscale); HDR to SDR is tone mapped (Hable).
        public static string Convert(string from, string to, Job job)
        {
            if (to == "auto" || to == from) return null;
            if (from == "auto") { from = SourceSpace(job); if (from == to) return null; }
            string pi, ti, mi, po, to2, mo;
            Space(from, out pi, out ti, out mi); Space(to, out po, out to2, out mo);
            if (IsHdr(from) && !IsHdr(to))
                return "zscale=pin=" + pi + ":tin=" + ti + ":min=" + mi + ":t=linear:npl=100,format=gbrpf32le,zscale=p=" + po + ",tonemap=hable:desat=0,zscale=t=" + to2 + ":m=" + mo + ":r=tv,format=yuv444p16le";
            return "zscale=pin=" + pi + ":tin=" + ti + ":min=" + mi + ":p=" + po + ":t=" + to2 + ":m=" + mo + (IsHdr(to) ? ":npl=203" : "") + ",format=yuv444p16le";
        }

        static string Esc(string p) { return p.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'"); }

        // Conventional monitor display transform, separate from encoded pixels.
        public static string DisplaySdrChain(Job j,GradeSettings g,string chain){
            string space=g!=null&&g.Enabled&&g.CmOut!="auto"&&g.Aces==0&&!g.OcioOn?g.CmOut:SourceSpace(j);
            if(space!="2020sdr"||j==null||j.ColorTransfer!="bt709")return chain;
            string cv=Convert("2020sdr","709",j);
            return string.IsNullOrEmpty(chain)?cv:chain+","+cv;
        }
        /// The FFmpeg filter chain of a grade (null when neutral). lutDir: where ACES / OCIO LUTs are written.
        public static string Chain(GradeSettings g, Job job, string jobMatchLut, out string error)
        {
            error = null;
            if (g == null || !g.Enabled) return null;
            var c = new List<string>();
            string match = jobMatchLut ?? g.MatchLut;
            string acesOut = null;
            // colour management first (YUV → YUV with zscale), then the grade in RGB in the output space
            string srcKey = SourceSpace(job);
            string space = srcKey;
            if (g.Aces == 0 && !g.OcioOn && g.CmOut != "auto")
            {
                string from = g.CmIn == "auto" ? srcKey : g.CmIn;
                string conv = Convert(from, g.CmOut, job);
                if (conv != null) c.Add(conv);
                space = g.CmOut;
            }
            string mtx = space == "pq" || space == "hlg" || space == "2020sdr" ? "bt2020" : "bt709";
            c.Add("scale=in_color_matrix=" + mtx + ":in_range=auto,format=gbrp16le");
            if (!string.IsNullOrEmpty(match) && File.Exists(match)) c.Add("lut3d=file='" + Esc(match) + "':interp=tetrahedral");
            if (g.OcioOn)
            {
                // generic OpenColorIO transform: input space → output space / display-view (baked to a 65³ LUT)
                string lut = ColorTools.BakeOcio(g.OcioConfig, g.OcioIn, g.OcioOut, g.OcioDisplay, g.OcioView, out error);
                if (lut == null) return null;
                acesOut = "lut3d=file='" + Esc(lut) + "':interp=tetrahedral";
            }
            else if (g.Aces > 0)
            {
                if(g.Aces>2){error="Unknown ACES mode.";return null;}
                string idt, odt;
                if (!AcesLuts(g.Aces == 2, out idt, out odt, out error)) return null;
                c.Add("lut3d=file='" + Esc(idt) + "':interp=tetrahedral");
                acesOut = "lut3d=file='" + Esc(odt) + "':interp=tetrahedral";
            }
            int baseCount = c.Count;
            // Lift / Gamma / Gain / Offset (per channel + master): y = (gain·(x + lift·(1 − x)))^(1/gamma) + offset
            var w = g.Wheels;
            bool lgg = w.Any(a => a.Any(v => Math.Abs(v) > 1e-6)) || Math.Abs(g.Temperature) > 1e-6 || Math.Abs(g.Contrast - 1) > 1e-6;
            if (lgg)
            {
                var ex = new string[3];
                double[] temp = { 1 + 0.12 * g.Temperature, 1, 1 - 0.12 * g.Temperature };
                for (int ch = 0; ch < 3; ch++)
                {
                    double L = (w[0][ch] + w[0][3]) * 0.5, gam = Math.Pow(2, -(w[1][ch] + w[1][3]) * 1.5), G = (1 + w[2][ch]) * (1 + w[2][3]) * temp[ch], O = (w[3][ch] + w[3][3]) * 0.5, k = g.Contrast;
                    string x = "(val/maxval)";
                    string lifted = "clip(" + F(G) + "*(" + x + "+" + F(L) + "*(1-" + x + ")),0,1)";
                    string con = Math.Abs(k - 1) > 1e-6 ? "clip(0.5+" + F(k) + "*(" + lifted + "-0.5),0,1)" : lifted;
                    ex[ch] = "clip(maxval*(pow(" + con + "," + F(1 / gam) + ")+" + F(O) + "),0,maxval)";
                }
                c.Add("lutrgb=r='" + ex[0] + "':g='" + ex[1] + "':b='" + ex[2] + "'");
            }
            if (!string.IsNullOrEmpty((g.CurveM + g.CurveR + g.CurveG + g.CurveB).Trim()))
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(g.CurveM)) parts.Add("m='" + g.CurveM.Trim() + "'");
                if (!string.IsNullOrWhiteSpace(g.CurveR)) parts.Add("r='" + g.CurveR.Trim() + "'");
                if (!string.IsNullOrWhiteSpace(g.CurveG)) parts.Add("g='" + g.CurveG.Trim() + "'");
                if (!string.IsNullOrWhiteSpace(g.CurveB)) parts.Add("b='" + g.CurveB.Trim() + "'");
                c.Add("curves=" + string.Join(":", parts.ToArray()));
            }
            for (int i = 0; i < 6; i++)
            {
                var b = g.Hsl[i];
                if (Math.Abs(b[0]) < 1e-6 && Math.Abs(b[1]) < 1e-6 && Math.Abs(b[2]) < 1e-6) continue;
                c.Add("huesaturation=hue=" + F(b[0]) + ":saturation=" + F(b[1]) + ":intensity=" + F(b[2] * 0.5) + ":colors=" + BandKeys[i] + ":strength=1:lightness=1");
            }
            if (Math.Abs(g.Saturation - 1) > 1e-6) c.Add("huesaturation=saturation=" + F(Math.Max(-1, Math.Min(1, g.Saturation - 1))) + ":colors=a");
            if (!string.IsNullOrEmpty(g.Lut))
            {
                if (!File.Exists(g.Lut)) { error = "LUT not found: " + g.Lut; return null; }
                c.Add("lut3d=file='" + Esc(g.Lut) + "':interp=tetrahedral");
            }
            if (acesOut != null) c.Add(acesOut);
            if (c.Count == baseCount && acesOut == null && c.Count == (c[0].StartsWith("zscale") ? 2 : 1) && string.IsNullOrEmpty(match)) return c[0].StartsWith("zscale") ? c[0] : null;
            c.Add("scale=out_color_matrix=" + mtx + ":out_range=tv,format=yuv444p16le");
            return string.Join(",", c.ToArray());
        }

        // ------------------------------------------------------------------ LUTs
        public static string LutDir { get { string d = Path.Combine(Path.GetTempPath(), "FFmpegForge", "luts"); Directory.CreateDirectory(d); return d; } }

        public static void WriteCube(string path, int n, Func<double, double, double, double[]> f, string title)
        {
            var sb = new StringBuilder();
            sb.AppendLine("TITLE \"" + title + "\"");
            sb.AppendLine("# FFmpeg Forge Color Studio");
            sb.AppendLine("LUT_3D_SIZE " + n);
            for (int b = 0; b < n; b++)
                for (int gg = 0; gg < n; gg++)
                    for (int r = 0; r < n; r++)
                    {
                        var o = f(r / (double)(n - 1), gg / (double)(n - 1), b / (double)(n - 1));
                        sb.Append(Math.Max(0, Math.Min(1, o[0])).ToString("0.000000", CultureInfo.InvariantCulture)).Append(' ')
                          .Append(Math.Max(0, Math.Min(1, o[1])).ToString("0.000000", CultureInfo.InvariantCulture)).Append(' ')
                          .Append(Math.Max(0, Math.Min(1, o[2])).ToString("0.000000", CultureInfo.InvariantCulture)).Append('\n');
                    }
            File.WriteAllText(path, sb.ToString());
        }

        static double[] Mul(double[,] m, double[] v) { return new[] { m[0, 0] * v[0] + m[0, 1] * v[1] + m[0, 2] * v[2], m[1, 0] * v[0] + m[1, 1] * v[1] + m[1, 2] * v[2], m[2, 0] * v[0] + m[2, 1] * v[1] + m[2, 2] * v[2] }; }
        static readonly double[,] Rec709ToAp1 = { { 0.6130974, 0.3395231, 0.0473795 }, { 0.0701937, 0.9163539, 0.0134524 }, { 0.0206156, 0.1095698, 0.8698147 } };
        static readonly double[,] Ap1ToRec709 = { { 1.7050510, -0.6217921, -0.0832590 }, { -0.1302564, 1.1408047, -0.0105483 }, { -0.0240034, -0.1289690, 1.1529724 } };
        static readonly double[,] HillIn = { { 0.59719, 0.35458, 0.04823 }, { 0.07600, 0.90834, 0.01566 }, { 0.02840, 0.13383, 0.83777 } };
        static readonly double[,] HillOut = { { 1.60475, -0.53108, -0.07367 }, { -0.10208, 1.10813, -0.00605 }, { -0.00327, -0.07276, 1.07602 } };

        static double ToCct(double lin) { return lin <= 0.0078125 ? 10.5402377416545 * lin + 0.0729055341958355 : (Math.Log(Math.Max(lin, 1e-10), 2) + 9.72) / 17.52; }
        static double FromCct(double v) { return v <= 0.155251141552511 ? (v - 0.0729055341958355) / 10.5402377416545 : Math.Pow(2, v * 17.52 - 9.72); }

        // Generated LUTs belong to this process, not a shared persistent cache.
        // A second preview/encode cannot observe a partially generated pair.
        static readonly object AcesLock=new object();
        static string acesDir;
        static string acesIdt,acesOdt;
        /// ACES: input LUT (Rec.709 → ACEScct grading space) and output LUT (ACEScct → ACES RRT/ODT → Rec.709).
        /// Built in: ACES 1.x RRT + Rec.709 ODT approximated by Stephen Hill's fit; OCIO: baked from the ACES studio config.
        public static bool AcesLuts(bool ocio, out string idt, out string odt, out string error)
        {
            error = null;
            if (ocio)
            {
                // the grade happens on ACEScct values (log, inside the 0-1 range of the pipeline)
                idt = ColorTools.BakeOcio(ColorTools.StudioConfig, "Rec.1886 Rec.709 - Display", "ACEScct", null, null, out error);
                odt = idt == null ? null : ColorTools.BakeOcio(ColorTools.StudioConfig, "ACEScct", null, "Rec.1886 Rec.709 - Display", "ACES 1.0 - SDR Video", out error);
                return idt != null && odt != null;
            }
            lock(AcesLock){
            idt=odt=null;
            try{
            if(acesIdt!=null&&File.Exists(acesIdt)&&File.Exists(acesOdt)){idt=acesIdt;odt=acesOdt;return true;}
            if(acesDir==null){
                acesDir=Path.Combine(CacheStore.TempDir("generated-luts"),"aces-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(acesDir);
                AppDomain.CurrentDomain.ProcessExit+=(sender,e)=>{try{Directory.Delete(acesDir,true);}catch{}};
            }
            idt=Path.Combine(acesDir,"rec709_to_acescct.cube");
            odt=Path.Combine(acesDir,"acescct_to_rec709_hill.cube");
            string ti=idt+".tmp",to=odt+".tmp";
            try{
                File.Delete(idt);File.Delete(odt);
                File.Delete(ti);File.Delete(to);
                WriteCube(ti, 65, (r, g, b) =>
                {
                    var lin = new[] { Math.Pow(r, 2.4), Math.Pow(g, 2.4), Math.Pow(b, 2.4) };
                    var ap1 = Mul(Rec709ToAp1, lin);
                    return new[] { ToCct(ap1[0]), ToCct(ap1[1]), ToCct(ap1[2]) };
                }, "Rec.709 to ACEScct");
                WriteCube(to, 65, (r, g, b) =>
                {
                    var ap1 = new[] { FromCct(r), FromCct(g), FromCct(b) };
                    var lin = Mul(Ap1ToRec709, ap1);
                    var v = Mul(HillIn, lin);
                    for (int i = 0; i < 3; i++) { double x = v[i]; v[i] = (x * (x + 0.0245786) - 0.000090537) / (x * (0.983729 * x + 0.4329510) + 0.238081); }
                    v = Mul(HillOut, v);
                    return new[] { Math.Pow(Math.Max(0, Math.Min(1, v[0])), 1 / 2.4), Math.Pow(Math.Max(0, Math.Min(1, v[1])), 1 / 2.4), Math.Pow(Math.Max(0, Math.Min(1, v[2])), 1 / 2.4) };
                }, "ACEScct to ACES RRT/ODT Rec.709 (Hill fit)");
                File.Move(ti,idt);File.Move(to,odt);
                acesIdt=idt;acesOdt=odt;return true;
            }finally{try{File.Delete(ti);File.Delete(to);}catch{}}
            }catch(Exception ex){acesIdt=acesOdt=idt=odt=null;error="Built-in ACES LUT generation: "+ex.Message;return false;}
            }
        }

        static string Q(string x) { return "\"" + x + "\""; }

        /// Bakes a grade (wheels, curves, HSL, LUT, management) into a 64³ .cube LUT through a Hald CLUT image.
        public static string CreateLut(GradeSettings g, Job job, string path, out string error)
        {
            var gg = g.Clone(); gg.Enabled = true; gg.MatchLut = null;
            string chain = Chain(gg, job, null, out error);
            if (chain == null) { error = error ?? "The grade is neutral: nothing to bake."; return null; }
            var psi = new ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -f lavfi -i haldclutsrc=level=8 -frames:v 1 -vf " + Q(chain + ",format=rgb48le") + " -f rawvideo -")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            byte[] data;
            using (var p = Process.Start(psi))
            {
                var errT = p.StandardError.ReadToEndAsync();
                using (var ms = new MemoryStream()) { p.StandardOutput.BaseStream.CopyTo(ms); data = ms.ToArray(); }
                p.WaitForExit(60000);
                if (data.Length < 512 * 512 * 6) { error = "FFmpeg could not render the LUT. " + errT.Result.Trim(); return null; }
            }
            var sb = new StringBuilder();
            sb.AppendLine("TITLE \"" + Path.GetFileNameWithoutExtension(path) + "\"");
            sb.AppendLine("# Made with FFmpeg Forge Color Studio");
            sb.AppendLine("LUT_3D_SIZE 64");
            for (int i = 0; i < 64 * 64 * 64; i++)
            {
                int o = i * 6;
                for (int ch = 0; ch < 3; ch++)
                {
                    int v = data[o + ch * 2] | (data[o + ch * 2 + 1] << 8);
                    sb.Append((v / 65535.0).ToString("0.000000", CultureInfo.InvariantCulture)).Append(ch < 2 ? ' ' : '\n');
                }
            }
            File.WriteAllText(path, sb.ToString());
            return path;
        }

        // ------------------------------------------------------------------ frames & measurements
        /// One frame (graded with `chain`, or untouched when null) as 16-bit RGB at w × h.
        public static ushort[] Frame(string path, double at, string chain, int w, int h, out string error)
        {
            error = null;
            string vf = (string.IsNullOrEmpty(chain) ? "" : chain + ",") + "scale=" + w + ":" + h + ":flags=bicubic,format=rgb48le";
            var psi = new ProcessStartInfo(Runner.FFmpeg, "-hide_banner -nostdin -loglevel error -ss " + F(Math.Max(0, at)) + " -i " + Q(path) + " -map 0:v:0 -frames:v 1 -vf " + Q(vf) + " -f rawvideo -")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                var errT = p.StandardError.ReadToEndAsync();
                byte[] data;
                using (var ms = new MemoryStream()) { p.StandardOutput.BaseStream.CopyTo(ms); data = ms.ToArray(); }
                p.WaitForExit(60000);
                if (data.Length < w * h * 6) { error = errT.Result.Trim(); return null; }
                var o = new ushort[w * h * 3];
                Buffer.BlockCopy(data, 0, o, 0, o.Length * 2);
                return o;
            }
        }

        public static double PqToNits(double e)
        {
            const double m1 = 2610.0 / 16384, m2 = 2523.0 / 4096 * 128, c1 = 3424.0 / 4096, c2 = 2413.0 / 4096 * 32, c3 = 2392.0 / 4096 * 32;
            double p = Math.Pow(Math.Max(e, 0), 1 / m2);
            return 10000 * Math.Pow(Math.Max(p - c1, 0) / (c2 - c3 * p), 1 / m1);
        }

        public static double HlgToNits(double e)
        {
            const double a = 0.17883277, b = 0.28466892, c = 0.55991073;
            double l = e <= 0.5 ? e * e / 3 : (Math.Exp((e - c) / a) + b) / 12;
            return 1000 * Math.Pow(l, 1.2);
        }

        /// Linear light in nits of a code value (0-1) for a transfer ("pq", "hlg", SDR otherwise: BT.1886, 100 nits).
        public static double Nits(double e, string transfer)
        {
            if (transfer == "pq") return PqToNits(e);
            if (transfer == "hlg") return HlgToNits(e);
            return 100 * Math.Pow(Math.Max(0, e), 2.4);
        }

        public static string TransferOf(Job job, GradeSettings g)
        {
            if (g != null && g.Enabled && g.Aces == 0 && !g.OcioOn && g.CmOut != "auto") return IsHdr(g.CmOut) ? g.CmOut : "sdr";
            if (g != null && g.Enabled && (g.Aces > 0 || g.OcioOn)) return "sdr";
            string t = job != null ? job.ColorTransfer ?? "" : "";
            return t.Contains("2084") ? "pq" : t.Contains("b67") ? "hlg" : "sdr";
        }

        /// MaxCLL / MaxFALL (nits) of an HDR video, measured on `samples` frames spread over the file.
        public static bool MeasureHdr(Job job, int samples, Func<bool> cancel, Action<double> progress, out int maxCll, out int maxFall, out string error)
        {
            maxCll = maxFall = 0; error = null;
            string tr = TransferOf(job, null);
            if (tr == "sdr") { error = "This video is SDR (no PQ / HLG transfer): MaxCLL / MaxFALL apply to HDR10 videos."; return false; }
            int w = 480, h = Math.Max(2, (int)Math.Round(480.0 * job.Height / Math.Max(1, job.Width) / 2) * 2);
            double dur = job.Duration > 0 ? job.Duration : 10;
            var cll = new List<double>();
            double fall = 0;
            for (int i = 0; i < samples; i++)
            {
                if (cancel()) return false;
                var f = Frame(job.Path, dur * (i + 0.5) / samples, null, w, h, out error);
                if (f == null) continue;
                double sum = 0, mx = 0;
                for (int p = 0; p < w * h; p++)
                {
                    double m = Math.Max(f[p * 3], Math.Max(f[p * 3 + 1], f[p * 3 + 2])) / 65535.0;
                    double n = Nits(m, tr);
                    sum += n; if (n > mx) mx = n;
                }
                cll.Add(mx); fall = Math.Max(fall, sum / (w * h));
                if (progress != null) progress((i + 1) / (double)samples);
            }
            if (cll.Count == 0) { error = error ?? "No frame could be read."; return false; }
            maxCll = (int)Math.Round(cll.Max()); maxFall = (int)Math.Round(fall);
            return true;
        }

        // ------------------------------------------------------------------ Auto Color Match
        static void Lab(double r, double g, double b, out double L, out double A, out double B)
        {
            Func<double, double> lin = c => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            double R = lin(r), G = lin(g), Bb = lin(b);
            double X = (0.4124 * R + 0.3576 * G + 0.1805 * Bb) / 0.95047, Y = 0.2126 * R + 0.7152 * G + 0.0722 * Bb, Z = (0.0193 * R + 0.1192 * G + 0.9505 * Bb) / 1.08883;
            Func<double, double> f = t => t > 0.008856 ? Math.Pow(t, 1 / 3.0) : 7.787 * t + 16 / 116.0;
            L = 116 * f(Y) - 16; A = 500 * (f(X) - f(Y)); B = 200 * (f(Y) - f(Z));
        }

        static void Rgb(double L, double A, double B, out double r, out double g, out double b)
        {
            double fy = (L + 16) / 116, fx = fy + A / 500, fz = fy - B / 200;
            Func<double, double> fi = t => t * t * t > 0.008856 ? t * t * t : (t - 16 / 116.0) / 7.787;
            double X = fi(fx) * 0.95047, Y = fi(fy), Z = fi(fz) * 1.08883;
            double R = 3.2406 * X - 1.5372 * Y - 0.4986 * Z, G = -0.9689 * X + 1.8758 * Y + 0.0415 * Z, Bb = 0.0557 * X - 0.2040 * Y + 1.0570 * Z;
            Func<double, double> gm = c => { c = Math.Max(0, Math.Min(1, c)); return c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055; };
            r = gm(R); g = gm(G); b = gm(Bb);
        }

        public class Stats { public double[] Mean = new double[3], Std = new double[3]; }

        /// Lab mean / standard deviation over a few frames of a video (or one picture).
        public static Stats Measure(string path, double duration, int frames, out string error)
        {
            error = null;
            var acc = new List<double[]>();
            int w = 160, h = 90;
            for (int i = 0; i < frames; i++)
            {
                double at = duration > 0 ? duration * (i + 0.5) / frames : 0;
                var f = Frame(path, at, null, w, h, out error);
                if (f == null) continue;
                for (int p = 0; p < w * h; p++)
                {
                    double L, A, B; Lab(f[p * 3] / 65535.0, f[p * 3 + 1] / 65535.0, f[p * 3 + 2] / 65535.0, out L, out A, out B);
                    acc.Add(new[] { L, A, B });
                }
                if (duration <= 0) break;
            }
            if (acc.Count == 0) { error = error ?? "No frame could be read."; return null; }
            var s = new Stats();
            for (int c = 0; c < 3; c++)
            {
                double m = acc.Average(v => v[c]);
                s.Mean[c] = m; s.Std[c] = Math.Sqrt(acc.Average(v => (v[c] - m) * (v[c] - m))) + 1e-6;
            }
            return s;
        }

        /// .cube LUT that moves the colours of `src` towards `refs` (Reinhard transfer in Lab, 80 % strength).
        public static string MatchLut(Stats src, Stats refs, string name, double strength = 0.8)
        {
            string path = Path.Combine(LutDir, "match_" + name + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".cube");
            WriteCube(path, 33, (r, g, b) =>
            {
                double L, A, B; Lab(r, g, b, out L, out A, out B);
                var v = new[] { L, A, B };
                for (int c = 0; c < 3; c++)
                {
                    double t = (v[c] - src.Mean[c]) * Math.Min(3, refs.Std[c] / src.Std[c]) + refs.Mean[c];
                    v[c] = v[c] + strength * (t - v[c]);
                }
                double R, G, Bb; Rgb(v[0], v[1], v[2], out R, out G, out Bb);
                return new[] { R, G, Bb };
            }, "Auto Color Match");
            return path;
        }
    }

    /// 4.1: external colour / HDR tools installed on request: OpenColorIO (Python, own environment), hdr10plus_tool.
    public static class ColorTools
    {
        public static string Root
        {
            get
            {
                if (AppPaths.Portable) return Path.Combine(AppPaths.AppDir, "Tools");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "Tools");
            }
        }

        public const string StudioConfig="ocio://studio-config-v2.2.0_aces-v1.3_ocio-v2.4";
        public static string Python
        {
            get
            {
                string p=Path.Combine(Root,"ocio-venv","Scripts","python.exe");
                return File.Exists(p)?p:null;
            }
        }

        public static bool OcioReady
        {
            get
            {
                return Python!=null&&Directory.Exists(Path.Combine(Root,"ocio-venv","Lib","site-packages","PyOpenColorIO"));
            }
        }

        public static string Hdr10Plus
        {
            get
            {
                foreach (var n in new[] { "hdr10plus_tool.exe", "hdr10plus_tool" })
                {
                    string p = Path.Combine(Root, n); if (File.Exists(p)) return p;
                    p = Path.Combine(AppPaths.AppDir, n); if (File.Exists(p)) return p;
                }
                return null;
            }
        }

        static string Q(string x)
        {
            var sb = new StringBuilder("\""); int bs = 0;
            foreach (char c in x ?? "")
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append(c); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(c);
            }
            sb.Append('\\', bs * 2); sb.Append('"'); return sb.ToString();
        }

        static readonly object OcioLock=new object();
        static string ocioDir;
        static string Script()
        {
            if(ocioDir==null){
                ocioDir=Path.Combine(CacheStore.TempDir("generated-luts"),"ocio-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(ocioDir);
                AppDomain.CurrentDomain.ProcessExit+=(sender,e)=>{try{Directory.Delete(ocioDir,true);}catch{}};
            }
            string p=Path.Combine(ocioDir,"forge_ocio.py");
            using(var stream=typeof(ColorTools).Assembly.GetManifestResourceStream("forge_ocio.py"))
            using(var reader=new StreamReader(stream,Encoding.UTF8))
                File.WriteAllText(p,reader.ReadToEnd().Replace("\r\n","\n"),new UTF8Encoding(false));
            return p;
        }
        static string RunPy(string args,out string error)
        {
            error=null;
            if(!OcioReady){error="Install OpenColorIO 2.4.2 in Tools/ocio-venv (see docs/OCIO.md). No automatic install.";return null;}
            try{
                string script=Script();
                var psi=new ProcessStartInfo(Python,"-I -B -u "+Q(script)+" "+args)
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,WorkingDirectory=ocioDir};
                foreach(string k in psi.EnvironmentVariables.Keys.Cast<string>().Where(k=>k.StartsWith("OCIO",StringComparison.OrdinalIgnoreCase)).ToArray())
                    psi.EnvironmentVariables.Remove(k);
                using(var proc=Process.Start(psi)){
                    var err=proc.StandardError.ReadToEndAsync();var output=proc.StandardOutput.ReadToEndAsync();
                    if(!proc.WaitForExit(120000)){try{proc.Kill();}catch{}proc.WaitForExit();error="OpenColorIO timed out.";return null;}
                    if(proc.ExitCode!=0){error="OpenColorIO: "+err.Result.Trim();return null;}
                    return output.Result;
                }
            }catch(Exception ex){error="OpenColorIO: "+ex.Message;return null;}
        }
        public static bool BuiltinConfig(string config){return config==StudioConfig||config=="ocio://studio-config-latest";}
        public static bool ExternalConfig(string config){return !String.IsNullOrEmpty(config)&&!BuiltinConfig(config);}
        static string LocalConfig(string config,out string error){
            error=null;
            if(BuiltinConfig(config))return StudioConfig;
            try{
                if(String.IsNullOrEmpty(config)||!String.Equals(Path.GetExtension(config),".ocio",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Select a local .ocio configuration.");
                string path=AdvancedRecovery.RequireLocalResource(config);
                var info=new FileInfo(path);
                if(info.Length<1||info.Length>8*1024*1024)throw new InvalidOperationException("Invalid local OCIO configuration size.");
                return path;
            }catch(Exception ex){error=ex.Message;return null;}
        }
        static bool Token(string s){return !string.IsNullOrWhiteSpace(s)&&s.Length<=256&&s.IndexOfAny(new[]{'\r','\n','\0','|'})<0;}
        public static List<string> List(string config,out string error)
        {
            lock(OcioLock){
                string selected=LocalConfig(config,out error);if(selected==null)return null;
                string o=RunPy("-config "+Q(selected)+" -list",out error);
                return o==null?null:o.Split('\n').Select(l=>l.Trim()).Where(l=>l.StartsWith("cs:")||l.StartsWith("dv:")).ToList();
            }
        }
        static readonly Dictionary<Tuple<string,string,string,string,string>,string> baked=new Dictionary<Tuple<string,string,string,string,string>,string>();
        public static string BakeOcio(string config,string inSpace,string outSpace,string display,string view,out string error)
        {
            lock(OcioLock){
                error=null;
                string selected=LocalConfig(config,out error);if(selected==null)return null;
                bool toSpace=Token(outSpace)&&string.IsNullOrEmpty(display)&&string.IsNullOrEmpty(view);
                bool toView=string.IsNullOrEmpty(outSpace)&&Token(display)&&Token(view);
                if(!Token(inSpace)||(!toSpace&&!toView)){error="OpenColorIO: choose exactly one output colour space or display/view.";return null;}
                if(!OcioReady){error="Install OpenColorIO 2.4.2 in Tools/ocio-venv.";return null;}
                string identity=selected;
                if(!BuiltinConfig(selected)){try{using(var sha=System.Security.Cryptography.SHA256.Create())using(var stream=File.OpenRead(selected))identity+=":"+BitConverter.ToString(sha.ComputeHash(stream));}catch(Exception ex){error=ex.Message;return null;}}
                var key=Tuple.Create(identity,inSpace,outSpace??"",display??"",view??"");string cached;
                if(baked.TryGetValue(key,out cached)&&File.Exists(cached))return cached;
                string temp=null;
                try{
                    Script();string path=Path.Combine(ocioDir,Guid.NewGuid().ToString("N")+".cube");
                    temp=path+".tmp";
                    string args="-config "+Q(selected)+" -in "+Q(inSpace)+(toSpace?" -out "+Q(outSpace):" -display "+Q(display)+" -view "+Q(view))+" -size 65 -o "+Q(temp);
                    if(RunPy(args,out error)==null||!File.Exists(temp)){error=error??"OpenColorIO did not produce a validated LUT.";return null;}
                    File.Move(temp,path);baked[key]=path;return path;
                }catch(Exception ex){error="OpenColorIO LUT bake: "+ex.Message;return null;}
                finally{if(temp!=null)try{File.Delete(temp);}catch{}}
            }
        }
    }
}
