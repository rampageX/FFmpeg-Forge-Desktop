using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    // Upstream 4.1 onset-envelope FFT correlation, with overlap normalization,
    // rejection of silence/ambiguous peaks and no zero-offset fallback.
    public static class AudioSync
    {
        const int Rate=2000;
        public sealed class Match { public double Offset,Score,RunnerUp; }
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static object Get(object x,string k){var d=x as Dictionary<string,object>;object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
        static string S(object x,string k){return MiniJson.Str(x,k)??"";}
        static List<object> Items(object x,string k){return Get(x,k) as List<object>??new List<object>();}
        static object Probe(string p){return MiniJson.Parse(Fx.Probe("-protocol_whitelist file -show_format -show_streams -show_chapters -show_data_hash sha256 -of json "+Fx.Q(p)));}
        static void Local(string p){
            Need(!string.IsNullOrEmpty(p)&&Path.IsPathRooted(p)&&File.Exists(p),"Existing local media required.");
            p=Path.GetFullPath(p);Need(p.Length>=3&&p[1]==':'&&p[2]=='\\'&&p.Substring(2).IndexOf(':')<0,"Local drive paths only.");
        }
        static List<object> Audio(object d){return Items(d,"streams").Where(x=>S(x,"codec_type")=="audio").ToList();}
        static void CheckAudio(object d){
            var a=Audio(d);Need(a.Count>=1,"No audio to synchronize.");
            Need(Math.Abs(MiniJson.Num(a[0],"start_time",0))<=0.001,"Nonzero audio start is not supported.");
            Need(MiniJson.Num(a[0],"channels",0)>=1&&MiniJson.Num(a[0],"channels",0)<=2,"Analysis requires mono or stereo first audio track.");
        }
        static void Run(TCtx c,string args){
            Toolkit.CheckCancel(c.Cancel);string err;
            int rc=c.Ff("-xerror -protocol_whitelist file "+args,0,out err);
            Toolkit.CheckCancel(c.Cancel);Need(rc==0,"FFmpeg sync step failed: "+err);
        }
        static float[] Envelope(TCtx c,string path,double seconds){
            string tmp=Fx.Temp("sync",".f32");
            try{
                Run(c,"-i "+Fx.Q(path)+" -map 0:a:0 -vn -sn -dn -t "+Fx.F(seconds)+" -ac 1 -ar "+Rate+" -af highpass=f=120 -c:a pcm_f32le -f f32le "+Fx.Q(tmp));
                var b=File.ReadAllBytes(tmp);Need(b.Length%4==0&&b.Length>=Rate*4*2&&b.Length<=Math.Ceiling(seconds*Rate+Rate)*4,"Invalid/short audio analysis window.");
                var x=new float[b.Length/4];Buffer.BlockCopy(b,0,x,0,b.Length);
                double acc=0,prev=0,power=0;
                for(int i=0;i<x.Length;i++){
                    if((i&8191)==0)Toolkit.CheckCancel(c.Cancel);
                    double a=x[i];Need(!double.IsNaN(a)&&!double.IsInfinity(a),"Invalid decoded sample.");
                    power+=a*a;acc=0.92*acc+0.08*Math.Abs(a);x[i]=(float)Math.Max(0,acc-prev);prev=acc*0.999;
                }
                Need(power/x.Length>1e-9,"Silent or nearly silent audio cannot be synchronized.");
                return x;
            }finally{try{File.Delete(tmp);}catch{}}
        }
        static void Fft(double[] re,double[] im,bool inv,Func<bool> cancel){
            int n=re.Length;
            for(int i=1,j=0;i<n;i++){
                if((i&16383)==0)Toolkit.CheckCancel(cancel);
                int bit=n>>1;for(;(j&bit)!=0;bit>>=1)j^=bit;j^=bit;
                if(i<j){double t=re[i];re[i]=re[j];re[j]=t;t=im[i];im[i]=im[j];im[j]=t;}
            }
            for(int len=2;len<=n;len<<=1){
                Toolkit.CheckCancel(cancel);double ang=2*Math.PI/len*(inv?1:-1),wr=Math.Cos(ang),wi=Math.Sin(ang);
                for(int i=0;i<n;i+=len){
                    if((i&16383)==0)Toolkit.CheckCancel(cancel);
                    double cr=1,ci=0;
                    for(int k=0;k<len/2;k++){
                        int a=i+k,b=a+len/2;double xr=re[b]*cr-im[b]*ci,xi=re[b]*ci+im[b]*cr;
                        re[b]=re[a]-xr;im[b]=im[a]-xi;re[a]+=xr;im[a]+=xi;
                        double nr=cr*wr-ci*wi;ci=cr*wi+ci*wr;cr=nr;
                    }
                }
            }
            if(inv)for(int i=0;i<n;i++){re[i]/=n;im[i]/=n;}
        }
        static double[] Prefix(float[] x,bool squared){
            var r=new double[x.Length+1];for(int i=0;i<x.Length;i++)r[i+1]=r[i]+(squared?(double)x[i]*x[i]:x[i]);return r;
        }
        static double Sum(double[] a,int start,int n){return a[start+n]-a[start];}
        static Match Correlate(float[] a,float[] b,double maxLag,Func<bool> cancel){
            int n=1;while(n<a.Length+b.Length)n<<=1;
            var ar=new double[n];var ai=new double[n];var br=new double[n];var bi=new double[n];
            for(int i=0;i<a.Length;i++)ar[i]=a[i];for(int i=0;i<b.Length;i++)br[i]=b[i];
            Fft(ar,ai,false,cancel);Fft(br,bi,false,cancel);
            for(int i=0;i<n;i++){double r=ar[i]*br[i]+ai[i]*bi[i],im=ai[i]*br[i]-ar[i]*bi[i];ar[i]=r;ai[i]=im;}
            Fft(ar,ai,true,cancel);
            var ap=Prefix(a,false);var aq=Prefix(a,true);var bp=Prefix(b,false);var bq=Prefix(b,true);
            int min=Math.Max(2*Rate,(int)Math.Ceiling(Math.Min(a.Length,b.Length)*0.25));
            int ml=(int)Math.Floor(maxLag*Rate);var scores=new double[2*ml+1];double best=-1;int lag=0;
            for(int k=-ml;k<=ml;k++){
                if((k&8191)==0)Toolkit.CheckCancel(cancel);
                int ia=Math.Max(0,k),ib=Math.Max(0,-k),count=Math.Min(a.Length-ia,b.Length-ib);
                double score=-1;
                if(count>=min){
                    double sa=Sum(ap,ia,count),sb=Sum(bp,ib,count),va=Sum(aq,ia,count)-sa*sa/count,vb=Sum(bq,ib,count)-sb*sb/count;
                    if(va>1e-10&&vb>1e-10)score=(ar[(k+n)%n]-sa*sb/count)/Math.Sqrt(va*vb);
                }
                scores[k+ml]=score;if(score>best){best=score;lag=k;}
            }
            double second=-1;
            // Nearby samples represent the same broad peak; distinct peaks 50 ms away compete.
            for(int k=-ml;k<=ml;k++)if(Math.Abs(k-lag)>=Rate/20)second=Math.Max(second,scores[k+ml]);
            Need(best>=0.35&&best-second>=0.08&&Math.Abs(lag)<ml,"No unique reliable sync offset. Best correlation "+Fx.F(best)+", competing peak "+Fx.F(second)+". Increase the window or review source audio.");
            return new Match{Offset=lag/(double)Rate,Score=best,RunnerUp=second};
        }
        static void Params(TCtx c){
            double win=c.N("win"),lag=c.N("lag");Need(win>=5&&win<=300&&lag>=0.1&&lag<=120&&lag<=win-2,"Analysis window 5-300 s; search range 0.1-120 s and at least 2 s smaller than the window.");
        }
        public static Match Estimate(TCtx c,string reference,string other){
            Params(c);Local(reference);Local(other);
            Need(!Path.GetFullPath(reference).Equals(Path.GetFullPath(other),StringComparison.OrdinalIgnoreCase),"Choose distinct source files.");
            CheckAudio(Probe(reference));CheckAudio(Probe(other));
            return Correlate(Envelope(c,reference,c.N("win")),Envelope(c,other,c.N("win")),c.N("lag"),c.Cancel);
        }
        static List<object> Camera(string p){
            VerifiedMkv.CheckPath(p);var d=Probe(p);CheckAudio(d);var st=Items(d,"streams");
            Need(st.Count>=2&&st.Count<=17&&S(st[0],"codec_type")=="video"&&st.Skip(1).All(x=>S(x,"codec_type")=="audio")&&Items(d,"chapters").Count==0,"Camera MKV requires one first video, 1-16 audio tracks, no other streams or chapters.");
            Need(Math.Abs(MiniJson.Num(st[0],"start_time",double.NaN))<=0.001,"Camera video must start at zero.");
            return st;
        }
        static void Same(object a,object b,string[] keys){foreach(string k in keys)Need(S(a,k)==S(b,k),"Copied stream property changed: "+k);}
        static string Num(double d){return d.ToString("0.000000",Fx.IC);}
        public static string Sync(TCtx c){
            Params(c);Need(c.Files.Count==2,"Add exactly two files: camera MKV first, separate recording second.");
            string video=c.Files[0],audio=c.Files[1];var before=Camera(video);Local(audio);
            var audioInfo=Probe(audio);CheckAudio(audioInfo);
            var external=Audio(audioInfo);Need(external.Count==1&&Items(audioInfo,"streams").Count==1,"Separate recording must contain exactly one audio stream.");
            var j=Fx.Info(video);Need(j.Probed&&j.Duration>0&&j.Duration<=86400,"Known camera duration required.");
            int mode=c.I("mode");Need(mode==0||mode==1,"Unknown sync output mode.");
            var vf=new FileInfo(video);var af=new FileInfo(audio);long vl=vf.Length,al=af.Length;DateTime vt=vf.LastWriteTimeUtc,at=af.LastWriteTimeUtc;
            var match=Estimate(c,video,audio);c.Log("Add to recording timeline: "+Num(match.Offset)+" s; correlation "+Fx.F(match.Score)+", competing peak "+Fx.F(match.RunnerUp)+". Constant offset only (no drift correction).");
            long samples=(long)Math.Round(j.Duration*48000),shift=(long)Math.Round(match.Offset*48000);
            Need(samples>Math.Abs(shift)&&samples>0,"No usable aligned recording.");
            string filter="[1:a:0]aresample=48000,asetpts=PTS-STARTPTS,";
            if(shift<0)filter+="atrim=start_sample="+(-shift)+",asetpts=PTS-STARTPTS,";
            else if(shift>0)filter+="adelay="+shift+"S:all=1,";
            filter+="apad,atrim=end_sample="+samples+",asetpts=PTS-STARTPTS[sync]";
            string dest=Fx.OutPath(video,"synced",".mkv"),tmp=Path.Combine(Path.GetDirectoryName(dest),".forge-sync-"+Guid.NewGuid().ToString("N")+".mkv");
            try{
                Run(c,"-copyts -i "+Fx.Q(video)+" -i "+Fx.Q(audio)+" -filter_complex "+Fx.Q(filter)+" -map 0:v:0 -map \"[sync]\""+(mode==1?" -map 0:a":"")+" -c copy -c:a:0 flac -map_metadata 0 -map_chapters -1 -metadata:s:a:0 title=\"Synced recording\" -disposition:a:0 default -avoid_negative_ts disabled "+Fx.Q(tmp));
                var after=Camera(tmp);Need(after.Count==(mode==0?2:before.Count+1),"Output track count mismatch.");
                Same(before[0],after[0],new[]{"codec_name","extradata_hash","width","height","pix_fmt","color_range","color_space","color_primaries","color_transfer","time_base"});
                Need(S(after[1],"codec_name")=="flac"&&S(after[1],"sample_rate")=="48000","Synced FLAC track mismatch.");
                var h=VerifiedMkv.PacketHashes(video,c.Cancel);var z=VerifiedMkv.PacketHashes(tmp,c.Cancel);
                Need(h.ContainsKey(0)&&z.ContainsKey(0)&&h[0]==z[0],"Video packets or timestamps changed.");
                if(mode==1){
                    var shifted=VerifiedMkv.PacketHashes(tmp,c.Cancel,-1,-1);
                    for(int i=1;i<before.Count;i++){
                        Same(before[i],after[i+1],new[]{"codec_name","sample_rate","channels","channel_layout","extradata_hash","time_base"});
                        Need(h.ContainsKey(i)&&shifted.ContainsKey(i+1)&&h[i]==shifted[i+1],"Original audio packet or timing changed.");
                    }
                }
                // Verify the aligned track decoded sample count without storing full PCM.
                string counts=Fx.Probe("-protocol_whitelist file -select_streams a:0 -show_frames -show_entries frame=nb_samples -of csv=p=0 "+Fx.Q(tmp),300000);
                long total=0;foreach(string row in counts.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){long count;Need(long.TryParse(row,out count)&&count>0,"Invalid FLAC decoded sample count.");total+=count;}
                Need(total==samples,"Aligned audio duration mismatch.");
                vf.Refresh();af.Refresh();Need(vf.Length==vl&&vf.LastWriteTimeUtc==vt&&af.Length==al&&af.LastWriteTimeUtc==at,"Source changed during sync.");
                Toolkit.CheckCancel(c.Cancel);File.Move(tmp,dest);c.Progress(1);return dest;
            }finally{try{File.Delete(tmp);}catch{}}
        }
        public static string Multicam(TCtx c){
            Params(c);Need(c.Files.Count>=2&&c.Files.Count<=9,"Add 2-9 camera MKVs, reference first.");
            var snapshots=new List<Tuple<FileInfo,long,DateTime>>();
            foreach(string p in c.Files){Camera(p);var f=new FileInfo(p);snapshots.Add(Tuple.Create(f,f.Length,f.LastWriteTimeUtc));}
            Need(c.Files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count()==c.Files.Count,"Duplicate camera input.");
            var reference=Envelope(c,c.Files[0],c.N("win"));var matches=new List<Match>{new Match{Score=1,RunnerUp=0}};
            for(int i=1;i<c.Files.Count;i++){
                var m=Correlate(reference,Envelope(c,c.Files[i],c.N("win")),c.N("lag"),c.Cancel);matches.Add(m);
                c.Log(Path.GetFileName(c.Files[i])+": "+Num(m.Offset)+" s, correlation "+Fx.F(m.Score));c.Progress(i/(double)c.Files.Count);
            }
            double first=matches.Min(x=>x.Offset);
            var b=new StringBuilder("file,offset_s,timeline_start_s,correlation,competing_peak\n");
            for(int i=0;i<c.Files.Count;i++){
                b.Append("\""+c.Files[i].Replace("\"","\"\"")+"\","+Num(matches[i].Offset)+","+Num(matches[i].Offset-first)+","+Num(matches[i].Score)+","+Num(matches[i].RunnerUp)+"\n");
            }
            Need(!c.B("timeline")||c.B("copies"),"Multicam timeline requires aligned lossless copies.");
            if(c.B("copies")||c.B("mosaic"))return MulticamDelivery.Export(c,matches,b.ToString(),()=>{
                foreach(var s in snapshots){s.Item1.Refresh();Need(s.Item1.Length==s.Item2&&s.Item1.LastWriteTimeUtc==s.Item3,"Camera changed during delivery.");}
            });
            string dest=Fx.OutPath(c.Files[0],"multicam offsets",".csv"),tmp=Path.Combine(Path.GetDirectoryName(dest),".forge-sync-"+Guid.NewGuid().ToString("N")+".csv");
            try{
                File.WriteAllText(tmp,b.ToString(),new UTF8Encoding(true));
                foreach(var s in snapshots){s.Item1.Refresh();Need(s.Item1.Length==s.Item2&&s.Item1.LastWriteTimeUtc==s.Item3,"Camera changed during analysis.");}
                Toolkit.CheckCancel(c.Cancel);File.Move(tmp,dest);c.Progress(1);return dest;
            }finally{try{File.Delete(tmp);}catch{}}
        }
    }
}
