using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    public static class LocalAviSynth
    {
        public const string Placeholder="%SOURCE%";
        public static string ReadScript(string path){
            path=AdvancedRecovery.RequireLocalResource(path);
            if(!Path.GetExtension(path).Equals(".avs",StringComparison.OrdinalIgnoreCase)||new FileInfo(path).Length>65536)
                throw new InvalidOperationException("Select a local .avs script up to 64 KiB.");
            string code=File.ReadAllText(path,new UTF8Encoding(false,true)).Replace("\r\n","\n").Replace('\r','\n');
            if(String.IsNullOrWhiteSpace(code)||code.Length>65536||code.IndexOf('\0')>=0)throw new InvalidOperationException("Empty or invalid AviSynth script.");
            return code;
        }
        // No implicit source plugin fallback. A missing selected plugin must fail.
        public static string Prepare(string source,string code,int loader,string folder){
            source=AdvancedRecovery.RequireLocalResource(source);
            if(String.IsNullOrWhiteSpace(code)||code.Length>65536||code.IndexOf('\0')>=0)throw new InvalidOperationException("Missing or invalid AviSynth code.");
            if(source.IndexOf('"')>=0||source.IndexOfAny(new[]{'\r','\n','\0'})>=0)throw new InvalidOperationException("Invalid AviSynth source path.");
            string path=source.Replace('\\','/');
            string prefix="";
            if(!String.IsNullOrWhiteSpace(folder)){
                folder=LocalQuickConvert.LocalDirectory(folder,false);
                if(folder.IndexOf('"')>=0||folder.IndexOfAny(new[]{'\r','\n','\0'})>=0)throw new InvalidOperationException("Invalid AviSynth working folder.");
                prefix="SetWorkingDir(\""+folder.Replace('\\','/')+"\")\n";
            }
            bool has=code.IndexOf(Placeholder,StringComparison.OrdinalIgnoreCase)>=0;
            if(loader==0){
                if(!has)throw new InvalidOperationException("Use %SOURCE% in the AviSynth script, or choose an explicit source loader.");
                return prefix+Regex.Replace(code,Regex.Escape(Placeholder),match=>path,RegexOptions.IgnoreCase);
            }
            if(has)throw new InvalidOperationException("Select script-owned source when the AviSynth script contains %SOURCE%.");
            string call;
            switch(loader){
                case 1:call="LWLibavVideoSource(\""+path+"\", cache=false)";break;
                case 2:call="FFVideoSource(\""+path+"\", cache=false)";break;
                case 3:call="DirectShowSource(\""+path+"\", audio=false)";break;
                default:throw new InvalidOperationException("Unknown AviSynth source loader.");
            }
            return prefix+call+"\n"+code;
        }
        public static int Run(PipelineOutput p,Action<string> log,Func<bool> cancel,out string error){
            var c=p.Cache;
            string dir=Path.Combine(Path.GetDirectoryName(c.Path),"avs-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);string script=Path.Combine(dir,"job.avs");
            try{
                // The exact trusted graph snapshot is used, not a mutable .avs
                // external file; working directory is explicit and reviewed.
                string text=Prepare(p.Source,c.ScriptCode,c.ScriptLoader,c.ScriptFolder);
                File.WriteAllText(script,text.Replace("\r\n","\n"),new UTF8Encoding(false,true));
                if(log!=null)log("AviSynth+ via the selected FFmpeg avisynth demuxer; original audio copied. No fallback.");
                string tags="setsar=1,setparams=field_mode=prog:range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
                return Fx.Run("-xerror -noauto_conversion_filters -protocol_whitelist file -f avisynth -i "+Fx.Q(script)+" -protocol_whitelist file -f matroska -i "+Fx.Q(p.Source)+" -map 0:v:0 -map 1:a:0? -sn -dn -vf "+Fx.Q(tags)+" -c:v ffv1 -pix_fmt yuv420p -fps_mode passthrough -field_order progressive -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -c:a copy -map_chapters -1 "+Fx.Q(c.Path),p.Duration,null,log,cancel,out error);
            }finally{
                try{if(File.Exists(script))File.Delete(script);}catch(Exception e){if(log!=null)log("AviSynth script cleanup: "+e.Message);}
                try{Directory.Delete(dir,false);}catch(Exception e){if(log!=null)log("AviSynth directory retained: "+e.Message);}
            }
        }
    }
}
