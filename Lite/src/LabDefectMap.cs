using System;
using System.IO;
namespace FFmpegForge
{
    public static class LabDefectMap
    {
        static string Q(string s){return "\""+s+"\"";}
        public static bool Build(SmartEncode.Session s,string distorted,int index,string png,Func<bool> cancel,out string error)
        {
            int w=Math.Min(960,s.W-s.W%2),h=Math.Max(2,(int)Math.Round(w*(double)s.H/s.W/2)*2);
            string select="select=eq(n\\,"+index+"),setpts=PTS-STARTPTS,scale="+w+":"+h;
            string g;
            if(s.Source.IsHdr)
            {
                // Display preview only is tone mapped. Difference remains native signal luma,
                // not a tone-mapped VMAF score or a physical luminance difference.
                g="[0:v]"+select+",format=yuv420p10le,split[e][x];[1:v]"+select+",format=yuv420p10le[y];"+
                  "[e]zscale=t=linear:npl=100,format=gbrpf32le,tonemap=tonemap=hable:desat=0,zscale=p=bt709:t=bt709:m=bt709:r=limited,format=gbrp[preview];"+
                  "[x]extractplanes=y,format=gray16le[xe];[y]extractplanes=y,format=gray16le[yr];"+
                  "[xe][yr]blend=all_mode=difference,lut=c0='clip(val*8\\,0\\,65535)',format=gray,format=yuv444p,pseudocolor=p=turbo,format=gbrp[diff];[preview][diff]hstack=inputs=2";
            }
            else
                g="[0:v]"+select+",format=gbrp,split[e][x];[1:v]"+select+",format=gbrp[y];"+
                  "[x][y]blend=all_mode=difference,format=gray,lut=c0='clip(val*8\\,0\\,255)',format=yuv444p,pseudocolor=p=turbo,format=gbrp[d];[e][d]hstack=inputs=2";
            int rc=SmartEncode.Exec(Runner.FFmpeg,"-hide_banner -nostdin -y -loglevel error -i "+Q(distorted)+" -i "+Q(s.Ref)+" -filter_complex "+Q(g)+" -frames:v 1 "+Q(png),s.Dir,cancel,null,out error);
            return rc==0&&File.Exists(png);
        }
    }
}
