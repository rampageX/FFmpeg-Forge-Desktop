using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
namespace FFmpegForge
{
    public static class ColorProduction
    {
        public static bool Active(ConvSettings s){return s.Grade!=null&&s.Grade.Enabled&&!s.Grade.IsNeutral;}
        public static bool HdrLightActive(ConvSettings s){return s.Grade!=null&&s.Grade.Enabled&&(s.Grade.HdrMaxCll!=0||s.Grade.HdrMaxFall!=0);}
        public static string HdrLightCheck(Job j,ConvSettings s){
            if(!HdrLightActive(s))return null;
            var g=s.Grade;
            if(g.HdrMaxCll<1||g.HdrMaxCll>10000||g.HdrMaxFall<1||g.HdrMaxFall>g.HdrMaxCll)return "Invalid MaxCLL / MaxFALL."; 
            if(!HdrStudioProduction.Tagged(j)||j.ColorTransfer!="smpte2084"||s.Format==null||s.Format.Kind!=MediaKind.Video||s.Format.Dynamic||s.Format.Ext!="mkv"||(s.VCodec=="auto"?s.Format.VCodec:s.VCodec)!="h265")return "Writing MaxCLL / MaxFALL requires tagged PQ 10-bit video and software HEVC (x265) MKV output.";
            if(!g.IsNeutral||s.SmartResume||s.SmartCrop||s.SmartDedup||s.SeqExport!=0||s.CoverMode!=0||s.Overwrite||s.KeepVideo||s.ResW!=0||s.ResH!=0||s.Fps!=0||s.TrimStart>0||s.TrimEnd>0||j.TimelineTrim!=null||s.SdrHdr!=0||RestorationProduction.Active(s)||LoudnessProduction.Active(s)||s.RtxActive||s.ScaleActive||s.OptiEnabled||s.DnEnabled||s.CaiEnabled||(s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||AudioTracks.Active(s)||s.Deint!=0||s.Rotate!=0||!String.IsNullOrWhiteSpace(s.FilterComplex)||!String.IsNullOrWhiteSpace(s.CustomArgs)||s.ExtraInputs.Count>0||s.Filters.Any(f=>f.Enabled&&f.Kind=='V')||s.BurnSubs>=0)return "HDR light metadata writing requires an unchanged PQ signal, native size/rate, full source, and no separate video treatments.";
            return null;
        }
        static bool Between(double v,double lo,double hi){return v>=lo&&v<=hi;}
        public static bool Tagged10(Job j){return j.PixFmt=="yuv420p10le"&&j.ColorSpace=="bt709"&&j.ColorTransfer=="bt709"&&j.ColorPrimaries=="bt709"&&(j.ColorRange=="tv"||j.ColorRange=="mpeg")&&j.FieldOrder=="progressive";}
        public static bool Codec10(string key){return new[]{"h265","av1","nvh265","nvav1","ffv1"}.Contains(key);}
        public static bool Managed(ConvSettings s){return Active(s)&&(s.Grade.CmIn!="auto"||s.Grade.CmOut!="auto");}
        public static bool HdrManaged(Job j,ConvSettings s){return j.IsHdr&&Managed(s);}
        public static string HdrManagedCheck(Job j,ConvSettings s){
            var g=s.Grade;
            if(!HdrStudioProduction.Tagged(j)||!new[]{"smpte2084","arib-std-b67"}.Contains(j.ColorTransfer)||j.Width<2||j.Height<2||j.Width%2!=0||j.Height%2!=0||g.CmOut!="709"||(g.CmIn!="auto"&&g.CmIn!=ColorGrade.SourceSpace(j)))
                return "HDR colour management requires tagged limited-range progressive BT.2020 PQ/HLG 10-bit 4:2:0, matching source selection and Rec.709 output.";
            if(!ConversionOnly(g)||s.Format.Ext!="mkv"||s.Overwrite||s.CoverMode!=0||s.ResW!=0||s.ResH!=0||s.Fps!=0||s.TrimStart>0||s.TrimEnd>0||s.SdrHdr!=0||RestorationProduction.Active(s)||LoudnessProduction.Active(s))
                return "HDR to SDR currently requires colour management alone, new MKV, native size/rate, full source, no cover, restoration, HDR generation or measured loudness.";
            if(!Codec10(s.VCodec=="auto"?s.Format.VCodec:s.VCodec))
                return "HDR tone mapping retains 10-bit output; choose HEVC/AV1/FFV1.";
            if(!Path.IsPathRooted(j.Path)||!File.Exists(j.Path)||!new[]{"mkv","mp4","mov","m4v"}.Contains(Formats.ExtOf(j.Path)))
                return "HDR colour management requires local MKV/MP4/MOV input.";
            return null;
        }
        public static string HdrManagedChain(Job j){
            // Same Hable curve as the upstream Color Studio preview. Fixed signal
            // interpretation, with FFmpeg's normal signal peak inference.
            return "zscale=pin=2020:tin="+j.ColorTransfer+":min=2020_ncl:rin=limited:t=linear:npl=100,format=gbrpf32le,zscale=p=709,tonemap=hable:desat=0,zscale=t=709:m=709:r=limited,format=yuv420p10le,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709,sidedata=mode=delete:type=MASTERING_DISPLAY_METADATA,sidedata=mode=delete:type=CONTENT_LIGHT_LEVEL";
        }
        public static bool Keep10(Job j,ConvSettings s){return HdrLightActive(s)||(Tagged10(j)&&(Active(s)||RestorationProduction.Active(s)))||HdrStudioProduction.Active(j,s)||(Managed(s)&&j.PixFmt=="yuv420p10le");}
        public static string SdrSpace(Job j){
            if(j==null||!j.Probed||j.FieldOrder!="progressive"||(j.PixFmt!="yuv420p"&&j.PixFmt!="yuv420p10le")||(j.ColorRange!="tv"&&j.ColorRange!="mpeg")||j.ColorTransfer!="bt709")return null;
            if(j.ColorPrimaries=="bt709"&&j.ColorSpace=="bt709")return "709";
            if(j.ColorPrimaries=="bt2020"&&j.ColorSpace=="bt2020nc")return "2020sdr";
            return null;
        }
        public static string OutputPrimaries(ConvSettings s){return Managed(s)&&s.Grade.CmOut=="2020sdr"?"bt2020":"bt709";}
        public static string OutputMatrix(ConvSettings s){return Managed(s)&&s.Grade.CmOut=="2020sdr"?"bt2020nc":"bt709";}
        public static bool ConversionOnly(GradeSettings g){
            var q=g.Clone();q.CmIn=q.CmOut="auto";
            return q.IsNeutral&&q.HdrMaxCll==0&&q.HdrMaxFall==0;
        }
        public static string ManagedCheck(Job j,ConvSettings s){
            if(HdrManaged(j,s))return HdrManagedCheck(j,s);
            var g=s.Grade;string src=SdrSpace(j);
            if(src==null||!new[]{"709","2020sdr"}.Contains(g.CmOut)||(g.CmIn!="auto"&&g.CmIn!=src))
                return "Production colour management requires tagged progressive limited-range Rec.709 or Rec.2020 SDR (BT.709 transfer), matching input tags and explicit SDR output space.";
            if(!ConversionOnly(g)||RestorationProduction.Active(s)||s.ResW!=0||s.ResH!=0||s.Fps!=0||s.SdrHdr!=0||s.CoverMode!=0||j.Width%2!=0||j.Height%2!=0)
                return "SDR colour-space conversion currently requires colour management alone, even native dimensions/rate, no restoration, HDR conversion or cover.";
            if(j.PixFmt=="yuv420p10le"&&!Codec10(s.VCodec=="auto"?s.Format.VCodec:s.VCodec))
                return "10-bit colour management requires HEVC/AV1/FFV1.";
            return null;
        }
        public static string ManagedChain(Job j,ConvSettings s){
            string from=SdrSpace(j),to=s.Grade.CmOut;
            string pix=j.PixFmt;
            string conv=from==to?null:ColorGrade.Convert(from,to,j);
            // Keep conversion and output subsampling in zscale at native bit depth.
            if(conv!=null)conv=conv.Replace(",format=yuv444p16le",":rin=limited:r=limited,format="+pix);
            string tags="setparams=range=limited:color_primaries="+OutputPrimaries(s)+":color_trc=bt709:colorspace="+OutputMatrix(s);
            return string.IsNullOrEmpty(conv)?"format="+pix+","+tags:conv+","+tags;
        }
        static bool Curve(string text)
        {
            if(string.IsNullOrWhiteSpace(text))return true;
            var pts=text.Trim().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(pts.Length<2||pts.Length>64)return false;
            double last=-1;
            foreach(string pt in pts){
                var m=Regex.Match(pt,@"^(\d+(?:\.\d+)?)/(\d+(?:\.\d+)?)$");
                double x,y;
                if(!m.Success||!double.TryParse(m.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out x)||
                    !double.TryParse(m.Groups[2].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out y)||
                    !Between(x,0,1)||!Between(y,0,1)||x<=last)return false;
                last=x;
            }
            return true;
        }
        public static bool SupportsLut(string p){return !String.IsNullOrEmpty(p)&&new[]{".cube",".3dl",".dat",".m3d",".csp"}.Contains(Path.GetExtension(p).ToLowerInvariant());}
        static string LutCheck(string p)
        {
            if(string.IsNullOrEmpty(p))return null;
            if(!SupportsLut(p))return "Production LUT format must be .cube, .3dl, .dat, .m3d or .csp.";
            try{AdvancedRecovery.RequireLocalResource(p);long size=new FileInfo(p).Length;if(size<1||size>64L*1024*1024)return "LUT must be nonempty and at most 64 MiB.";}
            catch(Exception ex){return "Grade LUT is not a safe local resource: "+ex.Message;}
            // The inherited filter quoting is safe for drive colons and quoted spaces, but
            // not all graph delimiters or literal apostrophes. Reject rather than silently skip.
            if(p.IndexOfAny(new[]{'\'','"',';',',','[',']','\r','\n','\0'})>=0)return "Move the LUT to a path without FFmpeg graph delimiters or quotes.";
            return null;
        }
        // A baked display transform can only be published with the signal tags
        // that actually describe its output. Scene-linear/log/other display
        // spaces are not encoded as Rec.709 by accident.
        public const string OcioRec709="Rec.1886 Rec.709 - Display";
        static string OcioCheck(Job j,ConvSettings s){
            var g=s.Grade;
            if(g.OcioConfig!=ColorTools.StudioConfig&&g.OcioConfig!="ocio://studio-config-latest")
                return "Production OCIO requires the pinned built-in ACES studio config; external configurations are not enabled.";
            if(!ColorTools.OcioReady)return "Production OCIO requires local OpenColorIO 2.4.2 in Tools/ocio-venv.";
            if(g.Aces!=0||g.CmIn!="auto"||g.CmOut!="auto"||SdrSpace(j)!="709"||j.Width%2!=0||j.Height%2!=0||s.ResW!=0||s.ResH!=0||s.Fps!=0||s.CoverMode!=0||s.SdrHdr!=0||RestorationProduction.Active(s))
                return "Production OCIO requires tagged progressive Rec.709, native size/rate, no other color management or Restoration.";
            if(g.OcioIn!=OcioRec709)return "Production OCIO input must be Rec.1886 Rec.709 - Display.";
            bool sameSpace=g.OcioOut==OcioRec709&&String.IsNullOrEmpty(g.OcioDisplay)&&String.IsNullOrEmpty(g.OcioView);
            bool display=String.IsNullOrEmpty(g.OcioOut)&&g.OcioDisplay==OcioRec709&&new[]{"ACES 1.0 - SDR Video","Un-tone-mapped"}.Contains(g.OcioView);
            if(!sameSpace&&!display)return "Production OCIO output must be the Rec.1886 Rec.709 space or its supported SDR display/view. Other selections are preview-only.";
            if(!String.IsNullOrEmpty(g.Lut)||!String.IsNullOrEmpty(g.MatchLut)||Math.Abs(g.Saturation-1)>1e-6||g.Hsl.Any(h=>h.Any(v=>Math.Abs(v)>1e-6)))
                return "Production OCIO permits wheels and curves only, before the display transform.";
            return null;
        }
        public static string Check(Job j,ConvSettings s)
        {
            if(HdrLightActive(s))return HdrLightCheck(j,s);
            if(!Active(s))return null;
            var g=s.Grade;
            if(s.Format==null||s.Format.Kind!=MediaKind.Video||j.Kind!=MediaKind.Video||!j.Probed||!j.HasVideo)
                return "Color Studio requires a probed video source and video output.";
            string codec=s.VCodec=="auto"?s.Format.VCodec:s.VCodec;
            if(s.Format.Dynamic||(s.Format.Ext!="mkv"&&s.Format.Ext!="mp4")||
                !new[]{"h264","h265","av1","nvh264","nvh265","nvav1","ffv1"}.Contains(codec)||
                (s.Format.Ext=="mp4"&&codec=="ffv1"))
                return "Color Studio requires H.264/HEVC/AV1 MKV or MP4, or FFV1 MKV; no stream copy.";
            if(!Managed(s)&&(j.IsHdr||(!Tagged10(j)&&j.PixFmt!="yuv420p")||j.ColorSpace!="bt709"||j.ColorTransfer!="bt709"||
                j.ColorPrimaries!="bt709"||(j.ColorRange!="tv"&&j.ColorRange!="mpeg")||s.SdrHdr>0))
                return "Grade production requires explicitly tagged limited-range Rec.709 8-bit or progressive 10-bit 4:2:0 video.";
            if(Tagged10(j)&&(!Codec10(codec)||Math.Abs(g.Saturation-1)>1e-6||g.Hsl.Any(h=>h.Any(v=>Math.Abs(v)>1e-6))||g.HdrMaxCll!=0||g.HdrMaxFall!=0))
                return "10-bit SDR grade requires HEVC/AV1/FFV1, wheels, curves or LUT only; HSL, saturation and HDR metadata are gated.";
            if(j.IsInterlaced&&!(RestorationProduction.Active(s)&&s.Restore.AutoDeint))
                return "Deinterlace interlaced sources via the supported Restoration route first.";
            if(s.RtxActive||s.ScaleActive||s.DnEnabled||s.CaiEnabled||(s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||
                AudioTracks.Active(s)||s.SeqExport!=0||s.Deint!=0||s.Rotate!=0||!string.IsNullOrWhiteSpace(s.FilterComplex)||
                !string.IsNullOrWhiteSpace(s.CustomArgs)||s.ExtraInputs.Count>0||
                s.Filters.Any(f=>f.Enabled&&f.Kind=='V'&&!string.IsNullOrWhiteSpace(f.Expr)))
                return "Color Studio cannot yet be combined with separate AI/Scale/deinterlace stages, audio track editing, rotation, image sequences or custom video graphs/arguments.";
            if(g.Aces<0||g.Aces>2||g.HdrMaxCll!=0||g.HdrMaxFall!=0)
                return "Unknown ACES mode or HDR metadata writing is not enabled in production.";
            if(g.OcioOn){string ocioError=OcioCheck(j,s);if(ocioError!=null)return ocioError;}
            if(g.Aces==2&&!ColorTools.OcioReady)return "Official ACES requires OpenColorIO 2.4.2 in Tools/ocio-venv.";
            if(g.Aces==1||g.Aces==2){
                if(SdrSpace(j)!="709"||Managed(s)||RestorationProduction.Active(s)||s.ResW!=0||s.ResH!=0||s.Fps!=0||s.CoverMode!=0||
                    !string.IsNullOrEmpty(g.Lut)||!string.IsNullOrEmpty(g.MatchLut)||Math.Abs(g.Saturation-1)>1e-6||g.Hsl.Any(h=>h.Any(v=>Math.Abs(v)>1e-6)))
                    return "ACES requires tagged progressive Rec.709 at native size/rate; wheels and curves only, no other colour-space transform, HSL, saturation, external LUT or Restoration.";
            }
            if(Managed(s))return ManagedCheck(j,s);
            if(!Between(g.Saturation,0,2)||!Between(g.Contrast,0.5,1.5)||!Between(g.Temperature,-1,1)||
                g.Wheels.Any(w=>w.Any(x=>!Between(x,-1,1)))||
                g.Hsl.Any(h=>!Between(h[0],-60,60)||!Between(h[1],-1,1)||!Between(h[2],-1,1))||
                !new[]{g.CurveM,g.CurveR,g.CurveG,g.CurveB}.All(Curve))
                return "Invalid grade parameter or curve.";
            return LutCheck(g.Lut)??LutCheck(g.MatchLut);
        }
        public static string Chain(Job j,ConvSettings s,out string error)
        {
            error=Check(j,s);if(error!=null||!Active(s))return null;
            if(HdrManaged(j,s))return HdrManagedChain(j);
            if(Managed(s))return ManagedChain(j,s);
            var chain=ColorGrade.Chain(s.Grade,j,null,out error);
            if(error!=null)return null;
            if(string.IsNullOrEmpty(chain)){error="Enabled non-neutral grade produced no filter chain.";return null;}
            return chain+",format="+(Tagged10(j)?"yuv420p10le":"yuv420p")+",setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
        }
    }
}
