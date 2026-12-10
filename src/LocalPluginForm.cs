using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;

namespace FFmpegForge
{
    public sealed class LocalPluginForm : Form
    {
        readonly string root;
        readonly DarkList table;
        readonly Label status;
        public LocalPluginForm(string directory){
            root=directory;Text="Local plugins";StartPosition=FormStartPosition.CenterParent;
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            ClientSize=new Size(Theme.S(1000),Theme.S(540));MinimumSize=new Size(Theme.S(780),Theme.S(400));
            var top=new FlowLayoutPanel{Dock=DockStyle.Top,Height=Theme.S(48),Padding=new Padding(Theme.S(8)),BackColor=Theme.Bg,WrapContents=false};
            Button(top,"Import INI / ZIP…",155,Import);
            Button(top,"Enable / disable",150,Toggle);
            Button(top,"Create example",145,Example);
            Button(top,"Open folder",110,Open);
            Button(top,"Refresh",90,Fill);
            table=new DarkList{Dock=DockStyle.Fill,OwnerDraw=false,MultiSelect=false,ShowItemToolTips=true};
            foreach(string t in new[]{"Plugin","Type","Category","Author","State","Description"})table.Columns.Add(t);
            int[] widths={210,85,105,120,95,430};for(int i=0;i<widths.Length;i++)table.Columns[i].Width=Theme.S(widths[i]);
            status=new Label{Dock=DockStyle.Bottom,Height=Theme.S(110),Padding=new Padding(Theme.S(8)),ForeColor=Theme.Muted};
            Controls.Add(table);Controls.Add(status);Controls.Add(top);
            Shown+=(s,e)=>Run(Fill);
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
        void Button(FlowLayoutPanel row,string text,int width,Action action){
            var b=new FlatBtn(text){Width=Theme.S(width),Height=Theme.S(32),Margin=new Padding(0,0,Theme.S(6),0)};
            b.Click+=(s,e)=>Run(action);row.Controls.Add(b);
        }
        void Run(Action a){try{a();}catch(Exception ex){status.ForeColor=Theme.Error;status.Text=ex.Message;}}
        void Fill(){
            var errors=new List<string>();table.Items.Clear();
            foreach(var p in LocalPlugins.Load(root,errors)){
                var row=new ListViewItem(new[]{p.Name,p.Type,p.Category,p.Author,p.Enabled?"Enabled":"Disabled",p.Description}){Tag=p,ToolTipText=p.Directory};
                if(!p.Enabled)row.ForeColor=Theme.Muted;table.Items.Add(row);
            }
            status.ForeColor=Theme.Muted;
            status.Text="Local filters, presets and trusted tool plugins. New plugins are disabled until enabled; execution requires trust approval. ZIP stays data-only. Place reviewed EXE tool folders directly in Plugins. Reopen Toolbox after changes. No online plugin repository."
                +(errors.Count==0?"":"\nSkipped: "+String.Join("; ",errors.ToArray()));
        }
        void Import(){using(var d=new OpenFileDialog{Filter="Local plugin (plugin.ini;*.zip)|plugin.ini;*.zip",CheckFileExists=true,Multiselect=false})if(d.ShowDialog(this)==DialogResult.OK){if(Path.GetExtension(d.FileName).Equals(".zip",StringComparison.OrdinalIgnoreCase))LocalPlugins.InstallZip(root,d.FileName);else LocalPlugins.Install(root,d.FileName);Fill();}}
        void Toggle(){
            if(table.SelectedItems.Count!=1)throw new InvalidOperationException("Select a plugin.");
            var p=(LocalPlugin)table.SelectedItems[0].Tag;
            if(!p.Enabled&&MessageBox.Show(this,"Enable "+p.Name+"? Its local data or tool will appear in Toolbox. Executable tools require separate approval before execution.","Enable plugin",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            LocalPlugins.Enable(root,p,!p.Enabled);Fill();
        }
        void Example(){LocalPlugins.CreateExample(root);Fill();}
        void Open(){LocalPlugins.OpenFolder(root);Process.Start("explorer.exe",Fx.Q(root));}
    }
}
