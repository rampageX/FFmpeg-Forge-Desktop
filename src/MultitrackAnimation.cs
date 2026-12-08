using System;
using System.Collections.Generic;
using System.Linq;

namespace FFmpegForge
{
    public sealed class MtKey
    {
        public int Property,Frame;
        public double Value;
        public MtKey Copy(){return (MtKey)MemberwiseClone();}
    }
    // Keyframe times are clip-local integer frames. Hold before/after keys.
    // Smooth uses cubic smoothstep, with no overshoot.
    public static class MtAnimation
    {
        public static readonly string[] Names={"Opacity","Scale","Position X (px)","Position Y (px)","Volume"};
        public static readonly double[] Minimum={0,0.1,-4096,-4096,0};
        public static readonly double[] Maximum={1,2,4096,4096,1};
        public static readonly double[] Defaults={1,1,0,0,1};
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        public static void Validate(MtClip c,bool video){
            Need(c.Keys!=null&&c.Keys.Count<=24,"Maximum 24 keyframes per clip.");
            foreach(var k in c.Keys)Need(k!=null&&k.Property>=0&&k.Property<Names.Length&&k.Frame>=0&&k.Frame<c.Length&&k.Value>=Minimum[k.Property]&&k.Value<=Maximum[k.Property]&&(video||k.Property==4),"Invalid keyframe.");
            Need(c.Keys.GroupBy(k=>k.Property).All(g=>g.Count()<=8&&g.Select(k=>k.Frame).Distinct().Count()==g.Count()),"Maximum eight unique keyframes per property.");
        }
        public static bool HasVideo(MtClip c){return c.Keys.Any(x=>x.Property<4);}
        public static bool Has(MtClip c,int property){return c.Keys.Any(x=>x.Property==property);}
        static List<MtKey> Keys(MtClip c,int prop){return c.Keys.Where(x=>x.Property==prop).OrderBy(x=>x.Frame).ToList();}
        public static double At(MtClip c,int prop,double frame){
            var keys=Keys(c,prop);if(keys.Count==0)return Defaults[prop];
            if(frame<=keys[0].Frame)return keys[0].Value;
            for(int i=1;i<keys.Count;i++)if(frame<keys[i].Frame){
                var a=keys[i-1];var b=keys[i];double u=(frame-a.Frame)/(b.Frame-a.Frame);
                if(c.SmoothKeys)u=u*u*(3-2*u);
                return a.Value+(b.Value-a.Value)*u;
            }
            return keys.Last().Value;
        }
        public static double PeakVolume(MtClip c){var keys=Keys(c,4);return keys.Count==0?1:keys.Max(x=>x.Value);}
        static string F(double n){return n.ToString("0.##########",Fx.IC);}
        public static string Expr(MtClip c,int prop,string time){
            var keys=Keys(c,prop);if(keys.Count==0)return F(Defaults[prop]);
            string expr=F(keys.Last().Value);
            for(int i=keys.Count-2;i>=0;i--){
                var a=keys[i];var b=keys[i+1];
                string u="(("+time+"-"+a.Frame+")/"+(b.Frame-a.Frame)+")";
                string weight=c.SmoothKeys?"("+u+"*"+u+"*(3-2*"+u+"))":u;
                expr="if(lt("+time+","+b.Frame+"),("+F(a.Value)+"+("+F(b.Value-a.Value)+")*"+weight+"),"+expr+")";
            }
            return "if(lt("+time+","+keys[0].Frame+"),"+F(keys[0].Value)+","+expr+")";
        }
    }
}
