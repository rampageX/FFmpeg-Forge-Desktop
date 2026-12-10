using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;

namespace FFmpegForge
{
    /// 4.1: 32K pictures (30720 × 17280). FFmpeg cannot hold a frame above ~268 megapixels, so the picture is rendered
    /// by FFmpeg at half size (16K, with the chosen upscaling model) and streamed as raw RGB; each row pair is enlarged
    /// ×2 here (Catmull-Rom, exact and seamless) and written straight into a PNG file (streaming zlib, low memory).
    public static class Huge32K
    {
        public const int BoxW = 30720, BoxH = 17280;

        /// Runs FFmpeg (args must end with a raw RGB output to pipe:1) and writes one PNG per frame.
        /// outPattern: a file path, or a pattern with {0} = frame number (1-based) for sequences.
        public static int Run(string args, int w2, int h2, int channels, bool deep, string outPattern, bool sequence, double expectedFrames,
                              Action<double> progress, Func<bool> cancel, out string error)
        {
            error = null;
            if(cancel())return -3;
            var psi = new ProcessStartInfo(Runner.FFmpeg, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = false
            };
            var err = new StringBuilder();
            int bps = deep ? 2 : 1;
            int rowBytes = w2 * channels * bps;
            int frames = 0;
            using (var p = new Process { StartInfo = psi })
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) { if (err.Length < 20000) err.AppendLine(e.Data); } };
                try { p.Start(); } catch (Exception ex) { error = "FFmpeg could not start: " + ex.Message; return -1; }
                p.BeginErrorReadLine();
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                var src = p.StandardOutput.BaseStream;
                var row = new byte[rowBytes];
                try
                {
                    while (true)
                    {
                        if (!ReadFull(src, row, rowBytes)) break;          // end of the stream: no more frames
                        frames++;
                        string path = sequence ? string.Format(outPattern, frames) : outPattern;
                        bool first = true;
                        int done = 0;
                        Func<byte[], bool> next = buf =>
                        {
                            if (first) { Buffer.BlockCopy(row, 0, buf, 0, rowBytes); first = false; return true; }
                            if (cancel()) return false;
                            bool ok = ReadFull(src, buf, rowBytes);
                            done++;
                            if (progress != null && (done & 63) == 0)
                                progress(sequence ? Math.Min(0.999, ((frames - 1) + done / (double)h2) / Math.Max(1, expectedFrames)) : Math.Min(0.999, done / (double)h2));
                            return ok;
                        };
                        string werr = WritePng(path, w2, h2, channels, deep, next);
                        if (werr != null) { error = werr; try { if (!p.HasExited) p.Kill(); } catch { } try { File.Delete(path); } catch { } return cancel() ? -3 : 2; }
                        if (!sequence) break;
                    }
                }
                catch (Exception ex) { error = ex.Message; try { if (!p.HasExited) p.Kill(); } catch { } return 2; }
                p.WaitForExit();
                if(cancel()){error="Cancelled.";return -3;}
                if(p.ExitCode!=0){lock(err)error=err.ToString();return p.ExitCode;}
                if (frames == 0)
                {
                    lock (err) error = "FFmpeg produced no picture.\n" + err.ToString().Trim();
                    return p.ExitCode != 0 ? p.ExitCode : 1;
                }
                if (progress != null) progress(1);
                return 0;
            }
        }

        static bool ReadFull(Stream s, byte[] buf, int n)
        {
            int got = 0;
            while (got < n)
            {
                int r = s.Read(buf, got, n - got);
                if (r <= 0) { if(got!=0)throw new EndOfStreamException("Truncated raw picture row.");return false; }
                got += r;
            }
            return true;
        }

        // Catmull-Rom ×2: output 2x  = (-3·p[x-2] + 29·p[x-1] + 111·p[x] - 9·p[x+1]) / 128
        //                 output 2x+1 = (-9·p[x-1] + 111·p[x] + 29·p[x+1] - 3·p[x+2]) / 128
        static void Horizontal(byte[] src, int w, int ch, bool deep, int[] dst)
        {
            Func<int, int, int> at = deep
                ? (Func<int, int, int>)((x, c) => { x = x < 0 ? 0 : (x >= w ? w - 1 : x); int i = (x * ch + c) * 2; return (src[i] << 8) | src[i + 1]; })
                : (x, c) => { x = x < 0 ? 0 : (x >= w ? w - 1 : x); return src[x * ch + c]; };
            Parallel.For(0, Math.Max(1, Environment.ProcessorCount), part =>
            {
                int n = Math.Max(1, Environment.ProcessorCount);
                int x0 = (int)((long)w * part / n), x1 = (int)((long)w * (part + 1) / n);
                for (int x = x0; x < x1; x++)
                    for (int c = 0; c < ch; c++)
                    {
                        int m2 = at(x - 2, c), m1 = at(x - 1, c), z = at(x, c), p1 = at(x + 1, c), p2 = at(x + 2, c);
                        dst[(2 * x) * ch + c] = -3 * m2 + 29 * m1 + 111 * z - 9 * p1;
                        dst[(2 * x + 1) * ch + c] = -9 * m1 + 111 * z + 29 * p1 - 3 * p2;
                    }
            });
        }

        /// Writes a PNG of (2·w2) × (2·h2) from h2 source rows given by next(buffer).
        static string WritePng(string path, int w2, int h2, int ch, bool deep, Func<byte[], bool> next)
        {
            int W = w2 * 2, H = h2 * 2, bps = deep ? 2 : 1, max = deep ? 65535 : 255;
            int rowBytes = w2 * ch * bps, outRow = W * ch * bps;
            var rows = new int[5][];
            for (int i = 0; i < 5; i++) rows[i] = new int[W * ch];
            var raw = new byte[rowBytes];
            int loaded = 0;      // source rows read so far
            Func<int, int[]> R = null;
            // ring buffer keyed by source row index (clamped)
            var ringIdx = new int[5]; for (int i = 0; i < 5; i++) ringIdx[i] = -1;
            bool eof = false;
            R = y =>
            {
                if (y < 0) y = 0;
                if (y >= h2) y = h2 - 1;
                while (loaded <= y && !eof)
                {
                    if (!next(raw)) { eof = true; break; }
                    var slot = rows[loaded % 5];
                    Horizontal(raw, w2, ch, deep, slot);
                    ringIdx[loaded % 5] = loaded;
                    loaded++;
                }
                if (eof && y >= loaded) return null;
                if (y < 0 || ringIdx[y % 5] != y) return null;
                return rows[y % 5];
            };
            var line = new byte[outRow + 1];
            try
            {
                using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                    var ihdr = new byte[13];
                    BE(ihdr, 0, (uint)W); BE(ihdr, 4, (uint)H);
                    ihdr[8] = (byte)(deep ? 16 : 8); ihdr[9] = (byte)(ch == 4 ? 6 : 2); ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
                    Chunk(fs, "IHDR", ihdr, 13);
                    using (var idat = new IdatStream(fs))
                    {
                        idat.Write(new byte[] { 0x78, 0x01 }, 0, 2);      // zlib header (fastest)
                        uint a1 = 1, a2 = 0;
                        using (var z = new DeflateStream(idat, CompressionLevel.Fastest, true))
                        {
                            var prev = new byte[outRow];
                            for (int y = 0; y < h2; y++)
                            {
                                for (int half = 0; half < 2; half++)
                                {
                                    // even output row 2y: rows y-2..y+1 ; odd output row 2y+1: rows y-1..y+2
                                    int b = half == 0 ? y - 2 : y - 1;
                                    var r0 = R(b); var r1 = R(b + 1); var r2 = R(b + 2); var r3 = R(b + 3);
                                    if (r0 == null || r1 == null || r2 == null || r3 == null)
                                    {
                                        // r0 may have been evicted only when b < y-2 (never); missing rows = truncated stream
                                        return "The picture stream ended early (FFmpeg stopped).";
                                    }
                                    int w0 = half == 0 ? -3 : -9, w1 = half == 0 ? 29 : 111, w2c = half == 0 ? 111 : 29, w3 = half == 0 ? -9 : -3;
                                    line[0] = 1;     // PNG filter "Sub"
                                    int n = W * ch;
                                    Parallel.For(0, Math.Max(1, Environment.ProcessorCount), part =>
                                    {
                                        int parts = Math.Max(1, Environment.ProcessorCount);
                                        int i0 = (int)((long)n * part / parts), i1 = (int)((long)n * (part + 1) / parts);
                                        for (int i = i0; i < i1; i++)
                                        {
                                            int v = (w0 * r0[i] + w1 * r1[i] + w2c * r2[i] + w3 * r3[i] + 8192) >> 14;
                                            if (v < 0) v = 0; else if (v > max) v = max;
                                            if (deep) { prev[i * 2] = (byte)(v >> 8); prev[i * 2 + 1] = (byte)v; }
                                            else prev[i] = (byte)v;
                                        }
                                    });
                                    int bpp = ch * bps;
                                    for (int i = 0; i < outRow; i++) line[i + 1] = (byte)(prev[i] - (i >= bpp ? prev[i - bpp] : 0));
                                    // Adler-32 of the uncompressed scanline
                                    for (int i = 0; i <= outRow; )
                                    {
                                        int end = Math.Min(outRow + 1, i + 5552);
                                        for (; i < end; i++) { a1 += line[i]; a2 += a1; }
                                        a1 %= 65521; a2 %= 65521;
                                    }
                                    z.Write(line, 0, outRow + 1);
                                }
                            }
                        }
                        var ad = new byte[4]; BE(ad, 0, (a2 << 16) | a1);
                        idat.Write(ad, 0, 4);
                    }
                    Chunk(fs, "IEND", new byte[0], 0);
                }
                return null;
            }
            catch (Exception ex) { return "PNG writer: " + ex.Message; }
        }

        static void BE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        static readonly uint[] crcTable = MakeCrc();
        static uint[] MakeCrc()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[n] = c; }
            return t;
        }
        static uint Crc(uint crc, byte[] b, int off, int len) { for (int i = off; i < off + len; i++) crc = crcTable[(crc ^ b[i]) & 0xff] ^ (crc >> 8); return crc; }

        static void Chunk(Stream s, string type, byte[] data, int len)
        {
            var hdr = new byte[8]; BE(hdr, 0, (uint)len);
            var t = Encoding.ASCII.GetBytes(type); Buffer.BlockCopy(t, 0, hdr, 4, 4);
            s.Write(hdr, 0, 8);
            if (len > 0) s.Write(data, 0, len);
            uint c = Crc(0xFFFFFFFFu, t, 0, 4); c = Crc(c, data, 0, len); c ^= 0xFFFFFFFFu;
            var cb = new byte[4]; BE(cb, 0, c); s.Write(cb, 0, 4);
        }

        /// Collects the zlib stream and writes it as IDAT chunks of 1 MB.
        class IdatStream : Stream
        {
            readonly Stream outS; readonly byte[] buf = new byte[1 << 20]; int n;
            public IdatStream(Stream o) { outS = o; }
            public override void Write(byte[] b, int off, int len)
            {
                while (len > 0)
                {
                    int k = Math.Min(len, buf.Length - n);
                    Buffer.BlockCopy(b, off, buf, n, k); n += k; off += k; len -= k;
                    if (n == buf.Length) FlushChunk();
                }
            }
            void FlushChunk() { if (n > 0) { Chunk(outS, "IDAT", buf, n); n = 0; } }
            protected override void Dispose(bool disposing) { if (disposing) FlushChunk(); base.Dispose(disposing); }
            public override void Flush() { }
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override int Read(byte[] b, int o, int c) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }
    }
}
