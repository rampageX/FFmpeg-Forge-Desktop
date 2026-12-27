using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.0 — Instant search (Ctrl+F): settings of the window and FFmpeg filters, by name, description or keyword
    /// (crf, preset, loudnorm, deband…). Enter or double-click goes to the setting / opens the filter.
    public class SearchBox : Form
    {
        public class Hit { public string Title, Detail, Kind; public Control Target; public string Filter; }
        readonly TextBox tb;
        readonly ListView lv;
        readonly List<Hit> all;
        public Hit Chosen;

        public SearchBox(List<Hit> hits)
        {
            all = hits;
            Text = AppInfo.Name + " — Search (Ctrl+F)";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ClientSize = new Size(Theme.S(640), Theme.S(440));
            KeyPreview = true;
            tb = new TextBox { Dock = DockStyle.Top, Font = new Font("Segoe UI", 12f), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
            var hint = new Label { Dock = DockStyle.Top, Height = Theme.S(24), ForeColor = Theme.Muted, Text = "  Type a setting, an FFmpeg filter or an option (crf, preset, deband, loudnorm, denoise, hdr…). Enter = go to it.", TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 8.5f) };
            lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, MultiSelect = false };
            lv.Columns.Add("", Theme.S(70)); lv.Columns.Add("", Theme.S(210)); lv.Columns.Add("", Theme.S(340));
            Controls.Add(lv); Controls.Add(hint); Controls.Add(tb);
            tb.TextChanged += (s, e) => Fill();
            tb.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && lv.Items.Count > 0) { lv.Focus(); lv.Items[0].Selected = true; e.Handled = true; }
                if (e.KeyCode == Keys.Enter && lv.Items.Count > 0) { Choose(lv.SelectedItems.Count > 0 ? lv.SelectedItems[0] : lv.Items[0]); e.Handled = e.SuppressKeyPress = true; }
            };
            lv.DoubleClick += (s, e) => { if (lv.SelectedItems.Count == 1) Choose(lv.SelectedItems[0]); };
            lv.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && lv.SelectedItems.Count == 1) { Choose(lv.SelectedItems[0]); e.Handled = true; } };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            Shown += (s, e) => tb.Focus();
            Fill();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); }

        void Choose(ListViewItem it) { Chosen = (Hit)it.Tag; DialogResult = DialogResult.OK; Close(); }

        void Fill()
        {
            string q = tb.Text.Trim().ToLowerInvariant();
            lv.BeginUpdate();
            lv.Items.Clear();
            IEnumerable<Hit> res;
            if (q.Length == 0) res = all.Where(h => h.Kind == "Setting").Take(60);
            else
            {
                var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                res = all.Select(h => new { h, score = Score(h, q, words) }).Where(x => x.score > 0).OrderByDescending(x => x.score).ThenBy(x => x.h.Title.Length).Select(x => x.h).Take(120);
            }
            foreach (var h in res)
            {
                var it = new ListViewItem(new[] { h.Kind, h.Title, h.Detail ?? "" }) { Tag = h, ForeColor = h.Kind == "Setting" ? Theme.Text : Theme.Muted };
                lv.Items.Add(it);
            }
            lv.EndUpdate();
        }

        static int Score(Hit h, string q, string[] words)
        {
            string t = h.Title.ToLowerInvariant(), d = (h.Detail ?? "").ToLowerInvariant();
            int s = 0;
            if (t == q) s += 100;
            if (t.StartsWith(q)) s += 50;
            if (t.Contains(q)) s += 30;
            if (d.Contains(q)) s += 10;
            foreach (var w in words) { if (t.Contains(w)) s += 5; else if (d.Contains(w)) s += 2; else return 0; }
            if (h.Kind == "Setting") s += 3;
            return s;
        }
    }
}
