using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
namespace FFmpegForge
{
    // Single-item HEIF from one locally encoded hvc1 MP4 sample.
    public static class LocalHeif
    {
        sealed class Box { public string Type;public int Start,Data,End; }
        static void Need(bool ok,string reason){if(!ok)throw new InvalidOperationException("HEIC: "+reason);}
        static uint U32(byte[] b,int p){Need(p>=0&&p<=b.Length-4,"truncated integer");return ((uint)b[p]<<24)|((uint)b[p+1]<<16)|((uint)b[p+2]<<8)|b[p+3];}
        static ulong U64(byte[] b,int p){return ((ulong)U32(b,p)<<32)|U32(b,p+4);}
        static byte[] B32(uint n){return new[]{(byte)(n>>24),(byte)(n>>16),(byte)(n>>8),(byte)n};}
        static byte[] B16(int n){return new[]{(byte)(n>>8),(byte)n};}
        static byte[] A(string s){return Encoding.ASCII.GetBytes(s);}
        static byte[] Cat(params byte[][] parts){using(var m=new MemoryStream()){foreach(var a in parts)m.Write(a,0,a.Length);return m.ToArray();}}
        static byte[] Make(string t,params byte[][] a){var p=Cat(a);return Cat(B32((uint)p.Length+8),A(t),p);}
        static byte[] Full(string t,int v,params byte[][] a){return Make(t,new[]{(byte)v,(byte)0,(byte)0,(byte)0},Cat(a));}
        static List<Box> Boxes(byte[] b,int p,int end){
            Need(p>=0&&p<=end&&end<=b.Length,"invalid bounds");var result=new List<Box>();
            while(p<end){Need(end-p>=8&&result.Count<4096,"truncated box");ulong n=U32(b,p);int h=8;
                if(n==1){Need(end-p>=16,"extended box truncated");n=U64(b,p+8);h=16;}else if(n==0)n=(ulong)(end-p);
                Need(n>=(ulong)h&&n<=(ulong)(end-p),"invalid box length");
                var x=new Box{Type=Encoding.ASCII.GetString(b,p+4,4),Start=p,Data=p+h,End=p+(int)n};result.Add(x);p=x.End;}
            return result;
        }
        static Box One(List<Box> a,string t){var v=a.Where(x=>x.Type==t).ToArray();Need(v.Length==1,"expected one "+t);return v[0];}
        static Box Child(byte[] b,Box x,string t,int skip=0){return One(Boxes(b,x.Data+skip,x.End),t);}
        static byte[] Slice(byte[] b,int p,int n){Need(n>=0&&p>=0&&p<=b.Length-n,"invalid extent");var a=new byte[n];Buffer.BlockCopy(b,p,a,0,n);return a;}
        static byte[] Read(string p){var f=new FileInfo(p);Need(f.Exists&&f.Length>=8&&f.Length<=64*1024*1024,"intermediate missing or exceeds 64 MiB");return File.ReadAllBytes(p);}
        public static void Wrap(string mp4,string output,int w,int h,int transfer,long maxPixels=33554432){
            Need(w>=2&&h>=2&&w%2==0&&h%2==0&&(long)w*h<=maxPixels&&(transfer==1||transfer==13),"invalid still dimensions/transfer");
            var b=Read(mp4);var top=Boxes(b,0,b.Length);var mdat=One(top,"mdat");
            var mdia=Child(b,Child(b,One(top,"moov"),"trak"),"mdia");
            var handler=Child(b,mdia,"hdlr");Need(handler.End-handler.Data>=12&&Encoding.ASCII.GetString(b,handler.Data+8,4)=="vide","not a video track");
            var stbl=Child(b,Child(b,mdia,"minf"),"stbl");
            var stsd=Child(b,stbl,"stsd");Need(stsd.End-stsd.Data>=8&&U32(b,stsd.Data+4)==1,"expected one sample entry");
            var entry=Child(b,stsd,"hvc1",8);Need(entry.End-entry.Data>=78,"truncated HEVC sample entry");
            Need(((b[entry.Data+24]<<8)|b[entry.Data+25])==w&&((b[entry.Data+26]<<8)|b[entry.Data+27])==h,"dimensions differ");
            var config=Child(b,entry,"hvcC",78);Need(config.End-config.Data>=23&&b[config.Data]==1&&(b[config.Data+21]&3)==3,"invalid HEVC configuration");
            Need((b[config.Data+16]&3)==1&&(b[config.Data+17]&7)==0&&(b[config.Data+18]&7)==0,"expected 8-bit 4:2:0");
            var stsz=Child(b,stbl,"stsz");Need(stsz.End-stsz.Data>=12&&U32(b,stsz.Data+8)==1,"expected one sample");
            uint size=U32(b,stsz.Data+4);if(size==0){Need(stsz.End-stsz.Data==16,"invalid sample table");size=U32(b,stsz.Data+12);}
            var stsc=Child(b,stbl,"stsc");Need(stsc.End-stsc.Data==20&&U32(b,stsc.Data+4)==1&&U32(b,stsc.Data+8)==1&&U32(b,stsc.Data+12)==1&&U32(b,stsc.Data+16)==1,"invalid chunk mapping");
            var offsets=Boxes(b,stbl.Data,stbl.End).Where(x=>x.Type=="stco"||x.Type=="co64").ToArray();Need(offsets.Length==1,"ambiguous chunk offsets");
            var co=offsets[0];bool wide=co.Type=="co64";Need(co.End-co.Data==(wide?16:12)&&U32(b,co.Data+4)==1,"expected one chunk");
            ulong off=wide?U64(b,co.Data+8):U32(b,co.Data+8);Need(size>0&&off>=(ulong)mdat.Data&&off<=(ulong)mdat.End&&size<=(ulong)mdat.End-off,"invalid sample extent");
            byte[] sample=Slice(b,(int)off,(int)size),hvcc=Slice(b,config.Start,config.End-config.Start);
            int pos=0,vcl=0;while(pos<sample.Length){uint n=U32(sample,pos);pos+=4;Need(n>=2&&n<=sample.Length-pos,"invalid NAL size");int type=(sample[pos]>>1)&63;Need((sample[pos]&128)==0&&(sample[pos+1]&7)!=0,"invalid NAL header");if(type<=31){Need(type>=16&&type<=23,"not intra");vcl++;}pos+=(int)n;}Need(vcl>0,"no picture");
            var ftyp=Make("ftyp",A("heic"),B32(0),A("mif1"),A("heic"));
            var hdlr=Full("hdlr",0,B32(0),A("pict"),B32(0),B32(0),B32(0),new byte[]{0});
            var pitm=Full("pitm",0,B16(1));
            Func<uint,byte[]> iloc=o=>Full("iloc",0,new byte[]{0x44,0},B16(1),B16(1),B16(0),B16(1),B32(o),B32(size));
            var iinf=Full("iinf",0,B16(1),Full("infe",2,B16(1),B16(0),A("hvc1"),new byte[]{0}));
            var ispe=Full("ispe",0,B32((uint)w),B32((uint)h));
            var pixi=Full("pixi",0,new byte[]{3,8,8,8});
            var colr=Make("colr",A("nclx"),B16(1),B16(transfer),B16(1),new byte[]{0});
            var iprp=Make("iprp",Make("ipco",hvcc,ispe,pixi,colr),Full("ipma",0,B32(1),B16(1),new byte[]{4,0x81,2,3,4}));
            Func<uint,byte[]> meta=o=>Full("meta",0,hdlr,pitm,iloc(o),iinf,iprp);
            var m=meta((uint)(ftyp.Length+meta(0).Length+8));
            using(var f=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None)){foreach(var part in new[]{ftyp,m,B32(size+8),A("mdat"),sample})f.Write(part,0,part.Length);f.Flush(true);}
            var result=Read(output);var rt=Boxes(result,0,result.Length);var rm=One(rt,"meta");var rd=One(rt,"mdat");var loc=Child(result,rm,"iloc",4);
            Need(loc.End-loc.Data==22&&U32(result,loc.Data+14)==rd.Data&&U32(result,loc.Data+18)==size&&Slice(result,rd.Data,rd.End-rd.Data).SequenceEqual(sample),"HEIF extent mismatch");
            var cc=Child(result,Child(result,Child(result,rm,"iprp",4),"ipco"),"hvcC");Need(Slice(result,cc.Start,cc.End-cc.Start).SequenceEqual(hvcc),"HEVC configuration changed");
        }
        public static string Check(Job j,ConvSettings s){
            if(j==null||!j.Probed||!j.HasVideo||j.Kind!=MediaKind.Image||CommandBuilder.IsAnimatedImageSource(j))return "HEIC requires a single opaque SDR still image.";
            if(j.IsHdr||s.SdrHdr!=0||s.RtxActive||s.ScaleActive||s.DnEnabled||s.CaiEnabled||s.Seed!=null&&s.Seed.Enabled||s.Vision!=null&&s.Vision.Enabled||s.SmartResume||s.Overwrite||s.Deint!=0||s.ExtractMode!=0||s.SeqExport!=0||s.KeepVideo||s.ExtraAudio.Count>0||s.ExtraInputs.Count>0||s.Filters.Any(x=>x.Enabled)||!String.IsNullOrWhiteSpace(s.CustomArgs)||!String.IsNullOrWhiteSpace(s.FilterComplex)||ColorProduction.Active(s)||RestorationProduction.Active(s)||AudioLabProduction.Active(s)||LoudnessProduction.Active(s))return "HEIC: use ordinary still-image resolution, rotation and quality only; no overwrite, HDR, advanced filters or engines.";
            return null;
        }
        public static void Encode(string input,string output,int quality,int width,int height,int scaleMode,int rotate,Action<string> log,Func<bool> cancel,GpuEncoders.Encoder gpu=null){
            input=AdvancedRecovery.RequireLocalResource(input);AdvancedRecovery.RequireLocalResource(Runner.FFmpeg);AdvancedRecovery.RequireLocalResource(Runner.FFprobe);
            string dir=LocalQuickConvert.LocalDirectory(Path.GetDirectoryName(output),false);
            Need(Path.GetExtension(output).Equals(".heic",StringComparison.OrdinalIgnoreCase)&&!File.Exists(output)&&!Directory.Exists(output),"choose a new .heic output");
            string demux;var source=LocalQuickConvert.ProbeOpaqueStill(input,out demux,gpu==null?33554432:268000000);Need(source.Width%2==0&&source.Height%2==0,"even dimensions required");
            var src=new FileInfo(input);long length=src.Length;DateTime stamp=src.LastWriteTimeUtc;
            string info=Fx.Probe("-protocol_whitelist file -f "+demux+" -select_streams v:0 -show_streams -show_entries stream=color_primaries,color_transfer,color_space:stream_side_data=side_data_type -of json "+Fx.Q(input));
            var root=MiniJson.Parse(info) as Dictionary<string,object>;object raw;var streams=root!=null&&root.TryGetValue("streams",out raw)?raw as List<object>:null;Need(streams!=null&&streams.Count==1,"cannot read colour tags");
            string prim=MiniJson.Str(streams[0],"color_primaries")??"",trc=MiniJson.Str(streams[0],"color_transfer")??"",matrix=MiniJson.Str(streams[0],"color_space")??"";
            Need(new[]{"","unknown","unspecified","bt709"}.Contains(prim)&&new[]{"","unknown","unspecified","iec61966-2-1","bt709"}.Contains(trc)&&new[]{"","unknown","unspecified","gbr","bt709","bt470bg","smpte170m"}.Contains(matrix),"unsupported source colour tags: "+prim+"/"+trc+"/"+matrix);
            Need(!info.Contains("ICC profile")&&!info.Contains("Display Matrix")&&!info.Contains("Mastering display")&&!info.Contains("Content light"),"embedded colour/orientation metadata requires separate handling");
            int transfer=trc=="bt709"?1:13;string tn=transfer==1?"bt709":"iec61966-2-1";
            if(log!=null)log("HEIC: opaque 8-bit 4:2:0; untagged conventional images interpreted as sRGB.");
            var chain=new List<string>();
            switch(rotate){case 0:break;case 1:chain.Add("transpose=clock");break;case 2:chain.Add("hflip,vflip");break;case 3:chain.Add("transpose=cclock");break;case 4:chain.Add("hflip");break;case 5:chain.Add("vflip");break;default:throw new InvalidOperationException("Invalid rotation.");}
            string sc=CommandBuilder.ScaleFilter(new ConvSettings{ResW=width,ResH=height,ScaleMode=scaleMode},true);if(sc!=null)chain.Add(sc);
            chain.Add("scale=in_color_matrix=auto:in_range=auto:out_color_matrix=bt709:out_range=tv,format=yuv420p,setsar=1,setparams=range=limited:color_primaries=bt709:color_trc="+tn+":colorspace=bt709");
            string id=Guid.NewGuid().ToString("N"),mp4=Path.Combine(dir,".forge-"+id+".mp4"),tmp=Path.Combine(dir,".forge-"+id+".heic");
            try{
                Toolkit.CheckCancel(cancel);string error;
                string args="-protocol_whitelist file -f "+demux+" -i "+Fx.Q(input)+" -map 0:v:0 -vf "+Fx.Q(String.Join(",",chain.ToArray()))+" -frames:v 1 -an -sn -dn -c:v libx265 -preset medium -crf "+Math.Max(0,Math.Min(51,(int)Math.Round(51-Math.Max(1,Math.Min(100,quality))*0.44)))+" -pix_fmt yuv420p -tag:v hvc1 -x265-params "+Fx.Q("keyint=1:bframes=0:repeat-headers=0:pools=2:colorprim=bt709:transfer="+tn+":colormatrix=bt709:range=limited")+" -color_primaries bt709 -color_trc "+tn+" -colorspace bt709 -color_range tv -movflags +write_colr -map_metadata -1 -f mp4";
                if(gpu!=null){
                    if(!String.IsNullOrEmpty(gpu.Vf))chain.Add(gpu.Vf);
                    args=(gpu.Vulkan?Scaling.VulkanArgs:"")+"-protocol_whitelist file -f "+demux+" -i "+Fx.Q(input)+" -map 0:v:0 -vf "+Fx.Q(String.Join(",",chain.ToArray()))+
                        " -frames:v 1 -an -sn -dn "+gpu.Args+" -g 1 -tag:v hvc1 -color_primaries bt709 -color_trc "+tn+" -colorspace bt709 -color_range tv -movflags +write_colr -map_metadata -1 -f mp4";
                }
                int rc=Fx.Run(args+" "+Fx.Q(mp4),1,null,log,cancel,out error);Toolkit.CheckCancel(cancel);Need(rc==0,"HEVC encode failed: "+error);
                var e=Fx.Info(mp4);Need(e.Probed&&e.VideoCodec=="hevc"&&e.PixFmt=="yuv420p"&&e.ColorSpace=="bt709"&&e.ColorPrimaries=="bt709"&&e.ColorTransfer==tn&&e.ColorRange=="tv","encoded colour tags differ: "+e.VideoCodec+"/"+e.PixFmt+"/"+e.ColorSpace+"/"+e.ColorPrimaries+"/"+e.ColorTransfer+"/"+e.ColorRange);
                Wrap(mp4,tmp,e.Width,e.Height,transfer,gpu==null?33554432:268000000);Toolkit.CheckCancel(cancel);src.Refresh();Need(src.Exists&&src.Length==length&&src.LastWriteTimeUtc==stamp,"source changed");LocalQuickConvert.LocalDirectory(dir,false);File.Move(tmp,output);
            }finally{foreach(string p in new[]{mp4,tmp})if(File.Exists(p))File.Delete(p);}
        }
    }
}
