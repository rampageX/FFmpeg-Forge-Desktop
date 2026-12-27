using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FFmpegForge
{
    // One writer per portable/application data directory. An abandoned lock is
    // released by Windows when the process exits; the durable snapshot remains.
    public sealed class SessionRecovery : IDisposable
    {
        const int Limit=1048576;
        readonly string path;
        FileStream lease;
        public sealed class Snapshot
        {
            public string[] Files;
            public Dictionary<string,string> Settings;
            public Dictionary<string,string> JobPlans=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string,string> JobTrims=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        }
        static void Need(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        static void NoLink(string path)
        {
            for(var d=new DirectoryInfo(Path.GetDirectoryName(path));d!=null;d=d.Parent)
                if(d.Exists)Need((d.Attributes&FileAttributes.ReparsePoint)==0,"Recovery directory is a reparse point.");
            if(File.Exists(path))Need((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"Recovery file is a reparse point.");
        }
        public SessionRecovery(string root)
        {
            root=Path.GetFullPath(root);path=Path.Combine(root,"autosave.forgeproj");
            string lockPath=Path.Combine(root,"session.lock");NoLink(path);NoLink(lockPath);
            Directory.CreateDirectory(root);
            lease=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        void Alive(){Need(lease!=null,"Recovery session is closed.");}
        static bool LocalFile(string p)
        {
            return !String.IsNullOrWhiteSpace(p)&&p.Length<=32767&&p.Length>=3&&Char.IsLetter(p[0])&&p[1]==':'&&p[2]=='\\'&&p.Substring(2).IndexOf(':')<0&&
                p.IndexOfAny(new[]{'\r','\n','\0'})<0&&Path.IsPathRooted(p)&&Path.GetFullPath(p)==p;
        }
        static void Validate(Snapshot s)
        {
            Need(s!=null&&s.Files!=null&&s.Settings!=null&&s.Files.Length<=10000&&s.Settings.Count<=128,"Invalid or oversized recovery snapshot.");
            Need(s.Files.All(LocalFile)&&s.Files.Distinct(StringComparer.OrdinalIgnoreCase).Count()==s.Files.Length,"Invalid or duplicate queue paths.");
            Need(s.Settings.All(kv=>kv.Key.Length>0&&kv.Key.Length<=80&&kv.Value!=null&&kv.Value.Length<=65536),"Invalid recovery setting.");
            Need(s.JobPlans!=null&&s.JobPlans.Count<=s.Files.Length&&(s.JobPlans.Count==0||s.Settings.Count>0),"Invalid source-plan count.");
            var paths=new HashSet<string>(s.Files,StringComparer.OrdinalIgnoreCase);
            Need(s.JobPlans.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()==s.JobPlans.Count&&s.JobPlans.All(kv=>LocalFile(kv.Key)&&paths.Contains(kv.Key)&&kv.Value!=null&&kv.Value.Length>0&&kv.Value.Length<=65536),"Invalid or unbound source plan.");
            Need(s.JobTrims!=null&&s.JobTrims.Count<=s.Files.Length&&(s.JobTrims.Count==0||s.Settings.Count>0)&&s.JobTrims.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()==s.JobTrims.Count&&s.JobTrims.All(kv=>LocalFile(kv.Key)&&paths.Contains(kv.Key)&&kv.Value!=null&&kv.Value.Length>0&&kv.Value.Length<=65536),"Invalid or unbound timeline data.");
        }
        static Snapshot ReadSnapshot(string file)
        {
            NoLink(file);
            string json;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                Need(stream.Length<=Limit,"Recovery snapshot exceeds size limit.");
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true),false))json=reader.ReadToEnd();
            }
            var doc=MiniJson.Parse(json) as Dictionary<string,object>;
            Need(doc!=null,"Invalid recovery snapshot.");
            bool trims=MiniJson.Str(doc,"schema")=="forge-session-3";
            bool plans=trims||MiniJson.Str(doc,"schema")=="forge-session-2";
            Need(trims?doc.Count==5:plans?doc.Count==4:doc.Count==3&&MiniJson.Str(doc,"schema")=="forge-session-1","Invalid or unsupported recovery snapshot.");
            object f,v;
            Need(doc.TryGetValue("files",out f),"Recovery files field missing.");
            Need(doc.TryGetValue("settings",out v),"Recovery settings field missing.");
            var files=f as List<object>;var settings=v as Dictionary<string,object>;
            Need(files!=null&&settings!=null&&files.All(x=>x is string)&&settings.Values.All(x=>x is string),"Invalid recovery field types.");
            var result=new Snapshot{Files=files.Cast<string>().ToArray(),Settings=settings.ToDictionary(kv=>kv.Key,kv=>(string)kv.Value)};
            if(plans){
                object raw;Need(doc.TryGetValue("job_plans",out raw),"Missing source plans.");
                var map=raw as Dictionary<string,object>;
                Need(map!=null&&map.Values.All(x=>x is string),"Invalid source plans.");
                foreach(var kv in map){Need(!result.JobPlans.ContainsKey(kv.Key),"Duplicate source plan.");result.JobPlans.Add(kv.Key,(string)kv.Value);}
            }
            if(trims){
                object raw;Need(doc.TryGetValue("job_trims",out raw),"Missing timeline data.");
                var map=raw as Dictionary<string,object>;
                Need(map!=null&&map.Values.All(x=>x is string),"Invalid timeline data.");
                foreach(var kv in map){Need(!result.JobTrims.ContainsKey(kv.Key),"Duplicate timeline entry.");result.JobTrims.Add(kv.Key,(string)kv.Value);}
            }
            Validate(result);return result;
        }
        static void WriteSnapshot(string path,Snapshot s,bool overwrite)
        {
            Validate(s);NoLink(path);
            var doc=new Dictionary<string,object>{{"schema",s.JobTrims.Count>0?"forge-session-3":s.JobPlans.Count>0?"forge-session-2":"forge-session-1"},{"files",s.Files},{"settings",s.Settings}};
            if(s.JobPlans.Count>0||s.JobTrims.Count>0)doc.Add("job_plans",s.JobPlans);
            if(s.JobTrims.Count>0)doc.Add("job_trims",s.JobTrims);
            byte[] bytes=new UTF8Encoding(false).GetBytes(MiniJson.Write(doc,true)+"\n");
            Need(bytes.Length<=Limit,"Recovery snapshot exceeds size limit.");
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
                NoLink(path);
                if(overwrite&&File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        public Snapshot Load()
        {
            Alive();NoLink(path);return File.Exists(path)?ReadSnapshot(path):null;
        }
        public void Save(Snapshot s){Alive();WriteSnapshot(path,s,true);}

        static string ProjectPath(string file)
        {
            Need(LocalFile(file)&&String.Equals(Path.GetExtension(file),".forgeproj",StringComparison.OrdinalIgnoreCase),"Project requires a local absolute .forgeproj path.");
            Need(!String.Equals(Path.GetFileName(file),"autosave.forgeproj",StringComparison.OrdinalIgnoreCase),"The autosave filename is reserved; use Restore last autosave.");
            var drive=new DriveInfo(Path.GetPathRoot(file));
            Need(drive.DriveType==DriveType.Fixed||drive.DriveType==DriveType.Removable||drive.DriveType==DriveType.Ram,"Project paths must be on ordinary local storage.");
            var dirs=new Stack<DirectoryInfo>();
            for(var dir=new DirectoryInfo(Path.GetDirectoryName(file));dir!=null;dir=dir.Parent)dirs.Push(dir);
            foreach(var dir in dirs)Need(dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)==0,"Project directory missing or a reparse point.");
            NoLink(file);return file;
        }
        public static Snapshot OpenProject(string file){return ReadSnapshot(ProjectPath(file));}
        public static void SaveProject(string file,Snapshot snapshot,bool overwrite)
        {
            file=ProjectPath(file);Validate(snapshot);
            Need(!snapshot.Files.Any(p=>String.Equals(p,file,StringComparison.OrdinalIgnoreCase)),"Project would replace a queued source.");
            if(File.Exists(file)){
                Need(overwrite,"Project already exists.");
                // Do not replace an unrelated file just because it has a .forgeproj extension.
                ReadSnapshot(file);
            }
            WriteSnapshot(file,snapshot,overwrite);
        }
        public void Discard()
        {
            Alive();NoLink(path);if(File.Exists(path))File.Delete(path);
        }
        public void Dispose()
        {
            if(lease!=null){lease.Dispose();lease=null;}
        }
    }
}
