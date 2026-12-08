using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
namespace FFmpegForge
{
    public static class AudioLabProduction
    {
        public static bool Active(ConvSettings s){return s.AudioLab!=null&&s.AudioLab.Enabled;}
        public static bool SupportedRate(int rate){return rate==44100||rate==48000||rate==88200||rate==96000;}
        public static int OutputRate(ConvSettings s){return s.SampleRate>0?s.SampleRate:s.SourceAudioRate;}
        public static bool Multi(Job j,ConvSettings s){return Active(s)&&j.AudioStreams>1;}
        public sealed class Track {public int Rate,Channels;public string Codec;}
        public static List<Track> Tracks(Job j)
        {
            var list=new List<Track>();
            string raw=Fx.Probe("-protocol_whitelist file -f matroska -select_streams a -show_entries stream=codec_name,sample_rate,channels -of compact=p=0:nk=0 "+Fx.Q(j.Path));
            foreach(string line in raw.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                var t=new Track();
                foreach(string field in line.Split('|')){
                    if(field.StartsWith("codec_name="))t.Codec=field.Substring(11);
                    if(field.StartsWith("sample_rate="))int.TryParse(field.Substring(12),out t.Rate);
                    if(field.StartsWith("channels="))int.TryParse(field.Substring(9),out t.Channels);
                }
                if(!SupportedRate(t.Rate)||t.Channels<1||t.Channels>2||string.IsNullOrEmpty(t.Codec)||t.Codec.StartsWith("dsd_"))throw new InvalidOperationException("Audio Lab multi-track processing requires every original audio track to be non-DSD mono/stereo at 44.1/48/88.2/96 kHz.");
                list.Add(t);
            }
            if(list.Count!=j.AudioStreams||list.Count<2||list.Count>16)throw new InvalidOperationException("Audio Lab could not validate the inventory of 2–16 original audio tracks.");
            return list;
        }
        public static string Check(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            var a=s.AudioLab;
            if(s.Format==null||s.Format.Dynamic||(s.Format.Kind!=MediaKind.Audio&&s.Format.Kind!=MediaKind.Video)||
                !j.Probed||!j.HasAudio||j.AudioStreams<1||j.AudioChannels<1||j.AudioChannels>2||!SupportedRate(j.AudioRate)||j.IsDsdAudio)
                return "Audio Lab production requires 44.1/48/88.2/96 kHz mono/stereo non-DSD audio.";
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
            if(s.SampleRate!=0&&!SupportedRate(s.SampleRate)||!string.IsNullOrEmpty(s.ChLayout)||
                s.RtxActive||s.ScaleActive||s.DnEnabled||s.CaiEnabled||(s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||
                AudioTracks.Active(s)||s.SeqExport!=0||s.Deint!=0||s.SdrHdr>0||
                !string.IsNullOrWhiteSpace(s.FilterComplex)||!string.IsNullOrWhiteSpace(s.CustomArgs)||s.ExtraInputs.Count>0||
                !string.IsNullOrEmpty(s.UserAudioChain()))
                return "Audio Lab requires original channel layout and original or 44.1/48/88.2/96 kHz output rate; separate processing stages, track edits, custom audio filters/graphs and arguments are not enabled.";
            if(a.Strength<0||a.Strength>2||a.Denoise<0||a.Denoise>1||a.Mbc<0||a.Mbc>3||a.Eq==null||a.Eq.Count>12)
                return "Invalid Audio Lab parameters.";
            if(a.Mbc>0&&j.AudioRate<48000)return "Multiband compressor requires at least 48 kHz source audio; disable it for 44.1 kHz.";
            if(Multi(j,s)){
                if(s.Format.Kind!=MediaKind.Video||s.Format.Ext!="mkv"||Formats.ExtOf(j.Path)!="mkv"||!Path.IsPathRooted(j.Path)||!File.Exists(j.Path)||!new[]{"flac","pcm16","pcm24"}.Contains(codec)||LoudnessProduction.Active(s))return "Multiple Audio Lab tracks currently require local MKV video input and MKV FLAC/PCM output, no measured linear loudness.";
                try{var tracks=Tracks(j);if(a.Mbc>0&&tracks.Any(t=>t.Rate<48000))return "Multiband compressor requires every processed audio track to be at least 48 kHz.";}catch(Exception e){return e.Message;}
            }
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
