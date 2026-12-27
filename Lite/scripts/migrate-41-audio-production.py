"""Wire conventional Audio Lab treatment into the ordinary conversion path."""
from pathlib import Path
def edit(p,pairs):
    p=Path(p);s=p.read_text(encoding="utf-8-sig")
    for a,b in pairs:
        if s.count(a)!=1:raise ValueError("Unexpected anchor: "+a[:120])
        s=s.replace(a,b,1)
    p.write_bytes(s.encode("utf-8-sig"))
Path("src/AudioLabProduction.cs").write_bytes(r'''using System;
using System.Linq;
namespace FFmpegForge
{
    public static class AudioLabProduction
    {
        public static bool Active(ConvSettings s){return s.AudioLab!=null&&s.AudioLab.Enabled;}
        public static string Check(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            var a=s.AudioLab;
            if(s.Format==null||s.Format.Dynamic||(s.Format.Kind!=MediaKind.Audio&&s.Format.Kind!=MediaKind.Video)||
                !j.Probed||!j.HasAudio||j.AudioStreams!=1||j.AudioChannels<1||j.AudioChannels>2||j.AudioRate!=48000||j.IsDsdAudio)
                return "Audio Lab production requires a single 48 kHz mono/stereo non-DSD audio track.";
            string codec=s.ACodec=="auto"||(s.Format.Kind==MediaKind.Audio&&s.ACodec=="none")?s.Format.ACodec:s.ACodec;
            if(!new[]{"aac","flac","pcm16","pcm24"}.Contains(codec)||
                !new[]{"mkv","mp4","wav","flac","m4a"}.Contains(s.Format.Ext)||
                (s.Format.Ext=="mp4"&&codec!="aac")||
                (s.Format.Ext=="wav"&&codec!="pcm16"&&codec!="pcm24")||
                (s.Format.Ext=="flac"&&codec!="flac")||(s.Format.Ext=="m4a"&&codec!="aac"))
                return "Audio Lab production supports AAC, FLAC or PCM16/24 in compatible MKV/MP4/WAV/FLAC/M4A outputs; no audio stream copy.";
            if(s.Format.Kind==MediaKind.Video&&(j.Kind!=MediaKind.Video||!j.HasVideo||
                !new[]{"h264","h265","av1","nvh264","nvh265","nvav1","ffv1"}.Contains(s.VCodec=="auto"?s.Format.VCodec:s.VCodec)))
                return "Audio Lab video conversion requires ordinary H.264/HEVC/AV1 or FFV1 encoding.";
            if(s.SampleRate!=0&&s.SampleRate!=48000||!string.IsNullOrEmpty(s.ChLayout)||
                s.RtxActive||s.ScaleActive||s.DnEnabled||s.CaiEnabled||(s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||
                AudioTracks.Active(s)||s.SeqExport!=0||s.Deint!=0||s.SdrHdr>0||
                !string.IsNullOrWhiteSpace(s.FilterComplex)||!string.IsNullOrWhiteSpace(s.CustomArgs)||s.ExtraInputs.Count>0||
                !string.IsNullOrEmpty(s.UserAudioChain()))
                return "Audio Lab requires original channel layout and 48 kHz; separate processing stages, track edits, custom audio filters/graphs and arguments are not enabled.";
            if(a.Strength<0||a.Strength>2||a.Denoise<0||a.Denoise>1||a.Mbc<0||a.Mbc>3||a.Eq==null||a.Eq.Count>12)
                return "Invalid Audio Lab parameters.";
            try{foreach(var b in a.Eq){if(b==null)return "Invalid EQ band.";b.Filter();}}catch(ArgumentException e){return e.Message;}
            return null;
        }
        public static string Before(ConvSettings s)
        {
            if(!Active(s))return null;
            string error;var chain=AudioLab.PreChain(s.AudioLab,out error);
            if(error!=null)throw new InvalidOperationException(error);
            return chain;
        }
        public static string After(ConvSettings s)
        {
            if(!Active(s))return null;
            var chain=AudioLab.PostChain(s.AudioLab);
            return chain==null?null:chain.Replace("alimiter=limit=0.95:level=disabled","alimiter=limit=0.95:level=disabled:latency=1");
        }
    }
}
'''.encode("utf-8-sig"))
edit("src/Engine.cs",[
("        public GradeSettings Grade;","        public GradeSettings Grade;\n        public AudioLabSettings AudioLab;"),
("        public int AudioChannels;            // first audio stream","        public int AudioChannels;            // first audio stream\n        public int AudioRate;                // first audio stream sample rate"),
("avg_frame_rate,channels,channel_layout:stream_disposition","avg_frame_rate,channels,channel_layout,sample_rate:stream_disposition"),
("int cchan = 0; string clay","int cchan = 0, crate = 0; string clay"),
("job.AudioStreams = 0; job.SubtitleStreams","job.AudioStreams = 0; job.AudioRate = 0; job.SubtitleStreams"),
("if (!job.HasAudio) { job.AudioChannels = cchan;","if (job.AudioStreams==0) { job.AudioRate=crate; job.AudioChannels = cchan;"),
("cchan = 0; clay = null;","cchan = 0; crate = 0; clay = null;"),
('case "channels": int.TryParse(v, out cchan); break;','case "channels": int.TryParse(v, out cchan); break;\n                        case "sample_rate": int.TryParse(v,out crate); break;'),
("expected = 0; error = RestorationProduction.Check(job,s);","expected = 0; error = RestorationProduction.Check(job,s)??AudioLabProduction.Check(job,s);"),
("                        af = AudioChain(s, userA);","                        af = AudioChain(s, userA, akey);"),
("                    af = AudioChain(s, userA);","                    af = AudioChain(s, userA, akeyA);"),
("public static string AudioChain(ConvSettings s, string userA)","public static string AudioChain(ConvSettings s, string userA, string codec = null)"),
('            string lay = ChannelLayouts.Upmix(s.ChLayout,','            string labPre=AudioLabProduction.Before(s);if(!string.IsNullOrEmpty(labPre))af.Add(labPre);\n            string lay = ChannelLayouts.Upmix(s.ChLayout,'),
('            if (s.Normalize) af.Add("loudnorm=I=-16:TP=-1.5:LRA=11");','''            string labPost=AudioLabProduction.After(s);if(!string.IsNullOrEmpty(labPost))af.Add(labPost);
            if (s.Normalize) af.Add("loudnorm=I=-16:TP=-1.5:LRA=11");
            if(AudioLabProduction.Active(s)){
                af.Add("aresample=48000");
                if(codec=="flac")af.Add("asetnsamples=n=4096:p=0");
            }''')
])
edit("src/MainForm.cs",[
('m.Items.Add("Audio Lab (analysis / WAV export)…", null, (s, e) =>','m.Items.Add("Audio Lab…", null, (s, e) =>'),
('                using (var f = new AudioLabForm(j, new List<EqBand>())) f.ShowDialog(this);','''                using (var f = new AudioLabForm(j, liteAudio.Clone()))
                    if(f.ShowDialog(this)==DialogResult.OK){liteAudio=f.Result.Clone();Log("Audio Lab enabled: "+liteAudio.Summary(),Theme.Accent1);}
            '''),
('            m.Items.Add("Subtitle tools…", null, (s, e) =>','''            var audioToggle=new ToolStripMenuItem("Audio Lab enabled for conversion"){Checked=liteAudio.Enabled,CheckOnClick=true,Enabled=!running};
            audioToggle.CheckedChanged+=(s,e)=>{if(!running){liteAudio.Enabled=audioToggle.Checked;Log("Audio Lab: "+(liteAudio.Enabled?liteAudio.Summary():"disabled"),Theme.Accent1);}};
            m.Items.Add(audioToggle);
            m.Items.Add("Subtitle tools…", null, (s, e) =>'''),
('        RestoreSettings liteRestore = new RestoreSettings();','        RestoreSettings liteRestore = new RestoreSettings();\n        AudioLabSettings liteAudio=new AudioLabSettings{EqOn=true};'),
('err=RestorationProduction.Check(job,s)??ColorProduction.Check(job,s);','err=RestorationProduction.Check(job,s)??ColorProduction.Check(job,s)??AudioLabProduction.Check(job,s);'),
('            s.Restore=liteRestore.Clone();','            s.Restore=liteRestore.Clone();\n            s.AudioLab=liteAudio.Clone();'),
('            if(ColorProduction.Active(s)) Log("Color Studio grade "+s.Grade.Name+" enabled for this queue.",Theme.Accent1);','            if(ColorProduction.Active(s)) Log("Color Studio grade "+s.Grade.Name+" enabled for this queue.",Theme.Accent1);\n            if(AudioLabProduction.Active(s))Log("Audio Lab enabled for this queue: "+s.AudioLab.Summary(),Theme.Accent1);')
])
edit("src/AudioLabForm.cs",[
('readonly AudioLabSettings treatment = new AudioLabSettings { Enabled = true, EqOn = true };','readonly AudioLabSettings treatment;\n        readonly FlatBtn applyButton;'),
('        public AudioLabForm(Job job, List<EqBand> bands)\n        {\n            this.job = job;\n            Bands = bands.Select(b => b.Clone()).ToList();','''        public AudioLabForm(Job job, List<EqBand> bands):this(job,new AudioLabSettings{Enabled=true,EqOn=true,Eq=bands}){}
        public AudioLabForm(Job job, AudioLabSettings settings)
        {
            this.job=job;
            treatment=settings.Clone();treatment.Enabled=true;
            Bands=treatment.Eq.Select(b=>b.Clone()).ToList();'''),
('Action<string, Action<bool>> check = (name, apply) =>','Action<string, bool, Action<bool>> check = (name, initial, apply) =>'),
('var c = new CheckBox { Text = name, AutoSize = true,','var c = new CheckBox { Text = name, Checked=initial, AutoSize = true,'),
('check("Spectral denoise (afftdn)", v =>','check("Spectral denoise (afftdn)",treatment.Denoise==1, v =>'),
('check("Declip", v =>','check("Declip",treatment.Declip, v =>'),
('check("Declick / crackle", v =>','check("Declick / crackle",treatment.Declick, v =>'),
('check("Vinyl restoration", v =>','check("Vinyl restoration",treatment.Vinyl, v =>'),
('            choose("Restoration strength", new[] { "Light", "Balanced", "Strong" }, 1,','            check("Enable parametric EQ",treatment.EqOn,v=>treatment.EqOn=v);\n            choose("Restoration strength", new[] { "Light", "Balanced", "Strong" }, treatment.Strength,'),
('new[] { "Off", "Gentle", "Broadcast", "Loud" }, 0,','new[] { "Off", "Gentle", "Broadcast", "Loud" }, treatment.Mbc,'),
('            foot.Controls.Add(status); foot.Controls.Add(bCancel); foot.Controls.Add(gap); foot.Controls.Add(bOk);','''            applyButton=new FlatBtn("Apply to conversion"){Dock=DockStyle.Right,Width=Theme.S(178),Primary=true};
            applyButton.Click+=(s,e)=>{
                if(exporting)return;
                if(MessageBox.Show(this,"Apply these treatments to the conversion queue? Production requires one 48 kHz mono/stereo track and a compatible output codec.","Audio Lab",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                DialogResult=DialogResult.OK;Close();
            };
            bOk.Primary=false;
            foot.Controls.Add(status); foot.Controls.Add(bCancel); foot.Controls.Add(gap); foot.Controls.Add(bOk);foot.Controls.Add(applyButton);'''),
('exporting = true; cancelExport = false; ok.Enabled = false;','exporting = true; cancelExport = false; ok.Enabled = false; applyButton.Enabled=false;'),
('exporting = false; ok.Enabled = true; close.Text','exporting = false; ok.Enabled = true; applyButton.Enabled=true; close.Text')
])
print("Stage 17: explicit Audio Lab queue integration, 48 kHz mono/stereo, original layout, guarded dispatch.")
