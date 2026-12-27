using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace FFmpegForge
{
    // Explicit data-only schemas. No type activation, reflection deserialization,
    // process invocation, model installation or implicit dependency downloads.
    public static class StudioRecovery
    {
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static string B(bool b){return b?"1":"0";}
        static string I(int i){return i.ToString(CultureInfo.InvariantCulture);}
        static string D(double d){return d.ToString("R",CultureInfo.InvariantCulture);}
        static string S(string s){return s??"";}
        static string Null(string s){return s.Length==0?null:s;}
        static string[] Read(string json,int min,int max)
        {
            var list=MiniJson.Parse(json) as List<object>;
            Need(list!=null&&list.Count>=min&&list.Count<=max&&list.All(x=>x is string),"Invalid studio settings schema.");
            var a=list.Cast<string>().ToArray();
            Need(a.All(x=>x.Length<=32767&&x.IndexOf('\0')<0),"Invalid studio setting text.");
            return a;
        }
        static bool Flag(string s){Need(s=="0"||s=="1","Invalid studio flag.");return s=="1";}
        static int Int(string s,int min,int max){int v;Need(Int32.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out v)&&v>=min&&v<=max,"Invalid studio integer.");return v;}
        static double Num(string s,double min,double max){double v;Need(Double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&v>=min&&v<=max,"Invalid studio number.");return v;}
        static string Choice(string s,string[] allowed){Need(allowed.Contains(s),"Invalid studio selection.");return s;}
        static string Token(string s){Need(s.Length<=256&&s.IndexOfAny(new[]{'\r','\n','|'})<0,"Invalid OCIO selection.");return s;}
        static string Curve(string s)
        {
            if(s.Length==0)return s;
            var points=s.Trim().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            Need(points.Length>=2&&points.Length<=64,"Invalid grade curve.");
            double last=-1;
            foreach(string point in points){
                var m=Regex.Match(point,@"^(\d+(?:\.\d+)?)/(\d+(?:\.\d+)?)$");
                Need(m.Success,"Invalid grade curve coordinate.");
                double x=Num(m.Groups[1].Value,0,1);Num(m.Groups[2].Value,0,1);
                Need(x>last,"Grade curve coordinates must increase.");last=x;
            }
            return s;
        }

        // Hash only ordinary local files. On save a missing/malformed reference is
        // preserved as an explicit unavailable value; on restore it is refused.
        // Never follow network paths or reparse points from a recovery snapshot.
        static string LutHash(string p)
        {
            if(String.IsNullOrEmpty(p))return "";
            try{
                if(p.Length<3||!Char.IsLetter(p[0])||p[1]!=':'||p[2]!='\\'||p.Substring(2).Contains(":")||Path.GetFullPath(p)!=p||
                    p.IndexOfAny(new[]{'\'','"',';',',','[',']','\r','\n','\0'})>=0||
                    !ColorProduction.SupportsLut(p))return "unavailable";
                AdvancedRecovery.RequireLocalResource(p);
                var f=new FileInfo(p);
                if(!f.Exists||f.Length<1||f.Length>64L*1024*1024||(f.Attributes&FileAttributes.ReparsePoint)!=0)return "unavailable";
                for(var dir=f.Directory;dir!=null;dir=dir.Parent)if((dir.Attributes&FileAttributes.ReparsePoint)!=0)return "unavailable";
                using(var stream=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
            }catch{return "unavailable";}
        }
        static string Lut(string path,string hash)
        {
            Need(path.Length==0?hash=="":Regex.IsMatch(hash,"^[0-9a-f]{64}$")&&LutHash(path)==hash,"Grade LUT missing, changed or unsafe: "+path);
            return Null(path);
        }

        public static string SaveRestore(RestoreSettings r)
        {
            return MiniJson.Write(new[]{B(r.Enabled),S(r.Source),I(r.Strength),B(r.Dust),B(r.Deblock),B(r.Deflicker),B(r.Vhs),B(r.Repair),B(r.ChromaAb),B(r.Moire),B(r.Stabilize),B(r.Deband),B(r.Denoise),B(r.Color),I(r.Grain),B(r.AutoDeint)});
        }
        public static RestoreSettings LoadRestore(string json)
        {
            var a=Read(json,16,16);
            return new RestoreSettings{Enabled=Flag(a[0]),Source=Choice(a[1],Restoration.SourceKeys),Strength=Int(a[2],0,2),Dust=Flag(a[3]),Deblock=Flag(a[4]),Deflicker=Flag(a[5]),Vhs=Flag(a[6]),Repair=Flag(a[7]),ChromaAb=Flag(a[8]),Moire=Flag(a[9]),Stabilize=Flag(a[10]),Deband=Flag(a[11]),Denoise=Flag(a[12]),Color=Flag(a[13]),Grain=Int(a[14],0,3),AutoDeint=Flag(a[15])};
        }
        public static string SaveAudio(AudioLabSettings a)
        {
            var l=new List<string>{B(a.Enabled),I(a.Denoise),I(a.Strength),B(a.Declip),B(a.Declick),B(a.Vinyl),I(a.Mbc),B(a.EqOn)};
            foreach(var b in a.Eq)l.AddRange(new[]{I(b.Type),D(b.F),D(b.G),D(b.Q)});
            return MiniJson.Write(l);
        }
        public static AudioLabSettings LoadAudio(string json)
        {
            var a=Read(json,8,56);Need((a.Length-8)%4==0,"Invalid EQ band layout.");
            var result=new AudioLabSettings{Enabled=Flag(a[0]),Denoise=Int(a[1],0,1),Strength=Int(a[2],0,2),Declip=Flag(a[3]),Declick=Flag(a[4]),Vinyl=Flag(a[5]),Mbc=Int(a[6],0,3),EqOn=Flag(a[7])};
            for(int i=8;i<a.Length;i+=4)result.Eq.Add(new EqBand{Type=Int(a[i],0,4),F=Num(a[i+1],20,20000),G=Num(a[i+2],-18,18),Q=Num(a[i+3],0.1,12)});
            return result;
        }
        public static string SaveGrade(GradeSettings g)
        {
            var a=new List<string>{B(g.Enabled),S(g.Name),D(g.Saturation),D(g.Contrast),D(g.Temperature),S(g.CurveM),S(g.CurveR),S(g.CurveG),S(g.CurveB),S(g.Lut),LutHash(g.Lut),S(g.CmIn),S(g.CmOut),I(g.Aces),S(g.OcioConfig),S(g.OcioIn),S(g.OcioOut),S(g.OcioDisplay),S(g.OcioView),B(g.OcioOn),S(g.MatchLut),LutHash(g.MatchLut),I(g.HdrMaxCll),I(g.HdrMaxFall)};
            foreach(var w in g.Wheels)foreach(double n in w)a.Add(D(n));
            foreach(var h in g.Hsl)foreach(double n in h)a.Add(D(n));
            return MiniJson.Write(a);
        }
        public static GradeSettings LoadGrade(string json)
        {
            var a=Read(json,58,58);
            var g=new GradeSettings{Enabled=Flag(a[0]),Name=Choice(a[1],new[]{"A","B","C","D"}),Saturation=Num(a[2],0,2),Contrast=Num(a[3],0.5,1.5),Temperature=Num(a[4],-1,1),CurveM=Curve(a[5]),CurveR=Curve(a[6]),CurveG=Curve(a[7]),CurveB=Curve(a[8]),Lut=Lut(a[9],a[10]),CmIn=Choice(a[11],ColorGrade.SpaceKeys),CmOut=Choice(a[12],ColorGrade.SpaceKeys),Aces=Int(a[13],0,2),OcioConfig=Null(Choice(a[14],new[]{"",ColorTools.StudioConfig,"ocio://studio-config-latest"})),OcioIn=Null(Token(a[15])),OcioOut=Null(Token(a[16])),OcioDisplay=Null(Token(a[17])),OcioView=Null(Token(a[18])),OcioOn=Flag(a[19]),MatchLut=Lut(a[20],a[21]),HdrMaxCll=Int(a[22],0,10000),HdrMaxFall=Int(a[23],0,10000)};
            int pos=24;
            for(int i=0;i<4;i++)for(int j=0;j<4;j++)g.Wheels[i][j]=Num(a[pos++],-1,1);
            for(int i=0;i<6;i++)for(int j=0;j<3;j++)g.Hsl[i][j]=Num(a[pos++],j==0?-60:-1,j==0?60:1);
            return g;
        }
    }
}
