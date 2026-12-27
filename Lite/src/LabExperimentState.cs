using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Xml.Serialization;

namespace FFmpegForge
{
    public sealed class LabExperimentManifest
    {
        public string Fingerprint;
        public List<string> Paths=new List<string>(),Selected=new List<string>();
        public List<LabTrial> Trials=new List<LabTrial>();
        public int Samples,Budget;
        public bool Detail,Smart,KeepEncodedFiles,GpuScore,CompareScore;
        public string TempRoot,OutputDirectory,OutputRunId;
    }
    public sealed class LabExperimentState
    {
        public readonly LabExperimentManifest Manifest;
        public readonly List<LabBatchRow> Rows=new List<LabBatchRow>();
        public double LastGpuProbeSeconds;
        readonly string file;
        readonly HashSet<string> keys=new HashSet<string>(StringComparer.Ordinal);
        LabExperimentState(LabExperimentManifest m,string path){Manifest=m;file=path;}
        static string Hash(string value){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","");}
        static string Signature(string path){
            if(string.IsNullOrEmpty(path))return "(none)";
            var f=new FileInfo(Path.GetFullPath(path));
            return f.FullName+"|"+(f.Exists?f.Length.ToString(CultureInfo.InvariantCulture)+"|"+f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture):"missing");
        }
        public static string Fingerprint(LabExperimentManifest m){
            var b=new StringBuilder("LabMatrixV2\n");
            b.AppendLine(Environment.MachineName).AppendLine(Environment.OSVersion.ToString());
            b.AppendLine(Signature(Runner.FFmpeg)).AppendLine(Signature(Runner.FFprobe)).AppendLine(Signature(LabVmafV1.ToolPath)).AppendLine(Signature(typeof(LabBatch).Assembly.Location));
            if(m.CompareScore)b.AppendLine("CPU/Vulkan A/B");
            if(m.GpuScore)b.AppendLine("Vulkan v1").AppendLine(Signature(LabVmafV1.GpuToolPath));
            b.AppendLine(m.Samples+"|"+m.Detail+"|"+m.Smart+"|"+m.Budget);
            b.AppendLine(m.TempRoot+"|"+m.KeepEncodedFiles+"|"+(m.KeepEncodedFiles?m.OutputDirectory:""));
            foreach(var p in m.Paths)b.AppendLine(Signature(p));
            foreach(var t in m.Trials)b.AppendLine(t.Identity);
            return Hash(b.ToString());
        }
        public static LabExperimentManifest ReadManifest(string file){return Read<LabExperimentManifest>(file);}
        static T Read<T>(string path){using(var s=File.OpenRead(path))return (T)new XmlSerializer(typeof(T)).Deserialize(s);}
        static void Write<T>(string path,T obj){
            string temp=path+".tmp";
            using(var s=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)){new XmlSerializer(typeof(T)).Serialize(s,obj);s.Flush(true);}
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }
        public static LabExperimentState Open(LabExperimentManifest m,string path)
        {
            m.Fingerprint=Fingerprint(m);
            if(string.IsNullOrEmpty(path))return new LabExperimentState(m,null);
            path=Path.GetFullPath(path);
            if(File.Exists(path)){
                var saved=ReadManifest(path);
                if(saved.Fingerprint!=m.Fingerprint)throw new InvalidOperationException("Session inputs, tools or settings changed. Start a new session; cached measurements were not reused.");
                m=saved;
            }else Write(path,m);
            var state=new LabExperimentState(m,path);
            var selected=new HashSet<string>(m.Selected,StringComparer.Ordinal);
            var valid=new HashSet<string>(m.Trials.Select(t=>t.Identity),StringComparer.Ordinal);
            if(!selected.IsSubsetOf(valid)||m.Selected.Count!=selected.Count)throw new InvalidDataException("Invalid saved candidate selection.");
            Directory.CreateDirectory(path+".rows");
            var paths=new HashSet<string>(m.Paths,StringComparer.OrdinalIgnoreCase);
            foreach(string item in Directory.GetFiles(path+".rows","*.xml")){
                var row=Read<LabBatchRow>(item);
                if(row.Trial==null||!paths.Contains(row.Source)||!selected.Contains(row.Trial.Identity)||!string.Equals(Path.GetFileNameWithoutExtension(item),Key(row),StringComparison.OrdinalIgnoreCase)||!state.keys.Add(Key(row)))throw new InvalidDataException("Invalid checkpoint row: "+item);
                state.Rows.Add(row);
            }
            return state;
        }
        static string Key(LabBatchRow row){return Hash(row.Source.ToUpperInvariant()+"\n"+row.Trial.Identity);}
        public void Select(IEnumerable<LabTrial> trials)
        {
            Manifest.Selected.AddRange(trials.Select(t=>t.Identity));
            if(file!=null)Write(file,Manifest);
        }
        public void Record(LabBatchRow row)
        {
            string key=Key(row);if(keys.Contains(key))return;
            if(file!=null)Write(Path.Combine(file+".rows",key+".xml"),row);
            keys.Add(key);Rows.Add(row);
        }
        public List<LabBatchRow> Run(Action<string> log,Func<bool> cancel,Action<int,int,int> progress=null)
        {
            var m=Manifest;
            int target=LabSearch.Budget(m.Trials.Count,m.Smart,m.Budget);
            int cached=Rows.Count;
            if(progress!=null)progress(cached,Math.Max(target,m.Selected.Count)*m.Paths.Count,cached);
            LastGpuProbeSeconds=0;
            if(m.GpuScore&&!cancel()){var watch=System.Diagnostics.Stopwatch.StartNew();LabVmafV1.ProbeGpu(cancel,log);LastGpuProbeSeconds=watch.Elapsed.TotalSeconds;}
            var byId=m.Trials.ToDictionary(t=>t.Identity,StringComparer.Ordinal);
            int maxAttempts=m.Smart?Math.Min(m.Trials.Count,2*target):target;
            if(m.Selected.Count>maxAttempts)throw new InvalidDataException("Saved selection exceeds bounded attempts.");
            while(!cancel()){
                var chosen=m.Selected.Select(id=>byId[id]).ToList();
                bool pending=(long)Rows.Count<(long)chosen.Count*m.Paths.Count;
                if(!pending){
                    var rejected=m.Smart?Rows.Where(r=>LabNvencCapabilities.IsConfirmedFailure(r.Trial,r.Error)).Select(r=>r.Trial.Identity).Distinct().Count():0;
                    int spent=chosen.Count-rejected;
                    if(spent>=target||chosen.Count>=maxAttempts)break;
                    // Only explicit hardware-capability failures replenish the
                    // budget. Ordinary encoding/metric errors remain charged.
                    var learned=new Dictionary<string,LabNvencCapabilities>();
                    if(m.Smart)foreach(var row in Rows.Where(r=>LabNvencCapabilities.IsConfirmedFailure(r.Trial,r.Error))){
                        LabNvencCapabilities cap;
                        if(!learned.TryGetValue(row.Trial.CodecKey,out cap)){cap=new LabNvencCapabilities();learned.Add(row.Trial.CodecKey,cap);}
                        cap.Observe(row.Error);
                    }
                    var eligible=m.Trials.Where(t=>!learned.ContainsKey(t.CodecKey)||learned[t.CodecKey].Reject(t)==null).ToList();
                    var used=new HashSet<string>(m.Selected,StringComparer.Ordinal);
                    int remaining=eligible.Count(t=>!used.Contains(t.Identity));
                    int take=Math.Min(remaining,Math.Min(maxAttempts-chosen.Count,LabSearch.BatchSize(target,spent)));
                    if(!m.Smart)take=remaining;
                    if(take<=0){log("No further eligible candidates within the experiment budget.");break;}
                    var next=!m.Smart||target==m.Trials.Count?eligible.Where(t=>!used.Contains(t.Identity)).Take(take).ToList():LabSearch.Next(eligible,chosen,Rows,take);
                    if(next.Count==0)break;
                    Select(next);
                    chosen=m.Selected.Select(id=>byId[id]).ToList();
                }
                log("Selected "+chosen.Count+" configurations; budget "+target+", bounded attempts "+maxAttempts+", planned search space "+m.Trials.Count+".");
                int planned=Math.Max(target,chosen.Count)*m.Paths.Count;
                if(progress!=null)progress(Rows.Count,planned,cached);
                LabBatch.Run(m.Paths,chosen,m.Samples,m.Detail,log,cancel,Rows,row=>{Record(row);if(progress!=null)progress(Rows.Count,planned,cached);},m.TempRoot,m.KeepEncodedFiles,m.OutputDirectory,m.OutputRunId,m.GpuScore,m.CompareScore);
            }
            return Rows.ToList();
        }
    }
}
