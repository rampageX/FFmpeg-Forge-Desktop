using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.0 — Video scopes of the preview picture: luma waveform (0-100 %, BT.709), vectorscope (Cb / Cr with the 75 %
    /// colour-bar targets and the skin-tone line) and RGB histogram, plus the share of pixels at the black / white limits
    /// (the preview is full-range RGB: values at 0 or 255 are at or beyond the legal 0 / 100 % video levels).
    public class ScopesView : Control
    {
        int[,] wave;        // [column, level]
        int[,] vec;         // [cb, cr]
        int[] hr = new int[256], hg = new int[256], hb = new int[256];
        int waveCols = 256, total;
        double lowPct, highPct;
        bool has;

        public ScopesView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Side;
        }

        /// Reads the picture once (every second pixel in each direction) and fills the three scopes.
        public void Analyse(Image img)
        {
            has = false;
            var bmp = img as Bitmap;
            if (bmp == null || bmp.Width < 2 || bmp.Height < 2) { Invalidate(); return; }
            wave = new int[waveCols, 256]; vec = new int[256, 256];
            Array.Clear(hr, 0, 256); Array.Clear(hg, 0, 256); Array.Clear(hb, 0, 256);
            long low = 0, high = 0; total = 0;
            BitmapData d = null;
            try
            {
                d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                int stride = d.Stride, w = bmp.Width, h = bmp.Height;
                var row = new byte[stride];
                for (int y = 0; y < h; y += 2)
                {
                    Marshal.Copy(d.Scan0 + y * stride, row, 0, stride);
                    for (int x = 0; x < w; x += 2)
                    {
                        int o = x * 4;
                        int b = row[o], g = row[o + 1], r = row[o + 2];
                        double yl = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                        int yi = Math.Max(0, Math.Min(255, (int)(yl + 0.5)));
                        wave[x * waveCols / w, yi]++;
                        int cb = Math.Max(0, Math.Min(255, (int)(128 + (b - yl) / 1.8556 + 0.5)));
                        int cr = Math.Max(0, Math.Min(255, (int)(128 + (r - yl) / 1.5748 + 0.5)));
                        vec[cb, cr]++;
                        hr[r]++; hg[g]++; hb[b]++;
                        if (yi <= 1) low++; else if (yi >= 254) high++;
                        total++;
                    }
                }
                has = total > 0;
                lowPct = total > 0 ? 100.0 * low / total : 0; highPct = total > 0 ? 100.0 * high / total : 0;
            }
            catch { has = false; }
            finally { if (d != null) try { bmp.UnlockBits(d); } catch { } }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Side);
            int pad = Theme.S(10), gap = Theme.S(10), top = Theme.S(22);
            int h = ClientSize.Height - pad - top;
            int wv = (ClientSize.Width - pad * 2 - gap * 2) * 45 / 100, sq = Math.Min(h, (ClientSize.Width - pad * 2 - gap * 2) * 22 / 100);
            int wh = ClientSize.Width - pad * 2 - gap * 2 - wv - sq;
            var rw = new Rectangle(pad, top, wv, h);
            var rv = new Rectangle(rw.Right + gap, top, sq, sq);
            var rh = new Rectangle(rv.Right + gap, top, wh, h);
            using (var f = new Font("Segoe UI Semibold", 8f))
            using (var fs = new Font("Segoe UI", 7.5f))
            {
                TextRenderer.DrawText(g, "WAVEFORM  (luma, %)", f, new Point(rw.X, Theme.S(4)), Theme.Muted);
                TextRenderer.DrawText(g, "VECTORSCOPE", f, new Point(rv.X, Theme.S(4)), Theme.Muted);
                TextRenderer.DrawText(g, "HISTOGRAM  (RGB)", f, new Point(rh.X, Theme.S(4)), Theme.Muted);
                foreach (var r in new[] { rw, rv, rh }) using (var b = new SolidBrush(Color.Black)) g.FillRectangle(b, r);
                if (!has)
                {
                    TextRenderer.DrawText(g, "Scopes appear with the first output frame.", fs, rw, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    return;
                }
                DrawWave(g, rw, fs);
                DrawVector(g, rv);
                DrawHist(g, rh);
                string lim = "At 0 %: " + lowPct.ToString("0.0", CultureInfo.InvariantCulture) + " %   ·   At 100 %: " + highPct.ToString("0.0", CultureInfo.InvariantCulture) + " % of the pixels";
                Color lc = highPct > 1 || lowPct > 1 ? Theme.Accent1 : Theme.Muted;
                var ls = TextRenderer.MeasureText(lim, fs);
                TextRenderer.DrawText(g, lim, fs, new Point(rw.Right - ls.Width, Theme.S(4)), lc);
            }
        }

        static Bitmap Heat(int[,] counts, int cols, int rows, Color tint, bool flipY)
        {
            int max = 1;
            foreach (int c in counts) if (c > max) max = c;
            double lm = Math.Log(1 + max);
            var bmp = new Bitmap(cols, rows, PixelFormat.Format32bppArgb);
            var d = bmp.LockBits(new Rectangle(0, 0, cols, rows), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var buf = new byte[d.Stride * rows];
            for (int x = 0; x < cols; x++)
                for (int y = 0; y < rows; y++)
                {
                    int c = counts[x, y];
                    if (c == 0) continue;
                    double v = Math.Log(1 + c) / lm;
                    int yy = flipY ? rows - 1 - y : y;
                    int o = yy * d.Stride + x * 4;
                    buf[o] = (byte)(tint.B * v); buf[o + 1] = (byte)(tint.G * v); buf[o + 2] = (byte)(tint.R * v); buf[o + 3] = 255;
                }
            Marshal.Copy(buf, 0, d.Scan0, buf.Length);
            bmp.UnlockBits(d);
            return bmp;
        }

        void DrawWave(Graphics g, Rectangle r, Font fs)
        {
            using (var bmp = Heat(wave, waveCols, 256, Color.FromArgb(140, 255, 160), true))
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(bmp, r);
            }
            using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255)) { DashStyle = DashStyle.Dot })
                foreach (int pct in new[] { 0, 25, 50, 75, 100 })
                {
                    float y = r.Bottom - 1 - (r.Height - 1) * pct / 100f;
                    g.DrawLine(pen, r.X, y, r.Right, y);
                    TextRenderer.DrawText(g, pct.ToString(), fs, new Point(r.X + 2, (int)y - (pct == 100 ? 0 : Theme.S(12))), Color.FromArgb(150, 160, 170));
                }
        }

        void DrawVector(Graphics g, Rectangle r)
        {
            using (var bmp = Heat(vec, 256, 256, Color.FromArgb(160, 220, 255), true))
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(bmp, r);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, rad = r.Width / 2f - 1;
            using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255))) { g.DrawEllipse(pen, cx - rad, cy - rad, rad * 2, rad * 2); g.DrawLine(pen, cx - rad, cy, cx + rad, cy); g.DrawLine(pen, cx, cy - rad, cx, cy + rad); }
            // 75 % colour-bar targets (R, Mg, B, Cy, G, Yl) in BT.709
            double[][] bars = { new[] { .75, 0, 0 }, new[] { .75, 0, .75 }, new[] { 0, 0, .75 }, new[] { 0, .75, .75 }, new[] { 0, .75, 0 }, new[] { .75, .75, 0 } };
            string[] names = { "R", "Mg", "B", "Cy", "G", "Yl" };
            using (var pen = new Pen(Color.FromArgb(160, 255, 200, 120)))
            using (var fs = new Font("Segoe UI", 7f))
                for (int i = 0; i < bars.Length; i++)
                {
                    double R = bars[i][0] * 255, G = bars[i][1] * 255, B = bars[i][2] * 255, Y = 0.2126 * R + 0.7152 * G + 0.0722 * B;
                    double cb = (B - Y) / 1.8556, cr = (R - Y) / 1.5748;
                    float px = cx + (float)(cb / 128.0 * rad), py = cy - (float)(cr / 128.0 * rad);
                    g.DrawRectangle(pen, px - 4, py - 4, 8, 8);
                    TextRenderer.DrawText(g, names[i], fs, new Point((int)px + 5, (int)py - 6), Color.FromArgb(200, 255, 210, 140));
                }
            // skin-tone line (about 123°)
            using (var pen = new Pen(Color.FromArgb(110, 255, 170, 120)) { DashStyle = DashStyle.Dash })
            {
                double a = 123 * Math.PI / 180;
                g.DrawLine(pen, cx, cy, cx + (float)(Math.Cos(a) * rad), cy - (float)(Math.Sin(a) * rad));
            }
            g.SmoothingMode = SmoothingMode.None;
        }

        void DrawHist(Graphics g, Rectangle r)
        {
            int max = 1;
            for (int i = 1; i < 255; i++) max = Math.Max(max, Math.Max(hr[i], Math.Max(hg[i], hb[i])));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var ch in new[] { new { h = hr, c = Color.FromArgb(110, 255, 80, 80) }, new { h = hg, c = Color.FromArgb(110, 80, 255, 120) }, new { h = hb, c = Color.FromArgb(110, 90, 150, 255) } })
            {
                var pts = new PointF[258];
                pts[0] = new PointF(r.X, r.Bottom);
                for (int i = 0; i < 256; i++)
                    pts[i + 1] = new PointF(r.X + r.Width * i / 255f, r.Bottom - Math.Min(r.Height, (float)ch.h[i] / max * r.Height));
                pts[257] = new PointF(r.Right, r.Bottom);
                using (var b = new SolidBrush(ch.c)) g.FillPolygon(b, pts);
            }
            g.SmoothingMode = SmoothingMode.None;
        }
    }
}
