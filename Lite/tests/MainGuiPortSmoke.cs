using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using FFmpegForge;
class MainGuiPortSmoke {
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Run(string a){
        string error;int rc=Fx.Run(a,1,null,Console.WriteLine,()=>false,out error);
        Check(rc==0,"FFmpeg: "+error);
    }
    static string Encode(Job j,OutFormat f,string key,string root){
        var s=new ConvSettings{Format=f,VCodec=key,ACodec="auto",PresetIdx=2};
        string p=Path.Combine(root,"output-"+(key=="auto"?f.VCodec??f.ACodec:key)+"-"+Guid.NewGuid().ToString("N")+"."+f.Ext);
        double expected;string error;string args=CommandBuilder.Build(j,s,p,out expected,out error);
        Check(args!=null,"Build "+f.Label+": "+error);Console.WriteLine(args);
        Check(args.StartsWith("-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats "),"Unexpected main command prefix");
        Run(args.Substring("-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats ".Length));return p;
    }
    [STAThread] static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");string root=args[1];
        string src=Path.Combine(root,"Source & (test).mkv");
        Run("-f lavfi -i testsrc2=size=320x180:rate=25:duration=0.48 -f lavfi -i sine=sample_rate=48000:duration=0.48 -c:v ffv1 -pix_fmt yuv420p -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv -field_order progressive -c:a pcm_s24le -ac 2 "+Fx.Q(src));
        var j=Fx.Info(src);j.Path=src;j.Kind=MediaKind.Video;
        Check(j.Probed&&j.HasVideo&&j.HasAudio,"Source fixture");
        var xdc=Formats.All.Single(f=>f.VCodec=="xdcamhd422");
        string x=Encode(j,xdc,"auto",root);var xi=Fx.Info(x);
        Check(xi.VideoCodec=="mpeg2video"&&xi.PixFmt=="yuv422p"&&xi.Width==1920&&xi.Height==1080&&xi.AudioCodec=="pcm_s24le"&&xi.AudioRate==48000,"XDCAM format");
        foreach(var f in Formats.All.Where(f=>f.Ext=="mxf"&&(f.VCodec=="dnxhr_hqx"||f.Muxer=="mxf_opatom"))){
            string o=Encode(j,f,"auto",root);var info=Fx.Info(o);
            Check(info.VideoCodec=="dnxhd"&&info.PixFmt==(f.VCodec=="dnxhr_hqx"?"yuv422p10le":"yuv422p")&&info.HasAudio==(f.Muxer!="mxf_opatom"),"MXF profile "+f.Label);
        }
        string h=Encode(j,Formats.All.First(f=>f.Ext=="mp4"&&f.VCodec=="h264"),"h265bd10",root);
        Check(Fx.Info(h).VideoCodec=="hevc"&&Fx.Info(h).PixFmt=="yuv420p10le","Mastering HEVC main");
        foreach(var f in Formats.All.Where(f=>f.ACodec=="mlp")){
            string o=Encode(j,f,"auto",root);Check(Fx.Info(o).AudioCodec=="mlp","MLP "+f.Ext);
            string hash="-map 0:a:0 -c:a pcm_s24le -f hash -hash sha256 -";
            string orig=Fx.Capture("-v error -i "+Fx.Q(src)+" "+hash).Trim();
            Check(orig.StartsWith("SHA256=")&&orig==Fx.Capture("-v error -i "+Fx.Q(o)+" "+hash).Trim(),"MLP decoded PCM mismatch "+f.Ext);
        }
        string bd=Path.Combine(root,"disc"),stream=Path.Combine(bd,"bdmv","stream");
        Directory.CreateDirectory(stream);Directory.CreateDirectory(Path.Combine(bd,"bdmv","playlist"));
        string clip=Path.Combine(stream,"00001.M2TS");File.WriteAllBytes(clip,new byte[]{0});
        string err;var disc=DiscScanner.Detect(bd,out err);
        Check(disc!=null&&disc.IsBluray&&!disc.Protected&&File.Exists(DiscScanner.ClipPath(disc,"00001")),"Mixed-case disc tree");
        Directory.CreateDirectory(Path.Combine(bd,"aacs"));disc=DiscScanner.Detect(bd,out err);Check(disc.Protected,"Protection detection preserved");
        using(var d=new LocalSettingsSearch(new[]{new LocalSettingsSearch.Hit{Title="Preset",Detail="encoder"},new LocalSettingsSearch.Hit{Title="loudnorm",Detail="loudness",Filter="loudnorm"}})){
            d.Show();Application.DoEvents();var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            ((TextBox)typeof(LocalSettingsSearch).GetField("query",flags).GetValue(d)).Text="loudness";
            var list=(ListBox)typeof(LocalSettingsSearch).GetField("results",flags).GetValue(d);
            Check(list.Items.Count==1&&((LocalSettingsSearch.Hit)list.Items[0]).Filter=="loudnorm","Search selection");d.Close();
        }
        double rate=0; string fpsError;
        int rc=Runner.Run(Runner.FFmpeg,"-hide_banner -nostdin -loglevel error -progress pipe:1 -nostats -re -f lavfi -i testsrc2=size=160x90:rate=25:duration=3.5 -c:v mpeg4 -f null -",3.5,progress=>{},line=>{},()=>false,out fpsError,fps=>{if(fps>0)rate=fps;});
        Check(rc==0&&rate>0,"Actual FFmpeg encoding FPS: "+fpsError);
        string still=Path.Combine(root,"scope.png");
        using(var img=new System.Drawing.Bitmap(32,24)){using(var g=System.Drawing.Graphics.FromImage(img))g.Clear(System.Drawing.Color.Red);img.Save(still,System.Drawing.Imaging.ImageFormat.Png);}
        using(var preview=new PreviewWindow()){
            preview.Show();Application.DoEvents();
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var host=(Panel)typeof(PreviewWindow).GetField("scopeHost",flags).GetValue(preview);
            host.Visible=true;preview.NewJob("Scopes",still,null,null);Application.DoEvents();
            var sc=typeof(PreviewWindow).GetField("scope",flags).GetValue(preview);
            var data=(ushort[])sc.GetType().GetField("Data").GetValue(sc);
            Check(data!=null&&data.Length==32*24*3&&data[0]==65535,"Preview scopes use current image");
            preview.NewJob("Reset",null,null,null);Check(sc.GetType().GetField("Data").GetValue(sc)==null,"Scope reset");preview.Close();
        }
        var common=new ConvSettings{Format=Formats.All.First(f=>f.Ext=="mp4"&&f.VCodec=="h264"),VCodec="h264",ACodec="aac"};
        var locked=new ConvSettings{Format=Formats.All.First(f=>f.Ext=="mka"&&f.ACodec=="mlp"),ACodec="auto"};
        j.OwnSettings=locked;var privateSettings=j.SettingsFor(common);
        Check(privateSettings.Format==locked.Format&&privateSettings.ACodec=="auto","Locked format selection");
        privateSettings.Filters.Add(new FilterEntry{Kind='A',Expr="volume=0.5",Enabled=true});
        Check(locked.Filters.Count==0&&common.Filters.Count==0,"Per-file filter isolation");
        string lockedOut=Path.Combine(root,"locked.mka"),lockedError;double lockedDuration;
        string lockedArgs=CommandBuilder.Build(j,privateSettings,lockedOut,out lockedDuration,out lockedError);
        Check(lockedArgs!=null,"Locked command: "+lockedError);
        Run(lockedArgs.Substring("-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats ".Length));
        Check(Fx.Info(lockedOut).AudioCodec=="mlp"&&!Fx.Info(lockedOut).HasVideo,"Locked format actual output");
        j.OwnSettings=null;var shared=j.SettingsFor(common);
        Check(shared.Format==common.Format&&shared.VCodec=="h264","Common settings restored");
        Console.WriteLine("PASS: per-file format selection, independent filter snapshot, actual MKA output and unlock");
        var repairFormat=Formats.All.First(f=>f.Ext=="mkv"&&f.VCodec=="ffv1");
        string repairSource=Path.Combine(root,"repair-source.mkv");
        Run("-f lavfi -i testsrc2=size=320x240:rate=25:duration=2 -f lavfi -i sine=sample_rate=48000:duration=2 -c:v ffv1 -pix_fmt yuv420p -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv -field_order progressive -c:a pcm_s24le "+Fx.Q(repairSource));
        var repairJob=Fx.Info(repairSource);
        foreach(string name in new[]{"Repair","Dust","ChromaAb","Color"}){
            var rs=new ConvSettings{Format=repairFormat,VCodec="ffv1",ACodec="copy",Restore=new RestoreSettings{Enabled=true,AutoDeint=false,Strength=2}};
            typeof(RestoreSettings).GetField(name).SetValue(rs.Restore,true);
            string ro=Path.Combine(root,"repair-"+name+".mkv"),re;double rd;
            string ra=CommandBuilder.Build(repairJob,rs,ro,out rd,out re);
            Check(ra!=null,"Restoration "+name+": "+re);
            Run(ra.Substring("-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats ".Length));
            Check(Fx.Probe("-count_frames -select_streams v:0 -show_entries stream=nb_read_frames -of default=nw=1 "+Fx.Q(ro)).Contains("nb_read_frames=50"),"Restoration "+name+" frame count");
            string pcmCheck="-map 0:a:0 -c:a pcm_s24le -f hash -hash sha256 -";
            Check(Fx.Capture("-v error -i "+Fx.Q(repairSource)+" "+pcmCheck).Trim()==Fx.Capture("-v error -i "+Fx.Q(ro)+" "+pcmCheck).Trim(),"Restoration "+name+" audio identity");
        }
        Console.WriteLine("PASS: upstream spot repair, dust, chromatic aberration and automatic colour correction actual main exports");
        string subs=Path.Combine(root,"Captions & (test).srt");
        File.WriteAllText(subs,"1\r\n00:00:00,000 --> 00:00:01,000\r\nTEST BURN\r\n");
        string subSource=Path.Combine(root,"text-source.mkv");
        Run("-i "+Fx.Q(src)+" -i "+Fx.Q(subs)+" -map 0:v -map 0:a -map 1:s -c copy "+Fx.Q(subSource));
        var sj=Fx.Info(subSource);sj.Kind=MediaKind.Video;
        Check(sj.SubtitleCodecs.Count==1&&sj.SubtitleCodecs[0]=="subrip","Subtitle probe");
        var meta=new ConvSettings{Format=common.Format,VCodec="h264",ACodec="aac",BurnSubs=0,TimecodeMode=1,StartTimecode="01:02:03:04",MetaTitle="Title & \"quoted\"",MetaAuthor="Author",MetaCopyright="Copyright",MetaComment="Comment"};
        Func<ConvSettings,string,string> output=(settings,path)=>{
            string problem;double seconds;
            string command=CommandBuilder.Build(sj,settings,path,out seconds,out problem);
            Check(command!=null,"Main output: "+problem);
            Run(command.Substring("-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats ".Length));
            return path;
        };
        string tagged=output(meta,Path.Combine(root,"burn-in.mp4"));
        string tags=Fx.Capture("-hide_banner -i "+Fx.Q(tagged)+" -f null -");
        Check(tags.Contains("01:02:03:04")&&tags.Contains("Title & \"quoted\"")&&tags.Contains("Author")&&tags.Contains("Copyright")&&tags.Contains("Comment"),"Timecode and metadata: "+tags);
        var plain=meta.Clone();plain.BurnSubs=-1;plain.TimecodeMode=0;
        string plainFile=output(plain,Path.Combine(root,"plain.mp4"));
        string pixels="-map 0:v:0 -an -f framemd5 -";
        string before=Fx.Capture("-v error -i "+Fx.Q(plainFile)+" "+pixels),after=Fx.Capture("-v error -i "+Fx.Q(tagged)+" "+pixels);
        Check(before.Contains("#format")&&after.Contains("#format")&&before!=after,"Burned picture differs");
        var external=meta.Clone();external.BurnSubs=999;external.BurnSubsFile=subs;
        output(external,Path.Combine(root,"external-burn.mp4"));
        var invalid=meta.Clone();invalid.VCodec="copy";Check(MainOutputOptions.Check(sj,invalid)!=null,"Burn stream copy rejected");
        invalid=meta.Clone();invalid.BurnSubs=3;Check(MainOutputOptions.Check(sj,invalid)!=null,"Missing subtitle rejected");
        var tcJob=Fx.Info(tagged);tcJob.Kind=MediaKind.Video;Check(tcJob.Timecode=="01:02:03:04","Source timecode probe");
        var remove=plain.Clone();remove.TimecodeMode=2;string removed=Path.Combine(root,"removed.mp4"),removeError;double removeDur;
        string removeArgs=CommandBuilder.Build(tcJob,remove,removed,out removeDur,out removeError);Check(removeArgs!=null,removeError);
        Run(removeArgs.Substring("-hide_banner -nostdin -y -loglevel warning -progress pipe:1 -nostats ".Length));
        Check(String.IsNullOrEmpty(Fx.Info(removed).Timecode),"Timecode removed");
        Console.WriteLine("PASS: metadata, actual SMPTE timecode write/remove, embedded and external text subtitle burn");
        bool paused=true,stopped=false,announced=false,passed=false;
        var gate=new System.Threading.Thread(()=>{passed=QueuePauseSignal.Wait(()=>paused,()=>stopped,()=>announced=true);});
        gate.Start();System.Threading.Thread.Sleep(250);Check(announced&&gate.IsAlive,"Queue blocks before next file");paused=false;Check(gate.Join(2000)&&passed,"Queue resumes");
        paused=true;stopped=true;Check(!QueuePauseSignal.Wait(()=>paused,()=>stopped,()=>{}),"Cancel while paused");
        var previewSettings=common.Clone();previewSettings.Filters.Add(new FilterEntry{Kind='V',Expr="negate",Enabled=true});
        string frameRoot=Path.Combine(root,"one-frame");Directory.CreateDirectory(frameRoot);
        string frameBefore=Path.Combine(frameRoot,"before.jpg"),frameAfter=Path.Combine(frameRoot,"after.jpg");
        using(var b=TimelinePreview.SourceFrame(j,0,()=>false))using(var a=TimelinePreview.ProcessedFrame(j,previewSettings,0,()=>false)){
            b.Save(frameBefore,System.Drawing.Imaging.ImageFormat.Jpeg);a.Save(frameAfter,System.Drawing.Imaging.ImageFormat.Jpeg);
            var c=b.GetPixel(b.Width/2,b.Height/2);var d=a.GetPixel(a.Width/2,a.Height/2);
            Check(Math.Abs(c.R-d.R)+Math.Abs(c.G-d.G)+Math.Abs(c.B-d.B)>90,"Existing timeline test applies actual negate filter");
        }
        string imageSnap=Path.Combine(frameRoot,"image-preview.jpg");
        PreviewSnapshot.Make(still,imageSnap,0,Fx.Info(still));
        using(var bitmap=new System.Drawing.Bitmap(imageSnap))Check(bitmap.Width==32&&bitmap.Height==24&&bitmap.GetPixel(15,12).R>200,"Picture output display JPEG");
        var nodes=new System.Collections.Generic.List<FilterEntry>{new FilterEntry{Kind='V',Expr="hflip",Enabled=true},new FilterEntry{Kind='A',Expr="volume=1",Enabled=true},new FilterEntry{Kind='V',Expr="negate",Enabled=true}};
        int changed=0;
        using(var nodeForm=new NodeEditorForm(nodes,n=>{},()=>{},()=>changed++,()=>"[0:v]null[vout]")){
            nodeForm.Show();Application.DoEvents();nodeForm.MoveWithinKind(2,0);
            Check(nodes[0].Expr=="negate"&&nodes[1].Kind=='A'&&nodes[2].Expr=="hflip"&&changed==1,"Node drag reorders only its own chain");
            var box=(TextBox)typeof(NodeEditorForm).GetField("chain",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(nodeForm);
            Check(box.Text.Contains("-vf  negate,hflip")&&box.Text.Contains("-af  volume=1")&&box.Text.Contains("[0:v]null[vout]"),"Node graph chain bound to actual list");
            nodeForm.Close();
        }
        using(var about=new LiteAboutForm()){about.Show();Application.DoEvents();Check(about.Text.Contains("Forge Lite"),"Local about window");about.Close();}
        Console.WriteLine("PASS: picture preview snapshot, shared filter node view and local About dialog");
        using(var pw=new PreviewWindow()){pw.Show();Application.DoEvents();pw.NewJob("Settings",null,null,null);pw.SetStillPair(frameBefore,frameAfter);Check(pw.RetainedFrames==1,"Still preview retained comparison");pw.Close();}
        Console.WriteLine("PASS: queue pause/resume/cancel and existing timeline actual settings frame preview");
        string artSource=Path.Combine(root,"covered.flac");
        Run("-i "+Fx.Q(src)+" -i "+Fx.Q(still)+" -map 0:a -map 1:v -c:a flac -c:v copy -disposition:v:0 attached_pic -metadata title=CoverTest "+Fx.Q(artSource));
        var artJob=Fx.Info(artSource);
        Check(artJob.CoverVideoIndex>=0&&artJob.CoverCodec=="png"&&artJob.HasAudio,"Probe attached cover");
        string artOut=Encode(artJob,locked.Format,"auto",root);
        AttachedCover.ApplyMlp(artJob,artOut,()=>false,Console.WriteLine);
        string extracted=Path.Combine(root,"mka-extracted.png");
        Run("-i "+Fx.Q(artOut)+" -map 0:v:0 -frames:v 1 -c:v copy -f image2 -update 1 "+Fx.Q(extracted));
        Check(File.ReadAllBytes(still).SequenceEqual(File.ReadAllBytes(extracted)),"MKA cover byte identity");
        string pcm="-map 0:a:0 -c:a pcm_s24le -f hash -hash sha256 -";
        Check(Fx.Capture("-v error -i "+Fx.Q(artSource)+" "+pcm).Trim()==Fx.Capture("-v error -i "+Fx.Q(artOut)+" "+pcm).Trim(),"MKA decoded PCM after attaching cover");
        Console.WriteLine("PASS: MLP/MKA source cover byte identity and decoded PCM");
        var apeSettings=new ConvSettings{Format=Formats.All.First(f=>f.Ext=="ape"),ApeLevel=2};
        string apeError,apeOut=Path.Combine(root,"covered.ape");
        if(args.Length>2){
            ApeEngine.UserPath=args[2];
            var ap=ApeEngine.Build(artJob,apeSettings,apeOut,out apeError);
            Check(ap!=null,"APE plan: "+apeError);
            int apeRc=ApeEngine.Run(ap,p=>{},Console.WriteLine,()=>false,out apeError);
            Check(apeRc==0&&File.Exists(apeOut),"APE encode: "+apeError);
            Check(Fx.Capture("-v error -i "+Fx.Q(artSource)+" "+pcm).Trim()==Fx.Capture("-v error -i "+Fx.Q(apeOut)+" "+pcm).Trim(),"APE decoded PCM");
            Check(Fx.Probe("-show_entries format_tags=title -of default=nw=1 "+Fx.Q(apeOut)).Contains("CoverTest"),"APE title");
            Check(Fx.Info(apeOut).CoverVideoIndex>=0,"APE cover");
            Console.WriteLine("PASS: actual official MAC.exe APE encoding, PCM identity, title and cover");
        }else if(ApeEngine.ExePath==null){
            Check(ApeEngine.Build(artJob,apeSettings,apeOut,out apeError)==null&&!String.IsNullOrEmpty(apeError),"Missing MAC.exe explicit refusal");
            Console.WriteLine("PASS: MAC.exe missing dependency refusal (real APE encode requires external helper)");
        }
        Console.WriteLine("PASS: actual encoding FPS and preview scope binding");
        Console.WriteLine("PASS: actual main XDCAM HD422, MXF HQX/OP-Atom, mastering HEVC, raw/MKA MLP decoded PCM, disc tree and settings search");
    }
}
