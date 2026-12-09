using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    // Data-only presets. A positive allowlist is intentionally narrower than
    // project recovery: no paths, scripts, queue, raw filters or UI preferences.
    public sealed class LocalPreset
    {
        public string Name,Group,Description;
        public string Path;
        public bool BuiltIn;
        public Dictionary<string,string> Settings=new Dictionary<string,string>(StringComparer.Ordinal);
    }
    public static class LocalPresets
    {
        public static string Root{get{return Path.Combine(AppPaths.DataDir,"presets");}}
        const int Limit=262144;
        static readonly HashSet<string> Allowed=new HashSet<string>(new[]{
            "category","format","format_identity","video_codec","video_encoder_identity","audio_codec","audio_encoder_identity",
            "quality","preset","video_bitrate","nvenc_cq","fps","rotate","image_rotate","video_w","video_h","video_aspect",
            "image_w","image_h","image_aspect","audio_bitrate","sample_rate","channels","upmix","volume","normalize","measured_loudness","image_quality"
        },StringComparer.Ordinal);
        static void Need(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
        static string Text(string s,int max,bool required){
            Need(s!=null&&s.Length<=max&&(!required||!String.IsNullOrWhiteSpace(s))&&!s.Any(Char.IsControl),"Invalid preset text.");return s;
        }
        public static void Validate(LocalPreset p){
            Need(p!=null,"Missing preset.");
            Text(p.Name,120,true);Text(p.Group,80,true);Text(p.Description,1024,false);
            Need(p.Settings!=null&&p.Settings.Count>0&&p.Settings.Count<=Allowed.Count&&p.Settings.All(x=>Allowed.Contains(x.Key)&&x.Value!=null&&x.Value.Length<=2048&&!x.Value.Any(Char.IsControl)),"Unknown, unsafe or oversized preset field.");
            Need(p.Settings.ContainsKey("format")==p.Settings.ContainsKey("format_identity"),"Format identity must accompany the format.");
            Need(p.Settings.ContainsKey("video_codec")==p.Settings.ContainsKey("video_encoder_identity")&&p.Settings.ContainsKey("audio_codec")==p.Settings.ContainsKey("audio_encoder_identity"),"Encoder identity must accompany its codec.");
            foreach(string k in new[]{"video_encoder_identity","audio_encoder_identity"})if(p.Settings.ContainsKey(k))Need(p.Settings[k]=="","Dynamic encoders are not supported in reusable presets.");
            if(p.Settings.ContainsKey("format_identity")){
                var a=MiniJson.Parse(p.Settings["format_identity"]) as List<object>;
                Need(a!=null&&a.Count==9&&a.All(x=>x is string)&&(string)a[1]=="0","Only curated formats are supported in reusable presets.");
            }
            foreach(string k in new[]{"video_codec","audio_codec"})if(p.Settings.ContainsKey(k))Need(!p.Settings[k].StartsWith("enc:",StringComparison.Ordinal)&&!p.Settings[k].StartsWith("codec:",StringComparison.Ordinal),"Raw or dynamic codec is not allowed in a preset.");
        }
        public static LocalPreset Capture(string name,string group,string description,Dictionary<string,string> current){
            Need(current!=null&&current.ContainsKey("unsupported")&&current["unsupported"]=="","Clear unsupported settings before saving a preset.");
            var p=new LocalPreset{Name=name,Group=group,Description=description};
            foreach(var kv in current.Where(x=>Allowed.Contains(x.Key)))p.Settings.Add(kv.Key,kv.Value);
            Validate(p);return p;
        }
        public static Dictionary<string,string> Merge(LocalPreset preset,Dictionary<string,string> current){
            Validate(preset);Need(current!=null&&current.ContainsKey("schema")&&current["schema"]=="forge-conversion-4","Current configuration is unavailable.");
            var result=new Dictionary<string,string>(current,StringComparer.Ordinal);
            foreach(var kv in preset.Settings){Need(result.ContainsKey(kv.Key),"Preset field is not available: "+kv.Key);result[kv.Key]=kv.Value;}
            return result;
        }
        public static string Serialize(LocalPreset p){
            Validate(p);return MiniJson.Write(new Dictionary<string,object>{{"schema","forge-local-preset-1"},{"name",p.Name},{"group",p.Group},{"description",p.Description},{"settings",p.Settings.OrderBy(kv=>kv.Key,StringComparer.Ordinal).ToDictionary(kv=>kv.Key,kv=>kv.Value)}},true)+"\n";
        }
        public static LocalPreset Parse(string json){
            Need(json!=null&&new UTF8Encoding(false,true).GetByteCount(json)<=Limit,"Preset exceeds size limit.");
            var d=MiniJson.Parse(json) as Dictionary<string,object>;
            Need(d!=null&&d.Count==5&&MiniJson.Str(d,"schema")=="forge-local-preset-1","Unknown preset schema; upstream INI presets require explicit migration.");
            object raw;Need(d.TryGetValue("settings",out raw),"Missing settings.");
            var map=raw as Dictionary<string,object>;Need(map!=null&&map.Values.All(x=>x is string),"Invalid preset values.");
            var p=new LocalPreset{Name=MiniJson.Str(d,"name"),Group=MiniJson.Str(d,"group"),Description=MiniJson.Str(d,"description"),Settings=map.ToDictionary(x=>x.Key,x=>(string)x.Value,StringComparer.Ordinal)};
            Validate(p);return p;
        }
        public static LocalPreset ParseAny(string text){
            Need(text!=null&&new UTF8Encoding(false,true).GetByteCount(text)<=Limit,"Preset exceeds size limit.");
            text=text.TrimStart('\uFEFF',' ','\r','\n','\t');
            return text.StartsWith("{",StringComparison.Ordinal)?Parse(text):ParseLegacy(text);
        }
        // Explicit mapping of known upstream 4.1 fields. Never copy arbitrary
        // INI keys or silently discard unsupported settings.
        public static LocalPreset ParseLegacy(string text){
            Need(text!=null&&new UTF8Encoding(false,true).GetByteCount(text)<=Limit,"Preset exceeds size limit.");
            var meta=new Dictionary<string,string>(StringComparer.Ordinal);
            var values=new Dictionary<string,string>(StringComparer.Ordinal);
            bool section=false;
            foreach(string raw in text.TrimStart('\uFEFF').Replace("\r","").Split('\n')){
                string line=raw.Trim();if(line.Length==0||line.StartsWith(";")||line.StartsWith("#"))continue;
                if(line=="[settings]"){Need(!section,"Duplicate settings section.");section=true;continue;}
                int i=line.IndexOf('=');Need(i>0,"Invalid upstream preset line.");
                string key=line.Substring(0,i).Trim(),value=line.Substring(i+1).Trim();
                var map=section?values:meta;
                Need(!map.ContainsKey(key),"Duplicate preset field: "+key);
                if(!section)Need(new[]{"name","group","description"}.Contains(key),"Unknown preset metadata: "+key);
                map.Add(key,value);
            }
            Need(section&&meta.ContainsKey("name")&&values.Count>0,"Missing preset name or settings.");
            var p=new LocalPreset{Name=meta["name"],Group=meta.ContainsKey("group")?meta["group"]:"Imported",Description=meta.ContainsKey("description")?meta["description"]:"Imported upstream preset"};
            foreach(var kv in values){
                string v=kv.Value;
                switch(kv.Key){
                    case "format":
                        var fmts=Formats.All.Where(candidate=>!candidate.Dynamic&&candidate.Label==v).ToArray();
                        Need(fmts.Length==1,"Unavailable upstream format: "+v);
                        var f=fmts[0];
                        p.Settings.Add("category",f.Kind.ToString());p.Settings.Add("format",v);
                        p.Settings.Add("format_identity",MiniJson.Write(new[]{f.Kind.ToString(),"0",f.Label??"",f.Ext??"",f.Muxer??"",f.VCodec??"",f.ACodec??"",f.Extra??"",f.Image2?"1":"0"}));break;
                    case "vcodec":
                        Need(Formats.VideoCodecs.Any(c=>c.Key==v),"Unavailable upstream video codec: "+v);
                        p.Settings.Add("video_codec",v);p.Settings.Add("video_encoder_identity","");break;
                    case "acodec":
                        Need(Formats.AudioCodecsForVideo.Any(c=>c.Key==v),"Unavailable upstream audio codec: "+v);
                        p.Settings.Add("audio_codec",v);p.Settings.Add("audio_encoder_identity","");break;
                    case "quality":
                        p.Settings.Add("quality",LegacyIndex(v,new[]{"Maximum","Very high (recommended)","Balanced","Compact","Very compact"}));break;
                    case "preset":
                        p.Settings.Add("preset",LegacyIndex(v,new[]{"Ultra fast","Very fast","Fast","Medium","Slow (better)","Very slow (best)"}));break;
                    case "akbps":
                        Need(new[]{"Auto","64","96","128","160","192","256","320","448","640"}.Contains(v),"Unavailable upstream audio bitrate: "+v);
                        p.Settings.Add("audio_bitrate",v);break;
                    case "normalize":
                        Need(v=="0"||v=="1","Invalid normalization flag.");p.Settings.Add("normalize",v);break;
                    case "loud_target":
                        Need(new[]{"0","1","2"}.Contains(v),"Unavailable measured loudness target.");
                        p.Settings.Add("measured_loudness",v);break;
                    default:throw new InvalidOperationException("Unsupported upstream preset setting: "+kv.Key);
                }
            }
            if(p.Settings.ContainsKey("measured_loudness")){
                // Upstream uses normalize=1 together with loud_target.
                // Lite has a separate measured mode; single-pass normalization
                // must be disabled rather than combined with measured mode.
                p.Settings["normalize"]="0";
            }
            Validate(p);return p;
        }
        static string LegacyIndex(string value,string[] options){
            int i;Need(Int32.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out i)&&i>=0&&i<options.Length,"Invalid upstream option index: "+value);
            return options[Int32.Parse(value,System.Globalization.CultureInfo.InvariantCulture)];
        }
        static string LocalPath(string path,bool directory,bool create){
            Need(!String.IsNullOrWhiteSpace(path)&&path.Length>=3&&Char.IsLetter(path[0])&&path[1]==':'&&path[2]=='\\'&&path.Substring(2).IndexOf(':')<0&&Path.GetFullPath(path)==path,"Preset path must be absolute and local.");
            var drive=new DriveInfo(Path.GetPathRoot(path));Need(drive.DriveType==DriveType.Fixed||drive.DriveType==DriveType.Removable||drive.DriveType==DriveType.Ram,"Preset path must be on ordinary local storage.");
            string folder=directory?path:Path.GetDirectoryName(path);
            var dirs=new Stack<DirectoryInfo>();for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)dirs.Push(d);
            foreach(var d in dirs){
                if(!d.Exists){Need(create,"Preset directory not found.");Directory.CreateDirectory(d.FullName);d.Refresh();}
                Need((d.Attributes&FileAttributes.ReparsePoint)==0,"Preset directory is a reparse point.");
            }
            if(!directory){
                Need(String.Equals(Path.GetExtension(path),".forgepreset",StringComparison.OrdinalIgnoreCase),"Expected a .forgepreset file.");
                if(File.Exists(path))Need((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"Preset file is a reparse point.");
            }
            return path;
        }
        public static LocalPreset Import(string path){
            if(Path.GetExtension(path).Equals(".forgepreset",StringComparison.OrdinalIgnoreCase))return Read(path);
            Need(Path.GetExtension(path).Equals(".txt",StringComparison.OrdinalIgnoreCase),"Expected .forgepreset or .txt.");
            return ReadData(AdvancedRecovery.RequireLocalResource(path));
        }
        public static LocalPreset Read(string path){return ReadData(LocalPath(path,false,false));}
        static LocalPreset ReadData(string path){
            string text;
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Need(f.Length<=Limit,"Preset exceeds size limit.");
                using(var sr=new StreamReader(f,new UTF8Encoding(false,true),false))text=sr.ReadToEnd();
            }
            var p=ParseAny(text);p.Path=path;return p;
        }
        public static void Export(string path,LocalPreset preset){
            path=LocalPath(path,false,false);
            byte[] bytes=new UTF8Encoding(false,true).GetBytes(Serialize(preset));
            Need(bytes.Length<=Limit,"Preset exceeds size limit.");
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";bool created=false;
            try{
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;f.Write(bytes,0,bytes.Length);f.Flush(true);}
                LocalPath(path,false,false);File.Move(tmp,path); // never overwrite
            }finally{if(created&&File.Exists(tmp))File.Delete(tmp);}
        }
        public static LocalPreset Install(string root,LocalPreset preset){
            root=LocalPath(root,true,true);
            string path=System.IO.Path.Combine(root,Guid.NewGuid().ToString("N")+".forgepreset");
            Export(path,preset);return Read(path);
        }
        public static List<LocalPreset> Load(string root,List<string> errors){
            var result=new List<LocalPreset>();
            if(!Directory.Exists(root))return result;
            LocalPath(root,true,false);
            foreach(string f in Directory.EnumerateFiles(root,"*.forgepreset").OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).Take(1000)){
                try{result.Add(Read(f));}catch(Exception ex){errors.Add(System.IO.Path.GetFileName(f)+": "+ex.Message);}
            }
            return result;
        }
        public static void Delete(string root,LocalPreset p){
            Need(p!=null&&!p.BuiltIn&&!String.IsNullOrEmpty(p.Path),"Built-in or uninstalled presets cannot be deleted.");
            root=LocalPath(root,true,false);
            string path=LocalPath(p.Path,false,false);
            Need(String.Equals(System.IO.Path.GetDirectoryName(path),root,StringComparison.OrdinalIgnoreCase),"Preset is not in the local library.");
            var actual=Read(path);Need(Serialize(actual)==Serialize(p),"Preset changed on disk; refresh before deleting.");
            File.Delete(path);
        }
        static LocalPreset Built(string name,string group,string desc,params string[] kv){
            var p=new LocalPreset{Name=name,Group=group,Description=desc,BuiltIn=true};
            for(int i=0;i<kv.Length;i+=2)p.Settings.Add(kv[i],kv[i+1]);
            if(p.Settings.ContainsKey("format")){
                var fmt=Formats.All.Single(f=>!f.Dynamic&&f.Label==p.Settings["format"]);
                p.Settings.Add("category",fmt.Kind.ToString());
                p.Settings.Add("format_identity",MiniJson.Write(new[]{fmt.Kind.ToString(),"0",fmt.Label??"",fmt.Ext??"",fmt.Muxer??"",fmt.VCodec??"",fmt.ACodec??"",fmt.Extra??"",fmt.Image2?"1":"0"}));
            }
            if(p.Settings.ContainsKey("video_codec"))p.Settings.Add("video_encoder_identity","");
            if(p.Settings.ContainsKey("audio_codec"))p.Settings.Add("audio_encoder_identity","");
            Validate(p);return p;
        }
        public static List<LocalPreset> BuiltIns(){
            return new List<LocalPreset>{
                Built("Web universal (H.264 + AAC)","Delivery","MP4, H.264, AAC 192 kb/s.","format","MP4 — H.264 + AAC (universal)","video_codec","h264","audio_codec","aac","quality","Balanced","preset","Fast","audio_bitrate","192"),
                Built("Small file (VP9 / Opus WebM)","Archive","VP9/Opus in WebM.","format","WEBM — VP9 + Opus (web)","video_codec","vp9","audio_codec","opus","quality","Compact","preset","Medium"),
                Built("Broadcast loudness (EBU R128)","Audio","Measured -23 LUFS; existing route restrictions apply.","normalize","0","measured_loudness","1"),
                Built("Podcast voice (-16 LUFS)","Audio","Measured -16 LUFS, 128 kb/s.","normalize","0","measured_loudness","0","audio_bitrate","128"),
                Built("Editing intermediate (ProRes 422 HQ)","Editing","ProRes 422 HQ MOV.","format","MOV — Apple ProRes 422 HQ","video_codec","prores","audio_codec","pcm24")
            };
        }
    }
}
