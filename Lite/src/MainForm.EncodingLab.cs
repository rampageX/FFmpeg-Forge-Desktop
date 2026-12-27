using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
namespace FFmpegForge
{
    public partial class MainForm
    {
        void OpenEncodingLab()
        {
            if (running) return;
            var job = SelectedJob();
            if (job == null || job.Kind != MediaKind.Video)
                job = list.Items.Cast<ListViewItem>().Select(it => (Job)it.Tag).FirstOrDefault(x => x.Kind == MediaKind.Video);
            if (job == null || !File.Exists(job.Path) || !Path.IsPathRooted(job.Path))
            { Log("Encoding Lab: add a local video first.", Theme.Accent1); return; }
            if (string.IsNullOrEmpty(Runner.FFmpeg) || string.IsNullOrEmpty(Runner.FFprobe))
            { Log("Encoding Lab requires FFmpeg and FFprobe.", Theme.Error); return; }
            if (!job.Probed) Runner.Probe(job);
            if (!job.HasVideo || job.Duration <= 0 || job.Width < 16 || job.Height < 16 || job.IsInterlaced )
            { MessageBox.Show(this, "Encoding Lab currently measures progressive sources with known duration.", "Encoding Lab", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            string reason = LabVmafV1.Validate(job);
            if (reason != null) { MessageBox.Show(this,reason,"Encoding Lab",MessageBoxButtons.OK,MessageBoxIcon.Warning); return; }
            using (var f = new EncodingLabForm(job, Math.Max(0, cbPreset.SelectedIndex)))
            { f.Icon = Icon; f.ShowDialog(this); }
        }
    }
}
