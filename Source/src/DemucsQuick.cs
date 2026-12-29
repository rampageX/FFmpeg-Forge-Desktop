using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1: "Audio Demucs" in the Explorer right-click menu: FFmpegForge.exe --demucs 71|716 <file>.
    /// Separates the song with Demucs (6 stems) and writes the 7.1 remix (FLAC) or the 7.1.6 Dolby Atmos remix
    /// (ADM Broadcast Wave) next to the file, in a small window, without opening FFmpeg Forge.
    /// Explorer starts one copy per selected file: the copies run one after the other (Demucs uses the whole GPU).
    public class DemucsQuickForm : Form
    {
        public static void Run(string bed, string[] files)
        {
            if (bed == "?") bed = Ask(files);
            if (bed == "stems") { StemForm.Run(files.FirstOrDefault(File.Exists)); return; }      // 2027.0
            if (bed == null) return;
            if (bed != "71" && bed != "716") { MessageBox.Show("Unknown remix: " + bed, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            foreach (var f in files)
                if (File.Exists(f)) Application.Run(new DemucsQuickForm(bed == "716", f));
        }

        /// "--demucs ? <file>" (video menu): 7.1 or 7.1.6 chosen in a small window. Explorer starts one copy per
        /// selected file: the first one asks, the copies of the same right-click (next 30 s) reuse the answer.
        static string Ask(string[] files)
        {
            string memo = Path.Combine(Path.GetTempPath(), "FFmpegForge-demucs-choice.txt");
            using (var m = new Mutex(false, @"Local\FFmpegForge.AudioDemucsAsk"))
            {
                bool mine = false;
                try { mine = m.WaitOne(120000); } catch (AbandonedMutexException) { mine = true; }
                try
                {
                    try
                    {
                        if (File.Exists(memo) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(memo)).TotalSeconds < 30)
                        {
                            string v = File.ReadAllText(memo).Trim();
                            return v == "71" || v == "716" ? v : null;
                        }
                    }
                    catch { }
                    var choices = new System.Collections.Generic.List<ChoiceRow> { new ChoiceRow("71", "7.1 surround", "Separates voice and instruments, FLAC"), new ChoiceRow("716", "7.1.6 Dolby Atmos", "Same, with height, ADM WAV") };
                    string pick = null;
                    using (var f = new PickForm("Surround remix", choices, new System.Collections.Generic.List<string>(files)))
                        if (f.ShowDialog() == DialogResult.OK) pick = f.Choice;
                    try { File.WriteAllText(memo, pick ?? "cancel"); } catch { }
                    return pick;
                }
                finally { if (mine) try { m.ReleaseMutex(); } catch { } }
            }
        }

        readonly bool atmos;
        readonly string file;
        readonly Label status;
        readonly TextBox logBox;
        readonly ProgressBar2 bar;
        readonly FlatBtn bCancel, bOpen, bClose;
        volatile bool cancel;
        string result;
        Thread worker;

        DemucsQuickForm(bool atmos, string file)
        {
            this.atmos = atmos; this.file = file;
            Text = AppInfo.Name + " — Audio Demucs";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            ClientSize = new Size(Theme.S(640), Theme.S(330));
            StartPosition = FormStartPosition.Manual;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - Theme.S(16), wa.Bottom - Height - Theme.S(16));
            AppIcon.Apply(this);

            string title = atmos ? "Remix 7.1.6 Dolby Atmos" : "Remix 7.1";
            string sub = Path.GetFileName(file) + "  ·  " + (atmos ? "ADM Broadcast Wave (Dolby Atmos master)" : "FLAC 7.1") + ", written next to the file";
            var head = new Panel { Dock = DockStyle.Top, Height = Theme.S(58), BackColor = Theme.Side };
            head.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Header.DrawLogo(g, new RectangleF(Theme.S(16), Theme.S(11), Theme.S(36), Theme.S(36)));
                using (var f1 = new Font("Segoe UI Semibold", 12f))
                using (var f2 = new Font("Segoe UI", 8.5f))
                {
                    TextRenderer.DrawText(g, "Audio Demucs — " + title, f1, new Point(Theme.S(62), Theme.S(9)), Theme.Text, TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, sub, f2, new Rectangle(Theme.S(63), Theme.S(33), head.Width - Theme.S(75), Theme.S(18)), Theme.Muted, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
            };
            logBox = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                BackColor = Theme.Card, ForeColor = Theme.Muted, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 8.5f)
            };
            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(12), Theme.S(6)) };
            mid.Controls.Add(logBox);
            var foot = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(96), BackColor = Theme.Side, Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), Theme.S(10)) };
            status = new Label { Dock = DockStyle.Top, Height = Theme.S(20), ForeColor = Theme.Muted, Text = "Starting…", AutoEllipsis = true };
            bar = new ProgressBar2 { Dock = DockStyle.Top, Height = Theme.S(8) };
            var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(40), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, Theme.S(4), 0, 0) };
            bClose = new FlatBtn("Close") { Width = Theme.S(96), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bOpen = new FlatBtn("Show the file") { Icon = "folder", Width = Theme.S(150), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0), Enabled = false };
            bCancel = new FlatBtn("Cancel") { Width = Theme.S(100), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            bClose.Click += (s, e) => Close();
            bOpen.Click += (s, e) => Reveal(result);
            bCancel.Click += (s, e) => { cancel = true; bCancel.Enabled = false; status.Text = "Cancelling…"; };
            btns.Controls.Add(bClose); btns.Controls.Add(bOpen); btns.Controls.Add(bCancel);
            foot.Controls.Add(btns); foot.Controls.Add(bar); foot.Controls.Add(status);
            status.BringToFront();
            Controls.Add(mid); Controls.Add(foot); Controls.Add(head);
            mid.BringToFront();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            worker = new Thread(Work) { IsBackground = true };
            worker.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (worker != null && worker.IsAlive && !cancel)
            {
                if (MessageBox.Show(this, "The remix is running. Stop it and close?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { e.Cancel = true; return; }
                cancel = true;
            }
            base.OnFormClosing(e);
        }

        void Ui(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch { } }

        static readonly Regex Percent = new Regex(@"(\d{1,3})%\|", RegexOptions.Compiled);

        void Log(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            var m = Percent.Match(line);
            Ui(() =>
            {
                if (m.Success) { int p; if (int.TryParse(m.Groups[1].Value, out p)) bar.Value = 0.05 + 0.85 * Math.Min(100, p) / 100.0; status.Text = "Separating the stems… " + m.Groups[1].Value + " %"; return; }
                logBox.AppendText(line.TrimEnd() + Environment.NewLine);
            });
        }

        void Work()
        {
            bool mine = false;
            using (var gate = new Mutex(false, @"Local\FFmpegForge.AudioDemucs"))
            {
                try
                {
                    Ui(() => status.Text = "Waiting for the previous remix…");
                    try { while (!cancel && !(mine = gate.WaitOne(500))) { } } catch (AbandonedMutexException) { mine = true; }
                    if (cancel) { Finish(null, "Cancelled."); return; }
                    string err = null, res = null;
                    try
                    {
                        Ui(() => { status.Text = "Preparing…"; bar.Value = 0.02; });
                        string ad; if (QuickConvert.Settings.TryGetValue("ai_dn_dir", out ad)) AiDenoise.Dir = ad;
                        if (!QuickConvert.InitFFmpeg()) err = "FFmpeg was not found. Open FFmpeg Forge once to set it up.";
                        else if (!AiExtras.Demucs) err = "Demucs is not installed. Open FFmpeg Forge > AI Models and install Demucs, then try again.";
                        else
                        {
                            Log("Demucs: separating vocals, drums, bass, guitar, piano and other instruments (htdemucs_6s)…");
                            res = AiExtras.Separate(file, atmos ? 4 : 3, 0, false, Log, () => cancel, out err);
                        }
                    }
                    catch (Exception ex) { err = ex.Message; }
                    Finish(res, err);
                }
                finally { if (mine) try { gate.ReleaseMutex(); } catch { } }
            }
        }

        void Finish(string res, string err)
        {
            Ui(() =>
            {
                bCancel.Enabled = false;
                if (res != null)
                {
                    result = res; bar.Value = 1; bOpen.Enabled = true;
                    status.Text = "Done: " + Path.GetFileName(res);
                    logBox.AppendText("Written: " + res + Environment.NewLine);
                }
                else
                {
                    status.Text = cancel ? "Cancelled." : "Failed: " + (err ?? "unknown error");
                    status.ForeColor = cancel ? Theme.Muted : Color.FromArgb(240, 110, 110);
                    if (!cancel && err != null) logBox.AppendText(err + Environment.NewLine);
                }
            });
        }

        static void Reveal(string path)
        {
            if (path == null) return;
            try
            {
                if (AppPaths.IsWindows) Process.Start(new ProcessStartInfo(Installers.WindowsDir("explorer.exe"), "/select,\"" + path + "\"") { UseShellExecute = true });
                else Process.Start(new ProcessStartInfo(AppPaths.IsMac ? "open" : "xdg-open", "\"" + Path.GetDirectoryName(path) + "\"") { UseShellExecute = false });
            }
            catch { }
        }
    }
}
