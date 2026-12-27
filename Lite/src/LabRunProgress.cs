using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace FFmpegForge
{
    // Completed work only; no invented fractional progress during a measurement.
    internal sealed class LabRunProgress : Panel
    {
        readonly Stopwatch clock = new Stopwatch();
        readonly Timer timer = new Timer { Interval = 1000 };
        readonly Label label;
        readonly DarkProgressBar bar;
        int done, total, initial;
        bool running, estimated;
        public LabRunProgress()
        {
            Dock=DockStyle.Bottom; Height=Theme.S(44); Padding=new Padding(Theme.S(12),Theme.S(3),Theme.S(12),Theme.S(3)); BackColor=Theme.Side;
            label=new Label{Dock=DockStyle.Fill,ForeColor=Theme.Muted,Text="Ready"};
            bar=new DarkProgressBar{Dock=DockStyle.Bottom,Height=Theme.S(9),Maximum=1000};
            Controls.Add(label);Controls.Add(bar);
            timer.Tick+=(s,e)=>RefreshText();
        }
        public void Start(int count, bool approximate=false)
        {
            done=initial=0;total=count;estimated=approximate;running=true;clock.Restart();timer.Start();RefreshText();
        }
        public void Update(int complete,int count,int cached=0)
        {
            done=complete;total=count;initial=cached;RefreshText();
        }
        public void Finish(bool completed)
        {
            clock.Stop();timer.Stop();running=false;
            if(completed){total=done;estimated=false;}
            RefreshText();
        }
        static string Time(double seconds)
        {
            var t=TimeSpan.FromSeconds(Math.Max(0,Math.Min(seconds,TimeSpan.MaxValue.TotalSeconds/2)));
            return ((long)t.TotalHours).ToString("00")+":"+t.Minutes.ToString("00")+":"+t.Seconds.ToString("00");
        }
        void RefreshText()
        {
            bar.Value=total<=0?0:(int)Math.Min(1000,1000L*done/total);
            string count=total>0?done+" / "+total+(estimated?" (planned)":"")+"   |   ":"";
            string eta=running?(total>0&&done>=total?"00:00:00":done>initial&&total>done?Time(clock.Elapsed.TotalSeconds/(done-initial)*(total-done)):"Estimating…"):"—";
            label.Text=count+"Elapsed: "+Time(clock.Elapsed.TotalSeconds)+"   |   ETA: "+eta;
        }
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }
}
