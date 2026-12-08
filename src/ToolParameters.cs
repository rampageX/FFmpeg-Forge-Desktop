using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FFmpegForge
{
    /// What the toolbox needs from the main window.
    public interface IToolHost
    {
        void AddFiles(IEnumerable<string> files);
        void AddVideoFilter(string expr);
        List<string> QueueFiles();
    }

    public class TParam
    {
        public string Key, Label, Kind = "num", Filter, DefS = "", Tip;
        public string[] Choices; public int DefI;
        public double Min, Max = 100, Def, Step = 1; public int Dec;
        public bool DefB;
        public static TParam Num(string k, string l, double min, double max, double def, double step = 1, int dec = 0) { return new TParam { Key = k, Label = l, Kind = "num", Min = min, Max = max, Def = def, Step = step, Dec = dec }; }
        public static TParam Pick(string k, string l, int def, params string[] c) { return new TParam { Key = k, Label = l, Kind = "choice", Choices = c, DefI = def }; }
        public static TParam Text(string k, string l, string def = "") { return new TParam { Key = k, Label = l, Kind = "text", DefS = def }; }
        public static TParam Bool(string k, string l, bool def = false) { return new TParam { Key = k, Label = l, Kind = "bool", DefB = def }; }
        public static TParam File(string k, string l, string filter) { return new TParam { Key = k, Label = l, Kind = "file", Filter = filter }; }
        public static TParam Folder(string k, string l) { return new TParam { Key = k, Label = l, Kind = "folder" }; }
    }

}
