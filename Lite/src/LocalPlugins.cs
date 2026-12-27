using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace FFmpegForge
{
    public sealed class LocalPlugin
    {
        public string Directory,Name,Category,Description,Author,Version,Type,Chain;
        public bool Enabled;
        public string Exe,Args,OutExt,ManifestHash;
        public List<TParam> Parameters=new List<TParam>();
        public LocalPreset Preset;
    }
    // Data-only filters/presets retain existing admission rules.
    // Local tool plugins require explicit executable/template trust.
    public static class LocalPlugins
    {
        public static string Root{get{return Path.Combine(AppPaths.Portable?AppPaths.AppDir:AppPaths.DataDir,"Plugins");}}
        const int Limit=65536;
        static void Need(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
        static string Folder(string p,bool create){
            Need(!String.IsNullOrEmpty(p)&&p.Length>=3&&Char.IsLetter(p[0])&&p[1]==':'&&p[2]=='\\'&&p.Substring(2).IndexOf(':')<0&&Path.GetFullPath(p)==p,"Plugin folder must be local and absolute.");
            var drive=new DriveInfo(Path.GetPathRoot(p));Need(drive.DriveType==DriveType.Fixed||drive.DriveType==DriveType.Removable||drive.DriveType==DriveType.Ram,"Plugin folder must be on ordinary local storage.");
            var stack=new Stack<DirectoryInfo>();for(var d=new DirectoryInfo(p);d!=null;d=d.Parent)stack.Push(d);
            foreach(var d in stack){
                if(!d.Exists){Need(create,"Plugin folder missing.");Directory.CreateDirectory(d.FullName);d.Refresh();}
                Need((d.Attributes&FileAttributes.ReparsePoint)==0,"Plugin folder is a reparse point.");
            }
            return p;
        }
        public static string OpenFolder(string root){return Folder(root,true);}
        static string ReadText(string p,int limit=Limit){
            AdvancedRecovery.RequireLocalResource(p);
            using(var f=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Need(f.Length<=limit,"Plugin data exceeds size limit.");
                using(var rd=new StreamReader(f,new UTF8Encoding(false,true),true))return rd.ReadToEnd();
            }
        }
        static string Text(string s,int max,bool required){
            Need(s!=null&&s.Length<=max&&(!required||s.Trim().Length>0)&&!s.Any(Char.IsControl),"Invalid plugin text.");
            return s;
        }
        static double Number(string s,double min,double max){
            double n;
            Need(Double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&!Double.IsNaN(n)&&!Double.IsInfinity(n)&&n>=min&&n<=max,"Invalid plugin number.");
            return n;
        }
        static bool Choice(string s){return new[]{"PI/8","PI/5","PI/3.5","vintage","none","t","u","t+u","0","1"}.Contains(s);}
        static TParam Parameter(string value,bool tool=false){
            var a=value.Split('|');Need(a.Length>=4&&Regex.IsMatch(a[0],@"\A[a-z][a-z0-9_]{0,23}\z")&&!new[]{"tofilters","input","output","plugin","ffmpeg"}.Contains(a[0]),"Invalid plugin parameter key.");
            string label=Text(a[1],100,true);
            if(a[2]=="number"){
                Need(a.Length==6,"Numeric parameter needs min/max/default.");
                double lo=Number(a[3],-100,100),hi=Number(a[4],lo,100),d=Number(a[5],lo,hi);
                Need(new[]{lo,hi,d}.All(x=>Math.Abs(x-Math.Round(x,2))<1e-8),"Numeric plugin parameters use at most two decimals.");
                return TParam.Num(a[0],label,lo,hi,d,0.01,2);
            }
            if(a[2]=="choice"){
                Need(a.Length==5,"Choice parameter needs default index and choices.");
                var values=a[4].Split(',');int index;
                Need(values.Length>=1&&values.Length<=16&&values.All(v=>tool?!String.IsNullOrWhiteSpace(v)&&v.Length<=256&&!v.Any(Char.IsControl):Choice(v))&&Int32.TryParse(a[3],out index)&&index>=0&&index<values.Length,"Unsafe or invalid plugin choice.");
                return TParam.Pick(a[0],label,Int32.Parse(a[3],CultureInfo.InvariantCulture),values);
            }
            if(a[2]=="bool"){Need(a.Length==4&&(a[3]=="0"||a[3]=="1"),"Invalid bool.");return TParam.Bool(a[0],label,a[3]=="1");}
            if(tool&&a[2]=="text"&&a.Length==4)return TParam.Text(a[0],label,Text(a[3],2048,false));
            throw new InvalidOperationException("Unsupported plugin parameter.");
        }
        public static LocalPlugin Parse(string text){
            Need(text!=null&&text.Length<=Limit,"Plugin manifest too large.");
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);var rawParameters=new List<string>();
            foreach(var raw in text.Replace("\r","").Split('\n')){
                string line=raw.Trim();if(line.Length==0||line.StartsWith(";")||line.StartsWith("#"))continue;
                int i=line.IndexOf('=');Need(i>0,"Invalid plugin manifest line.");
                string key=line.Substring(0,i).Trim(),value=line.Substring(i+1).Trim();
                if(key=="param"){Need(rawParameters.Count<12,"Too many parameters.");rawParameters.Add(value);continue;}
                Need(new[]{"name","type","category","description","author","version","chain","output_ext","exe","args"}.Contains(key)&&!fields.ContainsKey(key),"Unknown, duplicate or executable plugin field: "+key);
                fields.Add(key,value);
            }
            Func<string,string,string> get=(k,d)=>fields.ContainsKey(k)?fields[k]:d;
            bool tool=get("type","filter")=="tool";
            var parameters=rawParameters.Select(v=>Parameter(v,tool)).ToList();
            var p=new LocalPlugin{Name=Text(get("name",""),120,true),Category=Text(get("category","Looks"),80,true),Description=Text(get("description",""),1024,false),Author=Text(get("author",""),120,false),Version=Text(get("version",""),40,false),Type=get("type","filter"),Chain=get("chain",""),Parameters=parameters,Enabled=false};
            Need(parameters.Select(x=>x.Key).Distinct(StringComparer.Ordinal).Count()==parameters.Count,"Duplicate plugin parameter.");
            Need(p.Type=="filter"||p.Type=="preset"||tool,"Unknown plugin type.");
            Need(tool||(!fields.ContainsKey("exe")&&!fields.ContainsKey("args")),"Executable fields require type=tool.");
            if(tool){
                p.Exe=Text(get("exe","ffmpeg"),1024,true);p.Args=Text(get("args",""),8192,true);p.OutExt=get("output_ext",".mp4");
                if(!p.OutExt.StartsWith("."))p.OutExt="."+p.OutExt;
                Need(p.Chain==""&&Regex.IsMatch(p.OutExt,@"\A\.[a-zA-Z0-9]{1,12}\z"),"Invalid tool output or filter chain.");
                Need(p.Exe=="ffmpeg"||p.Exe=="ffprobe"||(!Path.IsPathRooted(p.Exe)&&p.Exe.IndexOf(':')<0&&Path.GetExtension(p.Exe).Equals(".exe",StringComparison.OrdinalIgnoreCase)&&p.Exe.Split('\\','/').All(x=>x!=""&&x!="."&&x!=".."&&!x.EndsWith(".")&&!x.EndsWith(" "))),"Tool executable must be ffmpeg, ffprobe or an EXE relative to the plugin folder.");
                Need(!p.Args.Contains("{output}")||p.Args.Contains("{input}"),"An output placeholder requires an input.");
                var keys=new HashSet<string>(parameters.Select(x=>x.Key).Concat(new[]{"input","output","plugin","ffmpeg"}));
                Need(Regex.Matches(p.Args,@"\{([a-zA-Z0-9_]+)\}").Cast<Match>().All(m=>keys.Contains(m.Groups[1].Value)),"Unknown tool argument placeholder.");
                return p;
            }
            if(p.Type=="filter"){
                Need(get("output_ext",".mkv")==".mkv","Local filter plugins export MKV; other containers are not yet admitted.");
                Need(p.Chain.Length>0&&p.Chain.Length<=2048,"Invalid filter chain.");
                foreach(var prm in parameters)Need(p.Chain.Contains("{"+prm.Key+"}"),"Unused parameter: "+prm.Key);
                // Validate all numeric extrema and choices, not just the default.
                var defaults=Defaults(p);Chain(p,defaults);
                foreach(var prm in parameters){
                    if(prm.Kind=="num"){defaults.V[prm.Key]=prm.Min;Chain(p,defaults);defaults.V[prm.Key]=prm.Max;Chain(p,defaults);}
                    else if(prm.Kind=="choice"){for(int i=0;i<prm.Choices.Length;i++){defaults.V[prm.Key]=i;Chain(p,defaults);}}
                    else{defaults.V[prm.Key]=false;Chain(p,defaults);defaults.V[prm.Key]=true;Chain(p,defaults);}
                    defaults=Defaults(p);
                }
            }else Need(p.Chain==""&&parameters.Count==0&&!fields.ContainsKey("output_ext"),"Preset plugin must contain data only.");
            return p;
        }
        public static TCtx Defaults(LocalPlugin p){
            var c=new TCtx();
            foreach(var prm in p.Parameters)c.V.Add(prm.Key,prm.Kind=="num"?(object)prm.Def:prm.Kind=="choice"?(object)prm.DefI:prm.Kind=="text"?(object)prm.DefS:(object)prm.DefB);
            return c;
        }
        static bool Num(string s,double lo,double hi){double n;return Double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&!Double.IsNaN(n)&&!Double.IsInfinity(n)&&n>=lo&&n<=hi;}
        static bool Options(string value,Dictionary<string,double[]> ranges){
            var seen=new HashSet<string>();
            foreach(string opt in value.Split(':')){
                int i=opt.IndexOf('=');if(i<=0)return false;
                string k=opt.Substring(0,i);double[] range;
                if(!ranges.TryGetValue(k,out range)||!seen.Add(k)||!Num(opt.Substring(i+1),range[0],range[1]))return false;
            }
            return seen.Count>0;
        }
        static void ValidateChain(string chain){
            Need(chain.Length<=2048&&Regex.IsMatch(chain,@"\A[a-zA-Z0-9_.,:=/+\-]+\z"),"Unsafe filter expression.");
            var filters=chain.Split(',');Need(filters.Length<=12,"Too many filters.");
            foreach(string f in filters){
                int i=f.IndexOf('=');string name=i<0?f:f.Substring(0,i),v=i<0?"":f.Substring(i+1);
                bool ok=false;
                switch(name){
                    case "hflip":case "vflip":case "negate":case "null":ok=i<0;break;
                    case "eq":ok=Options(v,new Dictionary<string,double[]>{{"brightness",new[]{-1d,1d}},{"contrast",new[]{0d,2d}},{"saturation",new[]{0d,3d}},{"gamma",new[]{0.1,3d}}});break;
                    case "colorbalance":ok=Options(v,new[]{"rs","gs","bs","rm","gm","bm","rh","gh","bh"}.ToDictionary(k=>k,k=>new[]{-1d,1d}));break;
                    case "curves":ok=v=="preset=vintage";break;
                    case "noise":
                        var a=v.Split(':');ok=a.Length==2&&a[0].StartsWith("alls=")&&Num(a[0].Substring(5),0,30)&&new[]{"allf=t","allf=u","allf=t+u"}.Contains(a[1]);break;
                    case "vignette":ok=new[]{"angle=PI/8","angle=PI/5","angle=PI/3.5"}.Contains(v);break;
                }
                Need(ok,"Unsupported or unsafe filter: "+name);
            }
        }
        public static string Chain(LocalPlugin p,TCtx c){
            Need(p.Type=="filter","Not a filter plugin.");
            string chain=p.Chain;
            foreach(var prm in p.Parameters){
                object raw;Need(c.V.TryGetValue(prm.Key,out raw),"Missing parameter: "+prm.Key);
                string v;
                if(prm.Kind=="num"){Need(raw is double,"Invalid numeric parameter.");double n=(double)raw;Need(!Double.IsNaN(n)&&!Double.IsInfinity(n)&&n>=prm.Min&&n<=prm.Max,"Parameter out of range.");v=Fx.F(n);}
                else if(prm.Kind=="choice"){Need(raw is int&&(int)raw>=0&&(int)raw<prm.Choices.Length,"Invalid choice.");v=prm.Choices[(int)raw];}
                else{Need(raw is bool,"Invalid bool.");v=(bool)raw?"1":"0";}
                chain=chain.Replace("{"+prm.Key+"}",v);
            }
            ValidateChain(chain);return chain;
        }
        public static LocalPlugin Read(string dir){
            dir=Folder(dir,false);
            string manifest=ReadText(Path.Combine(dir,"plugin.ini")),preset=Path.Combine(dir,"preset.forgepreset");
            var p=ParsePackage(manifest,File.Exists(preset)?ReadText(preset,262144):null);p.Directory=dir;
            p.ManifestHash=HashText(manifest);
            string flag=Path.Combine(dir,"enabled");
            p.Enabled=File.Exists(flag)&&ReadText(flag)=="forge-local-plugin-1\n";
            if(p.Type=="preset")p.Preset.Path=Path.Combine(dir,"plugin.ini");
            return p;
        }
        public static List<LocalPlugin> Load(string root,List<string> errors){
            var result=new List<LocalPlugin>();if(!Directory.Exists(root))return result;
            Folder(root,false);
            foreach(string d in Directory.EnumerateDirectories(root).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).Take(256)){
                try{Folder(d,false);if(File.Exists(Path.Combine(d,"plugin.ini")))result.Add(Read(d));}catch(Exception ex){errors.Add(Path.GetFileName(d)+": "+ex.Message);}
            }
            return result;
        }
        static void WriteNew(string p,string text){
            using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] b=new UTF8Encoding(false).GetBytes(text);f.Write(b,0,b.Length);f.Flush(true);
            }
        }
        // Read only two recognized data files into memory, never extract an archive
        // path or copy an executable. Validate the whole package before publishing.
        static string ZipText(ZipArchiveEntry e,int limit){
            Need(e.Length>=0&&e.Length<=limit,"Plugin ZIP entry exceeds size limit.");
            using(var stream=e.Open())using(var b=new MemoryStream()){
                byte[] buffer=new byte[8192];int n;
                while((n=stream.Read(buffer,0,buffer.Length))>0){
                    Need(b.Length+n<=limit,"Plugin ZIP entry exceeds size limit.");b.Write(buffer,0,n);
                }
                var bytes=b.ToArray();int start=bytes.Length>=3&&bytes[0]==239&&bytes[1]==187&&bytes[2]==191?3:0;
                return new UTF8Encoding(false,true).GetString(bytes,start,bytes.Length-start);
            }
        }
        public static LocalPlugin InstallZip(string root,string archive){
            AdvancedRecovery.RequireLocalResource(archive);
            Need(Path.GetExtension(archive).Equals(".zip",StringComparison.OrdinalIgnoreCase),"Expected local ZIP.");
            string manifest=null,presetText=null,prefix=null;
            using(var fs=new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Need(fs.Length<=1048576,"Data plugin ZIP exceeds 1 MiB.");
                using(var zip=new ZipArchive(fs,ZipArchiveMode.Read,false)){
                    Need(zip.Entries.Count>=1&&zip.Entries.Count<=4,"Unexpected plugin ZIP entries.");
                    var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var e in zip.Entries){
                        string name=e.FullName;
                        Need(!String.IsNullOrEmpty(name)&&name.Length<=180&&!name.Contains("\\")&&!name.Contains(":")&&!name.StartsWith("/")&&!name.Any(Char.IsControl),"Unsafe ZIP entry.");
                        bool folder=name.EndsWith("/");
                        var parts=name.TrimEnd('/').Split('/');
                        Need(parts.Length>=1&&parts.Length<=2&&parts.All(x=>x!=""&&x!="."&&x!=".."&&!x.EndsWith(".")&&!x.EndsWith(" ")),"Unsafe ZIP path.");
                        Need(seen.Add(name),"Duplicate ZIP entry.");
                        if(folder){
                            Need(parts.Length==1&&e.Length==0,"Unexpected ZIP directory.");
                            if(prefix==null)prefix=parts[0]+"/";else Need(prefix==parts[0]+"/","Multiple plugin folders.");
                            continue;
                        }
                        string parent=parts.Length==2?parts[0]+"/":"";
                        if(prefix==null)prefix=parent;else Need(prefix==parent,"Multiple plugin folders.");
                        string file=parts[parts.Length-1];
                        if(file=="plugin.ini"){Need(manifest==null,"Duplicate manifest.");manifest=ZipText(e,Limit);}
                        else if(file=="preset.forgepreset"){Need(presetText==null,"Duplicate preset.");presetText=ZipText(e,262144);}
                        else throw new InvalidOperationException("Unexpected ZIP entry: "+file+"; data-only plugins cannot contain programs, scripts or other files.");
                    }
                }
            }
            Need(manifest!=null,"Plugin ZIP missing plugin.ini.");
            var p=ParsePackage(manifest,presetText);
            Need(p.Type!="tool","ZIP import remains data-only; place reviewed tool folders directly in Plugins.");
            return Publish(root,manifest,p);
        }
        static LocalPlugin ParsePackage(string manifest,string presetText){
            // Upstream preset plugins keep the settings in the manifest.
            manifest=manifest.Replace("\r","");
            int split=manifest.IndexOf("\n[settings]",StringComparison.Ordinal);
            if(split>=0){
                Need(presetText==null,"Ambiguous preset plugin data.");
                string head=manifest.Substring(0,split);
                var p=Parse(head);
                Need(p.Type=="preset","Settings are only valid in a preset plugin.");
                p.Preset=LocalPresets.ParseLegacy("name = "+p.Name+"\ngroup = "+p.Category+"\ndescription = "+p.Description+manifest.Substring(split));
                return p;
            }
            var q=Parse(manifest);
            if(q.Type=="preset"){Need(presetText!=null,"Preset plugin missing preset data.");q.Preset=LocalPresets.ParseAny(presetText);}
            else Need(presetText==null,"Unexpected preset in filter plugin.");
            return q;
        }
        public static LocalPlugin Install(string root,string manifest){
            AdvancedRecovery.RequireLocalResource(manifest);
            Need(Path.GetFileName(manifest)=="plugin.ini","Select plugin.ini.");
            string text=ReadText(manifest),preset=Path.Combine(Path.GetDirectoryName(manifest),"preset.forgepreset");
            var src=ParsePackage(text,File.Exists(preset)?ReadText(preset,262144):null);
            Need(src.Type!="tool"||src.Exe=="ffmpeg"||src.Exe=="ffprobe","Place the reviewed tool folder and its EXE directly in Plugins, then refresh.");
            return Publish(root,text,src);
        }
        static LocalPlugin Publish(string root,string manifest,LocalPlugin src){
            manifest=manifest.Replace("\r","");
            root=Folder(root,true);
            string dest=Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dest);
            try{
                WriteNew(Path.Combine(dest,"plugin.ini"),manifest);
                if(src.Type=="preset"&&manifest.IndexOf("\n[settings]",StringComparison.Ordinal)<0)LocalPresets.Export(Path.Combine(dest,"preset.forgepreset"),src.Preset);
                return Read(dest);
            }catch{foreach(string f in new[]{"plugin.ini","preset.forgepreset"})try{File.Delete(Path.Combine(dest,f));}catch{}try{Directory.Delete(dest);}catch{}throw;}
        }
        public static void Enable(string root,LocalPlugin p,bool enabled){
            root=Folder(root,false);string dir=Folder(p.Directory,false);
            Need(String.Equals(Path.GetDirectoryName(dir),root,StringComparison.OrdinalIgnoreCase),"Plugin is not in this library.");
            Read(dir);string flag=Path.Combine(dir,"enabled");
            if(enabled){
                if(File.Exists(flag)){Need(ReadText(flag)=="forge-local-plugin-1\n","Unrecognized enable marker.");return;}
                WriteNew(flag,"forge-local-plugin-1\n");
            }else if(File.Exists(flag)){Need(ReadText(flag)=="forge-local-plugin-1\n","Unrecognized enable marker.");File.Delete(flag);}
        }
        public const string Example="name = Vintage film look\ntype = filter\ncategory = Looks\nauthor = FFmpeg Forge\nversion = 1.0\ndescription = Warm faded colours, soft vignette and fine grain.\nparam = warmth|Warmth|number|0|0.4|0.15\nparam = grain|Grain|number|0|30|10\nparam = vignette|Vignette angle|choice|1|PI/8,PI/5,PI/3.5\nchain = colorbalance=rs={warmth}:bs=-{warmth},curves=preset=vintage,noise=alls={grain}:allf=t,vignette=angle={vignette}\n";
        public static LocalPlugin CreateExample(string root){
            root=Folder(root,true);string dir=Path.Combine(root,"vintage-look");
            if(Directory.Exists(dir))return Read(dir);
            Directory.CreateDirectory(dir);WriteNew(Path.Combine(dir,"plugin.ini"),Example);return Read(dir);
        }
        public static IEnumerable<LocalPreset> PresetEntries(string root,List<string> errors){
            foreach(var p in Load(root,errors).Where(x=>x.Enabled&&x.Type=="preset"))yield return p.Preset;
        }
        public static string ReviewedChain(LocalPlugin p,TCtx c){
            var current=Read(p.Directory);
            Need(current.Enabled&&current.Type=="filter"&&current.Chain==p.Chain&&current.Name==p.Name&&SameParameters(current,p),"Plugin changed or disabled; reopen Toolbox.");
            return Chain(current,c);
        }
        public static void ValidateFilter(string chain){ValidateChain(chain);}
        public static string Export(LocalPlugin p,TCtx c,string source){
            string chain=ReviewedChain(p,c);source=AdvancedRecovery.RequireLocalResource(source);
            Need(Path.GetExtension(source).Equals(".mkv",StringComparison.OrdinalIgnoreCase),"Filter plugin input must be local MKV.");
            // Force the input demuxer during the actual encode; refuse playlists.
            string raw=Fx.Probe("-protocol_whitelist file -f matroska -show_format -show_streams -show_chapters -of json "+Fx.Q(source));
            var inventory=MiniJson.Parse(raw) as Dictionary<string,object>;Need(inventory!=null,"Invalid local MKV.");
            object streams=null,chapters=null;
            Need(inventory.TryGetValue("streams",out streams)&&streams is List<object>&&inventory.TryGetValue("chapters",out chapters)&&chapters is List<object>,"Invalid source inventory.");
            var ss=(List<object>)streams;
            Need(ss.Count(x=>MiniJson.Str(x,"codec_type")=="video")==1&&ss.All(x=>new[]{"video","audio"}.Contains(MiniJson.Str(x,"codec_type")))&&((List<object>)chapters).Count==0,"Only one video, optional audio and no other streams/chapters are admitted.");
            var video=ss.Single(x=>MiniJson.Str(x,"codec_type")=="video");
            foreach(var tag in new[]{new[]{"pix_fmt","yuv420p"},new[]{"field_order","progressive"},new[]{"color_primaries","bt709"},new[]{"color_transfer","bt709"},new[]{"color_space","bt709"},new[]{"color_range","tv"}})
                Need(MiniJson.Str(video,tag[0])==tag[1],"Plugin requires "+tag[0]+"="+tag[1]+"; found "+(MiniJson.Str(video,tag[0])??"unmarked")+".");
            var j=Fx.Info(source);Need(j.Probed&&j.HasVideo&&j.Width>0&&j.Height>0&&j.Duration>0,"Plugin source probe failed.");
            string dir=Folder(Path.GetDirectoryName(source),false);
            string output=Fx.OutPath(source,"plugin",".mkv",dir),tmp=Path.Combine(dir,".forge-plugin-"+Guid.NewGuid().ToString("N")+".mkv");
            bool owned=false;var stamp=new FileInfo(source);long size=stamp.Length;DateTime write=stamp.LastWriteTimeUtc;
            try{
                Toolkit.CheckCancel(c.Cancel);Need(!File.Exists(tmp),"Staging path exists.");owned=true;
                string err;int code=c.Ff("-protocol_whitelist file -f matroska -i "+Fx.Q(source)+" -map 0:v:0 -map 0:a? -vf "+Fx.Q(chain+",format=yuv420p,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709")+" -c:v ffv1 -c:a copy -sn -dn -map_chapters -1 -f matroska "+Fx.Q(tmp),j.Duration,out err);
                Toolkit.CheckCancel(c.Cancel);Need(code==0,"Plugin encode failed: "+err);
                var o=Fx.Info(tmp);Need(o.Probed&&o.VideoCodec=="ffv1"&&o.Width==j.Width&&o.Height==j.Height&&o.AudioStreams==j.AudioStreams&&Math.Abs(o.Duration-j.Duration)<0.1,"Plugin output differs in stream count, size or duration.");
                stamp.Refresh();Need(stamp.Exists&&stamp.Length==size&&stamp.LastWriteTimeUtc==write,"Source changed.");
                Folder(dir,false);File.Move(tmp,output);return output;
            }finally{if(owned)try{File.Delete(tmp);}catch{}}
        }
        static bool SameParameters(LocalPlugin a,LocalPlugin b){
            return a.Parameters.Count==b.Parameters.Count&&a.Parameters.Zip(b.Parameters,(x,y)=>x.Key==y.Key&&x.Kind==y.Kind&&x.Min==y.Min&&x.Max==y.Max&&x.Def==y.Def&&x.DefI==y.DefI&&x.DefB==y.DefB&&(x.Choices??new string[0]).SequenceEqual(y.Choices??new string[0])).All(x=>x);
        }
        static string HashText(string text){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");}
        public static string ToolExecutable(LocalPlugin p){
            Need(p.Type=="tool","Not a tool plugin.");
            string dir=Folder(p.Directory,false);
            string exe=p.Exe=="ffmpeg"?Runner.FFmpeg:p.Exe=="ffprobe"?Runner.FFprobe:Path.GetFullPath(Path.Combine(dir,p.Exe));
            Need(!String.IsNullOrEmpty(exe),"Tool executable not configured.");
            exe=Path.GetFullPath(exe);
            if(p.Exe!="ffmpeg"&&p.Exe!="ffprobe")
                Need(exe.StartsWith(dir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Tool executable is outside plugin folder.");
            Need(Path.GetExtension(exe).Equals(".exe",StringComparison.OrdinalIgnoreCase),"Expected an executable.");
            return AdvancedRecovery.RequireLocalResource(exe);
        }
        public static string ToolArguments(LocalPlugin p,TCtx c,string input,string output){
            Need(p.Type=="tool","Not a tool plugin.");
            var values=new Dictionary<string,string>{{"input",input==null?"":Fx.Q(input)},{"output",output==null?"":Fx.Q(output)},{"plugin",Fx.Q(p.Directory)},{"ffmpeg",Fx.Q(Runner.FFmpeg)}};
            foreach(var prm in p.Parameters){
                object raw;Need(c.V.TryGetValue(prm.Key,out raw),"Missing parameter: "+prm.Key);
                string v;
                if(prm.Kind=="num"){Need(raw is double,"Invalid numeric parameter.");double n=(double)raw;Need(!Double.IsNaN(n)&&!Double.IsInfinity(n)&&n>=prm.Min&&n<=prm.Max,"Parameter out of range.");v=Fx.F(n);}
                else if(prm.Kind=="choice"){Need(raw is int&&(int)raw>=0&&(int)raw<prm.Choices.Length,"Invalid choice.");v=Fx.Q(prm.Choices[(int)raw]);}
                else if(prm.Kind=="text"){Need(raw is string,"Invalid text parameter.");v=Fx.Q(Text((string)raw,2048,false));}
                else{Need(raw is bool,"Invalid bool.");v=(bool)raw?"1":"0";}
                values.Add(prm.Key,v);
            }
            string args=Regex.Replace(p.Args,@"\{([a-zA-Z0-9_]+)\}",m=>values[m.Groups[1].Value]);
            Need(args.Length<30000,"Tool arguments exceed Windows command line limit.");
            return args;
        }
        public static string RunTool(LocalPlugin captured,TCtx c,string source){
            Toolkit.CheckCancel(c.Cancel);
            var p=Read(captured.Directory);
            Need(p.Enabled&&p.Type=="tool"&&p.ManifestHash==captured.ManifestHash,"Plugin changed or disabled; reopen Toolbox.");
            if(p.Args.Contains("{input}"))source=AdvancedRecovery.RequireLocalResource(source);
            else source=null;
            string output=source!=null&&p.Args.Contains("{output}")?Fx.OutPath(source,"tool",p.OutExt):null;
            string exe=ToolExecutable(p),args=ToolArguments(p,c,source,output);
            // Trust is not a sandbox. Keep trust outside imported plugin directories.
            using(var file=new FileStream(exe,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var sha=SHA256.Create()){
                string hash=BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
                string trustDir=Folder(Path.Combine(AppPaths.DataDir,"PluginTrust"),true);
                string marker=Path.Combine(trustDir,HashText(p.Directory.ToUpperInvariant())+".txt");
                string trust=hash+"\n"+p.ManifestHash+"\n"+exe+"\n";
                if(!File.Exists(marker)||ReadText(marker)!=trust){
                    Need(c.ConfirmLocalTool!=null&&c.ConfirmLocalTool("Run trusted local tool '"+p.Name+"' with your account permissions?\n\n"+exe+"\nSHA-256 "+hash+"\n\n"+args+"\n\nThis is not sandboxed. Trust only reviewed programs and arguments. Changes to the executable or manifest require approval again."),"Local tool was not approved.");
                    if(File.Exists(marker)){ReadText(marker);File.Delete(marker);}
                    WriteNew(marker,trust);
                }
                Toolkit.CheckCancel(c.Cancel);
                var latest=Read(p.Directory);
                Need(latest.Enabled&&latest.ManifestHash==p.ManifestHash&&ToolExecutable(latest)==exe,"Plugin changed before execution.");
                Need(output==null||(!File.Exists(output)&&!Directory.Exists(output)),"Tool output already exists.");
                c.Log(Path.GetFileName(exe)+" "+args);
                string err;int code=Runner.Run(exe,args,0,c.Progress,c.Log,c.Cancel,out err);
                Toolkit.CheckCancel(c.Cancel);
                Need(code==0,"Tool failed ("+code+"): "+err);
                if(output!=null)Need(File.Exists(output),"Tool did not create its expected output.");
                return output;
            }
        }
        public static IEnumerable<TTool> Tools(string root,List<string> errors,bool includeApply=false){
            foreach(var p in Load(root,errors).Where(x=>x.Enabled&&x.Type=="tool")){
                var captured=p;var tool=new TTool{Cat="Plugins · "+p.Category,Name=p.Name,Desc=p.Description+" (trusted local program; not sandboxed).",Input=p.Args.Contains("{input}")?"media":"none",Run=(c,f)=>RunTool(captured,c,f)};
                tool.P.AddRange(p.Parameters);if(tool.Input=="none")tool.RunAll=c=>RunTool(captured,c,null);yield return tool;
            }
            foreach(var p in Load(root,errors).Where(x=>x.Enabled&&x.Type=="filter")){
                var captured=p;var tool=new TTool{Cat="Plugins · "+p.Category,Name=p.Name,Desc=p.Description+" (local SDR MKV to FFV1, copied audio).",Run=(c,f)=>Export(captured,c,f)};
                tool.P.AddRange(p.Parameters);yield return tool;
                if(includeApply){
                    var add=new TTool{Cat=tool.Cat,Name=p.Name+" · Add filter",Desc="Append the configured local filter to the main conversion filter list; no encoding starts.",Input="none",RunAll=c=>{Need(c.Host!=null,"Main window is unavailable.");Toolkit.CheckCancel(c.Cancel);c.Host.AddVideoFilter(ReviewedChain(captured,c));return null;}};
                    add.P.AddRange(p.Parameters);yield return add;
                }
            }
        }
    }
}
