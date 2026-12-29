using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 2027.0: the catalogue of OpenModelDB: search, download, remove, and use a model for the export of the main window.
    public class OpenModelDbForm : Form
    {
        public event Action<OpenModelDb.M> Used;
        readonly ChoiceList list = new ChoiceList { Dock = DockStyle.Fill }; readonly TextBox find = new TextBox(); readonly ForgeCombo subj = new ForgeCombo(), fac = new ForgeCombo(); readonly ForgeCheck mine = new ForgeCheck { Text = "Downloaded only" }, free = new ForgeCheck { Text = "Commercial use allowed" }; readonly Label count = new Label(), name = new Label(), meta = new Label(), desc = new Label(), state = new Label(); readonly FlatBtn bGet = new FlatBtn("Download") { Primary = true }, bUse = new FlatBtn("Use in the export"), bDel = new FlatBtn("Remove"), bWeb = new FlatBtn("Web page"), bHand = new FlatBtn("Download in the browser"), bFile = new FlatBtn("I have the file…"), bAll = new FlatBtn("Download the whole list…"); readonly ProgressBar2 bar = new ProgressBar2();
        readonly System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer { Interval = 200 }; static readonly int[] Facs = { 0, 1, 2, 3, 4, 8, 16 }; volatile bool closed, cancel, busy; int watch; List<OpenModelDb.M> shown = new List<OpenModelDb.M>();
        public OpenModelDbForm()
        {
            Text = AppInfo.Name + " — OpenModelDB"; Font = new Font("Segoe UI", 9.5f); BackColor = Theme.Bg; ForeColor = Theme.Text; AppIcon.Apply(this); StartPosition = FormStartPosition.CenterParent; var wa = Screen.PrimaryScreen.WorkingArea; ClientSize = new Size(Math.Min(Theme.S(1080), wa.Width - 30), Math.Min(Theme.S(740), wa.Height - 60)); MinimumSize = new Size(Theme.S(880), Theme.S(560));
            var top = new Panel { Dock = DockStyle.Top, Height = Theme.S(94), BackColor = Theme.Side }; var right = new Panel { Dock = DockStyle.Right, Width = Theme.S(392), BackColor = Theme.Panel }; top.Controls.Add(new Label { Text = OpenModelDb.All.Count + " AI models for videos and pictures", Font = new Font("Segoe UI Semibold", 13f), Location = new Point(Theme.S(16), Theme.S(8)), Size = new Size(Theme.S(520), Theme.S(28)) });
            ConvertForm.Cue(find, "Search: anime, jpeg, faces, span…"); find.BorderStyle = BorderStyle.FixedSingle; find.BackColor = Theme.Card; find.ForeColor = Theme.Text; find.Font = new Font("Segoe UI", 11f); find.SetBounds(Theme.S(16), Theme.S(48), Theme.S(250), Theme.S(28)); subj.Items.AddRange(new object[] { "All subjects" }.Concat(OpenModelDb.Groups).ToArray()); subj.SelectedIndex = 0; subj.SetBounds(Theme.S(276), Theme.S(48), Theme.S(210), Theme.S(28)); fac.Items.AddRange(new object[] { "Any size", "×1", "×2", "×3", "×4", "×8", "×16" }); fac.SelectedIndex = 0; fac.SetBounds(Theme.S(496), Theme.S(48), Theme.S(90), Theme.S(28)); mine.AutoSize = free.AutoSize = false; mine.SetBounds(Theme.S(600), Theme.S(48), Theme.S(150), Theme.S(26)); free.SetBounds(Theme.S(756), Theme.S(48), Theme.S(200), Theme.S(26)); count.ForeColor = Theme.Muted; count.TextAlign = ContentAlignment.MiddleRight; count.SetBounds(Theme.S(600), Theme.S(10), Theme.S(460), Theme.S(24)); foreach (Control c in new Control[] { find, subj, fac, mine, free, count }) top.Controls.Add(c);
            name.Font = new Font("Segoe UI Semibold", 14f); int W = right.Width - Theme.S(36); name.SetBounds(Theme.S(18), Theme.S(14), W, Theme.S(54)); name.AutoEllipsis = true; meta.ForeColor = Theme.Muted; meta.SetBounds(Theme.S(18), Theme.S(70), W, Theme.S(124)); desc.SetBounds(Theme.S(18), Theme.S(200), W, Theme.S(190)); desc.AutoEllipsis = true; right.Controls.Add(name); right.Controls.Add(meta); right.Controls.Add(desc);
            int h = Theme.S(36), g = Theme.S(8), half = (W - g) / 2; Action<Control, int, int, int> put = (c, x, row, w) => { c.Size = new Size(w, h); c.Tag = new Point(Theme.S(18) + x, row); right.Controls.Add(c); }; put(bGet, 0, 0, half); put(bUse, half + g, 0, half); put(bWeb, 0, 1, half); put(bDel, half + g, 1, half); put(bHand, 0, 2, half); put(bFile, half + g, 2, half); put(bAll, 0, 3, W); state.ForeColor = Theme.Muted; right.Controls.Add(state); right.Controls.Add(bar);
            right.Resize += (s, e) => { foreach (Control c in right.Controls) if (c.Tag is Point) { var p = (Point)c.Tag; c.Location = new Point(p.X, right.Height - Theme.S(76) - (4 - p.Y) * (h + g)); } state.SetBounds(Theme.S(18), right.Height - Theme.S(70), W, Theme.S(48)); bar.SetBounds(Theme.S(18), right.Height - Theme.S(16), W, Theme.S(6)); desc.Height = Math.Max(20, right.Height - Theme.S(76) - 4 * (h + g) - desc.Top - Theme.S(8)); };
            Controls.Add(list); Controls.Add(right); Controls.Add(top); list.BringToFront(); wait.Tick += (s, e) => { wait.Stop(); Fill(); }; find.TextChanged += (s, e) => { wait.Stop(); wait.Start(); }; subj.SelectedIndexChanged += (s, e) => Fill(); fac.SelectedIndexChanged += (s, e) => Fill(); mine.CheckedChanged += (s, e) => Fill(); free.CheckedChanged += (s, e) => Fill(); list.Changed += Show_; list.Accepted += () => { if (Used != null) Use(); else if (OpenModelDb.Installed(Sel) == null) Get(new[] { Sel }, null); };
            bGet.Click += (s, e) => { if (busy) { cancel = true; return; } if (Sel != null) Get(new[] { Sel }, null); }; bUse.Click += (s, e) => Use(); bWeb.Click += (s, e) => { if (Sel != null) Web(Sel.Page); }; bDel.Click += (s, e) => { var m = Sel; if (m == null) return; string r = OpenModelDb.Remove(m); if (r != null) MessageBox.Show(this, r, Text); Fill(); }; bHand.Click += (s, e) => Hand(); bFile.Click += (s, e) => { var m = Sel; if (m == null) return; using (var d = new OpenFileDialog { Title = "The file of " + m.Name, Filter = "AI models|*.pth;*.safetensors;*.onnx;*.pt;*.zip|All files|*.*" }) if (d.ShowDialog(this) == DialogResult.OK) { if (OpenModelDb.Import(m, d.FileName) == null) MessageBox.Show(this, "This file is not the one of the database for " + m.Name + " (size or SHA-256).", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); Fill(); } }; bAll.Click += (s, e) => All(); if (Used == null) bUse.Visible = true;
            Fill(); Shown += (s, e) => find.Focus();
        }
        static void Web(string u) { try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { } }
        OpenModelDb.M Sel { get { return OpenModelDb.Get(list.Selected); } }
        void UI(Action a) { try { if (!closed && IsHandleCreated) BeginInvoke(a); } catch { } }
        void Fill()
        {
            string keep = list.Selected; shown = OpenModelDb.Search(find.Text, subj.SelectedIndex, Facs[Math.Max(0, fac.SelectedIndex)], mine.Checked, free.Checked).ToList(); var have = new HashSet<string>(OpenModelDb.InstalledModels().Select(m => m.Id)); var rows = new List<ChoiceRow>(); foreach (var g in OpenModelDb.Groups) { var q = shown.Where(m => m.Group == g).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList(); if (q.Count == 0) continue; rows.Add(ChoiceRow.Title(g + " (" + q.Count + ")")); rows.AddRange(q.Select(m => new ChoiceRow(m.Key, m.Name, m.Arch + "  ·  " + OpenModelDb.Use(m)) { Right = "×" + m.Scale, Badge = have.Contains(m.Id) ? "Ready" : MainForm.FmtSize(m.Main.Size), BadgeColor = have.Contains(m.Id) ? Theme.Success : Theme.Muted })); }
            list.Note = "No model with these words."; list.Set(rows, keep); count.Text = shown.Count + " shown  ·  " + have.Count + " downloaded"; Show_();
        }
        void Show_()
        {
            var m = Sel; bool h = m != null && OpenModelDb.Installed(m) != null; foreach (var b in new[] { bUse, bWeb, bDel, bHand, bFile }) b.Enabled = m != null; if (m == null) { name.Text = meta.Text = desc.Text = ""; bGet.Enabled = busy; return; }
            name.Text = m.Name; meta.Text = "Result: " + (m.Scale == 1 ? "same size, repaired" : m.Scale + " times larger") + "\nFor: " + (OpenModelDb.Use(m) == "" ? "general use" : OpenModelDb.Use(m)) + "\nNetwork: " + m.Arch + "  ·  " + MainForm.FmtSize(m.Main.Size) + "  ·  " + m.Date + "\nAuthor: " + m.Author + "\nLicence: " + (m.License == "" ? "none stated, ask the author" : m.License) + (m.Commercial == false ? " (non-commercial)" : ""); desc.Text = m.Desc; bDel.Enabled = h; bHand.Enabled = bFile.Enabled = !h; if (!busy) { bGet.Text = h ? "Ready" : "Download"; bGet.Enabled = !h && !OpenModelDb.ByHand(m); state.Text = h ? "Downloaded and checked." : OpenModelDb.ByHand(m) ? "The author's site only works in a browser: use the button above, FFmpeg Forge then takes the file in your Downloads folder." : ""; }
        }
        void Use() { var m = Sel; if (m == null) return; if (OpenModelDb.Installed(m) == null) { Get(new[] { m }, () => { if (Used != null) Used(m); }); return; } if (Used != null) Used(m); state.Text = m.Name + " is chosen for the export (Python / ONNX AI section)."; }

        void Get(IList<OpenModelDb.M> l, Action then)
        {
            if (busy) return; busy = true; cancel = false; bGet.Text = "Stop"; bGet.Enabled = true; bAll.Enabled = false;
            new Thread(() =>
            {
                int ok = 0, no = 0; string last = null; for (int i = 0; i < l.Count && !cancel && !closed; i++) { var m = l[i]; string err, pre = l.Count > 1 ? (i + 1) + " / " + l.Count + "   " : ""; string p = OpenModelDb.Ensure(m, (t, v) => UI(() => { state.Text = pre + t; bar.Value = l.Count > 1 ? (i + v) / l.Count : v; }), () => cancel || closed, out err, false); if (p != null) ok++; else { no++; last = m.Name + ": " + err; } }
                UI(() => { busy = false; bar.Value = 0; bAll.Enabled = true; Fill(); state.Text = cancel ? "Stopped." : l.Count == 1 ? (ok == 1 ? "Downloaded and checked." : last) : ok + " downloaded, " + no + " not available" + (no > 0 ? " (try them one by one)." : "."); if (ok == 1 && l.Count == 1 && then != null) then(); });
            }) { IsBackground = true }.Start();
        }
        void All()
        {
            var l = shown.Where(m => OpenModelDb.Installed(m) == null && !OpenModelDb.ByHand(m)).ToList(); if (l.Count == 0) { state.Text = "Everything in this list is already here."; return; } if (MessageBox.Show(this, "Download the " + l.Count + " models of this list?\n\n" + MainForm.FmtSize(l.Sum(m => m.Main.Size)) + " in all. You can go on using the program, and stop at any time.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Get(l, null);
        }
        /// Opens the author's site and takes the file when it arrives in the Downloads folder.
        void Hand()
        {
            var m = Sel; if (m == null) return; Web(m.Main.Urls[0]); int me = ++watch; string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); state.Text = "Waiting for the file in your Downloads folder…";
            new Thread(() => { var end = DateTime.UtcNow.AddMinutes(20); while (!closed && me == watch && DateTime.UtcNow < end) { Thread.Sleep(2000); try { foreach (var f in Directory.GetFiles(dl)) { var i = new FileInfo(f); if ((DateTime.UtcNow - i.LastWriteTimeUtc).TotalMinutes < 25 && (m.Files.Any(x => x.Size == i.Length) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) && OpenModelDb.Import(m, f) != null) { UI(() => { Fill(); state.Text = m.Name + " is here and checked."; }); return; } } } catch { } } }) { IsBackground = true }.Start();
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }
        protected override void OnFormClosed(FormClosedEventArgs e) { closed = cancel = true; base.OnFormClosed(e); }
    }
}
