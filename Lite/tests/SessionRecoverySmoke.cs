using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FFmpegForge;
using System.Reflection;
using System.Windows.Forms;
public static class SessionRecoverySmoke
{
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Reject(Action a){try{a();throw new Exception("Unexpected success");}catch(InvalidOperationException){}}
    static object Field(MainForm f,string name){return typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
    static Dictionary<string,string> Capture(MainForm f){return (Dictionary<string,string>)typeof(MainForm).GetMethod("CaptureSessionSettings",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,null);}
    static void Restore(MainForm f,Dictionary<string,string> d){
        try{typeof(MainForm).GetMethod("RestoreSessionSettings",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,new object[]{d});}
        catch(TargetInvocationException e){throw e.InnerException;}
    }
    static void Choose(MainForm f,string name,string key){
        var c=(ComboBox)Field(f,name);
        for(int i=0;i<c.Items.Count;i++){var x=c.Items[i] as Choice;if(x!=null&&x.Key==key){c.SelectedIndex=i;return;}}
        throw new Exception("Missing choice "+key);
    }
    static void Equal(Dictionary<string,string> a,Dictionary<string,string> b){Check(a.Count==b.Count&&a.All(x=>b.ContainsKey(x.Key)&&b[x.Key]==x.Value),"Configuration roundtrip mismatch: "+String.Join(",",a.Where(x=>!b.ContainsKey(x.Key)||b[x.Key]!=x.Value).Select(x=>x.Key)));}
    static void Configuration(MainForm f,string root){
        foreach(var name in new[]{"chkDn","chkCai","chkVsr","chkHdr","chkDlss","chkSeed","chkVision"})((CheckBox)Field(f,name)).Checked=false;
        ((List<FilterEntry>)Field(f,"filters")).Clear();
        foreach(var name in new[]{"txtGraph","txtExtraInputs","txtCustom"})((TextBox)Field(f,name)).Text="";
        ((ComboBox)Field(f,"cbCover")).SelectedIndex=0;
        typeof(MainForm).GetMethod("SetCategory",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,new object[]{MediaKind.Video});
        var baseline=Capture(f);Check(baseline["unsupported"]=="","Unexpected default advanced configuration: "+baseline["unsupported"]);
        Choose(f,"cbVCodec","nvh265");Choose(f,"cbACodec","flac");
        ((NumericUpDown)Field(f,"nuNvCrf")).Value=21;
        ((ComboBox)Field(f,"cbPreset")).SelectedIndex=4;
        ((ComboBox)Field(f,"cbFps")).SelectedIndex=5;
        var res=(MainForm.ResPicker)Field(f,"resVideo");res.W.Value=1920;res.H.Value=1080;
        ((CheckBox)Field(f,"chkSameDir")).Checked=false;
        ((TextBox)Field(f,"txtOutDir")).Text=Path.Combine(root,"中文 & (output) %");
        ((TextBox)Field(f,"txtStart")).Text="00:01:23.500";
        ((TextBox)Field(f,"txtEnd")).Text="00:03:10";
        ((CheckBox)Field(f,"chkSubs")).Checked=true;
        ((CheckBox)Field(f,"chkResumable")).Checked=true;
        var selected=Capture(f);Check(selected["video_codec"]=="nvh265"&&selected["audio_codec"]=="flac","Stable codec keys");
        using(var recovery=new SessionRecovery(root)){
            recovery.Save(new SessionRecovery.Snapshot{Files=new string[0],Settings=selected});
            Restore(f,baseline);Equal(baseline,Capture(f));
            Restore(f,recovery.Load().Settings);Equal(selected,Capture(f));recovery.Discard();
        }
        var bad=new Dictionary<string,string>(selected);bad["video_codec"]="missing-encoder";
        Reject(()=>Restore(f,bad));Equal(selected,Capture(f));
        bad=new Dictionary<string,string>(selected);bad["video_bitrate"]="999999999";
        Reject(()=>Restore(f,bad));Equal(selected,Capture(f));
        bad=new Dictionary<string,string>(selected);bad["unexpected"]="x";
        Reject(()=>Restore(f,bad));Equal(selected,Capture(f));
        ((TextBox)Field(f,"txtCustom")).Text="-metadata title=example";
        var raw=Capture(f);Check(raw["custom_args"]=="-metadata title=example","Raw command not saved.");
        Restore(f,raw);Check((bool)Field(f,"sessionRawNeedsReview"),"Raw command review not required.");
        ((TextBox)Field(f,"txtCustom")).Text="";
        Restore(f,baseline);Equal(baseline,Capture(f));
        Console.WriteLine("PASS: versioned conversion settings persisted, exact controls restored, codec keys and invalid-field refusal");
    }
    static void SetField(MainForm f,string name,object value){typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(f,value);}
    static void StudioConfiguration(MainForm f,string root){
        var baseline=Capture(f);
        var legacy=new Dictionary<string,string>(baseline);
        foreach(string k in new[]{"format_identity","video_encoder_identity","audio_encoder_identity"})legacy.Remove(k);
        foreach(string k in new[]{"restoration","audio_lab","grade_a","grade_b","grade_c","grade_d","grade_index","grade_enabled"})legacy.Remove(k);
        foreach(string k in new[]{"filter_rows","filter_graph","custom_args","extra_input_text","extra_input_refs","extra_tracks","cover_ref"})legacy.Remove(k);
        legacy["schema"]="forge-conversion-1";
        Restore(f,legacy);Equal(baseline,Capture(f));
        string lut=Path.Combine(root,"色彩 & 100%.cube");
        File.WriteAllText(lut,"LUT_3D_SIZE 2\n0 0 0\n1 0 0\n0 1 0\n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1 1 1\n");
        SetField(f,"liteRestore",new RestoreSettings{Enabled=true,Source="dvd",Strength=2,Deblock=true,Deband=true,Denoise=true,AutoDeint=false,Grain=1});
        var audio=new AudioLabSettings{Enabled=true,Denoise=1,Strength=2,Declip=true,Declick=true,Vinyl=true,Mbc=2,EqOn=true};
        audio.Eq.Add(new EqBand{Type=0,F=432.123456789,G=-4.25,Q=1.23456789});
        audio.Eq.Add(new EqBand{Type=3,F=38,G=0,Q=0.707});
        SetField(f,"liteAudio",audio);
        var grades=new[]{new GradeSettings{Name="A",Enabled=true,Lut=lut},new GradeSettings{Name="B",Enabled=true,CurveM="0/0 0.5/0.62 1/1",Contrast=1.123456789},new GradeSettings{Name="C",Enabled=false,CmIn="pq",CmOut="709"},new GradeSettings{Name="D",Enabled=true,Aces=2,OcioConfig=ColorTools.StudioConfig}};
        grades[0].Wheels[1][3]=0.1234567890123;
        grades[1].Hsl[2][0]=17.123456789;
        grades[2].MatchLut=lut;
        SetField(f,"liteGrades",grades);SetField(f,"liteGradeCurrent",1);SetField(f,"liteGradeEnabled",true);
        var selected=Capture(f);Check(selected["schema"]=="forge-conversion-4"&&selected["unsupported"]=="","Studio configuration not captured.");
        using(var recovery=new SessionRecovery(root)){
            recovery.Save(new SessionRecovery.Snapshot{Files=new string[0],Settings=selected});
            Restore(f,baseline);Equal(baseline,Capture(f));
            Restore(f,recovery.Load().Settings);Equal(selected,Capture(f));recovery.Discard();
        }
        var g=((GradeSettings[])Field(f,"liteGrades"));
        Check(g[0].Wheels[1][3]==0.1234567890123&&g[1].Hsl[2][0]==17.123456789&&g[2].MatchLut==lut&&g[3].Aces==2,"Precise four-slot grade values");
        Check(((AudioLabSettings)Field(f,"liteAudio")).Eq[0].F==432.123456789&&((RestoreSettings)Field(f,"liteRestore")).Strength==2,"Restoration/EQ exact values");
        Reject(()=>Restore(f,legacy));Equal(selected,Capture(f));
        var bad=new Dictionary<string,string>(selected);bad["audio_lab"]=StudioRecovery.SaveAudio(new AudioLabSettings{Strength=9});
        Reject(()=>Restore(f,bad));Equal(selected,Capture(f));
        bad=new Dictionary<string,string>(selected);bad["grade_index"]="4";
        Reject(()=>Restore(f,bad));Equal(selected,Capture(f));
        bad=new Dictionary<string,string>(selected);bad["grade_a"]=StudioRecovery.SaveGrade(new GradeSettings{Name="A",CurveM="0/0 0/1"});
        Reject(()=>Restore(f,bad));Equal(selected,Capture(f));
        Restore(f,baseline);Equal(baseline,Capture(f));
        File.AppendAllText(lut,"# changed\n");
        Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));
        File.Delete(lut);
        Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));
        Console.WriteLine("PASS: four exact grade slots, conventional restoration and EQ, v1 compatibility, invalid settings and changed/missing LUT refusal");
    }
    static void AdvancedConfiguration(MainForm f,string root){
        var baseline=Capture(f);
        var legacy=new Dictionary<string,string>(baseline);
        foreach(string k in new[]{"format_identity","video_encoder_identity","audio_encoder_identity"})legacy.Remove(k);
        foreach(string k in new[]{"filter_rows","filter_graph","custom_args","extra_input_text","extra_input_refs","extra_tracks","cover_ref"})legacy.Remove(k);
        legacy["schema"]="forge-conversion-2";
        Restore(f,legacy);Equal(baseline,Capture(f));
        string input=Path.Combine(root,"辅助 & (clip) %.mkv"),track=Path.Combine(root,"音轨 & (eng) %.wav"),cover=Path.Combine(root,"封面 & (cover) %.png");
        File.WriteAllText(input,"extra input");File.WriteAllText(track,"extra track");File.WriteAllText(cover,"cover");
        var rows=(List<FilterEntry>)Field(f,"filters");
        rows.Add(new FilterEntry{Kind='V',Enabled=true,Expr="eq=contrast=1.2",Values=new Dictionary<string,string>{{"contrast","1.2"},{"note","中文 & %"}}});
        rows.Add(new FilterEntry{Kind='A',Enabled=false,Expr="volume=0.75"});
        rows.Add(new FilterEntry{Kind='V',Enabled=true,Expr="hflip",Values=new Dictionary<string,string>()});
        ((TextBox)Field(f,"txtGraph")).Text="[0:v][1:v]overlay=10:20[vout];\r\n[0:a]anull[aout]";
        ((TextBox)Field(f,"txtCustom")).Text="-metadata title=\"中文 & %\"";
        ((TextBox)Field(f,"txtExtraInputs")).Text="  \""+input+"\"  ";
        ((List<ExtraTrack>)Field(f,"extraTracks")).Add(new ExtraTrack{Path=track,Lang="eng",Title="Commentary 中文",DelayMs=-125,Default=true});
        SetField(f,"coverPath",cover);((ComboBox)Field(f,"cbCover")).SelectedIndex=2;
        var selected=Capture(f);Check(selected["unsupported"]=="","Advanced configuration unexpectedly gated.");
        using(var recovery=new SessionRecovery(root)){
            recovery.Save(new SessionRecovery.Snapshot{Files=new string[0],Settings=selected});
            Restore(f,baseline);Equal(baseline,Capture(f));
            Restore(f,recovery.Load().Settings);Equal(selected,Capture(f));recovery.Discard();
        }
        Check((bool)Field(f,"sessionRawNeedsReview"),"Raw filter/command approval not armed.");
        var restored=(List<FilterEntry>)Field(f,"filters");
        Check(restored.Count==3&&restored[0].Values["note"]=="中文 & %"&&restored[1].Kind=='A'&&!restored[1].Enabled&&restored[2].Values.Count==0,"Filter order, raw editor metadata or enabled state lost.");
        Check(((CheckedListBox)Field(f,"filterList")).Items.Count==3,"Filter list not refreshed.");
        var t=((List<ExtraTrack>)Field(f,"extraTracks")).Single();
        Check(t.Path==track&&t.Lang=="eng"&&t.Title=="Commentary 中文"&&t.DelayMs==-125&&t.Default,"External audio options lost.");
        Check(((ListBox)Field(f,"lbTracks")).Items.Count==1&&((Label)Field(f,"lblCoverFile")).Text.Contains(Path.GetFileName(cover)),"Track/cover UI not refreshed.");
        Reject(()=>Restore(f,legacy));Equal(selected,Capture(f));
        var invalid=new Dictionary<string,string>(selected);
        invalid["extra_input_text"]="C:\\different.mkv";Reject(()=>Restore(f,invalid));Equal(selected,Capture(f));
        invalid=new Dictionary<string,string>(selected);invalid["filter_rows"]="[[\"X\",\"1\",\"hflip\",null]]";Reject(()=>Restore(f,invalid));Equal(selected,Capture(f));
        invalid=new Dictionary<string,string>(selected);invalid["extra_input_refs"]="[[\"\\\\\\\\server\\\\share\\\\file.mkv\",\"0\",\"0\"]]";Reject(()=>Restore(f,invalid));Equal(selected,Capture(f));
        invalid=new Dictionary<string,string>(selected);invalid["extra_tracks"]=AdvancedRecovery.SaveTracks(new[]{t,t});Reject(()=>Restore(f,invalid));Equal(selected,Capture(f));
        Restore(f,baseline);Equal(baseline,Capture(f));
        File.AppendAllText(track,"changed");Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));
        File.Delete(input);Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));
        File.Delete(track);File.Delete(cover);
        Console.WriteLine("PASS: exact filter/editor/graph/custom settings, resource stamps, external track and cover UI, legacy v2 and explicit raw command review");
    }
    static object Invoke(MainForm f,string method,params object[] args){
        try{return typeof(MainForm).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,args);}
        catch(TargetInvocationException e){throw e.InnerException;}
    }
    static string[] Queue(MainForm f){return ((ListView)Field(f,"list")).Items.Cast<ListViewItem>().Select(x=>((Job)x.Tag).Path).ToArray();}
    static void ProjectConfiguration(MainForm f,string root){
        var baseline=Capture(f);
        string one=Path.Combine(root,"工程源一 & %.mkv"),two=Path.Combine(root,"工程源二 (test).mkv"),file=Path.Combine(root,"手动项目 & %.forgeproj");
        File.WriteAllText(one,"one");File.WriteAllText(two,"two");
        var view=(ListView)Field(f,"list");
        view.Items.Clear();
        f.AddFromCommandLine(new[]{one,two});
        Check(Queue(f).SequenceEqual(new[]{one,two}),"Initial project queue");
        ((NumericUpDown)Field(f,"nuNvCrf")).Value=19;
        var selected=Capture(f);
        Invoke(f,"SaveManualProject",file,false);
        var project=SessionRecovery.OpenProject(file);
        Check(project.Files.SequenceEqual(new[]{one,two}),"Project queue order");Equal(selected,project.Settings);
        byte[] before=File.ReadAllBytes(file);
        Reject(()=>Invoke(f,"SaveManualProject",file,false));
        Check(before.SequenceEqual(File.ReadAllBytes(file)),"Unapproved project overwrite");
        string other=Path.Combine(root,"unrelated.forgeproj");File.WriteAllText(other,"not a project");
        Reject(()=>Invoke(f,"SaveManualProject",other,true));
        Check(File.ReadAllText(other)=="not a project","Unrelated file overwritten");
        Reject(()=>Invoke(f,"SaveManualProject",Path.Combine(root,"autosave.forgeproj"),true));
        Reject(()=>Invoke(f,"SaveManualProject",Path.Combine(root,"wrong.txt"),true));
        ((NumericUpDown)Field(f,"nuNvCrf")).Value=24;
        Invoke(f,"SaveManualProject",file,true);
        Check(SessionRecovery.OpenProject(file).Settings["nvenc_cq"]=="24","Explicit project replacement");
        var invalid=new SessionRecovery.Snapshot{Files=new[]{Path.Combine(root,"missing.mkv")},Settings=selected};
        var prior=Capture(f);
        Reject(()=>Invoke(f,"ApplyProjectSnapshot",invalid));Equal(prior,Capture(f));
        Check(Queue(f).SequenceEqual(new[]{one,two}),"Missing source changed queue");
        invalid=new SessionRecovery.Snapshot{Files=new[]{one},Settings=new Dictionary<string,string>(selected)};
        invalid.Settings["video_codec"]="unknown-codec";
        Reject(()=>Invoke(f,"ApplyProjectSnapshot",invalid));Equal(prior,Capture(f));
        Check(Queue(f).SequenceEqual(new[]{one,two}),"Invalid settings changed queue");
        view.Items.Clear();f.AddFromCommandLine(new[]{two});
        Invoke(f,"ApplyProjectSnapshot",project);
        Equal(selected,Capture(f));Check(Queue(f).SequenceEqual(new[]{one,two}),"Project did not restore exact queue");
        Check(!(bool)Field(f,"running"),"Project started encoding");
        using(var dialog=(Form)Invoke(f,"CreateProjectsDialog")){
            dialog.Show();Application.DoEvents();
            Check(dialog.Text.Contains("Projects"),"Project UI did not open");
            dialog.Close();
        }
        var settings=(Dictionary<string,string>)Field(f,"settings");
        settings["autosave"]="0";settings["autosave_s"]="15";
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        Check(!(bool)typeof(MainForm).GetProperty("SessionAutosaveEnabled",flags).GetValue(f,null),"Autosave disabled");
        Check((int)typeof(MainForm).GetProperty("SessionAutosaveSeconds",flags).GetValue(f,null)==15,"Autosave interval");
        settings["autosave_s"]="999999";Check((int)typeof(MainForm).GetProperty("SessionAutosaveSeconds",flags).GetValue(f,null)==60,"Invalid persisted interval");
        Reject(()=>Invoke(f,"SetSessionAutosave",true,9));
        string cache=Path.Combine(root,"timer-test");
        using(var recovery=new SessionRecovery(cache)){
            SetField(f,"sessionRecovery",recovery);
            settings["autosave"]="1";settings["autosave_s"]="10";
            Invoke(f,"RestartSessionTimer");
            Check(((Timer)Field(f,"sessionTimer")).Interval==10000&&recovery.Load().Files.Length==2,"Autosave timer and snapshot");
            SetField(f,"sessionPreserveSnapshot",true);
            Invoke(f,"RestartSessionTimer");
            Check(Field(f,"sessionTimer")==null&&recovery.Load().Files.Length==2,"Preserved snapshot overwritten");
            SetField(f,"sessionPreserveSnapshot",false);
            settings["autosave"]="0";Invoke(f,"RestartSessionTimer");
            Check(Field(f,"sessionTimer")==null&&recovery.Load().Files.Length==2,"Disabled autosave removed previous snapshot");
            SetField(f,"sessionRecovery",null);
            recovery.Discard();
        }
        settings.Remove("autosave");settings.Remove("autosave_s");
        view.Items.Clear();Restore(f,baseline);
        File.Delete(file);File.Delete(other);
        Console.WriteLine("PASS: manual project atomic save/open, explicit overwrite, unrelated file protection, queue replacement and rollback, autosave timer and preserved snapshot, project UI");
    }
    static void CatalogConfiguration(MainForm f,string root)
    {
        var baseline=Capture(f);
        var legacy=new Dictionary<string,string>(baseline);
        foreach(string k in new[]{"format_identity","video_encoder_identity","audio_encoder_identity"})legacy.Remove(k);
        legacy["schema"]="forge-conversion-3";
        Restore(f,legacy);Equal(baseline,Capture(f));
        var priorFormats=FormatCatalog.Dynamic;
        var priorEncoders=FormatCatalog.Encoders;
        bool priorLoaded=FormatCatalog.Loaded;string priorError=FormatCatalog.LoadError;
        try{
            // Controlled catalog fixture: independently test identity changes,
            // reordered/renamed presentation labels and ambiguous metadata.
            var format=new OutFormat(MediaKind.Video,"nut","NUT — test catalog [nut]","codec:ffv1","codec:flac","",false){Dynamic=true,Muxer="nut"};
            var encoder=new EncoderInfo{Name="ffv1",Type='V',Codec="ffv1",Desc="FFV1"};
            var audio=new EncoderInfo{Name="flac",Type='A',Codec="flac",Desc="FLAC"};
            FormatCatalog.Dynamic=new List<OutFormat>{format};
            FormatCatalog.Encoders=new List<EncoderInfo>{encoder,audio,new EncoderInfo{Name="libx264",Type='V',Codec="h264",Desc="H.264"},new EncoderInfo{Name="libx265",Type='V',Codec="hevc",Desc="HEVC"},new EncoderInfo{Name="libsvtav1",Type='V',Codec="av1",Desc="AV1"},new EncoderInfo{Name="libvpx-vp9",Type='V',Codec="vp9",Desc="VP9"},new EncoderInfo{Name="prores_ks",Type='V',Codec="prores",Desc="ProRes"},new EncoderInfo{Name="libtheora",Type='V',Codec="theora",Desc="Theora"}};FormatCatalog.Loaded=true;FormatCatalog.LoadError=null;
            Invoke(f,"OnFormatsLoaded");
            var formats=(ComboBox)Field(f,"cbFormat");
            formats.SelectedItem=format;
            Choose(f,"cbVCodec","enc:ffv1");Choose(f,"cbACodec","enc:flac");
            var selected=Capture(f);
            Check(selected["unsupported"]==""&&selected["format_identity"].Contains("nut")&&selected["video_encoder_identity"].Contains("ffv1"),"Dynamic identity not captured");
            using(var recovery=new SessionRecovery(root)){
                recovery.Save(new SessionRecovery.Snapshot{Files=new string[0],Settings=selected});
                Restore(f,baseline);Equal(baseline,Capture(f));
                Restore(f,recovery.Load().Settings);Equal(selected,Capture(f));recovery.Discard();
            }
            Check((bool)Field(f,"sessionRawNeedsReview"),"Dynamic review not armed.");
            format.Label="NUT — renamed presentation";
            Invoke(f,"OnFormatsLoaded");
            Restore(f,selected);
            var renamed=Capture(f);
            Check(renamed["format"]==format.Label&&renamed["format_identity"]==selected["format_identity"],"Label change altered identity");
            var bad=new Dictionary<string,string>(selected);bad["video_encoder_identity"]="forged";
            Reject(()=>Restore(f,bad));Equal(renamed,Capture(f));
            bad=new Dictionary<string,string>(selected);bad["format_identity"]="forged";
            Reject(()=>Restore(f,bad));Equal(renamed,Capture(f));
            Restore(f,baseline);Equal(baseline,Capture(f));
            FormatCatalog.Encoders.Remove(encoder);
            Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));
            FormatCatalog.Encoders.Add(encoder);
            encoder.Codec="changed";
            Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));encoder.Codec="ffv1";
            FormatCatalog.Dynamic.Add(new OutFormat(MediaKind.Video,"nut","Duplicate","codec:ffv1","codec:flac","",false){Dynamic=true,Muxer="nut"});
            Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));FormatCatalog.Dynamic.RemoveAt(1);
            format.VCodec="codec:h264";Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));format.VCodec="codec:ffv1";
            FormatCatalog.Loaded=false;Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));
            FormatCatalog.Loaded=true;FormatCatalog.LoadError="fixture failure";Reject(()=>Restore(f,selected));Equal(baseline,Capture(f));
            FormatCatalog.LoadError=null;
        }finally{
            FormatCatalog.Dynamic=priorFormats;FormatCatalog.Encoders=priorEncoders;FormatCatalog.Loaded=priorLoaded;FormatCatalog.LoadError=priorError;
            Invoke(f,"FillCodecCombos");Restore(f,baseline);SetField(f,"sessionConfigNeedsReview",false);
        }
        Console.WriteLine("PASS: dynamic muxer/encoder identities, renamed labels, missing/changed/ambiguous catalog refusal and legacy v3");
    }
    static void SourcePlanConfiguration(MainForm f,string root)
    {
        var baseline=Capture(f);
        string source=Path.Combine(root,"AutoPilot source & 中文.mkv"),other=Path.Combine(root,"AutoPilot other.mkv");
        File.WriteAllText(source,"source fixture");File.WriteAllText(other,"other fixture");
        var info=new FileInfo(source);
        var j=new Job{Path=source,Probed=true,Kind=MediaKind.Video,HasVideo=true,PixFmt="yuv420p",FieldOrder="progressive",ColorPrimaries="bt709",ColorSpace="bt709",ColorTransfer="bt709",ColorRange="tv",Width=320,Height=240};
        var report=new AutoPilotReport{File=source,Complete=true,SourceSize=info.Length,SourceWrite=info.LastWriteTimeUtc};
        var repair=new RestoreSettings{Enabled=true,Source="custom",Strength=2,Denoise=true,Deband=true,AutoDeint=false};
        var settings=new ConvSettings{Format=Formats.All.First(x=>x.Ext=="mkv"&&x.Kind==MediaKind.Video),VCodec="h264"};
        string error;
        var plan=AutoPilotProduction.Create(j,report,repair,settings,out error);
        Check(plan!=null,"Fixture plan failed: "+error);
        j.AutoPilotRepair=plan;
        var view=(ListView)Field(f,"list");
        view.Items.Clear();
        view.Items.Add(new ListViewItem("source"){Tag=j});
        view.Items.Add(new ListViewItem("other"){Tag=new Job{Path=other,Kind=MediaKind.Video}});
        var snapshot=(SessionRecovery.Snapshot)Invoke(f,"CurrentSessionSnapshot");
        Check(snapshot.JobPlans.Count==1&&snapshot.JobPlans.ContainsKey(source)&&snapshot.Settings["unsupported"]=="","Source plan snapshot missing.");
        string file=Path.Combine(root,"AutoPilot project.forgeproj");
        SessionRecovery.SaveProject(file,snapshot,false);
        var loaded=SessionRecovery.OpenProject(file);
        Check(loaded.JobPlans.Count==1&&loaded.JobPlans[source]==plan.SerializeRecovery(),"Project lost plan identity");
        using(var recovery=new SessionRecovery(root)){
            recovery.Save(snapshot);
            Check(recovery.Load().JobPlans[source]==plan.SerializeRecovery(),"Autosave lost plan identity");
            var invalid=new SessionRecovery.Snapshot{Files=new[]{other},Settings=baseline,JobPlans=snapshot.JobPlans};
            Reject(()=>recovery.Save(invalid));
            Check(recovery.Load().JobPlans.Count==1,"Rejected snapshot replaced plan");
            recovery.Discard();
        }
        Invoke(f,"ApplyProjectSnapshot",loaded);
        var jobs=view.Items.Cast<ListViewItem>().Select(x=>(Job)x.Tag).ToArray();
        Check(jobs.Length==2&&jobs[0].AutoPilotRepair!=null&&jobs[1].AutoPilotRepair==null,"Repair not bound to exactly one source.");
        Check((bool)Field(f,"sessionRawNeedsReview"),"Restored repair execution approval missing.");
        // Re-probed metadata must pass the existing production admission path.
        jobs[0].Probed=true;jobs[0].Kind=MediaKind.Video;jobs[0].HasVideo=true;jobs[0].PixFmt="yuv420p";jobs[0].FieldOrder="progressive";jobs[0].ColorPrimaries="bt709";
        var applied=AutoPilotProduction.ForJob(jobs[0],settings,out error);
        Check(applied!=null&&applied.Restore.Denoise&&applied.Restore.Deband&&applied.Restore.Strength==2,"Restored plan production validation failed: "+error);
        var ordinary=AutoPilotProduction.ForJob(jobs[1],settings,out error);
        Check(ordinary!=null&&ordinary.Restore==null,"Source override leaked to other file.");
        jobs[0].FieldOrder="tt";
        Check(AutoPilotProduction.ForJob(jobs[0],settings,out error)==null,"Changed field order admitted.");
        jobs[0].FieldOrder="progressive";
        Reject(()=>AutoPilotPlan.ParseRecovery(other,loaded.JobPlans[source]));
        File.AppendAllText(source,"changed");
        Reject(()=>AutoPilotPlan.ParseRecovery(source,loaded.JobPlans[source]));
        Reject(()=>Invoke(f,"ApplyProjectSnapshot",loaded));
        Check(Queue(f).SequenceEqual(new[]{source,other}),"Rejected changed plan replaced queue.");
        Check(AutoPilotProduction.ForJob(jobs[0],settings,out error)==null,"Changed source admitted.");
        var stale=(SessionRecovery.Snapshot)Invoke(f,"CurrentSessionSnapshot");
        Check(stale.JobPlans[source]==loaded.JobPlans[source],"Stale source plan was silently restamped.");
        view.Items.Clear();Restore(f,baseline);
        File.Delete(file);
        Console.WriteLine("PASS: source-bound AutoPilot project/autosave persistence, original fingerprint, queue isolation, review and fail-closed production revalidation");
    }
    static void SourceTrimConfiguration(MainForm f,string root)
    {
        var baseline=Capture(f);
        string source=Path.Combine(root,"Timeline & 中文.mkv"),other=Path.Combine(root,"Timeline other.mkv");
        File.WriteAllText(source,"source fixture");File.WriteAllText(other,"other fixture");
        var j=new Job{Path=source,Probed=true,Kind=MediaKind.Video,HasVideo=true,Duration=10,FpsNum=25,FpsDen=1};
        var k=new Job{Path=other,Probed=true,Kind=MediaKind.Video,HasVideo=true,Duration=10};
        j.TimelineTrim=SourceTrim.Create(j,1.24,3.6);
        var shared=new ConvSettings{Format=Formats.All.First(x=>x.Ext=="mkv"&&x.Kind==MediaKind.Video),VCodec="h264",TrimStart=0.5,TrimEnd=8};
        string error;
        var effective=SourceTrim.ForJob(j,shared,out error);
        Check(effective!=null&&effective.TrimStart==1.24&&effective.TrimEnd==3.6,"Trim override failed: "+error);
        var unaffected=SourceTrim.ForJob(k,shared,out error);
        Check(unaffected.TrimStart==0.5&&unaffected.TrimEnd==8&&shared.TrimStart==0.5,"Trim leaked across files.");
        j.TimelineTrim=SourceTrim.Create(j,-1,3.6);
        effective=SourceTrim.ForJob(j,shared,out error);
        Check(effective!=null&&effective.TrimStart==0.5&&effective.TrimEnd==3.6,"Unset boundary did not inherit global.");
        shared.TrimStart=4;
        Check(SourceTrim.ForJob(j,shared,out error)==null,"Conflicting global trim admitted.");
        shared.TrimStart=0.5;
        j.TimelineTrim=SourceTrim.Create(j,1.24,3.6);
        Reject(()=>SourceTrim.Create(j,3,2));Reject(()=>SourceTrim.Create(j,0,11));Reject(()=>SourceTrim.Create(j,Double.NaN,3));
        shared.SmartResume=true;Check(SourceTrim.ForJob(j,shared,out error)==null,"Resume trim admitted.");shared.SmartResume=false;
        shared.VCodec="copy";Check(SourceTrim.ForJob(j,shared,out error)==null,"Stream copy trim admitted.");shared.VCodec="h264";
        var view=(ListView)Field(f,"list");
        view.Items.Clear();f.AddFromCommandLine(new[]{source,other});
        ((Job)view.Items[0].Tag).TimelineTrim=j.TimelineTrim;
        var snapshot=(SessionRecovery.Snapshot)Invoke(f,"CurrentSessionSnapshot");
        Check(snapshot.JobTrims.Count==1&&snapshot.JobTrims[source]==j.TimelineTrim.Serialize(),"Timeline snapshot missing.");
        string project=Path.Combine(root,"Timeline project.forgeproj");
        SessionRecovery.SaveProject(project,snapshot,false);
        var loaded=SessionRecovery.OpenProject(project);
        Check(loaded.JobTrims[source]==snapshot.JobTrims[source],"Timeline persistence mismatch.");
        Invoke(f,"ApplyProjectSnapshot",loaded);
        Check(((Job)view.Items[0].Tag).TimelineTrim.In==1.24&&((Job)view.Items[1].Tag).TimelineTrim==null,"Timeline restore isolation.");
        using(var recovery=new SessionRecovery(root)){
            recovery.Save(snapshot);Check(recovery.Load().JobTrims[source]==snapshot.JobTrims[source],"Autosave timeline lost.");
            Reject(()=>recovery.Save(new SessionRecovery.Snapshot{Files=new[]{other},Settings=baseline,JobTrims=snapshot.JobTrims}));
            recovery.Discard();
        }
        File.AppendAllText(source,"changed");
        Check(SourceTrim.ForJob(j,shared,out error)==null,"Changed source admitted.");
        Reject(()=>Invoke(f,"ApplyProjectSnapshot",loaded));
        Check(Queue(f).SequenceEqual(new[]{source,other}),"Failed restore changed queue.");
        view.Items.Clear();Restore(f,baseline);File.Delete(project);
        Console.WriteLine("PASS: per-source In/Out override and inheritance, duration and conflict gates, project/autosave isolation and changed-source refusal");
    }
    static void TrimMedia(string root,string ffmpeg)
    {
        string old=Runner.FFmpeg,probe=Runner.FFprobe;
        try{
            Check(Runner.SetFFmpeg(ffmpeg)&&!String.IsNullOrEmpty(Runner.FFprobe),"FFmpeg fixture unavailable.");
            string source=Path.Combine(root,"trim actual & 中文.mkv"),output=Path.Combine(root,"trim output & 中文.mkv");
            string log;
            int rc=Runner.Run("-hide_banner -nostdin -y -f lavfi -i testsrc2=size=160x96:rate=25 -t 4 -an -c:v ffv1 "+Fx.Q(source),4,p=>{},l=>{},()=>false,out log);
            Check(rc==0,"Fixture generation: "+log);
            var j=new Job{Path=source};Runner.Probe(j);
            Check(j.Probed&&j.Kind==MediaKind.Video&&j.HasVideo&&j.Duration>=4,"Fixture probe");
            j.TimelineTrim=SourceTrim.Create(j,0.8,2.4);
            var settings=new ConvSettings{Format=Formats.All.First(x=>x.Kind==MediaKind.Video&&x.Ext=="mkv"&&x.VCodec=="ffv1"),VCodec="ffv1",ACodec="none"};
            string err;double expected;
            var effective=SourceTrim.ForJob(j,settings,out err);Check(effective!=null,"Media trim admission: "+err);
            string args=CommandBuilder.Build(j,effective,output,out expected,out err);
            Check(args!=null&&Math.Abs(expected-1.6)<0.00001,"Trim command: "+err);
            rc=Runner.Run(args,expected,p=>{},l=>{},()=>false,out log);
            Check(rc==0,"Trim encode: "+log);
            var result=new Job{Path=output};Runner.Probe(result);
            Check(result.Probed&&result.HasVideo&&Math.Abs(result.Duration-1.6)<0.05,"Wrong actual trimmed duration: "+result.Duration);
            Check(settings.TrimStart==-1&&settings.TrimEnd==-1,"Shared settings changed");
            Console.WriteLine("PASS: actual FFmpeg timeline encode, 4 s source to verified 1.6 s output");
        }finally{Runner.FFmpeg=old;Runner.FFprobe=probe;}
    }
    static object TimelineField(TimelineForm f,string name){return typeof(TimelineForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
    static void TimelineInvoke(TimelineForm f,string name,params object[] args){
        try{typeof(TimelineForm).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,args);}
        catch(TargetInvocationException e){throw e.InnerException;}
    }
    static void PumpUntil(Func<bool> condition,string why){
        var sw=System.Diagnostics.Stopwatch.StartNew();
        while(!condition()&&sw.ElapsedMilliseconds<20000){Application.DoEvents();System.Threading.Thread.Sleep(20);}
        Check(condition(),why);
    }
    static void TimelineFrames(string root,string ffmpeg)
    {
        Check(TimelinePreview.Timecode("00:00:59;29",30000,1001,1)=="00:01:00;02","29.97 DF minute transition");
        Check(TimelinePreview.Timecode("00:09:59;29",30000,1001,1)=="00:10:00;00","29.97 DF tenth minute");
        Check(TimelinePreview.Timecode("00:00:59;59",60000,1001,1)=="00:01:00;04","59.94 DF transition");
        Check(TimelinePreview.Timecode("23:59:59:24",25,1,1)=="00:00:00:00","24h wrap");
        Check(TimelinePreview.Timecode("00:01:00;00",30000,1001,0)==null&&TimelinePreview.Timecode("00:00:00;00",25,1,0)==null,"Invalid DF tag admitted");
        string old=Runner.FFmpeg,probe=Runner.FFprobe;
        try{
            Check(Runner.SetFFmpeg(ffmpeg),"FFmpeg fixture missing");
            string source=Path.Combine(root,"timeline preview & 中文.mkv");
            string log;
            int rc=Runner.Run("-hide_banner -nostdin -y -f lavfi -i testsrc2=size=160x96:rate=25 -t 4 -an -c:v ffv1 -metadata timecode=01:02:03:04 "+Fx.Q(source),4,p=>{},l=>{},()=>false,out log);
            Check(rc==0,"Timeline fixture generation: "+log);
            var j=new Job{Path=source};Runner.Probe(j);
            Check(j.Probed&&j.HasVideo&&Math.Abs(TimelinePreview.Position(j,0.83)-0.84)<1e-6&&Math.Abs(TimelinePreview.Position(j,j.Duration)-3.96)<1e-6,"Nominal frame seek/clamp");
            Check(TimelinePreview.ReadTimecode(j,()=>false)=="01:02:03:04","Actual source timecode tag");
            var settings=new ConvSettings{Format=Formats.All.First(x=>x.Kind==MediaKind.Video&&x.Ext=="mkv"&&x.VCodec=="ffv1"),VCodec="ffv1",ACodec="none"};
            settings.Filters.Add(new FilterEntry{Kind='V',Enabled=true,Expr="hflip"});
            using(var before=TimelinePreview.SourceFrame(j,0.8,()=>false))
            using(var after=TimelinePreview.ProcessedFrame(j,settings,0.8,()=>false)){
                Check(before.Width==160&&after.Width==160&&before.Height==96&&after.Height==96,"Frame test size");
                long sum=0,unflipped=0;int samples=0;
                for(int y=8;y<88;y+=4)for(int x=8;x<152;x+=4){
                    var a=after.GetPixel(x,y);var b=before.GetPixel(159-x,y);var c=before.GetPixel(x,y);
                    sum+=Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B);
                    unflipped+=Math.Abs(a.R-c.R)+Math.Abs(a.G-c.G)+Math.Abs(a.B-c.B);samples++;
                }
                Check(sum/(double)(samples*3)<12&&sum<unflipped/3,"Encoded sample did not match flipped source.");
            }
            var bad=settings.Clone();bad.CustomArgs="-f null";
            Reject(()=>{using(var b=TimelinePreview.ProcessedFrame(j,bad,0.8,()=>false)){}});
            bad=settings.Clone();bad.Filters=new List<FilterEntry>{new FilterEntry{Kind='V',Enabled=true,Expr="movie=anything"}};
            Reject(()=>{using(var b=TimelinePreview.ProcessedFrame(j,bad,0.8,()=>false)){}});
            try{using(var b=TimelinePreview.SourceFrame(j,0.8,()=>true)){}throw new Exception("Cancelled frame decoded");}catch(OperationCanceledException){}
            using(var form=new TimelineForm(j,settings)){
                form.Show();
                var view=(FilmStripView)TimelineField(form,"view");
                PumpUntil(()=>view.CurrentBefore!=null,"Timeline source frame UI");
                TimelineInvoke(form,"Seek",0.8);TimelineInvoke(form,"SetIn");
                TimelineInvoke(form,"Seek",2.36);TimelineInvoke(form,"SetOut");
                PumpUntil(()=>view.CurrentBefore!=null,"Timeline seek UI");
                TimelineInvoke(form,"RequestTest");
                PumpUntil(()=>view.CurrentAfter!=null,"Timeline processed frame UI");
                TimelineInvoke(form,"Apply");
                Check(form.Result!=null&&Math.Abs(form.Result.In-0.8)<1e-6&&Math.Abs(form.Result.Out-2.4)<1e-6&&j.TimelineTrim==null,"Timeline staged interval/Apply contract");
            }
            Console.WriteLine("PASS: actual timeline source and processed frames, hflip pixel comparison, source TC, DF transitions, cancellation, staged UI In/Out");
        }finally{Runner.FFmpeg=old;Runner.FFprobe=probe;}
    }
    static void CacheConfiguration(string root)
    {
        string dir=Path.Combine(root,"managed cache & 中文"),outside=Path.Combine(root,"protected source.mkv");
        File.WriteAllText(outside,"user source");
        var policy=CachePolicy.Read(new Dictionary<string,string>{{"cache_auto","0"},{"cache_days","9999"},{"cache_mb","-1"}});
        Check(!policy.Automatic&&policy.Days==7&&policy.MiB==20000,"Invalid cache policy fallback.");
        var dict=new Dictionary<string,string>();
        policy.Days=14;policy.MiB=1000;policy.Write(dict);
        Check(CachePolicy.Read(dict).Days==14&&!CachePolicy.Read(dict).Automatic,"Policy roundtrip");
        using(var active=new CacheStore(dir)){
            string activeFile=Path.Combine(active.DirectoryFor("timeline"),"live.bin");File.WriteAllText(activeFile,"live");
            string oldKey,oldFolder,oldFile,lockedKey,lockedFolder,lockedFile,newKey,newFolder;
            using(var old=new CacheStore(dir)){
                oldFolder=old.SessionDirectory;oldKey=Path.GetFileName(oldFolder);oldFile=Path.Combine(old.DirectoryFor("timeline"),"old.bin");File.WriteAllText(oldFile,"abandoned");
            }
            using(var locked=new CacheStore(dir)){
                lockedFolder=locked.SessionDirectory;lockedKey=Path.GetFileName(lockedFolder);lockedFile=Path.Combine(locked.DirectoryFor("bench"),"locked.bin");File.WriteAllText(lockedFile,"locked");
            }
            using(var recent=new CacheStore(dir)){
                newFolder=recent.SessionDirectory;newKey=Path.GetFileName(newFolder);File.WriteAllText(Path.Combine(recent.DirectoryFor("timeline"),"new.bin"),"recent");
            }
            var stale=DateTime.UtcNow.AddDays(-30);
            foreach(string f in Directory.GetFiles(oldFolder,"*",SearchOption.AllDirectories))File.SetLastWriteTimeUtc(f,stale);
            foreach(string d in Directory.GetDirectories(oldFolder,"*",SearchOption.AllDirectories))Directory.SetLastWriteTimeUtc(d,stale);
            Directory.SetLastWriteTimeUtc(oldFolder,stale);
            string unknown=Path.Combine(dir,"unrelated");Directory.CreateDirectory(unknown);File.WriteAllText(Path.Combine(unknown,"data"),"not managed");
            string forged=Path.Combine(dir,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(forged);File.WriteAllText(Path.Combine(forged,"data"),"not owned");
            var inventory=CacheStore.Inventory(dir);
            Check(inventory.Count==5&&inventory.Single(e=>e.Key==Path.GetFileName(active.SessionDirectory)).Active&&inventory.Single(e=>e.Key==oldKey).Files==1&&!inventory.Single(e=>e.Path==forged).Safe,"Lease/owner inventory mismatch");
            var result=CacheStore.Clean(dir,null,7,20000,false,true);
            Check(result.Removed==1&&!Directory.Exists(oldFolder)&&File.Exists(activeFile)&&Directory.Exists(newFolder),"Age cleanup incorrect.");
            using(var hold=new FileStream(lockedFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                result=CacheStore.Clean(dir,new[]{lockedKey},7,20000,true,false);
                Check(result.Removed==0&&result.Skipped==1&&File.Exists(lockedFile)&&File.Exists(Path.Combine(lockedFolder,".owner")),"Locked cache deleted or damaged.");
            }
            result=CacheStore.Clean(dir,new[]{lockedKey,newKey,Path.GetFileName(active.SessionDirectory)},7,20000,true,false);
            Check(result.Removed==2&&File.Exists(activeFile)&&!Directory.Exists(newFolder)&&!Directory.Exists(lockedFolder),"Selected cleanup/active lease isolation");
            Check(File.ReadAllText(outside)=="user source"&&Directory.Exists(unknown)&&Directory.Exists(forged),"Cleanup escaped managed ownership.");
            // A junction into user storage must be refused before touching contents.
            string linkFolder,linkKey;
            using(var linked=new CacheStore(dir)){linkFolder=linked.SessionDirectory;linkKey=Path.GetFileName(linkFolder);}
            string target=Path.Combine(root,"protected folder");Directory.CreateDirectory(target);File.WriteAllText(Path.Combine(target,"keep.txt"),"keep");
            string link=Path.Combine(linkFolder,"junction");
            using(var p=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe","/d /c mklink /J \""+link+"\" \""+target+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})){
                p.WaitForExit();Check(p.ExitCode==0,"Junction fixture unavailable: "+p.StandardError.ReadToEnd());
            }
            result=CacheStore.Clean(dir,new[]{linkKey},7,20000,true,false);
            Check(result.Removed==0&&result.Skipped==1&&File.ReadAllText(Path.Combine(target,"keep.txt"))=="keep","Reparse-point cleanup escaped root");
            Directory.Delete(link,false);
            // Capacity test uses logical length, not a large in-memory fixture.
            string hugeFolder,hugeKey;
            using(var huge=new CacheStore(dir)){
                hugeFolder=huge.SessionDirectory;hugeKey=Path.GetFileName(hugeFolder);
                using(var fs=File.Create(Path.Combine(huge.DirectoryFor("bench"),"large.bin")))fs.SetLength(510L*1048576);
            }
            result=CacheStore.Clean(dir,new[]{hugeKey},365,500,false,true);
            Check(result.Removed==0&&Directory.Exists(hugeFolder),"Automatic grace not respected");
            result=CacheStore.Clean(dir,new[]{hugeKey},365,500,false,false);
            Check(result.Removed==1&&!Directory.Exists(hugeFolder)&&result.Freed>=510L*1048576,"Capacity cleanup not applied");
            using(var form=new CacheForm(dir,policy,p=>{})){
                form.Show();
                var table=(ListView)typeof(CacheForm).GetField("table",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
                PumpUntil(()=>table.Items.Count>=3,"Cache inventory UI");
                form.Close();
            }
            Check(File.Exists(activeFile),"UI inventory removed live cache");
            var liveEntry=CacheStore.Inventory(dir).Single(e=>e.Key==Path.GetFileName(active.SessionDirectory));
            Check(liveEntry.Categories.Count==1&&liveEntry.Categories["timeline"]==new FileInfo(activeFile).Length,"Managed category size mismatch");
            var roots=new[]{new KeyValuePair<string,string>("user resource",target),new KeyValuePair<string,string>("duplicate",target),new KeyValuePair<string,string>("nested",Path.Combine(target,"nested")),new KeyValuePair<string,string>("missing",Path.Combine(root,"missing resource"))};
            var resources=CacheStore.ProtectedInventory(roots);
            Check(resources.Count==4&&resources[0].Complete&&resources[0].Files==1&&resources[0].Bytes==4&&!resources[1].Complete&&!resources[2].Complete&&resources[3].Complete&&resources[3].Files==0,"Protected resource accounting/deduplication");
            using(var form=new CacheUsageForm(dir,roots)){
                form.Show();
                var table=(ListView)typeof(CacheUsageForm).GetField("table",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
                PumpUntil(()=>table.Items.Count>=5,"Cache category inventory UI");
                Check(table.Items.Cast<ListViewItem>().Any(x=>x.Text=="timeline")&&table.Items.Cast<ListViewItem>().Any(x=>x.Text=="user resource"&&x.SubItems[2].Text=="Protected"),"Category/protected resource missing from UI");
                form.Close();
            }
            Check(File.ReadAllText(Path.Combine(target,"keep.txt"))=="keep","Protected inventory modified a resource");

        }
        Console.WriteLine("PASS: leased cache ownership, age/budget/grace policies, locked-file and junction refusal, protected files and STA inventory");
    }
    static void PresetConfiguration(MainForm f,string root){
        var baseline=Capture(f);var queue=Queue(f);
        string lib=Path.Combine(root,"preset library & 中文");
        var p=(LocalPreset)Invoke(f,"CaptureLocalPreset","My preset 中文","Local","Test");
        Check(p.Settings.Count>10&&!p.Settings.ContainsKey("output_dir")&&!p.Settings.ContainsKey("custom_args")&&!p.Settings.ContainsKey("trim_start")&&!p.Settings.ContainsKey("filter_rows"),"Preset leaked source or raw fields.");
        var installed=LocalPresets.Install(lib,p);
        var errors=new List<string>();var items=LocalPresets.Load(lib,errors);
        Check(items.Count==1&&errors.Count==0&&LocalPresets.Serialize(items[0])==LocalPresets.Serialize(p),"Preset disk roundtrip");
        string export=Path.Combine(root,"export & %.forgepreset");
        LocalPresets.Export(export,p);Check(LocalPresets.Serialize(LocalPresets.Read(export))==LocalPresets.Serialize(p),"Preset export/import");
        Reject(()=>LocalPresets.Delete(lib,LocalPresets.Read(export)));
        var bytes=File.ReadAllBytes(export);
        try{LocalPresets.Export(export,p);throw new Exception("Preset export overwrote existing file");}catch(IOException){}
        Check(bytes.SequenceEqual(File.ReadAllBytes(export)),"Export changed existing preset");
        var bad=LocalPresets.Parse(LocalPresets.Serialize(p));bad.Settings["output_dir"]="C:\\other";
        Reject(()=>LocalPresets.Serialize(bad));Reject(()=>Invoke(f,"ApplyLocalPreset",bad));Equal(baseline,Capture(f));
        bad=LocalPresets.Parse(LocalPresets.Serialize(p));bad.Settings["video_codec"]="unknown-codec";
        Reject(()=>Invoke(f,"ApplyLocalPreset",bad));Equal(baseline,Capture(f));
        var built=LocalPresets.BuiltIns();
        Check(built.Count==5,"Unexpected built-in list");
        foreach(var b in built){
            Invoke(f,"ApplyLocalPreset",b);
            var actual=Capture(f);
            Check(b.Settings.All(kv=>actual[kv.Key]==kv.Value),"Built-in preset differs: "+b.Name);
            Check(actual["output_dir"]==baseline["output_dir"]&&actual["trim_start"]==baseline["trim_start"]&&actual["custom_args"]==baseline["custom_args"],"Preset changed source-specific fields");
            Check(Queue(f).SequenceEqual(queue)&&!(bool)Field(f,"running"),"Preset changed queue or started conversion");
            Restore(f,baseline);
        }
        ((ComboBox)Field(f,"cbQuality")).SelectedIndex=3;
        Invoke(f,"ApplyLocalPreset",installed);Equal(baseline,Capture(f));
        string invalid=Path.Combine(lib,"invalid.forgepreset");File.WriteAllText(invalid,"not a preset");
        errors.Clear();Check(LocalPresets.Load(lib,errors).Count==1&&errors.Count==1,"Invalid file not reported");
        using(var dialog=new LocalPresetForm(lib,(n,g,d)=>p,x=>{})){
            dialog.Show();Application.DoEvents();
            var table=(ListView)typeof(LocalPresetForm).GetField("table",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(dialog);
            Check(table.Items.Count==6,"Preset center rows missing");
            dialog.Close();
        }
        LocalPresets.Delete(lib,installed);Check(!File.Exists(installed.Path)&&File.Exists(export)&&File.Exists(invalid),"Preset deletion escaped library");
        Restore(f,baseline);Console.WriteLine("PASS: local presets, five built-ins, save/import/export/delete, no queue or output mutation, strict rejection, STA preset center");
    }
    static void PluginConfiguration(string root,string ffmpeg){
        string lib=Path.Combine(root,"plugins & 中文"),import=Path.Combine(root,"plugin source");
        Directory.CreateDirectory(import);
        string manifest=Path.Combine(import,"plugin.ini");
        File.WriteAllText(manifest,"name=Flip\ntype=filter\nchain=hflip\n");
        var flip=LocalPlugins.Install(lib,manifest);
        var example=LocalPlugins.CreateExample(lib);
        Check(!flip.Enabled&&!example.Enabled&&LocalPlugins.Chain(example,LocalPlugins.Defaults(example)).Contains("noise=alls=10"),"Plugin defaults/disabled policy");
        var errors=new List<string>();Check(!LocalPlugins.Tools(lib,errors).Any()&&errors.Count==0,"Disabled plugin exposed");
        LocalPlugins.Enable(lib,flip,true);LocalPlugins.Enable(lib,example,true);
        Check(LocalPlugins.Tools(lib,errors).Count()==2,"Enabled filter tools missing");
        Reject(()=>LocalPlugins.Parse("name=Unsafe\nchain=movie=foo\n"));
        Reject(()=>LocalPlugins.Parse("name=Unsafe\nchain=hflip;movie=x\n"));
        Reject(()=>LocalPlugins.Parse("name=Unsafe\ntype=tool\nexe=cmd.exe\n"));
        Reject(()=>LocalPlugins.Parse("name=Unsafe\nparam=x|X|number|0|50|1\nchain=eq=brightness={x}\n"));
        Reject(()=>LocalPlugins.Parse("name=Unsafe\nparam=x|X|text|hflip\nchain={x}\n"));
        var invalid=LocalPlugins.Defaults(example);invalid.V["warmth"]=double.NaN;Reject(()=>LocalPlugins.Chain(example,invalid));
        string pd=Path.Combine(root,"preset plugin source");Directory.CreateDirectory(pd);
        File.WriteAllText(Path.Combine(pd,"plugin.ini"),"name=Preset plugin\ntype=preset\n");
        LocalPresets.Export(Path.Combine(pd,"preset.forgepreset"),LocalPresets.BuiltIns()[0]);
        var pp=LocalPlugins.Install(lib,Path.Combine(pd,"plugin.ini"));
        Check(!LocalPlugins.PresetEntries(lib,errors).Any(),"Disabled preset exposed");
        LocalPlugins.Enable(lib,pp,true);
        Check(LocalPlugins.PresetEntries(lib,errors).Count()==1,"Preset plugin missing");
        using(var form=new LocalPluginForm(lib)){
            form.Show();Application.DoEvents();
            var t=(ListView)typeof(LocalPluginForm).GetField("table",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            Check(t.Items.Count==3,"Plugin manager rows");
            form.Close();
        }
        string old=Runner.FFmpeg,oldProbe=Runner.FFprobe;
        try{
            Check(Runner.SetFFmpeg(ffmpeg),"FFmpeg unavailable");
            string input=Path.Combine(root,"plugin test & 中文.mkv"),log;
            int rc=Runner.Run("-hide_banner -nostdin -y -f lavfi -i testsrc2=size=160x96:rate=25 -f lavfi -i sine=frequency=1000:sample_rate=48000 -t 2 -vf setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 -c:v ffv1 -pix_fmt yuv420p -color_range tv -color_primaries bt709 -color_trc bt709 -colorspace bt709 -field_order progressive -c:a pcm_s16le "+Fx.Q(input),2,p=>{},l=>{},()=>false,out log);
            Check(rc==0,"Plugin fixture: "+log);
            var srcBytes=File.ReadAllBytes(input);
            var output=LocalPlugins.Export(flip,LocalPlugins.Defaults(flip),input);
            var src=Fx.Info(input);var dst=Fx.Info(output);
            using(var a=TimelinePreview.SourceFrame(src,0.8,()=>false))
            using(var b=TimelinePreview.SourceFrame(dst,0.8,()=>false)){
                double diff=0;int n=0;
                for(int y=8;y<88;y+=4)for(int x=8;x<152;x+=4){
                    var q=a.GetPixel(159-x,y);var z=b.GetPixel(x,y);diff+=Math.Abs(q.R-z.R)+Math.Abs(q.G-z.G)+Math.Abs(q.B-z.B);n+=3;
                }
                Check(diff/n<12,"Plugin output did not match flipped picture.");
            }
            string audio1=Fx.Capture("-loglevel error -i "+Fx.Q(input)+" -map 0:a:0 -c copy -f hash -hash sha256 -");
            string audio2=Fx.Capture("-loglevel error -i "+Fx.Q(output)+" -map 0:a:0 -c copy -f hash -hash sha256 -");
            Check(audio1.Trim().StartsWith("SHA256=")&&audio1.Trim()==audio2.Trim(),"Plugin audio payload differs: "+audio1.Trim()+" / "+audio2.Trim());
            string vintage=LocalPlugins.Export(example,LocalPlugins.Defaults(example),input);
            Check(File.Exists(vintage)&&Fx.Info(vintage).VideoCodec=="ffv1","Vintage plugin output missing.");
            LocalPlugins.Enable(lib,flip,false);
            Reject(()=>LocalPlugins.Export(flip,LocalPlugins.Defaults(flip),input));
            var cancel=LocalPlugins.Defaults(example);cancel.Cancel=()=>true;
            try{LocalPlugins.Export(example,cancel,input);throw new Exception("Plugin cancellation ignored");}catch(OperationCanceledException){}
            Check(srcBytes.SequenceEqual(File.ReadAllBytes(input))&&!Directory.GetFiles(root,".forge-plugin-*").Any(),"Plugin source or staging changed.");
        }finally{Runner.FFmpeg=old;Runner.FFprobe=oldProbe;}
        Console.WriteLine("PASS: local filter/preset plugin lifecycle, strict grammar, disabled/stale refusal, STA manager, actual flipped pixels, vintage FFV1 and copied audio");
    }
    static void WritePluginZip(string path,params string[] pairs){
        using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
        using(var z=new System.IO.Compression.ZipArchive(f,System.IO.Compression.ZipArchiveMode.Create)){
            for(int i=0;i<pairs.Length;i+=2)using(var w=new StreamWriter(z.CreateEntry(pairs[i]).Open(),new System.Text.UTF8Encoding(false)))w.Write(pairs[i+1]);
        }
    }
    static void PluginZipConfiguration(MainForm f,string root){
        string lib=Path.Combine(root,"zip plugins & 中文"),zip=Path.Combine(root,"valid plugin.zip");
        string ini="name=ZIP flip\ncategory=Looks\ntype=filter\nchain=hflip\n";
        WritePluginZip(zip,"folder/","", "folder/plugin.ini",ini);
        var p=LocalPlugins.InstallZip(lib,zip);
        Check(!p.Enabled&&p.Name=="ZIP flip"&&File.Exists(Path.Combine(p.Directory,"plugin.ini")),"ZIP install or disabled policy");
        string legacy="name = Legacy MP4\ngroup = Imported\n[settings]\nformat = MP4 — H.264 + AAC (universal)\nvcodec = h264\nquality = 2\npreset = 2\nakbps = 192\n";
        string presetFile=Path.Combine(root,"legacy preset.txt");File.WriteAllText(presetFile,legacy);
        var preset=LocalPresets.Import(presetFile);
        Check(preset.Settings["video_codec"]=="h264"&&preset.Settings["quality"]=="Balanced"&&preset.Settings["preset"]=="Fast","Upstream mapping");
        var before=Capture(f);var queue=Queue(f);
        Invoke(f,"ApplyLocalPreset",preset);Check(preset.Settings.All(kv=>Capture(f)[kv.Key]==kv.Value),"Legacy preset apply");
        Restore(f,before);
        var loud=LocalPresets.ParseLegacy("name=Podcast\n[settings]\nnormalize=1\nloud_target=0\nakbps=128\n");
        Check(loud.Settings["normalize"]=="0"&&loud.Settings["measured_loudness"]=="0","Measured loudness mapping");
        Reject(()=>LocalPresets.ParseLegacy(legacy+"outdir=C:\\unsafe\n"));
        Reject(()=>LocalPresets.ParseLegacy(legacy+"quality=1\n"));
        Check(LocalPresets.ParseLegacy(legacy.Replace("vcodec = h264","vcodec = h265bd10")).Settings["video_codec"]=="h265bd10","New supported mastering codec mapping");
        Reject(()=>LocalPresets.ParseLegacy(legacy.Replace("vcodec = h264","vcodec = missing-encoder")));
        string pzip=Path.Combine(root,"preset plugin.zip");
        WritePluginZip(pzip,"plugin.ini","name=Plugin preset\ntype=preset\ncategory=Local\n[settings]\nquality=2\n");
        var pp=LocalPlugins.InstallZip(lib,pzip);Check(!pp.Enabled&&pp.Preset.Settings["quality"]=="Balanced","Inline upstream preset plugin");
        LocalPlugins.Enable(lib,pp,true);
        Check(LocalPlugins.PresetEntries(lib,new List<string>()).Single().Name=="Plugin preset","Preset plugin integration");
        string bad=Path.Combine(root,"bad path.zip"),dup=Path.Combine(root,"bad dup.zip"),exe=Path.Combine(root,"bad exe.zip"),large=Path.Combine(root,"bad size.zip");
        WritePluginZip(bad,"../plugin.ini",ini);
        WritePluginZip(dup,"plugin.ini",ini,"PLUGIN.INI",ini);
        WritePluginZip(exe,"plugin.ini",ini,"run.exe","x");
        WritePluginZip(large,"plugin.ini",new string('x',65537));
        foreach(string archive in new[]{bad,dup,exe,large})Reject(()=>LocalPlugins.InstallZip(lib,archive));
        Check(Directory.GetDirectories(lib).Length==2&&!File.Exists(Path.Combine(root,"plugin.ini")),"Rejected archive left files");
        LocalPlugins.Enable(lib,p,true);
        var add=LocalPlugins.Tools(lib,new List<string>(),true).Single(t=>t.Input=="none");
        var ctx=LocalPlugins.Defaults(p);ctx.Host=(IToolHost)f;
        add.RunAll(ctx);
        var filters=(List<FilterEntry>)Field(f,"filters");
        Check(filters.Last().Expr=="hflip"&&filters.Last().Enabled&&(bool)Field(f,"sessionRawNeedsReview"),"Main filter transfer failed");
        Check(Queue(f).SequenceEqual(queue)&&!(bool)Field(f,"running"),"Plugin altered queue or started encode");
        LocalPlugins.Enable(lib,p,false);Reject(()=>add.RunAll(ctx));
        Reject(()=>((IToolHost)f).AddVideoFilter("movie=foo"));
        Restore(f,before);
        Console.WriteLine("PASS: ZIP and legacy INI preset plugins, archive path/duplicate/executable/size rejection, explicit main filter transfer and stale refusal");
    }
    [STAThread]public static void Main(string[] a){
        string root=Path.Combine(a[0],"session");Directory.CreateDirectory(root);
        string source=Path.Combine(root,"中文 & (test) %.mkv");File.WriteAllText(source,"source");
        string state=Path.Combine(root,"autosave.forgeproj");
        using(var x=new SessionRecovery(root)){
            Check(x.Load()==null,"Fresh session has stale state");
            var s=new SessionRecovery.Snapshot{Files=new[]{source},Settings=new Dictionary<string,string>{{"example","one\n二"}}};
            x.Save(s);Check(x.Load().Files.Single()==source&&x.Load().Settings["example"]=="one\n二","Roundtrip");
            try{using(var y=new SessionRecovery(root)){}throw new Exception("Concurrent writer admitted");}catch(IOException){}
            byte[] before=File.ReadAllBytes(state);
            Reject(()=>x.Save(new SessionRecovery.Snapshot{Files=new[]{source,source},Settings=s.Settings}));
            Check(before.SequenceEqual(File.ReadAllBytes(state)),"Rejected write changed previous snapshot");
            s.Settings["example"]="changed";x.Save(s);Check(x.Load().Settings["example"]=="changed","Atomic replacement");
            Check(!Directory.GetFiles(root,"*.tmp").Any(),"Temporary file leaked");
            // Disposing without discard models a process that dies without clean shutdown.
        }
        using(var x=new SessionRecovery(root)){
            Check(x.Load().Files.Single()==source,"Crash snapshot missing");
            x.Discard();Check(x.Load()==null&&File.Exists(source),"Clean discard touched source");
            File.WriteAllText(state,"{broken");
            Reject(()=>x.Load());Check(File.ReadAllText(state)=="{broken","Corrupt snapshot overwritten");
            x.Discard();
            Reject(()=>x.Save(new SessionRecovery.Snapshot{Files=new[]{"relative.mkv"},Settings=new Dictionary<string,string>()}));
        }
        using(var form=new MainForm()){Configuration(form,root);StudioConfiguration(form,root);AdvancedConfiguration(form,root);ProjectConfiguration(form,root);CatalogConfiguration(form,root);SourcePlanConfiguration(form,root);SourceTrimConfiguration(form,root);PresetConfiguration(form,root);PluginZipConfiguration(form,root);form.Show();System.Windows.Forms.Application.DoEvents();form.Close();}
        if(a.Length>1){TrimMedia(root,a[1]);TimelineFrames(root,a[1]);PluginConfiguration(root,a[1]);}
        CacheConfiguration(root);
        Console.WriteLine("PASS: durable recovery, Unicode paths, atomic replacement, exclusive lease, crash persistence, corruption and safe discard, STA main form");
    }
}
