using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    public sealed class CachePolicy
    {
        public bool Automatic=true;
        public int Days=7,MiB=20000;
        public static CachePolicy Read(Dictionary<string,string> settings){
            var p=new CachePolicy();string v;int n;
            if(settings.TryGetValue("cache_auto",out v))p.Automatic=v=="1";
            if(settings.TryGetValue("cache_days",out v)&&Int32.TryParse(v,NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n>=1&&n<=365)p.Days=n;
            if(settings.TryGetValue("cache_mb",out v)&&Int32.TryParse(v,NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n>=500&&n<=2000000)p.MiB=n;
            return p;
        }
        public void Write(Dictionary<string,string> settings){
            if(Days<1||Days>365||MiB<500||MiB>2000000)throw new InvalidOperationException("Invalid cache policy.");
            settings["cache_auto"]=Automatic?"1":"0";settings["cache_days"]=Days.ToString(CultureInfo.InvariantCulture);settings["cache_mb"]=MiB.ToString(CultureInfo.InvariantCulture);
        }
    }
    public sealed class CacheForm : Form
    {
        readonly DarkList table;
        readonly Label status;
        readonly CheckBox automatic;
        readonly NumericUpDown days,mib;
        readonly string root;
        readonly Action<CachePolicy> save;
        readonly List<FlatBtn> buttons=new List<FlatBtn>();
        bool busy;
        public CacheForm(CachePolicy policy,Action<CachePolicy> savePolicy):this(CacheStore.Root,policy,savePolicy){}
        public CacheForm(string directory,CachePolicy policy,Action<CachePolicy> savePolicy){
            root=directory;save=savePolicy;
            Text="FFmpeg Forge Lite — Cache management";StartPosition=FormStartPosition.CenterParent;
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);ClientSize=new Size(Theme.S(1080),Theme.S(560));MinimumSize=new Size(Theme.S(850),Theme.S(420));
            var top=new FlowLayoutPanel{Dock=DockStyle.Top,Height=Theme.S(48),Padding=new Padding(Theme.S(8)),WrapContents=false,BackColor=Theme.Bg};
            Button(top,"Refresh",90,()=>Fill());
            Button(top,"Clean selected",128,()=>Clean(false));
            Button(top,"Empty selected",128,()=>Clean(true));
            Button(top,"Open folder",110,()=>OpenFolder());
            Button(top,"Resume states…",150,()=>{using(var f=new ResumeStateForm())f.ShowDialog(this);});
            Button(top,"Usage details…",145,()=>{using(var f=new CacheUsageForm(root,CacheStore.ProtectedRoots()))f.ShowDialog(this);});
            var options=new FlowLayoutPanel{Dock=DockStyle.Top,Height=Theme.S(48),Padding=new Padding(Theme.S(8)),WrapContents=false,BackColor=Theme.Bg};
            automatic=new CheckBox{Text="Automatic startup cleanup",AutoSize=true,Checked=policy.Automatic,ForeColor=Theme.Text,Margin=new Padding(0,Theme.S(8),Theme.S(8),0)};
            options.Controls.Add(automatic);options.Controls.Add(Caption("Age (days)"));
            days=Number(1,365,policy.Days,72);options.Controls.Add(days);options.Controls.Add(Caption("Budget (MiB)"));
            mib=Number(500,2000000,policy.MiB,105);mib.Increment=500;options.Controls.Add(mib);
            Button(options,"Save policy",105,()=>{try{save(Policy());status.Text="Cache policy saved.";}catch(Exception ex){status.Text=ex.Message;}});
            table=new DarkList{Dock=DockStyle.Fill,OwnerDraw=false,MultiSelect=true,ShowItemToolTips=true};
            foreach(var label in new[]{"Cache session","Size (MiB)","Files","Last change (local)","Status"})table.Columns.Add(label);
            int[] widths={270,100,75,165,360};for(int i=0;i<widths.Length;i++)table.Columns[i].Width=Theme.S(widths[i]);
            status=new Label{Dock=DockStyle.Bottom,Height=Theme.S(92),Padding=new Padding(Theme.S(8)),ForeColor=Theme.Muted,Text="Scanning…"};
            Controls.Add(table);Controls.Add(status);Controls.Add(options);Controls.Add(top);
            Shown+=(s,e)=>Fill();
            FormClosing+=(s,e)=>{if(busy){e.Cancel=true;status.Text="Cache operation running; close after it completes.";}};
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
        static Label Caption(string s){return new Label{Text=s,AutoSize=true,ForeColor=Theme.Muted,Margin=new Padding(0,Theme.S(8),Theme.S(3),0)};}
        static NumericUpDown Number(int lo,int hi,int v,int w){return new NumericUpDown{Minimum=lo,Maximum=hi,Value=v,Width=Theme.S(w),BackColor=Theme.Card,ForeColor=Theme.Text,Margin=new Padding(0,Theme.S(4),Theme.S(12),0)};}
        void Button(FlowLayoutPanel row,string t,int w,Action action){var b=new FlatBtn(t){Width=Theme.S(w),Height=Theme.S(32),Margin=new Padding(0,0,Theme.S(6),0)};b.Click+=(s,e)=>action();buttons.Add(b);row.Controls.Add(b);}
        CachePolicy Policy(){return new CachePolicy{Automatic=automatic.Checked,Days=(int)days.Value,MiB=(int)mib.Value};}
        void Work(Func<string> operation){
            if(busy)return;
            busy=true;foreach(var b in buttons)b.Enabled=false;status.Text="Working…";
            new Thread(()=>{
                string message;List<CacheStore.Entry> entries=null;
                try{message=operation();entries=CacheStore.Inventory(root);}
                catch(Exception ex){message="Cache: "+ex.Message;}
                try{BeginInvoke((Action)(()=>{
                    busy=false;foreach(var b in buttons)b.Enabled=true;
                    if(entries!=null){
                        table.BeginUpdate();try{
                            table.Items.Clear();
                            foreach(var x in entries){
                                var item=new ListViewItem(new[]{x.Key,(x.Bytes/1048576.0).ToString("0.0"),x.Files.ToString(),x.Newest==DateTime.MinValue?"—":x.Newest.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),x.Status}){Tag=x,ToolTipText=x.Path+"\n"+x.Status+"\n"+String.Join("\n",x.Categories.OrderByDescending(kv=>kv.Value).Select(kv=>kv.Key+": "+(kv.Value/1048576.0).ToString("0.00")+" MiB").ToArray())};
                                if(x.Active||!x.Safe)item.ForeColor=Theme.Muted;table.Items.Add(item);
                            }
                        }finally{table.EndUpdate();}
                    }
                    status.Text=message+"\nOnly abandoned managed temporary sessions are removable. Active sessions, legacy shared cache/LUTs, tools, user files and resume checkpoints are protected. The budget is best effort.";
                }));}catch{}
            }){IsBackground=true}.Start();
        }
        void Fill(){Work(()=> "Managed temporary cache: "+root);}
        void OpenFolder(){
            var x=table.SelectedItems.Cast<ListViewItem>().Select(it=>it.Tag as CacheStore.Entry).FirstOrDefault(it=>it!=null&&it.Safe);
            try{string path=x==null?root:x.Path;if(Directory.Exists(path))Process.Start("explorer.exe",Fx.Q(path));else status.Text="No cache folder exists yet.";}catch(Exception ex){status.Text=ex.Message;}
        }
        void Clean(bool all){
            var keys=table.SelectedItems.Cast<ListViewItem>().Select(it=>it.Tag as CacheStore.Entry).Where(x=>x!=null&&x.Safe&&!x.Active).Select(x=>x.Key).ToArray();
            if(keys.Length==0){status.Text="Select one or more inactive, safe cache sessions.";return;}
            if(MessageBox.Show(this,(all?"Empty ":"Apply the age/size policy to ")+keys.Length+" inactive cache session(s)? Temporary results are removed permanently. Resume checkpoints and user resources are not included.","Clean cache",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
            var p=Policy();
            Work(()=>{var x=CacheStore.Clean(root,keys,p.Days,p.MiB,all,false);return "Removed "+x.Removed+" session(s), freed "+(x.Freed/1048576.0).ToString("0.0")+" MiB; skipped "+x.Skipped+"; remaining "+(x.Remaining/1048576.0).ToString("0.0")+" MiB. "+String.Join("; ",x.Errors.ToArray());});
        }
    }
    public sealed class CacheUsageForm : Form
    {
        readonly string root;
        readonly KeyValuePair<string,string>[] protectedRoots;
        readonly DarkList table;
        readonly Label status;
        readonly FlatBtn refresh,open;
        bool busy;
        public CacheUsageForm(string directory,IEnumerable<KeyValuePair<string,string>> resources){
            root=directory;protectedRoots=resources.ToArray();
            Text="Cache usage by category";StartPosition=FormStartPosition.CenterParent;
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            ClientSize=new Size(Theme.S(1050),Theme.S(560));MinimumSize=new Size(Theme.S(760),Theme.S(360));
            var top=new FlowLayoutPanel{Dock=DockStyle.Top,Height=Theme.S(48),Padding=new Padding(Theme.S(8)),BackColor=Theme.Bg};
            refresh=new FlatBtn("Refresh"){Width=Theme.S(100),Height=Theme.S(32)};
            open=new FlatBtn("Open protected folder"){Width=Theme.S(195),Height=Theme.S(32)};
            refresh.Click+=(s,e)=>Fill();
            open.Click+=(s,e)=>{
                var x=table.SelectedItems.Cast<ListViewItem>().Select(it=>it.Tag as CacheStore.Resource).FirstOrDefault(it=>it!=null&&it.Complete);
                try{if(x!=null&&Directory.Exists(x.Path))Process.Start("explorer.exe",Fx.Q(x.Path));else status.Text="Select an existing protected resource.";}catch(Exception ex){status.Text=ex.Message;}
            };
            top.Controls.Add(refresh);top.Controls.Add(open);
            table=new DarkList{Dock=DockStyle.Fill,OwnerDraw=false,MultiSelect=false,ShowItemToolTips=true};
            foreach(var title in new[]{"Category / resource","Size (MiB)","Scope","Status"})table.Columns.Add(title);
            int[] widths={290,110,160,450};for(int n=0;n<widths.Length;n++)table.Columns[n].Width=Theme.S(widths[n]);
            status=new Label{Dock=DockStyle.Bottom,Height=Theme.S(75),Padding=new Padding(Theme.S(8)),ForeColor=Theme.Muted};
            Controls.Add(table);Controls.Add(status);Controls.Add(top);
            Shown+=(s,e)=>Fill();
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
        void Fill(){
            if(busy)return;
            busy=true;refresh.Enabled=open.Enabled=false;status.Text="Scanning…";
            new Thread(()=>{
                List<CacheStore.Entry> managed=null;List<CacheStore.Resource> resources=null;string error=null;
                try{managed=CacheStore.Inventory(root);resources=CacheStore.ProtectedInventory(protectedRoots);}
                catch(Exception ex){error=ex.Message;}
                try{BeginInvoke((Action)(()=>{
                    busy=false;refresh.Enabled=open.Enabled=true;table.Items.Clear();
                    if(error!=null){status.Text=error;return;}
                    foreach(var group in managed.Where(x=>x.Safe).SelectMany(x=>x.Categories).GroupBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).OrderBy(x=>x.Key)){
                        table.Items.Add(new ListViewItem(new[]{group.Key,(group.Sum(x=>x.Value)/1048576.0).ToString("0.00"),"Managed","Session lease applies; not independently removable"}));
                    }
                    foreach(var x in resources){
                        var row=new ListViewItem(new[]{x.Name,x.Complete?(x.Bytes/1048576.0).ToString("0.00"):"—","Protected",x.Status}){Tag=x,ToolTipText=x.Path};
                        row.ForeColor=Theme.Muted;table.Items.Add(row);
                    }
                    status.Text="Managed categories exclude owner markers; protected roots are disjoint and read-only. Active sessions may change during scanning. "+managed.Count(x=>!x.Safe)+" unsafe or incomplete managed session(s) not counted.";
                }));}catch{}
            }){IsBackground=true}.Start();
        }
    }

}
