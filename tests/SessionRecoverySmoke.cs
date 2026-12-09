using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using FFmpegForge;
public static class SessionRecoverySmoke
{
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Reject(Action a){try{a();throw new Exception("Unexpected success");}catch(InvalidOperationException){}}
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
        using(var form=new MainForm()){form.Show();System.Windows.Forms.Application.DoEvents();form.Close();}
        Console.WriteLine("PASS: durable recovery, Unicode paths, atomic replacement, exclusive lease, crash persistence, corruption and safe discard, STA main form");
    }
}
