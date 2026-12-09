using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace FFmpegForge
{
    // Recovery stores data only; arbitrary FFmpeg expressions are not executed
    // by this codec. MainForm requires explicit review before a restored command runs.
    public static class AdvancedRecovery
    {
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static string Text(object o,int limit){
            var s=o as string;Need(s!=null&&s.Length<=limit&&s.IndexOf('\0')<0,"Invalid advanced setting text.");return s;
        }
        static List<object> Array(object o,int max){
            var a=o as List<object>;Need(a!=null&&a.Count<=max,"Invalid advanced settings list.");return a;
        }
        static bool Flag(object o){string s=Text(o,1);Need(s=="0"||s=="1","Invalid advanced flag.");return s=="1";}
        static string B(bool b){return b?"1":"0";}
        static string CanonicalPath(string path){
            Need(!String.IsNullOrWhiteSpace(path)&&path.Length<=32767&&path.Length>=3&&Char.IsLetter(path[0])&&path[1]==':'&&path[2]=='\\'&&path.Substring(2).IndexOf(':')<0&&path.IndexOfAny(new[]{'"','\r','\n','\0'})<0&&Path.GetFullPath(path)==path,"Resource requires an absolute local file path.");
            var drive=new DriveInfo(Path.GetPathRoot(path));
            Need(drive.DriveType==DriveType.Fixed||drive.DriveType==DriveType.Removable||drive.DriveType==DriveType.CDRom||drive.DriveType==DriveType.Ram,"Network/device resource paths are not supported.");
            // Check from the root downward before touching the target.
            var dirs=new Stack<DirectoryInfo>();
            for(var d=new DirectoryInfo(Path.GetDirectoryName(path));d!=null;d=d.Parent)dirs.Push(d);
            foreach(var d in dirs)Need(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)==0,"Resource directory missing or a reparse point.");
            var f=new FileInfo(path);Need(f.Exists&&(f.Attributes&FileAttributes.ReparsePoint)==0,"Resource missing or a reparse point.");
            return path;
        }
        public static string RequireLocalResource(string path){return CanonicalPath(path);}
        static string[] Stamp(string path){
            try{
                var f=new FileInfo(CanonicalPath(path));
                return new[]{path,f.Length.ToString(CultureInfo.InvariantCulture),f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)};
            }catch{return new[]{path??"","unavailable","unavailable"};}
        }
        static string Resource(object data){
            var a=Array(data,3);Need(a.Count==3,"Invalid resource reference.");
            string p=Text(a[0],32767),size=Text(a[1],32),time=Text(a[2],32);
            var now=Stamp(p);
            Need(now[1]!="unavailable"&&now[1]==size&&now[2]==time,"Resource missing, changed or unsafe: "+p);
            return p;
        }
        public static string SaveFilters(IEnumerable<FilterEntry> filters){
            return MiniJson.Write(filters.Select(f=>new object[]{f.Kind.ToString(),B(f.Enabled),f.Expr??"",f.Values==null?null:f.Values.OrderBy(x=>x.Key,StringComparer.Ordinal).ToDictionary(x=>x.Key,x=>x.Value)}).ToArray());
        }
        public static List<FilterEntry> LoadFilters(string json){
            var result=new List<FilterEntry>();
            foreach(var item in Array(MiniJson.Parse(json),128)){
                var a=Array(item,4);Need(a.Count==4,"Invalid filter row.");
                string kind=Text(a[0],1),expr=Text(a[2],32767);
                Need((kind=="V"||kind=="A")&&!String.IsNullOrWhiteSpace(expr),"Invalid filter kind/expression.");
                var f=new FilterEntry{Kind=kind[0],Enabled=Flag(a[1]),Expr=expr};
                if(a[3]!=null){
                    var values=a[3] as Dictionary<string,object>;Need(values!=null&&values.Count<=128,"Invalid filter editor values.");
                    f.Values=new Dictionary<string,string>();
                    foreach(var kv in values){Need(kv.Key.Length>0&&kv.Key.Length<=256&&kv.Key.IndexOf('\0')<0,"Invalid filter option name.");f.Values.Add(kv.Key,Text(kv.Value,32767));}
                }
                result.Add(f);
            }
            return result;
        }
        // The size/UTC write-time check deliberately does not read entire media
        // files on the UI thread. It is not a cryptographic content guarantee.
        public static string SaveInputs(IEnumerable<string> inputs){return MiniJson.Write(inputs.Select(Stamp).ToArray());}
        public static string[] LoadInputs(string json){return Array(MiniJson.Parse(json),32).Select(Resource).ToArray();}
        public static string SaveTracks(IEnumerable<ExtraTrack> tracks){
            return MiniJson.Write(tracks.Select(t=>new object[]{Stamp(t.Path),t.Lang??"",t.Title??"",t.DelayMs.ToString(CultureInfo.InvariantCulture),B(t.Default)}).ToArray());
        }
        public static List<ExtraTrack> LoadTracks(string json){
            var result=new List<ExtraTrack>();
            foreach(var item in Array(MiniJson.Parse(json),32)){
                var a=Array(item,5);Need(a.Count==5,"Invalid external track row.");
                string lang=Text(a[1],16),title=Text(a[2],4096);int delay;
                Need(AudioTracks.Languages.Any(l=>l[0]==lang)&&title.IndexOfAny(new[]{'\r','\n'})<0,"Invalid external track metadata.");
                Need(Int32.TryParse(Text(a[3],16),NumberStyles.Integer,CultureInfo.InvariantCulture,out delay)&&delay>=-600000&&delay<=600000,"Invalid external track delay.");
                result.Add(new ExtraTrack{Path=Resource(a[0]),Lang=lang,Title=title,DelayMs=delay,Default=Flag(a[4])});
            }
            Need(result.Count(t=>t.Default)<=1,"Multiple default external tracks.");
            return result;
        }
        public static string SaveCover(string path){return String.IsNullOrEmpty(path)?"":MiniJson.Write(Stamp(path));}
        public static string LoadCover(string json){
            if(json=="")return null;
            string p=Resource(MiniJson.Parse(json));
            Need(new[]{".jpg",".jpeg",".png",".bmp",".webp"}.Contains(Path.GetExtension(p).ToLowerInvariant()),"Invalid cover image type.");
            return p;
        }
        public static string RawText(string s){return Text(s,32767);}
    }
}
