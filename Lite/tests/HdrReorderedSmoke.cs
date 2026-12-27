using System;
using System.IO;
using System.Linq;
using FFmpegForge;
class HdrReorderedSmoke {
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Main(string[] args){
        Runner.FFmpeg=args[0];Runner.FFprobe=Path.Combine(Path.GetDirectoryName(args[0]),"ffprobe.exe");
        string dir=args[1],src=Path.Combine(dir,"vfr-bframes-hdr10plus.mkv"),dst=Path.Combine(dir,"vfr-bframes-clean.mkv");
        string before=Fx.Probe("-select_streams v:0 -show_frames -show_entries frame=pts,pict_type:frame_side_data=side_data_type -of json "+Fx.Q(src));
        Check(before.Contains("HDR10+")&&before.Contains("\"B\""),"HDR10+ and B-frame fixture required");
        Check(VerifiedMkv.RemoveHdr10Plus(src,dst,Console.WriteLine,()=>false)==dst,"Output missing");
        string after=Fx.Probe("-select_streams v:0 -show_frames -show_entries frame=pts,pict_type:frame_side_data=side_data_type -of json "+Fx.Q(dst));
        Check(!after.Contains("HDR10+")&&after.Contains("\"B\"")&&after.Contains("Mastering display metadata"),"Dynamic/static metadata or B-frames changed");
        Check(!Directory.GetFiles(dir,".forge-*.mkv").Any(),"Temporary output leaked");
        Console.WriteLine("PASS: verified selective HDR10+ removal from VFR HEVC with reordered B-frames");
    }
}
