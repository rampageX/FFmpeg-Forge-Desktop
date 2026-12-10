using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class LocalWatchSmoke
{
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    [STAThread] static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string root=args[1],input=Path.Combine(root,"Watch & (in)"),output=Path.Combine(root,"Converted");
        Directory.CreateDirectory(input);Directory.CreateDirectory(output);
        string src=Path.Combine(root,"sample.mkv"),err;
        Check(Fx.Run("-f lavfi -i testsrc2=size=160x144:rate=25:duration=1 -f lavfi -i sine=frequency=440:sample_rate=48000:duration=1 -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a pcm_s16le "+Fx.Q(src),1,null,null,()=>false,out err)==0,"Fixture: "+err);
        string old=Path.Combine(input,"old.mkv");File.Copy(src,old);
        var rule=new LocalWatchRule{Folder=input,Destination=output,Preset="mkv",Enabled=true};
        var scan=new LocalWatchScan(rule);Check(scan.Scan().Count==0,"Existing file was scheduled");
        string fresh=Path.Combine(input,"New & (media).mkv");File.Copy(src,fresh);
        Check(scan.Scan().Count==0&&scan.Scan().Count==0&&scan.Scan().Count==0,"Unstable input scheduled");
        Check(scan.Scan().Single()==fresh,"Stable input not scheduled");
        scan.Mark(fresh);Check(scan.Scan().Count==0,"Duplicate schedule");
        string dst=LocalQuickConvert.ConvertFile(fresh,output,"mkv",Console.WriteLine,()=>false);
        var info=Fx.Info(dst);Check(info.Probed&&info.VideoCodec=="ffv1"&&info.AudioCodec=="flac","Quick output format");
        string ha="-map 0:v:0 -c:v rawvideo -threads 1 -f hash -hash sha256 -";
        string hash=Fx.Capture("-loglevel error -i "+Fx.Q(fresh)+" "+ha).Trim();
        Check(hash.StartsWith("SHA256=")&&hash==Fx.Capture("-loglevel error -i "+Fx.Q(dst)+" "+ha).Trim(),"Lossless quick pixels");
        try{LocalQuickConvert.ConvertFile(fresh,output,"mkv",null,()=>false);throw new Exception("Overwrite accepted");}catch(InvalidOperationException){}
        foreach(string key in new[]{"mov","prores"}){
            string movieInput=fresh;int expectedWidth=160;
            if(key=="prores"){
                movieInput=Path.Combine(root,"ProRes input.mkv");expectedWidth=320;
                Check(Fx.Run("-i "+Fx.Q(fresh)+" -map 0:v:0 -map 0:a:0 -vf scale=320:144,setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 -pix_fmt yuv420p -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a copy "+Fx.Q(movieInput),1,null,null,()=>false,out err)==0,"ProRes input fixture: "+err);
            }
            string movie=LocalQuickConvert.ConvertFile(movieInput,output,key,Console.WriteLine,()=>false);
            var mi=Fx.Info(movie);Check(mi.Probed&&mi.VideoCodec==(key=="mov"?"h264":"prores")&&mi.Width==expectedWidth&&mi.Height==144&&Math.Abs(mi.Duration-1)<0.08,"Quick MOV route "+key);
        }
        string professional=Path.Combine(root,"ProRes input.mkv");
        string[] proKeys={"prores-proxy","prores-lt","prores-std","dnxhr-lb","dnxhr-sq","dnxhr-hq","dnxhr-hqx","dnxhr-444"};
        string[] proProfiles={"Proxy","LT","Standard","DNXHR LB","DNXHR SQ","DNXHR HQ","DNXHR HQX","DNXHR 444"};
        foreach(string key in proKeys){
            string file=LocalQuickConvert.ConvertFile(professional,output,key,Console.WriteLine,()=>false);
            var mi=Fx.Info(file);
            string inv=Fx.Probe("-select_streams v:0 -show_entries stream=profile -of csv=p=0 "+Fx.Q(file)).Trim();
            Check(mi.Probed&&mi.VideoCodec==(key.StartsWith("prores")?"prores":"dnxhd")&&mi.AudioCodec=="pcm_s24le"&&mi.Width==320&&mi.Height==144&&String.Equals(inv,proProfiles[Array.IndexOf(proKeys,key)],StringComparison.OrdinalIgnoreCase),"Quick professional "+key+" "+inv);
        }
        foreach(string key in new[]{"mkv-h264","mkv-hevc","mkv-av1","webm-av1"}){
            string file=LocalQuickConvert.ConvertFile(fresh,output,key,Console.WriteLine,()=>false);
            var mi=Fx.Info(file);
            Check(mi.Probed&&mi.VideoCodec==(key=="mkv-h264"?"h264":key=="mkv-hevc"?"hevc":"av1")&&mi.AudioCodec==(key=="webm-av1"?"opus":"aac")&&mi.Width==160&&mi.Height==144,"Quick delivery "+key);
        }
        Console.WriteLine("PASS: actual eight additional QuickConvert professional profiles, MKV H.264/HEVC/AV1 and WebM AV1");
        string gifInput=Path.Combine(root,"ProRes input.mkv");
        string gif=LocalQuickConvert.ConvertFile(gifInput,output,"gif",Console.WriteLine,()=>false);
        var gi=Fx.Info(gif);Check(gi.Probed&&gi.VideoCodec=="gif"&&!gi.HasAudio&&gi.Width==320&&gi.Height==144&&Math.Abs(gi.Duration-1)<0.11,"Quick GIF route");
        try{LocalQuickConvert.ConvertFile(gifInput,output,"gif",null,()=>false);throw new Exception("GIF overwrite accepted");}catch(InvalidOperationException){}
        Console.WriteLine("PASS: actual QuickConvert MOV H.264, MOV ProRes HQ and full short GIF preset");
        string wav=Path.Combine(root,"audio.wav");
        Check(Fx.Run("-f lavfi -i sine=frequency=880:sample_rate=48000:duration=1 -c:a pcm_s24le "+Fx.Q(wav),1,null,null,()=>false,out err)==0,"Audio fixture");
        string flac=LocalQuickConvert.ConvertFile(wav,output,"flac",Console.WriteLine,()=>false);
        Check(Fx.Info(flac).AudioCodec=="flac","Audio quick output");
        string pcm16=LocalQuickConvert.ConvertFile(wav,output,"wav16",Console.WriteLine,()=>false);
        Check(Fx.Info(pcm16).AudioCodec=="pcm_s16le","Explicit PCM16 quick preset");
        using(var service=new LocalWatchFolders(Path.Combine(root,"rules.tsv"),()=>true,Console.WriteLine)){
            service.Configure(new[]{rule});
            Check(service.Rules.Length==1,"Save rules");
            try{service.Configure(new[]{new LocalWatchRule{Folder=input,Destination=input,Preset="mkv",Enabled=true}});throw new Exception("Loop accepted");}catch(InvalidOperationException){}
        }
        using(var service=new LocalWatchFolders(Path.Combine(root,"rules.tsv"),()=>true,Console.WriteLine))Check(service.Rules.Length==1&&service.Rules[0].Enabled,"Reload rules");
        string opaque=Path.Combine(root,"Opaque & (image).png"),alpha=Path.Combine(root,"Alpha.png");
        Check(Fx.Run("-f lavfi -i testsrc2=size=160x144:rate=1 -frames:v 1 -c:v png -pix_fmt rgb24 -f image2 -update 1 "+Fx.Q(opaque),1,null,null,()=>false,out err)==0,"Opaque image fixture: "+err);
        Check(Fx.Run("-f lavfi -i "+Fx.Q("color=red@0.5:size=160x144:rate=1,format=rgba")+" -frames:v 1 -c:v png -pix_fmt rgba -f image2 -update 1 "+Fx.Q(alpha),1,null,null,()=>false,out err)==0,"Alpha fixture: "+err);
        foreach(string kind in new[]{"png","jpg","webp","avif"})Check(File.Exists(LocalQuickConvert.ConvertFile(opaque,output,kind,Console.WriteLine,()=>false)),"Quick image missing "+kind);
        foreach(string kind in new[]{"png","webp"}){
            string converted=LocalQuickConvert.ConvertFile(alpha,output,kind,Console.WriteLine,()=>false);
            string arg="-map 0:v:0 -c:v rawvideo -threads 1 -pix_fmt rgba -f hash -hash sha256 -";
            string sourceHash=Fx.Capture("-loglevel error -i "+Fx.Q(alpha)+" "+arg).Trim();
            Check(sourceHash.StartsWith("SHA256=")&&sourceHash==Fx.Capture("-loglevel error -i "+Fx.Q(converted)+" "+arg).Trim(),"Alpha image pixels changed: "+kind);
        }
        try{LocalQuickConvert.ConvertFile(alpha,output,"jpg",null,()=>false);throw new Exception("Alpha dropped");}catch(InvalidOperationException){}
        string animated=Path.Combine(root,"Animated.png");
        Check(Fx.Run("-f lavfi -i testsrc2=size=160x144:rate=2:duration=1 -c:v apng -f apng "+Fx.Q(animated),1,null,null,()=>false,out err)==0,"APNG fixture: "+err);
        try{LocalQuickConvert.ConvertFile(animated,output,"png",null,()=>false);throw new Exception("Animation silently discarded");}catch(InvalidOperationException){}
        Console.WriteLine("PASS: four still-image presets, native RGBA PNG/WebP pixel hashes, alpha and animation refusal");
        string sp,sk;
        Check(LocalQuickShell.Parse(new[]{LocalQuickShell.Activation,"mkv",fresh},out sp,out sk)&&sp==fresh&&sk=="mkv","GUI shell activation parse");
        Check(!LocalQuickShell.Parse(new[]{fresh},out sp,out sk),"Ordinary GUI file arguments changed");
        Check(LocalQuickShell.Parse(new[]{LocalQuickShell.Activation,"group-professional",fresh},out sp,out sk)&&sk=="group-professional","Professional group activation");
        Check(LocalQuickShell.DialogProfiles(sk).Length==9&&LocalQuickShell.DialogProfiles(sk).All(p=>p.Key.StartsWith("prores")||p.Key.StartsWith("dnxhr")),"Professional group inventory");
        Check(LocalQuickShell.Parse(new[]{LocalQuickShell.Activation,"group-video",fresh},out sp,out sk)&&LocalQuickShell.DialogProfiles(sk).Length==LocalQuickConvert.Profiles.Count(p=>p.Kind==MediaKind.Video),"All-video group activation");
        try{LocalQuickShell.Parse(new[]{LocalQuickShell.Activation,"group-video",wav},out sp,out sk);throw new Exception("Audio admitted to video chooser");}catch(InvalidOperationException){}
        try{LocalQuickShell.Parse(new[]{LocalQuickShell.Activation,"flac",fresh},out sp,out sk);throw new Exception("Wrong source type accepted");}catch(InvalidOperationException){}
        string reg=@"Software\FFmpegForgeLite\Test\"+Guid.NewGuid().ToString("N");
        try{
            using(var registry=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(reg)){
                string exe=Path.Combine(root,"FFmpegForge.exe");
                LocalQuickShell.Install(registry,exe);
                using(var command=registry.OpenSubKey(@".mkv\shell\FFmpegForgeLite.Quick\shell\ForgeLite.mkv\command"))
                    Check(command!=null&&(string)command.GetValue("")=="\""+exe+"\" "+LocalQuickShell.Activation+" mkv \"%1\"","Explorer command quoting");
                using(var menu=registry.OpenSubKey(@".mkv\shell\FFmpegForgeLite.Quick\shell")){
                    Check(menu.GetSubKeyNames().Length<=16&&menu.GetSubKeyNames().Contains("ForgeLite.group-professional")&&menu.GetSubKeyNames().Contains("ForgeLite.group-video"),"Bounded Explorer entries");
                    using(var cmd=menu.OpenSubKey(@"ForgeLite.group-professional\command"))
                        Check((string)cmd.GetValue("")=="\""+exe+"\" "+LocalQuickShell.Activation+" group-professional \"%1\"","Group activation quoting");
                }
                using(var other=registry.CreateSubKey(@".mkv\shell\ForeignVerb"))other.SetValue("","Do not touch");
                LocalQuickShell.Install(registry,exe);LocalQuickShell.Remove(registry);
                using(var other=registry.OpenSubKey(@".mkv\shell\ForeignVerb"))Check(other!=null&&(string)other.GetValue("")=="Do not touch","Unowned verb modified");
                using(var own=registry.OpenSubKey(@".mkv\shell\FFmpegForgeLite.Quick"))Check(own==null,"Owned menu not removed");
                using(var foreign=registry.CreateSubKey(@".png\shell\FFmpegForgeLite.Quick"))foreign.SetValue("","Foreign");
                try{LocalQuickShell.Install(registry,exe);throw new Exception("Foreign menu overwritten");}catch(InvalidOperationException){}
            }
        }finally{Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(reg,false);}
        using(var service=new LocalWatchFolders(Path.Combine(root,"rules.tsv"),()=>true,Console.WriteLine))
        using(var second=new LocalWatchFolders(Path.Combine(root,"rules.tsv"),()=>true,Console.WriteLine))
            Check(service.CanEditRules&&!second.CanEditRules,"Watch rule lease did not exclude another instance");
        string autoIn=Path.Combine(root,"Automatic input"),autoOut=Path.Combine(root,"Automatic output");
        Directory.CreateDirectory(autoIn);Directory.CreateDirectory(autoOut);
        string autoFile=Path.Combine(autoIn,"Auto & (drop).mkv"),expected=Path.Combine(autoOut,"Auto & (drop) (quick mkv).mkv");
        bool allowAuto=false;
        var autoLogs=new System.Collections.Generic.List<string>();
        using(var service=new LocalWatchFolders(Path.Combine(root,"automatic.tsv"),()=>true,x=>{lock(autoLogs)autoLogs.Add(x);Console.WriteLine(x);},()=>allowAuto)){
            service.Configure(new[]{new LocalWatchRule{Folder=autoIn,Destination=autoOut,Preset="mkv",Enabled=true}});
            File.Copy(src,autoFile);
            var sw=System.Diagnostics.Stopwatch.StartNew();
            while(sw.ElapsedMilliseconds<1500){System.Windows.Forms.Application.DoEvents();System.Threading.Thread.Sleep(30);}
            Check(!service.Busy&&!File.Exists(expected),"Automatic processing ignored pause gate");
            allowAuto=true;sw.Restart();
            while(sw.ElapsedMilliseconds<30000&&(!File.Exists(expected)||service.Busy)){System.Windows.Forms.Application.DoEvents();System.Threading.Thread.Sleep(30);}
            Check(File.Exists(expected)&&!service.Busy,"Actual GUI timer did not dispatch watch conversion");
            sw.Restart();
            while(sw.ElapsedMilliseconds<1500){System.Windows.Forms.Application.DoEvents();System.Threading.Thread.Sleep(30);}
            lock(autoLogs)Check(autoLogs.Count(x=>x.StartsWith("Local quick conversion:"))==1,"Automatic task duplicated");
        }
        Check(hash==Fx.Capture("-loglevel error -i "+Fx.Q(expected)+" "+ha).Trim(),"Automatic watch pixels changed");
        string editIn=Path.Combine(root,"Edit pending input"),editOut=Path.Combine(root,"Edit pending output"),otherIn=Path.Combine(root,"Other watch input"),otherOut=Path.Combine(root,"Other watch output");
        foreach(string dir in new[]{editIn,editOut,otherIn,otherOut})Directory.CreateDirectory(dir);
        var firstRule=new LocalWatchRule{Folder=editIn,Destination=editOut,Preset="mkv",Enabled=true};
        var secondRule=new LocalWatchRule{Folder=otherIn,Destination=otherOut,Preset="mkv",Enabled=false};
        string editFile=Path.Combine(editIn,"Pending.mkv"),editExpected=Path.Combine(editOut,"Pending (quick mkv).mkv");
        string cfg=Path.Combine(root,"edit rules.tsv");bool gate=false;
        using(var service=new LocalWatchFolders(cfg,()=>true,Console.WriteLine,()=>gate)){
            service.Configure(new[]{firstRule});File.Copy(src,editFile);
            service.Configure(new[]{firstRule,secondRule}); // must not baseline unchanged pending input
            using(var dialog=new LocalWatchRuleForm(secondRule)){dialog.Show();System.Windows.Forms.Application.DoEvents();dialog.Close();}
            gate=true;var timer=System.Diagnostics.Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<30000&&(!File.Exists(editExpected)||service.Busy)){System.Windows.Forms.Application.DoEvents();System.Threading.Thread.Sleep(30);}
            Check(File.Exists(editExpected)&&!service.Busy,"Unchanged rule lost pending input after edit");
            gate=false;var changed=service.Rules;changed[1].Preset="hevc";changed[1].Enabled=true;
            service.Configure(changed);Check(service.Rules[1].Enabled&&service.Rules[1].Preset=="hevc","Edited rule did not update");
        }
        using(var service=new LocalWatchFolders(cfg,()=>false,Console.WriteLine))Check(service.Rules.Length==2&&service.Rules[1].Enabled&&service.Rules[1].Preset=="hevc","Edited rule not persisted");
        Console.WriteLine("PASS: actual watch rule editor form, edited config reload and unchanged pending file survives adding another rule");
        Console.WriteLine("PASS: actual GUI timer watch dispatch, pause gate and no duplicate output");
        using(var service=new LocalWatchFolders(Path.Combine(root,"group dialog.tsv"),()=>false,Console.WriteLine))
        using(var dialog=new LocalWatchForm(service,fresh,"group-professional")){
            dialog.Show();System.Windows.Forms.Application.DoEvents();
            var field=typeof(LocalWatchForm).GetField("profiles",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            var combo=(System.Windows.Forms.ComboBox)field.GetValue(dialog);
            Check(combo.Items.Count==9&&combo.SelectedIndex>=0,"Actual professional group form inventory");dialog.Close();
        }
        Console.WriteLine("PASS: bounded Explorer shortcut menu, professional group form and all-video access");
        Console.WriteLine("PASS: per-user Explorer menu registration, GUI activation, ownership and watch lease");
        Check(QuickStudio.Profiles.Length==25&&QuickStudio.SizesFor("studio-h263").Length==5&&QuickStudio.SizesFor("studio-dnxhd").Length==2,"Mastering inventory");
        Check(QuickStudio.Profiles.Count(p=>QuickStudio.SizesFor(p.Key).Any(z=>z.Key=="32k"))==3,"32K PNG-only limit");
        int mw,mh,fw,fh;QuickStudio.Geometry("studio-h264-10","720",144,160,out mw,out mh,out fw,out fh);
        Check(mw==720&&mh==1280&&fw==720&&fh==800,"Portrait video frame and fit");
        QuickStudio.Geometry("studio-png16","720",160,144,out mw,out mh,out fw,out fh);
        Check(mw==800&&mh==720,"Still fit without padding");
        using(var dialog=new QuickStudioSizeForm("studio-h264-10")){dialog.Show();System.Windows.Forms.Application.DoEvents();Check(dialog.SizeKey=="src"&&dialog.ModelKey=="lanczos","Actual size chooser");dialog.Close();}
        foreach(string key in new[]{"studio-av1","studio-hevc422","studio-hevc444","studio-huffyuv","studio-magicyuv","studio-dnxhr","studio-dnxhr444"}){
            string file=QuickStudio.Convert(professional,output,key,"src","lanczos",Console.WriteLine,()=>false);
            Check(File.Exists(file),"Mastering codec "+key);
        }
        string cif=QuickStudio.Convert(professional,output,"studio-h263","qcif","lanczos",Console.WriteLine,()=>false);
        Check(Fx.Info(cif).Width==176&&Fx.Info(cif).Height==144,"CIF mastering geometry");
        string resized=QuickStudio.Convert(professional,output,"studio-hevc422","720","lanczos",Console.WriteLine,()=>false);
        Check(Fx.Info(resized).Width==1280&&Fx.Info(resized).Height==720,"Video master frame");
        foreach(string key in new[]{"studio-seqpng","studio-seqjpg"}){
            string folder=QuickStudio.Convert(professional,output,key,"src","lanczos",Console.WriteLine,()=>false);
            Check(Directory.GetFiles(folder).Length==25,"Mastering sequence "+key);
        }
        string dnx=QuickStudio.Convert(professional,output,"studio-dnxhd","1080","lanczos",Console.WriteLine,()=>false);
        Check(Fx.Info(dnx).VideoCodec=="dnxhd"&&Fx.Info(dnx).Width==1920&&Fx.Info(dnx).Height==1080,"DNxHD 10-bit output");
        string encoders=Fx.Capture("-encoders",30000);
        if(encoders.Contains("libvvenc")){
            string vvc=QuickStudio.Convert(professional,output,"studio-h266","src","lanczos",Console.WriteLine,()=>false);
            Check(Fx.Info(vvc).VideoCodec=="vvc","VVC output");
        }else{
            try{QuickStudio.Convert(professional,output,"studio-h266","src","lanczos",Console.WriteLine,()=>false);throw new Exception("Missing VVC encoder silently substituted");}catch(InvalidOperationException){}
            Console.WriteLine("VVC encoder unavailable in pinned fixture; explicit refusal verified");
        }
        string[] gpuPresets={"studio-h264-8","studio-h264-10","studio-h265-8","studio-h265-10","studio-prores-hq","studio-prores-xq","studio-ffv1","studio-avif","studio-heic"};
        Check(QuickStudio.Profiles.Count(p=>QuickStudio.GpuFamily(p.Key)!=null)==gpuPresets.Length&&gpuPresets.All(k=>QuickStudio.GpuFamily(k)!=null),"Pinned GPU family mapping");
        var hw=GpuEncoders.Find("h264-10",0);
        if(hw==null){
            bool refused=false;try{QuickStudio.Convert(professional,output,"studio-h264-10","src","lanczos",Console.WriteLine,()=>false);}catch(InvalidOperationException ex){refused=ex.Message.Contains("No CPU fallback");}
            Check(refused,"GPU-only preset silently fell back to software");
            Console.WriteLine("PASS: unavailable 10-bit H.264 GPU explicitly refused; physical GPU routes remain P14");
        }else{
            string result=QuickStudio.Convert(professional,output,"studio-h264-10","src","lanczos",Console.WriteLine,()=>false);
            Check(Fx.Info(result).VideoCodec=="h264"&&Fx.Info(result).PixFmt=="yuv420p10le","Actual GPU mastering output");
        }
        string png16=QuickStudio.Convert(alpha,output,"studio-png16","src","lanczos",Console.WriteLine,()=>false);
        Check(File.ReadAllBytes(png16)[24]==16&&File.ReadAllBytes(png16)[25]==6,"PNG16 alpha");
        string scaled=QuickStudio.Convert(opaque,output,"studio-png8","720","bicubic",Console.WriteLine,()=>false);
        Check(Fx.Info(scaled).Width==800&&Fx.Info(scaled).Height==720,"Image mastering fit");
        string hugeSmall=Path.Combine(output,"streaming-writer-test.png"),hugeError;
        int hugeCode=Huge32K.Run("-hide_banner -nostdin -v error -f lavfi -i color=red:size=16x16:rate=1 -frames:v 1 -f rawvideo -pix_fmt rgb24 pipe:1",16,16,3,false,hugeSmall,false,1,null,()=>false,out hugeError);
        Check(hugeCode==0&&Fx.Info(hugeSmall).Width==32&&Fx.Info(hugeSmall).Height==32,"Pinned 32K writer small fixture: "+hugeError);
        Check(LocalQuickShell.Parse(new[]{LocalQuickShell.Activation,"group-mastering",fresh},out sp,out sk)&&LocalQuickShell.DialogProfiles(sk).Length==19,"Mastering video group");
        Check(LocalQuickShell.Parse(new[]{LocalQuickShell.Activation,"group-image-mastering",opaque},out sp,out sk)&&LocalQuickShell.DialogProfiles(sk).Length==6,"Mastering image group");
        Console.WriteLine("PASS: P11 mastering chooser, codec-specific sizes, actual new codec variants, padded video, fitted image, PNG16 alpha, PNG/JPG sequences and pinned streaming PNG writer");
        Console.WriteLine("PASS: local quick conversion and watch folder stability, duplicate/output loop refusal, lossless pixels, audio output, saved rule reload");
    }
}
