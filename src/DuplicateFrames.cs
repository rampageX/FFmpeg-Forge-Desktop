using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace FFmpegForge
{
    public static class DuplicateFrames
    {
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static object Get(object o,string k){var d=o as Dictionary<string,object>;object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
        static List<object> Items(object o,string k){return Get(o,k) as List<object>??new List<object>();}
        static string S(object o,string k){return MiniJson.Str(o,k)??"";}
        static object Probe(string p){var d=MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_streams -show_chapters -show_format -of json "+Fx.Q(p)));Need(d!=null&&Items(d,"streams").Count>0,"Cannot read source inventory.");return d;}
        public static string Export(TCtx c,string path){
            Toolkit.CheckCancel(c.Cancel);
            path=AdvancedRecovery.RequireLocalResource(path);VerifiedMkv.CheckPath(path);
            AdvancedRecovery.RequireLocalResource(Runner.FFmpeg);AdvancedRecovery.RequireLocalResource(Runner.FFprobe);
            string dir=LocalQuickConvert.LocalDirectory(Path.GetDirectoryName(path),false);
            int mode=c.I("mode"),hi=(int)c.N("hi"),lo=(int)c.N("lo");
            Need((mode==0||mode==1)&&hi>=1&&hi<=200&&lo>=1&&lo<=100&&lo<=hi,"Invalid duplicate threshold or timing mode.");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var j=Fx.Info(path);var inv=Probe(path);var st=Items(inv,"streams");
                Need(j.Probed&&ColorProduction.SdrSpace(j)=="709"&&j.PixFmt=="yuv420p"&&j.Width>0&&j.Height>0&&j.Width%2==0&&j.Height%2==0&&(long)j.Width*j.Height<=33554432&&j.FpsDen>0&&j.FpsNum%j.FpsDen==0,"Requires tagged progressive Rec.709 8-bit CFR.");
                int fps=j.FpsNum/j.FpsDen;Need(new[]{24,25,30,50,60}.Contains(fps),"Supported CFR: 24/25/30/50/60.");
                Need(st.Count>=1&&st.Count<=17&&S(st[0],"codec_type")=="video"&&st.Skip(1).All(x=>S(x,"codec_type")=="audio")&&Items(inv,"chapters").Count==0&&S(st[0],"sample_aspect_ratio")=="1:1"&&Items(st[0],"side_data_list").Count==0,"Requires one square-pixel video followed by optional audio, no chapters or other streams.");
                Need(st.All(x=>Math.Abs(MiniJson.Num(x,"start_time",double.NaN))<=0.001),"Source streams must begin at zero.");
                int n=ProfessionalSequence.CountCfr("-f matroska -i "+Fx.Q(path),j.Width,j.Height,j.PixFmt,fps,c.Cancel);
                double duration=n/(double)fps;Need(Math.Abs(j.Duration-duration)<=0.002,"Source container duration differs from video frame duration.");
                string filter="settb=1/"+fps+",setpts=N,mpdecimate=hi="+(hi*64)+":lo="+(lo*64)+":frac=0.33";
                var selected=new List<int>();bool bad=false;
                var rx=new Regex(@"pts:\s*(-?\d+)\s+pts_time:");
                int code=Fx.Scan("-xerror -loglevel info -protocol_whitelist file -f matroska -i "+Fx.Q(path)+" -map 0:v:0 -vf "+Fx.Q(filter+",showinfo=checksum=0")+" -an -sn -dn -fps_mode passthrough -f null -",line=>{
                    if(!line.Contains("showinfo")||!line.Contains("pts_time:"))return;
                    var m=rx.Match(line);int index;
                    if(!m.Success||!int.TryParse(m.Groups[1].Value,out index)||index<0||index>=n||(selected.Count>0&&index<=selected.Last())){bad=true;return;}
                    selected.Add(index);
                },c.Cancel,p=>c.Progress(p*0.25),duration);
                Toolkit.CheckCancel(c.Cancel);Need(code==0&&!bad&&selected.Count>0&&selected[0]==0,"Duplicate analysis failed or returned unexpected frame indices.");
                Need(selected.Count<n,"No repeated frames detected.");
                int keep=selected.Count;bool tail=mode==0&&selected.Last()!=n-1;
                if(tail){
                    // A final hold frame is the last retained image, not a new
                    // source picture. Give it the original final presentation
                    // timestamp so the audio/video duration is not shortened.
                    filter+=",tpad=stop=1:stop_mode=clone,settb=1/"+fps+",setpts=if(eq(N\\,"+keep+")\\,"+(n-1)+"\\,PTS)";
                    selected.Add(n-1);
                }
                if(mode==1){filter+=",settb=1/"+fps+",setpts=N";for(int i=0;i<selected.Count;i++)selected[i]=i;}
                Need(selected.Count<n,"Only the final timing-anchor frame could be removed; no smaller VFR output.");
                filter+=",setsar=1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
                c.Log("Retain "+keep+" of "+n+" detected frames"+(tail?", plus final hold anchor":"")+(mode==1?"; compact, audio intentionally omitted.":"; VFR, original audio copied."));
                string output=Fx.OutPath(path,mode==0?"deduplicated VFR":"deduplicated compact",".mkv"),temp=Path.Combine(dir,".forge-"+Guid.NewGuid().ToString("N")+".mkv");
                try{
                    Need(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace>checked((long)j.Width*j.Height*2*selected.Count+(mode==0?locked.Length:0)+1048576),"Insufficient free space.");
                    string args="-xerror -protocol_whitelist file -f matroska -i "+Fx.Q(path)+" -map 0:v:0 -vf "+Fx.Q(filter)+" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -enc_time_base 1:"+fps+" -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709";
                    args+=mode==0?" -map 0:a? -c:a copy"+VerifiedMkv.AudioDispositionArgs(path,st.Count-1,0):" -an";
                    args+=" -sn -dn -map_chapters -1 "+Fx.Q(temp);
                    string err;int rc=Fx.Run(args,duration,p=>c.Progress(0.25+p*0.6),c.Log,c.Cancel,out err);
                    Toolkit.CheckCancel(c.Cancel);Need(rc==0&&File.Exists(temp),"Deduplication failed: "+err);
                    var outputJob=Fx.Info(temp);var os=Items(Probe(temp),"streams");
                    Need(outputJob.Probed&&ColorProduction.SdrSpace(outputJob)=="709"&&outputJob.PixFmt==j.PixFmt&&os.Count==(mode==0?st.Count:1)&&S(os[0],"codec_name")=="ffv1","Output signal/stream inventory mismatch.");
                    Need(ProfessionalSequence.VerifyTimeline("-f matroska -i "+Fx.Q(temp),j.Width,j.Height,j.PixFmt,fps,selected,c.Cancel)==selected.Count,"Output frame count mismatch.");
                    double target=mode==0?duration:selected.Count/(double)fps;
                    Need(Math.Abs(outputJob.Duration-target)<=0.002,"Output duration mismatch: "+Fx.F(outputJob.Duration)+" vs "+Fx.F(target));
                    if(mode==0&&st.Count>1)VerifiedMkv.VerifyCopiedAudio(path,temp,c.Cancel,st.Count-1);
                    Toolkit.CheckCancel(c.Cancel);LocalQuickConvert.LocalDirectory(dir,false);File.Move(temp,output);c.Progress(1);return output;
                }finally{try{File.Delete(temp);}catch{}}
            }
        }
    }
}
