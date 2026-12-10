using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FFmpegForge
{
    // Upstream 4.1 v360/stereo3d presets, with explicit projection geometry.
    // MKV only, no silent dropping of subtitle/data/attachment/chapter streams.
    public static class SpatialVideo
    {
        public static readonly string[] VrKinds={
            "Equirectangular 360 -> cubemap 3x2","Cubemap 3x2 -> equirectangular 360",
            "Dual fisheye 195 deg -> equirectangular 360","Single fisheye 180 deg -> VR180",
            "VR180 SBS fisheye 190 deg -> VR180 SBS","Equirectangular 360 -> flat view",
            "Flat 16:9 -> equirectangular 360","Equirectangular 360 -> little planet",
            "Equirectangular 360 -> EAC","Rotate equirectangular 360"
        };
        public static readonly string[] StereoKinds={
            "Full SBS (left first) -> full Top/Bottom","Full Top/Bottom -> full SBS (left first)",
            "Half SBS -> full SBS","Full SBS -> half SBS","Half Top/Bottom -> full Top/Bottom",
            "Full Top/Bottom -> half Top/Bottom","SBS -> red/cyan Dubois anaglyph",
            "Top/Bottom -> red/cyan Dubois anaglyph","SBS -> left eye only",
            "Top/Bottom -> left eye only","Swap eyes (SBS, right first)","SBS -> row interleaved (passive 3D TV)"
        };
        sealed class Plan {public int W,H;public string Filter,Tag,InputTag;public bool Complex;}
        static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        static object Get(object x,string k){var d=x as Dictionary<string,object>;object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
        static string S(object x,string k){return MiniJson.Str(x,k)??"";}
        static List<object> Items(object x,string k){return Get(x,k) as List<object>??new List<object>();}
        static int N(object x,string k){return (int)MiniJson.Num(x,k,0);}
        static string Tag(object v){
            var tags=Get(v,"tags") as Dictionary<string,object>;
            if(tags!=null)foreach(var kv in tags)if(kv.Key.Equals("stereo_mode",StringComparison.OrdinalIgnoreCase))return Convert.ToString(kv.Value);
            return "";
        }
        static object Probe(string p){
            return MiniJson.Parse(Fx.Probe("-protocol_whitelist file -f matroska -show_streams -show_chapters -show_data_hash sha256 -of json "+Fx.Q(p)));
        }
        static Plan VrPlan(TCtx c,int w,int h){
            int k=c.I("mode"),ow=(int)c.N("w");
            Need(k>=0&&k<VrKinds.Length&&ow>=96&&ow<=7680&&ow%96==0,"Choose a valid projection and output width divisible by 96.");
            double yaw=c.N("yaw"),pitch=c.N("pitch"),fov=c.N("fov");
            Need(yaw>=-180&&yaw<=180&&pitch>=-90&&pitch<=90&&fov>=30&&fov<=150,"Invalid view rotation/FOV.");
            if(k==1)Need(w*2==h*3,"Cubemap must be 3:2.");
            else if(k==3)Need(w==h,"Single fisheye must be square.");
            else if(k==6)Need(w*9==h*16,"Flat source must be 16:9.");
            else Need(w==h*2,"Selected projection requires a 2:1 source canvas.");
            int oh=k==0||k==8?ow*2/3:k==3||k==7?ow:k==5?ow*9/16:ow/2;
            double vfov=2*Math.Atan(Math.Tan(fov*Math.PI/360)*9/16)*180/Math.PI;
            string view=":yaw="+Fx.F(yaw)+":pitch="+Fx.F(pitch),f=":h_fov="+Fx.F(fov)+":v_fov="+Fx.F(vfov);
            string[] routes={"e:c3x2","c3x2:e","dfisheye:e:ih_fov=195:iv_fov=195","fisheye:hequirect:ih_fov=180:iv_fov=180",
                "fisheye:hequirect:in_stereo=sbs:out_stereo=sbs:ih_fov=190:iv_fov=190","e:flat"+view+f,
                "flat:e:ih_fov="+Fx.F(fov)+":iv_fov="+Fx.F(vfov),"e:sg:pitch=-90:h_fov=290:v_fov=290","e:eac","e:e"+view};
            return new Plan{W=ow,H=oh,Tag=k==4?"left_right":"mono",InputTag=k==4?"left_right":"mono",
                Filter="v360="+routes[k]+":w="+(k==4?ow/2:ow)+":h="+oh+":interp=lanczos,setsar=1"};
        }
        static Plan StereoPlan(TCtx c,int w,int h){
            int k=c.I("mode");Need(k>=0&&k<StereoKinds.Length,"Unknown stereo layout.");
            bool tb=k==1||k==4||k==5||k==7||k==9;
            Need(w%4==0&&h%4==0,"Stereo input dimensions must be divisible by four.");
            int ow=w,oh=h;string tag=tb?"top_bottom":"left_right",filter="";
            var p=new Plan{InputTag=tag};
            if(k==0){ow=w/2;oh=h*2;tag="top_bottom";filter="stereo3d=sbsl:abl";}
            else if(k==1){ow=w*2;oh=h/2;tag="left_right";filter="stereo3d=abl:sbsl";}
            else if(k>=2&&k<=5){
                if(k==2)ow=w*2;if(k==3)ow=w/2;if(k==4)oh=h*2;if(k==5)oh=h/2;
                int iw=tb?w:w/2,ih=tb?h/2:h,ew=tb?ow:ow/2,eh=tb?oh/2:oh;
                Need(ew%2==0&&eh%2==0,"Each eye must have even dimensions.");
                // Resample each eye independently; no interpolation across the packing seam.
                filter="[0:v:0]sidedata=mode=delete:type=STEREO3D,split[a][b];[a]crop="+iw+":"+ih+":0:0,scale="+ew+":"+eh+":flags=lanczos,setsar=1[l];[b]crop="+iw+":"+ih+":"+(tb?0:iw)+":"+(tb?ih:0)+",scale="+ew+":"+eh+":flags=lanczos,setsar=1[r];[l][r]"+(tb?"vstack":"hstack")+",setsar=1[out]";
                p.Complex=true;
            }else if(k==6||k==7||k==8||k==9){
                ow=tb?w:w/2;oh=tb?h/2:h;tag=k<=7?"anaglyph_cyan_red":"mono";
                filter="stereo3d="+(tb?"abl":"sbsl")+":"+(k<=7?"arcd":"ml");
            }else if(k==10){tag="right_left";filter="stereo3d=sbsl:sbsr";}
            else{ow=w/2;oh=h*2;tag="row_interleaved_lr";filter="stereo3d=sbsl:irl";}
            p.W=ow;p.H=oh;p.Tag=tag;p.Filter=p.Complex?filter:filter+",setsar=1";
            return p;
        }
        static void VerifyTag(object v,string tag){
            string actual=Tag(v);
            Need(tag=="mono"?(actual==""||actual=="mono"):actual==tag,"Matroska stereo mode does not match the chosen layout.");
            var sides=Items(v,"side_data_list");
            if(tag=="left_right"||tag=="right_left"||tag=="top_bottom"||tag=="row_interleaved_lr"){
                var s=sides.FirstOrDefault(x=>S(x,"side_data_type")=="Stereo 3D");
                Need(s!=null&&S(s,"type")== (tag=="top_bottom"?"top and bottom":tag=="row_interleaved_lr"?"interleaved lines":"side by side")&&N(s,"inverted")== (tag=="right_left"?1:0),"Matroska stereo side data mismatch.");
            }
        }
        static readonly string[] StereoHandoff={"sbsl:abl","abl:sbsl","sbs2l:sbsl","sbsl:sbs2l","ab2l:abl","abl:ab2l","sbsl:arcd","abl:arcd","sbsl:ml","abl:ml","sbsl:sbsr","sbsl:irl"};
        public static bool IsHandoff(string s){
            if(s==null||s.Length>400)return false;
            if(StereoHandoff.Any(x=>s=="stereo3d="+x))return true;
            return System.Text.RegularExpressions.Regex.IsMatch(s,@"\Av360=(?:e:c3x2|c3x2:e|dfisheye:e|fisheye:hequirect|e:flat|flat:e|e:sg|e:eac|e:e)(?::(?:ih_fov|iv_fov|h_fov|v_fov|pitch|yaw|w|h)=-?[0-9]{1,5}(?:\.[0-9]{1,6})?|:in_stereo=sbs|:out_stereo=sbs)*:interp=lanczos,setsar=1\z");
        }
        public static string Vr(TCtx c,string path){return Export(c,path,true);}
        public static string Stereo(TCtx c,string path){return Export(c,path,false);}
        static string Export(TCtx c,string path,bool vr){
            Toolkit.CheckCancel(c.Cancel);VerifiedMkv.CheckPath(path);
            var source=new FileInfo(path);long len=source.Length;DateTime stamp=source.LastWriteTimeUtc;
            var inventory=Probe(path);var streams=Items(inventory,"streams");
            Need(streams.Count>=1&&streams.Count<=17&&S(streams[0],"codec_type")=="video"&&streams.Skip(1).All(x=>S(x,"codec_type")=="audio")&&Items(inventory,"chapters").Count==0,"One first video stream, up to 16 audio tracks, no other streams or chapters required.");
            var v=streams[0];int w=N(v,"width"),h=N(v,"height");
            Need(w>0&&h>0&&w%2==0&&h%2==0&&(long)w*h<=33554432&&S(v,"pix_fmt")=="yuv420p"&&S(v,"field_order")=="progressive"&&S(v,"sample_aspect_ratio")=="1:1","Progressive square-pixel SDR 8-bit 4:2:0 required.");
            Need(S(v,"color_range")=="tv"&&S(v,"color_space")=="bt709"&&S(v,"color_primaries")=="bt709"&&S(v,"color_transfer")=="bt709","Explicit limited-range Rec.709 tags required.");
            var p=vr?VrPlan(c,w,h):StereoPlan(c,w,h);
            Need(p.W>0&&p.H>0&&p.W%2==0&&p.H%2==0&&p.W<=7680&&p.H<=7680&&(long)p.W*p.H<=33554432,"Output geometry exceeds the route limit.");
            string originalTag=Tag(v);
            Need(originalTag==""||originalTag==p.InputTag,"Existing stereo tag conflicts with selected source layout.");
            Need(Items(v,"side_data_list").All(x=>S(x,"side_data_type")=="Stereo 3D"),"Source rotation, spherical or other stream side data is not supported.");
            if(originalTag!="")VerifyTag(v,p.InputTag);
            if(c.B("tofilters")){
                Need(c.Host!=null&&c.Files.Count<=1,"Add to filters requires one source and the main conversion window.");
                string expr=vr?p.Filter:"stereo3d="+StereoHandoff[c.I("mode")];
                Need(IsHandoff(expr),"Unsupported spatial filter handoff.");
                c.Host.AddVideoFilter(expr);c.Log("Added spatial filter; review output size and stereo metadata in the main conversion settings.");c.Progress(1);return null;
            }
            var times=ProfessionalSequence.Scan("-f matroska -i "+Fx.Q(path),w,h,"yuv420p",true,c.Cancel);
            int enc=c.I("enc");Need(enc==0||enc==1,"Unknown video codec.");
            string dest=Fx.OutPath(path,vr?"VR projection":"stereo layout",".mkv");
            string tmp=Path.Combine(Path.GetDirectoryName(dest),".forge-spatial-"+Guid.NewGuid().ToString("N")+".mkv");
            try{
                string colour="setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709";
                string filter=p.Complex?"-filter_complex "+Fx.Q(p.Filter.Replace("[out]",","+colour+"[out]"))+" -map \"[out]\"":"-map 0:v:0 -vf "+Fx.Q("sidedata=mode=delete:type=STEREO3D,"+p.Filter+","+colour);
                string args="-xerror -copyts -protocol_whitelist file -f matroska -noautorotate -i "+Fx.Q(path)+" "+filter+" -map 0:a? -c:a copy "+(enc==0?"-c:v libx264 -crf 17 -preset medium":"-c:v ffv1")+" -pix_fmt yuv420p -fps_mode passthrough -color_range tv -colorspace bt709 -color_primaries bt709 -color_trc bt709 -map_metadata 0 -map_chapters -1 -metadata:s:v:0 stereo_mode="+p.Tag+" -avoid_negative_ts disabled "+Fx.Q(tmp);
                c.Log("Explicit "+p.W+"x"+p.H+" "+p.Tag+" output; "+(enc==0?"H.264 CRF17":"FFV1 lossless")+"; audio stream copy.");
                string err;int rc=c.Ff(args,0,out err);Toolkit.CheckCancel(c.Cancel);Need(rc==0&&File.Exists(tmp),"Spatial conversion failed: "+err);
                var output=Probe(tmp);var os=Items(output,"streams");Need(os.Count==streams.Count&&Items(output,"chapters").Count==0,"Output stream inventory mismatch.");
                Need(S(os[0],"codec_name")== (enc==0?"h264":"ffv1")&&N(os[0],"width")==p.W&&N(os[0],"height")==p.H&&S(os[0],"sample_aspect_ratio")=="1:1","Output codec or geometry mismatch.");
                foreach(string key in new[]{"color_range","color_space","color_primaries","color_transfer"})Need(S(v,key)==S(os[0],key),"Output colour tag mismatch: "+key);
                VerifyTag(os[0],p.Tag);
                var actual=ProfessionalSequence.Scan("-f matroska -i "+Fx.Q(tmp),p.W,p.H,"yuv420p",true,c.Cancel);
                Need(times.SequenceEqual(actual),"Decoded video timestamps changed.");
                for(int i=1;i<streams.Count;i++)foreach(string key in new[]{"codec_type","codec_name","sample_rate","channels","channel_layout","extradata_hash","time_base"})Need(S(streams[i],key)==S(os[i],key),"Audio stream property changed: "+key);
                VerifiedMkv.VerifyCopiedAudio(path,tmp,c.Cancel,streams.Count-1);
                source.Refresh();Need(source.Length==len&&source.LastWriteTimeUtc==stamp,"Source changed during conversion.");
                Toolkit.CheckCancel(c.Cancel);File.Move(tmp,dest);c.Progress(1);return dest;
            }finally{try{File.Delete(tmp);}catch{}}
        }
    }
}
