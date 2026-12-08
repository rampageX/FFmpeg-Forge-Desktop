using System;
using System.Linq;
namespace FFmpegForge
{
    public static class RestorationProduction
    {
        public static bool Active(ConvSettings s){return s.Restore!=null&&s.Restore.Enabled;}
        public static string Check(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            var r=s.Restore;
            if(s.Format==null||s.Format.Kind!=MediaKind.Video||j.Kind!=MediaKind.Video||!j.Probed||!j.HasVideo)
                return "Restoration requires a probed video source and video output.";
            string codec=s.VCodec=="auto"?s.Format.VCodec:s.VCodec;
            if(s.Format.Dynamic||(s.Format.Ext!="mkv"&&s.Format.Ext!="mp4")||
                !new[]{"h264","h265","av1","nvh264","nvh265","nvav1","ffv1"}.Contains(codec)||
                (s.Format.Ext=="mp4"&&codec=="ffv1"))
                return "Restoration currently supports H.264/HEVC/AV1 or FFV1 MKV, and H.264/HEVC/AV1 MP4. No stream copy.";
            if(j.IsHdr||(!ColorProduction.Tagged10(j)&&j.PixFmt!="yuv420p")||(j.ColorPrimaries??"").StartsWith("bt2020")||s.SdrHdr>0)
                return "Restoration requires SDR 8-bit yuv420p or tagged progressive limited-range Rec.709 10-bit yuv420p10le.";
            if(s.RtxActive||s.ScaleActive||s.DnEnabled||s.CaiEnabled||(s.Seed!=null&&s.Seed.Enabled)||(s.Vision!=null&&s.Vision.Enabled)||
                AudioTracks.Active(s)||s.SeqExport!=0||s.Deint!=0||s.Rotate!=0||!string.IsNullOrWhiteSpace(s.FilterComplex)||
                !string.IsNullOrWhiteSpace(s.CustomArgs)||s.ExtraInputs.Count>0)
                return "Restoration cannot yet be combined with separate AI/Scale/deinterlace stages, audio track editing, rotation, image sequences, extra inputs or custom arguments/graphs.";
            if(s.Filters.Any(f=>f.Enabled&&f.Kind=='V'&&!string.IsNullOrWhiteSpace(f.Expr)))
                return "Disable custom video filters while using Restoration production.";
            if(r.Strength<0||r.Strength>2||r.Grain<0||r.Grain>3)
                return "Invalid Restoration settings.";
            if(ColorProduction.Tagged10(j)&&(!ColorProduction.Codec10(codec)||r.Vhs||r.Deblock||r.Deflicker||r.Moire||r.Grain>=2))
                return "10-bit SDR restoration supports denoise/deband and HEVC/AV1/FFV1 only; other repair filters and grain addition remain gated.";
            if(r.Stabilize||r.Repair||r.Dust||r.ChromaAb||r.Color)
                return "Stabilisation, temporal spot repair, chromatic aberration and automatic colour repair are preview-only for now.";
            if(j.IsInterlaced&&!r.AutoDeint)
                return "Enable Restoration automatic deinterlacing for interlaced sources.";
            return null;
        }
        public static string BeforeScale(Job j,ConvSettings s)
        {
            if(!Active(s))return null;
            string d=j.IsInterlaced&&s.Restore.AutoDeint?"bwdif=mode=send_frame:parity=auto:deint=all":null;
            string p=Restoration.PreChain(j,s,null);
            return string.Join(",",new[]{d,p}.Where(x=>!string.IsNullOrEmpty(x)).ToArray());
        }
        public static string AfterScale(ConvSettings s){return Active(s)?Restoration.PostChain(s):null;}
    }
}
