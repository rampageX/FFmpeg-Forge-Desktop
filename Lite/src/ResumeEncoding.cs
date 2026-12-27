using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    // Upstream 4.1 segmented recovery, with content-bound checkpoints.
    // First admitted route: local zero-based 25/50 CFR video-only MKV, SDR 8-bit.
    public static class ResumeEncoding
    {
        public static string Root { get { return Path.Combine(AppPaths.DataDir,"resume-v1"); } }
        static void Need(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static string Hex(byte[] data){return BitConverter.ToString(data).Replace("-","").ToLowerInvariant();}
        static string Hash(Stream stream,Func<bool> cancel)
        {
            using(var sha=SHA256.Create()){
                byte[] b=new byte[1024*1024];int n;stream.Position=0;
                while((n=stream.Read(b,0,b.Length))>0){Toolkit.CheckCancel(cancel);sha.TransformBlock(b,0,n,b,0);}
                sha.TransformFinalBlock(b,0,0);return Hex(sha.Hash);
            }
        }
        static string HashFile(string path,Func<bool> cancel)
        {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))return Hash(f,cancel);
        }
        static string HashText(string s){using(var sha=SHA256.Create())return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(s)));}
        static string S(object o,string k){return MiniJson.Str(o,k)??"";}
        static List<object> Items(object o,string k){
            var d=o as Dictionary<string,object>;object x;
            return d!=null&&d.TryGetValue(k,out x)?x as List<object>??new List<object>():new List<object>();
        }
        static void NoLink(string path)
        {
            for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
                if(d.Exists)Need((d.Attributes&FileAttributes.ReparsePoint)==0,"Resume directories cannot be reparse points.");
        }
        static void Local(string path){
            Need(Path.IsPathRooted(path)&&!path.StartsWith(@"\\",StringComparison.Ordinal),"Only local absolute paths are supported.");
            Need(path.IndexOf('\r')<0&&path.IndexOf('\n')<0,"Invalid path.");
            NoLink(Path.GetDirectoryName(path));
            if(File.Exists(path))Need((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"File is a reparse point.");
        }
        static void AtomicText(string path,string text)
        {
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    byte[] b=new UTF8Encoding(false).GetBytes(text);f.Write(b,0,b.Length);f.Flush(true);
                }
                File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        sealed class Signal
        {
            public string Pix, Matrix, Primaries, Transfer;
            public string Mastering, Light;
            public bool StaticHdr { get { return Mastering!=null||Light!=null; } }
            public bool Hdr { get { return Pix=="yuv420p10le"; } }
            public string Tags { get { return " -color_range tv -colorspace "+Matrix+" -color_primaries "+Primaries+" -color_trc "+Transfer+" "; } }
        }
        static Signal ReadSignal(string pix,string matrix,string primaries,string transfer,string range)
        {
            bool sdr=pix=="yuv420p"&&matrix=="bt709"&&primaries=="bt709"&&transfer=="bt709";
            bool hdr=pix=="yuv420p10le"&&matrix=="bt2020nc"&&primaries=="bt2020"&&(transfer=="smpte2084"||transfer=="arib-std-b67");
            Need(range=="tv"&&(sdr||hdr),"Only tagged limited-range Rec.709 8-bit or BT.2020 PQ/HLG 10-bit is supported.");
            return new Signal{Pix=pix,Matrix=matrix,Primaries=primaries,Transfer=transfer};
        }
        static void CheckHdrEncoder(string encoder,Signal signal)
        {
            if(signal.Hdr)Need(new[]{"ffv1","libx265","libsvtav1","hevc_nvenc","av1_nvenc"}.Contains(encoder),
                "PQ/HLG 10-bit requires FFV1, x265, SVT-AV1 or HEVC/AV1 NVENC; no conversion or fallback.");
        }
        static string SignalVideoArgs(string args,Signal signal)
        {
            if(!signal.Hdr)return args;
            string encoder=args.Split(' ')[1];CheckHdrEncoder(encoder,signal);
            args=Regex.Replace(args,@"(?:^|\s)-pix_fmt\s+\S+","");
            return args+" -pix_fmt "+(encoder.EndsWith("_nvenc",StringComparison.Ordinal)?"p010le":signal.Pix);
        }
        // Canonicalize FFprobe rationals to the exact HEVC SEI integer units.
        // Refuse malformed/nonrepresentable metadata instead of rounding it.
        static string ExactUnits(Dictionary<string,string> fields,string key,int scale,long max)
        {
            string value;Need(fields.TryGetValue(key,out value),"Missing HDR static side data: "+key);
            var parts=value.Split('/');long n=0,d=1;
            Need(parts.Length<=2&&long.TryParse(parts[0],System.Globalization.NumberStyles.None,Fx.IC,out n)&&
                (parts.Length==1||long.TryParse(parts[1],System.Globalization.NumberStyles.None,Fx.IC,out d))&&d>0,
                "Invalid HDR static side data: "+key);
            decimal units=(decimal)n*scale/d;
            Need(units>=0&&units<=max&&units==Decimal.Truncate(units),"HDR static side data not exactly representable: "+key);
            return ((long)units).ToString(Fx.IC);
        }
        static void StaticValue(Signal signal,bool source,bool mastering,string value)
        {
            Need(signal.Transfer=="smpte2084","HDR static side data requires PQ.");
            string old=mastering?signal.Mastering:signal.Light;
            if(source&&old==null){if(mastering)signal.Mastering=value;else signal.Light=value;return;}
            Need(old!=null&&old==value,"HDR static side data changed or unexpected.");
        }
        static bool ReadSideData(Dictionary<string,string> fields,Signal signal,bool source,bool mastering)
        {
            string type;
            if(!fields.TryGetValue("side_data_type",out type))return false;
            if(type=="H.26[45] User Data Unregistered SEI message"||type=="H.264 User Data Unregistered SEI message"||type=="H.265 User Data Unregistered SEI message")return false;
            if(type=="Mastering display metadata"){
                Func<string,string> c=k=>ExactUnits(fields,k,50000,50000);
                Func<string,string> l=k=>ExactUnits(fields,k,10000,UInt32.MaxValue);
                string value="G("+c("green_x")+","+c("green_y")+")B("+c("blue_x")+","+c("blue_y")+")R("+c("red_x")+","+c("red_y")+")WP("+c("white_point_x")+","+c("white_point_y")+")L("+l("max_luminance")+","+l("min_luminance")+")";
                StaticValue(signal,source,true,value);return mastering;
            }
            if(type=="Content light level metadata"){
                StaticValue(signal,source,false,ExactUnits(fields,"max_content",1,65535)+","+ExactUnits(fields,"max_average",1,65535));
                return !mastering;
            }
            throw new InvalidOperationException("Unsupported frame side data; cannot promise preservation: "+type);
        }
        static void CheckFrameSideData(string line,Signal signal,bool source,ref bool master,ref bool light)
        {
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string part in line.Split('|')){
                int eq=part.IndexOf('=');if(eq<1)continue;
                string key=part.Substring(0,eq);key=key.Substring(key.LastIndexOf(':')+1);
                if(key=="side_data_type"){
                    if(fields.Count>0){master|=ReadSideData(fields,signal,source,true);light|=ReadSideData(fields,signal,source,false);fields.Clear();}
                    fields[key]=part.Substring(eq+1).Trim();
                }else if(fields.Count>0)fields[key]=part.Substring(eq+1).Trim();
            }
            if(fields.Count>0){master|=ReadSideData(fields,signal,source,true);light|=ReadSideData(fields,signal,source,false);}
        }
        static void StreamSideData(object stream,Signal signal,bool source)
        {
            foreach(var item in Items(stream,"side_data_list")){
                var d=item as Dictionary<string,object>;Need(d!=null,"Invalid stream side data.");
                var fields=d.ToDictionary(kv=>kv.Key,kv=>Convert.ToString(kv.Value,Fx.IC),StringComparer.Ordinal);
                ReadSideData(fields,signal,source,true);
            }
        }
        static int Frames(string path,int fps,Signal signal,Func<bool> cancel,bool source=false)
        {
            // Read actual decoded presentation timestamps, not container duration.
            var psi=new ProcessStartInfo(Runner.FFprobe,"-v error -protocol_whitelist file -f matroska -select_streams v:0 -show_frames -show_entries frame=best_effort_timestamp_time,pix_fmt,interlaced_frame,color_range,color_space,color_primaries,color_transfer:frame_side_data=side_data_type,red_x,red_y,green_x,green_y,blue_x,blue_y,white_point_x,white_point_y,min_luminance,max_luminance,max_content,max_average -of compact=p=0:nk=0 "+Fx.Q(path)){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            int count=0;bool master=false,light=false;
            using(var p=Process.Start(psi)){
                var e=p.StandardError.ReadToEndAsync();
                try{
                    for(;;){
                        var t=p.StandardOutput.ReadLineAsync();while(!t.Wait(200))Toolkit.CheckCancel(cancel);
                        Toolkit.CheckCancel(cancel);string line=t.Result;if(line==null)break;
                        CheckFrameSideData(line,signal,source,ref master,ref light);
                        var m=Regex.Match(line,@"(?:^|\|)best_effort_timestamp_time=([^|]+)");
                        if(!m.Success){if(String.IsNullOrWhiteSpace(line)||line.StartsWith("side_data"))continue;throw new InvalidOperationException("Missing decoded PTS.");}
                        Need(Math.Abs(Fx.D(m.Groups[1].Value)-count/(double)fps)<=0.0015,"Nonzero start, VFR or discontinuous timestamps.");
                        Need(Regex.IsMatch(line,@"(?:^|\|)pix_fmt="+signal.Pix+@"(?:\||$)")&&line.Contains("interlaced_frame=0")&&line.Contains("color_range=tv")&&line.Contains("color_space="+signal.Matrix)&&line.Contains("color_primaries="+signal.Primaries)&&line.Contains("color_transfer="+signal.Transfer),"Decoded bit depth or color signal changed.");
                        count++;Need(count<=2000000,"Frame limit exceeded.");
                    }
                    while(!p.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(e.Wait(5000)&&p.ExitCode==0&&String.IsNullOrWhiteSpace(e.Result)&&count>0,"Frame verification failed: "+e.Result);
                    if(!source){Need((signal.Mastering==null||master)&&(signal.Light==null||light),"Expected HDR static side data missing.");}
                    return count;
                }finally{if(!p.HasExited){p.Kill();p.WaitForExit(5000);}}
            }
        }
        static int Admit(string path,bool copyAudio,out int fps,out int audioCount,out Signal signal,Func<bool> cancel)
        {
            Need(Path.GetExtension(path).Equals(".mkv",StringComparison.OrdinalIgnoreCase),"Only MKV sources supported in this stage.");
            var inventory=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_format -show_streams -show_chapters -of json "+Fx.Q(path),60000));
            var streams=Items(inventory,"streams");
            Need(streams.Count>=1&&S(streams[0],"codec_type")=="video"&&streams.Skip(1).All(x=>S(x,"codec_type")=="audio")&&Items(inventory,"chapters").Count==0,"Requires video first, optional audio tracks, no subtitles, attachments, other streams or chapters.");
            audioCount=streams.Count-1;
            Need(audioCount<=16&&(audioCount==0||copyAudio),"Select explicit audio stream copy for sources with audio (maximum 16 tracks).");
            foreach(var audio in streams.Skip(1)){
                Need(S(audio,"time_base")=="1/1000"&&Fx.D(S(audio,"start_time"))>=0&&Items(audio,"side_data_list").Count==0,"Audio requires nonnegative start, MKV millisecond time base and no stream side data.");
            }
            var v=streams[0];string rate=S(v,"avg_frame_rate");
            fps=rate=="25/1"?25:rate=="50/1"?50:0;
            Need(fps>0&&S(v,"sample_aspect_ratio")=="1:1","Only square-pixel 25/50 fps sources supported.");
            signal=ReadSignal(S(v,"pix_fmt"),S(v,"color_space"),S(v,"color_primaries"),S(v,"color_transfer"),S(v,"color_range"));
            StreamSideData(v,signal,true);
            return Frames(path,fps,signal,cancel,true);
        }
        static void Run(string args,double expected,TCtx c,Action<double> progress,bool encoding=false)
        {
            Toolkit.CheckCancel(c.Cancel);
            string err;int ec=Runner.Run(Runner.FFmpeg,"-hide_banner -nostdin -n -loglevel warning -progress pipe:1 -nostats -xerror "+args,expected,progress,c.Log,c.Cancel,out err,encoding?c.Fps:null);
            Toolkit.CheckCancel(c.Cancel);Need(ec==0,"FFmpeg failed: "+err);
        }
        static string Segment(string dir,int i){return Path.Combine(dir,"seg"+i.ToString("D6")+".mkv");}
        public static string Export(TCtx c,string source)
        {
            string input=Path.GetFullPath(source);
            string output=Path.Combine(Path.GetDirectoryName(input),Path.GetFileNameWithoutExtension(input)+" (resumable).mkv");
            return Encode(c,input,output,Root,c.I("enc"),60,c.B("copyaudio"));
        }
        // Explicit fixed encoder choices; no user-supplied command strings. Smaller segment
        // durations are exposed to the fixture harness, not the production UI.
        public static string Encode(TCtx c,string input,string output,string root,int encoder,int segmentSeconds,bool copyAudio=false)
        {
            Need(encoder>=0&&encoder<=12,"Unknown resume encoder.");
            string[] keys={"ffv1","h264","h265","av1","nvh264","nvh265","nvav1","qsvh264","enc:hevc_qsv","enc:av1_qsv","amfh264","enc:hevc_amf","enc:av1_amf"};
            string args=encoder==0?"-c:v ffv1 -level 3":encoder==1?"-c:v libx264 -preset medium -crf 23":
                CommandBuilder.VideoArgs(keys[encoder],new ConvSettings{QualityIdx=2,PresetIdx=3},"mkv");
            return EncodeCore(c,input,output,root,encoder<2?encoder.ToString(Fx.IC):"tool:"+args,args,segmentSeconds,copyAudio);
        }
        public static string QueueVideoArgs(Job job,ConvSettings s)
        {
            Need(s!=null&&s.Format!=null&&s.Format.Kind==MediaKind.Video&&s.Format.Ext=="mkv"&&!s.Format.Dynamic&&String.IsNullOrEmpty(s.Format.Extra),"Resume requires a standard MKV video output.");
            Need(job!=null&&job.Probed&&job.HasVideo&&job.SubtitleStreams==0&&!job.IsInterlaced&&job.AutoPilotRepair==null,"Resume requires a probed progressive source; no AutoPilot override.");
            var signal=ReadSignal(job.PixFmt,job.ColorSpace,job.ColorPrimaries,job.ColorTransfer,job.ColorRange);
            Need(!s.Overwrite&&!s.KeepVideo&&(s.ExistingAudio==0||s.ExistingAudio==1)&&s.ExtraAudio.Count==0&&s.SeqExport==0&&s.CoverMode==0,"Resume does not support overwrite, stream copy, audio-track edits, image sequences or covers.");
            Need(s.TrimStart<=0&&s.TrimEnd<=0&&s.Fps==0&&s.Rotate==0&&s.ResW==0&&s.ResH==0&&s.Deint==0&&s.SdrHdr==0,"Resume does not support trimming, rate/resolution changes, rotation, deinterlacing or HDR conversion yet.");
            Need(!s.ScaleActive&&!s.RtxActive&&!s.DnEnabled&&!s.CaiEnabled&&(s.Seed==null||!s.Seed.Enabled)&&(s.Vision==null||!s.Vision.Enabled),"Resume does not support additional processing engines yet.");
            Need(!RestorationProduction.Active(s)&&!ColorProduction.Active(s)&&!AudioLabProduction.Active(s)&&!LoudnessProduction.Active(s),"Resume does not support studio filters yet.");
            Need(!s.Filters.Any(f=>f.Enabled)&&String.IsNullOrWhiteSpace(s.FilterComplex)&&String.IsNullOrWhiteSpace(s.CustomArgs)&&s.ExtraInputs.Count==0,"Resume does not support custom filters, arguments or additional inputs yet.");
            Need(!s.Normalize&&s.VolumePct==100&&s.SampleRate==0&&String.IsNullOrEmpty(s.ChLayout),"Resume does not support audio processing yet.");
            Need(!job.HasAudio||QueueCopiesAudio(s),"Resume with audio requires Existing audio: Keep as is, or Audio codec: Stream copy. No automatic audio conversion.");
            string key=s.VCodec=="auto"?s.Format.VCodec:s.VCodec;
            Need(new[]{"h264","ffv1","h265","av1","nvh264","nvh265","nvav1","qsvh264","amfh264","enc:h264_qsv","enc:hevc_qsv","enc:av1_qsv","enc:h264_amf","enc:hevc_amf","enc:av1_amf","enc:h264_nvenc","enc:hevc_nvenc","enc:av1_nvenc"}.Contains(key),"Resume supports FFV1, x264/x265/SVT-AV1 and explicit NVENC/QSV/AMF H.264, HEVC or AV1. No encoder fallback.");
            Need(job.Width>0&&job.Height>0&&job.Width%2==0&&job.Height%2==0,"Resume requires even source dimensions.");
            Need(s.VBitrate>=0&&s.VBitrate<=1000000,"Invalid video bitrate.");
            return SignalVideoArgs(CommandBuilder.VideoArgs(key,s,"mkv"),signal);
        }
        static bool QueueCopiesAudio(ConvSettings s)
        {
            return s.ExistingAudio==1||(s.ExistingAudio==0&&s.ACodec=="copy");
        }
        public static string EncodeQueue(TCtx c,Job job,ConvSettings s,string output,string root,int segmentSeconds=60)
        {
            string args=QueueVideoArgs(job,s);
            return EncodeCore(c,job.Path,output,root,"queue:"+args,args,segmentSeconds,QueueCopiesAudio(s));
        }
        static string EncodeCore(TCtx c,string input,string output,string root,string profile,string videoArgs,int segmentSeconds,bool copyAudio)
        {
            Need(segmentSeconds>=1&&segmentSeconds<=60,"Invalid segment length.");
            string encoder=videoArgs.Split(' ')[1];
            string codec=ExpectedCodec(encoder);
            bool legacy=encoder=="ffv1"||encoder=="libx264";
            bool qsv=encoder.EndsWith("_qsv",StringComparison.Ordinal);
            if(!legacy)profile+="|independent-gop-v2";
            if(qsv)profile+="|explicit-qsv-device-v1";
            input=Path.GetFullPath(input);output=Path.GetFullPath(output);root=Path.GetFullPath(root);
            Local(input);Local(output);NoLink(root);
            Need(File.Exists(input)&&!File.Exists(output)&&!Directory.Exists(output),"Missing source or output already exists.");
            Need(!String.Equals(input,output,StringComparison.OrdinalIgnoreCase)&&Path.GetExtension(output).Equals(".mkv",StringComparison.OrdinalIgnoreCase),"Invalid output.");
            Directory.CreateDirectory(root);
            string key=null,dir=null,final=null;
            using(var sourceLock=new FileStream(input,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                string sourceHash=Hash(sourceLock,c.Cancel);
                int fps,audioCount;Signal signal;int total=Admit(input,copyAudio,out fps,out audioCount,out signal,c.Cancel);
                CheckHdrEncoder(encoder,signal);
                Need(!signal.StaticHdr||encoder=="libx265","HDR static side data preservation currently requires x265.");
                videoArgs=SignalVideoArgs(videoArgs,signal);
                if(signal.Hdr)profile+="|hdr-signal-v1:"+signal.Transfer;
                if(signal.StaticHdr)profile+="|static-hdr-v1:"+signal.Mastering+":"+signal.Light;
                Need(total>=2*segmentSeconds*fps,"Source must contain at least two complete segments.");
                // Decode once to establish the complete frame identity in presentation order.
                // A seek is only trusted if the exact samples fed to the encoder match this reference.
                var sourceFrames=FrameHashes(input,signal,c.Cancel);
                Need(sourceFrames.Count==total,"Source decoded hash count mismatch.");
                profile+="|seek-proof-v1";
                string ff=HashFile(Runner.FFmpeg,c.Cancel),probe=HashFile(Runner.FFprobe,c.Cancel);
                string identity=String.Join("\n",new[]{"forge-resume-1",input,output,sourceHash,ff,probe,profile+(audioCount>0?"|copyaudio":""),segmentSeconds.ToString(Fx.IC),fps.ToString(Fx.IC),total.ToString(Fx.IC)})+"\n";
                key=HashText(identity);dir=Path.Combine(root,key);NoLink(dir);
                string lockPath=Path.Combine(root,key+".lock");Local(lockPath);
                using(var lease=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                {
                    NoLink(dir);Directory.CreateDirectory(dir);
                    string state=Path.Combine(dir,"identity.txt");Local(state);
                    if(File.Exists(state))Need(File.ReadAllText(state)==identity,"Resume identity mismatch.");
                    else {Need(!Directory.EnumerateFileSystemEntries(dir).Any(),"Unrecognized checkpoint directory.");AtomicText(state,identity);}
                    int step=segmentSeconds*fps,count=(total+step-1)/step;
                    var list=new StringBuilder();
                    for(int i=0;i<count;i++){
                        Toolkit.CheckCancel(c.Cancel);
                        int first=i*step,n=Math.Min(step,total-first);
                        string seg=Segment(dir,i),mark=seg+".sha256";Local(seg);Local(mark);
                        if(File.Exists(mark)){
                            Need(File.Exists(seg)&&File.ReadAllText(mark)==HashFile(seg,c.Cancel)+"\n"&&Frames(seg,fps,signal,c.Cancel)==n,"Checkpoint damaged: "+Path.GetFileName(seg)+". Delete this state explicitly before restarting.");
                            VerifyCodec(seg,codec);
                            c.Log("Reused verified segment "+(i+1)+"/"+count);
                        }else{
                            // Orphaned uncommitted segments are never reused.
                            if(File.Exists(seg))File.Delete(seg);
                            string partial=seg+".partial.mkv",proof=partial+".frames";Local(partial);Local(proof);if(File.Exists(partial))File.Delete(partial);if(File.Exists(proof))File.Delete(proof);
                            try{
                                string vf="trim=end_frame="+n.ToString(Fx.IC)+",setpts=PTS-STARTPTS";
                                string encodeBranch="null";
                                string device="",va=videoArgs;
                                if(qsv){
                                    // Explicit hardware implementation, D3D11 child device and hardware upload.
                                    // The QSV encoder receives hardware frames, not a software MFX session.
                                    device="-init_hw_device qsv=forge:hw,child_device_type=d3d11va -filter_hw_device forge ";
                                    encodeBranch="format=nv12,hwupload=extra_hw_frames=64";
                                    va=Regex.Replace(va,@"(?:^|\s)-pix_fmt\s+\S+","");
                                    va+=" -pix_fmt qsv";
                                }else if(!va.Contains(" -pix_fmt "))va+=" -pix_fmt "+signal.Pix;
                                string seek=(first/(double)fps).ToString("0.000",Fx.IC);
                                string graph="[0:v:0]"+vf+",split=2[encode][proof];[encode]"+encodeBranch+"[vout]";
                                string args=device+"-protocol_whitelist file -f matroska -ss "+seek+" -accurate_seek -i "+Fx.Q(input)+
                                    " -filter_complex "+Fx.Q(graph)+" -map \"[vout]\" -an -sn -dn -map_metadata -1 -map_chapters -1 -frames:v "+n.ToString(Fx.IC)+" -fps_mode passthrough"+signal.Tags+
                                    va+IndependentGop(encoder,step,signal)+" "+Fx.Q(partial)+
                                    " -map \"[proof]\" -an -sn -dn -c:v rawvideo -pix_fmt "+signal.Pix+" -fps_mode passthrough -frames:v "+n.ToString(Fx.IC)+" -f framehash -hash sha256 "+Fx.Q(proof);
                                Run(args,n/(double)fps,c,p=>{},true);if(c.Fps!=null)c.Fps(0);
                                Need(ReadProof(proof,c.Cancel).SequenceEqual(sourceFrames.Skip(first).Take(n)),
                                    "Seek returned different decoded frames at "+seek+" seconds; segment not committed.");
                                c.Log("Verified source-frame seek at "+seek+" seconds ("+n+" frames).");
                                VerifyCodec(partial,codec);
                                Need(Frames(partial,fps,signal,c.Cancel)==n,"Segment frame count mismatch.");
                                string hash=HashFile(partial,c.Cancel);
                                Toolkit.CheckCancel(c.Cancel);File.Move(partial,seg);AtomicText(mark,hash+"\n");
                                c.Log("Committed segment "+(i+1)+"/"+count);
                            }finally{if(File.Exists(partial))File.Delete(partial);if(File.Exists(proof))File.Delete(proof);}
                        }
                        list.Append("file '").Append(Path.GetFileName(seg)).Append("'\n");
                        list.Append("duration ").Append((n/(double)fps).ToString("0.000",Fx.IC)).Append('\n');
                        c.Progress(0.9*(i+1)/count);
                    }
                    Toolkit.CheckCancel(c.Cancel);
                    string concat=Path.Combine(dir,"concat-"+Guid.NewGuid().ToString("N")+".txt");
                    final=Path.Combine(Path.GetDirectoryName(output),".forge-resume-"+Guid.NewGuid().ToString("N")+".mkv");
                    try{
                        AtomicText(concat,list.ToString());
                        string join="-protocol_whitelist file -f concat -safe 1 -i "+Fx.Q(concat)+" -map 0:v:0";
                        if(audioCount>0){
                            join="-copyts -protocol_whitelist file -f concat -safe 1 -i "+Fx.Q(concat)+" -protocol_whitelist file -f matroska -i "+Fx.Q(input)+" -map 0:v:0 -map 1:a "+
                                VerifiedMkv.AudioDispositionArgs(input,audioCount);
                        }
                        Run(join+" -c copy -map_metadata -1 -map_chapters -1 -avoid_negative_ts disabled "+Fx.Q(final),total/(double)fps,c,p=>{});
                        if(audioCount>0){
                            VerifiedMkv.VerifyCopiedAudio(input,final,c.Cancel,audioCount);
                            VerifiedMkv.VerifyResumeAudioMetadata(input,final,audioCount);
                            c.Log("Verified "+audioCount+" copied audio track(s): compressed packets, timestamps, metadata and dispositions.");
                        }
                        VerifyCodec(final,codec);
                        Need(Frames(final,fps,signal,c.Cancel)==total,"Joined frame count or timestamps mismatch.");
                        // Compare decoded content, in order, without holding entire raw videos.
                        var expected=new List<string>();
                        for(int i=0;i<count;i++)expected.AddRange(FrameHashes(Segment(dir,i),signal,c.Cancel));
                        Need(expected.SequenceEqual(FrameHashes(final,signal,c.Cancel)),"Joined decoded content differs from checkpoints.");
                        Toolkit.CheckCancel(c.Cancel);File.Move(final,output);
                    }finally{if(File.Exists(concat))File.Delete(concat);if(File.Exists(final))File.Delete(final);}
                    // Delete only known checkpoint files, not arbitrary content under the state path.
                    for(int i=0;i<count;i++){File.Delete(Segment(dir,i)+".sha256");File.Delete(Segment(dir,i));}
                    File.Delete(state);if(!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
                    c.Progress(1);return output;
                }
            }
        }

        static string ExpectedCodec(string encoder)
        {
            switch(encoder){
                case "ffv1":return "ffv1";
                case "libx264":case "h264_nvenc":case "h264_qsv":case "h264_amf":return "h264";
                case "libx265":case "hevc_nvenc":case "hevc_qsv":case "hevc_amf":return "hevc";
                case "libsvtav1":case "av1_nvenc":case "av1_qsv":case "av1_amf":return "av1";
                default:throw new InvalidOperationException("Unsupported resume encoder: "+encoder);
            }
        }
        static string IndependentGop(string encoder,int step,Signal signal)
        {
            if(encoder=="ffv1")return "";
            string g=" -g "+step.ToString(Fx.IC);
            // Each independently encoded segment begins a new closed sequence.
            // AV1 encoder reordering is validated by decoded timestamps and hashes.
            if(encoder=="libx264"||encoder.StartsWith("h264_",StringComparison.Ordinal)||encoder.StartsWith("hevc_",StringComparison.Ordinal))return g+" -bf 0";
            if(encoder=="libx265")return g+" -bf 0 -x265-params open-gop=0:log-level=error"+(signal.Mastering==null?"":":master-display="+signal.Mastering)+(signal.Light==null?"":":max-cll="+signal.Light);
            return g;
        }
        static void VerifyCodec(string path,string expected)
        {
            var info=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -select_streams v:0 -show_streams -of json "+Fx.Q(path),60000));
            var v=Items(info,"streams");
            Need(v.Count==1&&S(v[0],"codec_name")==expected,"Output codec differs from selected encoder.");
        }

        public sealed class SavedState
        {
            public string Key, Source, Output, Status;
            public int Segments;
            public long Bytes;
            public DateTime LastWrite;
            public bool Active;
        }
        static bool IsKey(string key){return key!=null&&Regex.IsMatch(key,@"\A[0-9a-f]{64}\z");}
        static bool KnownStateFile(string name)
        {
            return Regex.IsMatch(name,@"\A(?:identity\.txt(?:\.[0-9a-f]{32}\.tmp)?|seg[0-9]{6}\.mkv(?:\.partial\.mkv(?:\.frames)?|\.sha256(?:\.[0-9a-f]{32}\.tmp)?)?|concat-[0-9a-f]{32}\.txt(?:\.[0-9a-f]{32}\.tmp)?)\z");
        }
        static FileStream StateLease(string root,string key)
        {
            Need(IsKey(key),"Invalid checkpoint key.");
            string path=Path.Combine(root,key+".lock");Local(path);
            return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        static FileInfo[] StateFiles(string dir)
        {
            NoLink(dir);
            var files=new DirectoryInfo(dir).GetFileSystemInfos();
            Need(files.All(f=>f is FileInfo&&(f.Attributes&FileAttributes.ReparsePoint)==0&&KnownStateFile(f.Name)),
                "Unexpected checkpoint contents; no files deleted.");
            return files.Cast<FileInfo>().ToArray();
        }
        public static List<SavedState> States(string root)
        {
            root=Path.GetFullPath(root);NoLink(root);
            var result=new List<SavedState>();
            if(!Directory.Exists(root))return result;
            foreach(var folder in new DirectoryInfo(root).EnumerateDirectories().OrderBy(d=>d.Name,StringComparer.Ordinal))
            {
                if(!IsKey(folder.Name))continue;
                var x=new SavedState{Key=folder.Name,Source="",Output="",Status="",LastWrite=folder.LastWriteTime};
                result.Add(x);
                if((folder.Attributes&FileAttributes.ReparsePoint)!=0){x.Status="Unsafe directory";continue;}
                FileStream lease;
                try{lease=StateLease(root,x.Key);}
                catch(IOException){x.Active=true;x.Status="Active / locked";continue;}
                catch(Exception ex){x.Status=ex.Message;continue;}
                using(lease){
                    try{
                        if(!Directory.Exists(folder.FullName)){x.Status="Already removed";continue;}
                        var files=StateFiles(folder.FullName);
                        x.Bytes=files.Sum(f=>f.Length);
                        if(files.Length>0)x.LastWrite=files.Max(f=>f.LastWriteTime);
                        x.Segments=files.Count(f=>f.Name.EndsWith(".mkv.sha256",StringComparison.Ordinal)&&
                            files.Any(g=>g.Name==f.Name.Substring(0,f.Name.Length-7)));
                        var identity=files.FirstOrDefault(f=>f.Name=="identity.txt");
                        x.Status="Incomplete / unverified";
                        if(identity!=null&&identity.Length<=65536){
                            string data=File.ReadAllText(identity.FullName);
                            string[] lines=data.Split('\n');
                            if(lines.Length==11&&lines[0]=="forge-resume-1"&&HashText(data)==x.Key){
                                x.Source=lines[1];x.Output=lines[2];x.Status="Saved; verified on resume";
                            }else x.Status="Invalid identity";
                        }
                    }catch(Exception ex){x.Status=ex.Message;}
                }
            }
            return result;
        }
        // Deletion is explicit, limited to one known state and protected by the same
        // exclusive file lease as the encoder. Leave the tiny lease file in place:
        // removing it after releasing the lease would race another process.
        public static void DeleteState(string root,string key)
        {
            Need(IsKey(key),"Invalid checkpoint key.");
            root=Path.GetFullPath(root);NoLink(root);
            Need(Directory.Exists(root),"Checkpoint root missing.");
            string dir=Path.Combine(root,key);NoLink(dir);
            using(var lease=StateLease(root,key)){
                Need(Directory.Exists(dir),"Checkpoint state missing.");
                var files=StateFiles(dir);
                foreach(var f in files)f.Delete();
                Directory.Delete(dir,false);
            }
        }

        static List<string> ReadProof(string path,Func<bool> cancel)
        {
            var hashes=new List<string>();
            foreach(string line in File.ReadLines(path)){
                Toolkit.CheckCancel(cancel);
                if(String.IsNullOrWhiteSpace(line)||line.StartsWith("#"))continue;
                var m=Regex.Match(line,@",\s*([0-9a-fA-F]{64})\s*$");
                Need(m.Success,"Invalid source proof hash.");
                hashes.Add(m.Groups[1].Value.ToLowerInvariant());
                Need(hashes.Count<=3000,"Source proof exceeds segment frame limit.");
            }
            return hashes;
        }
        static List<string> FrameHashes(string path,Signal signal,Func<bool> cancel)
        {
            var psi=new ProcessStartInfo(Runner.FFmpeg,"-hide_banner -nostdin -v error -xerror -protocol_whitelist file -f matroska -i "+Fx.Q(path)+" -map 0:v:0 -an -c:v rawvideo -pix_fmt "+signal.Pix+" -fps_mode passthrough -f framehash -hash sha256 -"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            var hashes=new List<string>();
            using(var p=Process.Start(psi)){
                var err=p.StandardError.ReadToEndAsync();
                try{
                    for(;;){
                        var t=p.StandardOutput.ReadLineAsync();while(!t.Wait(200))Toolkit.CheckCancel(cancel);
                        Toolkit.CheckCancel(cancel);string line=t.Result;if(line==null)break;
                        if(line.StartsWith("#")||String.IsNullOrWhiteSpace(line))continue;
                        var m=Regex.Match(line,@",\s*([0-9a-fA-F]{64})\s*$");Need(m.Success,"Invalid frame hash.");
                        hashes.Add(m.Groups[1].Value.ToLowerInvariant());Need(hashes.Count<=2000000,"Frame hash limit.");
                    }
                    while(!p.WaitForExit(200))Toolkit.CheckCancel(cancel);
                    Need(err.Wait(5000)&&p.ExitCode==0&&String.IsNullOrWhiteSpace(err.Result)&&hashes.Count>0,"Frame hash failed.");
                    return hashes;
                }finally{if(!p.HasExited){p.Kill();p.WaitForExit(5000);}}
            }
        }
    }
}
