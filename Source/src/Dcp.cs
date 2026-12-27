using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace FFmpegForge
{
    public class DcpSettings
    {
        public string Title = "", Container = "flat", Kind = "short", Language = "FR"; public int Mbps = 125; public bool K4;      // container: flat 1.85, scope 2.39, full
        public Dictionary<string, object> Write() { return new Dictionary<string, object> { { "title", Title }, { "container", Container }, { "ckind", Kind }, { "lang", Language }, { "mbps", Mbps }, { "k4", K4 ? 1 : 0 } }; }
        public static DcpSettings Parse(Dictionary<string, object> d) { return new DcpSettings { Title = MiniJson.Str(d, "title") ?? "", Container = MiniJson.Str(d, "container") ?? "flat", Kind = MiniJson.Str(d, "ckind") ?? "short", Language = MiniJson.Str(d, "lang") ?? "FR", Mbps = Math.Max(50, Math.Min(230, (int)MiniJson.Num(d, "mbps", 125))), K4 = MiniJson.Num(d, "k4", 0) == 1 }; }
        public void Size(out int w, out int h) { w = Container == "scope" || Container == "full" ? 2048 : 1998; h = Container == "scope" ? 858 : 1080; if (K4) { w *= 2; h *= 2; } }
    }

    /// 5.0 — Digital Cinema Package (SMPTE, not encrypted): JPEG 2000 X'Y'Z' 12-bit pictures and 24-bit sound in MXF track files, CPL, PKL, ASSETMAP.
    /// The MXF writer follows SMPTE 429-4 / 429-3 (operational pattern OP-Atom, frame wrapping); it was written for FFmpeg Forge.
    public static class Dcp
    {
        // ------------------------------------------------------------------ colour: BT.709 (gamma 2.4) -> X'Y'Z' (gamma 2.6, 48 cd/m2 in 52.37)
        public static string XyzLut()
        {
            string f = Path.Combine(Fx.TempDir("dcp"), "bt709-xyz-v1.cube"); if (File.Exists(f)) return f;
            ColorGrade.WriteCube(f, 49, (r, g, b) => { double R = Math.Pow(r, 2.4), G = Math.Pow(g, 2.4), B = Math.Pow(b, 2.4), k = 48.0 / 52.37; Func<double, double> e = v => Math.Pow(Math.Max(0, Math.Min(1, v * k)), 1 / 2.6); return new[] { e(0.4123908 * R + 0.3575843 * G + 0.1804808 * B), e(0.2126390 * R + 0.7151687 * G + 0.0721923 * B), e(0.0193308 * R + 0.1191948 * G + 0.9505322 * B) }; }, "BT.709 to DCI X'Y'Z'"); return f;
        }

        // ------------------------------------------------------------------ MXF
        static byte[] Hex(string s) { s = s.Replace(".", "").Replace(" ", ""); var b = new byte[s.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = System.Convert.ToByte(s.Substring(i * 2, 2), 16); return b; }
        static byte[] BE(long v, int n) { var b = new byte[n]; for (int i = n - 1; i >= 0; i--) { b[i] = (byte)v; v >>= 8; } return b; }
        static byte[] Cat(params byte[][] p) { var r = new byte[p.Sum(x => x.Length)]; int o = 0; foreach (var x in p) { Buffer.BlockCopy(x, 0, r, o, x.Length); o += x.Length; } return r; }
        static byte[] U16(string s) { return Encoding.BigEndianUnicode.GetBytes(s); }
        /// RFC 4122 bytes of an identifier (Guid.ToByteArray swaps the first groups).
        static byte[] Id(Guid g) { return Hex(g.ToString("N")); }
        static byte[] New() { return Id(Guid.NewGuid()); }
        static byte[] Refs(params byte[][] l) { return Cat(BE(l.Length, 4), BE(16, 4), Cat(l)); }
        static byte[] Umid(byte[] uuid) { return Cat(Hex("060a2b340101010501010f2013000000"), uuid); }
        static byte[] Stamp(DateTime t) { return new[] { (byte)(t.Year >> 8), (byte)t.Year, (byte)t.Month, (byte)t.Day, (byte)t.Hour, (byte)t.Minute, (byte)t.Second, (byte)0 }; }

        // local tag -> universal label (SMPTE 377 / 422 dictionaries)
        static readonly string[] Primer = ("0201 060e2b34010101020407010000000000,0202 060e2b34010101020702020101030000,1001 060e2b34010101020601010406090000,1101 060e2b34010101020601010301000000,1102 060e2b34010101020601010302000000,1201 060e2b34010101020702010301040000,1501 060e2b34010101020702010301050000,1502 060e2b34010101020404010102060000,1503 060e2b34010101010404010105000000,1901 060e2b34010101020601010405010000,1902 060e2b34010101020601010405020000,2701 060e2b34010101020601010601000000,3001 060e2b34010101010406010100000000,3002 060e2b34010101010406010200000000,3004 060e2b34010101020601010401020000,3006 060e2b34010101050601010305000000," +
            "3201 060e2b34010101020401060100000000,3202 060e2b34010101010401050201000000,3203 060e2b34010101010401050202000000,320c 060e2b34010101010401030104000000,320e 060e2b34010101010401010101000000,3401 060e2b34010101020401050306000000,3406 060e2b3401010105040105030b000000,3407 060e2b3401010105040105030c000000,3b02 060e2b34010101020702011002040000,3b03 060e2b34010101020601010402010000,3b05 060e2b34010101020301020105000000,3b06 060e2b34010101020601010406040000,3b07 060e2b34010101020301020104000000,3b08 060e2b34010101040601010401080000,3b09 060e2b34010101050102020300000000,3b0a 060e2b34010101050102021002010000,3b0b 060e2b34010101050102021002020000," +
            "3c01 060e2b34010101020520070102010000,3c02 060e2b34010101020520070103010000,3c03 060e2b34010101020520070104000000,3c04 060e2b34010101020520070105010000,3c05 060e2b34010101020520070107000000,3c06 060e2b34010101020702011002030000,3c07 060e2b3401010102052007010a000000,3c08 060e2b34010101020520070106010000,3c09 060e2b34010101020520070101000000,3c0a 060e2b34010101010101150200000000,3d01 060e2b34010101040402030304000000,3d02 060e2b34010101040402030104000000,3d03 060e2b34010101050402030101010000,3d07 060e2b34010101050402010104000000,3d09 060e2b34010101050402030305000000,3d0a 060e2b34010101050402030201000000,3d32 060e2b34010101070402010105000000," +
            "3f05 060e2b34010101040406020100000000,3f06 060e2b34010101040103040500000000,3f07 060e2b34010101040103040400000000,3f08 060e2b34010101040404040101000000,3f09 060e2b34010101050404040106000000,3f0a 060e2b34010101050404040205000000,3f0b 060e2b34010101050530040600000000,3f0c 060e2b3401010105070201030 10a0000,3f0d 060e2b34010101050702020101020000,3f0e 060e2b34010101050404040107000000,4401 060e2b34010101010101151000000000,4402 060e2b34010101010103030201000000,4403 060e2b34010101020601010406050000,4404 060e2b34010101020702011002050000,4405 060e2b34010101020702011001030000,4701 060e2b34010101020601010402030000,4801 060e2b34010101020107010100000000,4802 060e2b34010101020107010201000000,4803 060e2b34010101020601010402040000,4804 060e2b34010101020104010300000000,4b01 060e2b34010101020530040500000000,4b02 060e2b34010101020702010301030000," +
            "fff2 060e2b340101010a040106030d000000,fff3 060e2b340101010a040106030c000000,fff4 060e2b340101010a040106030b000000,fff5 060e2b340101010a040106030a000000,fff6 060e2b340101010a0401060309000000,fff7 060e2b340101010a0401060308000000,fff8 060e2b340101010a0401060307000000,fff9 060e2b340101010a0401060306000000,fffa 060e2b340101010a0401060305000000,fffb 060e2b340101010a0401060304000000,fffc 060e2b340101010a0401060303000000,fffd 060e2b340101010a0401060302000000,fffe 060e2b340101010a0401060301000000,ffff 060e2b34010101090601010406100000").Split(',');

        /// Writes one track file while its frames arrive.
        class Mxf : IDisposable
        {
            const int HeaderSize = 16384; readonly FileStream f; readonly bool pic; readonly int fps, w, h, ch; public readonly Guid Asset = Guid.NewGuid(); readonly List<long> pos = new List<long>(); long body; byte[] siz, cod, qcd; int frameBytes; readonly byte[] key, container;
            public int Count { get { return pos.Count; } }
            public Mxf(string path, bool picture, int rate, int width, int height, int channels) { pic = picture; fps = rate; w = width; h = height; ch = channels; f = new FileStream(path, FileMode.Create, FileAccess.ReadWrite); f.Write(new byte[HeaderSize], 0, HeaderSize); key = Hex(pic ? "060e2b34010201010d01030115010801" : "060e2b34010201010d01030116010101"); container = Hex(pic ? "060e2b34040101070d010301020c0100" : "060e2b34040101010d01030102060100"); var p = Partition("03", 0x4000, 0, 0, 0, 0, 1); f.Write(p, 0, p.Length); }
            static byte[] Klv(byte[] k, byte[] v) { return Cat(k, new[] { (byte)0x83 }, BE(v.Length, 3), v); }
            byte[] Partition(string kind, long self, long foot, long headBytes, long idxBytes, int idxSid, int bodySid)
            {
                var g = pic ? new[] { Hex("060e2b34040101030d010301027f0100"), container } : new[] { container, Hex("060e2b34040101030d010301027f0100") };
                return Klv(Hex("060e2b34020501010d010201 01" + kind + "0400"), Cat(BE(1, 2), BE(2, 2), BE(1, 4), BE(self, 8), BE(kind == "04" ? HeaderSize : 0, 8), BE(foot, 8), BE(headBytes, 8), BE(idxBytes, 8), BE(idxSid, 4), BE(kind == "03" ? 0 : 0, 8), BE(bodySid, 4), Hex("060e2b34040101020d01020110000000"), BE(2, 4), BE(16, 4), g[0], g[1]));
            }
            public void Frame(byte[] d, int n)
            {
                if (pic && siz == null) Markers(d, n); if (!pic) frameBytes = n; pos.Add(body); f.Write(key, 0, 16); var l = Cat(new[] { (byte)0x83 }, BE(n, 3)); f.Write(l, 0, 4); f.Write(d, 0, n); body += 20 + n;
            }
            void Markers(byte[] d, int n) { int p = 2; while (p + 4 < n) { int m = d[p + 1], len = d[p + 2] << 8 | d[p + 3]; if (m == 0x90) break; var v = new byte[len - 2]; Buffer.BlockCopy(d, p + 4, v, 0, v.Length); if (m == 0x51) siz = v; else if (m == 0x52) cod = v; else if (m == 0x5c) qcd = v; p += 2 + len; } }
            static byte[] Set(string ul, params object[] kv) { var m = new List<byte[]>(); for (int i = 0; i < kv.Length; i += 2) { var v = (byte[])kv[i + 1]; if (v == null) continue; m.Add(Hex((string)kv[i])); m.Add(BE(v.Length, 2)); m.Add(v); } return Klv(Hex("060e2b34025301010d010101 01" + ul + "00"), Cat(m.ToArray())); }
            public void Close()
            {
                long foot = f.Position, n = pos.Count; var er = Cat(BE(fps, 4), BE(1, 4)); var ix = new List<byte[]>();
                // index table: segments of 5000 frames for the pictures, one constant size for the sound
                if (pic) for (int s = 0; s < n; s += 5000)
                    {
                        int c = (int)Math.Min(5000, n - s); var e = new byte[8 + c * 11]; Buffer.BlockCopy(BE(c, 4), 0, e, 0, 4); Buffer.BlockCopy(BE(11, 4), 0, e, 4, 4); for (int i = 0; i < c; i++) { int o = 8 + i * 11; e[o + 2] = 0x80; Buffer.BlockCopy(BE(pos[s + i], 8), 0, e, o + 3, 8); }
                        ix.Add(IndexSet(er, s, c, 0, Hex("0000000100000006000000000000"), e));
                    }
                else ix.Add(IndexSet(er, 0, n, frameBytes + 20, null, Hex("000000000000000b"))); var ib = Cat(ix.ToArray()); var fp = Partition("04", foot, foot, 0, ib.Length, 0x81, 0); f.Write(fp, 0, fp.Length); f.Write(ib, 0, ib.Length); int rl = 60;
                var rip = Klv(Hex("060e2b34020501010d01020101110100"), Cat(BE(0, 4), BE(0, 8), BE(1, 4), BE(HeaderSize, 8), BE(0, 4), BE(foot, 8), BE(rl, 4))); f.Write(rip, 0, rip.Length);
                var hd = Header(n, er, foot); f.Seek(0, SeekOrigin.Begin); f.Write(hd, 0, hd.Length); f.Flush(); f.Dispose();
            }
            static byte[] IndexSet(byte[] er, long start, long dur, int size, byte[] delta, byte[] entries) { var b = Set("0101", "3c0a", New(), "3f0b", er, "3f0c", BE(start, 8), "3f0d", BE(dur, 8), "3f05", BE(size, 4), "3f06", BE(0x81, 4), "3f07", BE(1, 4), "3f08", BE(0, 1), "3f0e", BE(0, 1), "3f09", delta, "3f0a", entries); Buffer.BlockCopy(Hex("060e2b34025301010d01020101100100"), 0, b, 0, 16); return b; }
            byte[] Header(long n, byte[] er, long foot)
            {
                var t = Stamp(DateTime.UtcNow); byte[] idP = New(), cs = New(), mp = New(), ecd = New(), sp = New(), desc = New(), sub = New(), umF = Umid(Id(Asset)), umM = Umid(New()), dT = Hex("060e2b34040101010103020101000000"), dE = Hex(pic ? "060e2b34040101010103020201000000" : "060e2b34040101010103020202000000"), dur = BE(n, 8), z8 = new byte[8]; var pr = new List<byte[]> { BE(Primer.Length, 4), BE(18, 4) }; foreach (var x in Primer) pr.Add(Hex(x));
                string tn = pic ? "Picture Track" : "Sound Track"; var l = new List<byte[]> { Klv(Hex("060e2b34020501010d01020101050100"), Cat(pr.ToArray())) };
                l.Add(Set("012f", "3c0a", New(), "3b02", t, "3b05", BE(0x102, 2), "3b07", BE(1, 4), "3b08", sp, "3b06", Refs(idP), "3b03", cs, "3b09", Hex("060e2b34040101020d01020110000000"), "3b0a", Refs(container), "3b0b", Cat(BE(0, 4), BE(16, 4))));
                l.Add(Set("0130", "3c0a", idP, "3c09", New(), "3c01", U16("FFmpeg Forge"), "3c02", U16("FFmpeg Forge DCP writer"), "3c03", Cat(BE(5, 2), new byte[8]), "3c04", U16(AppInfo.Version), "3c05", Hex("6f0b5a3e8d1f4c0f9b7a2f5e4d3c2b1a"), "3c06", t, "3c08", U16("Windows")));
                l.Add(Set("0118", "3c0a", cs, "1901", Refs(sp, mp), "1902", Refs(ecd))); l.Add(Set("0123", "3c0a", ecd, "2701", umF, "3f06", BE(0x81, 4), "3f07", BE(1, 4)));
                Action<byte[], byte[], string, byte[], byte[], int, byte[], int> pack = (uid, um, name, dsc, src, srcTrack, own, num) =>
                {
                    byte[] t1 = New(), t2 = New(), s1 = New(), s2 = New(), tc = New(), sc = New(); l.Add(Set(dsc == null ? "0136" : "0137", "3c0a", uid, "4401", um, "4402", U16(name), "4405", t, "4404", t, "4403", Refs(t1, t2), "4701", dsc));
                    l.Add(Set("013b", "3c0a", t1, "4801", BE(1, 4), "4804", BE(0, 4), "4802", U16("Timecode Track"), "4803", s1, "4b01", er, "4b02", z8)); l.Add(Set("010f", "3c0a", s1, "0201", dT, "0202", dur, "1001", Refs(tc))); l.Add(Set("0114", "3c0a", tc, "0201", dT, "0202", dur, "1502", BE(fps, 2), "1501", z8, "1503", BE(0, 1)));
                    l.Add(Set("013b", "3c0a", t2, "4801", BE(2, 4), "4804", BE(num, 4), "4802", U16(tn), "4803", s2, "4b01", er, "4b02", z8)); l.Add(Set("010f", "3c0a", s2, "0201", dE, "0202", dur, "1001", Refs(sc))); l.Add(Set("0111", "3c0a", sc, "0201", dE, "0202", dur, "1201", z8, "1101", src, "1102", BE(srcTrack, 4)));
                };
                pack(mp, umM, "Material Package", null, umF, 2, null, 0); pack(sp, umF, pic ? "File Package: SMPTE 429-4 frame wrapping of JPEG 2000 codestreams" : "File Package: SMPTE 382M frame wrapping of wave audio", desc, new byte[32], 0, null, pic ? 0x15010801 : 0x16010101);
                if (pic)
                {
                    l.Add(Set("0129", "3c0a", desc, "ffff", Refs(sub), "3006", BE(2, 4), "3001", er, "3002", dur, "3004", container, "320c", BE(0, 1), "3203", BE(w, 4), "3202", BE(h, 4), "320e", Cat(BE(w, 4), BE(h, 4)), "3201", Hex(w > 2048 ? "060e2b34040101090401020203010104" : "060e2b34040101090401020203010103"), "3406", BE(4095, 4), "3407", BE(0, 4), "3401", new byte[16]));
                    Func<int, int, byte[]> S = (o, c) => { var b = new byte[c]; Buffer.BlockCopy(siz, o, b, 0, c); return b; }; l.Add(Set("015a", "3c0a", sub, "fffe", S(0, 2), "fffd", S(2, 4), "fffc", S(6, 4), "fffb", S(10, 4), "fffa", S(14, 4), "fff9", S(18, 4), "fff8", S(22, 4), "fff7", S(26, 4), "fff6", S(30, 4), "fff5", S(34, 2), "fff4", Cat(BE(3, 4), BE(3, 4), S(36, 9)), "fff3", cod, "fff2", qcd));
                }
                else l.Add(Set("0148", "3c0a", desc, "3006", BE(2, 4), "3001", er, "3002", dur, "3004", container, "3d03", Cat(BE(48000, 4), BE(1, 4)), "3d02", BE(0, 1), "3d07", BE(ch, 4), "3d01", BE(24, 4), "3d0a", BE(ch * 3, 2), "3d09", BE(48000 * ch * 3, 4), "3d32", ch == 6 ? Hex("060e2b340401010b0402021003010100") : null));
                var meta = Cat(l.ToArray()); int fill = HeaderSize - 140 - meta.Length - 20; var hd = Cat(Partition("02", 0, foot, HeaderSize - 140, 0, 0, 0), meta, Klv(Hex("060e2b34010101020301021001000000"), new byte[fill])); return hd;
            }
            public void Dispose() { try { f.Dispose(); } catch { } }
        }

        // ------------------------------------------------------------------ package
        static int EditRate(double f) { foreach (var r in new[] { 24, 25, 30, 48, 50, 60 }) if (Math.Abs(f - r) < 0.13) return r; return f > 40 ? 48 : 24; }

        /// Writes the DCP folder outPath. The pictures go straight from the encoder into the MXF file (no thousands of picture files on the disk).
        public static int Make(Job j, DcpSettings s, string outPath, string work, Action<double> prog, Action<string> log, Func<bool> cancel, out string err)
        {
            err = null; Directory.CreateDirectory(outPath); double sf = j.FpsDen > 0 ? (double)j.FpsNum / j.FpsDen : 24; int fps = EditRate(sf), w, h; s.Size(out w, out h); if (s.K4 && fps > 30) { err = "A 4K DCP is limited to 30 frames per second."; return 2; } double speed = Math.Abs(sf - fps) < 0.13 ? fps / sf : 1; string title = s.Title.Trim().Length > 0 ? s.Title.Trim() : Path.GetFileNameWithoutExtension(j.Path); int bytes = (int)(s.Mbps * 1e6 / 8 / fps), max = (int)(250e6 / 8 / fps);
            log("DCP " + (s.K4 ? "4K" : "2K") + " " + s.Container + " " + w + "×" + h + ", " + fps + " fps" + (Math.Abs(speed - 1) > 1e-6 ? " (speed ×" + speed.ToString("0.0000", CultureInfo.InvariantCulture) + ", sound resampled)" : "") + ", " + s.Mbps + " Mbit/s"); Process d = null, e = null, a = null; var errs = new StringBuilder(); string pf = Path.Combine(outPath, "picture.mxf.part"), af = Path.Combine(outPath, "sound.mxf.part"); int frames = 0; Guid pid, aid;
            try
            {
                // 1. pictures
                var js = j.IsHdr ? Cinema.SdrChain(j, cancel, log) : null; string vf = (js != null ? js + "," : "") + (speed != 1 ? "setpts=PTS/" + Fx.F(speed) + "," : "") + "fps=" + fps + ",scale=" + w + ":" + h + ":force_original_aspect_ratio=decrease:flags=" + ForgeHq.ScaleFlags + ",pad=" + w + ":" + h + ":(ow-iw)/2:(oh-ih)/2:color=black,setsar=1,format=gbrp16le,lut3d=file='" + Fx.FilterPath(XyzLut()) + "':interp=tetrahedral,format=rgb48le";
                d = FrameLab.Start("-hide_banner -nostdin -loglevel error -i " + Fx.Q(j.Path) + " -map 0:v:0 -an -sn -vf \"" + vf + "\" -f rawvideo -", false); double ratio = w * (double)h * 4.5 / bytes; e = FrameLab.Start("-hide_banner -nostdin -loglevel error -f rawvideo -pix_fmt xyz12le -s " + w + "x" + h + " -framerate " + fps + " -i - -c:v libopenjpeg -format j2k -profile:v " + (s.K4 ? "cinema4k -cinema_mode 4k_24" : "cinema2k -cinema_mode 2k_" + (fps >= 48 ? "48" : "24")) + " -compression_level " + Math.Max(1, (int)Math.Round(ratio)) + " -f image2pipe -", true);
                DataReceivedEventHandler eh = (q, x) => { if (x.Data != null) lock (errs) if (errs.Length < 4000) errs.AppendLine(x.Data); }; foreach (var p in new[] { d, e }) { p.ErrorDataReceived += eh; p.BeginErrorReadLine(); } var dd = d; var ee = e; new Thread(() => { try { dd.StandardOutput.BaseStream.CopyTo(ee.StandardInput.BaseStream, 1 << 20); ee.StandardInput.Close(); } catch { } }) { IsBackground = true }.Start();
                double total = Math.Max(1, j.Duration / speed * fps); int big = 0; using (var m = new Mxf(pf, true, fps, w, h, 0)) { var rd = new J2k(e.StandardOutput.BaseStream); byte[] fr; int n; while ((fr = rd.Next(out n)) != null) { if (cancel()) { err = "Cancelled."; return -1; } if (n > max) big++; m.Frame(fr, n); if (++frames % 6 == 0) prog(0.9 * Math.Min(1, frames / total)); } e.WaitForExit(20000); if (frames == 0) { err = errs.Length > 0 ? errs.ToString().Trim() : "The JPEG 2000 encoder wrote no picture (this FFmpeg has no libopenjpeg)."; return 3; } m.Close(); pid = m.Asset; } if (big > 0) log("Warning: " + big + " pictures above 250 Mbit/s: lower the bit rate."); log(frames + " pictures written");
                // 2. sound: 5.1, 24-bit, 48 kHz, exactly the length of the pictures
                int per = 48000 / fps * 6 * 3; string map = j.AudioChannels >= 6 ? "aformat=channel_layouts=5.1" : j.AudioChannels == 1 ? "pan=5.1|FC=c0" : "aformat=channel_layouts=stereo,pan=5.1|FL=FL|FR=FR"; a = FrameLab.Start(j.HasAudio ? "-hide_banner -nostdin -loglevel error -i " + Fx.Q(j.Path) + " -map 0:a:0 -vn -af \"" + (speed != 1 ? "atempo=" + speed.ToString("0.0000000", CultureInfo.InvariantCulture) + "," : "") + "aresample=48000:resampler=soxr:precision=28," + map + ",apad\" -c:a pcm_s24le -f s24le -" : "-hide_banner -nostdin -loglevel error -f lavfi -i anullsrc=r=48000:cl=5.1 -c:a pcm_s24le -f s24le -", false); a.ErrorDataReceived += eh; a.BeginErrorReadLine();
                using (var m = new Mxf(af, false, fps, 0, 0, 6)) { var b = new byte[per]; var st = a.StandardOutput.BaseStream; for (int i = 0; i < frames; i++) { int got = 0; while (got < per) { int n = st.Read(b, got, per - got); if (n <= 0) break; got += n; } if (got < per) { if (i == 0) { log("soxr resampler not available: standard resampler"); try { a.Kill(); } catch { } a.Dispose(); a = FrameLab.Start("-hide_banner -nostdin -loglevel error -i " + Fx.Q(j.Path) + " -map 0:a:0 -vn -af \"" + (speed != 1 ? "atempo=" + speed.ToString("0.0000000", CultureInfo.InvariantCulture) + "," : "") + "aresample=48000," + map + ",apad\" -c:a pcm_s24le -f s24le -", false); a.ErrorDataReceived += eh; a.BeginErrorReadLine(); st = a.StandardOutput.BaseStream; got = 0; while (got < per) { int n = st.Read(b, got, per - got); if (n <= 0) break; got += n; } } if (got < per) Array.Clear(b, got, per - got); } m.Frame(b, per); if (i % 500 == 0 && cancel()) { err = "Cancelled."; return -1; } } m.Close(); aid = m.Asset; }
                // 3. the XML documents
                prog(0.93); string date = DateTime.Now.ToString("yyyyMMdd"), nm = Clean(title) + "_" + (s.Kind == "feature" ? "FTR" : s.Kind == "trailer" ? "TLR" : s.Kind == "advertisement" ? "ADV" : s.Kind == "test" ? "TST" : "SHR") + "_" + (s.Container == "scope" ? "S" : s.Container == "full" ? "C" : "F") + (s.K4 ? "-" : "") + "_" + s.Language.ToUpperInvariant() + "-XX_51_" + (s.K4 ? "4K" : "2K") + "_" + date + "_SMPTE_OV"; if (s.K4) nm = nm.Replace("-_", "_"); string pn = "j2c_" + pid + ".mxf", an = "pcm_" + aid + ".mxf"; Replace(pf, Path.Combine(outPath, pn)); Replace(af, Path.Combine(outPath, an));
                Guid cpl = Guid.NewGuid(), pkl = Guid.NewGuid(), am = Guid.NewGuid(), reel = Guid.NewGuid(); string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "+00:00", cn = "cpl_" + cpl + ".xml", kn = "pkl_" + pkl + ".xml", x0 = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n", cr = "FFmpeg Forge " + AppInfo.Version; string ph = Sha(Path.Combine(outPath, pn)), ah = Sha(Path.Combine(outPath, an)); if (cancel()) { err = "Cancelled."; return -1; }
                Func<Guid, string, string, string> asset = (id, tag, extra) => "        <" + tag + ">\n          <Id>urn:uuid:" + id + "</Id>\n          <EditRate>" + fps + " 1</EditRate>\n          <IntrinsicDuration>" + frames + "</IntrinsicDuration>\n          <EntryPoint>0</EntryPoint>\n          <Duration>" + frames + "</Duration>\n          <Hash>" + (tag == "MainPicture" ? ph : ah) + "</Hash>\n" + extra + "        </" + tag + ">\n";
                string cx = x0 + "<CompositionPlaylist xmlns=\"http://www.smpte-ra.org/schemas/429-7/2006/CPL\">\n  <Id>urn:uuid:" + cpl + "</Id>\n  <AnnotationText>" + X(nm) + "</AnnotationText>\n  <IssueDate>" + now + "</IssueDate>\n  <Issuer>" + cr + "</Issuer>\n  <Creator>" + cr + "</Creator>\n  <ContentTitleText>" + X(nm) + "</ContentTitleText>\n  <ContentKind>" + s.Kind + "</ContentKind>\n  <ContentVersion>\n    <Id>urn:uuid:" + Guid.NewGuid() + "</Id>\n    <LabelText>" + X(nm) + "</LabelText>\n  </ContentVersion>\n  <RatingList/>\n  <ReelList>\n    <Reel>\n      <Id>urn:uuid:" + reel + "</Id>\n      <AssetList>\n" + asset(pid, "MainPicture", "          <FrameRate>" + fps + " 1</FrameRate>\n          <ScreenAspectRatio>" + w + " " + h + "</ScreenAspectRatio>\n") + asset(aid, "MainSound", "          <Language>" + s.Language.ToLowerInvariant() + "</Language>\n") + "      </AssetList>\n    </Reel>\n  </ReelList>\n</CompositionPlaylist>\n"; Put(outPath, cn, cx);
                Func<Guid, string, string, string> pa = (id, file, type) => "    <Asset>\n      <Id>urn:uuid:" + id + "</Id>\n      <Hash>" + (file == pn ? ph : file == an ? ah : Sha(Path.Combine(outPath, file))) + "</Hash>\n      <Size>" + new FileInfo(Path.Combine(outPath, file)).Length + "</Size>\n      <Type>" + type + "</Type>\n      <OriginalFileName>" + file + "</OriginalFileName>\n    </Asset>\n";
                Put(outPath, kn, x0 + "<PackingList xmlns=\"http://www.smpte-ra.org/schemas/429-8/2007/PKL\">\n  <Id>urn:uuid:" + pkl + "</Id>\n  <AnnotationText>" + X(nm) + "</AnnotationText>\n  <IssueDate>" + now + "</IssueDate>\n  <Issuer>" + cr + "</Issuer>\n  <Creator>" + cr + "</Creator>\n  <AssetList>\n" + pa(cpl, cn, "text/xml") + pa(pid, pn, "application/mxf") + pa(aid, an, "application/mxf") + "  </AssetList>\n</PackingList>\n");
                Func<Guid, string, bool, string> ma = (id, file, isP) => "    <Asset>\n      <Id>urn:uuid:" + id + "</Id>\n" + (isP ? "      <PackingList>true</PackingList>\n" : "") + "      <ChunkList>\n        <Chunk>\n          <Path>" + file + "</Path>\n          <VolumeIndex>1</VolumeIndex>\n          <Offset>0</Offset>\n          <Length>" + new FileInfo(Path.Combine(outPath, file)).Length + "</Length>\n        </Chunk>\n      </ChunkList>\n    </Asset>\n";
                Put(outPath, "ASSETMAP.xml", x0 + "<AssetMap xmlns=\"http://www.smpte-ra.org/schemas/429-9/2007/AM\">\n  <Id>urn:uuid:" + am + "</Id>\n  <Creator>" + cr + "</Creator>\n  <VolumeCount>1</VolumeCount>\n  <IssueDate>" + now + "</IssueDate>\n  <Issuer>" + cr + "</Issuer>\n  <AssetList>\n" + ma(pkl, kn, true) + ma(cpl, cn, false) + ma(pid, pn, false) + ma(aid, an, false) + "  </AssetList>\n</AssetMap>\n"); Put(outPath, "VOLINDEX.xml", x0 + "<VolumeIndex xmlns=\"http://www.smpte-ra.org/schemas/429-9/2007/AM\">\n  <Index>1</Index>\n</VolumeIndex>\n");
                log("DCP ready: " + nm); prog(1); return 0;
            }
            catch (Exception ex) { err = errs.Length > 0 ? errs.ToString().Trim() : ex.Message; return -2; }
            finally { foreach (var p in new[] { d, e, a }) if (p != null) { try { if (!p.HasExited) p.Kill(); } catch { } p.Dispose(); } foreach (var x in new[] { pf, af }) try { if (File.Exists(x)) File.Delete(x); } catch { } }
        }
        static void Replace(string a, string b) { if (File.Exists(b)) File.Delete(b); File.Move(a, b); }
        static void Put(string dir, string n, string x) { File.WriteAllText(Path.Combine(dir, n), x, new UTF8Encoding(false)); }
        static string X(string s) { return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); }
        static string Clean(string s) { var b = new StringBuilder(); foreach (char c in s.Normalize(NormalizationForm.FormD)) if (c < 128 && char.IsLetterOrDigit(c)) b.Append(c); else if (c == ' ' || c == '-' || c == '_') b.Append('-'); string r = b.ToString().Trim('-'); return r.Length == 0 ? "Untitled" : r.Length > 40 ? r.Substring(0, 40) : r; }
        static string Sha(string f) { using (var h = SHA1.Create()) using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)) return System.Convert.ToBase64String(h.ComputeHash(s)); }

        /// Cuts a stream of JPEG 2000 codestreams into pictures (tile-part lengths, no search for markers inside the data).
        class J2k
        {
            readonly Stream s; byte[] b = new byte[4 << 20]; public J2k(Stream st) { s = new BufferedStream(st, 1 << 20); }
            bool Read(int at, int n) { if (at + n > b.Length) Array.Resize(ref b, Math.Max(b.Length * 2, at + n)); int g = 0; while (g < n) { int k = s.Read(b, at + g, n - g); if (k <= 0) return false; g += k; } return true; }
            public byte[] Next(out int n)
            {
                n = 0; if (!Read(0, 2)) return null; if (b[0] != 0xff || b[1] != 0x4f) throw new Exception("unexpected data from the JPEG 2000 encoder"); n = 2;
                while (true)
                {
                    if (!Read(n, 2)) throw new Exception("incomplete picture"); int m = b[n + 1]; n += 2; if (m == 0xd9) return b; if (!Read(n, 2)) throw new Exception("incomplete picture"); int len = b[n] << 8 | b[n + 1]; if (!Read(n + 2, len - 2)) throw new Exception("incomplete picture");
                    if (m == 0x90) { long psot = (long)b[n + 4] << 24 | (long)b[n + 5] << 16 | (long)b[n + 6] << 8 | b[n + 7]; int rest = (int)(psot - 2 - len); n += len; if (rest < 0 || !Read(n, rest)) throw new Exception("incomplete picture"); n += rest; } else n += len;
                }
            }
        }
    }
}
