using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    /// 4.1: places the stems separated by Demucs (vocals, drums, bass, guitar, piano, other) in a real 7.1, a
    /// 7.1.6 channel bed (Atmos-style layout: 7.1 + 6 height channels). 2027.0: in 7.1.6 the stems stand one behind the
    /// other: the voice in front, then the synth, the strings, the guitar, the piano, and the other instruments at the back. Every stem gets its own position, the bass
    /// feeds the LFE, the ambience and the instruments are spread to the surrounds and the heights with small
    /// delays so the channels stay decorrelated (no phantom collapse). Channel-based: not Dolby Atmos objects.
    public static class DemucsRemix
    {
        public const string L71 = "7.1";       // FL FR FC LFE BL BR SL SR
        public const string L716 = "FL+FR+FC+LFE+BL+BR+SL+SR+TFL+TFR+TSL+TSR+TBL+TBR";
        public static readonly string[] Ch71 = { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR" };
        public static readonly string[] Ch716 = { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR", "TFL", "TFR", "TSL", "TSR", "TBL", "TBR" };
        public const int Bed71 = 0, Bed716 = 1;

        class Send { public string Pre; public Dictionary<string, string> G = new Dictionary<string, string>(); public bool Height; }

        static Send S(string pre, bool height, params string[] kv)
        {
            var s = new Send { Pre = pre, Height = height };
            for (int i = 0; i + 1 < kv.Length; i += 2) s.G[kv[i]] = kv[i + 1];
            return s;
        }

        /// Sends of one stem: an optional pre-filter (delay / EQ for decorrelation) and gains per channel.
        /// c0 = left of the stem, c1 = right.
        static List<Send> Sends(string stem)
        {
            switch (stem)
            {
                case "vocals": return new List<Send> {
                    S(null, false, "FC", "0.425*c0+0.425*c1", "FL", "0.18*c0", "FR", "0.18*c1"),
                    S("adelay=23|29,highpass=f=250,lowpass=f=9000", false, "SL", "0.11*c0", "SR", "0.11*c1"),
                    S("adelay=41|47,highpass=f=400,lowpass=f=8000", true, "TFL", "0.08*c0", "TFR", "0.08*c1", "TSL", "0.09*c0", "TSR", "0.09*c1") };
                case "drums": return new List<Send> {
                    S(null, false, "FL", "0.72*c0", "FR", "0.72*c1", "SL", "0.28*c0", "SR", "0.28*c1"),
                    S("adelay=9|13", false, "BL", "0.16*c0", "BR", "0.16*c1"),
                    S("highpass=f=3500,adelay=4|6", true, "TFL", "0.34*c0", "TFR", "0.34*c1", "TBL", "0.14*c0", "TBR", "0.14*c1") };
                case "bass": return new List<Send> {
                    S(null, false, "FL", "0.21*c0+0.21*c1", "FR", "0.21*c0+0.21*c1", "FC", "0.11*c0+0.11*c1"),
                    S("lowpass=f=120,lowpass=f=120", false, "LFE", "0.45*c0+0.45*c1") };
                case "guitar": return new List<Send> {
                    S(null, false, "FL", "0.58*c0+0.12*c1", "FR", "0.28*c1", "SL", "0.42*c0"),
                    S("adelay=17|11", false, "SR", "0.22*c1", "BL", "0.18*c0"),
                    S("adelay=31|37,highpass=f=300", true, "TFL", "0.2*c0", "TSL", "0.18*c0") };
                case "piano": return new List<Send> {
                    S(null, false, "FR", "0.58*c1+0.12*c0", "FL", "0.28*c0", "SR", "0.42*c1"),
                    S("adelay=11|17", false, "SL", "0.22*c0", "BR", "0.18*c1"),
                    S("adelay=37|31,highpass=f=300", true, "TFR", "0.2*c1", "TBR", "0.18*c1") };
                case "instrumental":
                case "other":
                default: return new List<Send> {
                    S(null, false, "FL", "0.34*c0", "FR", "0.34*c1", "SL", "0.44*c0", "SR", "0.44*c1"),
                    S("adelay=15|21", false, "BL", "0.52*c1", "BR", "0.52*c0"),
                    S("adelay=29|37,highpass=f=200", true, "TFL", "0.3*c0", "TFR", "0.3*c1", "TSL", "0.34*c1", "TSR", "0.34*c0", "TBL", "0.38*c0", "TBR", "0.38*c1") };
            }
        }

        /// 2027.0, 7.1.6: the scene from front to back. The voice is the only one in the centre; what stands further away moves to the sides,
        /// the rear and the heights, arrives a little later and is a little softer in the treble.
        static List<Send> Sends716(string stem)
        {
            switch (stem)
            {
                case "vocals": return new List<Send> {
                    S(null, false, "FC", "0.5*c0+0.5*c1", "FL", "0.2*c0", "FR", "0.2*c1"),
                    S("adelay=21|27,highpass=f=400,lowpass=f=8000", true, "TFL", "0.07*c0", "TFR", "0.07*c1") };
                case "drums": return new List<Send> {
                    S(null, false, "FL", "0.6*c0", "FR", "0.6*c1", "SL", "0.2*c0", "SR", "0.2*c1"),
                    S("highpass=f=3500,adelay=4|6", true, "TFL", "0.24*c0", "TFR", "0.24*c1") };
                case "bass": return new List<Send> {
                    S(null, false, "FL", "0.24*c0+0.2*c1", "FR", "0.2*c0+0.24*c1"),
                    S("lowpass=f=120,lowpass=f=120", false, "LFE", "0.45*c0+0.45*c1") };
                case "synth": return new List<Send> {                       // just behind the voice: wide, in front, a little above
                    S("adelay=5|7", false, "FL", "0.62*c0", "FR", "0.62*c1", "SL", "0.16*c0", "SR", "0.16*c1"),
                    S("adelay=9|11,highpass=f=200", true, "TFL", "0.36*c0", "TFR", "0.36*c1") };
                case "strings": return new List<Send> {                     // behind the synth: a curtain from the front sides to the ceiling
                    S("adelay=9|11,treble=g=-1:f=6000", false, "FL", "0.34*c0", "FR", "0.34*c1", "SL", "0.5*c0", "SR", "0.5*c1"),
                    S("adelay=14|17,highpass=f=200", true, "TFL", "0.22*c0", "TFR", "0.22*c1", "TSL", "0.36*c0", "TSR", "0.36*c1") };
                case "guitar": return new List<Send> {                      // on the sides, a little more on the left
                    S("adelay=12|14,treble=g=-1.5:f=6000", false, "SL", "0.62*c0+0.1*c1", "SR", "0.5*c1", "FL", "0.18*c0", "FR", "0.12*c1", "BL", "0.24*c0", "BR", "0.18*c1"),
                    S("adelay=18|21,highpass=f=300", true, "TSL", "0.2*c0", "TSR", "0.16*c1") };
                case "piano": return new List<Send> {                       // between the sides and the rear, a little more on the right
                    S("adelay=15|17,treble=g=-2:f=6000", false, "SR", "0.46*c1", "SL", "0.36*c0", "BR", "0.5*c1+0.08*c0", "BL", "0.4*c0"),
                    S("adelay=21|24,highpass=f=300", true, "TSL", "0.14*c0", "TSR", "0.18*c1", "TBL", "0.16*c0", "TBR", "0.2*c1") };
                default: return new List<Send> {                            // the rest of the music: the back of the room and the rear heights
                    S("adelay=18|20,treble=g=-2.5:f=6000", false, "BL", "0.62*c0", "BR", "0.62*c1", "SL", "0.2*c0", "SR", "0.2*c1"),
                    S("adelay=24|27,highpass=f=200", true, "TBL", "0.44*c0", "TBR", "0.44*c1", "TSL", "0.14*c0", "TSR", "0.14*c1") };
            }
        }

        static string F(double v) { return v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture); }

        // ---------------------------------------------------------------- 7.1.6 priority
        // 2027.0: level of each stem after its sends (measured with the same noise in every stem): vocals 0, drums -2.5, synth -3, bass -3.5,
        // strings -4, guitar -5, piano -6, the other instruments -7 dB. The vocals also get a presence EQ.
        static readonly Dictionary<string, double> Priority716 = new Dictionary<string, double> {
            { "vocals", 2 }, { "drums", -1.5 }, { "bass", 1.2 }, { "synth", -2.6 }, { "strings", -3.3 }, { "guitar", -4 }, { "piano", -4.9 }, { "other", -6.9 }, { "instrumental", -6.9 } };
        const string VocalPresence = "highpass=f=80,equalizer=f=3000:t=q:w=1:g=2.5";

        static string StemPre(string stem, bool heights)
        {
            if (!heights) return "";
            double db; if (!Priority716.TryGetValue(stem, out db)) db = Priority716["other"];
            return (stem == "vocals" ? VocalPresence + "," : "") + "volume=" + F(db) + "dB,";
        }

        static string Q(string s) { return Installers.QuoteArg(s); }

        public static string Mix(Dictionary<string, string> stems, string src, bool heights, int format, Action<string> log, Func<bool> cancel, out string error)
        {
            return Mix(stems, src, heights ? Bed716 : Bed71, format, log, cancel, out error);
        }

        /// stems: name → stereo WAV. bed: Bed71 or Bed716. format: 0 FLAC (7.1) / WAV (7.1.6),
        /// 1 WAV 24-bit, 2 MKV with the source video, 3 one mono WAV per channel.
        public static string Mix(Dictionary<string, string> stems, string src, int bed, int format, Action<string> log, Func<bool> cancel, out string error)
        {
            error = null;
            bool heights = bed == Bed716;
            // 7.1.6 as one WAV: a Dolby Atmos master (ADM Broadcast Wave, 7.1.2 bed + 4 height objects), mixed
            // directly in the channel order of that file
            bool atmos = heights && (format == 0 || format == 1);
            string layout = atmos ? AdmBwf.Layout : heights ? L716 : L71; var chans = atmos ? AdmBwf.Layout.Split('+') : heights ? Ch716 : Ch71;
            string bedName = heights ? "7.1.6" : "7.1";
            var ins = new StringBuilder(); var fc = new StringBuilder(); var mixIn = new List<string>();
            int idx = 0, k = 0;
            foreach (var kv in stems.OrderBy(x => x.Key))
            {
                var sends = (heights ? Sends716(kv.Key) : Sends(kv.Key == "synth" || kv.Key == "strings" ? "other" : kv.Key)).Where(s => heights || !s.Height).ToList();
                // drop gains on channels the layout does not have
                foreach (var s in sends) foreach (var ch in s.G.Keys.ToList()) if (!chans.Contains(ch)) s.G.Remove(ch);
                sends = sends.Where(s => s.G.Count > 0).ToList();
                if (sends.Count == 0) continue;
                ins.Append("-i " + Q(kv.Value) + " ");
                fc.Append("[" + idx + ":a]aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts=stereo," + StemPre(kv.Key, heights) + "asplit=" + sends.Count + string.Concat(Enumerable.Range(0, sends.Count).Select(i => "[s" + idx + "_" + i + "]")) + ";");
                for (int i = 0; i < sends.Count; i++)
                {
                    string lbl = "[m" + k++ + "]";
                    fc.Append("[s" + idx + "_" + i + "]" + (sends[i].Pre != null ? sends[i].Pre + "," : "") + "pan=" + layout + "|" + string.Join("|", sends[i].G.Select(g => g.Key + "=" + g.Value).ToArray()) + lbl + ";");
                    mixIn.Add(lbl);
                }
                idx++;
            }
            if (mixIn.Count == 0) { error = "No stem to place."; return null; }
            fc.Append(string.Join("", mixIn.ToArray()) + (mixIn.Count > 1 ? "amix=inputs=" + mixIn.Count + ":normalize=0:dropout_transition=0" : "anull") + ",alimiter=limit=0.94:level=0[mix]");
            string baseName = Path.GetFileNameWithoutExtension(src) + " (" + bedName + " remix)";
            string dir = Path.GetDirectoryName(Path.GetFullPath(src));
            string outp, maps, enc;
            bool video = false;
            string raw = null;
            if (atmos) baseName = Path.GetFileNameWithoutExtension(src) + " (7.1.6 Dolby Atmos remix)";
            if (format == 2) { var j = new Job { Path = src }; Runner.Probe(j); video = j.HasVideo; }
            if (format == 3)
            {
                outp = Path.Combine(dir, baseName);
                for (int n = 2; Directory.Exists(outp); n++) outp = Path.Combine(dir, baseName + " " + n);
                Directory.CreateDirectory(outp);
                fc.Append(";[mix]channelsplit=channel_layout=" + layout + string.Concat(chans.Select(c => "[c_" + c + "]")));
                var sb = new StringBuilder();
                for (int i = 0; i < chans.Length; i++) sb.Append("-map \"[c_" + chans[i] + "]\" -c:a pcm_s24le " + Q(Path.Combine(outp, (i + 1).ToString("00") + " " + chans[i] + ".wav")) + " ");
                maps = sb.ToString(); enc = "";
            }
            else
            {
                string ext = format == 2 && video ? ".mkv" : format == 0 && !heights ? ".flac" : format == 2 ? ".mka" : ".wav";
                outp = Path.Combine(dir, baseName + ext);
                for (int n = 2; File.Exists(outp); n++) outp = Path.Combine(dir, baseName + " " + n + ext);
                string codec = ext == ".flac" ? "-c:a flac -sample_fmt s32" : (ext == ".mkv" || ext == ".mka") && !heights ? "-c:a flac -sample_fmt s32" : "-c:a pcm_s24le";
                if (format == 2 && video) { ins.Append("-i " + Q(src) + " "); maps = "-map " + idx + ":v -map \"[mix]\" -c:v copy " + codec + " -metadata:s:a:0 title=" + Q(bedName + " remix (Demucs stems)") + " -shortest " + Q(outp); }
                else if (atmos)
                {
                    raw = Path.Combine(Path.GetTempPath(), "FFmpegForge-atmos-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".pcm");
                    maps = "-map \"[mix]\" -c:a pcm_s24le -ar " + AdmBwf.Rate + " -f s24le " + Q(raw);
                }
                else maps = "-map \"[mix]\" " + codec + " " + Q(outp);
                enc = "";
            }
            string script = Path.Combine(Path.GetTempPath(), "FFmpegForge-remix-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
            File.WriteAllText(script, fc.ToString());
            if (heights) log("From front to back: " + string.Join(", ", new[] { "vocals", "synth", "strings", "guitar", "piano", "other", "instrumental" }.Where(stems.ContainsKey).Select(x => x == "other" ? "other instruments" : x).ToArray()) + ". Drums and bass hold the front.");
            log(bedName + " remix: " + string.Join(", ", stems.Keys.OrderBy(x => x).ToArray()) + " placed in " + chans.Length + " channels.");
            int code = Runner.Run("-hide_banner -nostdin -y -loglevel error -progress pipe:1 -nostats " + ins + Fx.GraphFile(script) + " " + maps + enc, 0, p => { }, l => log("  " + l), cancel, out error);
            try { File.Delete(script); } catch { }
            if (code != 0) { if (raw != null) try { File.Delete(raw); } catch { } return null; }
            if (atmos)
            {
                try { AdmBwf.Write(raw, outp, baseName); }
                catch (Exception ex) { error = "The Dolby Atmos file could not be written: " + ex.Message; try { File.Delete(outp); } catch { } return null; }
                finally { try { File.Delete(raw); } catch { } }
                log("Dolby Atmos master (ADM Broadcast Wave, Dolby Atmos Master ADM profile): 7.1.2 bed (L R C LFE Lss Rss Lrs Rrs Lts Rts) + 4 height objects (top front / top rear), 48 kHz 24-bit. Opens in Dolby Atmos tools (Renderer, Resolve, Logic, Nuendo, Pro Tools) as an Atmos session.");
                return outp;
            }
            
            if (heights && format != 3) log("Channel order: " + string.Join(" ", chans) + " (a " + chans.Length + "-channel file: Atmos-style " + bedName + " bed, not Dolby Atmos objects).");
            return outp;
        }
    }
}
