using System;
using System.IO;
using System.Linq;

namespace FFmpegForge
{
    // The pinned upstream MLP/MKA route keeps the first attached source picture as cover.png/jpg.
    // Reuse extraction for APE; temporary files exist only during the actual conversion.
    public static class AttachedCover
    {
        public static bool MlpMka(Job job,ConvSettings s)
        {
            return job.CoverVideoIndex>=0&&s.Format.Kind==MediaKind.Audio&&s.Format.Ext=="mka"&&
                (s.ACodec=="auto"||s.ACodec=="none"?s.Format.ACodec:s.ACodec)=="mlp"&&s.ChLayout!="copy";
        }
        public static string ExtractArgs(Job j,string cover)
        {
            return "-hide_banner -nostdin -y -loglevel error -i "+Fx.Q(j.Path)+" -map 0:v:"+j.CoverVideoIndex+" -an -frames:v 1 "+
                (j.CoverCodec=="png"||j.CoverCodec=="mjpeg"?"-c:v copy":"-c:v mjpeg -q:v 2")+" -f image2 -update 1 "+Fx.Q(cover);
        }
        public static void ApplyMlp(Job job,string output,Func<bool> cancelled,Action<string> log)
        {
            string root=Path.Combine(Path.GetTempPath(),"FFmpegForge-cover-"+Guid.NewGuid().ToString("N"));
            string tmp=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)),".forge-cover-"+Guid.NewGuid().ToString("N")+".mka");
            try{
                Directory.CreateDirectory(root);
                bool png=job.CoverCodec=="png";string name=png?"cover.png":"cover.jpg",cover=Path.Combine(root,name);
                string error;
                int rc=Runner.Run(ExtractArgs(job,cover),0,p=>{},log,cancelled,out error);
                if(rc==-1||cancelled())throw new OperationCanceledException();
                if(rc!=0||!File.Exists(cover)||new FileInfo(cover).Length==0)throw new IOException("Source cover extraction failed: "+error);
                string args="-i "+Fx.Q(output)+" -map 0:a -map_metadata 0 -c copy -attach "+Fx.Q(cover)+
                    " -metadata:s:t:0 mimetype="+(png?"image/png":"image/jpeg")+" -metadata:s:t:0 filename="+name+" "+Fx.Q(tmp);
                rc=Fx.Run(args,0,p=>{},log,cancelled,out error);
                if(rc==-1||cancelled())throw new OperationCanceledException();
                if(rc!=0||!File.Exists(tmp))throw new IOException("MKA cover attachment failed: "+error);
                var info=Fx.Info(tmp);
                if(!info.HasAudio||info.AudioCodec!="mlp"||info.CoverVideoIndex<0)throw new IOException("MKA cover output verification failed.");
                if(cancelled())throw new OperationCanceledException();
                File.Replace(tmp,output,null);
            }finally{
                try{if(File.Exists(tmp))File.Delete(tmp);}catch{}
                try{if(Directory.Exists(root))Directory.Delete(root,true);}catch{}
            }
        }
    }
}
