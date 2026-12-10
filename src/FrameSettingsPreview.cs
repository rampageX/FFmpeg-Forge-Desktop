using System;
using System.IO;
using System.Threading;

namespace FFmpegForge
{
    public sealed class QueuePauseSignal
    {
        public static bool Wait(Func<bool> pause,Func<bool> cancelled,Action onPaused)
        {
            bool announced=false;
            while(!cancelled()&&pause()){
                if(!announced){onPaused();announced=true;}
                Thread.Sleep(100);
            }
            return !cancelled();
        }
    }

    // Small display JPEGs for still-image exports, regardless of encoded image format.
    public static class PreviewSnapshot
    {
        public static void Make(string input,string output,double at,Job source)
        {
            string display=PreviewFrames.DisplayFilter(source,false);
            string vf=(String.IsNullOrEmpty(display)?"":display+",")+"scale='min(1600,iw)':-2:flags=bicubic,format=yuvj444p";
            string tmp=output+".part.jpg";
            try{
                Fx.Capture("-y -loglevel error -ss "+Formats.Inv(Math.Max(0,at))+" -i "+Fx.Q(input)+" -map 0:v:0 -frames:v 1 -an -sn -vf "+Fx.Q(vf)+" -c:v mjpeg -q:v 2 -f image2 -update 1 "+Fx.Q(tmp),30000);
                if(!File.Exists(tmp)||new FileInfo(tmp).Length==0)throw new IOException("No preview frame was rendered.");
                File.Move(tmp,output);
            }finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
        }
    }
}
