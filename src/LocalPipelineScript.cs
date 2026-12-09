using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    public static class LocalPipelineScript
    {
        public static string Runtime(string kind,string path){
            if(String.IsNullOrWhiteSpace(path)&&kind=="vapoursynth")path=Qtgmc.Python;
            if(String.IsNullOrWhiteSpace(path))throw new InvalidOperationException("Select a local Python runtime with the required packages installed.");
            path=AdvancedRecovery.RequireLocalResource(path);
            if(!new[]{"python.exe","python3.exe"}.Contains(Path.GetFileName(path),StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose a local python.exe or python3.exe.");
            return path;
        }
        public static string Parameters(string text){
            var map=new Dictionary<string,object>(StringComparer.Ordinal);
            if(String.IsNullOrWhiteSpace(text))return "{}";
            if(text.Length>4096)throw new InvalidOperationException("Script parameters exceed size limit.");
            foreach(string raw in text.Split(';')){
                if(String.IsNullOrWhiteSpace(raw))continue;
                int i=raw.IndexOf('=');string key=i<1?"":raw.Substring(0,i).Trim(),value=i<1?"":raw.Substring(i+1).Trim();
                if(!Regex.IsMatch(key,@"\A[A-Za-z_][A-Za-z0-9_]{0,63}\z")||value.Length>256||value.Any(Char.IsControl)||map.ContainsKey(key)||map.Count>=32)
                    throw new InvalidOperationException("Invalid or duplicate script parameter.");
                map.Add(key,value);
            }
            return MiniJson.Write(map);
        }
        public static int Run(PipelineOutput p,Action<string> log,Func<bool> cancel,out string error){
            var c=p.Cache;
            if(c.ScriptKind=="avisynth")return LocalAviSynth.Run(p,log,cancel,out error);
            string python=Runtime(c.ScriptKind,c.ScriptPython);
            string dir=Path.Combine(Path.GetDirectoryName(c.Path),"script-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string wrapper=Path.Combine(dir,"driver.py"),code=Path.Combine(dir,"user.py"),job=Path.Combine(dir,"job.json");
            try{
                using(var resource=typeof(LocalPipelineScript).Assembly.GetManifestResourceStream("forge_pipeline_script.py"))
                using(var file=new FileStream(wrapper,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    if(resource==null)throw new InvalidOperationException("Missing local script driver resource.");
                    resource.CopyTo(file);
                }
                File.WriteAllText(code,c.ScriptCode.Replace("\r\n","\n"),new UTF8Encoding(false,true));
                File.WriteAllText(job,MiniJson.Write(new Dictionary<string,object>{{"kind",c.ScriptKind},{"code",code},{"source",p.Source},{"width",c.ScriptWidth},{"height",c.ScriptHeight},{"rate",c.ScriptRate},{"frames",c.ScriptFrames},{"params",MiniJson.Parse(c.ScriptParams)}}),new UTF8Encoding(false,true));
                bool vs=c.ScriptKind=="vapoursynth";
                string size=c.ScriptWidth+"x"+c.ScriptHeight;
                string tags="setsar=1,setparams=field_mode=prog:range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
                string rgbIn="scale=in_color_matrix=bt709:in_range=tv:out_range=pc,format=rgb24";
                string rgbOut="scale=in_range=pc:out_color_matrix=bt709:out_range=tv,format=yuv420p,"+tags;
                var driver=new Rtx.DriverPlan{NoHelper=vs,BinaryY4m=vs,BinaryRaw=!vs,StrictExit=true,Expected=p.Duration,W=c.ScriptWidth,H=c.ScriptHeight,OW=c.ScriptWidth,OH=c.ScriptHeight};
                string invocation="-I -u "+Fx.Q(wrapper)+" "+Fx.Q(job);
                if(vs){driver.DecExe=python;driver.DecName="VapourSynth";driver.DecArgs=invocation;driver.DecEnv=new Dictionary<string,string>{{"__CWD",dir}};}
                else{
                    if(log!=null)log("Local Python uses explicit Rec.709 limited YUV ↔ full-range 8-bit RGB conversion; not a native-YUV path.");
                    driver.DecName="ffmpeg";driver.DecArgs="-hide_banner -nostdin -loglevel error -protocol_whitelist file -f matroska -i "+Fx.Q(p.Source)+" -map 0:v:0 -vf "+Fx.Q(rgbIn)+" -an -sn -dn -fps_mode passthrough -c:v rawvideo -threads 1 -pix_fmt rgb24 -f rawvideo pipe:1";
                    driver.Helper=python;driver.HelperName="Local Python";driver.HelperArgs=invocation;
                }
                driver.EncArgs="-hide_banner -nostdin -n -loglevel warning -progress pipe:1 -nostats -thread_queue_size 64 "+(vs?"-f yuv4mpegpipe":"-f rawvideo -pixel_format rgb24 -video_size "+size+" -framerate "+c.ScriptRate)+" -i - -protocol_whitelist file -f matroska -i "+Fx.Q(p.Source)+" -map 0:v:0 -map 1:a:0? -vf "+Fx.Q(vs?tags:rgbOut)+" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a copy -map_chapters -1 "+Fx.Q(c.Path);
                return Rtx.RunDriver(driver,x=>{},log??(x=>{}),cancel??(()=>false),out error);
            }finally{
                foreach(string file in new[]{wrapper,code,job})try{if(File.Exists(file))File.Delete(file);}catch(Exception ex){if(log!=null)log("Script cleanup: "+ex.Message);}
                try{Directory.Delete(dir,false);}catch(Exception ex){if(log!=null)log("Script directory retained: "+ex.Message);}
            }
        }
    }
}
