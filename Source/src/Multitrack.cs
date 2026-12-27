using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    // ====================================================================== model
    public class MtClip
    {
        public string Path; public int Track;
        public double Start, In, Out, SrcDur;
        public bool HasVideo, HasAudio, Picture, MuteAudio;
        public string Trans = "none"; public double TransDur = 1, FadeOut;
        public bool Smooth;                                       // keyframe interpolation: smooth (ease in / out) or linear
        public Dictionary<string, List<double[]>> Kf = new Dictionary<string, List<double[]>>();
        public List<ClipFx> Fxs = new List<ClipFx>();           // 5.0 Forge Studio: effects of the clip, in order
        public double Len { get { return Math.Max(0.04, Out - In); } }
        public double End { get { return Start + Len; } }
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
        public MtClip Copy() { var c = (MtClip)MemberwiseClone(); c.Kf = Kf.ToDictionary(k => k.Key, k => k.Value.Select(v => (double[])v.Clone()).ToList()); c.Fxs = Fxs.Select(f => f.Copy()).ToList(); return c; }
    }

    public class MtTrack { public bool Video; public string Name; public bool Mute; public double Gain = 1; }

    public class MtProject
    {
        public List<MtTrack> Tracks = new List<MtTrack>();
        public List<MtClip> Clips = new List<MtClip>();
        public int W = 1920, H = 1080; public string Fps = "25";
        public double Duration { get { return Clips.Count == 0 ? 0 : Clips.Max(c => c.End); } }

        public static readonly string[] Props = { "opacity", "scale", "x", "y", "volume" };
        public static readonly double[] PropDef = { 1, 1, 0, 0, 1 };
        public static readonly string[] Transitions = { "none", "dissolve", "fade from black", "fade from white", "wipe left", "wipe right", "wipe up", "wipe down", "slide from left", "slide from right", "slide from top", "slide from bottom", "circle open", "zoom in", "diagonal wipe" };

        public string Save()
        {
            var root = new Dictionary<string, object> { { "w", W }, { "h", H }, { "fps", Fps } };
            root["tracks"] = Tracks.Select(t => (object)new Dictionary<string, object> { { "video", t.Video }, { "name", t.Name }, { "mute", t.Mute }, { "gain", t.Gain } }).ToList();
            root["clips"] = Clips.Select(c => (object)new Dictionary<string, object> {
                { "path", c.Path }, { "track", c.Track }, { "start", c.Start }, { "in", c.In }, { "out", c.Out }, { "srcdur", c.SrcDur }, { "video", c.HasVideo }, { "audio", c.HasAudio },
                { "picture", c.Picture }, { "mute", c.MuteAudio }, { "trans", c.Trans }, { "transdur", c.TransDur }, { "fadeout", c.FadeOut }, { "smooth", c.Smooth }, { "fx", c.Fxs.Select(f => (object)f.Write()).ToList() },
                { "kf", c.Kf.ToDictionary(k => k.Key, k => (object)k.Value.Select(v => (object)new List<object> { v[0], v[1] }).ToList()) } }).ToList();
            return MiniJson.Write(root, true);
        }

        public static MtProject Load(string json)
        {
            var d = MiniJson.Parse(json) as Dictionary<string, object>;
            if (d == null) return null;
            var p = new MtProject { W = (int)MiniJson.Num(d, "w", 1920), H = (int)MiniJson.Num(d, "h", 1080), Fps = MiniJson.Str(d, "fps") ?? "25" };
            foreach (Dictionary<string, object> t in (List<object>)d["tracks"]) p.Tracks.Add(new MtTrack { Video = (bool)t["video"], Name = MiniJson.Str(t, "name"), Mute = (bool)t["mute"], Gain = MiniJson.Num(t, "gain", 1) });
            foreach (Dictionary<string, object> c in (List<object>)d["clips"])
            {
                var x = new MtClip { Path = MiniJson.Str(c, "path"), Track = (int)MiniJson.Num(c, "track", 0), Start = MiniJson.Num(c, "start", 0), In = MiniJson.Num(c, "in", 0), Out = MiniJson.Num(c, "out", 1), SrcDur = MiniJson.Num(c, "srcdur", 1),
                    HasVideo = (bool)c["video"], HasAudio = (bool)c["audio"], Picture = (bool)c["picture"], MuteAudio = (bool)c["mute"], Trans = MiniJson.Str(c, "trans") ?? "none", TransDur = MiniJson.Num(c, "transdur", 1), FadeOut = MiniJson.Num(c, "fadeout", 0), Smooth = c.ContainsKey("smooth") && (bool)c["smooth"] };
                var kf = c["kf"] as Dictionary<string, object>;
                if (kf != null) foreach (var kv in kf) x.Kf[kv.Key] = ((List<object>)kv.Value).Select(v => { var l = (List<object>)v; return new[] { Convert.ToDouble(l[0]), Convert.ToDouble(l[1]) }; }).ToList();
                object fx; if (c.TryGetValue("fx", out fx) && fx is List<object>) foreach (var f in (List<object>)fx) { var q = ClipFx.Parse(f); if (q != null) x.Fxs.Add(q); }
                p.Clips.Add(x);
            }
            return p;
        }

        public double FpsValue { get { var a = Fps.Split('/'); return a.Length == 2 ? Fx.D(a[0]) / Fx.D(a[1]) : Fx.D(Fps); } }

        // ------------------------------------------------------------------ render graph
        /// Keyframes → FFmpeg expression of time variable tv (clip-local seconds = tv + shift).
        public static string KfExpr(MtClip c, string prop, string tv, double shift)
        {
            int pi = Array.IndexOf(Props, prop);
            List<double[]> k;
            if (!c.Kf.TryGetValue(prop, out k) || k.Count == 0) return Fx.F(PropDef[pi]);
            var l = k.OrderBy(x => x[0]).ToList();
            if (l.Count == 1) return Fx.F(l[0][1]);
            string T = "(" + tv + (shift != 0 ? "+" + Fx.F(shift) : "") + ")";
            string e = Fx.F(l[l.Count - 1][1]);
            for (int i = l.Count - 2; i >= 0; i--)
            {
                double t0 = l[i][0], t1 = l[i + 1][0], v0 = l[i][1], v1 = l[i + 1][1];
                string u = "clip((" + T + "-" + Fx.F(t0) + ")/" + Fx.F(Math.Max(1e-3, t1 - t0)) + ",0,1)";
                if (c.Smooth) u = "(" + u + "*" + u + "*(3-2*" + u + "))";
                string seg = Fx.F(v0) + "+(" + Fx.F(v1 - v0) + ")*" + u;
                e = "if(lt(" + T + "," + Fx.F(t1) + ")," + seg + "," + e + ")";
            }
            return "if(lt(" + T + "," + Fx.F(l[0][0]) + ")," + Fx.F(l[0][1]) + "," + e + ")";
        }

        static bool Animated(MtClip c, string p) { List<double[]> k; return c.Kf.TryGetValue(p, out k) && k.Count > 1; }
        static double Const(MtClip c, string p) { List<double[]> k; int i = Array.IndexOf(Props, p); return c.Kf.TryGetValue(p, out k) && k.Count > 0 ? k[0][1] : PropDef[i]; }

        /// FFmpeg arguments rendering the timeline window [a, b] (export: 0 → duration; preview: one frame).
        public string Args(double a, double b, string encoder, string outPath, bool preview)
        {
            double fps = FpsValue; if (double.IsNaN(fps) || fps <= 0) fps = 25;
            var ins = new StringBuilder(); var fc = new StringBuilder();
            int n = 0;
            var vids = new List<KeyValuePair<int, string>>();      // layer order, label
            var auds = new List<string>();
            double len = Math.Max(1 / fps, b - a);
            fc.Append("color=c=black:s=" + W + "x" + H + ":r=" + Fps + ":d=" + Fx.F(len + 1 / fps) + ",format=yuv420p[base];");
            // composite order: the last video track of the list is the bottom layer; inside a track, later clips are on top
            var order = Clips.Where(c => c.End > a && c.Start < b && c.Track < Tracks.Count)
                             .OrderByDescending(c => c.Track).ThenBy(c => c.Start).ToList();
            foreach (var c in order)
            {
                var tr = Tracks[c.Track];
                double shift = Math.Max(0, a - c.Start);
                double s1 = Math.Max(c.Start, a) - a, vis = Math.Min(c.End, b) - Math.Max(c.Start, a);
                if (vis <= 0) continue;
                bool wantV = tr.Video && c.HasVideo, wantA = !preview && c.HasAudio && !c.MuteAudio && !tr.Mute;
                if (!wantV && !wantA) continue;
                if (c.Picture) ins.Append("-loop 1 -framerate " + Fps + " -t " + Fx.F(vis + 1 / fps) + " -i " + Fx.Q(c.Path) + " ");
                else ins.Append("-ss " + Fx.F(c.In + shift) + " -t " + Fx.F(vis + (preview ? 0.5 : 1 / fps)) + " -i " + Fx.Q(c.Path) + " ");
                int i = n++;
                if (wantV)
                {
                    var v = new StringBuilder("[" + i + ":v:0]setpts=PTS-STARTPTS,fps=" + Fps + ",scale=" + W + ":" + H + ":force_original_aspect_ratio=decrease,setsar=1" + StudioFx.VideoChain(c, "e" + i, W) + ",format=yuva420p");
                    // opacity + transition: alpha multiplied in geq (only while it changes)
                    string alpha = null; string enable = null;
                    double td = Math.Min(c.TransDur, c.Len);
                    string tt = "(T+" + Fx.F(shift) + ")";
                    string tw = "clip(" + tt + "/" + Fx.F(Math.Max(0.04, td)) + ",0,1)";
                    if (c.Trans == "dissolve") alpha = tw;
                    else if (c.Trans == "wipe left") alpha = "lte(X,W*" + tw + ")";
                    else if (c.Trans == "wipe right") alpha = "gte(X,W*(1-" + tw + "))";
                    else if (c.Trans == "wipe down") alpha = "lte(Y,H*" + tw + ")";
                    else if (c.Trans == "wipe up") alpha = "gte(Y,H*(1-" + tw + "))";
                    else if (c.Trans == "circle open") alpha = "lte(hypot(X-W/2,Y-H/2),hypot(W/2,H/2)*" + tw + ")";
                    else if (c.Trans == "diagonal wipe") alpha = "lte(X/W+Y/H,2*" + tw + ")";
                    if (alpha != null && shift < td) enable = "lt(t," + Fx.F(td - shift + 0.001) + ")";
                    else alpha = null;
                    string op = Animated(c, "opacity") ? KfExpr(c, "opacity", "T", shift) : null;
                    double opc = Const(c, "opacity");
                    if (op != null)
                    {
                        string a2 = alpha != null ? "(" + alpha + ")*(" + op + ")" : op;
                        v.Append(",geq=lum='lum(X,Y)':cb='cb(X,Y)':cr='cr(X,Y)':a='alpha(X,Y)*" + a2 + "'");
                    }
                    else
                    {
                        if (alpha != null) v.Append(",geq=lum='lum(X,Y)':cb='cb(X,Y)':cr='cr(X,Y)':a='alpha(X,Y)*" + alpha + "':enable='" + enable + "'");
                        if (opc < 0.999) v.Append(",colorchannelmixer=aa=" + Fx.F(Math.Max(0, opc)));
                    }
                    if ((c.Trans == "fade from black" || c.Trans == "fade from white") && shift < td) v.Append(",fade=t=in:st=0:d=" + Fx.F(td - shift) + (c.Trans.EndsWith("white") ? ":color=white" : ""));
                    if (c.FadeOut > 0 && c.End <= b + 0.001) v.Append(",fade=t=out:st=" + Fx.F(Math.Max(0, vis - c.FadeOut)) + ":d=" + Fx.F(Math.Min(c.FadeOut, vis)));
                    // scale: animated (per frame) or constant; "zoom in" transition scales 0.6 → 1
                    string sc = Animated(c, "scale") ? KfExpr(c, "scale", "t", shift) : (Math.Abs(Const(c, "scale") - 1) > 0.001 ? Fx.F(Const(c, "scale")) : null);
                    if (c.Trans == "zoom in" && shift < td) sc = (sc ?? "1") + "*(0.6+0.4*clip((t+" + Fx.F(shift) + ")/" + Fx.F(td) + ",0,1))";
                    if (sc != null) v.Append(",scale=w='max(2,trunc(iw*(" + sc + ")/2)*2)':h='max(2,trunc(ih*(" + sc + ")/2)*2)':eval=frame");
                    if (c.Trans == "zoom in" && shift < td && op == null && alpha == null) v.Append(",fade=t=in:st=0:d=" + Fx.F((td - shift) * 0.6) + ":alpha=1");
                    v.Append(",setpts=PTS+" + Fx.F(s1) + "/TB[v" + i + "];");
                    fc.Append(v);
                    // position: centre + x / y keyframes (+ slide transitions)
                    string lt = "(t-" + Fx.F(s1) + ")";
                    string xe = "(W-w)/2+(" + KfExpr(c, "x", lt, shift) + ")", ye = "(H-h)/2+(" + KfExpr(c, "y", lt, shift) + ")";
                    string slide = "(1-clip((" + lt + "+" + Fx.F(shift) + ")/" + Fx.F(Math.Max(0.04, td)) + ",0,1))";
                    if (c.Trans == "slide from left") xe += "-W*" + slide;
                    if (c.Trans == "slide from right") xe += "+W*" + slide;
                    if (c.Trans == "slide from top") ye += "-H*" + slide;
                    if (c.Trans == "slide from bottom") ye += "+H*" + slide;
                    vids.Add(new KeyValuePair<int, string>(vids.Count, "[v" + i + "]overlay=x='" + xe + "':y='" + ye + "':eval=frame:eof_action=pass:enable='between(t," + Fx.F(s1) + "," + Fx.F(s1 + vis) + ")'"));
                }
                if (wantA && !c.Picture)
                {
                    var au = new StringBuilder("[" + i + ":a:0]asetpts=PTS-STARTPTS,aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts=stereo" + StudioFx.AudioChain(c));
                    string vol = Animated(c, "volume") ? KfExpr(c, "volume", "t", shift) : Fx.F(Const(c, "volume"));
                    double g = tr.Gain;
                    if (vol != "1" || Math.Abs(g - 1) > 0.001) au.Append(",volume=volume='" + vol + (Math.Abs(g - 1) > 0.001 ? "*" + Fx.F(g) : "") + "':eval=frame");
                    if (c.Trans != "none" && shift < c.TransDur) au.Append(",afade=t=in:st=0:d=" + Fx.F(Math.Max(0.02, c.TransDur - shift)));
                    if (c.FadeOut > 0 && c.End <= b + 0.001) au.Append(",afade=t=out:st=" + Fx.F(Math.Max(0, vis - c.FadeOut)) + ":d=" + Fx.F(Math.Min(c.FadeOut, vis)));
                    au.Append(",atrim=0:" + Fx.F(vis) + ",adelay=" + (long)Math.Round(s1 * 1000) + ":all=1[a" + i + "];");
                    fc.Append(au); auds.Add("[a" + i + "]");
                }
            }
            string last = "[base]";
            int k2 = 0;
            foreach (var v in vids) { string lbl = "[o" + k2++ + "]"; fc.Append(last + v.Value + lbl + ";"); last = lbl; }
            fc.Append(last + "trim=duration=" + Fx.F(len) + ",format=yuv420p[vout]");
            if (!preview)
            {
                if (auds.Count == 0) fc.Append(";anullsrc=r=48000:cl=stereo,atrim=0:" + Fx.F(len) + "[aout]");
                else fc.Append(";" + string.Join("", auds.ToArray()) + (auds.Count > 1 ? "amix=inputs=" + auds.Count + ":normalize=0:dropout_transition=0," : "anull,") + "apad,atrim=0:" + Fx.F(len) + "[aout]");
            }
            string script = Fx.Temp("multitrack", ".txt");
            File.WriteAllText(script, fc.ToString());
            if (preview) return ins + Fx.GraphFile(script) + " -map \"[vout]\" -frames:v 1 -update 1 " + Fx.Q(outPath);
            return ins + Fx.GraphFile(script) + " -map \"[vout]\" -map \"[aout]\" " + encoder + " -t " + Fx.F(len) + " " + Fx.Q(outPath);
        }
    }

    // ====================================================================== timeline control
    public class MtTimeline : Control
    {
        public MtProject P;
        public double Playhead, PxPerSec = 40, Scroll;
        public MtClip Selected;
        public bool Snap = true;
        public event EventHandler PlayheadChanged, SelectionChanged, Edited, Editing;      // Editing: before a drag changes something (5.0 history)
        public Func<MtClip, double, Image> Thumb; public Func<MtClip, float[]> Wave;       // 5.0: pictures and sound wave inside the clips
        bool told;
        int HeadW { get { return Theme.S(110); } }
        int RulerH { get { return Theme.S(26); } }
        int TrackH { get { return Theme.S(58); } }
        string mode; MtClip dragClip; double grabT, origStart, origIn, origOut; int origTrack;

        public MtTimeline() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); BackColor = Theme.Card; AllowDrop = true; }

        double TimeAt(int x) { return Math.Max(0, (x - HeadW) / PxPerSec + Scroll); }
        float X(double t) { return (float)(HeadW + (t - Scroll) * PxPerSec); }
        int TrackAt(int y) { return (y - RulerH) / TrackH; }
        RectangleF ClipRect(MtClip c) { return new RectangleF(X(c.Start), RulerH + c.Track * TrackH + 3, (float)(c.Len * PxPerSec), TrackH - 6); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor);
            if (P == null) return;
            using (var f = new Font("Segoe UI", 8f))
            {
                // ruler
                using (var b = new SolidBrush(Theme.Side)) g.FillRectangle(b, 0, 0, Width, RulerH);
                double step = PxPerSec >= 80 ? 1 : PxPerSec >= 30 ? 5 : PxPerSec >= 8 ? 10 : PxPerSec >= 3 ? 30 : 60;
                for (double t = Math.Floor(Scroll / step) * step; X(t) < Width; t += step)
                {
                    if (X(t) < HeadW) continue;
                    using (var p = new Pen(Theme.Border)) g.DrawLine(p, X(t), RulerH - 8, X(t), Height);
                    TextRenderer.DrawText(g, Fx.Time(t, false).Substring(t >= 3600 ? 0 : 3), f, new Point((int)X(t) + 3, Theme.S(5)), Theme.Muted);
                }
                // tracks
                for (int i = 0; i < P.Tracks.Count; i++)
                {
                    var tr = P.Tracks[i]; int y = RulerH + i * TrackH;
                    using (var b = new SolidBrush(i % 2 == 0 ? Theme.Card : Color.FromArgb(Theme.Card.R + 6, Theme.Card.G + 6, Theme.Card.B + 6))) g.FillRectangle(b, HeadW, y, Width - HeadW, TrackH);
                    using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, 0, y, HeadW, TrackH);
                    using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, y + TrackH - 1, Width, y + TrackH - 1);
                    TextRenderer.DrawText(g, tr.Name, new Font("Segoe UI Semibold", 9f), new Point(Theme.S(10), y + Theme.S(8)), tr.Video ? Theme.Cyan : Theme.Success);
                    TextRenderer.DrawText(g, tr.Mute ? "muted" : (tr.Video ? "video" : "audio") + (tr.Gain != 1 ? " " + (20 * Math.Log10(Math.Max(1e-3, tr.Gain))).ToString("+0;-0") + " dB" : ""), f, new Point(Theme.S(10), y + Theme.S(30)), tr.Mute ? Theme.Accent1 : Theme.Muted);
                }
                g.SetClip(new Rectangle(HeadW, RulerH, Width - HeadW, Height - RulerH));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var c in P.Clips)
                {
                    var r = ClipRect(c);
                    if (r.Right < HeadW || r.X > Width) continue;
                    bool vid = P.Tracks[Math.Min(c.Track, P.Tracks.Count - 1)].Video;
                    Color col = c.Picture ? Color.FromArgb(150, 110, 210) : vid ? Color.FromArgb(37, 99, 160) : Color.FromArgb(30, 130, 90);
                    using (var path = Theme.Round(r, 5)) using (var b = new SolidBrush(col)) g.FillPath(b, path);
                    if (Thumb != null && vid && r.Width > 30)
                    {
                        float th = r.Height - 20, tw = th * 16 / 9; if (th > 14) for (float tx = r.X + 1; tx < r.Right - 4; tx += tw) { if (tx + tw < HeadW || tx > Width) continue; var im = Thumb(c, c.Picture ? 0 : c.In + (tx - r.X + tw / 2) / PxPerSec); if (im != null) { float cw = Math.Min(tw, r.Right - 1 - tx); g.DrawImage(im, new RectangleF(tx, r.Y + 19, cw, th), new RectangleF(0, 0, im.Width * cw / tw, im.Height), GraphicsUnit.Pixel); } }
                    }
                    if (Wave != null && c.HasAudio && !c.MuteAudio && r.Width > 8)
                    {
                        var wv = Wave(c); if (wv != null && wv.Length > 1) { float mid = vid ? r.Bottom - 8 : r.Y + r.Height / 2 + 9, amp = vid ? 7 : r.Height / 2 - 12; using (var pw = new Pen(vid ? Color.FromArgb(190, 120, 230, 180) : Color.FromArgb(170, 240, 205))) for (float x = Math.Max(r.X + 1, HeadW); x < Math.Min(r.Right - 1, Width); x += 1) { double st = c.In + (x - r.X) / PxPerSec; int k = (int)(st * 50); if (k < 0 || k >= wv.Length) continue; float h = Math.Max(0.5f, wv[k] * amp); g.DrawLine(pw, x, mid - h, x, mid + h); } }
                    }
                    if (c == Selected) using (var path = Theme.Round(r, 5)) using (var p = new Pen(Color.White, 2)) g.DrawPath(p, path);
                    if (c.Fxs.Count > 0) { var fr = new RectangleF(r.Right - 26, r.Y + 3, 22, 14); if (r.Width > 60) { using (var path = Theme.Round(fr, 4)) using (var b = new SolidBrush(Theme.Accent1)) g.FillPath(b, path); TextRenderer.DrawText(g, "fx", f, Rectangle.Round(fr), Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding); } }
                    if (c.Trans != "none") { float w = (float)(Math.Min(c.TransDur, c.Len) * PxPerSec); using (var b = new SolidBrush(Color.FromArgb(90, 255, 255, 255))) g.FillPolygon(b, new[] { new PointF(r.X, r.Bottom), new PointF(r.X + w, r.Y), new PointF(r.X + w, r.Bottom) }); }
                    if (c.FadeOut > 0) { float w = (float)(c.FadeOut * PxPerSec); using (var b = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillPolygon(b, new[] { new PointF(r.Right - w, r.Y), new PointF(r.Right, r.Bottom), new PointF(r.Right - w, r.Bottom) }); }
                    TextRenderer.DrawText(g, c.Name + (c.MuteAudio && c.HasAudio ? "  (sound off)" : ""), f, new Rectangle((int)r.X + 6, (int)r.Y + 4, (int)Math.Max(0, r.Width - 8), 16), Color.White, TextFormatFlags.EndEllipsis);
                    if (Thumb == null || !vid) TextRenderer.DrawText(g, Fx.Time(c.Len, false).Substring(3) + (c.Trans != "none" ? "  · " + c.Trans : ""), f, new Rectangle((int)r.X + 6, (int)r.Y + 22, (int)Math.Max(0, r.Width - 8), 16), Color.FromArgb(200, 220, 240), TextFormatFlags.EndEllipsis);
                    foreach (var kv in c.Kf) foreach (var k in kv.Value)
                        {
                            float kx = X(c.Start + k[0]), ky = r.Bottom - 8;
                            g.FillPolygon(Brushes.Gold, new[] { new PointF(kx, ky - 5), new PointF(kx + 5, ky), new PointF(kx, ky + 5), new PointF(kx - 5, ky) });
                        }
                }
                g.ResetClip();
                float px = X(Playhead);
                if (px >= HeadW) using (var p = new Pen(Theme.Error, 2)) g.DrawLine(p, px, 0, px, Height);
            }
        }

        double SnapT(double t, MtClip self)
        {
            if (!Snap) return t;
            double best = t, lim = 8 / PxPerSec;
            foreach (var c in P.Clips) { if (c == self) continue; foreach (var e in new[] { c.Start, c.End }) if (Math.Abs(e - t) < lim) { lim = Math.Abs(e - t); best = e; } }
            if (Math.Abs(Playhead - t) < lim) best = Playhead;
            if (Math.Abs(t) < lim) best = 0;
            return best;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            if (P == null) return;
            if (e.Y < RulerH && e.X > HeadW) { mode = "playhead"; SetPlayhead(TimeAt(e.X)); return; }
            if (e.X < HeadW)
            {
                int ti = TrackAt(e.Y);
                if (ti >= 0 && ti < P.Tracks.Count) { if (Editing != null) Editing(this, EventArgs.Empty); P.Tracks[ti].Mute = !P.Tracks[ti].Mute; Invalidate(); if (Edited != null) Edited(this, EventArgs.Empty); }
                return;
            }
            var hit = P.Clips.LastOrDefault(c => ClipRect(c).Contains(e.Location));
            Selected = hit; if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            if (hit != null)
            {
                var r = ClipRect(hit);
                mode = e.X < r.X + 7 ? "trimL" : e.X > r.Right - 7 ? "trimR" : "move";
                dragClip = hit; grabT = TimeAt(e.X); origStart = hit.Start; origIn = hit.In; origOut = hit.Out; origTrack = hit.Track;
            }
            else { mode = "playhead"; SetPlayhead(TimeAt(e.X)); }
            told = false; Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (P == null) return;
            if (mode == null)
            {
                var hit = P.Clips.LastOrDefault(x => ClipRect(x).Contains(e.Location));
                Cursor = hit != null && (e.X < ClipRect(hit).X + 7 || e.X > ClipRect(hit).Right - 7) ? Cursors.SizeWE : Cursors.Default;
                return;
            }
            double t = TimeAt(e.X), d = t - grabT;
            if (mode == "playhead") { SetPlayhead(t); return; }
            var c = dragClip;
            if (!told) { if (Math.Abs(d) * PxPerSec < 2 && TrackAt(e.Y) == origTrack) return; told = true; if (Editing != null) Editing(this, EventArgs.Empty); }
            if (mode == "move")
            {
                double ns = Math.Max(0, origStart + d);
                double s1 = SnapT(ns, c), s2 = SnapT(ns + c.Len, c) - c.Len;
                c.Start = Math.Abs(s1 - ns) <= Math.Abs(s2 - ns) ? s1 : s2;
                int ti = TrackAt(e.Y);
                if (ti >= 0 && ti < P.Tracks.Count && P.Tracks[ti].Video == P.Tracks[origTrack].Video) c.Track = ti;
            }
            else if (mode == "trimL")
            {
                double maxD = origOut - origIn - 0.1;
                double dd = Math.Min(maxD, Math.Max(c.Picture ? -origStart : Math.Max(-origIn, -origStart), d));
                double ns = SnapT(origStart + dd, c); dd = ns - origStart;
                c.Start = origStart + dd; c.In = c.Picture ? 0 : origIn + dd;
                if (c.Picture) c.Out = origOut - dd;
            }
            else if (mode == "trimR")
            {
                double ne = SnapT(origStart + (origOut - origIn) + d, c);
                c.Out = Math.Max(c.In + 0.1, ne - c.Start + c.In);
                if (!c.Picture) c.Out = Math.Min(c.SrcDur, c.Out);
            }
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (mode != null && mode != "playhead" && told && Edited != null) Edited(this, EventArgs.Empty); mode = null; dragClip = null; }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((ModifierKeys & Keys.Control) != 0) { double t = TimeAt(e.X); PxPerSec = Math.Max(1, Math.Min(400, PxPerSec * (e.Delta > 0 ? 1.25 : 0.8))); Scroll = Math.Max(0, t - (e.X - HeadW) / PxPerSec); }
            else Scroll = Math.Max(0, Scroll - e.Delta / 120.0 * 60 / PxPerSec);
            Invalidate();
        }

        public void SetPlayhead(double t) { Playhead = Math.Max(0, t); Invalidate(); if (PlayheadChanged != null) PlayheadChanged(this, EventArgs.Empty); }

        protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; }
        public event Action<string[], double, int> FilesDropped;
        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            var pt = PointToClient(new Point(e.X, e.Y));
            if (FilesDropped != null) FilesDropped((string[])e.Data.GetData(DataFormats.FileDrop), TimeAt(pt.X), TrackAt(pt.Y));
        }
    }

    // ====================================================================== editor window
    public class MultitrackForm : Form
    {
        readonly IToolHost host;
        MtProject P = new MtProject();
        readonly MtTimeline tl;
        readonly FrameView view;
        readonly TextBox logBox;
        readonly Label clipTitle, timeLbl;
        readonly NumericUpDown nStart, nIn, nOut, nTransDur, nFadeOut, nKfVal;
        readonly ComboBox cTrans, cProp, cSize, cFps;
        readonly CheckBox chkMute, chkSmooth;
        readonly ListBox kfList;
        readonly Panel inspector;
        bool loading;
        string projectPath;
        volatile bool busy, cancel;
        System.Windows.Forms.Timer deb;
        readonly Stack<string> undo = new Stack<string>();

        public MultitrackForm(IToolHost host)
        {
            this.host = host;
            Text = AppInfo.Name + " — Multitrack editor";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f); KeyPreview = true;
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Theme.S(1400), Theme.S(880)); MinimumSize = new Size(Theme.S(1100), Theme.S(700));
            AppIcon.Apply(this);
            P.Tracks.Add(new MtTrack { Video = true, Name = "V2" }); P.Tracks.Add(new MtTrack { Video = true, Name = "V1" });
            P.Tracks.Add(new MtTrack { Video = false, Name = "A1" }); P.Tracks.Add(new MtTrack { Video = false, Name = "A2" });

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(46), BackColor = Theme.Side, Padding = new Padding(Theme.S(8), Theme.S(7), Theme.S(8), 0), WrapContents = false };
            Action<string, Action> tb = (t, a) => { var b = new FlatBtn(t) { Height = Theme.S(32), Width = TextRenderer.MeasureText(t, Font).Width + Theme.S(26), Margin = new Padding(0, 0, Theme.S(4), 0) }; b.Click += (s, e) => a(); bar.Controls.Add(b); };
            tb("Add media…", () => { using (var d = new OpenFileDialog { Multiselect = true, Filter = "Media|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.mts;*.m2ts;*.mxf;*.wav;*.mp3;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) AddMedia(d.FileNames); });
            tb("+ Video", () => { Snapshot(); P.Tracks.Insert(0, new MtTrack { Video = true, Name = "V" + (P.Tracks.Count(t => t.Video) + 1) }); foreach (var c in P.Clips) c.Track++; tl.Invalidate(); });
            tb("+ Audio", () => { Snapshot(); P.Tracks.Add(new MtTrack { Video = false, Name = "A" + (P.Tracks.Count(t => !t.Video) + 1) }); tl.Invalidate(); });
            tb("Split", Split);
            tb("Delete", DeleteClip);
            tb("Undo", Undo);
            tb("−", () => { tl.PxPerSec = Math.Max(1, tl.PxPerSec * 0.7); tl.Invalidate(); });
            tb("+", () => { tl.PxPerSec = Math.Min(400, tl.PxPerSec * 1.4); tl.Invalidate(); });
            tb("Open…", OpenProject);
            tb("Save…", SaveProject);
            tb("Help", () => ShowHelp(null));
            cSize = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.S(130), Margin = new Padding(Theme.S(8), Theme.S(4), Theme.S(4), 0) };
            cSize.Items.AddRange(new object[] { "3840×2160", "2560×1440", "1920×1080", "1280×720", "1080×1920", "1080×1080" }); cSize.SelectedIndex = 2;
            cSize.SelectedIndexChanged += (s, e) => { var a = ((string)cSize.SelectedItem).Split('×'); P.W = int.Parse(a[0]); P.H = int.Parse(a[1]); Preview(); };
            cFps = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Width = Theme.S(90), Margin = new Padding(0, Theme.S(4), Theme.S(4), 0) };
            cFps.Items.AddRange(new object[] { "23.976", "24", "25", "29.97", "30", "50", "59.94", "60" }); cFps.SelectedIndex = 2;
            cFps.SelectedIndexChanged += (s, e) => { P.Fps = new[] { "24000/1001", "24", "25", "30000/1001", "30", "50", "60000/1001", "60" }[cFps.SelectedIndex]; };
            bar.Controls.Add(cSize); bar.Controls.Add(cFps);
            var render = new FlatBtn("Render…") { Height = Theme.S(32), Width = Theme.S(110), Primary = true, Margin = new Padding(Theme.S(8), 0, 0, 0) };
            render.Click += (s, e) => Render(); bar.Controls.Add(render);

            tl = new MtTimeline { Dock = DockStyle.Bottom, Height = Theme.S(300), P = P };
            tl.PlayheadChanged += (s, e) => { timeLbl.Text = Fx.Time(tl.Playhead); deb.Stop(); deb.Start(); };
            tl.SelectionChanged += (s, e) => ShowClip();
            tl.Edited += (s, e) => { ShowClip(); deb.Stop(); deb.Start(); };
            tl.FilesDropped += (f, t, track) => AddMedia(f, t, track);
            var split = new Splitter { Dock = DockStyle.Bottom, Height = Theme.S(5), BackColor = Theme.Border };

            inspector = new Panel { Dock = DockStyle.Right, Width = Theme.S(360), BackColor = Theme.Panel, Padding = new Padding(Theme.S(12)), AutoScroll = true };
            Func<string, NumericUpDown> num = l2 =>
            {
                var t = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(32), ColumnCount = 2, BackColor = Theme.Panel };
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(150))); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var n = new ForgeNum { Dock = DockStyle.Fill, DecimalPlaces = 3, Increment = 0.1m, Minimum = -100000, Maximum = 100000, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                t.Controls.Add(new Label { Text = l2, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted }, 0, 0); t.Controls.Add(n, 1, 0);
                inspector.Controls.Add(t); t.BringToFront(); return n;
            };
            Action<Control> add = c => { inspector.Controls.Add(c); c.BringToFront(); };
            Action<string> head = t => add(new Label { Text = t, Dock = DockStyle.Top, Height = Theme.S(30), Font = new Font("Segoe UI Semibold", 10.5f), ForeColor = Theme.Cyan, TextAlign = ContentAlignment.BottomLeft });
            clipTitle = new Label { Dock = DockStyle.Top, Height = Theme.S(40), ForeColor = Theme.Text, Text = "Select a clip on the timeline." };
            head("Clip"); add(clipTitle);
            nStart = num("Start on timeline (s)"); nIn = num("In point in source (s)"); nOut = num("Out point in source (s)");
            chkMute = new ForgeCheck { Text = "Clip sound off", Dock = DockStyle.Top, Height = Theme.S(26), ForeColor = Theme.Text }; add(chkMute);
            head("Transition (start of the clip)");
            cTrans = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Dock = DockStyle.Top };
            cTrans.Items.AddRange(MtProject.Transitions); add(cTrans);
            nTransDur = num("Duration (s)"); nFadeOut = num("Fade out at the end (s)");
            add(new Label { Text = "Overlap the clip with the previous one on the same track (or a lower track) for a cross transition.", Dock = DockStyle.Top, Height = Theme.S(36), ForeColor = Theme.Muted });
            head("Keyframes");
            cProp = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Dock = DockStyle.Top };
            cProp.Items.AddRange(new object[] { "Opacity (0 – 1)", "Scale (1 = fit)", "Position X (px)", "Position Y (px)", "Volume (1 = 0 dB)" }); cProp.SelectedIndex = 0; add(cProp);
            nKfVal = num("Value at the playhead");
            var kb = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(40), BackColor = Theme.Panel };
            var bAdd = new FlatBtn("Set keyframe") { Width = Theme.S(150), Height = Theme.S(30) }; var bDel = new FlatBtn("Delete keyframe") { Width = Theme.S(150), Height = Theme.S(30) };
            kb.Controls.Add(bAdd); kb.Controls.Add(bDel); add(kb);
            chkSmooth = new ForgeCheck { Text = "Smooth interpolation (ease in / out)", Dock = DockStyle.Top, Height = Theme.S(26), ForeColor = Theme.Text }; add(chkSmooth);
            kfList = new ListBox { Dock = DockStyle.Top, Height = Theme.S(120), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None }; add(kfList);
            bAdd.Click += (s, e) => SetKf(false); bDel.Click += (s, e) => SetKf(true);
            cProp.SelectedIndexChanged += (s, e) => ShowKf();
            kfList.DoubleClick += (s, e) => { var c = tl.Selected; if (c != null && kfList.SelectedItem is string) { double t = Fx.D(((string)kfList.SelectedItem).Split(' ')[0]); tl.SetPlayhead(c.Start + t); } };
            EventHandler apply = (s, e) => ApplyInspector();
            foreach (var n in new[] { nStart, nIn, nOut, nTransDur, nFadeOut }) n.ValueChanged += apply;
            cTrans.SelectedIndexChanged += apply; chkMute.CheckedChanged += apply; chkSmooth.CheckedChanged += apply;

            var mid = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(Theme.S(10)) };
            view = new FrameView { Dock = DockStyle.Fill, Hint = "Add media (toolbar, or drop files on the timeline)." };
            var pv = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(34), BackColor = Theme.Bg };
            timeLbl = new Label { Dock = DockStyle.Left, Width = Theme.S(140), ForeColor = Theme.Text, Font = new Font("Consolas", 11f), TextAlign = ContentAlignment.MiddleLeft, Text = Fx.Time(0) };
            var bPrevSec = new FlatBtn("Render preview of 5 s") { Dock = DockStyle.Right, Width = Theme.S(190) };
            bPrevSec.Click += (s, e) => PreviewRange();
            pv.Controls.Add(timeLbl); pv.Controls.Add(bPrevSec);
            mid.Controls.Add(view); mid.Controls.Add(pv);
            logBox = new TextBox { Dock = DockStyle.Bottom, Height = Theme.S(70), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            Controls.Add(mid); Controls.Add(inspector); Controls.Add(split); Controls.Add(tl); Controls.Add(logBox); Controls.Add(bar);
            deb = new System.Windows.Forms.Timer { Interval = 350 };
            deb.Tick += (s, e) => { deb.Stop(); Preview(); };
            ShowClip();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosing(FormClosingEventArgs e) { if (busy) { cancel = true; e.Cancel = true; Log("Cancelling the render…"); } base.OnFormClosing(e); }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (ActiveControl is NumericUpDown || ActiveControl is TextBox) return base.ProcessCmdKey(ref msg, k);
            if (k == Keys.S) { Split(); return true; }
            if (k == Keys.Delete) { DeleteClip(); return true; }
            if (k == (Keys.Control | Keys.Z)) { Undo(); return true; }
            if (k == Keys.Left) { tl.SetPlayhead(tl.Playhead - 1 / Math.Max(1, P.FpsValue)); return true; }
            if (k == Keys.Right) { tl.SetPlayhead(tl.Playhead + 1 / Math.Max(1, P.FpsValue)); return true; }
            if (k == Keys.Home) { tl.SetPlayhead(0); return true; }
            return base.ProcessCmdKey(ref msg, k);
        }

        void Log(string s) { if (IsDisposed) return; if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(s))); } catch { } return; } logBox.AppendText(s + Environment.NewLine); }
        void Snapshot() { undo.Push(P.Save()); if (undo.Count > 60) { var a = undo.ToArray().Take(60).Reverse().ToArray(); undo.Clear(); foreach (var x in a) undo.Push(x); } }
        void Undo() { if (undo.Count == 0) return; var p = MtProject.Load(undo.Pop()); if (p == null) return; P = p; tl.P = P; tl.Selected = null; ShowClip(); tl.Invalidate(); Preview(); }

        static readonly string[] Pics = { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff" };

        public void AddMedia(IEnumerable<string> files, double at = -1, int track = -1)
        {
            Snapshot();
            foreach (var f in files)
            {
                if (!File.Exists(f)) continue;
                var j = Fx.Info(f);
                bool pic = Pics.Contains(Path.GetExtension(f).ToLowerInvariant()) || j.Kind == MediaKind.Image;
                bool video = j.HasVideo || pic;
                int ti = track >= 0 && track < P.Tracks.Count && P.Tracks[track].Video == video ? track : P.Tracks.FindLastIndex(t => t.Video == video);
                if (ti < 0) { P.Tracks.Add(new MtTrack { Video = video, Name = video ? "V1" : "A1" }); ti = P.Tracks.Count - 1; }
                double start = at >= 0 ? at : P.Clips.Where(c => c.Track == ti).Select(c => c.End).DefaultIfEmpty(0).Max();
                double dur = pic ? 5 : Math.Max(0.1, j.Duration);
                P.Clips.Add(new MtClip { Path = f, Track = ti, Start = start, In = 0, Out = dur, SrcDur = pic ? 86400 : dur, HasVideo = video, HasAudio = j.HasAudio && !pic, Picture = pic });
                if (at >= 0) at += dur;
                Log("+ " + Path.GetFileName(f) + "  (" + Fx.Time(dur, false) + ")");
                if (P.Clips.Count == 1 && j.Width > 0)
                {
                    // the first clip sets the project size / rate
                    string sz = j.Width + "×" + j.Height; int idx = cSize.Items.IndexOf(sz);
                    if (idx < 0) { cSize.Items.Add(sz); idx = cSize.Items.Count - 1; }
                    cSize.SelectedIndex = idx;
                    double fr = j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 25;
                    double[] rates = { 23.976, 24, 25, 29.97, 30, 50, 59.94, 60 };
                    int best = 0; for (int i = 0; i < rates.Length; i++) if (Math.Abs(rates[i] - fr) < Math.Abs(rates[best] - fr)) best = i;
                    cFps.SelectedIndex = best;
                }
            }
            if (P.Duration > 0 && tl.Width > 200) tl.PxPerSec = Math.Max(2, Math.Min(120, (tl.Width - Theme.S(160)) / P.Duration));
            tl.Invalidate(); Preview();
        }

        public void LoadCameras(List<string> files, List<double> offsets)
        {
            P.Clips.Clear(); P.Tracks.Clear();
            for (int i = files.Count - 1; i >= 0; i--) P.Tracks.Add(new MtTrack { Video = true, Name = "CAM" + (i + 1) });
            P.Tracks.Add(new MtTrack { Video = false, Name = "A1" });
            for (int i = 0; i < files.Count; i++)
            {
                var j = Fx.Info(files[i]);
                P.Clips.Add(new MtClip { Path = files[i], Track = files.Count - 1 - i, Start = offsets[i], In = 0, Out = j.Duration, SrcDur = j.Duration, HasVideo = j.HasVideo, HasAudio = j.HasAudio, MuteAudio = i > 0 });
            }
            Log("Cameras placed at their synchronised positions (camera 1 sound on). Trim / split the upper tracks to cut between cameras.");
            tl.Invalidate(); Preview();
        }

        void Split()
        {
            var c = tl.Selected ?? P.Clips.FirstOrDefault(x => x.Start < tl.Playhead && x.End > tl.Playhead);
            if (c == null || tl.Playhead <= c.Start + 0.05 || tl.Playhead >= c.End - 0.05) return;
            Snapshot();
            var b = c.Copy();
            double cut = tl.Playhead - c.Start;
            c.Out = c.In + cut; b.Start = tl.Playhead; b.In = c.Picture ? 0 : c.In + cut; if (b.Picture) b.Out = b.Out - cut;
            b.Trans = "none"; c.FadeOut = 0;
            foreach (var kv in b.Kf) { foreach (var k in kv.Value) k[0] -= cut; }
            P.Clips.Add(b); tl.Selected = b; ShowClip(); tl.Invalidate();
        }

        void DeleteClip() { if (tl.Selected == null) return; Snapshot(); P.Clips.Remove(tl.Selected); tl.Selected = null; ShowClip(); tl.Invalidate(); Preview(); }

        void ShowClip()
        {
            loading = true;
            var c = tl.Selected;
            foreach (Control x in inspector.Controls)
            {
                if (x is Label) continue;
                // Keep the setting title readable when no clip is selected.
                // Disable the actual numeric input, not its containing row.
                var row = x as TableLayoutPanel;
                if (row != null)
                {
                    foreach (Control child in row.Controls)
                        if (!(child is Label)) child.Enabled = c != null;
                }
                else x.Enabled = c != null;
            }
            if (c != null)
            {
                clipTitle.Text = c.Name + "\n" + (c.Picture ? "picture" : (c.HasVideo ? "video" : "") + (c.HasAudio ? " + sound" : "")) + " · source " + Fx.Time(c.SrcDur > 80000 ? 0 : c.SrcDur, false);
                nStart.Value = (decimal)c.Start; nIn.Value = (decimal)c.In; nOut.Value = (decimal)c.Out;
                cTrans.SelectedIndex = Math.Max(0, Array.IndexOf(MtProject.Transitions, c.Trans));
                nTransDur.Value = (decimal)c.TransDur; nFadeOut.Value = (decimal)c.FadeOut; chkMute.Checked = c.MuteAudio; chkSmooth.Checked = c.Smooth;
            }
            else clipTitle.Text = "Select a clip on the timeline.";
            loading = false;
            ShowKf();
        }

        void ApplyInspector()
        {
            var c = tl.Selected; if (c == null || loading) return;
            c.Start = Math.Max(0, (double)nStart.Value);
            c.In = Math.Max(0, Math.Min(c.SrcDur - 0.05, (double)nIn.Value));
            c.Out = Math.Max(c.In + 0.05, Math.Min(c.SrcDur, (double)nOut.Value));
            c.Trans = MtProject.Transitions[Math.Max(0, cTrans.SelectedIndex)];
            c.TransDur = Math.Max(0.04, (double)nTransDur.Value); c.FadeOut = Math.Max(0, (double)nFadeOut.Value);
            c.MuteAudio = chkMute.Checked; c.Smooth = chkSmooth.Checked;
            tl.Invalidate(); deb.Stop(); deb.Start();
        }

        string Prop { get { return MtProject.Props[Math.Max(0, cProp.SelectedIndex)]; } }

        void ShowKf()
        {
            kfList.Items.Clear();
            var c = tl.Selected; if (c == null) return;
            List<double[]> k;
            if (c.Kf.TryGetValue(Prop, out k)) foreach (var x in k.OrderBy(v => v[0])) kfList.Items.Add(x[0].ToString("0.000", Fx.IC) + " s  →  " + x[1].ToString("0.###", Fx.IC));
            double lt = tl.Playhead - c.Start;
            loading = true;
            nKfVal.Value = (decimal)ValueAt(c, Prop, lt);
            loading = false;
        }

        static double ValueAt(MtClip c, string prop, double t)
        {
            List<double[]> k;
            if (!c.Kf.TryGetValue(prop, out k) || k.Count == 0) return MtProject.PropDef[Array.IndexOf(MtProject.Props, prop)];
            var l = k.OrderBy(x => x[0]).ToList();
            if (t <= l[0][0]) return l[0][1];
            for (int i = 0; i < l.Count - 1; i++) if (t < l[i + 1][0]) { double u = (t - l[i][0]) / (l[i + 1][0] - l[i][0]); if (c.Smooth) u = u * u * (3 - 2 * u); return l[i][1] + (l[i + 1][1] - l[i][1]) * u; }
            return l[l.Count - 1][1];
        }

        void SetKf(bool delete)
        {
            var c = tl.Selected; if (c == null) return;
            double lt = tl.Playhead - c.Start;
            if (lt < -0.001 || lt > c.Len + 0.001) { Log("Move the playhead over the selected clip first."); return; }
            Snapshot();
            List<double[]> k; if (!c.Kf.TryGetValue(Prop, out k)) { k = new List<double[]>(); c.Kf[Prop] = k; }
            k.RemoveAll(x => Math.Abs(x[0] - lt) < 0.5 / Math.Max(1, P.FpsValue));
            if (!delete) k.Add(new[] { Math.Max(0, lt), (double)nKfVal.Value });
            if (k.Count == 0) c.Kf.Remove(Prop);
            ShowKf(); tl.Invalidate(); Preview();
        }

        void Preview()
        {
            if (P.Clips.Count == 0 || string.IsNullOrEmpty(Runner.FFmpeg)) { view.Image = null; return; }
            double t = tl.Playhead;
            var copy = MtProject.Load(P.Save());
            int pw = Math.Min(P.W, 960), ph = (int)Math.Round(P.H * pw / (double)P.W) & ~1;
            copy.W = pw; copy.H = ph;
            foreach (var c in copy.Clips) foreach (var kv in c.Kf) if (kv.Key == "x" || kv.Key == "y") foreach (var k in kv.Value) k[1] *= pw / (double)P.W;
            new Thread(() =>
            {
                string png = Fx.Temp("multitrack", ".png");
                string args = copy.Args(t, t + 1 / Math.Max(1, copy.FpsValue), null, png, true);
                Fx.Capture("-y -loglevel error " + args, 60000);
                Bitmap b = null;
                if (File.Exists(png)) { try { using (var ms = new MemoryStream(File.ReadAllBytes(png))) b = new Bitmap(ms); } catch { } try { File.Delete(png); } catch { } }
                try { BeginInvoke((Action)(() => { view.Image = b; })); } catch { }
            }) { IsBackground = true }.Start();
        }

        static readonly string[][] Encoders =
        {
            new[] { "H.264 MP4 (CRF 18)", ".mp4", "-c:v libx264 -crf 18 -preset medium -pix_fmt yuv420p -c:a aac -b:a 256k -movflags +faststart" },
            new[] { "H.265 10-bit MKV (CRF 20)", ".mkv", "-c:v libx265 -crf 20 -preset medium -pix_fmt yuv420p10le -c:a flac" },
            new[] { "ProRes 422 HQ MOV (editing)", ".mov", "-c:v prores_ks -profile:v 3 -pix_fmt yuv422p10le -c:a pcm_s24le" },
            new[] { "NVIDIA H.264 MP4 (fast)", ".mp4", "-c:v h264_nvenc -preset p5 -cq 19 -pix_fmt yuv420p -c:a aac -b:a 256k" },
        };

        void Render()
        {
            if (busy || P.Clips.Count == 0) return;
            using (var d = new SaveFileDialog { Filter = string.Join("|", Encoders.Select(e => e[0] + "|*" + e[1]).ToArray()), FileName = "Edit" + Encoders[0][1] })
            {
                if (projectPath != null) d.InitialDirectory = Path.GetDirectoryName(projectPath);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var enc = Encoders[Math.Max(0, d.FilterIndex - 1)];
                string o = Path.ChangeExtension(d.FileName, enc[1]);
                RunRender(0, P.Duration, enc[2], o, true);
            }
        }

        void PreviewRange()
        {
            if (busy || P.Clips.Count == 0) return;
            string o = Fx.Temp("multitrack", ".mp4");
            RunRender(tl.Playhead, Math.Min(P.Duration, tl.Playhead + 5), "-c:v libx264 -crf 23 -preset veryfast -pix_fmt yuv420p -c:a aac -b:a 160k", o, false);
        }

        void RunRender(double a, double b, string enc, string o, bool final)
        {
            busy = true; cancel = false;
            string args = P.Args(a, b, enc, o, false);
            Log("Rendering " + Fx.Time(b - a, false) + " → " + o);
            new Thread(() =>
            {
                string err; var sw = Stopwatch.StartNew();
                int code = Fx.Run(args, b - a, p => { try { BeginInvoke((Action)(() => Text = AppInfo.Name + " — Multitrack editor — rendering " + (int)(p * 100) + " %")); } catch { } }, l => Log("  " + l), () => cancel, out err);
                busy = false;
                try { BeginInvoke((Action)(() => Text = AppInfo.Name + " — Multitrack editor")); } catch { }
                if (code != 0) { Log(cancel ? "Cancelled." : "Render failed: " + err); return; }
                Log("Done in " + sw.Elapsed.TotalSeconds.ToString("0") + " s: " + o);
                try { if (!final) Process.Start(o); else if (host != null) { var h = host; BeginInvoke((Action)(() => { if (MessageBox.Show(this, "Rendered: " + o + "\n\nAdd it to the conversion queue?", AppInfo.Name, MessageBoxButtons.YesNo) == DialogResult.Yes) h.AddFiles(new[] { o }); })); } } catch { }
            }) { IsBackground = true }.Start();
        }

        void SaveProject()
        {
            using (var d = new SaveFileDialog { Filter = "FFmpeg Forge edit|*.forgeedit", FileName = projectPath != null ? Path.GetFileName(projectPath) : "Edit.forgeedit" })
                if (d.ShowDialog(this) == DialogResult.OK) { File.WriteAllText(d.FileName, P.Save(), new UTF8Encoding(false)); projectPath = d.FileName; Log("Saved: " + d.FileName); }
        }

        void OpenProject()
        {
            using (var d = new OpenFileDialog { Filter = "FFmpeg Forge edit|*.forgeedit" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var p = MtProject.Load(File.ReadAllText(d.FileName));
                if (p == null) { Log("Not a valid edit file."); return; }
                P = p; tl.P = P; tl.Selected = null; projectPath = d.FileName;
                string sz = P.W + "×" + P.H; int idx = cSize.Items.IndexOf(sz); if (idx < 0) { cSize.Items.Add(sz); idx = cSize.Items.Count - 1; } cSize.SelectedIndex = idx;
                ShowClip(); tl.Invalidate(); Preview();
            }
        }

        public void ShowHelp(string topic)
        {
            string t = topic == "transitions"
                ? "TRANSITIONS\n\n1. Put two clips on the same video track (or the new clip on a track above).\n2. Drag the second clip so it overlaps the end of the first one by the transition length.\n3. Select the second clip and choose its transition and duration in the inspector (Transition).\n\nDissolve, fade from black / white, wipes (left, right, up, down, diagonal), slides (from each side), circle open and zoom in. The sound of the clip fades in at the same time. 'Fade out at the end' closes a clip."
                : topic == "keyframes"
                ? "KEYFRAMES\n\n1. Select a clip and choose a parameter: opacity, scale, position X / Y, volume.\n2. Move the playhead over the clip, type the value, click 'Set keyframe'.\n3. Move the playhead, change the value, 'Set keyframe' again: the parameter moves between the two (gold diamonds on the clip).\n\nTick 'Smooth interpolation' for an ease-in / ease-out move. Picture-in-picture: scale 0.35 and position X / Y on a clip of the upper track."
                : "MULTITRACK EDITOR\n\n• Add media (or drop files on the timeline). Video tracks: the upper track is on top. Audio tracks are mixed.\n• Drag a clip to move it (it snaps to other clips, the playhead and 0); drag its edges to trim.\n• S = split at the playhead, Del = delete, Ctrl+Z = undo, ←/→ = one frame, Ctrl+wheel = zoom.\n• Click a track name to mute / unmute it.\n• The picture shows the frame at the playhead; 'Render preview of 5 s' plays 5 s with transitions and sound.\n• Render… writes the edit with FFmpeg (H.264, H.265, ProRes, NVENC). Save… keeps the edit (.forgeedit).";
            MessageBox.Show(this, t, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
