using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 5.0: the new studios in the main window (navigation, Tools menu, SMART PROCESSING section, start and end of the program).
    public partial class MainForm
    {
        /// Selected video of the list, else the first one, else null (the studios have their own Browse button).
        string Video50() { var j = SelectedJob(); if (j == null || j.Kind != MediaKind.Video) j = list.Items.Cast<ListViewItem>().Select(it => (Job)it.Tag).FirstOrDefault(x => x.Kind == MediaKind.Video); return j != null ? j.Path : null; }
        bool Need50() { if (!string.IsNullOrEmpty(Runner.FFmpeg)) return true; Log("FFmpeg is needed first (FFmpeg location…).", Theme.Error); return false; }

        public static readonly string[][] Studios50 =
        {
            new[] { "studio", "Forge Studio (multitrack editing)…" }, new[] { "autopilot", "Forge AutoPilot 3.0 (region by region)…" }, new[] { "restoration", "Forge Restoration Studio 3.0 (10 engines)…" },
            new[] { "cinema", "Forge HDR && Cinema Studio…" }, new[] { "smart", "Forge Smart Encode 2.0 (size and time limits)…" }, new[] { "benchmark", "Forge AI Benchmark…" }, new[] { "gpu", "Forge GPU Engine 2.0…" }, new[] { "render", "Forge Render Manager…" },
            new[] { "stems", "Forge Stem Studio (voices and instruments)…" }, new[] { "omdb", "OpenModelDB (664 AI models)…" },
        };
        public void Open50(string k)
        {
            if (!Need50()) return; string v = Video50();
            switch (k)
            {
                case "studio": var st = new ForgeStudioForm(this); var q = QueueFiles().Where(File.Exists).ToArray(); if (q.Length > 0) st.Shown += (s, e) => st.Import(q, false); st.Show(); break;
                case "autopilot": new AutoPilot3Form(v).Show(); break;
                case "restoration": new Restoration3Form(v).Show(); break;
                case "cinema": new CinemaForm(v).Show(); break;
                case "smart": new SmartEncode2Form(v).Show(); break;
                case "benchmark": new AiBenchmarkForm(v).Show(); break;
                case "gpu": new GpuEngineForm(v).Show(); break;
                case "stems": { AiRun.Init(); var sj = SelectedJob(); new StemForm(sj != null && sj.Kind != MediaKind.Image ? sj.Path : null).Show(); break; }
                case "omdb": OpenOmdb(); break;
                case "render": RenderManagerForm.Open(this); break;
            }
        }
        void Add50(ContextMenuStrip m, params string[] keys) { foreach (var k in keys) { string q = k; m.Items.Add(Studios50.First(x => x[0] == k)[1], null, (s, e) => Open50(q)); } }

        void Startup50()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { GpuEngine.Apply(); } catch { } });     /* asks nvidia-smi: up to several seconds */
            RenderQueue.Load();
            if (RenderQueue.Interrupted > 0)
            {
                Log("Render Manager: " + RenderQueue.Interrupted + " render(s) were interrupted.", Theme.Accent1);
                if (MessageBox.Show(this, RenderQueue.Interrupted + " render(s) were interrupted when FFmpeg Forge or the computer stopped.\n\nContinue them now? The finished stages are not done again.", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) { RenderQueue.Start(); RenderManagerForm.Open(this); }
                RenderQueue.Interrupted = 0;
            }
            else if (RenderQueue.Tasks.Any(t => t.State == "waiting")) { Log("Render Manager: " + RenderQueue.Tasks.Count(t => t.State == "waiting") + " render(s) waiting.", Theme.Muted); if (RenderQueue.Night) RenderQueue.Start(); }
            if (Setting("start_studio", "0") == "1" && list.Items.Count == 0 && !string.IsNullOrEmpty(Runner.FFmpeg)) Open50("studio");
        }

        /// 2027.0: the catalogue of OpenModelDB; "Use in the export" selects the model in the Python / ONNX AI section.
        void OpenOmdb()
        {
            foreach (Form o in Application.OpenForms) if (o is OpenModelDbForm) { o.Activate(); return; }
            var f = new OpenModelDbForm(); f.Used += m => { string p = OpenModelDb.Installed(m); if (p == null) return; RefreshCaiModels(Path.Combine("OpenModelDB", Path.GetFileName(p))); chkCai.Checked = true; Log("OpenModelDB: " + m.Name + " ×" + m.Scale + " is used for the export (" + (m.License == "" ? "no licence stated" : m.License) + ").", Theme.Success); }; f.FormClosed += (s, e) => RefreshCaiModels(null); f.Show(this);
        }

        /// false: the user prefers to stay.
        bool Closing50()
        {
            int n; lock (RenderQueue.Tasks) n = RenderQueue.Tasks.Count(t => t.State == "running" || t.State == "paused"); if (n == 0) return true;
            if (MessageBox.Show(this, n + " render(s) of the Render Manager are in progress.\n\nClose FFmpeg Forge anyway? They will be offered again at the next start and continue after their finished stages.", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            RenderQueue.Shutdown(); return true;
        }
    }
}
