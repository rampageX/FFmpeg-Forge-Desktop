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
        var unsupported=Capture(f);Check(unsupported["unsupported"].Contains("custom"),"Raw command not gated");
        Reject(()=>Restore(f,unsupported));
        ((TextBox)Field(f,"txtCustom")).Text="";
        Restore(f,baseline);Equal(baseline,Capture(f));
        Console.WriteLine("PASS: versioned conversion settings persisted, exact controls restored, codec keys and invalid-field refusal");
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
        using(var form=new MainForm()){Configuration(form,root);form.Show();System.Windows.Forms.Application.DoEvents();form.Close();}
        Console.WriteLine("PASS: durable recovery, Unicode paths, atomic replacement, exclusive lease, crash persistence, corruption and safe discard, STA main form");
    }
}
