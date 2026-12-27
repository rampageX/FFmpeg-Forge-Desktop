using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 Forge Toolbox integration of the main window: toolbox host, SMART PROCESSING section, projects / autosave,
    /// REST API host, presets, shared settings access.
    public partial class MainForm : IToolHost, IApiHost
    {
        public static MainForm Instance;
        static readonly object setLock = new object();
        static Dictionary<string, string> fileSettings;

        // ------------------------------------------------------------------ settings shared with the tools
        static Dictionary<string, string> Store
        {
            get
            {
                if (Instance != null) return Instance.settings;
                if (fileSettings == null)
                {
                    fileSettings = new Dictionary<string, string>();
                    try { foreach (var l in File.ReadAllLines(Path.Combine(AppPaths.DataDir, "settings.ini"), Encoding.UTF8)) { int i = l.IndexOf('='); if (i > 0) fileSettings[l.Substring(0, i)] = l.Substring(i + 1); } } catch { }
                }
                return fileSettings;
            }
        }

        public static string Setting(string k, string def) { lock (setLock) { string v; return Store.TryGetValue(k, out v) ? v : def; } }

        public static void SetSetting(string k, string v)
        {
            lock (setLock)
            {
                var d = Store; d[k] = v;
                try
                {
                    string p = Path.Combine(AppPaths.DataDir, "settings.ini");
                    Directory.CreateDirectory(Path.GetDirectoryName(p));
                    File.WriteAllLines(p, d.Select(kv => kv.Key + "=" + (kv.Value ?? "").Replace("\r", "").Replace("\n", "")).ToArray(), Encoding.UTF8);
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ IToolHost
        public void AddFiles(IEnumerable<string> files)
        {
            var l = files.ToList();
            if (InvokeRequired) { BeginInvoke((Action)(() => AddFiles(l))); return; }
            if (running) { Log("Toolbox: the queue is busy — add the files when the conversion has finished.", Theme.Accent1); return; }
            AddPaths(l);
        }

        public void AddVideoFilter(string expr)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => AddVideoFilter(expr))); return; }
            filters.Add(new FilterEntry { Kind = 'V', Expr = expr });
            RefreshFilterList(filters.Count - 1);
            Log("+ [VIDEO] " + (expr.Length > 140 ? expr.Substring(0, 140) + "…" : expr), Theme.Text);
        }

        public List<string> QueueFiles()
        {
            if (InvokeRequired) return (List<string>)Invoke((Func<List<string>>)QueueFiles);
            var sel = list.SelectedItems.Cast<ListViewItem>().Select(i => ((Job)i.Tag).Path).ToList();
            return sel.Count > 0 ? sel : list.Items.Cast<ListViewItem>().Select(i => ((Job)i.Tag).Path).ToList();
        }

        /// A copy of one of the four Color Studio grades of the main window (Forge Pipeline Studio).
        public GradeSettings GradeSnapshot(int i)
        {
            if (InvokeRequired) return (GradeSettings)Invoke((Func<GradeSettings>)(() => GradeSnapshot(i)));
            return gradeVersions != null && i >= 0 && i < gradeVersions.Length ? gradeVersions[i].Clone() : null;
        }

        public void OpenPipelineStudio(string file)
        {
            var f = new PipelineStudioForm(this);
            if (file != null) f.LoadFile(file);
            f.Show(this);
        }

        public void OpenToolbox(string tool)
        {
            var f = new ToolboxForm(this, tool);
            f.Show(this);
        }

        // ------------------------------------------------------------------ SMART PROCESSING section
        TableLayoutPanel secSmart; CheckBox chkAutoCrop, chkDedup, chkResumable;

        void BuildSmartSection(Control stack)
        {
            secSmart = Section("SMART PROCESSING  (FORGE TOOLBOX)");
            chkAutoCrop = Check("Remove black bars automatically (detected per file)");
            chkDedup = Check("Drop duplicate frames (variable frame rate, sound kept in sync)");
            chkResumable = Check("Resumable encoding (continues after a crash or Cancel)");
            AddRow(secSmart, null, chkAutoCrop); AddRow(secSmart, null, chkDedup); AddRow(secSmart, null, chkResumable);
            var b = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, BackColor = Theme.Panel, Margin = new Padding(0, Theme.S(2), 0, Theme.S(2)) };
            var bTb = Btn("Forge Toolbox (50 tools)…", 210); bTb.Height = Theme.S(32); bTb.Font = fSmall; bTb.Icon = "cube"; bTb.Primary = true;
            var bMt = Btn("Multitrack editor…", 170); bMt.Height = Theme.S(32); bMt.Font = fSmall; bMt.Icon = "film";
            var bPs = Btn("Pipeline Studio…", 160); bPs.Height = Theme.S(32); bPs.Font = fSmall; bPs.Icon = "filters";
            bPs.Click += (s, e) => OpenPipelineStudio(null);
            foreach (var x in new[] { bTb, bMt, bPs }) { x.Margin = new Padding(0, 0, Theme.S(8), Theme.S(4)); b.Controls.Add(x); }
            AddRow(secSmart, null, b);
            bTb.Click += (s, e) => OpenToolbox(null);
            bMt.Click += (s, e) => { var m = new MultitrackForm(this); var q = QueueFiles(); if (q.Count > 0) m.AddMedia(q.Where(File.Exists)); m.Show(); };
            chkAutoCrop.Checked = Setting("smart_crop", "0") == "1"; chkDedup.Checked = Setting("smart_dedup", "0") == "1"; chkResumable.Checked = Setting("smart_resume", "0") == "1";
            chkAutoCrop.CheckedChanged += (s, e) => settings["smart_crop"] = chkAutoCrop.Checked ? "1" : "0";
            chkDedup.CheckedChanged += (s, e) => settings["smart_dedup"] = chkDedup.Checked ? "1" : "0";
            chkResumable.CheckedChanged += (s, e) => settings["smart_resume"] = chkResumable.Checked ? "1" : "0";
            tips.SetToolTip(chkAutoCrop, "cropdetect on 12 points of each video; the union of the detected pictures is kept, the picture is never cut.");
            tips.SetToolTip(chkDedup, "FFmpeg mpdecimate: repeated frames (animation on twos, screen recordings, frozen picture) are dropped; timestamps are kept (VFR).");
            tips.SetToolTip(chkResumable, "Plain FFmpeg encodes of one video longer than 2 minutes are written in 60 s segments, then joined losslessly.\nInterrupted? Convert the same file with the same settings: the finished segments are reused.");
            stack.Controls.Add(secSmart);
        }

        /// Called by the worker for each video job: black bars + duplicate frames as video filters (first in the chain).
        bool SmartFilters(Job job, ConvSettings s, ref ConvSettings rs)
        {
            if (!s.SmartCrop && !s.SmartDedup) return false;
            if (s.Format.Kind != MediaKind.Video || job.Kind != MediaKind.Video || !job.HasVideo) return false;
            bool changed = false;
            if (s.SmartCrop)
            {
                string crop = Toolkit.CropFilter(job);
                if (crop != null)
                {
                    if (rs == s) rs = rs.Clone();
                    rs.Filters = new List<FilterEntry>(rs.Filters ?? new List<FilterEntry>());
                    rs.Filters.Insert(0, new FilterEntry { Kind = 'V', Expr = crop });
                    UI(() => Log("   Black bars removed: " + crop, Color.FromArgb(118, 185, 0)));
                    changed = true;
                }
                else UI(() => Log("   No black bars.", Theme.Muted));
            }
            if (s.SmartDedup)
            {
                if (rs == s) rs = rs.Clone();
                rs.Filters = new List<FilterEntry>(rs.Filters ?? new List<FilterEntry>());
                rs.Filters.Insert(0, new FilterEntry { Kind = 'V', Expr = "mpdecimate=hi=768:lo=320:frac=0.33" });
                if (!(rs.CustomArgs ?? "").Contains("-fps_mode")) rs.CustomArgs = ((rs.CustomArgs ?? "") + " -fps_mode vfr").Trim();
                UI(() => Log("   Duplicate frames dropped (variable frame rate).", Color.FromArgb(118, 185, 0)));
                changed = true;
            }
            return changed;
        }

        // ------------------------------------------------------------------ projects / autosave
        public static string AutosaveFile { get { return Path.Combine(AppPaths.DataDir, "autosave.forgeproj"); } }
        static string SessionLock { get { return Path.Combine(AppPaths.DataDir, "session.lock"); } }
        System.Windows.Forms.Timer autosaveTimer; string lastAutosave;

        public string ProjectJson()
        {
            SaveSettings();
            var root = new Dictionary<string, object> { { "app", AppInfo.NameAndVersion }, { "saved", DateTime.Now.ToString("s", CultureInfo.InvariantCulture) } };
            root["settings"] = settings.Where(kv => !kv.Key.StartsWith("api_") && kv.Key != "speedhist").ToDictionary(kv => kv.Key, kv => (object)kv.Value);
            root["controls"] = CurrentSettings().ToDictionary(kv => kv.Key, kv => (object)kv.Value);
            root["files"] = list.Items.Cast<ListViewItem>().Select(i => { var j = (Job)i.Tag; return (object)new Dictionary<string, object> { { "path", j.Path }, { "in", j.InPoint }, { "out", j.OutPoint } }; }).ToList();
            return MiniJson.Write(root, true);
        }

        public string LoadProject(string json)
        {
            if (running) return "A conversion is running.";
            var d = MiniJson.Parse(json) as Dictionary<string, object>;
            if (d == null) return "Not a project file.";
            var st = d.ContainsKey("settings") ? d["settings"] as Dictionary<string, object> : null;
            if (st != null)
            {
                foreach (var kv in st) settings[kv.Key] = kv.Value == null ? "" : kv.Value.ToString();
                filters.Clear();
                ApplySettings();
                RefreshFilterList(-1);
            }
            var ctl = d.ContainsKey("controls") ? d["controls"] as Dictionary<string, object> : null;
            if (ctl != null) ApplyPreset(ctl.ToDictionary(kv => kv.Key, kv => kv.Value == null ? "" : kv.Value.ToString()));
            var files = d.ContainsKey("files") ? d["files"] as List<object> : null;
            if (files != null)
            {
                var paths = files.Cast<Dictionary<string, object>>().Select(f => MiniJson.Str(f, "path")).Where(p => p != null && File.Exists(p)).ToList();
                AddPaths(paths);
                foreach (ListViewItem it in list.Items)
                {
                    var j = (Job)it.Tag;
                    var f = files.Cast<Dictionary<string, object>>().FirstOrDefault(x => string.Equals(MiniJson.Str(x, "path"), j.Path, StringComparison.OrdinalIgnoreCase));
                    if (f != null) { j.InPoint = MiniJson.Num(f, "in", -1); j.OutPoint = MiniJson.Num(f, "out", -1); }
                }
                int missing = files.Count - paths.Count;
                if (missing > 0) Log("Project: " + missing + " file(s) not found any more.", Theme.Accent1);
            }
            return null;
        }

        public void RestartAutosave()
        {
            if (autosaveTimer != null) autosaveTimer.Stop();
            if (!firstInstance || Setting("autosave", "1") != "1") return;
            autosaveTimer = new System.Windows.Forms.Timer { Interval = (int)Math.Max(10000, Fx.D(Setting("autosave_s", "60")) * 1000) };
            autosaveTimer.Tick += (s, e) => Autosave();
            autosaveTimer.Start();
        }

        void Autosave()
        {
            try
            {
                if (list.Items.Count == 0 && lastAutosave == null) return;
                string j = ProjectJson();
                string cmp = j.Substring(j.IndexOf("\"settings\"", StringComparison.Ordinal));
                if (cmp == lastAutosave) return;
                lastAutosave = cmp;
                Directory.CreateDirectory(AppPaths.DataDir);
                File.WriteAllText(AutosaveFile + ".tmp", j, new UTF8Encoding(false));
                if (File.Exists(AutosaveFile)) File.Delete(AutosaveFile);
                File.Move(AutosaveFile + ".tmp", AutosaveFile);
            }
            catch { }
        }

        /// At start-up: offers the autosave when the previous session did not close normally.
        static Mutex mainMutex; static bool firstInstance = true;

        void ToolsStartup()
        {
            Instance = this;
            ForgeServer.Host = this;
            // another window of FFmpeg Forge is already open (e.g. started from the Explorer menu): it owns the session
            // lock and the autosave, so this one neither offers a restore nor overwrites them
            try { mainMutex = new Mutex(true, @"Local\FFmpegForge.MainWindow", out firstInstance); } catch { firstInstance = true; }
            if (!firstInstance) { CacheManager.AutoClean(settings); return; }
            bool crashed = File.Exists(SessionLock);
            try { Directory.CreateDirectory(AppPaths.DataDir); File.WriteAllText(SessionLock, DateTime.Now.ToString("s")); } catch { }
            if (crashed && File.Exists(AutosaveFile) && Setting("autosave", "1") == "1")
            {
                var d = MiniJson.Parse(File.ReadAllText(AutosaveFile)) as Dictionary<string, object>;
                int n = d != null && d.ContainsKey("files") ? ((List<object>)d["files"]).Count : 0;
                if (n > 0 && MessageBox.Show(this, "FFmpeg Forge did not close normally last time.\n\nRestore the queue (" + n + " file(s)) and the settings saved at " + File.GetLastWriteTime(AutosaveFile).ToString("g") + "?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    string err = LoadProject(File.ReadAllText(AutosaveFile));
                    Log(err ?? "Previous session restored.", err == null ? Theme.Success : Theme.Accent1);
                }
            }
            RestartAutosave();
            CacheManager.AutoClean(settings);
            ServerForm.AutoStart(m => UI(() => Log(m, Theme.Muted)));
        }

        void ToolsShutdown()
        {
            try { if (ForgeServer.Api != null) ForgeServer.Api.Stop(); if (ForgeServer.Node != null) ForgeServer.Node.Stop(); } catch { }
            if (!firstInstance) return;
            try { Autosave(); File.Delete(SessionLock); } catch { }
            try { if (mainMutex != null) mainMutex.ReleaseMutex(); } catch { }
        }

        // ------------------------------------------------------------------ presets (main-window controls)
        static readonly string[] AkbpsItems = { "Auto", "64", "96", "128", "160", "192", "256", "320", "448", "640" };

        public Dictionary<string, string> CurrentSettings()
        {
            var d = new Dictionary<string, string>();
            if (InvokeRequired) return (Dictionary<string, string>)Invoke((Func<Dictionary<string, string>>)CurrentSettings);
            var f = cbFormat.SelectedItem as OutFormat; if (f != null) d["format"] = f.Label;
            var vc = cbVCodec.SelectedItem as Choice; if (vc != null) d["vcodec"] = vc.Key;
            d["quality"] = cbQuality.SelectedIndex.ToString(); d["preset"] = cbPreset.SelectedIndex.ToString();
            d["akbps"] = cbAKbps.SelectedItem as string ?? "Auto";
            d["normalize"] = chkNorm.Checked ? "1" : "0"; d["loud_target"] = cbLoud.SelectedIndex.ToString();
            var ch = cbCh.SelectedItem as Choice; if (ch != null) d["chlayout"] = ch.Key;
            d["scale_on"] = chkScale.Checked ? "1" : "0";
            var stp = cbScaleType.SelectedItem as Scaling.ScaleType; if (stp != null) d["scale_type"] = stp.Key;
            d["scale_factor"] = cbScaleFactor.SelectedIndex.ToString();
            d["deint"] = cbDeint.SelectedIndex.ToString();
            d["smart_crop"] = chkAutoCrop.Checked ? "1" : "0"; d["smart_dedup"] = chkDedup.Checked ? "1" : "0";
            d["resw"] = ((int)resVideo.W.Value).ToString(); d["resh"] = ((int)resVideo.H.Value).ToString(); d["resmode"] = resVideo.Mode.SelectedIndex.ToString(); d["fps"] = cbFps.Text; d["vbitrate"] = ((int)nuVBitrate.Value).ToString(); d["rotate"] = cbRotate.SelectedIndex.ToString(); d["arate"] = cbRate.SelectedIndex.ToString();
            return d;
        }

        public void ApplyPreset(Dictionary<string, string> p)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => ApplyPreset(p))); return; }
            string v; int n;
            Action<ComboBox, string> idx = (cb, k) => { if (p.TryGetValue(k, out v) && int.TryParse(v, out n) && n >= 0 && n < cb.Items.Count) cb.SelectedIndex = n; };
            if (p.TryGetValue("format", out v))
            {
                var fmt = Formats.All.FirstOrDefault(x => x.Label == v);
                if (fmt != null) { if (fmt.Kind != category) SetCategory(fmt.Kind); for (int i = 0; i < cbFormat.Items.Count; i++) if (cbFormat.Items[i] is OutFormat && ((OutFormat)cbFormat.Items[i]).Label == v) { cbFormat.SelectedIndex = i; break; } }
            }
            if (p.TryGetValue("vcodec", out v)) for (int i = 0; i < cbVCodec.Items.Count; i++) { var c = cbVCodec.Items[i] as Choice; if (c != null && c.Key == v) { cbVCodec.SelectedIndex = i; break; } }
            idx(cbQuality, "quality"); idx(cbPreset, "preset"); idx(cbLoud, "loud_target"); idx(cbScaleFactor, "scale_factor"); idx(cbDeint, "deint");
            if (p.TryGetValue("akbps", out v)) { int i = Array.IndexOf(AkbpsItems, v); if (i >= 0 && i < cbAKbps.Items.Count) cbAKbps.SelectedIndex = i; }
            if (p.TryGetValue("normalize", out v)) chkNorm.Checked = v == "1";
            idx(resVideo.Mode, "resmode"); idx(cbRotate, "rotate"); idx(cbRate, "arate"); if (p.TryGetValue("fps", out v)) { int i = cbFps.Items.IndexOf(v); if (i >= 0) cbFps.SelectedIndex = i; } if (p.TryGetValue("vbitrate", out v) && int.TryParse(v, out n)) nuVBitrate.Value = Math.Max(0, Math.Min(nuVBitrate.Maximum, n));
            { string w5, h5; int rw, rh; if (p.TryGetValue("resw", out w5) && p.TryGetValue("resh", out h5) && int.TryParse(w5, out rw) && int.TryParse(h5, out rh)) { int i = Enumerable.Range(0, resVideo.PW.Length).FirstOrDefault(q => resVideo.PW[q] == rw && resVideo.PH[q] == rh); if (i > 0 || rw == 0 && rh == 0) resVideo.Preset.SelectedIndex = i; else { resVideo.Preset.SelectedIndex = resVideo.PW.Length - 1; resVideo.W.Value = rw; resVideo.H.Value = rh; } } }
            if (p.TryGetValue("chlayout", out v)) for (int i = 0; i < cbCh.Items.Count; i++) if (((Choice)cbCh.Items[i]).Key == v) cbCh.SelectedIndex = i;
            if (p.TryGetValue("scale_on", out v)) chkScale.Checked = v == "1";
            if (p.TryGetValue("scale_type", out v)) for (int i = 0; i < cbScaleType.Items.Count; i++) { var t = cbScaleType.Items[i] as Scaling.ScaleType; if (t != null && t.Key == v) cbScaleType.SelectedIndex = i; }
            if (p.TryGetValue("smart_crop", out v)) chkAutoCrop.Checked = v == "1";
            if (p.TryGetValue("smart_dedup", out v)) chkDedup.Checked = v == "1";
            if (p.TryGetValue("filters_add", out v)) foreach (var x in v.Split('\u001F')) if (x.Trim().Length > 0) AddVideoFilter(x.Trim());
        }

        // ------------------------------------------------------------------ IApiHost
        public object ApiStatus()
        {
            Func<object> f = () => new Dictionary<string, object> {
                { "running", running }, { "status", statusLbl.Text },
                { "queue", list.Items.Cast<ListViewItem>().Select(i => { var j = (Job)i.Tag; return (object)new Dictionary<string, object> { { "path", j.Path }, { "status", j.Status }, { "progress", Math.Round(j.Progress, 4) }, { "output", j.Output }, { "error", j.Error } }; }).ToList() } };
            return InvokeRequired ? Invoke(f) : f();
        }
        public int ApiAdd(IEnumerable<string> files) { var l = files.ToList(); if (l.Count == 0) return 0; Invoke((Action)(() => AddPaths(l))); return l.Count; }
        public bool ApiStart() { bool ok = false; Invoke((Action)(() => { if (!running && list.Items.Count > 0) { StartConversion(); ok = true; } })); return ok; }
        public void ApiCancel() { cancelRequested = true; }
    }
}
