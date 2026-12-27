using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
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
            bool hdr=HdrStudioProduction.Active(j,s);
            if(hdr){string gate=HdrStudioProduction.Check(j,s);if(gate!=null)return gate;}
            else if(j.IsHdr||(!ColorProduction.Tagged10(j)&&j.PixFmt!="yuv420p")||(j.ColorPrimaries??"").StartsWith("bt2020")||s.SdrHdr>0)
                return "Restoration requires SDR 8-bit yuv420p or explicitly tagged progressive limited-range 10-bit Rec.709 / PQ / HLG." ;
            if(s.RtxActive||(s.ScaleActive&&!(s.AutoPilotScale&&s.ScaleEnabled&&s.ScaleType=="fsr"&&!s.OptiEnabled&&!j.IsHdr&&!j.Is10Bit))||s.DnEnabled||s.CaiEnabled||(s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||
                AudioTracks.Active(s)||s.SeqExport!=0||(s.Deint!=0&&!(s.AutoPilotQtgmc&&s.Deint==1&&j.IsInterlaced&&Qtgmc.Ready))||s.Rotate!=0||!string.IsNullOrWhiteSpace(s.FilterComplex)||
                !string.IsNullOrWhiteSpace(s.CustomArgs)||s.ExtraInputs.Count>0)
                return "Restoration cannot yet be combined with separate AI/Scale/deinterlace stages, audio track editing, rotation, image sequences, extra inputs or custom arguments/graphs.";
            if(s.Filters.Any(f=>f.Enabled&&f.Kind=='V'&&!string.IsNullOrWhiteSpace(f.Expr)))
                return "Disable custom video filters while using Restoration production.";
            if(r.Strength<0||r.Strength>2||r.Grain<0||r.Grain>3)
                return "Invalid Restoration settings.";
            if((ColorProduction.Tagged10(j)||hdr)&&(!ColorProduction.Codec10(codec)||r.Vhs||r.Deblock||r.Deflicker||r.Moire||r.Grain>=2))
                return "10-bit restoration supports denoise/deband and HEVC/AV1/FFV1 only; other repair filters and grain addition remain gated.";
            if(r.Stabilize){string reason=StabilizationProduction.Check(j,s);if(reason!=null)return reason;}
            if((r.Repair||r.Dust||r.ChromaAb||r.Color)&&(ColorProduction.Tagged10(j)||hdr||j.PixFmt!="yuv420p"))
                return "Temporal spot repair, chromatic aberration and automatic colour correction require SDR 8-bit.";
            if((r.Repair||r.Dust)&&(j.IsInterlaced||j.FpsNum<=0||j.FpsDen<=0||s.Fps!=0||s.TrimStart>0||s.TrimEnd>0||s.SmartDedup))
                return "Temporal spot repair requires progressive full-source video at its original frame rate.";
            if(j.IsInterlaced&&!r.AutoDeint)
                return "Enable Restoration automatic deinterlacing for interlaced sources.";
            return null;
        }
        public static string BeforeScale(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            string d=j.IsInterlaced&&s.Restore.AutoDeint&&!s.AutoPilotQtgmc?"bwdif=mode=send_frame:parity=auto:deint=all":null;
            string reason=StabilizationProduction.Prepared(j,s);if(reason!=null)throw new InvalidOperationException(reason);
            string p=Restoration.PreChain(j,s,s.StabTransform);
            return string.Join(",",new[]{d,p}.Where(x=>!string.IsNullOrEmpty(x)).ToArray());
        }
        public static string AfterScale(ConvSettings s){return Active(s)?Restoration.PostChain(s):null;}
    }

    // Two-pass libvidstab. Only the bounded phone/ordinary SDR route is enabled:
    // motion analysis sees the very same input frames as the transform filter.
    public static class StabilizationProduction
    {
        public static bool Active(ConvSettings s){return RestorationProduction.Active(s)&&s.Restore.Stabilize;}
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        public static string SourceCheck(Job j)
        {
            if(j==null||!j.Probed||!j.HasVideo||j.Kind!=MediaKind.Video||j.IsHdr||j.PixFmt!="yuv420p"||j.FieldOrder!="progressive"||j.ColorPrimaries!="bt709"||j.ColorSpace!="bt709"||j.ColorTransfer!="bt709"||(j.ColorRange!="tv"&&j.ColorRange!="mpeg")||j.Width<64||j.Height<64||j.Width%2!=0||j.Height%2!=0)
                return "Two-pass stabilisation requires tagged limited-range progressive Rec.709 8-bit video with even dimensions.";
            if(!Path.IsPathRooted(j.Path)||!File.Exists(j.Path)||!new[]{"mkv","mp4","mov","m4v"}.Contains(Formats.ExtOf(j.Path)))return "Stabilisation requires local MKV/MP4/MOV input.";
            return null;
        }
        public static string Check(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            string source=SourceCheck(j);if(source!=null)return source;
            if(s.Format.Ext!="mkv"||s.Overwrite||s.CoverMode!=0||s.ResW!=0||s.ResH!=0||s.Fps!=0||s.TrimStart>0||s.TrimEnd>0||LoudnessProduction.Active(s))
                return "Two-pass stabilisation currently requires new MKV, original resolution/rate and full duration, without cover or measured loudness.";
            var r=s.Restore;
            if(r.Vhs||r.Deblock||r.ChromaAb||r.Moire)
                return "Stabilisation supports film spot/dust repair, deflicker, colour correction, denoise, deband and grain; disable incompatible treatments.";
            return null;
        }
        public static string Prepared(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            var f=new FileInfo(j.Path);
            return f.Exists&&s.StabSource==j.Path&&f.Length==s.StabSize&&f.LastWriteTimeUtc==s.StabWrite&&s.StabFrames>0&&File.Exists(s.StabTransform)?null:"Stabilisation requires a fresh libvidstab motion analysis. Start conversion first.";
        }
        public static void Cleanup(ConvSettings s)
        {
            string path=s.StabTransform;s.StabTransform=null;s.StabSource=null;s.StabFrames=0;
            if(!string.IsNullOrEmpty(path))try{File.Delete(path);}catch{}
        }
        public static void Prepare(Job j,ConvSettings s,Func<bool> cancel,Action<double> progress)
        {
            Cleanup(s);Toolkit.CheckCancel(cancel);
            string reason=RestorationProduction.Check(j,s);Need(reason==null,reason);Need(Active(s),"Stabilisation is not active.");
            string path=Path.Combine(Restoration.TempDir,"stab_"+Guid.NewGuid().ToString("N")+".trf");
            Need(path.IndexOfAny(new[]{'\'',',',';','[',']','\r','\n'})<0,"Temporary folder contains unsupported FFmpeg filter path characters.");
            var source=new FileInfo(j.Path);long size=source.Length;DateTime time=source.LastWriteTimeUtc;
            s.StabTransform=path;
            try{
                string demux=Formats.ExtOf(j.Path)=="mkv"?"matroska":"mov";
                var before=s.Clone();before.Restore=s.Restore.Clone();
                before.Restore.Stabilize=false;before.Restore.Denoise=false;before.Restore.Moire=false;before.Restore.ChromaAb=false;before.Restore.Color=false;before.Restore.Deband=false;
                string prefix=Restoration.PreChain(j,before,null);
                string vf=(String.IsNullOrEmpty(prefix)?"":prefix+",")+"vidstabdetect=shakiness="+new[]{4,6,8}[s.Restore.Strength]+":accuracy=12:result='"+path.Replace("\\","/").Replace(":","\\:")+"'";
                string help=Fx.Capture("-hide_banner -h filter=vidstabdetect",20000);
                if(help!=null&&help.Contains("fileformat")&&help.Contains("ascii"))vf+=":fileformat=ascii";
                string args="-hide_banner -nostdin -xerror -loglevel error -progress pipe:1 -nostats -protocol_whitelist file -f "+demux+" -i "+Fx.Q(j.Path)+" -map 0:v:0 -an -sn -dn -vf "+Fx.Q(vf)+" -fps_mode passthrough -f null -";
                string err;int rc=Runner.Run(args,Math.Max(0.1,j.Duration),p=>{if(progress!=null)progress(p);},l=>{},cancel??(()=>false),out err);
                Toolkit.CheckCancel(cancel);Need(rc==0&&File.Exists(path),"libvidstab motion analysis failed: "+err);
                long count=0;bool motion=false;
                using(var reader=new StreamReader(path)){
                    Need(reader.ReadLine()=="VID.STAB 1","Unexpected libvidstab transform file (ASCII version 1 required).");
                    string line;
                    while((line=reader.ReadLine())!=null){
                        Toolkit.CheckCancel(cancel);
                        if(line.StartsWith("#")||line.Length==0)continue;
                        count++;
                        Need(line.StartsWith("Frame "+count+" (List ")&&line.EndsWith("])"),"Invalid or nonsequential motion transform frame.");
                        if(!line.EndsWith("(List 0 [])"))motion=true;
                    }
                }
                Need(count>1&&motion,"No usable motion data from libvidstab.");
                source.Refresh();Need(source.Exists&&source.Length==size&&source.LastWriteTimeUtc==time,"Source changed during motion analysis.");
                s.StabSource=j.Path;s.StabSize=size;s.StabWrite=time;s.StabFrames=count;
            }catch{Cleanup(s);throw;}
        }
        public static void Verify(Job source,ConvSettings s,string output,Func<bool> cancel)
        {
            string reason=Prepared(source,s);Need(reason==null,reason);
            var j=Fx.Info(output);
            Need(j.Probed&&j.PixFmt=="yuv420p"&&j.ColorPrimaries=="bt709"&&j.ColorTransfer=="bt709"&&j.ColorSpace=="bt709"&&j.ColorRange=="tv"&&j.Width==source.Width&&j.Height==source.Height,"Stabilised output signal or size changed: "+j.PixFmt+" "+j.ColorPrimaries+"/"+j.ColorTransfer+"/"+j.ColorSpace+"/"+j.ColorRange+" "+j.Width+"x"+j.Height);
            long frames=-1;bool error=false;
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f matroska -select_streams v:0 -count_frames -show_entries stream=nb_read_frames -of csv=p=0 "+Fx.Q(output)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var proc=new Process{StartInfo=psi}){
                proc.OutputDataReceived+=(sender,e)=>{long n;if(!string.IsNullOrEmpty(e.Data)&&long.TryParse(e.Data,out n))frames=n;};
                proc.ErrorDataReceived+=(sender,e)=>{if(!string.IsNullOrWhiteSpace(e.Data))error=true;};
                proc.Start();proc.BeginOutputReadLine();proc.BeginErrorReadLine();
                while(!proc.WaitForExit(200)){
                    if(cancel!=null&&cancel()){try{proc.Kill();}catch{}proc.WaitForExit();throw new OperationCanceledException();}
                }
                proc.WaitForExit();Toolkit.CheckCancel(cancel);Need(proc.ExitCode==0&&!error&&frames==s.StabFrames,"Stabilised output decoded frame count differs from motion analysis.");
            }
        }
    }

    // Signal-domain HDR restoration. Do not silently discard HDR static/dynamic metadata.
    // The first route requires no such side data and verifies every decoded frame before promotion.
    public static class HdrStudioProduction
    {
        public static bool Active(Job j,ConvSettings s){return j.IsHdr&&RestorationProduction.Active(s);}
        public static bool NeedsScan(Job j,ConvSettings s){return Active(j,s)||ColorProduction.HdrManaged(j,s)||ColorProduction.HdrLightActive(s);}
        public static bool Tagged(Job j){return j.Probed&&j.IsHdr&&j.PixFmt=="yuv420p10le"&&j.FieldOrder=="progressive"&&j.ColorPrimaries=="bt2020"&&j.ColorSpace=="bt2020nc"&&(j.ColorRange=="tv"||j.ColorRange=="mpeg");}
        static void Need(bool b,string reason){if(!b)throw new InvalidOperationException(reason);}
        public static string Check(Job j,ConvSettings s)
        {
            if(!Active(j,s))return null;
            if(!Tagged(j))return "HDR restoration requires tagged limited-range progressive BT.2020 non-constant-luminance PQ/HLG 10-bit 4:2:0.";
            if(s.Format.Ext!="mkv"||s.Overwrite||s.CoverMode!=0||s.ResW!=0||s.ResH!=0||s.Fps!=0||s.TrimStart>0||s.TrimEnd>0||s.SdrHdr>0||ColorProduction.Active(s)||LoudnessProduction.Active(s))
                return "HDR restoration currently requires new MKV output, original resolution/rate, full duration, no cover, grade, HDR conversion or measured loudness.";
            if(s.Restore==null||(!s.Restore.Denoise&&!s.Restore.Deband))return "Select HDR denoise and/or deband.";
            if(!Path.IsPathRooted(j.Path)||!File.Exists(j.Path)||!new[]{"mkv","mp4","mov","m4v"}.Contains(Formats.ExtOf(j.Path)))return "HDR restoration requires local MKV/MP4/MOV input.";
            return null;
        }
        public static string Prepared(Job j,ConvSettings s)
        {
            if(!NeedsScan(j,s))return null;
            var f=new FileInfo(j.Path);
            return f.Exists&&s.HdrStudioPath==j.Path&&s.HdrStudioSize==f.Length&&s.HdrStudioWrite==f.LastWriteTimeUtc&&s.HdrStudioFrames>0?null:"HDR processing requires a fresh source metadata scan. Start conversion first.";
        }
        // Compact ffprobe output is streamed rather than retained in memory. All non-SEI
        // side data is rejected, including mastering display, CLL, HDR10+ and Dolby Vision.
        static long Scan(string path,string transfer,Func<bool> cancel,string primaries="bt2020",string matrix="bt2020nc")
        {
            Toolkit.CheckCancel(cancel);
            string ext=Formats.ExtOf(path);
            string demux=ext=="mkv"?"matroska":"mov";
            string fields="pix_fmt,color_range,color_space,color_primaries,color_transfer";
            string args="-v error -protocol_whitelist file -f "+demux+" -select_streams v:0 -show_streams -show_frames -show_entries stream="+fields+":frame="+fields+":stream_side_data=side_data_type:frame_side_data=side_data_type:stream_tags=:frame_tags= -of compact=p=1:nk=0 "+Fx.Q(path);
            long frames=0,streams=0;string problem=null;bool error=false;
            var psi=new ProcessStartInfo(Runner.FFprobe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var proc=new Process{StartInfo=psi}){
                proc.OutputDataReceived+=(sender,e)=>{
                    if(string.IsNullOrEmpty(e.Data))return;
                    string line=e.Data;
                    foreach(string part in line.Split('|')){
                        // Newer compact writers prefix nested keys, for example
                        // side_datum/mastering_display_metadata:side_data_type=...
                        const string key="side_data_type=";
                        int at=part.StartsWith(key,StringComparison.Ordinal)?0:
                            part.StartsWith("side_datum/",StringComparison.Ordinal)?part.IndexOf(":"+key,StringComparison.Ordinal)+1:0;
                        if(at==0&&!part.StartsWith(key,StringComparison.Ordinal)){
                            if(part.StartsWith("side_datum/",StringComparison.Ordinal)&&problem==null)
                                problem="Unrecognized HDR side data: "+part;
                            continue;
                        }
                        string type=part.Substring(at+key.Length);
                        if(type!="H.26[45] User Data Unregistered SEI message"&&problem==null)
                            problem="Unsupported HDR side data: "+type;
                    }
                    bool frame=line.StartsWith("frame|"),stream=line.StartsWith("stream|");
                    if(!frame&&!stream)return;
                    if(frame)frames++;else streams++;
                    var values=new HashSet<string>(line.Split('|'));
                    if(problem==null&&(!values.Contains("pix_fmt=yuv420p10le")||!values.Contains("color_range=tv")||!values.Contains("color_space="+matrix)||!values.Contains("color_primaries="+primaries)||!values.Contains("color_transfer="+transfer)))
                        problem="HDR frame/stream tags or bit depth differ from the supported source signal.";
                };
                proc.ErrorDataReceived+=(sender,e)=>{if(!string.IsNullOrWhiteSpace(e.Data))error=true;};
                proc.Start();proc.BeginOutputReadLine();proc.BeginErrorReadLine();
                while(!proc.WaitForExit(200)){
                    if(cancel!=null&&cancel()){try{proc.Kill();}catch{}proc.WaitForExit();throw new OperationCanceledException();}
                }
                proc.WaitForExit();Toolkit.CheckCancel(cancel);
                Need(proc.ExitCode==0&&!error,"HDR metadata scan failed.");
            }
            Need(problem==null,problem);Need(frames>0&&streams==1,"HDR scan did not find exactly one selected video stream with decoded frames.");
            return frames;
        }
        public static long Inspect10(Job j,Func<bool> cancel){
            Need(j!=null&&j.Probed&&(Tagged(j)||ColorProduction.Tagged10(j)),"Tagged progressive limited-range 10-bit source required.");
            Need(Path.IsPathRooted(j.Path)&&File.Exists(j.Path)&&new[]{"mkv","mp4","mov","m4v"}.Contains(Formats.ExtOf(j.Path)),"Native 10-bit diagnostics require local MKV/MP4/MOV input.");
            return Tagged(j)?Scan(j.Path,j.ColorTransfer,cancel):Scan(j.Path,"bt709",cancel,"bt709","bt709");
        }
        public static void Prepare(Job j,ConvSettings s,Func<bool> cancel)
        {
            s.HdrStudioPath=null;s.HdrStudioFrames=0;
            string why=RestorationProduction.Check(j,s)??ColorProduction.Check(j,s);Need(why==null,why);
            Need(NeedsScan(j,s),"HDR processing is not active.");
            var f=new FileInfo(j.Path);long size=f.Length;DateTime time=f.LastWriteTimeUtc;
            long count;
            s.HdrStudioMaster=null;
            if(ColorProduction.HdrLightActive(s)){string light;count=PipelineExec.InspectPqLight(j.Path,null,cancel,out s.HdrStudioMaster,out light);}
            else count=ColorProduction.HdrManaged(j,s)?PipelineExec.InspectToneMappingSignal(j.Path,j.ColorTransfer,false,cancel):Scan(j.Path,j.ColorTransfer,cancel);
            f.Refresh();Need(f.Exists&&f.Length==size&&f.LastWriteTimeUtc==time,"Source changed during HDR scan.");
            s.HdrStudioPath=j.Path;s.HdrStudioSize=size;s.HdrStudioWrite=time;s.HdrStudioFrames=count;
        }
        public static void Verify(Job source,ConvSettings s,string output,Func<bool> cancel)
        {
            string reason=Prepared(source,s);Need(reason==null,reason);
            var j=Fx.Info(output);
            bool mapped=ColorProduction.HdrManaged(source,s);
            Need((mapped?ColorProduction.Tagged10(j):Tagged(j)&&j.ColorTransfer==source.ColorTransfer)&&j.Width==source.Width&&j.Height==source.Height,"HDR processing output signal or dimensions changed.");
            long frames;
            if(ColorProduction.HdrLightActive(s)){
                string master,light;frames=PipelineExec.InspectPqLight(output,"hevc",cancel,out master,out light);
                Need(master==s.HdrStudioMaster&&light==s.Grade.HdrMaxCll.ToString(Fx.IC)+","+s.Grade.HdrMaxFall.ToString(Fx.IC),"HDR mastering display or requested content light metadata mismatch.");
            }else frames=mapped?PipelineExec.InspectToneMappingSignal(output,"bt709",true,cancel):Scan(output,source.ColorTransfer,cancel);
            Need(frames==s.HdrStudioFrames,"HDR processing output frame count changed.");
        }
    }
}
