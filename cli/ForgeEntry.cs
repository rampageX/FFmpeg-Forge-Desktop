using System;
using System.IO;
using System.Text;
using System.Threading;
using FFmpegForge;

internal static class ForgeEntry
{
    static int cancelled;
    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding=new UTF8Encoding(false);
        Console.CancelKeyPress+=(sender,e)=>{e.Cancel=true;Interlocked.Exchange(ref cancelled,1);};
        return ForgeCli.Execute(args,Console.Out,Console.Error,()=>Interlocked.CompareExchange(ref cancelled,0,0)!=0);
    }
}
