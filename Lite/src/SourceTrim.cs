using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
namespace FFmpegForge
{
    public sealed class SourceTrim
    {
        readonly string path;
        readonly long size,ticks;
        public readonly double In,Out;
        SourceTrim(string p,long n,long t,double a,double b){path=p;size=n;ticks=t;In=a;Out=b;}
        static void Need(bool v,string message){if(!v)throw new InvalidOperationException(message);}
        static bool Point(double n){return n==-1||(!Double.IsNaN(n)&&!Double.IsInfinity(n)&&n>=0&&n<=TimeSpan.MaxValue.TotalSeconds-1);}
        static void Validate(double a,double b){
            Need(Point(a)&&Point(b)&&(a>=0||b>0)&&b!=0&&(b<0||b>Math.Max(0,a)),"Invalid In/Out interval.");
        }
        static string F(double v){return v.ToString("R",CultureInfo.InvariantCulture);}
        public static SourceTrim Create(Job j,double a,double b){
            if(a==-1&&b==-1)return null;
            Validate(a,b);
            Need(j!=null&&j.Probed&&j.Kind==MediaKind.Video&&j.HasVideo&&j.Duration>0&&Point(j.Duration),"Timeline requires a probed video with known duration.");
            Need(a<j.Duration&&b<=j.Duration,"In/Out exceeds source duration.");
            string p=AdvancedRecovery.RequireLocalResource(Path.GetFullPath(j.Path));
            var f=new FileInfo(p);return new SourceTrim(p,f.Length,f.LastWriteTimeUtc.Ticks,a,b);
        }
        public bool Matches(Job j){
            try{
                if(j==null||!String.Equals(Path.GetFullPath(j.Path),path,StringComparison.OrdinalIgnoreCase))return false;
                var f=new FileInfo(AdvancedRecovery.RequireLocalResource(path));
                return f.Length==size&&f.LastWriteTimeUtc.Ticks==ticks;
            }catch{return false;}
        }
        public string Serialize(){return MiniJson.Write(new[]{path,size.ToString(CultureInfo.InvariantCulture),ticks.ToString(CultureInfo.InvariantCulture),F(In),F(Out)});}
        public static SourceTrim Parse(string source,string json){
            var v=MiniJson.Parse(json) as List<object>;
            Need(v!=null&&v.Count==5&&v.All(x=>x is string),"Invalid timeline data.");
            var a=v.Cast<string>().ToArray();long n,t;double start,end;
            Need(String.Equals(source,a[0],StringComparison.OrdinalIgnoreCase),"Timeline source mismatch.");
            Need(Int64.TryParse(a[1],NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n>0,"Invalid timeline size.");
            Need(Int64.TryParse(a[2],NumberStyles.None,CultureInfo.InvariantCulture,out t)&&t>0&&t<=DateTime.MaxValue.Ticks,"Invalid timeline timestamp.");
            Need(Double.TryParse(a[3],NumberStyles.Float,CultureInfo.InvariantCulture,out start),"Invalid In point.");
            Need(Double.TryParse(a[4],NumberStyles.Float,CultureInfo.InvariantCulture,out end),"Invalid Out point.");
            Validate(start,end);
            var result=new SourceTrim(a[0],n,t,start,end);
            Need(result.Serialize()==json&&result.Matches(new Job{Path=source}),"Timeline source changed or invalid data; set In/Out again.");
            return result;
        }
        public static ConvSettings ForJob(Job j,ConvSettings shared,out string error){
            error=null;
            var s=shared.Clone();
            var trim=j.TimelineTrim;
            if(trim==null)return s;
            try{
                Need(trim.Matches(j),"Timeline source changed; clear or reset In/Out.");
                Need(j.Probed&&j.Kind==MediaKind.Video&&j.HasVideo&&j.Duration>0&&Point(j.Duration),"Timeline requires a probed video with known duration.");
                if(trim.In>=0)s.TrimStart=trim.In;
                if(trim.Out>0)s.TrimEnd=trim.Out;
                double a=Math.Max(0,s.TrimStart),b=s.TrimEnd>0?s.TrimEnd:j.Duration;
                Need(Point(s.TrimStart)&&Point(s.TrimEnd)&&a<b&&a<j.Duration&&b<=j.Duration,"Effective In/Out and global trim conflict or exceed duration.");
                Need(!s.SmartResume,"Timeline trimming is not supported by resumable encoding.");
                Need(s.Format!=null&&s.Format.Kind==MediaKind.Video&&s.SeqExport==0&&!s.KeepVideo&&s.VCodec!="copy"&&s.Format.VCodec!="copy","Timeline production currently requires video re-encoding, not stream copy or sequence export.");
                Need(!AudioTracks.Active(s)&&!s.RtxActive&&!s.DnEnabled&&!s.CaiEnabled&&(s.Seed==null||!s.Seed.Enabled)&&(s.Vision==null||!s.Vision.Enabled),"Timeline trimming is not yet validated with external tracks or separate AI stages.");
                Need(s.Deint==0&&s.ExtraInputs.Count==0&&String.IsNullOrWhiteSpace(s.FilterComplex)&&String.IsNullOrWhiteSpace(s.CustomArgs),"Timeline trimming is not yet validated with separate deinterlace, extra inputs or custom command graphs.");
                return s;
            }catch(Exception ex){error=ex.Message;return null;}
        }
        public static string Hms(double t){if(t<0||!Point(t))return "—";var v=TimeSpan.FromSeconds(t);return ((long)v.TotalHours).ToString("00",CultureInfo.InvariantCulture)+v.ToString(@"\:mm\:ss\.fff");}
    }
}
