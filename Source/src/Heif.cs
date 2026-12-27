using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FFmpegForge
{
    /// 3.0.1.4 — HEIC writer. FFmpeg encodes the picture as one HEVC intra frame in an MP4 file (libx265); this class
    /// takes the HEVC decoder configuration (hvcC) and the coded frame from that MP4 and stores them as a HEIF still
    /// image (ISO/IEC 23008-12): ftyp 'heic' + meta (hdlr 'pict', pitm, iloc, iinf/infe 'hvc1', iprp: hvcC + ispe +
    /// colr, ipma) + mdat. FFmpeg itself has no HEIF muxer.
    public static class HeifWriter
    {
        class Box { public string Type; public long Start, PayloadStart, End; }

        static uint U32(byte[] b, long o) { return (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]); }
        static ulong U64(byte[] b, long o) { return ((ulong)U32(b, o) << 32) | U32(b, o + 4); }

        static List<Box> Children(byte[] b, long start, long end)
        {
            var list = new List<Box>();
            long p = start;
            while (p + 8 <= end)
            {
                long size = U32(b, p);
                string type = Encoding.ASCII.GetString(b, (int)p + 4, 4);
                long hdr = 8;
                if (size == 1) { size = (long)U64(b, p + 8); hdr = 16; }
                else if (size == 0) size = end - p;
                if (size < hdr || p + size > end) break;
                list.Add(new Box { Type = type, Start = p, PayloadStart = p + hdr, End = p + size });
                p += size;
            }
            return list;
        }

        static Box Find(byte[] b, Box parent, params string[] path)
        {
            Box cur = parent;
            foreach (var t in path)
            {
                long start = cur == null ? 0 : cur.PayloadStart, end = cur == null ? b.Length : cur.End;
                if (cur != null && cur.Type == "stsd") start += 8;                     // version/flags + entry count
                if (cur != null && (cur.Type == "hvc1" || cur.Type == "hev1")) start += 78;   // visual sample entry fields
                Box next = null;
                foreach (var c in Children(b, start, end)) if (c.Type == t) { next = c; break; }
                if (next == null) return null;
                cur = next;
            }
            return cur;
        }

        /// Converts the first frame of an MP4 (HEVC, 'hvc1') into a .heic file. Returns null on success, or an error.
        public static string FromMp4(string mp4, string heic, int width, int height, bool fullRange)
        {
            byte[] b = File.ReadAllBytes(mp4);
            var trak = Find(b, null, "moov", "trak");
            if (trak == null) return "HEIC: no video track in the encoded file.";
            var stbl = Find(b, trak, "mdia", "minf", "stbl");
            if (stbl == null) return "HEIC: incomplete encoded file.";
            var entry = Find(b, stbl, "stsd", "hvc1") ?? Find(b, stbl, "stsd", "hev1");
            if (entry == null) return "HEIC: the encoded frame is not HEVC.";
            var hvcC = Find(b, entry, "hvcC");
            if (hvcC == null) return "HEIC: missing HEVC configuration.";
            var stsz = Find(b, stbl, "stsz");
            var stco = Find(b, stbl, "stco");
            var co64 = Find(b, stbl, "co64");
            if (stsz == null || (stco == null && co64 == null)) return "HEIC: missing sample tables.";
            long sampleSize = U32(b, stsz.PayloadStart + 4);
            if (sampleSize == 0) sampleSize = U32(b, stsz.PayloadStart + 12);
            long offset = stco != null ? U32(b, stco.PayloadStart + 8) : (long)U64(b, co64.PayloadStart + 8);
            if (sampleSize <= 0 || offset + sampleSize > b.Length) return "HEIC: invalid sample.";
            if (width <= 0 || height <= 0)
            {
                var tkhd = Find(b, trak, "tkhd");
                if (tkhd != null)
                {
                    int v = b[tkhd.PayloadStart];
                    long o = tkhd.PayloadStart + (v == 1 ? 88 : 76);
                    width = (int)(U32(b, o) >> 16); height = (int)(U32(b, o + 4) >> 16);
                }
            }

            var hvcCBox = new byte[hvcC.End - hvcC.Start];
            Array.Copy(b, hvcC.Start, hvcCBox, 0, hvcCBox.Length);

            // ---- meta: written once with a placeholder offset, then the real offset is patched in ----
            var ftyp = BoxOf("ftyp", Cat(A("heic"), Be32(0), A("mif1"), A("heic")));
            var hdlr = Full("hdlr", 0, 0, Cat(Be32(0), A("pict"), Be32(0), Be32(0), Be32(0), new byte[] { 0 }));
            var pitm = Full("pitm", 0, 0, Be16(1));
            Func<uint, byte[]> iloc = off => Full("iloc", 0, 0, Cat(new byte[] { 0x44, 0x00 }, Be16(1), Be16(1), Be16(0), Be16(1), Be32(off), Be32((uint)sampleSize)));
            var infe = Full("infe", 2, 0, Cat(Be16(1), Be16(0), A("hvc1"), new byte[] { 0 }));
            var iinf = Full("iinf", 0, 0, Cat(Be16(1), infe));
            var ispe = Full("ispe", 0, 0, Cat(Be32((uint)width), Be32((uint)height)));
            // colr 'nclx': sRGB primaries (BT.709) and transfer, BT.601 matrix (FFmpeg's RGB → YUV conversion), limited range
            var colr = BoxOf("colr", Cat(A("nclx"), Be16(1), Be16(13), Be16(6), new byte[] { (byte)(fullRange ? 0x80 : 0x00) }));
            var ipco = BoxOf("ipco", Cat(hvcCBox, ispe, colr));
            var ipma = Full("ipma", 0, 0, Cat(Be32(1), Be16(1), new byte[] { 3, 0x81, 0x02, 0x03 }));
            var iprp = BoxOf("iprp", Cat(ipco, ipma));
            Func<uint, byte[]> meta = off => Full("meta", 0, 0, Cat(hdlr, pitm, iloc(off), iinf, iprp));
            int metaLen = meta(0).Length;
            uint dataOffset = (uint)(ftyp.Length + metaLen + 8);
            using (var fs = new FileStream(heic, FileMode.Create, FileAccess.Write))
            {
                fs.Write(ftyp, 0, ftyp.Length);
                var m = meta(dataOffset);
                fs.Write(m, 0, m.Length);
                var mdatHdr = Cat(Be32((uint)(8 + sampleSize)), A("mdat"));
                fs.Write(mdatHdr, 0, mdatHdr.Length);
                fs.Write(b, (int)offset, (int)sampleSize);
            }
            return null;
        }

        static byte[] A(string s) { return Encoding.ASCII.GetBytes(s); }
        static byte[] Be32(uint v) { return new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }; }
        static byte[] Be16(int v) { return new[] { (byte)(v >> 8), (byte)v }; }
        static byte[] Cat(params byte[][] parts)
        {
            var ms = new MemoryStream();
            foreach (var p in parts) ms.Write(p, 0, p.Length);
            return ms.ToArray();
        }
        static byte[] BoxOf(string type, byte[] payload) { return Cat(Be32((uint)(payload.Length + 8)), A(type), payload); }
        static byte[] Full(string type, int version, int flags, byte[] payload) { return BoxOf(type, Cat(new[] { (byte)version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags }, payload)); }
    }
}
