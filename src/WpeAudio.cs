using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;

namespace FFmpegForge
{
    /// Optional offline CPU dereverberation. The user explicitly chooses a
    /// local Python interpreter; no automatic install, discovery or model load.
    public static class WpeAudio
    {
        const string Script=@"# Conventional NARA-WPE, MIT: https://github.com/fgnt/nara_wpe
# No models, no framework runtime, no network or installer.
import os
os.environ[""OPENBLAS_NUM_THREADS""] = ""1""
os.environ[""OMP_NUM_THREADS""] = ""1""
os.environ[""MKL_NUM_THREADS""] = ""1""
import sys
import numpy as np
import soundfile as sf
from nara_wpe.wpe import wpe_v8
from nara_wpe.utils import stft, istft

def main():
    src, dst, strength = sys.argv[1:]
    strength = int(strength)
    if strength not in (0, 1, 2):
        raise ValueError(""Invalid WPE strength"")
    info = sf.info(src)
    if info.samplerate != 48000 or info.channels not in (1, 2) or not 48000 <= info.frames <= 1440000:
        raise ValueError(""WPE requires 1-30 seconds of native 48 kHz mono/stereo audio"")
    x, rate = sf.read(src, dtype=""float32"", always_2d=True)
    if not np.isfinite(x).all():
        raise ValueError(""Nonfinite source PCM"")
    if np.max(np.abs(x)) == 0:
        y = x.copy()
    else:
        # 1024-point STFT, 256-sample hop, 3-hop prediction delay.
        # wpe_v8 loops over frequency bins to keep the working set bounded.
        # Identical stereo channels are a rank-one observation. Run the
        # single-channel estimator once and preserve the original layout.
        dual_mono = x.shape[1] == 2 and np.array_equal(x[:, 0], x[:, 1])
        obs = x[:, :1] if dual_mono else x
        Y = stft(obs.T.astype(np.float64), size=1024, shift=256).transpose(2, 0, 1)
        Z = wpe_v8(Y, taps=(6, 10, 14)[strength], delay=3,
                   iterations=3, statistics_mode=""valid"", inplace=True)
        y = istft(Z.transpose(1, 2, 0), size=1024, shift=256).T
        if y.shape[0] < x.shape[0]:
            raise ValueError(""Inverse STFT returned fewer samples than source"")
        y = y[:x.shape[0]]
        if dual_mono:
            y = np.repeat(y, 2, axis=1)
        # A fixed wet/dry mix reduces artifacts; no normalization or clipping.
        wet = (0.4, 0.7, 1.0)[strength]
        y = ((1-wet)*x + wet*y).astype(""float32"")
    if y.shape != x.shape or not np.isfinite(y).all() or np.max(np.abs(y)) > 8:
        raise ValueError(""Invalid WPE output PCM: shape=%s, expected=%s, finite=%s, peak=%s"" % (y.shape, x.shape, np.isfinite(y).all(), np.max(np.abs(y))))
    sf.write(dst, y, rate, format=""WAV"", subtype=""FLOAT"")
    o = sf.info(dst)
    if (o.frames, o.channels, o.samplerate) != (info.frames, info.channels, info.samplerate):
        raise ValueError(""WPE changed sample count, channels or sample rate"")

if __name__ == ""__main__"":
    main()
";
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        public static string Check(Job j,AudioLabSettings s)
        {
            if(j==null||!j.Probed||!j.HasAudio||j.AudioStreams!=1||j.AudioRate!=48000||j.AudioChannels<1||j.AudioChannels>2||j.IsDsdAudio||!(j.Duration>=1&&j.Duration<=30))
                return "WPE export requires one native 48 kHz mono/stereo non-DSD audio track, 1–30 seconds.";
            if(!Path.IsPathRooted(j.Path)||!File.Exists(j.Path)||!new[]{"wav","mkv","mp4","mov","m4a","flac"}.Contains(Formats.ExtOf(j.Path)))
                return "WPE requires a local WAV, FLAC, MKV or MP4/MOV source.";
            if(s==null||s.Strength<0||s.Strength>2||s.Mbc<0||s.Mbc>3||s.Denoise<0||s.Denoise>1||s.Eq==null||s.Eq.Count>12)
                return "Invalid WPE or Audio Lab settings.";
            return null;
        }
        static long Samples(string path,int channels)
        {
            string raw=Fx.Probe("-protocol_whitelist file -f wav -select_streams a:0 -show_entries stream=sample_rate,channels,duration_ts,time_base -of default=nw=1 "+Fx.Q(path));
            long count=0;
            foreach(string line in raw.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries))
                if(line.StartsWith("duration_ts="))long.TryParse(line.Substring(12),NumberStyles.Integer,CultureInfo.InvariantCulture,out count);
            Need(raw.Contains("sample_rate=48000")&&raw.Contains("channels="+channels+"\n")||raw.Contains("sample_rate=48000")&&raw.Contains("channels="+channels+"\r\n"),"Unexpected PCM layout or rate.");
            Need(raw.Contains("time_base=1/48000")&&count>=48000&&count<=1440000,"Invalid WPE sample count.");
            return count;
        }
        public static void Export(Job j,string python,string output,AudioLabSettings settings,Func<bool> cancel,Action<double> progress)
        {
            Toolkit.CheckCancel(cancel);
            string why=Check(j,settings);Need(why==null,why);
            Need(!string.IsNullOrEmpty(python)&&Path.IsPathRooted(python)&&File.Exists(python)&&Path.GetFileName(python).Equals("python.exe",StringComparison.OrdinalIgnoreCase),"Choose a trusted local python.exe with numpy, scipy, soundfile and nara_wpe installed.");
            Need(Path.IsPathRooted(output)&&!File.Exists(output)&&!Directory.Exists(output)&&Formats.ExtOf(output)=="wav","Choose a new WAV output file.");
            string root=Path.Combine(AudioLab.TempDir,"wpe-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string decoded=Path.Combine(root,"input.wav"),wet=Path.Combine(root,"wpe.wav"),script=Path.Combine(root,"wpe.py");
            string staged=Path.Combine(Path.GetDirectoryName(output),".forge-wpe-"+Guid.NewGuid().ToString("N")+".wav");
            try{
                var src=new FileInfo(j.Path);long size=src.Length;DateTime time=src.LastWriteTimeUtc;
                string ext=Formats.ExtOf(j.Path),demux=ext=="mkv"?"matroska":ext=="wav"?"wav":ext=="flac"?"flac":"mov";
                int ec=Fx.Run("-xerror -protocol_whitelist file -f "+demux+" -i "+Fx.Q(j.Path)+" -map 0:a:0 -vn -sn -dn -t 31 -c:a pcm_f32le "+Fx.Q(decoded),j.Duration,p=>{if(progress!=null)progress(p*0.15);},null,cancel??(()=>false),out why);
                Toolkit.CheckCancel(cancel);Need(ec==0&&File.Exists(decoded),"WPE PCM decode failed: "+why);
                long frames=Samples(decoded,j.AudioChannels);
                File.WriteAllText(script,Script,new UTF8Encoding(false));
                if(progress!=null)progress(0.15);
                ec=Runner.Run(python,"-I -B "+Fx.Q(script)+" "+Fx.Q(decoded)+" "+Fx.Q(wet)+" "+settings.Strength,0,p=>{},l=>{},cancel??(()=>false),out why);
                Toolkit.CheckCancel(cancel);Need(ec==0&&File.Exists(wet),"WPE failed (requires numpy, scipy, soundfile and nara_wpe): "+why);
                Need(Samples(wet,j.AudioChannels)==frames,"WPE changed sample count.");
                if(progress!=null)progress(0.8);
                // Conventional treatments follow WPE; preserve limiter latency.
                string args=AudioLab.ExportArgs(wet,staged,settings).Replace("alimiter=limit=0.95:level=disabled","alimiter=limit=0.95:level=disabled:latency=1");
                ec=Fx.Run(args,j.Duration,p=>{if(progress!=null)progress(0.8+p*0.2);},null,cancel??(()=>false),out why);
                Toolkit.CheckCancel(cancel);Need(ec==0&&File.Exists(staged),"WPE final audio export failed: "+why);
                Need(Samples(staged,j.AudioChannels)==frames,"WPE final export changed sample count.");
                src.Refresh();Need(src.Exists&&src.Length==size&&src.LastWriteTimeUtc==time,"Source changed during WPE export.");
                Toolkit.CheckCancel(cancel);
                File.Move(staged,output);
            }finally{
                try{File.Delete(staged);}catch{}
                try{Directory.Delete(root,true);}catch{}
            }
        }
    }
}
