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
    public static class InputBox
    {
        public static string Show(string prompt, string def)
        {
            using (var f = new Form { Text = "FFmpeg Forge Lite", ClientSize = new Size(Theme.S(420), Theme.S(130)), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, BackColor = Theme.Bg, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9.5f) })
            {
                var l = new Label { Text = prompt, Left = Theme.S(12), Top = Theme.S(12), Width = Theme.S(396), Height = Theme.S(36) };
                var t = new TextBox { Text = def, Left = Theme.S(12), Top = Theme.S(52), Width = Theme.S(396), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = Theme.S(228), Top = Theme.S(90), Width = Theme.S(86), FlatStyle = FlatStyle.Flat };
                var no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = Theme.S(322), Top = Theme.S(90), Width = Theme.S(86), FlatStyle = FlatStyle.Flat };
                f.Controls.AddRange(new Control[] { l, t, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
                return f.ShowDialog() == DialogResult.OK ? t.Text.Trim() : null;
            }
        }
    }
}
