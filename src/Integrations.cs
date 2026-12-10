using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace FFmpegForge
{
    /// 4.1 Forge Toolbox integrations: MediaInfo, OpenImageIO and RAW (rawpy) in the Tools Python environment,
    /// ExifTool (Tools folder), MKVToolNix (your installation) and VapourSynth (installed with QTGMC).
    public static class Integrations
    {
        public static string MediaPython { get { string p=Path.Combine(ColorTools.Root,"venv","Scripts","python.exe"); return File.Exists(p)?p:null; } }
        static string Local(string p) { return AdvancedRecovery.RequireLocalResource(Path.GetFullPath(p)); }
        static string Stage(string dst) { return Path.Combine(Path.GetDirectoryName(dst), ".forge-"+Guid.NewGuid().ToString("N")+Path.GetExtension(dst)); }
        static void Delete(string p) { if(File.Exists(p))File.Delete(p); }
        static string Publish(string dst, Action<string> write) {
            string tmp=Stage(dst);
            try { write(tmp); if(!File.Exists(tmp)||new FileInfo(tmp).Length==0)throw new InvalidOperationException("Missing helper output."); File.Move(tmp,dst); return dst; }
            finally { Delete(tmp); }
        }
        static string Save(string dst,string content) {
            using(var fs=new FileStream(dst,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var sw=new StreamWriter(fs,new UTF8Encoding(false)))sw.Write(content);
            return dst;
        }
        static bool Site(string pkg)
        {
            string root = Path.Combine(ColorTools.Root, "venv");
            foreach (var sp in new[] { Path.Combine(root, "Lib", "site-packages") }.Concat(Directory.Exists(Path.Combine(root, "lib")) ? Directory.GetDirectories(Path.Combine(root, "lib")).Select(d => Path.Combine(d, "site-packages")) : new string[0]))
                if (Directory.Exists(Path.Combine(sp, pkg))) return true;
            return false;
        }

        public static bool MediaInfoReady { get { return MediaPython != null && Site("pymediainfo"); } }
        public static bool OiioReady { get { return MediaPython != null && Site("OpenImageIO"); } }
        public static bool RawReady { get { return OiioReady && Site("rawpy"); } }

        public static string ExifTool
        {
            get
            {
                foreach (var p in new[] { Path.Combine(ColorTools.Root, "exiftool", "exiftool.exe"), Path.Combine(AppPaths.AppDir, "exiftool.exe"), Path.Combine(ColorTools.Root, "exiftool", "exiftool") })
                    if (File.Exists(p)) return p;
                return Which(AppPaths.IsWindows ? "exiftool.exe" : "exiftool");
            }
        }

        static string MkvDir
        {
            get
            {
                var c = new List<string> { Path.Combine(ColorTools.Root, "mkvtoolnix"), Path.Combine(AppPaths.AppDir, "mkvtoolnix") };
                foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
                    if (!string.IsNullOrEmpty(pf)) c.Add(Path.Combine(pf, "MKVToolNix"));
                foreach (var d in c) if (File.Exists(Path.Combine(d, AppPaths.IsWindows ? "mkvmerge.exe" : "mkvmerge"))) return d;
                string w = Which(AppPaths.IsWindows ? "mkvmerge.exe" : "mkvmerge");
                return w != null ? Path.GetDirectoryName(w) : null;
            }
        }
        public static string MkvMerge { get { string d = MkvDir; return d == null ? null : Path.Combine(d, AppPaths.IsWindows ? "mkvmerge.exe" : "mkvmerge"); } }
        static string MkvTool(string n) { string d = MkvDir; return d == null ? null : Path.Combine(d, AppPaths.IsWindows ? n + ".exe" : n); }

        static string Which(string exe)
        {
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                try { string p=Path.Combine(d.Trim().Trim('"'),exe); if(Path.IsPathRooted(p)&&File.Exists(p))return Local(p); } catch { }
            return null;
        }

        static string Script(string name) {
            string p=Fx.Temp("toolbox",".py");
            using(var s=typeof(Integrations).Assembly.GetManifestResourceStream(name)) {
                if(s==null)throw new InvalidOperationException("Missing helper resource: "+name);
                using(var fs=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None))s.CopyTo(fs);
            }
            return p;
        }
        public static int Exec(string exe,string args,out string output,out string err,int timeoutMs=600000,Func<bool> cancel=null) {
            if(String.IsNullOrEmpty(exe)||!File.Exists(exe))throw new InvalidOperationException("Required local helper not found.");
            var psi=new ProcessStartInfo(Local(exe),args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            psi.EnvironmentVariables["PYTHONIOENCODING"]="utf-8";
            using(var p=Process.Start(psi)){
                var so=p.StandardOutput.ReadToEndAsync();var se=p.StandardError.ReadToEndAsync();var sw=Stopwatch.StartNew();
                while(!p.WaitForExit(200)){
                    if((cancel!=null&&cancel())||sw.ElapsedMilliseconds>=timeoutMs){
                        try{p.Kill();}catch{}
                        p.WaitForExit(5000);
                        if(cancel!=null&&cancel())throw new OperationCanceledException();
                        throw new TimeoutException("Local helper timed out.");
                    }
                }
                p.WaitForExit();output=so.Result;err=se.Result;return p.ExitCode;
            }
        }
        static string Call(string exe,string args,Func<bool> cancel,bool mkv=false,Action<string> log=null){
            string o,e;int rc=Exec(exe,args,out o,out e,600000,cancel);
            if(rc!=0&&!(mkv&&rc==1))throw new InvalidOperationException("Helper exit "+rc+": "+e+"\n"+o);
            if(rc==1&&log!=null)log("MKVToolNix warning: "+o+" "+e);
            return o;
        }
        static string Media(string args,Func<bool> cancel){
            string p=Script("forge_media.py");
            try{return Call(MediaPython,"-I "+Fx.Q(p)+" "+args,cancel);}
            finally{Delete(p);}
        }
        public static string MediaInfoReport(TCtx c,string f) {
            f=Local(f);bool json=c.I("fmt")==1;
            string o=Media("mediainfo "+Fx.Q(f)+(json?" json":""),c.Cancel);
            foreach(var l in o.Split('\n').Take(80))c.Log("  "+l.TrimEnd());
            return Save(Fx.OutPath(f,"MediaInfo",json?".json":".txt"),o);
        }
        public static string OiioReport(TCtx c,string f) {
            f=Local(f);string ext=new[]{"",".exr",".tif",".png",".jpg",".dpx",".webp",".hdr"}[c.I("to")];
            string bits=new[]{"","uint8","uint16","half","float"}[c.I("bits")];
            if(ext==""){
                string o=Media("oiioinfo "+Fx.Q(f),c.Cancel);
                foreach(var l in o.Split('\n').Take(60))c.Log("  "+l.TrimEnd());
                return Save(Fx.OutPath(f,"OpenImageIO",".txt"),o);
            }
            string dst=Publish(Fx.OutPath(f,null,ext),p=>Media("oiioconv "+Fx.Q(f)+" "+Fx.Q(p)+" "+bits,c.Cancel));
            if(ext==".png"||ext==".jpg")c.Image(dst);
            return dst;
        }
        public static string RawDevelop(TCtx c,string f){
            f=Local(f);string ext=new[]{".tif",".png",".exr",".jpg"}[c.I("out")];
            string dst=Publish(Fx.OutPath(f,"developed",ext),p=>c.Log(Media("raw "+Fx.Q(f)+" "+Fx.Q(p)+" "+c.I("wb")+" "+Fx.F(c.N("ev"))+" "+c.I("hl")+" "+c.I("demosaic")+" "+(c.B("half")?1:0),c.Cancel)));
            if(ext!=".exr")c.Image(dst);
            return dst;
        }
        static List<object> Items(Dictionary<string,object> d,string k){
            object v;return d!=null&&d.TryGetValue(k,out v)&&v is List<object>?(List<object>)v:new List<object>();
        }
        static string TrackId(object t){
            int id;if(!Int32.TryParse(MiniJson.Str(t,"id"),out id)||id<0)throw new InvalidDataException("Invalid track or attachment id.");return id.ToString(Fx.IC);
        }
        static string TrackExt(object t){
            string codec=(MiniJson.Str(t,"codec")??"").ToLowerInvariant();
            return codec.Contains("avc")?".h264":codec.Contains("hevc")?".h265":codec.Contains("av1")?".obu":codec.Contains("aac")?".aac":codec.Contains("e-ac-3")?".eac3":codec.Contains("ac-3")?".ac3":codec.Contains("dts")?".dts":codec.Contains("truehd")?".thd":codec.Contains("flac")?".flac":codec.Contains("opus")?".opus":codec.Contains("subrip")?".srt":codec.Contains("ssa")||codec.Contains("ass")?".ass":codec.Contains("pgs")?".sup":codec.Contains("vobsub")?".idx":codec.Contains("pcm")?".wav":".bin";
        }
        public static string MkvAction(TCtx c,string f){
            f=Local(f);int op=c.I("op");
            if(op==1)return Publish(Fx.OutPath(f,"remux",".mkv"),p=>Call(MkvMerge,"-o "+Fx.Q(p)+" "+Fx.Q(f),c.Cancel,true,c.Log));
            if(op==3){
                if(!Path.GetExtension(f).Equals(".mkv",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("mkvpropedit title requires an MKV file.");
                Call(MkvTool("mkvpropedit"),Fx.Q(f)+" --edit info --set "+Fx.Q("title="+c.S("title")),c.Cancel,true,c.Log);
                return f;
            }
            string o=Call(MkvMerge,"-J "+Fx.Q(f),c.Cancel,true,c.Log);
            var d=MiniJson.Parse(o) as Dictionary<string,object>;
            if(d==null)throw new InvalidDataException("Invalid MKVToolNix identification.");
            var tracks=Items(d,"tracks");
            if(op==0){
                foreach(var t in tracks)c.Log("  #"+TrackId(t)+" "+MiniJson.Str(t,"type")+" "+MiniJson.Str(t,"codec"));
                return Save(Fx.OutPath(f,"mkvmerge",".json"),o);
            }
            string dir=Fx.OutPath(f,"tracks",""),tmp=Stage(dir);
            Directory.CreateDirectory(tmp);
            try{
                if(tracks.Count>0)Call(MkvTool("mkvextract"),Fx.Q(f)+" tracks "+String.Join(" ",tracks.Select(t=>TrackId(t)+":"+Fx.Q(Path.Combine(tmp,"track"+TrackId(t)+TrackExt(t)))).ToArray()),c.Cancel,true,c.Log);
                if(Items(d,"chapters").Count>0)Call(MkvTool("mkvextract"),Fx.Q(f)+" chapters "+Fx.Q(Path.Combine(tmp,"chapters.xml")),c.Cancel,true,c.Log);
                var att=Items(d,"attachments");
                if(att.Count>0)Call(MkvTool("mkvextract"),Fx.Q(f)+" attachments "+String.Join(" ",att.Select(t=>{
                    string name=Path.GetFileName((MiniJson.Str(t,"file_name")??"").Replace('/','\\'));
                    name=new string(name.Select(ch=>Path.GetInvalidFileNameChars().Contains(ch)||Char.IsControl(ch)?'_':ch).ToArray()).TrimEnd(' ','.');
                    return TrackId(t)+":"+Fx.Q(Path.Combine(tmp,"attachment"+TrackId(t)+"_"+name));
                }).ToArray()),c.Cancel,true,c.Log);
                if(Directory.GetFiles(tmp).Length==0)throw new InvalidOperationException("No tracks, chapters or attachments extracted.");
                Directory.Move(tmp,dir);return dir;
            }finally{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
        }
        public static string ExifAction(TCtx c,string f){
            f=Local(f);int op=c.I("op");string et=ExifTool;
            if(op==0){
                string o=Call(et,"-a -G1 -s -charset filename=utf8 "+Fx.Q(f),c.Cancel);
                foreach(var l in o.Split('\n').Take(70))c.Log("  "+l.TrimEnd());
                return Save(Fx.OutPath(f,"ExifTool",".txt"),o);
            }
            return Publish(Fx.OutPath(f,op==1?"no GPS":op==2?"no metadata":"metadata copied",Path.GetExtension(f)),p=>{
                if(op==3){
                    string source=Local(c.S("src"));File.Copy(f,p);
                    Call(et,"-overwrite_original -charset filename=utf8 -tagsfromfile "+Fx.Q(source)+" -all:all "+Fx.Q(p),c.Cancel);
                }else{
                    string args=op==1?"-gps:all= -xmp:geotag= -keys:gps*= -location*= ":"-all= -tagsfromfile @ -colorspacetags -orientation ";
                    Call(et,args+"-charset filename=utf8 -o "+Fx.Q(p)+" "+Fx.Q(f),c.Cancel);
                }
            });
        }
        public const string VpyTemplate =
            "# FFmpeg Forge - VapourSynth script. 'src' is the path of the selected video; 'core' and 'vs' are ready.\n" +
            "# BestSource (bs), znedi3, zsmooth, mvtools, resize2, akarin and vszip are installed with QTGMC.\n" +
            "clip = core.bs.VideoSource(src)\n" +
            "# examples:\n" +
            "# clip = core.zsmooth.TemporalSoften(clip, radius=2, threshold=[4, 6])   # light temporal denoise\n" +
            "# clip = core.resize2.Spline36(clip, 1920, 1080)\n" +
            "# from vsdeinterlace import QTempGaussMC; clip = QTempGaussMC(clip).bob()   # QTGMC\n" +
            "clip.set_output()\n";

        public static string VpyAction(TCtx c,string f){
            f=Local(f);string script=c.S("script");
            if(String.IsNullOrWhiteSpace(script)){
                string t=Save(Fx.OutPath(f,"VapourSynth",".vpy"),VpyTemplate);
                c.Log("Edit the template, select it as the script, then run again.");return t;
            }
            script=Local(script);string runtime=LocalPipelineScript.Runtime("vapoursynth",Qtgmc.Python);
            string[] encs={"-c:v libx264 -crf 16 -preset slow -pix_fmt yuv420p -c:a aac -b:a 256k","-c:v libx265 -crf 18 -preset slow -pix_fmt yuv420p10le -c:a copy","-c:v ffv1 -level 3 -c:a copy","-c:v prores_ks -profile:v 3 -pix_fmt yuv422p10le -c:a pcm_s24le"};
            string[] exts={".mp4",".mkv",".mkv",".mov"};
            int enc=c.I("enc");string helper=Script("forge_vpy.py");
            try{
                return Publish(Fx.OutPath(f,"VapourSynth",exts[enc]),p=>{
                    string err;var plan=new Rtx.DriverPlan{
                        NoHelper=true,BinaryY4m=true,StrictExit=true,DecExe=runtime,DecName="VapourSynth",
                        DecArgs="-I -u "+Fx.Q(helper)+" "+Fx.Q(script)+" "+Fx.Q(f),
                        DecEnv=new Dictionary<string,string>{{"__CWD",Path.GetDirectoryName(script)}},
                        Expected=Fx.Info(f).Duration,
                        EncArgs="-hide_banner -nostdin -n -loglevel warning -progress pipe:1 -nostats -f yuv4mpegpipe -i - -protocol_whitelist file -i "+Fx.Q(f)+" -map 0:v:0 -map 1:a? "+encs[enc]+" -shortest "+Fx.Q(p)
                    };
                    int rc=Rtx.RunDriver(plan,c.Progress,c.Log,c.Cancel,out err);
                    if(c.Cancel())throw new OperationCanceledException();
                    if(rc!=0)throw new InvalidOperationException("VapourSynth export failed: "+err);
                });
            }finally{Delete(helper);}
        }
    }
}
