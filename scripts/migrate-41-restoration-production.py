"""Wire the validated traditional repair core into the ordinary conversion builder."""
from pathlib import Path
def edit(p,pairs):
    p=Path(p);s=p.read_text(encoding="utf-8-sig")
    for a,b in pairs:
        if s.count(a)!=1:raise ValueError("Unexpected anchor: "+a[:100])
        s=s.replace(a,b,1)
    p.write_bytes(s.encode("utf-8-sig"))
Path("src/RestorationProduction.cs").write_bytes(r'''using System;
using System.Linq;
namespace FFmpegForge
{
    public static class RestorationProduction
    {
        public static bool Active(ConvSettings s){return s.Restore!=null&&s.Restore.Enabled;}
        public static string Check(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            var r=s.Restore;
            if(s.Format==null||s.Format.Kind!=MediaKind.Video||j.Kind!=MediaKind.Video||!j.Probed||!j.HasVideo)
                return "Restoration requires a probed video source and video output.";
            string codec=s.VCodec=="auto"?s.Format.VCodec:s.VCodec;
            if(s.Format.Dynamic||(s.Format.Ext!="mkv"&&s.Format.Ext!="mp4")||
                !new[]{"h264","h265","av1","nvh264","nvh265","nvav1","ffv1"}.Contains(codec)||
                (s.Format.Ext=="mp4"&&codec=="ffv1"))
                return "Restoration currently supports H.264/HEVC/AV1 or FFV1 MKV, and H.264/HEVC/AV1 MP4. No stream copy.";
            if(j.IsHdr||j.Is10Bit||j.PixFmt!="yuv420p"||(j.ColorPrimaries??"").StartsWith("bt2020")||s.SdrHdr>0)
                return "Restoration production is limited to SDR 8-bit yuv420p.";
            if(s.RtxActive||s.ScaleActive||s.DnEnabled||s.CaiEnabled||(s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||
                AudioTracks.Active(s)||s.SeqExport!=0||s.Deint!=0||s.Rotate!=0||!string.IsNullOrWhiteSpace(s.FilterComplex)||
                !string.IsNullOrWhiteSpace(s.CustomArgs)||s.ExtraInputs.Count>0)
                return "Restoration cannot yet be combined with separate AI/Scale/deinterlace stages, audio track editing, rotation, image sequences, extra inputs or custom arguments/graphs.";
            if(s.Filters.Any(f=>f.Enabled&&f.Kind=='V'&&!string.IsNullOrWhiteSpace(f.Expr)))
                return "Disable custom video filters while using Restoration production.";
            if(r.Strength<0||r.Strength>2||r.Grain<0||r.Grain>3)
                return "Invalid Restoration settings.";
            if(r.Stabilize||r.Repair||r.Dust||r.ChromaAb||r.Color)
                return "Stabilisation, temporal spot repair, chromatic aberration and automatic colour repair are preview-only for now.";
            if(j.IsInterlaced&&!r.AutoDeint)
                return "Enable Restoration automatic deinterlacing for interlaced sources.";
            return null;
        }
        public static string BeforeScale(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            string d=j.IsInterlaced&&s.Restore.AutoDeint?"bwdif=mode=send_frame:parity=auto:deint=all":null;
            string p=Restoration.PreChain(j,s,null);
            return string.Join(",",new[]{d,p}.Where(x=>!string.IsNullOrEmpty(x)).ToArray());
        }
        public static string AfterScale(ConvSettings s){return Active(s)?Restoration.PostChain(s):null;}
    }
}
'''.encode("utf-8-sig"))
edit("src/Engine.cs",[
("public RestoreSettings Restore; // staged core; not active in production graph yet","public RestoreSettings Restore; // explicit opt-in, snapshotted from the studio"),
("            expected = 0; error = null;\n            var pre = new List<string>();","            expected = 0; error = RestorationProduction.Check(job,s);\n            if(error!=null)return null;\n            var pre = new List<string>();"),
('vf = Join(rtxChain, rotChain, userV, dnChain, scaleChain, ScaleFilter(s, even) ?? (even ? "scale=trunc(iw/2)*2:trunc(ih/2)*2" : null), rule != null ? rule[0] : null,','vf = Join(rtxChain, rotChain, userV, dnChain, RestorationProduction.BeforeScale(job,s), scaleChain, ScaleFilter(s, even) ?? (even ? "scale=trunc(iw/2)*2:trunc(ih/2)*2" : null), RestorationProduction.AfterScale(s), rule != null ? rule[0] : null,')
])
edit("src/MainForm.cs",[
('m.Items.Add("Restoration Studio (preview)…", null, (s, e) =>','m.Items.Add("Restoration Studio…", null, (s, e) =>'),
('            m.Items.Add("Color Studio (preview / LUT export)…",','            var repairToggle = new ToolStripMenuItem("Restoration enabled for conversion") { Checked=liteRestore.Enabled, CheckOnClick=true, Enabled=!running };\n            repairToggle.CheckedChanged += (s,e) => { if(!running) { liteRestore.Enabled=repairToggle.Checked; Log("Restoration: "+(liteRestore.Enabled?liteRestore.Summary():"disabled"),Theme.Accent1); } };\n            m.Items.Add(repairToggle);\n            m.Items.Add("Color Studio (preview / LUT export)…",'),
('                        if (preview.ShowDialog(this) == DialogResult.OK) liteRestore = preview.Result.Clone();','                        if (preview.ShowDialog(this) == DialogResult.OK) { liteRestore = preview.Result.Clone(); Log("Restoration enabled: "+liteRestore.Summary(),Theme.Accent1); }'),
('                    if (f.ShowDialog(this) == DialogResult.OK) liteRestore = f.Result.Clone();','                    if (f.ShowDialog(this) == DialogResult.OK) { liteRestore = f.Result.Clone(); Log("Restoration enabled: "+liteRestore.Summary(),Theme.Accent1); }'),
('            var s = new ConvSettings();\n            s.Format = CurrentFormat;','            var s = new ConvSettings();\n            s.Restore=liteRestore.Clone();\n            s.Format = CurrentFormat;'),
('            plan = null;\n            string why;','            plan = null;\n            err=RestorationProduction.Check(job,s);\n            if(err!=null){args=null;expected=0;return false;}\n            string why;'),
('            var s = Snapshot();\n            if (s.Format == null) return;','            var s = Snapshot();\n            if (s.Format == null) return;\n            if(RestorationProduction.Active(s)) Log("Restoration enabled for this queue: "+s.Restore.Summary(),Theme.Accent1);')
])
edit("src/RestorationStudioForm.cs",[
('new FlatBtn("Keep preview settings")','new FlatBtn("Apply to conversion")'),
('n.Add("Preview only. Stabilisation is not shown; production two-pass stabilization is not integrated yet.");','n.Add("Conversion: SDR 8-bit; VHS, deblock, deflicker, denoise, moire, deband, grain and same-rate bwdif. Other treatments remain preview-only and block conversion rather than being silently skipped.");')
])
print("Stage 15: explicit Restoration opt-in, ordinary conversion path and fail-closed dispatch.")
