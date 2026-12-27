using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FFmpegForge
{
    public partial class MainForm
    {
        TableLayoutPanel uiVideoAdvanced, uiVideoOutput, uiAudioAdvanced;
        readonly List<Form> uiDetailWindows = new List<Form>();
        readonly Panel[] uiPages = new Panel[4];
        readonly FlatBtn[] uiTabs = new FlatBtn[4];
        readonly Dictionary<string, ToolStripMenuItem> uiActions = new Dictionary<string, ToolStripMenuItem>();
        int uiTabIndex;
        CheckBox uiRestore, uiGrade, uiAudio;
        Label uiProcessingSummary;
        ComboBox uiResolution;
        bool uiSync;

        Control BuildCompactWorkspace(SmoothSettingsTable stack, SmoothSettingsPanel right, TableLayoutPanel meta)
        {
            var scaleLaunch = btnOpenScale.Parent;
            right.Controls.Remove(stack);
            var tabs = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(38), ColumnCount = 4, RowCount = 1, BackColor = Theme.Bg };
            var names = new[] { "Video", "Audio", "Processing", "Output" };
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                var b = Btn(names[i], 0); b.Dock = DockStyle.Fill; b.Font = fSmall; b.Margin = new Padding(0, 0, Theme.S(3), Theme.S(4));
                b.Click += (s,e) => SelectCompactTab(index);
                uiTabs[i] = b; tabs.Controls.Add(b, i, 0);
                uiPages[i] = new SmoothSettingsPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Visible = false };
                right.Controls.Add(uiPages[i]);
            }
            right.Controls.Add(tabs);
            tabs.SendToBack();
            var video = CompactStack(uiPages[0]);
            var audio = CompactStack(uiPages[1]);
            var processing = CompactStack(uiPages[2]);
            var output = CompactStack(uiPages[3]);

            // Existing settings sections are retained; no duplicate encoder state.
            var mode = Section("OUTPUT MEDIA");
            var mediaButtons = secFormat.GetControlFromPosition(0,2);
            secFormat.Controls.Remove(mediaButtons);
            // The old 52px children no longer fit the compact 38px row.
            // Give both nested tables an explicit matching row height.
            var mediaRow = (TableLayoutPanel)mediaButtons;
            mediaRow.AutoSize = false;
            mediaRow.Dock = DockStyle.Fill;
            mediaRow.Height = Theme.S(38);
            mediaRow.MinimumSize = new Size(0, Theme.S(38));
            mediaRow.Margin = new Padding(0, 0, 0, Theme.S(4));
            mediaRow.RowCount = 1;
            mediaRow.RowStyles.Clear();
            mediaRow.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(38)));
            foreach(Control c in mediaRow.Controls)
            {
                c.Font=fSmall; c.Height=Theme.S(38);
                c.Margin=new Padding(0,0,c==catImage?0:Theme.S(3),0);
            }
            AddRow(mode, null, mediaRow);
            mode.RowStyles[mode.GetRow(mediaRow)] = new RowStyle(SizeType.Absolute, Theme.S(42));
            CompactButton(mode, "Output format…", ()=>SelectCompactTab(3));
            video.Controls.Add(mode);
            video.Controls.Add(secVideo);
            video.Controls.Add(secImage);
            var resolution = Section("OUTPUT RESOLUTION");
            uiResolution = Combo();
            AddRow(resolution, "Resolution", uiResolution);
            CompactButton(resolution, "Custom size / scaling…", ShowScaleWindow);
            uiResolution.SelectedIndexChanged += (s,e) => {
                if(uiSync || uiResolution.SelectedIndex<0 || category==MediaKind.Audio)return;
                var original=category==MediaKind.Image?resImage.Preset:resVideo.Preset;
                if(original.SelectedIndex!=uiResolution.SelectedIndex)original.SelectedIndex=uiResolution.SelectedIndex;
            };
            resVideo.Preset.SelectedIndexChanged += (s,e)=>RefreshCompactResolution();
            resImage.Preset.SelectedIndexChanged += (s,e)=>RefreshCompactResolution();
            video.Controls.Add(resolution);

            var videoDetail = CompactWindow("Video processing", uiVideoAdvanced);
            CompactButton(resolution, "Advanced video settings…", ()=>ShowCompactWindow(videoDetail));
            audio.Controls.Add(secAudio);
            var audioDetail = CompactWindow("Audio processing and tracks", uiAudioAdvanced, secTracks);
            var audioLaunch=Section("AUDIO TRACKS & PROCESSING");
            CompactButton(audioLaunch, "Audio tracks / advanced settings…", ()=>ShowCompactWindow(audioDetail));
            audio.Controls.Add(audioLaunch);

            var processingDetail = CompactWindow("Filters and denoising", secDn, secFilters);
            var processingCard = Section("CONVERSION PROCESSING");
            uiRestore=Check("Restoration"); uiGrade=Check("Color Studio"); uiAudio=Check("Audio Lab");
            AddRow(processingCard,null,uiRestore); CompactButton(processingCard,"Configure Restoration…",()=>RunCompactAction("Restoration Studio…"));
            AddRow(processingCard,null,uiGrade); CompactButton(processingCard,"Configure Color Studio…",()=>RunCompactAction("Color Studio…"));
            AddRow(processingCard,null,uiAudio); CompactButton(processingCard,"Configure Audio Lab…",()=>RunCompactAction("Audio Lab…"));
            uiRestore.CheckedChanged+=(s,e)=>{if(!uiSync&&!running)liteRestore.Enabled=uiRestore.Checked;RefreshCompactSummary();};
            uiGrade.CheckedChanged+=(s,e)=>{if(!uiSync&&!running)liteGradeEnabled=uiGrade.Checked;RefreshCompactSummary();};
            uiAudio.CheckedChanged+=(s,e)=>{if(!uiSync&&!running)liteAudio.Enabled=uiAudio.Checked;RefreshCompactSummary();};
            CompactButton(processingCard,"Deinterlace / HDR / video processing…",()=>ShowCompactWindow(videoDetail));
            CompactButton(processingCard,"Filters / denoising…",()=>ShowCompactWindow(processingDetail));
            uiProcessingSummary=new Label { AutoSize=true, MaximumSize=new Size(Theme.S(355),0), ForeColor=Theme.Muted, Font=fSmall };
            AddRow(processingCard,null,uiProcessingSummary);
            processing.Controls.Add(processingCard);
            processing.Controls.Add(scaleLaunch);

            output.Controls.Add(secFormat);
            output.Controls.Add(secOut);
            var outputDetail = CompactWindow("Output metadata, subtitles and trim", uiVideoOutput, meta, secTrim);
            var outputLaunch=Section("OUTPUT DETAILS");
            CompactButton(outputLaunch,"Metadata / subtitles / trim / cover…",()=>ShowCompactWindow(outputDetail));
            output.Controls.Add(outputLaunch);
            stack.Dispose();

            var nav = BuildCompactNavigation();
            var timer=new Timer{Interval=350};
            timer.Tick+=(s,e)=>{if(uiTabIndex==2)RefreshCompactSummary();};
            timer.Start();
            FormClosed+=(s,e)=>{timer.Stop();timer.Dispose();foreach(var f in uiDetailWindows)f.Dispose();};
            SelectCompactTab(0);
            return nav;
        }

        SmoothSettingsTable CompactStack(Control page)
        {
            var t = new SmoothSettingsTable { Dock=DockStyle.Top, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, ColumnCount=1, BackColor=Theme.Bg };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            page.Controls.Add(t); return t;
        }

        FlatBtn CompactButton(TableLayoutPanel section, string text, Action action)
        {
            var b=Btn(text,0); b.Dock=DockStyle.Fill; b.Height=Theme.S(30); b.Font=fUI;
            b.Margin=new Padding(0,Theme.S(2),0,Theme.S(2));
            b.Click+=(s,e)=>{if(!running)action();}; AddRow(section,null,b);return b;
        }

        Form CompactWindow(string title, params Control[] sections)
        {
            var key="ui_v1_"+title.Split(' ')[0].ToLowerInvariant();
            var f=new Form { Text="FFmpeg Forge Lite — "+title, Font=fUI, BackColor=Theme.Bg, ForeColor=Theme.Text,
                AutoScaleMode=AutoScaleMode.None, Size=new Size(Theme.S(650),Theme.S(720)), MinimumSize=new Size(Theme.S(480),Theme.S(440)),
                StartPosition=FormStartPosition.CenterParent, ShowInTaskbar=false };
            var p=new SmoothSettingsPanel { Dock=DockStyle.Fill, AutoScroll=true, Padding=new Padding(Theme.S(12)),BackColor=Theme.Bg };
            f.Controls.Add(p);var t=CompactStack(p);
            foreach(var section in sections)t.Controls.Add(section);
            WindowPlacement.Restore(f,settings,key);
            f.HandleCreated+=(s,e)=>DarkTitle.Apply(f.Handle);
            f.FormClosing+=(s,e)=>{
                WindowPlacement.Save(f,settings,key);
                if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;f.Hide();SaveSettings();}
            };
            DarkNativeScroll.Attach(f);uiDetailWindows.Add(f);return f;
        }

        void ShowCompactWindow(Form f)
        {
            if(running || f==null || f.IsDisposed)return;
            if(!f.Visible)f.Show(this);
            else {if(f.WindowState==FormWindowState.Minimized)f.WindowState=FormWindowState.Normal;f.Activate();}
        }

        void SelectCompactTab(int index)
        {
            if(index<0||index>=uiPages.Length)return;
            uiTabIndex=index;
            for(int i=0;i<uiPages.Length;i++){uiPages[i].Visible=i==index;uiTabs[i].Toggled=i==index;}
            uiPages[index].BringToFront();
            RefreshCompactResolution();RefreshCompactSummary();
        }

        void RefreshCompactResolution()
        {
            if(uiResolution==null||uiSync)return;
            uiSync=true;
            try{
                uiResolution.Enabled=category!=MediaKind.Audio;
                var original=category==MediaKind.Image?resImage.Preset:resVideo.Preset;
                if(uiResolution.Items.Count!=original.Items.Count || (uiResolution.Items.Count>1 && !Equals(uiResolution.Items[1],original.Items[1]))){
                    uiResolution.Items.Clear();foreach(var item in original.Items)uiResolution.Items.Add(item);
                }
                uiResolution.SelectedIndex=original.SelectedIndex;
            }finally{uiSync=false;}
        }

        void RefreshCompactSummary()
        {
            if(uiRestore==null||uiSync)return;
            uiSync=true;
            try{
                uiRestore.Checked=liteRestore.Enabled;uiGrade.Checked=liteGradeEnabled;uiAudio.Checked=liteAudio.Enabled;
                uiRestore.Enabled=uiGrade.Enabled=uiAudio.Enabled=!running;
                var summary="Filters: "+filters.Count(x=>x.Enabled)+" active  •  Deinterlace: "+(cbDeint.SelectedIndex>0?"On":"Off")+"  •  HDR: "+(cbHdr.SelectedIndex>0?"On":"Off");
                if(uiProcessingSummary.Text!=summary)uiProcessingSummary.Text=summary;
            }finally{uiSync=false;}
        }

        void RevealCompactControl(Control target)
        {
            for(Control p=target;p!=null;p=p.Parent)
                for(int i=0;i<uiPages.Length;i++)if(p==uiPages[i]){SelectCompactTab(i);return;}
            var f=target.FindForm();
            if(f==scaleWindow)ShowScaleWindow();else if(uiDetailWindows.Contains(f))ShowCompactWindow(f);
        }

        void RunCompactAction(string key)
        {
            ToolStripMenuItem item;
            if(!running&&uiActions.TryGetValue(key,out item))item.PerformClick();
            RefreshCompactSummary();
        }

        Control BuildCompactNavigation()
        {
            var menu=list.ContextMenuStrip;
            foreach(var item in menu.Items.OfType<ToolStripMenuItem>())uiActions[item.Text]=item;
            var nav=new Panel{Dock=DockStyle.Left,Width=Theme.S(156),AutoScroll=true,Padding=new Padding(Theme.S(8)),BackColor=Theme.Side};
            var flow=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,BackColor=Theme.Side};
            flow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));nav.Controls.Add(flow);
            Action<string,Action> add=(title,action)=>{
                var b=Btn(title,0);b.Dock=DockStyle.Fill;b.Height=Theme.S(37);b.Font=fUI;b.Margin=new Padding(0,0,0,Theme.S(4));b.Toggled=title=="Convert";
                b.Click+=(s,e)=>action();flow.Controls.Add(b);
            };
            add("Convert",()=>SelectCompactTab(0));
            add("Encoding Lab",()=>RunCompactAction("Encoding Lab…"));
            add("AutoPilot",()=>RunCompactAction("Forge AutoPilot (diagnostics / source repair)…"));
            add("Restoration",()=>RunCompactAction("Restoration Studio…"));
            add("Color Studio",()=>RunCompactAction("Color Studio…"));
            add("Audio Lab",()=>RunCompactAction("Audio Lab…"));
            add("Toolbox",()=>RunCompactAction("Forge Toolbox…"));
            add("Pipeline",()=>RunCompactAction("Pipeline Studio…"));
            add("Multitrack",()=>RunCompactAction("Multitrack editor…"));
            // Existing handlers are transferred, not copied. Secondary global commands
            // are available from navigation menus instead of the file context menu.
            AddCompactMenu(flow,"Batch Processing",menu,new[]{"Save the batch report…","Local quick conversion / watch folders…","AviSynth+ batch script…","Projects / automatic saving…"});
            AddCompactMenu(flow,"Settings",menu,new[]{"Search settings and filters…   Ctrl+F","Local plugins…","Local preset center…","Cache management…","About FFmpeg Forge Lite…","HDR10+ / Dolby Vision tools…","Subtitle tools…","Lossless cut / merge / crop…","Audio channel routing…","Filter graph (node view)…","Measured linear loudness"});
            var launchActions=DarkMenu();
            foreach(var key in new[]{"Encoding Lab…","Forge AutoPilot (diagnostics / source repair)…","Restoration Studio…","Color Studio…","Audio Lab…","Forge Toolbox…","Pipeline Studio…","Multitrack editor…","Restoration enabled for conversion","Color Studio enabled for conversion","Audio Lab enabled for conversion"})
            { var item=uiActions[key]; menu.Items.Remove(item); launchActions.Items.Add(item); }
            FormClosed+=(s,e)=>launchActions.Dispose();
            menu.Opening+=(s,e)=>{
                var item=uiActions["Clear selected file AutoPilot repair"];item.Enabled=!running&&SelectedJob()!=null&&SelectedJob().AutoPilotRepair!=null;
            };
            FormClosed+=(s,e)=>{foreach(var item in uiActions.Values)if(item.Owner==null)item.Dispose();};
            return nav;
        }

        void AddCompactMenu(TableLayoutPanel nav,string title,ContextMenuStrip source,string[] keys)
        {
            var popup=DarkMenu();
            foreach(var key in keys){var item=uiActions[key];source.Items.Remove(item);popup.Items.Add(item);}
            popup.Opening+=(s,e)=>{
                ToolStripMenuItem measured;
                if(uiActions.TryGetValue("Measured linear loudness",out measured))
                    for(int i=0;i<measured.DropDownItems.Count;i++)((ToolStripMenuItem)measured.DropDownItems[i]).Checked=i-1==liteLoudnessTarget;
            };
            var b=Btn(title+"  ▾",0);b.Dock=DockStyle.Fill;b.Height=Theme.S(37);b.Font=fUI;b.Margin=new Padding(0,0,0,Theme.S(4));
            b.Click+=(s,e)=>{if(!running)popup.Show(b,new Point(b.Width,0));};nav.Controls.Add(b);
            FormClosed+=(s,e)=>popup.Dispose();
        }
    }
}
