using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// 4.1 — Audio channel routing matrix: every output channel = a mix of source channels with a gain (FFmpeg "pan").
    public class RoutingForm : Form
    {
        static readonly string[] Layouts = { "mono", "stereo", "5.1", "7.1" };
        static readonly string[][] OutNames = { new[] { "M" }, new[] { "FL", "FR" }, new[] { "FL", "FR", "FC", "LFE", "BL", "BR" }, new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR" } };
        readonly ComboBox cbOut;
        readonly NumericUpDown nuIn;
        readonly TableLayoutPanel grid;
        NumericUpDown[,] cells = new NumericUpDown[0, 0];
        public string Expr;

        public RoutingForm(int sourceChannels)
        {
            Text = "FFmpeg Forge Lite" + " — Audio channel routing";
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var root = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(Theme.S(14)), BackColor = Theme.Bg };
            root.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(Theme.S(620), 0), ForeColor = Theme.Muted, Text = "Each row is an output channel; each column a channel of the source. Enter the gain of each source channel in the output (1 = full level, 0.5 = −6 dB, 0 = not used). Applied to every file of the conversion." });
            var top = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Theme.S(10), 0, Theme.S(6)) };
            top.Controls.Add(new Label { Text = "Source channels", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, Theme.S(6), Theme.S(6), 0) });
            nuIn = new DarkNumeric { Minimum = 1, Maximum = 16, Value = Math.Max(1, Math.Min(16, sourceChannels > 0 ? sourceChannels : 2)), Width = Theme.S(56), BackColor = Theme.Card, ForeColor = Theme.Text };
            top.Controls.Add(nuIn);
            top.Controls.Add(new Label { Text = "      Output", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(Theme.S(10), Theme.S(6), Theme.S(6), 0) });
            cbOut = new DarkCombo { DropDownStyle = ComboBoxStyle.DropDownList, Width = Theme.S(100) };
            cbOut.Items.AddRange(new object[] { "Mono", "Stereo", "5.1", "7.1" });
            cbOut.SelectedIndex = 1;
            top.Controls.Add(cbOut);
            var bSwap = new FlatBtn("Identity") { Width = Theme.S(90), Height = Theme.S(28), Margin = new Padding(Theme.S(14), 0, 0, 0) };
            top.Controls.Add(bSwap);
            root.Controls.Add(top);
            grid = new TableLayoutPanel { AutoSize = true, BackColor = Theme.Panel, Padding = new Padding(Theme.S(8)) };
            root.Controls.Add(grid);
            var btns = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, Theme.S(12), 0, 0) };
            var ok = new FlatBtn("Add as audio filter") { Primary = true, Width = Theme.S(170), Height = Theme.S(34) };
            var cancel = new FlatBtn("Cancel") { Width = Theme.S(100), Height = Theme.S(34), Margin = new Padding(Theme.S(8), 0, 0, 0) };
            ok.Click += (s, e) => { Expr = Build(); DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => Close();
            btns.Controls.Add(ok); btns.Controls.Add(cancel);
            root.Controls.Add(btns);
            Controls.Add(root);
            root.AutoScroll = true;
            root.MaximumSize = new Size(Math.Max(Theme.S(480), Screen.FromControl(this).WorkingArea.Width - Theme.S(80)), Math.Max(Theme.S(300), Screen.FromControl(this).WorkingArea.Height - Theme.S(120)));
            nuIn.ValueChanged += (s, e) => MakeGrid(true);
            cbOut.SelectedIndexChanged += (s, e) => MakeGrid(true);
            bSwap.Click += (s, e) => MakeGrid(true);
            MakeGrid(true);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this); }

        static string InName(int n, int i)
        {
            if (n == 2) return new[] { "L", "R" }[i];
            if (n == 6) return new[] { "FL", "FR", "FC", "LFE", "BL", "BR" }[i];
            if (n == 8) return new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR" }[i];
            return "in " + (i + 1);
        }

        void MakeGrid(bool identity)
        {
            int ins = (int)nuIn.Value, outs = OutNames[cbOut.SelectedIndex].Length;
            grid.SuspendLayout();
            while (grid.Controls.Count > 0) grid.Controls[0].Dispose();
            grid.ColumnCount = ins + 1; grid.RowCount = outs + 1;
            grid.ColumnStyles.Clear(); grid.RowStyles.Clear();
            grid.Controls.Add(new Label { Text = "out \\ in", AutoSize = true, ForeColor = Theme.Muted }, 0, 0);
            for (int i = 0; i < ins; i++) grid.Controls.Add(new Label { Text = InName(ins, i), AutoSize = true, ForeColor = Theme.Gold, Margin = new Padding(Theme.S(6), Theme.S(4), 0, Theme.S(2)) }, i + 1, 0);
            cells = new NumericUpDown[outs, ins];
            for (int o = 0; o < outs; o++)
            {
                grid.Controls.Add(new Label { Text = OutNames[cbOut.SelectedIndex][o], AutoSize = true, ForeColor = Theme.Gold, Margin = new Padding(0, Theme.S(6), Theme.S(8), 0) }, 0, o + 1);
                for (int i = 0; i < ins; i++)
                {
                    decimal v = 0;
                    if (identity)
                    {
                        v = outs == 1 ? (decimal)Math.Round(1.0 / ins, 2) : (o == i ? 1 : 0);
                        // 5.1 / 7.1 → stereo: standard downmix (centre and surrounds at −3 dB, LFE left out)
                        if (outs == 2 && (ins == 6 || ins == 8))
                        {
                            bool left = o == 0;
                            if (i == 2) v = 0.71M;
                            else if (i == 4 || i == 6) v = left ? 0.71M : 0;
                            else if (i == 5 || i == 7) v = left ? 0 : 0.71M;
                        }
                    }
                    var n = new DarkNumeric { Minimum = 0, Maximum = 4, DecimalPlaces = 2, Increment = 0.1M, Value = v, Width = Theme.S(56), BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(Theme.S(4), Theme.S(2), 0, Theme.S(2)) };
                    cells[o, i] = n;
                    grid.Controls.Add(n, i + 1, o + 1);
                }
            }
            grid.ResumeLayout();
        }

        string Build()
        {
            int outs = cells.GetLength(0), ins = cells.GetLength(1);
            var parts = new List<string>();
            for (int o = 0; o < outs; o++)
            {
                var terms = new List<string>();
                for (int i = 0; i < ins; i++)
                {
                    double g = (double)cells[o, i].Value;
                    if (g > 0) terms.Add((Math.Abs(g - 1) < 1e-9 ? "" : g.ToString("0.###", CultureInfo.InvariantCulture) + "*") + "c" + i);
                }
                parts.Add("c" + o + "=" + (terms.Count == 0 ? "0*c0" : string.Join("+", terms.ToArray())));
            }
            return "pan=" + Layouts[cbOut.SelectedIndex] + "|" + string.Join("|", parts.ToArray());
        }
    }
}
