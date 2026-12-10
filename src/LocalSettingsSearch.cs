using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
namespace FFmpegForge
{
    // Local Ctrl+F search; reuse existing dark controls and the FilterBrowser.
    public sealed class LocalSettingsSearch:Form
    {
        public sealed class Hit {
            public string Title,Detail,Filter;public Control Target;
            public override string ToString(){return (Filter==null?"Setting: ":"Filter: ")+Title+"   "+(Detail??"").Replace("\r"," ").Replace("\n"," ");}
        }
        readonly List<Hit> hits;readonly TextBox query;readonly ListBox results;
        public Hit Chosen{get;private set;}
        public LocalSettingsSearch(IEnumerable<Hit> entries){
            hits=entries.ToList();Text="FFmpeg Forge Lite — Search settings and filters";BackColor=Theme.Bg;ForeColor=Theme.Text;Font=new Font("Segoe UI",9.5f);
            StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(Theme.S(700),Theme.S(420));MinimumSize=new Size(Theme.S(480),Theme.S(300));KeyPreview=true;
            var panel=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(Theme.S(12)),ColumnCount=1,RowCount=3};
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(34)));panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));panel.RowStyles.Add(new RowStyle(SizeType.Absolute,Theme.S(38)));
            query=new TextBox{Dock=DockStyle.Fill,BackColor=Theme.Card,ForeColor=Theme.Text,BorderStyle=BorderStyle.FixedSingle};
            results=new ListBox{Dock=DockStyle.Fill,BackColor=Theme.Card,ForeColor=Theme.Text,HorizontalScrollbar=true,IntegralHeight=false};
            query.TextChanged+=(s,e)=>Fill();results.DoubleClick+=(s,e)=>Pick();
            query.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Down&&results.Items.Count>0){results.Focus();e.SuppressKeyPress=true;}};
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
            var go=new FlatBtn("Go to"){Width=Theme.S(105),Height=Theme.S(32),Primary=true};go.Click+=(s,e)=>Pick();
            var close=new FlatBtn("Cancel"){Width=Theme.S(95),Height=Theme.S(32)};close.Click+=(s,e)=>{DialogResult=DialogResult.Cancel;Close();};
            buttons.Controls.Add(go);buttons.Controls.Add(close);panel.Controls.Add(query,0,0);panel.Controls.Add(results,0,1);panel.Controls.Add(buttons,0,2);Controls.Add(panel);
            KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Pick();}if(e.KeyCode==Keys.Escape){DialogResult=DialogResult.Cancel;Close();}};
            Fill();Shown+=(s,e)=>query.Focus();
        }
        void Fill(){
            string q=query.Text.Trim();string[] words=q.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            var matches=hits.Where(h=>words.All(w=>(h.Title+" "+h.Detail).IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0))
                .OrderByDescending(h=>h.Title.Equals(q,StringComparison.OrdinalIgnoreCase)).ThenByDescending(h=>h.Title.StartsWith(q,StringComparison.OrdinalIgnoreCase)).ThenBy(h=>h.Title).Take(500);
            results.BeginUpdate();try{results.Items.Clear();foreach(var h in matches)results.Items.Add(h);if(results.Items.Count>0)results.SelectedIndex=0;}finally{results.EndUpdate();}
        }
        void Pick(){Chosen=results.SelectedItem as Hit;if(Chosen!=null){DialogResult=DialogResult.OK;Close();}}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTitle.Apply(Handle);}
    }
}
