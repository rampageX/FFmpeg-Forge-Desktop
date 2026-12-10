using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace FFmpegForge
{
    public sealed class LiteAboutForm:Form
    {
        public LiteAboutForm()
        {
            Text="About FFmpeg Forge Lite";StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9f);ClientSize=new Size(Theme.S(600),Theme.S(340));
            var assembly=typeof(MainForm).Assembly;
            var ver=(AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(assembly,typeof(AssemblyInformationalVersionAttribute));
            var title=new Label{Dock=DockStyle.Top,Height=Theme.S(64),Text="FFmpeg Forge Lite "+(ver==null?assembly.GetName().Version.ToString():ver.InformationalVersion),Font=new Font("Segoe UI Semibold",14f),TextAlign=ContentAlignment.MiddleCenter};
            var files=new[]{"LICENSE-GPL-3.0.txt","SHADER_LICENSES.txt","LICENSE-dovi_tool.txt","THIRD-PARTY-NOTICES.txt"}.Where(x=>File.Exists(Path.Combine(AppPaths.AppDir,x))).ToArray();
            var notes=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.None,
                Text="Universal video, audio and image converter.\r\nCopyright © FFmpeg Forge contributors. GNU GPL v3. No warranty.\r\n\r\nLocal licence and third-party notice files:\r\n"+(files.Length==0?"No notice files found alongside this executable.":String.Join("\r\n",files))+"\r\n\r\nFFmpeg/ffprobe and optional engines retain their own licences. Monkey’s Audio MAC.exe uses the user's local installation and is not bundled."};
            var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=Theme.S(50),FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(Theme.S(8)),BackColor=Theme.Side};
            var close=new FlatBtn("Close"){Primary=true,Width=Theme.S(100),Height=Theme.S(32)};close.Click+=(s,e)=>Close();
            var lic=new FlatBtn("Licence files"){Width=Theme.S(132),Height=Theme.S(32)};lic.Click+=(s,e)=>Open(AppPaths.AppDir);
            var security=Path.Combine(AppPaths.AppDir,"SECURITY.md");
            var sec=new FlatBtn("Security & provenance"){Width=Theme.S(178),Height=Theme.S(32),Enabled=File.Exists(security)};sec.Click+=(s,e)=>Open(security);
            bar.Controls.Add(close);bar.Controls.Add(lic);bar.Controls.Add(sec);
            Controls.Add(notes);Controls.Add(title);Controls.Add(bar);
        }
        static void Open(string path){try{if(File.Exists(path)||Directory.Exists(path))Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}catch{}}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);}
    }
}
