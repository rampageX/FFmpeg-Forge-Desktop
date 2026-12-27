using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    /// 4.2 — LoRAs for videos (and pictures): the user's LoRA files (.safetensors) are applied during the encode by
    /// Lightricks' LTX-2 video model, run by WanGP (the same WanGP install as "LTX 2.5 Upscale").
    /// The source video is the control video of an LTX-2 video-to-video generation (WanGP "LTX2 Raw Format / Control Video
    /// for IC-LoRA", video_prompt_type "VG"), the LoRAs are loaded with their weights (activated_loras / loras_multipliers),
    /// long videos are processed in sliding windows, then FFmpeg Forge encodes the result with the user's format, codec and audio.
    public class LoraItem
    {
        public string Path = "";
        public double Weight = 1.0;
        public bool On = true;
    }

    public class LoraSettings
    {
        public bool Enabled;
        public List<LoraItem> Items = new List<LoraItem>();
        public string Base = "auto";        // auto | ltx2_25_22B_distilled | ltx2_22B_distilled | ltx2_distilled
        public string Prompt = "";          // trigger words / description ("" = neutral prompt)
        public double Strength = 1.0;       // control video strength (WanGP denoising_strength): 1 = closest to the source
        public double Scale = 1;            // output size factor
        public int Passes = 1;              // 1 = one pass at full resolution, 2 = half resolution + refine, 3 = two passes with tiled refine (up to 4K)
        public int Window = 481;            // sliding window (frames)
        public string Profile = "4";
        public string Attention = "sdpa";
        public int Seed = -1;
        public IEnumerable<LoraItem> Active { get { return Items.Where(i => i != null && i.On && !string.IsNullOrWhiteSpace(i.Path)); } }
    }

    public static class LoraTools
    {
        public static readonly string[] BaseLabels = {
            "Auto (from the LoRA file name)",
            "LTX-2.5 22B Distilled",
            "LTX-2.3 22B Distilled",
            "LTX-2 19B Distilled" };
        public static readonly string[] Bases = { "auto", "ltx2_25_22B_distilled", "ltx2_22B_distilled", "ltx2_distilled" };
        public static readonly string[] ScaleLabels = { "×1 (same size)", "×1.5", "×2" };
        public static readonly double[] Scales = { 1, 1.5, 2 };
        public static readonly string[] PassLabels = {
            "1 pass, full resolution (most faithful, up to 1080p)",
            "2 passes, half resolution + refine (faster, up to 1080p)",
            "2 passes, tiled refine (up to 4K, slow)" };
        public static readonly string[] WindowLabels = { "481 frames (WanGP default)", "241 frames (less VRAM)", "121 frames (least VRAM)" };
        public static readonly int[] Windows = { 481, 241, 121 };
        public const int MaxItems = 8;
        public const string NeutralPrompt = "The same video with the same content, framing and motion, high quality, clean and detailed.";
        public const long Budget = 1920L * 1088;          // WanGP LTX-2 resolution budget (pixels), 1 and 2 passes
        public const long BudgetTiled = 3840L * 2176;     // two passes with tiled refine

        public static string BaseName(string b)
        {
            int i = Array.IndexOf(Bases, b);
            return i > 0 ? BaseLabels[i] : "LTX-2.5 22B Distilled";
        }

        /// What a safetensors file holds, read from its header only (the tensors are not loaded).
        public class Info
        {
            public bool IsLora, Ltx2, LtxFamily;
            public string Family = "";       // when the LoRA is for another model
            public string BaseHint;          // model type guessed from the name / metadata, null if none
            public int Tensors, Rank;
            public long Bytes;
        }

        static string ReadHeader(string path, out long bytes)
        {
            bytes = 0;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bytes = fs.Length;
                var b8 = new byte[8];
                if (fs.Read(b8, 0, 8) != 8) return null;
                long n = BitConverter.ToInt64(b8, 0);
                if (n <= 2 || n > 100L * 1024 * 1024 || n > fs.Length - 8) return null;
                var hb = new byte[n];
                int got = 0;
                while (got < n) { int r = fs.Read(hb, got, (int)(n - got)); if (r <= 0) break; got += r; }
                if (got != n) return null;
                string h = Encoding.UTF8.GetString(hb).Trim();
                return h.StartsWith("{") ? h : null;
            }
        }

        static readonly Regex LoraKey = new Regex(@"(lora_[AB]\b|lora_[AB]\.|lora_down|lora_up|\.lora\.(down|up)\b|lokr_w[12]|hada_w[12]|\.diff(_b)?$)", RegexOptions.Compiled);
        static readonly Regex KeyRx = new Regex("\"([^\"]+)\"\\s*:\\s*\\{\\s*\"dtype\"", RegexOptions.Compiled);
        static readonly Regex ShapeRx = new Regex("\"([^\"]+)\"\\s*:\\s*\\{[^}]*?\"shape\"\\s*:\\s*\\[([0-9,\\s]*)\\]", RegexOptions.Compiled);

        public static Info Inspect(string path, out string error)
        {
            error = null;
            var inf = new Info();
            string h;
            try { h = ReadHeader(path, out inf.Bytes); }
            catch (Exception ex) { error = "Cannot read " + Path.GetFileName(path) + ": " + ex.Message; return null; }
            if (h == null) { error = Path.GetFileName(path) + " is not a valid .safetensors file."; return null; }
            var keys = new List<string>();
            foreach (Match m in KeyRx.Matches(h)) keys.Add(m.Groups[1].Value);
            if (keys.Count == 0)
                foreach (Match m in ShapeRx.Matches(h)) keys.Add(m.Groups[1].Value);
            inf.Tensors = keys.Count;
            if (keys.Count == 0) { error = Path.GetFileName(path) + " holds no tensors."; return null; }
            inf.IsLora = keys.Any(k => LoraKey.IsMatch(k));
            // rank: smallest dimension of a lora_A / lora_down tensor
            foreach (Match m in ShapeRx.Matches(h))
            {
                string k = m.Groups[1].Value;
                if (!(k.Contains("lora_A") || k.Contains("lora_down"))) continue;
                var dims = m.Groups[2].Value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => { long v; return long.TryParse(x.Trim(), out v) ? v : 0; }).Where(v => v > 0).ToList();
                if (dims.Count >= 2) { inf.Rank = (int)dims.Min(); break; }
            }
            Func<string, bool> any = s => keys.Any(k => k.Contains(s));
            string joined = string.Join("\n", keys.Take(600));
            if (any("double_blocks") || any("single_blocks") || any("single_transformer_blocks")) inf.Family = "Flux / HunyuanVideo";
            else if (any("lora_te_") || any("lora_te1_") || any("down_blocks") || any("up_blocks") || any("mid_block") || any("input_blocks") || any("output_blocks")) inf.Family = "Stable Diffusion / SDXL";
            else if (any("self_attn.q") || any("cross_attn.k") || Regex.IsMatch(joined, @"(^|[._])blocks[._]\d+[._](self_attn|cross_attn|ffn)")) inf.Family = "Wan";
            else if (any("img_mlp") || any("txt_mlp") || any("img_mod")) inf.Family = "Qwen-Image";
            else if (any("layers.") && any("attention.") && !any("transformer_blocks")) inf.Family = "a language / image model (not LTX-2)";
            inf.LtxFamily = inf.Family.Length == 0 && (any("transformer_blocks.") || any("transformer_blocks_")) && (any("attn1") || any("attn2") || any(".ff.") || any("_ff_"));
            inf.Ltx2 = inf.LtxFamily && (any("audio_attn") || any("audio_ff") || any("audio_to_video") || any("video_to_audio") || any("av_ca_") || any("scale_shift_table_a2v"));
            inf.BaseHint = GuessBase(Path.GetFileName(path) + " " + MetadataText(h));
            return inf;
        }

        static string MetadataText(string header)
        {
            int i = header.IndexOf("\"__metadata__\"", StringComparison.Ordinal);
            if (i < 0) return "";
            int j = header.IndexOf('}', i);
            return j > i ? header.Substring(i, Math.Min(j - i, 4000)) : "";
        }

        /// The LTX-2 base model a LoRA was made for, from its file name / metadata ("ltx2.5-…", "ltx-2.3-22b-…", "ltx-2-19b-…").
        public static string GuessBase(string text)
        {
            string t = (text ?? "").ToLowerInvariant();
            if (!t.Contains("ltx")) return null;
            if (Regex.IsMatch(t, @"ltx[-_ ]?(video[-_ ]?)?2[._]?5|ltx25|2\.5[-_ ]?22b")) return "ltx2_25_22B_distilled";
            if (Regex.IsMatch(t, @"ltx[-_ ]?(video[-_ ]?)?2[._]3|ltx23|2\.3[-_ ]?22b")) return "ltx2_22B_distilled";
            if (Regex.IsMatch(t, @"19b|ltx[-_ ]?2[-_ ]?(19|0|dev|distilled)|ltx2[-_ ]")) return "ltx2_distilled";
            return null;
        }

        /// Checks every active LoRA before the encode starts and picks the WanGP model. Returns null on success.
        public static string Check(LoraSettings v, out string modelType, out List<string> notes)
        {
            modelType = null;
            notes = new List<string>();
            var act = v.Active.ToList();
            if (act.Count == 0) return "LoRAs is ticked but no LoRA is added (or all are unticked): add a .safetensors LoRA file or untick LoRAs.";
            if (act.Count > MaxItems) return "At most " + MaxItems + " LoRAs can be applied at once.";
            var hints = new List<string>();
            foreach (var it in act)
            {
                string p = it.Path;
                string name = Path.GetFileName(p);
                if (!File.Exists(p)) return "LoRA file not found: " + p;
                string ext = Path.GetExtension(p).ToLowerInvariant();
                if (ext != ".safetensors" && ext != ".sft") return name + ": LoRAs must be .safetensors files.";
                if (double.IsNaN(it.Weight) || Math.Abs(it.Weight) > 4) return name + ": the weight must be between -4 and 4.";
                string err;
                var inf = Inspect(p, out err);
                if (inf == null) return err;
                if (!inf.IsLora) return name + " is not a LoRA (no LoRA tensors in the file; it may be a full model or a VAE).";
                if (inf.Family.Length > 0) return name + " is a LoRA for " + inf.Family + ", not for the LTX-2 video model: it cannot be applied here.";
                if (!inf.LtxFamily) return name + ": this LoRA does not target an LTX-2 video transformer (transformer_blocks / attn1 / attn2 / ff), so it cannot be applied.";
                notes.Add(name + "  ·  weight " + it.Weight.ToString("0.##", CultureInfo.InvariantCulture) + (inf.Rank > 0 ? "  ·  rank " + inf.Rank : "") +
                          "  ·  " + (inf.Bytes / 1048576.0).ToString("0", CultureInfo.InvariantCulture) + " MB" + (inf.Ltx2 ? "  ·  LTX-2 (video + audio blocks)" : "  ·  LTX video blocks"));
                if (inf.BaseHint != null) hints.Add(inf.BaseHint);
            }
            if (v.Base != null && v.Base != "auto" && Bases.Contains(v.Base)) modelType = v.Base;
            else
            {
                var d = hints.Distinct().ToList();
                if (d.Count > 1) return "The LoRAs were made for different LTX-2 versions (" + string.Join(", ", d.Select(BaseName).ToArray()) + "): choose the base model yourself or keep LoRAs of one version.";
                modelType = d.Count == 1 ? d[0] : "ltx2_25_22B_distilled";
                if (d.Count == 0) notes.Add("Base model: the file names do not say which LTX-2 version the LoRAs are for, LTX-2.5 is used (choose it yourself if needed).");
            }
            return null;
        }

        /// Generation canvas: the output size, kept under WanGP's pixel budget, multiples of 64 (LTX-2 VAE block).
        public static void Canvas(int ow, int oh, int passes, out int gw, out int gh)
        {
            long budget = passes == 3 ? BudgetTiled : Budget;
            double sc = 1;
            if ((long)ow * oh > budget) sc = Math.Sqrt((double)budget / ((double)ow * oh));
            gw = Math.Max(64, (int)Math.Round(ow * sc / 64) * 64);
            gh = Math.Max(64, (int)Math.Round(oh * sc / 64) * 64);
            while ((long)gw * gh > budget) { if (gw >= gh) gw -= 64; else gh -= 64; }
            if (gw < 64) gw = 64; if (gh < 64) gh = 64;
        }

        static string J(string s)
        {
            var b = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < 0x20) b.Append("\\u" + ((int)c).ToString("x4")); else b.Append(c);
                        break;
                }
            }
            return b.Append('"').ToString();
        }

        static string N(double d) { return d.ToString("0.####", CultureInfo.InvariantCulture); }

        /// WanGP task settings (JSON). The helper adds video_guide (the prepared source) and video_length (its frame count).
        public static string TaskJson(LoraSettings v, string modelType, int gw, int gh)
        {
            var act = v.Active.ToList();
            string prompt = string.IsNullOrWhiteSpace(v.Prompt) ? NeutralPrompt : v.Prompt.Replace("\r", " ").Replace("\n", " ").Trim();
            int passes = v.Passes == 2 || v.Passes == 3 ? 2 : 1;
            string vpt = "VG" + (v.Passes == 3 ? "~" : "");
            double st = Math.Max(0.05, Math.Min(1.0, v.Strength));
            int win = Windows.Contains(v.Window) ? v.Window : 481;
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"model_type\": " + J(modelType) + ",\n");
            sb.Append("  \"prompt\": " + J(prompt) + ",\n");
            sb.Append("  \"resolution\": " + J(gw + "x" + gh) + ",\n");
            sb.Append("  \"force_fps\": \"control\",\n");
            sb.Append("  \"video_prompt_type\": " + J(vpt) + ",\n");
            sb.Append("  \"image_prompt_type\": \"\",\n");
            sb.Append("  \"audio_prompt_type\": \"\",\n");
            sb.Append("  \"keep_frames_video_guide\": \"\",\n");
            sb.Append("  \"denoising_strength\": " + N(st) + ",\n");
            sb.Append("  \"masking_strength\": 0,\n");
            sb.Append("  \"guidance_phases\": " + passes + ",\n");
            sb.Append("  \"sliding_window_size\": " + win + ",\n");
            sb.Append("  \"sliding_window_overlap\": 17,\n");
            sb.Append("  \"prompt_enhancer\": \"\",\n");
            sb.Append("  \"seed\": " + v.Seed + ",\n");
            sb.Append("  \"activated_loras\": [" + string.Join(", ", act.Select(i => J(Path.GetFullPath(i.Path))).ToArray()) + "],\n");
            sb.Append("  \"loras_multipliers\": " + J(string.Join(" ", act.Select(i => N(i.Weight)).ToArray())) + "\n");
            sb.Append("}\n");
            return sb.ToString();
        }
    }
}
