"""Integrate the validated Color Studio grade into ordinary Rec.709 conversions."""
from pathlib import Path
def edit(p,pairs):
    p=Path(p);s=p.read_text(encoding="utf-8-sig")
    for a,b in pairs:
        if s.count(a)!=1:raise ValueError("Unexpected anchor: "+a[:100])
        s=s.replace(a,b,1)
    p.write_bytes(s.encode("utf-8-sig"))
Path("src/ColorProduction.cs").write_bytes(r'''using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
namespace FFmpegForge
{
    public static class ColorProduction
    {
        public static bool Active(ConvSettings s){return s.Grade!=null&&s.Grade.Enabled&&!s.Grade.IsNeutral;}
        static bool Between(double v,double lo,double hi){return v>=lo&&v<=hi;}
        static bool Curve(string text)
        {
            if(string.IsNullOrWhiteSpace(text))return true;
            var pts=text.Trim().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(pts.Length<2||pts.Length>64)return false;
            double last=-1;
            foreach(string pt in pts){
                var m=Regex.Match(pt,@"^(\d+(?:\.\d+)?)/(\d+(?:\.\d+)?)$");
                double x,y;
                if(!m.Success||!double.TryParse(m.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out x)||
                    !double.TryParse(m.Groups[2].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out y)||
                    !Between(x,0,1)||!Between(y,0,1)||x<=last)return false;
                last=x;
            }
            return true;
        }
        static string LutCheck(string p)
        {
            if(string.IsNullOrEmpty(p))return null;
            if(!File.Exists(p)||!Path.IsPathRooted(p))return "Grade LUT not found: "+p;
            if(!new[]{".cube",".3dl"}.Contains(Path.GetExtension(p).ToLowerInvariant()))return "Production LUT format must be .cube or .3dl.";
            // The inherited filter quoting is safe for drive colons and quoted spaces, but
            // not all graph delimiters or literal apostrophes. Reject rather than silently skip.
            if(p.IndexOfAny(new[]{'\'','"',';',',','[',']','\r','\n','\0'})>=0)return "Move the LUT to a path without FFmpeg graph delimiters or quotes.";
            return null;
        }
        public static string Check(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            var g=s.Grade;
            if(s.Format==null||s.Format.Kind!=MediaKind.Video||j.Kind!=MediaKind.Video||!j.Probed||!j.HasVideo)
                return "Color Studio requires a probed video source and video output.";
            string codec=s.VCodec=="auto"?s.Format.VCodec:s.VCodec;
            if(s.Format.Dynamic||(s.Format.Ext!="mkv"&&s.Format.Ext!="mp4")||
                !new[]{"h264","h265","av1","nvh264","nvh265","nvav1","ffv1"}.Contains(codec)||
                (s.Format.Ext=="mp4"&&codec=="ffv1"))
                return "Color Studio requires H.264/HEVC/AV1 MKV or MP4, or FFV1 MKV; no stream copy.";
            if(j.IsHdr||j.Is10Bit||j.PixFmt!="yuv420p"||j.ColorSpace!="bt709"||j.ColorTransfer!="bt709"||
                j.ColorPrimaries!="bt709"||(j.ColorRange!="tv"&&j.ColorRange!="mpeg")||s.SdrHdr>0)
                return "Grade production currently requires explicitly tagged limited-range Rec.709 8-bit video.";
            if(j.IsInterlaced&&!(RestorationProduction.Active(s)&&s.Restore.AutoDeint))
                return "Deinterlace interlaced sources via the supported Restoration route first.";
            if(s.RtxActive||s.ScaleActive||s.DnEnabled||s.CaiEnabled||(s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||
                AudioTracks.Active(s)||s.SeqExport!=0||s.Deint!=0||s.Rotate!=0||!string.IsNullOrWhiteSpace(s.FilterComplex)||
                !string.IsNullOrWhiteSpace(s.CustomArgs)||s.ExtraInputs.Count>0||
                s.Filters.Any(f=>f.Enabled&&f.Kind=='V'&&!string.IsNullOrWhiteSpace(f.Expr)))
                return "Color Studio cannot yet be combined with separate AI/Scale/deinterlace stages, audio track editing, rotation, image sequences or custom video graphs/arguments.";
            if(g.CmIn!="auto"||g.CmOut!="auto"||g.Aces!=0||g.OcioOn)
                return "Colour-space conversion, ACES and OCIO are preview/LUT-export only in this production slice.";
            if(!Between(g.Saturation,0,2)||!Between(g.Contrast,0.5,1.5)||!Between(g.Temperature,-1,1)||
                g.Wheels.Any(w=>w.Any(x=>!Between(x,-1,1)))||
                g.Hsl.Any(h=>!Between(h[0],-60,60)||!Between(h[1],-1,1)||!Between(h[2],-1,1))||
                !new[]{g.CurveM,g.CurveR,g.CurveG,g.CurveB}.All(Curve))
                return "Invalid grade parameter or curve.";
            return LutCheck(g.Lut)??LutCheck(g.MatchLut);
        }
        public static string Chain(Job j,ConvSettings s,out string error)
        {
            error=Check(j,s);if(error!=null||!Active(s))return null;
            var chain=ColorGrade.Chain(s.Grade,j,null,out error);
            if(error!=null)return null;
            if(string.IsNullOrEmpty(chain)){error="Enabled non-neutral grade produced no filter chain.";return null;}
            // Restore 4:2:0 8-bit for the established encoder route (including FFV1).
            return chain+",format=yuv420p,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
        }
    }
}
'''.encode("utf-8-sig"))
edit("src/Engine.cs",[
("public RestoreSettings Restore; // explicit opt-in, snapshotted from the studio","public RestoreSettings Restore; // explicit opt-in, snapshotted from the studio\n        public GradeSettings Grade;"),
("            if(error!=null)return null;\n            var pre = new List<string>();","            if(error!=null)return null;\n            string grade=ColorProduction.Chain(job,s,out error);\n            if(error!=null)return null;\n            var pre = new List<string>();"),
("RestorationProduction.AfterScale(s), rule != null ? rule[0] : null,","grade, RestorationProduction.AfterScale(s), rule != null ? rule[0] : null,"),
("                        post.Add(va);\n                    }\n                    needVideoMap = true;","                        post.Add(va);\n                        if(!string.IsNullOrEmpty(grade))post.Add(\"-color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv\");\n                    }\n                    needVideoMap = true;")
])
edit("src/MainForm.cs",[
('m.Items.Add("Color Studio (preview / LUT export)…", null, (s, e) => OpenLiteColorStudio());','''m.Items.Add("Color Studio…", null, (s, e) => OpenLiteColorStudio());
            var gradeToggle = new ToolStripMenuItem("Color Studio enabled for conversion") {Checked=liteGradeEnabled,CheckOnClick=true,Enabled=!running};
            gradeToggle.CheckedChanged += (s,e) => {if(!running){liteGradeEnabled=gradeToggle.Checked;Log("Color Studio: "+(liteGradeEnabled?"grade "+liteGrades[liteGradeCurrent].Name:"disabled"),Theme.Accent1);}};
            m.Items.Add(gradeToggle);'''),
('        int liteGradeCurrent;','        int liteGradeCurrent;\n        bool liteGradeEnabled;'),
('if (f.ShowDialog(this) == DialogResult.OK) { liteGrades = f.Versions; liteGradeCurrent = f.Current; }','if (f.ShowDialog(this) == DialogResult.OK) { liteGrades = f.Versions; liteGradeCurrent = f.Current; liteGradeEnabled=f.ApplyToConversion; Log("Color Studio grade "+liteGrades[liteGradeCurrent].Name+(liteGradeEnabled?" enabled for conversion":" kept for preview only"),Theme.Accent1); }'),
('            err=RestorationProduction.Check(job,s);\n            if(err!=null){args=null;expected=0;return false;}','            err=RestorationProduction.Check(job,s)??ColorProduction.Check(job,s);\n            if(err!=null){args=null;expected=0;return false;}'),
('            s.Restore=liteRestore.Clone();','            s.Restore=liteRestore.Clone();\n            s.Grade=liteGrades[liteGradeCurrent].Clone();s.Grade.Enabled=liteGradeEnabled;'),
('            if(RestorationProduction.Active(s)) Log("Restoration enabled for this queue: "+s.Restore.Summary(),Theme.Accent1);','            if(RestorationProduction.Active(s)) Log("Restoration enabled for this queue: "+s.Restore.Summary(),Theme.Accent1);\n            if(ColorProduction.Active(s)) Log("Color Studio grade "+s.Grade.Name+" enabled for this queue.",Theme.Accent1);')
])
edit("src/ColorStudioForm.cs",[
('        public int Current;','        public int Current;\n        public bool ApplyToConversion;'),
('var bOk = new FlatBtn("Keep grade")','var bOk = new FlatBtn("Apply to conversion")'),
('bOk.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };','''bOk.Click += (s, e) => {
                var answer=MessageBox.Show(this,"Apply grade "+G.Name+" to the conversion queue?\\nProduction: tagged Rec.709 SDR 8-bit, wheels, curves, HSL and compatible LUTs. ACES/OCIO and colour-space conversion remain preview-only.\\nYes = enable; No = keep for preview only.","Color Studio",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Information);
                if(answer==DialogResult.Cancel)return;
                ApplyToConversion=answer==DialogResult.Yes;DialogResult=DialogResult.OK;Close();
            };''')
])
print("Stage 16: Rec.709 grade production with explicit apply, preview-only choice, route guards, and preserved encoder tags.")
