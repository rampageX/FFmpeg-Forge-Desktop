using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.0 — Watch folders: every new video or picture dropped into a watched folder is converted automatically with a
    /// preset of the Explorer menu (codec / format, resolution, upscaling model: GPU, no quality loss), into an output
    /// folder ("Converted" inside the watched folder by default, never watched itself). Active while FFmpeg Forge is open.
    /// The list is stored in watchfolders.ini (Settings folder / %APPDATA%\FFmpegForge).
    public static class WatchFolders
    {
        public class Entry
        {
            public bool Enabled = true;
            public string Folder = "", Preset = "", OutDir = "";
            public string Output { get { return string.IsNullOrEmpty(OutDir) ? Path.Combine(Folder, "Converted") : OutDir; } }
            public string Line() { return (Enabled ? "1" : "0") + "|" + Folder + "|" + Preset + "|" + OutDir; }
            public static Entry Parse(string l)
            {
                var f = l.Split('|');
                if (f.Length < 3) return null;
                return new Entry { Enabled = f[0] == "1", Folder = f[1], Preset = f[2], OutDir = f.Length > 3 ? f[3] : "" };
            }
        }

        public static readonly List<Entry> Entries = new List<Entry>();
        static readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        static readonly Dictionary<string, KeyValuePair<long, int>> pending = new Dictionary<string, KeyValuePair<long, int>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Entry> pendingEntry = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Thread worker;
        static Form owner;
        public static Action<string> Log;

        static string FilePath { get { return Path.Combine(AppPaths.DataDir, "watchfolders.ini"); } }

        public static void Load()
        {
            Entries.Clear();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                    { var e = Entry.Parse(l.Trim()); if (e != null && e.Folder.Length > 0) Entries.Add(e); }
            }
            catch { }
        }

        public static void Save()
        {
            try { Directory.CreateDirectory(AppPaths.DataDir); File.WriteAllLines(FilePath, Entries.Select(e => e.Line()).ToArray(), new UTF8Encoding(false)); } catch { }
        }

        public static int ActiveCount { get { lock (watchers) return watchers.Count; } }

        public static void Start(Form form)
        {
            owner = form;
            Load();
            Restart();
            if (worker == null)
            {
                worker = new Thread(Loop) { IsBackground = true, Name = "WatchFolders" };
                worker.Start();
            }
        }

        /// (Re)creates the folder watchers from the list.
        public static void Restart()
        {
            lock (watchers)
            {
                foreach (var w in watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
                watchers.Clear();
                foreach (var e in Entries.Where(x => x.Enabled))
                {
                    if (!Directory.Exists(e.Folder) || QuickConvert.Find(e.Preset) == null) continue;
                    try
                    {
                        var ent = e;
                        var w = new FileSystemWatcher(e.Folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite };
                        FileSystemEventHandler h = (s, a) => Seen(a.FullPath, ent);
                        w.Created += h; w.Changed += h;
                        w.Renamed += (s, a) => Seen(a.FullPath, ent);
                        w.EnableRaisingEvents = true;
                        watchers.Add(w);
                    }
                    catch (Exception ex) { if (Log != null) Log("Watch folder not available: " + e.Folder + " (" + ex.Message + ")"); }
                }
            }
        }

        static bool Wanted(string path, Entry e)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".part" || ext == ".tmp" || ext == ".crdownload" || ext == ".partial" || Path.GetFileName(path).StartsWith("~")) return false;
            var p = QuickConvert.Find(e.Preset);
            if (p == null) return false;
            var k = Formats.KindFromExt(path);
            return k == p.Source;
        }

        static void Seen(string path, Entry e)
        {
            if (!Wanted(path, e)) return;
            lock (pending)
            {
                if (done.Contains(path)) return;
                pending[path] = new KeyValuePair<long, int>(-1, 0);
                pendingEntry[path] = e;
            }
        }

        /// A file is converted once its size has not changed for 3 checks in a row and it can be opened (copy finished).
        static void Loop()
        {
            while (true)
            {
                Thread.Sleep(1000);
                List<string> ready = new List<string>();
                lock (pending)
                {
                    foreach (var path in pending.Keys.ToList())
                    {
                        long size = -1;
                        try { var fi = new FileInfo(path); if (!fi.Exists) { pending.Remove(path); continue; } size = fi.Length; } catch { continue; }
                        var prev = pending[path];
                        int stable = size == prev.Key && size > 0 ? prev.Value + 1 : 0;
                        pending[path] = new KeyValuePair<long, int>(size, stable);
                        if (stable >= 3)
                        {
                            try { using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { } } catch { continue; }
                            ready.Add(path);
                        }
                    }
                }
                foreach (var path in ready)
                {
                    Entry e;
                    lock (pending) { e = pendingEntry[path]; pending.Remove(path); pendingEntry.Remove(path); done.Add(path); }
                    Launch(path, e);
                }
            }
        }

        static void Launch(string path, Entry e)
        {
            try
            {
                string exe = Application.ExecutablePath;
                string args = "--quick " + Installers.QuoteArg(e.Preset) + " --out " + Installers.QuoteArg(e.Output) + " " + Installers.QuoteArg(path);
                Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
                if (Log != null) Log("Watch folder: " + Path.GetFileName(path) + " → " + (QuickConvert.Find(e.Preset) ?? new QuickPreset("", MediaKind.Video, e.Preset, "")).Label + "  (" + e.Output + ")");
            }
            catch (Exception ex) { if (Log != null) Log("Watch folder: could not start the conversion of " + path + ": " + ex.Message); }
        }
    }

    /// 4.0 — The watch folders window: list, add / edit / remove, on / off.
    public class WatchFoldersForm : Form
    {
        readonly ListView lv;

        public WatchFoldersForm()
        {
            Text = AppInfo.Name + " — Watch folders";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.S(860), Theme.S(420));
            MinimumSize = new Size(Theme.S(640), Theme.S(320));
            AppIcon.Apply(this);
            var info = new Label
            {
                Dock = DockStyle.Top, Height = Theme.S(58), ForeColor = Theme.Muted, Padding = new Padding(Theme.S(14), Theme.S(10), Theme.S(14), 0),
                Text = "Every new video or picture dropped into a watched folder is converted automatically with the chosen preset (GPU, no quality loss).\n" +
                       "The files are written to the output folder (\"Converted\" inside the watched folder by default). Watching runs while FFmpeg Forge is open."
            };
            lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, HideSelection = false };
            lv.Columns.Add("Watched folder", Theme.S(300)); lv.Columns.Add("Preset", Theme.S(300)); lv.Columns.Add("Output folder", Theme.S(240));
            lv.DoubleClick += (s, e) => EditSelected();
            var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(14), Theme.S(4), Theme.S(14), Theme.S(4)) };
            mid.Controls.Add(lv);
            var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Theme.S(54), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(Theme.S(10), Theme.S(8), Theme.S(10), 0), BackColor = Theme.Side };
            var bClose = new FlatBtn("Close") { Width = Theme.S(100), Height = Theme.S(36) };
            var bAdd = new FlatBtn("Add folder…") { Width = Theme.S(140), Height = Theme.S(36), Primary = true };
            var bEdit = new FlatBtn("Edit…") { Width = Theme.S(100), Height = Theme.S(36) };
            var bDel = new FlatBtn("Remove") { Width = Theme.S(100), Height = Theme.S(36) };
            var bOpen = new FlatBtn("Open output") { Width = Theme.S(130), Height = Theme.S(36) };
            bClose.Click += (s, e) => Close();
            bAdd.Click += (s, e) => { var en = new WatchFolders.Entry(); if (EditEntry(en, true)) { WatchFolders.Entries.Add(en); Changed(); } };
            bEdit.Click += (s, e) => EditSelected();
            bDel.Click += (s, e) => { foreach (ListViewItem it in lv.SelectedItems) WatchFolders.Entries.Remove((WatchFolders.Entry)it.Tag); Changed(); };
            bOpen.Click += (s, e) => { if (lv.SelectedItems.Count == 1) { var en = (WatchFolders.Entry)lv.SelectedItems[0].Tag; try { Directory.CreateDirectory(en.Output); Process.Start(new ProcessStartInfo(en.Output) { UseShellExecute = true }); } catch { } } };
            foreach (var b in new[] { bClose, bAdd, bEdit, bDel, bOpen }) { b.Margin = new Padding(Theme.S(8), 0, 0, 0); btns.Controls.Add(b); }
            Controls.Add(mid); Controls.Add(btns); Controls.Add(info);
            lv.ItemChecked += (s, e) => { var en = e.Item.Tag as WatchFolders.Entry; if (en != null && en.Enabled != e.Item.Checked && !filling) { en.Enabled = e.Item.Checked; WatchFolders.Save(); WatchFolders.Restart(); } };
            Fill();
        }

        bool filling;
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        void Fill()
        {
            filling = true;
            lv.Items.Clear();
            foreach (var en in WatchFolders.Entries)
            {
                var p = QuickConvert.Find(en.Preset);
                var it = new ListViewItem(new[] { en.Folder, p != null ? p.Label : "(unknown preset " + en.Preset + ")", en.Output }) { Tag = en, Checked = en.Enabled };
                lv.Items.Add(it);
            }
            filling = false;
        }

        void Changed() { WatchFolders.Save(); WatchFolders.Restart(); Fill(); }

        void EditSelected()
        {
            if (lv.SelectedItems.Count != 1) return;
            var en = (WatchFolders.Entry)lv.SelectedItems[0].Tag;
            if (EditEntry(en, false)) Changed();
        }

        /// Folder + preset (codec / format, resolution, model) + output folder.
        bool EditEntry(WatchFolders.Entry en, bool isNew)
        {
            using (var f = new Form())
            {
                f.Text = AppInfo.Name + " — " + (isNew ? "Add a watch folder" : "Edit the watch folder");
                f.Font = Font; f.BackColor = Theme.Bg; f.ForeColor = Theme.Text; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = f.MinimizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent; f.ClientSize = new Size(Theme.S(620), Theme.S(300));
                int y = Theme.S(16), lw = Theme.S(130), x2 = Theme.S(150), w2 = Theme.S(360);
                Func<string, Label> L = t => { var l = new Label { Text = t, Location = new Point(Theme.S(16), y + Theme.S(4)), Size = new Size(lw, Theme.S(22)), ForeColor = Theme.Muted }; f.Controls.Add(l); return l; };
                L("Watched folder");
                var tbFolder = new TextBox { Text = en.Folder, Location = new Point(x2, y), Width = w2, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                var bF = new FlatBtn("…") { Location = new Point(x2 + w2 + Theme.S(8), y - Theme.S(2)), Size = new Size(Theme.S(40), Theme.S(28)) };
                bF.Click += (s, e) => { using (var d = new FolderBrowserDialog { SelectedPath = tbFolder.Text }) if (d.ShowDialog(f) == DialogResult.OK) tbFolder.Text = d.SelectedPath; };
                f.Controls.Add(tbFolder); f.Controls.Add(bF); y += Theme.S(40);
                L("Codec / format");
                var cbCodec = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(x2, y), Width = w2 };
                var keys = new List<string>();
                foreach (var c in QuickConvert.StudioCodecs) { cbCodec.Items.Add("Video  ·  " + c.Label); keys.Add("s:" + c.Key); }
                foreach (var c in QuickConvert.StudioImages) { cbCodec.Items.Add("Picture  ·  " + c.Label); keys.Add("i:" + c.Key); }
                foreach (var p in QuickConvert.Presets.Where(p => p.Group == "Web & sharing")) { cbCodec.Items.Add("Video  ·  " + p.Label); keys.Add(p.Id); }
                f.Controls.Add(cbCodec); y += Theme.S(40);
                L("Resolution");
                var cbSize = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(x2, y), Width = w2 };
                f.Controls.Add(cbSize); y += Theme.S(40);
                L("Upscaling model");
                var cbModel = new ForgeCombo { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(x2, y), Width = w2 };
                f.Controls.Add(cbModel); y += Theme.S(40);
                L("Output folder");
                var tbOut = new TextBox { Text = en.OutDir, Location = new Point(x2, y), Width = w2, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                var bO = new FlatBtn("…") { Location = new Point(x2 + w2 + Theme.S(8), y - Theme.S(2)), Size = new Size(Theme.S(40), Theme.S(28)) };
                bO.Click += (s, e) => { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(f) == DialogResult.OK) tbOut.Text = d.SelectedPath; };
                var hint = new Label { Text = "empty = a \"Converted\" folder inside the watched folder", Location = new Point(x2, y + Theme.S(28)), AutoSize = true, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8f) };
                f.Controls.Add(tbOut); f.Controls.Add(bO); f.Controls.Add(hint); y += Theme.S(64);
                var sizeKeys = new List<string>(); var modelKeys = new List<string>();
                Action fillModels = () =>
                {
                    cbModel.Items.Clear(); modelKeys.Clear();
                    cbModel.Items.Add("Automatic (FSR 1 to enlarge, EWA Lanczos to reduce)"); modelKeys.Add("");
                    if (cbCodec.SelectedIndex < 0 || cbSize.SelectedIndex < 0 || sizeKeys.Count == 0) return;
                    string t; var ch = QuickConvert.ModelChoices(keys[cbCodec.SelectedIndex] + ":" + sizeKeys[cbSize.SelectedIndex], out t);
                    if (ch != null) foreach (var c in ch) { cbModel.Items.Add(c.Value); modelKeys.Add(c.Key.Substring(c.Key.LastIndexOf(':') + 1)); }
                    cbModel.SelectedIndex = 0;
                };
                Action fillSizes = () =>
                {
                    cbSize.Items.Clear(); sizeKeys.Clear();
                    if (cbCodec.SelectedIndex < 0) return;
                    string k = keys[cbCodec.SelectedIndex];
                    if (!k.Contains(":")) { cbSize.Items.Add("(this preset keeps the size)"); cbSize.SelectedIndex = 0; cbSize.Enabled = cbModel.Enabled = false; cbModel.Items.Clear(); return; }
                    cbSize.Enabled = cbModel.Enabled = true;
                    string t; var ch = QuickConvert.Choices(k + ":?", out t);
                    if (ch != null) foreach (var c in ch) { if (c.Key.EndsWith(":" + QuickConvert.CustomKey)) continue; cbSize.Items.Add(c.Value); sizeKeys.Add(c.Key.Substring(c.Key.LastIndexOf(':') + 1)); }     // 4.3: no typed size for watch folders
                    if (cbSize.Items.Count > 0) cbSize.SelectedIndex = Math.Min(3, cbSize.Items.Count - 1);
                    fillModels();
                };
                cbCodec.SelectedIndexChanged += (s, e) => fillSizes();
                cbSize.SelectedIndexChanged += (s, e) => fillModels();
                // current preset
                var pp = (en.Preset ?? "").Split(':');
                int ci = pp.Length >= 2 ? keys.IndexOf(pp[0] + ":" + pp[1]) : keys.IndexOf(en.Preset ?? "");
                cbCodec.SelectedIndex = ci >= 0 ? ci : keys.IndexOf("s:h265-10");
                if (pp.Length >= 3) { int si = sizeKeys.IndexOf(pp[2]); if (si >= 0) cbSize.SelectedIndex = si; }
                if (pp.Length >= 4) { int mi = modelKeys.IndexOf(pp[3]); if (mi >= 0) cbModel.SelectedIndex = mi; }
                var ok = new FlatBtn("OK") { Primary = true, Location = new Point(f.ClientSize.Width - Theme.S(232), y), Size = new Size(Theme.S(100), Theme.S(34)) };
                var cancel = new FlatBtn("Cancel") { Location = new Point(f.ClientSize.Width - Theme.S(122), y), Size = new Size(Theme.S(100), Theme.S(34)) };
                f.ClientSize = new Size(f.ClientSize.Width, y + Theme.S(50));
                bool result = false;
                ok.Click += (s, e) =>
                {
                    if (!Directory.Exists(tbFolder.Text)) { MessageBox.Show(f, "Choose an existing folder to watch.", f.Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                    string k = keys[cbCodec.SelectedIndex];
                    string id = !k.Contains(":") ? k : k + ":" + sizeKeys[Math.Max(0, cbSize.SelectedIndex)] + (cbModel.SelectedIndex > 0 && modelKeys[cbModel.SelectedIndex].Length > 0 ? ":" + modelKeys[cbModel.SelectedIndex] : "");
                    if (QuickConvert.Find(id) == null) { MessageBox.Show(f, "This combination is not available.", f.Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                    string outDir = tbOut.Text.Trim();
                    if (outDir.Length > 0 && string.Equals(Path.GetFullPath(outDir).TrimEnd('\\', '/'), Path.GetFullPath(tbFolder.Text).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    { MessageBox.Show(f, "The output folder must be different from the watched folder (otherwise the converted files would be converted again).", f.Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                    en.Folder = tbFolder.Text.Trim(); en.Preset = id; en.OutDir = outDir;
                    result = true; f.Close();
                };
                cancel.Click += (s, e) => f.Close();
                f.Controls.Add(ok); f.Controls.Add(cancel);
                f.ShowDialog(this);
                return result;
            }
        }
    }
}
