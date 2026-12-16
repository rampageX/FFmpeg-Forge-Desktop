using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FFmpegForge
{
    // Budgeted Pareto local search: stratified initial exploration, then
    // measured nondominated neighbours + random restarts. No predicted scores.
    public static class LabSearch
    {
        public const int Seed=4217;
        public static int Budget(int count,bool smart,int limit){return smart?Math.Min(count,Math.Max(1,limit)):count;}
        public static int BatchSize(int target,int selected){
            if(selected==0)return Math.Min(target,Math.Max(8,(target+1)/2));
            return Math.Min(target-selected,Math.Max(4,(target+3)/4));
        }
        static double Distance(LabTrial a,LabTrial b){
            double d=(a.CodecKey==b.CodecKey?0:2)+(a.Mode==b.Mode?0:2)+(a.Value==b.Value?0:1+Math.Min(1,Math.Abs(Math.Log(a.Value/b.Value))));
            d+=(a.Preset==b.Preset?0:1)+(a.Tune==b.Tune?0:1)+(a.Spatial==b.Spatial?0:1)+(a.Temporal==b.Temporal?0:1);
            d+=(a.AqStrength==b.AqStrength?0:1)+(a.Lookahead==b.Lookahead?0:1)+(a.BFrames==b.BFrames?0:1)+(a.Grain==b.Grain?0:1)+(a.GrainDenoise==b.GrainDenoise?0:1);
            return d;
        }
        public static List<LabTrial> Next(IList<LabTrial> candidates,IEnumerable<LabTrial> selected,IList<LabBatchRow> rows,int count)
        {
            var used=new HashSet<string>(selected.Select(x=>x.Identity),StringComparer.Ordinal);
            var remaining=candidates.Where(x=>!used.Contains(x.Identity)).ToList();
            count=Math.Min(count,remaining.Count);
            if(count<=0)return new List<LabTrial>();
            var rng=new Random(Seed+used.Count);
            // A Fisher-Yates shuffle, then round-robin over codec / rate strata.
            for(int i=remaining.Count-1;i>0;i--){int j=rng.Next(i+1);var t=remaining[i];remaining[i]=remaining[j];remaining[j]=t;}
            var strata=remaining.GroupBy(t=>t.CodecKey+"|"+t.Mode+"|"+t.Value.ToString("R",CultureInfo.InvariantCulture)).Select(g=>new Queue<LabTrial>(g)).ToList();
            var initial=new List<LabTrial>();
            while(initial.Count<count){
                bool any=false;
                foreach(var q in strata)if(q.Count>0&&initial.Count<count){initial.Add(q.Dequeue());any=true;}
                if(!any)break;
            }
            var seeds=LabPareto.Front(rows).Select(x=>x.Trial).GroupBy(x=>x.Identity).Select(g=>g.First()).ToList();
            if(seeds.Count==0||used.Count==0||count==1)return initial;
            // At least 25% new strata/random exploration; the remainder selects
            // nearby still-unmeasured candidates. Each candidate is evaluated on
            // the same source windows; no early quality extrapolation.
            int explore=Math.Max(1,(count+3)/4);
            var result=initial.Take(explore).ToList();
            var picked=new HashSet<string>(result.Select(x=>x.Identity),StringComparer.Ordinal);
            while(result.Count<count){
                var seed=seeds[rng.Next(seeds.Count)];
                // Bounded random pool prevents quadratic search over large matrices.
                LabTrial best=null;double distance=double.MaxValue;
                int start=rng.Next(remaining.Count);
                for(int i=0;i<Math.Min(remaining.Count,1024);i++){
                    var t=remaining[(start+i)%remaining.Count];if(picked.Contains(t.Identity))continue;
                    double d=Distance(seed,t);if(d<distance){distance=d;best=t;}
                }
                if(best==null)best=remaining.FirstOrDefault(t=>!picked.Contains(t.Identity));
                if(best==null)break;
                picked.Add(best.Identity);result.Add(best);
            }
            return result;
        }
    }
    public sealed class LabAggregate
    {
        public LabTrial Trial;
        public double Mean,P5,Min,Bytes,Fps,TextureError;
        public bool Pareto;
    }
    public static class LabPareto
    {
        public static List<LabAggregate> Aggregate(IEnumerable<LabBatchRow> group)
        {
            var rows=group.ToList();
            int sources=rows.Select(x=>x.Source).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var a=rows.GroupBy(x=>x.Trial.Identity).Where(g=>g.Count()==sources&&g.All(x=>x.Error==null&&x.FrameCount>0&&x.Frames.Count>0)).Select(g=>{
                var all=g.SelectMany(x=>x.Frames).OrderBy(x=>x).ToList();
                return new LabAggregate{Trial=g.First().Trial,Mean=g.Average(x=>x.Score),P5=all[(int)Math.Floor((all.Count-1)*0.05)],Min=all[0],Bytes=g.Sum(x=>x.Estimate),Fps=g.Sum(x=>x.FrameCount)/Math.Max(0.000001,g.Sum(x=>x.EncSeconds)),TextureError=g.All(x=>x.Detail!=null&&!double.IsNaN(x.Detail.TextureError)&&!double.IsInfinity(x.Detail.TextureError))?g.Average(x=>x.Detail.TextureError):double.NaN};
            }).ToList();
            // An objective with missing measurements is not used for ANY member
            // of that signal/model group; avoid favouring missing data.
            bool texture=a.All(x=>!double.IsNaN(x.TextureError));
            foreach(var x in a)x.Pareto=!a.Any(y=>y!=x&&y.Mean>=x.Mean&&y.P5>=x.P5&&y.Bytes<=x.Bytes&&y.Fps>=x.Fps&&(!texture||y.TextureError<=x.TextureError)&&(y.Mean>x.Mean||y.P5>x.P5||y.Bytes<x.Bytes||y.Fps>x.Fps||(texture&&y.TextureError<x.TextureError)));
            return a;
        }
        public static List<LabAggregate> Front(IEnumerable<LabBatchRow> rows)
        {
            return rows.GroupBy(x=>x.Signal+" | "+x.Metric).SelectMany(g=>Aggregate(g).Where(a=>a.Pareto)).ToList();
        }
    }
}
