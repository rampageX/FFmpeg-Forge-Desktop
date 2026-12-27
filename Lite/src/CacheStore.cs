using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace FFmpegForge
{
    // Only data generated inside the new managed namespace is eligible for
    // deletion. Each app instance owns a lease for the lifetime of its process.
    public sealed class CacheStore : IDisposable
    {
        public static string Root {get{return Path.Combine(Path.GetTempPath(),"FFmpegForge-cache-v1");}}
        static readonly object currentSync=new object();
        static CacheStore current;
        public static void EnsureCurrent(){lock(currentSync){if(current==null)current=new CacheStore(Root);}}
        public static string TempDir(string category){EnsureCurrent();return current.DirectoryFor(category);}
        readonly string root,key,folder;
        FileStream lease;
        const string Magic="forge-temporary-cache-1";
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static bool Key(string s){return Regex.IsMatch(s??"",@"\A[0-9a-f]{32}\z");}
        static void NoLink(string path){
            var dirs=new Stack<DirectoryInfo>();
            for(var d=new DirectoryInfo(Path.GetDirectoryName(path));d!=null;d=d.Parent)dirs.Push(d);
            foreach(var d in dirs){if(d.Exists)Need((d.Attributes&FileAttributes.ReparsePoint)==0,"Cache ancestor is a reparse point: "+d.FullName);}
            try{Need((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"Cache path is a reparse point: "+path);}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        static string LocalRoot(string path){
            path=Path.GetFullPath(path);
            Need(path.Length>=3&&Char.IsLetter(path[0])&&path[1]==':'&&path[2]=='\\'&&path.Substring(2).IndexOf(':')<0&&Path.GetPathRoot(path)!=path,"Cache root must be a local subdirectory.");
            var drive=new DriveInfo(Path.GetPathRoot(path));
            Need(drive.DriveType==DriveType.Fixed||drive.DriveType==DriveType.Removable||drive.DriveType==DriveType.Ram,"Unsupported cache drive.");
            NoLink(path);return path;
        }
        static FileStream Gate(string root){
            string path=Path.Combine(root,".gate");NoLink(path);
            for(int i=0;;i++){
                try{return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
                catch(IOException){if(i>=100)throw;Thread.Sleep(50);}
            }
        }
        static string LockPath(string root,string key){Need(Key(key),"Invalid cache key.");return Path.Combine(root,key+".lock");}
        static string Marker(string folder){return Path.Combine(folder,".owner");}
        static string Stamp(string key){return Magic+"\n"+key+"\n";}
        public CacheStore(string directory){
            root=LocalRoot(directory);Directory.CreateDirectory(root);NoLink(root);
            key=Guid.NewGuid().ToString("N");folder=Path.Combine(root,key);
            using(Gate(root)){
                string lockPath=LockPath(root,key);
                Need(!Directory.Exists(folder)&&!File.Exists(lockPath),"Cache key collision.");
                lease=new FileStream(lockPath,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
                try{
                    Directory.CreateDirectory(folder);NoLink(folder);
                    using(var writer=new StreamWriter(new FileStream(Marker(folder),FileMode.CreateNew,FileAccess.Write,FileShare.None)))writer.Write(Stamp(key));
                }catch{lease.Dispose();lease=null;throw;}
            }
        }
        public string SessionDirectory{get{return folder;}}
        public string DirectoryFor(string category){
            Need(lease!=null,"Cache lease is closed.");
            Need(Regex.IsMatch(category??"",@"\A[a-z0-9][a-z0-9-]{0,39}\z"),"Invalid cache category.");
            string path=Path.Combine(folder,category);NoLink(path);Directory.CreateDirectory(path);NoLink(path);return path;
        }
        public void Dispose(){if(lease!=null){lease.Dispose();lease=null;}}

        // Opt-in cross-run Pipeline reuse. Only the application's own managed
        // sessions participate; a foreign live session is never read or changed.
        internal static string PipelineHash(string path,Func<bool> cancel){
            NoLink(path);
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var h=System.Security.Cryptography.SHA256.Create()){
                byte[] buffer=new byte[1048576];int n;
                while((n=f.Read(buffer,0,buffer.Length))>0){
                    if(cancel!=null&&cancel())throw new OperationCanceledException();
                    h.TransformBlock(buffer,0,n,buffer,0);
                }
                h.TransformFinalBlock(new byte[0],0,0);
                return BitConverter.ToString(h.Hash).Replace("-","").ToLowerInvariant();
            }
        }
        internal static string PipelineKey(string source,string engine,string arguments,Func<bool> cancel){
            string identity="forge-pipeline-reuse-v1\n"+PipelineHash(source,cancel)+"\n"+PipelineHash(engine,cancel)+"\n"+arguments;
            using(var h=System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(identity))).Replace("-","").ToLowerInvariant();
        }
        static bool PipelineKeyValid(string key){return Regex.IsMatch(key??"",@"\A[0-9a-f]{64}\z");}
        static void PipelineCopy(string source,string target,Func<bool> cancel){
            NoLink(source);NoLink(target);
            using(var a=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var b=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var buffer=new byte[1048576];int n;
                while((n=a.Read(buffer,0,buffer.Length))>0){
                    if(cancel!=null&&cancel())throw new OperationCanceledException();
                    b.Write(buffer,0,n);
                }
                b.Flush();
            }
        }
        static bool RestorePipelineEntry(string folder,string key,string target,Action<string> log,Func<bool> cancel){
            string dir=Path.Combine(folder,"pipeline-reuse"),media=Path.Combine(dir,key+".mkv"),manifest=Path.Combine(dir,key+".sha256");
            if(!File.Exists(media)||!File.Exists(manifest))return false;
            try{
                NoLink(dir);NoLink(media);NoLink(manifest);
                Need(new FileInfo(manifest).Length==65,"Invalid Pipeline cache manifest length.");
                string hash=File.ReadAllText(manifest).Trim();
                Need(PipelineKeyValid(hash),"Invalid Pipeline cache digest.");
                PipelineCopy(media,target,cancel);
                Need(PipelineHash(target,cancel)==hash,"Pipeline cache digest mismatch.");
                return true;
            }catch(OperationCanceledException){if(File.Exists(target))File.Delete(target);throw;}
            catch(Exception ex){
                if(File.Exists(target))File.Delete(target);
                if(log!=null)log("Persistent cache rejected: "+ex.Message);
                return false;
            }
        }
        internal static bool RestorePipeline(string key,string target,Action<string> log,Func<bool> cancel){
            Need(PipelineKeyValid(key)&&!File.Exists(target),"Invalid Pipeline cache restore target.");
            lock(currentSync){
                EnsureCurrent();
                if(RestorePipelineEntry(current.folder,key,target,log,cancel))return true;
                string root=current.root;
                // The root gate protects against automatic cleanup; the inactive
                // session lease protects the individual copy. Never borrow its path.
                using(Gate(root)){
                    foreach(var d in new DirectoryInfo(root).EnumerateDirectories().OrderByDescending(x=>x.LastWriteTimeUtc)){
                        if(cancel!=null&&cancel())throw new OperationCanceledException();
                        if(!Key(d.Name)||d.Name==current.key)continue;
                        try{
                            NoLink(d.FullName);
                            using(var held=TryLease(root,d.Name)){
                                if(held==null)continue;
                                VerifyMarker(d.FullName,d.Name);
                                if(RestorePipelineEntry(d.FullName,key,target,log,cancel))return true;
                            }
                        }catch(OperationCanceledException){throw;}
                        catch(Exception ex){if(log!=null)log("Persistent cache session ignored: "+ex.Message);}
                    }
                }
                return false;
            }
        }
        internal static void PublishPipeline(string key,string source,Func<bool> cancel){
            Need(PipelineKeyValid(key),"Invalid Pipeline cache key.");
            lock(currentSync){
                EnsureCurrent();
                string dir=current.DirectoryFor("pipeline-reuse");
                string media=Path.Combine(dir,key+".mkv"),manifest=Path.Combine(dir,key+".sha256");
                NoLink(media);NoLink(manifest);
                string temporary=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
                string metadata=temporary+".sha256";
                try{
                    PipelineCopy(source,temporary,cancel);
                    string hash=PipelineHash(temporary,cancel);
                    using(var file=new FileStream(metadata,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var writer=new StreamWriter(file,new System.Text.UTF8Encoding(false)))writer.Write(hash+"\n");
                    if(File.Exists(manifest))File.Delete(manifest);
                    if(File.Exists(media))File.Delete(media);
                    File.Move(temporary,media);File.Move(metadata,manifest);
                }finally{
                    if(File.Exists(temporary))File.Delete(temporary);
                    if(File.Exists(metadata))File.Delete(metadata);
                }
            }
        }

        public sealed class Entry{
            public string Key,Path,Status;
            public bool Active,Safe;
            public long Bytes;
            public int Files;
            public DateTime Newest;
            public Dictionary<string,long> Categories=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        }
        public sealed class Result{
            public long Freed;
            public int Removed,Skipped;
            public long Remaining;
            public List<string> Errors=new List<string>();
        }
        sealed class Tree{
            public List<FileInfo> Files=new List<FileInfo>();
            public List<DirectoryInfo> Folders=new List<DirectoryInfo>();
            public long Bytes;
            public DateTime Newest;
        }
        static Tree ReadTree(string path){
            NoLink(path);var result=new Tree();
            var stack=new Stack<DirectoryInfo>();stack.Push(new DirectoryInfo(path));
            while(stack.Count>0){
                var d=stack.Pop();NoLink(d.FullName);
                Need(result.Folders.Count+result.Files.Count<200000,"Cache inventory limit exceeded.");
                result.Folders.Add(d);if(d.LastWriteTimeUtc>result.Newest)result.Newest=d.LastWriteTimeUtc;
                foreach(var item in d.EnumerateFileSystemInfos()){
                    Need((item.Attributes&FileAttributes.ReparsePoint)==0,"Cache contains a reparse point: "+item.FullName);
                    Need(result.Folders.Count+result.Files.Count+stack.Count<200000,"Cache inventory limit exceeded.");
                    if(item is DirectoryInfo)stack.Push((DirectoryInfo)item);
                    else{
                        var file=(FileInfo)item;result.Files.Add(file);
                        result.Bytes=checked(result.Bytes+file.Length);
                        if(file.LastWriteTimeUtc>result.Newest)result.Newest=file.LastWriteTimeUtc;
                    }
                }
            }
            return result;
        }
        static void VerifyMarker(string folder,string key){
            string p=Marker(folder);NoLink(p);
            var f=new FileInfo(p);
            Need(f.Exists&&f.Length<=128&&File.ReadAllText(p)==Stamp(key),"Unknown or invalid cache owner marker.");
        }
        static FileStream TryLease(string root,string key){
            string p=LockPath(root,key);NoLink(p);
            Need(File.Exists(p),"Missing cache lease file.");
            try{return new FileStream(p,FileMode.Open,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException){return null;}
        }
        static List<Entry> InventoryLocked(string root){
            var result=new List<Entry>();
            foreach(var dir in new DirectoryInfo(root).EnumerateDirectories().OrderBy(d=>d.Name,StringComparer.Ordinal)){
                if(!Key(dir.Name))continue;
                var e=new Entry{Key=dir.Name,Path=dir.FullName,Status="Unknown"};result.Add(e);
                try{
                    NoLink(e.Path);
                    using(var held=TryLease(root,e.Key)){
                        e.Active=held==null;
                        VerifyMarker(e.Path,e.Key);
                        var tree=ReadTree(e.Path);
                        e.Bytes=tree.Bytes;e.Files=tree.Files.Count-1;e.Newest=tree.Newest;
                        foreach(var file in tree.Files){
                            string relative=file.FullName.Substring(e.Path.Length+1);
                            int slash=relative.IndexOf(Path.DirectorySeparatorChar);
                            if(slash<0&&relative==".owner")continue;
                            string category=slash<0?"(root)":relative.Substring(0,slash);
                            long old;e.Categories.TryGetValue(category,out old);e.Categories[category]=checked(old+file.Length);
                        }
                        e.Safe=true;e.Status=e.Active?"Active / protected":"Inactive";
                    }
                }catch(Exception ex){e.Safe=false;e.Status=ex.Message;}
            }
            return result;
        }
        public static List<Entry> Inventory(string directory){
            string root=LocalRoot(directory);
            if(!Directory.Exists(root))return new List<Entry>();
            using(Gate(root))return InventoryLocked(root);
        }
        public sealed class Resource
        {
            public string Name,Path,Status;
            public long Bytes;
            public int Files;
            public bool Complete;
        }
        public static List<Resource> ProtectedInventory(IEnumerable<KeyValuePair<string,string>> roots)
        {
            var result=new List<Resource>();var seen=new List<string>();
            foreach(var entry in roots){
                var item=new Resource{Name=entry.Key,Path=entry.Value,Status="Protected / not scanned"};
                result.Add(item);
                try{
                    string p=LocalRoot(entry.Value);item.Path=p;
                    Need(!seen.Any(x=>String.Equals(x,p,StringComparison.OrdinalIgnoreCase)||p.StartsWith(x+"\\",StringComparison.OrdinalIgnoreCase)||x.StartsWith(p+"\\",StringComparison.OrdinalIgnoreCase)),"Overlapping inventory root; not counted twice.");
                    seen.Add(p);
                    if(!Directory.Exists(p)){item.Status="Not present";item.Complete=true;continue;}
                    var tree=ReadTree(p);item.Bytes=tree.Bytes;item.Files=tree.Files.Count;item.Complete=true;item.Status="Protected / read only";
                }catch(Exception ex){item.Status="Not counted: "+ex.Message;}
            }
            return result;
        }
        public static IEnumerable<KeyValuePair<string,string>> ProtectedRoots()
        {
            // Disjoint roots; old shared temporary files may contain persistent
            // references, so never hand them to the destructive cache API.
            yield return new KeyValuePair<string,string>("Legacy shared cache / LUTs",Path.Combine(Path.GetTempPath(),"FFmpegForge"));
            yield return new KeyValuePair<string,string>("Resume checkpoints",ResumeEncoding.Root);
            yield return new KeyValuePair<string,string>("Saved masks",Path.Combine(AppPaths.DataDir,"masks"));
            yield return new KeyValuePair<string,string>("Tools package cache",Path.Combine(ColorTools.Root,"cache"));
        }
        public static Result Clean(string directory,IEnumerable<string> selected,int days,long maxMiB,bool all,bool automatic){
            Need(days>=1&&days<=365&&maxMiB>=500&&maxMiB<=2000000,"Invalid cache cleanup policy.");
            Need(!automatic||!all,"Automatic cleanup cannot empty everything.");
            var keys=selected==null?null:new HashSet<string>(selected,StringComparer.Ordinal);
            Need(keys==null||keys.All(Key),"Invalid selected cache key.");
            string root=LocalRoot(directory);var result=new Result();
            if(!Directory.Exists(root))return result;
            long budget=checked(maxMiB*1048576L);
            using(Gate(root)){
                var entries=InventoryLocked(root);
                result.Remaining=entries.Sum(e=>e.Bytes);
                var eligible=entries.Where(e=>keys==null||keys.Contains(e.Key)).OrderBy(e=>e.Newest).ThenBy(e=>e.Key,StringComparer.Ordinal);
                foreach(var e in eligible){
                    if(!e.Safe||e.Active){result.Skipped++;continue;}
                    if(!all&&DateTime.UtcNow-e.Newest<TimeSpan.FromDays(days)&&result.Remaining<=budget)continue;
                    if(automatic&&DateTime.UtcNow-e.Newest<TimeSpan.FromMinutes(10)){result.Skipped++;continue;}
                    try{
                        using(var held=TryLease(root,e.Key)){
                            if(held==null){result.Skipped++;continue;}
                            VerifyMarker(e.Path,e.Key);var tree=ReadTree(e.Path);
                            if(automatic&&DateTime.UtcNow-tree.Newest<TimeSpan.FromMinutes(10)){result.Skipped++;continue;}
                            // Preflight locks before deleting any part of this session.
                            foreach(var f in tree.Files){NoLink(f.FullName);using(var check=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.None)){}}
                            foreach(var f in tree.Files.Where(f=>f.Name!=".owner"||f.DirectoryName!=e.Path)){NoLink(f.FullName);long len=f.Length;File.Delete(f.FullName);result.Freed+=len;result.Remaining-=len;}
                            foreach(var d in tree.Folders.OrderByDescending(d=>d.FullName.Length).Where(d=>d.FullName!=e.Path)){NoLink(d.FullName);Directory.Delete(d.FullName,false);}
                            string marker=Marker(e.Path);long bytes=new FileInfo(marker).Length;NoLink(marker);File.Delete(marker);result.Freed+=bytes;result.Remaining-=bytes;
                            Directory.Delete(e.Path,false);result.Removed++;
                        }
                        // Gate prevents a second cleaner racing lease removal.
                        NoLink(LockPath(root,e.Key));File.Delete(LockPath(root,e.Key));
                    }catch(Exception ex){result.Skipped++;result.Errors.Add(e.Key+": "+ex.Message);}
                }
            }
            return result;
        }
    }
}
