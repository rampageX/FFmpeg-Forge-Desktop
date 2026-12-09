using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    public sealed class LocalPresetForm : Form
    {
        readonly string root;
        readonly Func<string,string,string,LocalPreset> capture;
        readonly Action<LocalPreset> apply;
        readonly DarkList table;
        readonly Label status;
        readonly List<LocalPreset> imported=new List<LocalPreset>();
        public LocalPresetForm(string directory,Func<string,string,string,LocalPreset> saveCurrent,Action<LocalPreset> applyPreset){
            root=directory;capture=saveCurrent;apply=applyPreset;
            Text="Local preset center";StartPosition=FormStartPosition.CenterParent;
            BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            ClientSize=new Size(Theme.S(1080),Theme.S(600));MinimumSize=new Size(Theme.S(900),Theme.S(420));
            var top=new FlowLayoutPanel{Dock=DockStyle.Top,Height=Theme.S(48),Padding=new Padding(Theme.S(8)),WrapContents=false,BackColor=Theme.Bg};
            Button(top,"Apply preset",125,Apply);Button(top,"Save current…",145,SaveCurrent);
            Button(top,"Import…",100,Import);Button(top,"Keep in library",135,Keep);
            Button(top,"Export…",100,Export);Button(top,"Delete",90,Delete);Button(top,"Refresh",90,Fill);
            table=new DarkList{Dock=DockStyle.Fill,OwnerDraw=false,MultiSelect=false,ShowItemToolTips=true};
            foreach(string t in new[]{"Preset","Group","Source","Settings","Description"})table.Columns.Add(t);
            int[] widths={250,115,110,80,490};for(int i=0;i<widths.Length;i++)table.Columns[i].Width=Theme.S(widths[i]);
            status=new Label{Dock=DockStyle.Bottom,Height=Theme.S(85),Padding=new Padding(Theme.S(8)),ForeColor=Theme.Muted};
            Controls.Add(table);Controls.Add(status);Controls.Add(top);
            Shown+=(s,e)=>Run(Fill);
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
        void Button(FlowLayoutPanel row,string text,int width,Action a){
            var b=new FlatBtn(text){Width=Theme.S(width),Height=Theme.S(32),Margin=new Padding(0,0,Theme.S(6),0)};
            b.Click+=(s,e)=>Run(a);row.Controls.Add(b);
        }
        void Run(Action a){try{a();}catch(Exception ex){status.ForeColor=Theme.Error;status.Text=ex.Message;}}
        void Note(string text){status.ForeColor=Theme.Muted;status.Text=text;}
        LocalPreset Selected(){
            if(table.SelectedItems.Count!=1)throw new InvalidOperationException("Select one preset.");
            return (LocalPreset)table.SelectedItems[0].Tag;
        }
        bool InLibrary(LocalPreset p){return !p.BuiltIn&&!String.IsNullOrEmpty(p.Path)&&String.Equals(Path.GetDirectoryName(p.Path),root,StringComparison.OrdinalIgnoreCase)&&!imported.Contains(p);}
        void Add(LocalPreset p,string source){
            var row=new ListViewItem(new[]{p.Name,p.Group,source,p.Settings.Count.ToString(),p.Description}){Tag=p,ToolTipText=p.Description};
            table.Items.Add(row);
        }
        void Fill(){
            var errors=new List<string>();table.BeginUpdate();
            try{table.Items.Clear();foreach(var p in LocalPresets.BuiltIns())Add(p,"Built-in");foreach(var p in LocalPresets.Load(root,errors))Add(p,"My presets");foreach(var p in imported)Add(p,"Imported");try{foreach(var p in LocalPlugins.PresetEntries(LocalPlugins.Root,errors))Add(p,"Plugin");}catch(Exception ex){errors.Add(ex.Message);}}
            finally{table.EndUpdate();}
            Note("Presets change supported conversion settings only. Queue, output paths, custom commands, filters and source-specific resources are not included. No conversion starts automatically."
                +(errors.Count==0?"":"\nSkipped invalid files: "+String.Join("; ",errors.ToArray())));
        }
        void Apply(){
            var p=Selected();
            if(MessageBox.Show(this,"Apply "+p.Name+" to the current conversion settings? The queue and output folder remain unchanged.","Apply preset",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            apply(p);Note("Applied: "+p.Name+". Review the settings before starting conversion.");
        }
        void SaveCurrent(){
            using(var dialog=new Form{Text="Save current preset",StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,BackColor=Theme.Bg,ForeColor=Theme.Text,ClientSize=new Size(Theme.S(490),Theme.S(200))}){
                dialog.HandleCreated+=(s,e)=>DarkTitle.Apply(dialog.Handle);
                var name=new TextBox{Text="My preset",MaxLength=120,BackColor=Theme.Card,ForeColor=Theme.Text};
                var group=new TextBox{Text="My presets",MaxLength=80,BackColor=Theme.Card,ForeColor=Theme.Text};
                var desc=new TextBox{MaxLength=1024,BackColor=Theme.Card,ForeColor=Theme.Text};
                var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=4,Padding=new Padding(Theme.S(12))};
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Theme.S(115)));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                string[] labels={"Name","Group","Description"};Control[] controls={name,group,desc};
                for(int i=0;i<3;i++){grid.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(38)));grid.Controls.Add(new Label{Text=labels[i],Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,i);controls[i].Dock=DockStyle.Fill;grid.Controls.Add(controls[i],1,i);}
                var ok=new FlatBtn("Save"){Primary=true,Dock=DockStyle.Fill,Height=Theme.S(32)};
                ok.Click+=(s,e)=>{try{LocalPresets.Install(root,capture(name.Text.Trim(),group.Text.Trim(),desc.Text.Trim()));dialog.DialogResult=DialogResult.OK;}catch(Exception ex){MessageBox.Show(dialog,ex.Message,"Save preset",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};
                grid.Controls.Add(ok,1,3);dialog.Controls.Add(grid);
                if(dialog.ShowDialog(this)==DialogResult.OK){Fill();Note("Current settings saved in My presets.");}
            }
        }
        void Import(){using(var d=new OpenFileDialog{Filter="Forge preset (*.forgepreset;*.txt)|*.forgepreset;*.txt",Multiselect=false,CheckFileExists=true})if(d.ShowDialog(this)==DialogResult.OK){imported.Add(LocalPresets.Import(d.FileName));Fill();Note("Imported for review. Use Keep in library to save a permanent copy.");}}
        void Keep(){var p=Selected();if(InLibrary(p)){Note("Preset is already in My presets.");return;}LocalPresets.Install(root,p);Fill();Note("Saved in My presets: "+p.Name);}
        void Export(){var p=Selected();using(var d=new SaveFileDialog{Filter="Local Forge preset (*.forgepreset)|*.forgepreset",DefaultExt="forgepreset",AddExtension=true,FileName="Preset.forgepreset",OverwritePrompt=false})if(d.ShowDialog(this)==DialogResult.OK){LocalPresets.Export(d.FileName,p);Note("Exported: "+d.FileName);}}
        void Delete(){var p=Selected();if(!InLibrary(p)){Note("Only saved library entries can be deleted.");return;}if(MessageBox.Show(this,"Permanently delete "+p.Name+" from My presets?","Delete preset",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;LocalPresets.Delete(root,p);Fill();}
    }
}
