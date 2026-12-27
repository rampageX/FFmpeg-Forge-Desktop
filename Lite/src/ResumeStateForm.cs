using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    public sealed class ResumeStateForm : Form
    {
        readonly string root;
        readonly DarkList table;
        readonly Label status;
        public ResumeStateForm():this(ResumeEncoding.Root){}
        public ResumeStateForm(string checkpointRoot)
        {
            root=checkpointRoot;
            Text="FFmpeg Forge Lite — Resume interrupted encodes";
            StartPosition=FormStartPosition.CenterParent;BackColor=Theme.Bg;ForeColor=Theme.Text;
            Font=new Font("Segoe UI",9.5f);
            ClientSize=new Size(Theme.S(1100),Theme.S(540));MinimumSize=new Size(Theme.S(780),Theme.S(340));
            var top=new FlowLayoutPanel{Dock=DockStyle.Top,Height=Theme.S(50),Padding=new Padding(Theme.S(8)),WrapContents=false,BackColor=Theme.Bg};
            var refresh=new FlatBtn("Refresh"){Width=Theme.S(100),Height=Theme.S(30)};
            var selected=new FlatBtn("Delete selected"){Width=Theme.S(155),Height=Theme.S(30)};
            var all=new FlatBtn("Delete all saved states"){Width=Theme.S(210),Height=Theme.S(30)};
            top.Controls.AddRange(new Control[]{refresh,selected,all});
            table=new DarkList{Dock=DockStyle.Fill,OwnerDraw=false,MultiSelect=true,ShowItemToolTips=true};
            foreach(var label in new[]{"Output","Last change","Segments","Size","Status"})table.Columns.Add(label);
            int[] widths={420,140,90,110,300};for(int i=0;i<widths.Length;i++)table.Columns[i].Width=Theme.S(widths[i]);
            status=new Label{Dock=DockStyle.Bottom,Height=Theme.S(70),Padding=new Padding(Theme.S(8)),ForeColor=Theme.Muted};
            Controls.Add(table);Controls.Add(status);Controls.Add(top);
            refresh.Click+=(s,e)=>Fill();
            selected.Click+=(s,e)=>Delete(false);
            all.Click+=(s,e)=>Delete(true);
            Fill();
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);DarkNativeScroll.Attach(this);}
        void Fill()
        {
            table.BeginUpdate();
            try{
                table.Items.Clear();
                foreach(var x in ResumeEncoding.States(root)){
                    var item=new ListViewItem(new[]{String.IsNullOrEmpty(x.Output)?x.Key:x.Output,x.LastWrite.ToString("yyyy-MM-dd HH:mm"),x.Segments.ToString(),(x.Bytes/1048576.0).ToString("0.0")+" MB",x.Status});
                    item.Tag=x;item.ToolTipText=x.Source+"\n"+x.Output+"\n"+x.Key;
                    if(x.Active)item.ForeColor=Theme.Muted;
                    table.Items.Add(item);
                }
                status.Text="Rerun the same source and encoder to resume. Segments are verified before reuse. Deletion never touches the source or final output.";
            }catch(Exception ex){status.Text="Error: "+ex.Message;}
            finally{table.EndUpdate();}
        }
        void Delete(bool all)
        {
            var items=(all?table.Items.Cast<ListViewItem>():table.SelectedItems.Cast<ListViewItem>()).Select(i=>i.Tag as ResumeEncoding.SavedState).Where(x=>x!=null&&!x.Active).ToArray();
            if(items.Length==0){status.Text="No inactive states selected.";return;}
            if(MessageBox.Show(this,"Discard "+items.Length+" saved encoding state(s)? Completed segments must be encoded again. Source and final output files are not deleted.","Delete resume checkpoints",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
            int deleted=0;var errors=new System.Collections.Generic.List<string>();
            foreach(var x in items){
                try{ResumeEncoding.DeleteState(root,x.Key);deleted++;}
                catch(Exception ex){errors.Add(x.Key.Substring(0,12)+": "+ex.Message);}
            }
            Fill();status.Text="Deleted "+deleted+" state(s). "+String.Join("; ",errors.ToArray());
        }
    }
}
