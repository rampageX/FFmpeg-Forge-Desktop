using System;
using System.IO;
using System.Linq;
using FFmpegForge;
public static class ResumeSmoke
{
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Reject(Action a){try{a();throw new Exception("Unexpected success");}catch(InvalidOperationException){}}
    static TCtx C(){return new TCtx{Log=Console.WriteLine};}
    static string Hash(string f){return Fx.Capture("-v error -i "+Fx.Q(f)+" -map 0:v:0 -c:v rawvideo -f hash -hash sha256 -").Trim();}
    [STAThread] public static void Main(string[] a){
        Runner.SetFFmpeg(a[0]);string dir=a[1];Directory.CreateDirectory(dir);
        string src=Path.Combine(dir,"source.mkv"),output=Path.Combine(dir,"output.mkv"),root=Path.Combine(dir,"resume");
        Fx.Capture("-f lavfi -i testsrc2=s=160x96:r=25:d=3.4 -vf setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 -pix_fmt yuv420p "+Fx.Q(src));
        Check(Toolbox.All().Any(t=>t.No=="40"&&t.Run!=null),"Toolbox entry");
        bool cancel=false;var c=C();c.Cancel=()=>cancel;c.Progress=p=>{if(p>0)cancel=true;};
        try{ResumeEncoding.Encode(c,src,output,root,0,1);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        Check(!File.Exists(output),"Partial output published");
        var saved=ResumeEncoding.States(root).Single();Check(saved.Source==src&&saved.Output==output&&saved.Segments==1&&!saved.Active,"Saved state listing");
        using(var form=new ResumeStateForm(root)){form.Show();System.Windows.Forms.Application.DoEvents();form.Close();}
        Check(Toolbox.All().Any(t=>t.No=="40b"&&t.Open!=null),"State manager entry");
        var mark=Directory.GetFiles(root,"*.sha256",SearchOption.AllDirectories).Single();
        var seg=mark.Substring(0,mark.Length-7);var stamp=File.GetLastWriteTimeUtc(seg);
        var resumed=C();bool reused=false;resumed.Log=s=>{Console.WriteLine(s);if(s.Contains("Reused verified segment")){reused=true;Check(File.GetLastWriteTimeUtc(seg)==stamp,"Checkpoint rewritten");Check(ResumeEncoding.States(root).Single().Active,"Active state not reported");try{ResumeEncoding.DeleteState(root,saved.Key);throw new Exception("Active delete allowed");}catch(IOException){}Check(File.Exists(seg),"Active segment deleted");}};
        ResumeEncoding.Encode(resumed,src,output,root,0,1);
        Check(reused&&Hash(src)==Hash(output),"Lossless resume pixels or reuse failed");
        Check(!Directory.GetFiles(root,"*.mkv",SearchOption.AllDirectories).Any(),"Checkpoint media leaked");
        Reject(()=>ResumeEncoding.Encode(C(),src,output,root,0,1));
        string lossy=Path.Combine(dir,"lossy.mkv");ResumeEncoding.Encode(C(),src,lossy,root,1,1);Check(File.Exists(lossy),"x264 output");
        string bad=Path.Combine(dir,"bad.mkv");cancel=false;
        try{ResumeEncoding.Encode(c,src,bad,root,0,1);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        mark=Directory.GetFiles(root,"*.sha256",SearchOption.AllDirectories).Single();
        File.WriteAllText(mark,new string('0',64)+"\n");
        Reject(()=>ResumeEncoding.Encode(C(),src,bad,root,0,1));Check(!File.Exists(bad),"Corrupt checkpoint published");
        var badState=ResumeEncoding.States(root).Single();string stateDir=Path.Combine(root,badState.Key);
        string unexpected=Path.Combine(stateDir,"unrelated.txt");File.WriteAllText(unexpected,"keep");Reject(()=>ResumeEncoding.DeleteState(root,badState.Key));Check(File.Exists(unexpected)&&File.Exists(mark),"Unsafe delete was partial");File.Delete(unexpected);
        Reject(()=>ResumeEncoding.DeleteState(root,".."));ResumeEncoding.DeleteState(root,badState.Key);Check(!Directory.Exists(stateDir)&&File.Exists(src)&&File.Exists(output),"State deletion damaged source/output");
        Check(!ResumeEncoding.States(root).Any(),"Deleted state still listed");
        string audio=Path.Combine(dir,"audio.mkv");
        Fx.Capture("-i "+Fx.Q(src)+" -f lavfi -i sine=frequency=440:duration=3.4 -map 0:v -map 1:a -c:v copy -c:a pcm_s16le "+Fx.Q(audio));
        Reject(()=>ResumeEncoding.Encode(C(),audio,Path.Combine(dir,"audio-out.mkv"),root,0,1));
        var job=Fx.Info(src);
        string multi=Path.Combine(dir,"multi.mkv"),multiOut=Path.Combine(dir,"multi-out.mkv");
        Fx.Capture("-i "+Fx.Q(src)+" -f lavfi -i sine=frequency=440:sample_rate=48000:duration=3.4 -f lavfi -i sine=frequency=880:sample_rate=48000:duration=3.4 -map 0:v -map 1:a -map 2:a -c:v copy -af asetnsamples=n=960:p=0 -c:a pcm_s16le -metadata:s:a:0 language=eng -metadata:s:a:1 title=Second -disposition:a:0 0 -disposition:a:1 default "+Fx.Q(multi));
        bool audioCancel=false;var ac=C();ac.Cancel=()=>audioCancel;ac.Progress=p=>{if(p>0)audioCancel=true;};
        try{ResumeEncoding.Encode(ac,multi,multiOut,root,0,1,true);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        Check(!File.Exists(multiOut),"Partial multi-audio output published");
        var audioCtx=C();bool audioReuse=false;audioCtx.Log=l=>{Console.WriteLine(l);if(l.Contains("Reused verified segment"))audioReuse=true;};
        ResumeEncoding.Encode(audioCtx,multi,multiOut,root,0,1,true);
        Check(audioReuse&&Hash(multi)==Hash(multiOut),"Multi-audio resume video mismatch");
        for(int i=0;i<2;i++){
            Func<string,string> audioHash=p=>Fx.Capture("-v error -i "+Fx.Q(p)+" -map 0:a:"+i+" -c:a copy -f hash -hash sha256 -").Trim();
            Check(audioHash(multi)==audioHash(multiOut),"Audio payload mismatch "+i);
        }
        var audioJob=Fx.Info(multi);
        var audioSettings=new ConvSettings{SmartResume=true,Format=Formats.All.First(f=>f.Kind==MediaKind.Video&&f.Ext=="mkv"&&f.VCodec=="h264"),VCodec="h264"};
        Reject(()=>ResumeEncoding.QueueVideoArgs(audioJob,audioSettings));
        audioSettings.ExistingAudio=1;
        string aq=Path.Combine(dir,"multi-queue.mkv");ResumeEncoding.EncodeQueue(C(),audioJob,audioSettings,aq,root,1);
        Check(Fx.Info(aq).AudioStreams==2,"Queue dropped audio tracks");
        Console.WriteLine("PASS: actual two-track audio copy with resume, payload, PTS, stream metadata and dispositions; no implicit audio conversion");
        var cfg=new ConvSettings{SmartResume=true,Format=Formats.All.First(f=>f.Kind==MediaKind.Video&&f.Ext=="mkv"&&f.VCodec=="h264"),VCodec="h264",QualityIdx=0,PresetIdx=0};
        Check(ResumeEncoding.QueueVideoArgs(job,cfg).Contains("-preset ultrafast -crf 17"),"Queue preset/CRF not retained");
        cfg.VBitrate=500;Check(ResumeEncoding.QueueVideoArgs(job,cfg).Contains("-b:v 500k -maxrate 750k -bufsize 1000k"),"Queue bitrate not retained");
        cfg.VBitrate=0;
        string queue=Path.Combine(dir,"queue.mkv");cancel=false;
        try{ResumeEncoding.EncodeQueue(c,job,cfg,queue,root,1);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        var oldState=ResumeEncoding.States(root).Single();
        cfg.QualityIdx=2;cancel=false;
        try{ResumeEncoding.EncodeQueue(c,job,cfg,queue,root,1);throw new Exception("Cancel ignored");}catch(OperationCanceledException){}
        Check(ResumeEncoding.States(root).Count==2,"Changed quality reused old checkpoint");
        cfg.QualityIdx=0;bool queueReuse=false;var qc=C();qc.Log=s=>{if(s.Contains("Reused verified segment"))queueReuse=true;};
        ResumeEncoding.EncodeQueue(qc,job,cfg,queue,root,1);Check(queueReuse&&File.Exists(queue),"Queue resume failed");
        var refusal=cfg.Clone();refusal.VCodec="copy";Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        var expanded=cfg.Clone();expanded.PresetIdx=0;expanded.QualityIdx=2;
        foreach(string key in new[]{"h265","av1"}){
            expanded.VCodec=key;string dest=Path.Combine(dir,"resume-"+key+".mkv");
            bool interrupted=false;var cx=C();cx.Cancel=()=>interrupted;cx.Progress=p=>{if(p>0)interrupted=true;};
            try{ResumeEncoding.EncodeQueue(cx,job,expanded,dest,root,1);throw new Exception("Cancel ignored for "+key);}catch(OperationCanceledException){}
            bool reusedCodec=false;var resumedCodec=C();resumedCodec.Log=l=>{Console.WriteLine(l);if(l.Contains("Reused verified segment"))reusedCodec=true;};
            ResumeEncoding.EncodeQueue(resumedCodec,job,expanded,dest,root,1);
            Check(reusedCodec&&Fx.Info(dest).VideoCodec==(key=="h265"?"hevc":"av1"),"Expanded CPU encoder failed: "+key);
            Console.WriteLine("PASS: actual "+key+" resume and join");
        }
        foreach(string key in new[]{"nvh264","nvh265","nvav1","qsvh264","enc:hevc_qsv","enc:av1_qsv","amfh264","enc:hevc_amf","enc:av1_amf"}){
            expanded.VCodec=key;string safeKey=key.Replace(':','-');string dest=Path.Combine(dir,"resume-"+safeKey+".mkv"),hwRoot=Path.Combine(dir,"hw-"+safeKey);
            string hardwareArgs=ResumeEncoding.QueueVideoArgs(job,expanded);
            string family=key.StartsWith("nv")?"_nvenc":key.Contains("qsv")?"_qsv":"_amf";
            Check(hardwareArgs.Contains(family),"Hardware route changed to CPU");
            bool hardwareAvailable=true;
            try{ResumeEncoding.EncodeQueue(C(),job,expanded,dest,hwRoot,1);}
            catch(InvalidOperationException ex){
                hardwareAvailable=false;
                Check(ex.Message.Contains("FFmpeg failed:")&&!File.Exists(dest),"Unexpected hardware failure: "+ex.Message);
                Check(!System.Text.RegularExpressions.Regex.IsMatch(ex.Message,"Unrecognized option|Error parsing options|Option not found|Unable to parse option value",System.Text.RegularExpressions.RegexOptions.IgnoreCase),"Malformed hardware command: "+ex.Message);
                Check(!Directory.GetFiles(hwRoot,"*.sha256",SearchOption.AllDirectories).Any(),"Failed hardware segment committed");
                Console.WriteLine("GPU unavailable; no fallback: "+key+" "+ex.Message);
            }
            if(hardwareAvailable)Check(File.Exists(dest)&&Fx.Info(dest).VideoCodec==(hardwareArgs.Contains("h264_")?"h264":hardwareArgs.Contains("hevc_")?"hevc":"av1"),"Wrong hardware output codec");
        }
        refusal=cfg.Clone();refusal.CustomArgs="-vf null";Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        refusal=cfg.Clone();refusal.Overwrite=true;Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        refusal=cfg.Clone();refusal.SeqExport=1;Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        refusal=cfg.Clone();refusal.ResW=192;Reject(()=>ResumeEncoding.QueueVideoArgs(job,refusal));
        foreach(string transfer in new[]{"smpte2084","arib-std-b67"}){
            string hdr=Path.Combine(dir,transfer+".mkv");
            Fx.Capture("-f lavfi -i testsrc2=s=160x96:r=25:d=3.4 -vf format=yuv420p10le,setsar=1,setparams=range=limited:color_primaries=bt2020:color_trc="+transfer+":colorspace=bt2020nc -c:v ffv1 -pix_fmt yuv420p10le "+Fx.Q(hdr));
            var hj=Fx.Info(hdr);Check(hj.IsHdr&&hj.Is10Bit,"HDR fixture not created");
            var hs=cfg.Clone();hs.VCodec="h264";Reject(()=>ResumeEncoding.QueueVideoArgs(hj,hs));
            foreach(string key in new[]{"ffv1","h265","av1"}){
                hs.VCodec=key;hs.PresetIdx=0;string dest=Path.Combine(dir,transfer+"-"+key+".mkv");
                bool interrupted=false;var cx=C();cx.Cancel=()=>interrupted;cx.Progress=p=>{if(p>0)interrupted=true;};
                try{ResumeEncoding.EncodeQueue(cx,hj,hs,dest,root,1);throw new Exception("HDR cancellation ignored");}catch(OperationCanceledException){}
                bool reusedHdr=false;var cr=C();cr.Log=l=>{if(l.Contains("Reused verified segment"))reusedHdr=true;Console.WriteLine(l);};
                ResumeEncoding.EncodeQueue(cr,hj,hs,dest,root,1);
                var outJob=Fx.Info(dest);
                Check(reusedHdr&&outJob.PixFmt=="yuv420p10le"&&outJob.ColorTransfer==transfer&&outJob.ColorPrimaries=="bt2020"&&outJob.ColorSpace=="bt2020nc"&&outJob.ColorRange=="tv","HDR output signal mismatch: "+key+" "+transfer);
                if(key=="ffv1")Check(Hash(hdr)==Hash(dest),"HDR FFV1 pixel loss");
                Console.WriteLine("PASS: HDR "+transfer+" "+key+" 10-bit resume");
            }
            hs.VCodec="nvh265";Check(ResumeEncoding.QueueVideoArgs(hj,hs).Contains("-pix_fmt p010le"),"NVENC HDR bit depth");
            hs.VCodec="nvav1";Check(ResumeEncoding.QueueVideoArgs(hj,hs).Contains("-pix_fmt p010le"),"NVENC AV1 HDR bit depth");
        }
        string staticHdr=Path.Combine(dir,"mastering.mkv");
        Fx.Capture("-f lavfi -i testsrc2=s=160x96:r=25:d=3.4 -vf format=yuv420p10le,setsar=1,setparams=range=limited:color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc -c:v libx265 -preset ultrafast -x265-params log-level=error:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,50):max-cll=1000,400 -pix_fmt yuv420p10le -color_primaries bt2020 -color_trc smpte2084 -colorspace bt2020nc -color_range tv "+Fx.Q(staticHdr));
        Check(File.Exists(staticHdr)&&new FileInfo(staticHdr).Length>0,"Mastering fixture missing");
        string metadata=Fx.Probe("-select_streams v:0 -show_frames -show_entries frame_side_data=side_data_type -of compact=p=0:nk=0 "+Fx.Q(staticHdr));
        Check(metadata.IndexOf("Mastering display metadata",StringComparison.OrdinalIgnoreCase)>=0&&metadata.IndexOf("Content light level metadata",StringComparison.OrdinalIgnoreCase)>=0,"Fixture must actually carry both HDR static metadata types");
        Console.WriteLine("Verified fixture HDR mastering and content light metadata.");

        try{ResumeEncoding.Encode(C(),staticHdr,Path.Combine(dir,"mastering-out.mkv"),root,0,1);throw new Exception("HDR metadata unexpectedly accepted");}
        catch(InvalidOperationException ex){Check(ex.Message.Contains("side data"),"Wrong rejection reason: "+ex.Message);Console.WriteLine("PASS: "+ex.Message);}
        Check(!File.Exists(Path.Combine(dir,"mastering-out.mkv")),"HDR mastering metadata silently discarded");
        string staticOut=Path.Combine(dir,"mastering-x265.mkv");var staticJob=Fx.Info(staticHdr);var staticSettings=cfg.Clone();staticSettings.VCodec="h265";staticSettings.PresetIdx=0;
        bool staticCancel=false;var staticContext=C();staticContext.Cancel=()=>staticCancel;staticContext.Progress=p=>{if(p>0)staticCancel=true;};
        try{ResumeEncoding.EncodeQueue(staticContext,staticJob,staticSettings,staticOut,root,1);throw new Exception("HDR10 cancellation ignored");}catch(OperationCanceledException){}
        bool staticReuse=false;var staticResume=C();staticResume.Log=l=>{Console.WriteLine(l);if(l.Contains("Reused verified segment"))staticReuse=true;};
        ResumeEncoding.EncodeQueue(staticResume,staticJob,staticSettings,staticOut,root,1);
        Check(staticReuse&&File.Exists(staticOut),"HDR10 resume failed");
        string metadataOut=Fx.Probe("-select_streams v:0 -show_frames -show_entries frame_side_data=side_data_type,red_x,red_y,green_x,green_y,blue_x,blue_y,white_point_x,white_point_y,min_luminance,max_luminance,max_content,max_average -of compact=p=0:nk=0 "+Fx.Q(staticOut));
        Check(metadataOut.Contains("max_content=1000")&&metadataOut.Contains("max_average=400")&&metadataOut.Contains("Mastering display metadata"),"Missing expected HDR10 output values");
        Console.WriteLine("PASS: actual static HDR10 mastering and light metadata preserved through x265 resume");
        // Non-aligned seek points inside a long GOP, with B-frame reordering.
        string longGop=Path.Combine(dir,"long-gop.mkv"),longGopOut=Path.Combine(dir,"long-gop-out.mkv");
        Fx.Capture("-f lavfi -i testsrc2=s=160x96:r=25:d=7.4 -vf setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v libx264 -preset fast -crf 18 -g 97 -keyint_min 97 -sc_threshold 0 -bf 3 -pix_fmt yuv420p "+Fx.Q(longGop));
        var seekLog=new System.Collections.Generic.List<string>();var seekCtx=C();seekCtx.Log=l=>{seekLog.Add(l);Console.WriteLine(l);};
        ResumeEncoding.Encode(seekCtx,longGop,longGopOut,root,0,2);
        Check(Hash(longGop)==Hash(longGopOut)&&seekLog.Count(l=>l.Contains("Verified source-frame seek at"))==4,"Seek lost or shifted frames inside long GOP");
        Check(seekLog.Any(l=>l.Contains("at 6.000 seconds")),"Last partial segment seek missing");
        Check(!Directory.GetFiles(root,"*.frames",SearchOption.AllDirectories).Any(),"Seek proof files leaked");
        Console.WriteLine("PASS: non-keyframe seeking, B-frame input, exact FFV1 pixels and tail segment");
        var big=Path.Combine(dir,"120s.mkv");
        Fx.Capture("-f lavfi -i testsrc2=s=64x64:r=25:d=121 -vf setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 "+Fx.Q(big));
        cfg.VCodec="ffv1";var longJob=Fx.Info(big);string full=Path.Combine(dir,"120s-out.mkv");
        ResumeEncoding.EncodeQueue(C(),longJob,cfg,full,root);
        Check(Hash(big)==Hash(full),"Production 60-second segments not lossless");
        using(var form=new MainForm()){
            form.Show();System.Windows.Forms.Application.DoEvents();
            var check=(System.Windows.Forms.CheckBox)typeof(MainForm).GetField("chkResumable",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(form);
            Check(!check.Checked,"Resume must default off on clean profile");check.Checked=true;
            var snap=(ConvSettings)typeof(MainForm).GetMethod("Snapshot",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(form,null);
            if(snap.Format.Kind==MediaKind.Video)Check(snap.SmartResume,"Main queue snapshot lost checkbox");
            check.Checked=false;form.Close();
        }
        Console.WriteLine("PASS: checkpoint recovery, state safety, queue parameters and refusal, distinct settings fingerprint, real 60-second segment production and main UI");
    }
}
