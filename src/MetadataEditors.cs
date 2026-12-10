using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public class ChapterEditorForm : VerifiedEditor
    {
        readonly DataGridView grid;
        readonly TextBox fileBox, logBox;
        Job src;

        public ChapterEditorForm(string file)
        {
            Text = "FFmpeg Forge Lite" + " — Chapter editor";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(900), Theme.S(640));
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(48), ColumnCount = 2, Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), Theme.S(4)) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(50)));
            fileBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            var bB = new FlatBtn("…") { Dock = DockStyle.Fill };
            bB.Click += (s, e) => { if (Busy) return; using (var d = new OpenFileDialog { Filter = "MKV / MP4 / MOV|*.mkv;*.mp4;*.m4v;*.mov" }) if (d.ShowDialog(this) == DialogResult.OK) Guard(() => LoadFile(d.FileName)); };
            top.Controls.Add(fileBox, 0, 0); top.Controls.Add(bB, 1, 0);
            grid = new DataGridView { Dock = DockStyle.Fill, BackgroundColor = Theme.Card, ForeColor = Theme.Text, AllowUserToAddRows = true, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None };
            StyleGrid(grid);
            grid.Columns.Add("t", "Start (hh:mm:ss.mmm)"); grid.Columns.Add("end", "End (hh:mm:ss.mmm)"); grid.Columns.Add("n", "Title"); grid.Columns[1].FillWeight = 30;
            grid.Columns[0].FillWeight = 30;
            var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Theme.S(220), FlowDirection = FlowDirection.TopDown, AutoScroll = true, BackColor = Theme.Panel, Padding = new Padding(Theme.S(10)) };
            Action<string, Action> b = (t, a) => { var x = new FlatBtn(t) { Width = Theme.S(196), Height = Theme.S(32), Margin = new Padding(0, 0, 0, Theme.S(6)) }; x.Click += (s, e) => { if (!Busy) Guard(a); }; side.Controls.Add(x); };
            b("Sort by time", () => Fill(Read().OrderBy(c => c.Start).ToList()));
            b("Number the titles", () => { var l = Read(); for (int i = 0; i < l.Count; i++) l[i].Title = "Chapter " + (i + 1); Fill(l); });
            b("Every 5 minutes", () => { if (src == null) return; if (MessageBox.Show(this,"Replace the current chapter list?","Chapters",MessageBoxButtons.YesNo)!=DialogResult.Yes) return; var l=new List<Chapter>(); for(double t=0;t<src.Duration;t+=300) l.Add(new Chapter {Start=t,End=Math.Min(t+300,src.Duration),Title="Chapter "+(l.Count+1)}); Fill(l); });
            b("Import text / metadata…", () => { using (var d = new OpenFileDialog { Filter = "Chapter text / FFmetadata|*.txt;*.ffmeta;*.ffmetadata" }) if (d.ShowDialog(this) == DialogResult.OK) Fill(VerifiedMkv.ParseText(File.ReadAllText(d.FileName),src==null?0:src.Duration)); });
            b("Paste (YouTube lines)", () => { if (Clipboard.ContainsText()) Fill(VerifiedMkv.ParseText(Clipboard.GetText(),src==null?0:src.Duration)); });
            b("Copy as YouTube lines", () => { var l = Read(); Clipboard.SetText(string.Join("\r\n", l.Select(c => Fx.Time(c.Start, false) + " " + c.Title).ToArray())); Log("Copied."); });
            b("Export OGM text…", () => { using (var d = new SaveFileDialog { Filter = "Text|*.txt", FileName = "chapters.txt" }) if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllText(d.FileName, VerifiedMkv.ChaptersToText(Read())); });
            b("Export FFmetadata…", () => { if(src==null)return;using(var dlg=new SaveFileDialog{Filter="FFmetadata|*.ffmeta",FileName="chapters.ffmeta"})if(dlg.ShowDialog(this)==DialogResult.OK)File.WriteAllText(dlg.FileName,VerifiedMkv.ChaptersToFfmetadata(Read(),src.Duration),new UTF8Encoding(false)); });
            b("Remove all", () => grid.Rows.Clear());
            var save = new FlatBtn("Write into a copy") { Width = Theme.S(196), Height = Theme.S(38), Primary = true, Margin = new Padding(0, Theme.S(12), 0, 0) };
            save.Click += (s, e) => { if (!Busy) Guard(Write); }; side.Controls.Add(save);
            var stop = new FlatBtn("Cancel write") { Width = save.Width, Height = Theme.S(32), Enabled = false }; stop.Click += (s,e) => CancelWrite(); side.Controls.Add(stop); BindEditor(grid, top, save, stop);
            logBox = new TextBox { Dock = DockStyle.Bottom, Height = Theme.S(90), Multiline = true, ReadOnly = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            Controls.Add(grid); Controls.Add(side); Controls.Add(logBox); Controls.Add(top);
            if (file != null) Shown += (s, e) => Guard(() => LoadFile(file));
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }
        protected override void Log(string s) { logBox.AppendText(s + Environment.NewLine); }

        void LoadFile(string f)
        {
            if (!File.Exists(f)) return;
            VerifiedMkv.EditorPath(f);
            var next=Fx.Info(f); if(!next.Probed || !(next.Duration>0)) throw new InvalidOperationException("Cannot read source duration.");
            var ch = Toolkit.ReadChapters(f);
            fileBox.Text=f; src=next;
            Fill(ch);
            Log(Path.GetFileName(f) + ": " + ch.Count + " chapters, " + Fx.Time(src.Duration));
        }

        void Fill(List<Chapter> l) { grid.Rows.Clear(); foreach (var c in l) grid.Rows.Add(Fx.Time(c.Start), Fx.Time(c.End), c.Title); }

        List<Chapter> Read()
        {
            var r = new List<Chapter>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow) continue;
                double t = VerifiedMkv.ParseTime(Convert.ToString(row.Cells[0].Value));
                double end = VerifiedMkv.ParseTime(Convert.ToString(row.Cells[1].Value));
                r.Add(new Chapter { Start = t, End=end, Title = Convert.ToString(row.Cells[2].Value) ?? "" });
            }
            return r;
        }

        void Write()
        {
            if (src == null) throw new InvalidOperationException("Choose an MKV, MP4 or MOV source.");
            grid.EndEdit(); var l = Read().OrderBy(c => c.Start).ToList(); var source=src.Path;
            var output=Fx.OutPath(source,"chapters",Path.GetExtension(source));
            StartWrite((log,cancel) => VerifiedMkv.WriteEditorChapters(source,l,output,log,cancel));
        }
    }

    public class MetadataEditorForm : VerifiedEditor
    {
        readonly DataGridView grid;
        readonly TextBox fileBox, logBox;

        List<VerifiedMkv.Tag> original = new List<VerifiedMkv.Tag>();
        string path;

        public MetadataEditorForm(string file)
        {
            Text = "FFmpeg Forge Lite" + " — Metadata editor";
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(Theme.S(1000), Theme.S(680));
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(48), ColumnCount = 2, Padding = new Padding(Theme.S(12), Theme.S(8), Theme.S(12), Theme.S(4)) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Theme.S(50)));
            fileBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            var bB = new FlatBtn("…") { Dock = DockStyle.Fill };
            bB.Click += (s, e) => { if (Busy) return; using (var d = new OpenFileDialog { Filter = "MKV / MP4 / MOV|*.mkv;*.mp4;*.m4v;*.mov" }) if (d.ShowDialog(this) == DialogResult.OK) Guard(() => LoadFile(d.FileName)); };
            top.Controls.Add(fileBox, 0, 0); top.Controls.Add(bB, 1, 0);
            grid = new DataGridView { Dock = DockStyle.Fill, BackgroundColor = Theme.Card, ForeColor = Theme.Text, AllowUserToAddRows = true, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None };
            StyleGrid(grid);
            grid.Columns.Add("s", "Target (file or #stream)"); grid.Columns.Add("k", "Key"); grid.Columns.Add("v", "Value");
            grid.Columns[0].FillWeight = 22; grid.Columns[1].FillWeight = 22;
            var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Theme.S(240), FlowDirection = FlowDirection.TopDown, AutoScroll = true, BackColor = Theme.Panel, Padding = new Padding(Theme.S(10)) };
            Action<string, Action> b = (t, a) => { var x = new FlatBtn(t) { Width = Theme.S(216), Height = Theme.S(32), Margin = new Padding(0, 0, 0, Theme.S(6)) }; x.Click += (s, e) => { if (!Busy) Guard(a); }; side.Controls.Add(x); };
            b("Add common tags", () => { foreach (var k in new[] { "title", "artist", "album", "date", "genre", "comment", "description", "copyright", "encoded_by" }) if (!Rows().Any(r => r.Stream < 0 && r.Key == k)) grid.Rows.Add("file", k, ""); });
            b("Set language of all audio…", () => SetLang("audio"));
            b("Set language of all subtitles…", () => SetLang("subtitle"));
            b("Strip text tags into copy…", () => StripText());
            var save = new FlatBtn("Write into a copy") { Width = Theme.S(216), Height = Theme.S(38), Primary = true, Margin = new Padding(0, Theme.S(12), 0, 0) };
            save.Click += (s, e) => { if (!Busy) Guard(Write); }; side.Controls.Add(save);
            var stop = new FlatBtn("Cancel write") { Width = save.Width, Height = Theme.S(32), Enabled = false }; stop.Click += (s,e) => CancelWrite(); side.Controls.Add(stop); BindEditor(grid, top, save, stop);
            side.Controls.Add(new Label { Text = "Editable container tags and track names/languages; default/forced flags where supported. Strip text tags preserves playback metadata and chapters. Writes a verified copy; not a privacy scrub.", Width = Theme.S(216), Height = Theme.S(160), ForeColor = Theme.Muted });
            logBox = new TextBox { Dock = DockStyle.Bottom, Height = Theme.S(90), Multiline = true, ReadOnly = true, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f) };
            Controls.Add(grid); Controls.Add(side); Controls.Add(logBox); Controls.Add(top);
            if (file != null) Shown += (s, e) => Guard(() => LoadFile(file));
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }
        protected override void Log(string s) { logBox.AppendText(s + Environment.NewLine); }

        void LoadFile(string f)
        {
            if(!File.Exists(f)) return;
            VerifiedMkv.EditorPath(f);
            List<string> streams;
            var next=VerifiedMkv.ReadEditorTags(f,out streams);
            path=f;fileBox.Text=f;grid.Rows.Clear();original=next;
            foreach(var t in original) grid.Rows.Add(t.Stream<0?"file":"#"+t.Stream+" "+t.Type,t.Key,t.Value);
            Log(Path.GetFileName(f)+": "+original.Count+" editable tags. Streams: "+string.Join(", ",streams.ToArray()));
        }

        List<VerifiedMkv.Tag> Rows()
        {
            var r=new List<VerifiedMkv.Tag>();
            foreach(DataGridViewRow row in grid.Rows) {
                if(row.IsNewRow)continue;
                string target=Convert.ToString(row.Cells[0].Value),key=Convert.ToString(row.Cells[1].Value),value=Convert.ToString(row.Cells[2].Value)??"";
                int st=-1;
                if(target!="file") {
                    if(!target.StartsWith("#")||!int.TryParse(target.Substring(1).Split(' ')[0],out st)||st<0) throw new FormatException("Invalid track target: "+target);
                }
                r.Add(new VerifiedMkv.Tag {Stream=st,Key=key,Value=value});
            }
            return r;
        }

        void StripText()
        {
            if(path==null)throw new InvalidOperationException("Choose an MKV, MP4 or MOV source.");
            if(MessageBox.Show(this,"Write a new copy with descriptive text tags removed?\nMP4/MOV removes file-level text; MKV also removes removable track text. Language, playback tags, chapters and encoded media are kept. Unsaved edits are not applied.","Strip text tags",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            var source=path;var output=Fx.OutPath(source,"text tags stripped",Path.GetExtension(source));
            StartWrite((log,cancel)=>VerifiedMkv.StripEditorTextTags(source,output,log,cancel));
        }
        void SetLang(string kind)
        {
            if(path==null)throw new InvalidOperationException("Choose an MKV, MP4 or MOV source.");
            string lang = InputBox.Show("ISO 639-2 language code (fra, eng, deu, spa, jpn…):", "eng");
            if (string.IsNullOrEmpty(lang)) return;
            List<string> streams; VerifiedMkv.ReadEditorTags(path, out streams);
            foreach (var s in streams.Where(x => x.Contains(" " + kind)))
            {
                string id = s.Split(' ')[0];
                bool found = false;
                foreach (DataGridViewRow row in grid.Rows) if (!row.IsNewRow && Convert.ToString(row.Cells[0].Value).StartsWith(id + " ") && Convert.ToString(row.Cells[1].Value) == "language") { row.Cells[2].Value = lang; found = true; }
                if (!found) grid.Rows.Add(id + " " + kind, "language", lang);
            }
        }

        void Write()
        {
            if(path==null)throw new InvalidOperationException("Choose an MKV, MP4 or MOV source.");
            grid.EndEdit();var tags=Rows();var source=path;
            var removed=original.Where(t=>!tags.Any(x=>x.Stream==t.Stream&&string.Equals(x.Key,t.Key,StringComparison.OrdinalIgnoreCase))).ToList();
            foreach(var t in removed.Where(x=>!x.Key.StartsWith("disposition:",StringComparison.OrdinalIgnoreCase)))tags.Add(new VerifiedMkv.Tag {Stream=t.Stream,Key=t.Key,Value=""});
            var output=Fx.OutPath(source,"tagged",Path.GetExtension(source));
            StartWrite((log,cancel)=>VerifiedMkv.WriteEditorTags(source,tags,output,log,cancel));
        }
    }
}
