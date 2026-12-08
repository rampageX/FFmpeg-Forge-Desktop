"""Port upstream graph model/canvas/editor. Execution is deliberately not exposed."""
from pathlib import Path
import hashlib
import sys
src=Path(sys.argv[1])
def read(n,h):
    b=(src/n).read_bytes()
    if hashlib.sha256(b).hexdigest()!=h: raise ValueError("Source mismatch: "+n)
    return b.decode("utf-8-sig").replace("\r\n","\n")
def rep(s,a,b):
    if s.count(a)!=1: raise ValueError("Unexpected anchor: "+a[:100])
    return s.replace(a,b,1)
def write(p,s): Path(p).write_bytes(s.encode("utf-8-sig"))
s=read("ToolboxForm.cs","2707be283c212a84d8b918ba90fbd4c32a6b003fab7f2f5970ce71cf9e8fa024")
write("src/ToolParameters.cs",s[:s.index("    public class TTool")]+"}\n")
s=read("ForgeToolkit.cs","640023b8885b605eaed667c7050755671339e5047f1c07ec0d1285c3ba8ad170")
s=s[:s.index("    public static class Fx")] + s[s.index("    public static class MiniJson"):]
a=s.index("        public static object Parse("); b=s.index("        public static string Write(",a)
s=s[:a]+'''        public static object Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length > 1048576) return null;
            try {
                var js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 24 };
                return Normalize(js.DeserializeObject(s));
            } catch { return null; }
        }
        static object Normalize(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null) return d.ToDictionary(x => x.Key, x => Normalize(x.Value));
            var a = o as object[];
            if (a != null) return a.Select(Normalize).ToList();
            return o;
        }

'''+s[b:]
write("src/MiniJson.cs",s)
s=read("PipelineEngine.cs","a1197b8f4f41a6a5d3132f5b3061f1ff090b73218e00af8a930bcb12fc8e6cb4")
s=s[:s.index("    // ====================================================================== execution")]
s=s.replace("AppInfo.NameAndVersion",'"FFmpeg Forge Lite"')
s=rep(s,'            if (t != null) foreach (var p in t.Params)', '            if (t == null || Nodes.Count >= 128) throw new InvalidOperationException("Unsupported node or node limit reached.");\n            foreach (var p in t.Params)')
s=rep(s,'            Links.RemoveAll(l => l.To == b.Id && l.ToPort == toPort);', '''            if (a == null || b == null || a == b || !Nodes.Contains(a) || !Nodes.Contains(b)) return;
            var ta = PipelineTypes.Get(a.Type); var tb = PipelineTypes.Get(b.Type);
            if (fromPort < 0 || fromPort >= ta.Outputs.Length || toPort < 0 || toPort >= tb.Inputs) return;
            if (Reaches(b.Id, a.Id)) return;
            Links.RemoveAll(l => l.To == b.Id && l.ToPort == toPort);''')
a=s.index("        public static Pipeline FromJson("); b=s.index("    // ====================================================================== node types",a)
s=s[:a]+'''        bool Reaches(int from, int target)
        {
            var seen = new HashSet<int>(); var todo = new Stack<int>(); todo.Push(from);
            while (todo.Count > 0) { int id = todo.Pop(); if (id == target) return true; if (!seen.Add(id)) continue;
                foreach (var l in Links.Where(x => x.From == id)) todo.Push(l.To); }
            return false;
        }

        static int Integer(Dictionary<string, object> d, string key)
        {
            double n = MiniJson.Num(d, key, double.NaN);
            if (!(n >= 0 && n <= 1000000 && n == Math.Floor(n))) throw new FormatException("Invalid integer: " + key);
            return (int)n;
        }
        static float Coordinate(Dictionary<string, object> d, string key, double def)
        {
            double n = MiniJson.Num(d, key, def);
            if (!(n >= -100000 && n <= 100000)) throw new FormatException("Invalid coordinate: " + key);
            return (float)n;
        }
        static List<object> Items(Dictionary<string, object> d, string key, int limit, bool optional = false)
        {
            object o;
            if (!d.TryGetValue(key, out o) && optional) return new List<object>();
            var l = o as List<object>;
            if (l == null || l.Count > limit) throw new FormatException("Invalid " + key);
            return l;
        }
        static string CheckedParam(TParam p, object value)
        {
            if (!(value is string || value is bool || value is int || value is long || value is double || value is decimal))
                throw new FormatException("Invalid parameter type: " + p.Key);
            string v = Convert.ToString(value, Fx.IC);
            if (v.Length > 65536) throw new FormatException("Parameter too long: " + p.Key);
            double n;
            if (p.Kind == "choice") {
                int i; if (!int.TryParse(v, out i) || i < 0 || i >= p.Choices.Length) throw new FormatException("Invalid choice: " + p.Key);
            } else if (p.Kind == "num") {
                if (!double.TryParse(v, System.Globalization.NumberStyles.Float, Fx.IC, out n) || !(n >= p.Min && n <= p.Max)) throw new FormatException("Invalid number: " + p.Key);
            } else if (p.Kind == "bool") {
                if (v == "True") v = "1"; else if (v == "False") v = "0";
                if (v != "0" && v != "1" && v != "true" && v != "false") throw new FormatException("Invalid boolean: " + p.Key);
            }
            return v;
        }
        public static Pipeline FromJson(string json, out string error)
        {
            error = null;
            try {
                var d = MiniJson.Parse(json) as Dictionary<string, object>;
                if (d == null || MiniJson.Str(d, "format") != "forge-pipeline" || MiniJson.Num(d, "version", 0) != 1)
                    throw new FormatException("Not a supported forge-pipeline version 1 file.");
                var p = new Pipeline { Name = MiniJson.Str(d,"name") ?? "Pipeline", Description = MiniJson.Str(d,"description") ?? "", Author = MiniJson.Str(d,"author") ?? "" };
                foreach (var item in Items(d,"nodes",128)) {
                    var n = item as Dictionary<string, object>; if (n == null) throw new FormatException("Invalid node.");
                    string type = MiniJson.Str(n,"type"); var t = PipelineTypes.Get(type);
                    if (t == null) throw new FormatException("Unsupported node type: " + type);
                    int id = Integer(n,"id");
                    if (id == 0 || p.Node(id) != null) throw new FormatException("Invalid/duplicate node ID.");
                    var node = new PNode { Id=id, Type=type, Name=MiniJson.Str(n,"name") ?? t.Title, X=Coordinate(n,"x",0), Y=Coordinate(n,"y",0),
                        Bypass=n.ContainsKey("bypass") && n["bypass"] is bool && (bool)n["bypass"], Cache=!n.ContainsKey("cache") || !(n["cache"] is bool) || (bool)n["cache"] };
                    foreach (var par in t.Params) node.P[par.Key]=PipelineTypes.Default(par);
                    object raw;
                    if (n.TryGetValue("params",out raw)) {
                        var pr=raw as Dictionary<string,object>; if (pr==null) throw new FormatException("Invalid parameters.");
                        foreach (var kv in pr) {
                            var par=t.Params.FirstOrDefault(x=>x.Key==kv.Key);
                            if (par==null) throw new FormatException("Unsupported parameter: "+type+"."+kv.Key);
                            node.P[kv.Key]=CheckedParam(par,kv.Value);
                        }
                    }
                    p.Nodes.Add(node);
                }
                foreach (var item in Items(d,"links",256)) {
                    var l=item as Dictionary<string,object>; if(l==null) throw new FormatException("Invalid link.");
                    var a=p.Node(Integer(l,"from")); var b=p.Node(Integer(l,"to"));
                    int fp=Integer(l,"fromPort"), tp=Integer(l,"toPort");
                    if(a==null || b==null || a==b || fp>=PipelineTypes.Get(a.Type).Outputs.Length || tp>=PipelineTypes.Get(b.Type).Inputs ||
                        p.Links.Any(x=>x.To==b.Id && x.ToPort==tp) || p.Reaches(b.Id,a.Id)) throw new FormatException("Invalid, duplicate or cyclic link.");
                    p.Link(a,b,fp,tp);
                }
                foreach (var item in Items(d,"groups",64,true)) {
                    var g=item as Dictionary<string,object>; if(g==null) throw new FormatException("Invalid group.");
                    float w=Coordinate(g,"w",200), h=Coordinate(g,"h",120);
                    if(w<=0 || h<=0) throw new FormatException("Invalid group size.");
                    p.Groups.Add(new PGroup { Title=MiniJson.Str(g,"title")??"Group", R=new RectangleF(Coordinate(g,"x",0),Coordinate(g,"y",0),w,h), Color=Integer(g,"color") });
                }
                return p;
            } catch(Exception ex) { error=ex.Message; return null; }
        }

        public List<string> Validate()
        {
            var issues=new List<string>(); string error;
            if(FromJson(ToJson(),out error)==null) { issues.Add(error); return issues; }
            if(!Nodes.Any(n=>n.Type=="source")) issues.Add("There is no Source node.");
            if(!Nodes.Any(n=>n.Type=="output")) issues.Add("There is no Encoder / output node.");
            foreach(var n in Nodes) {
                var t=PipelineTypes.Get(n.Type);
                if(n.Type=="join") {
                    if(!Links.Any(l=>l.To==n.Id)) issues.Add(n.Name+": neither input is connected.");
                } else for(int i=0;i<t.Inputs;i++)
                    if(!Links.Any(l=>l.To==n.Id && l.ToPort==i)) issues.Add(n.Name+": input "+(i+1)+" is not connected.");
            }
            return issues;
        }
    }

'''+s[b:]
# Remove AI and unreviewed executable-code node declarations; retain original non-AI descriptors/indices.
a=s.index('                var seed = T("seedvr2"'); b=s.index('                // outputs',a)
s=s[:a]+'''                var rest = T("restore", "Restoration Studio", "Engines", CFf, "Conventional restoration; execution pending.");
                rest.Engine = true;
                rest.Add(TParam.Pick("src", "Source", 1, Restoration.SourceNames.Skip(1).Take(7).ToArray())).Add(TParam.Pick("str", "Strength", 1, "Light", "Balanced", "Strong")).Add(TParam.Bool("stab", "Stabilise"));
'''+s[b:]
s=s.replace("spectral denoise / RNNoise","spectral denoise").replace('"FFmpeg spectral (afftdn)", "RNNoise"','"FFmpeg spectral (afftdn)"')
a=s.index("        public const string PythonTemplate");b=s.index("        /// One-line description",a);s=s[:a]+s[b:]
s="\n".join(line for line in s.split("\n") if not any(('case "'+k+'":') in line for k in ("seedvr2","aidenoise","customai","rife")))
# Catalogue descriptions must not imply an executable pipeline yet.
s=s.replace("QTGMC deinterlacing (VapourSynth). bwdif when QTGMC is not installed.","QTGMC deinterlacing (VapourSynth); execution pending.")
s=s.replace("            switch (n.Type)\n", "            switch (n.Type)\n",1)
# Safe summary even when edited numeric values or empty collections are encountered.
s=rep(s,'public static string Summary(PNode n)\n        {','public static string Summary(PNode n)\n        {\n            try {')
s=rep(s,'            }\n        }\n    }\n\n', '            }\n        }\n    }\n\n') if False else s
a=s.rfind("        }\n    }")
s=s[:a]+'''            } catch { return "Invalid settings"; }
'''+s[a:]
s+='''    public static class PipelineTemplates
    {
        public static List<Pipeline> Templates()
        {
            var r=new List<Pipeline>();
            var p=new Pipeline { Name="Conventional cleanup", Description="Edit-only: source, denoise, scale and output." };
            var a=p.Add("source",60,60); var b=p.Add("denoise",60,170); var c=p.Add("scale",60,280); var d=p.Add("output",60,390);
            p.Link(a,b); p.Link(b,c); p.Link(c,d); r.Add(p);
            p=new Pipeline { Name="Conditional deinterlace", Description="Edit-only: select a branch according to the source field order." };
            a=p.Add("source",160,60); b=p.Add("condition",160,170,"prop","4","op","4","value","1");
            c=p.Add("deint",40,280); d=p.Add("join",160,390); var e=p.Add("output",160,500);
            p.Link(a,b);p.Link(b,c,0);p.Link(c,d,0,0);p.Link(b,d,1,1);p.Link(d,e);r.Add(p);
            return r;
        }
    }
}
'''
write("src/PipelineModel.cs",s)
s=read("EditorForms.cs","2fb5fad8acdb18210a3014e0779729fe5ebd6571ae4f7feb5f7b3ff8b457a924")
# Keep upstream small input dialog; no external editor dependencies.
write("src/PipelineInputBox.cs",s[:s.index("namespace FFmpegForge")]+ "namespace FFmpegForge\n{\n"+s[s.index("    public static class InputBox"):].replace("AppInfo.Name",'"FFmpeg Forge Lite"'))
s=read("PipelineStudio.cs","9dfb74d415982f52ddc94430dc725a558c82cf2ab602567a981dfdd41d35fbcd")
s=s[:s.index("        // ------------------------------------------------------------------ run")]+"    }\n}\n"
s=s.replace("AppInfo.Name",'"FFmpeg Forge Lite"').replace("PipelineRunner.Templates()","PipelineTemplates.Templates()").replace("new PipelineRunner(P).Validate()","P.Validate()")
s=s.replace("new ComboBox {","new DarkCombo {").replace("new NumericUpDown {","new DarkNumeric {")
s=s.replace('readonly IToolHost host;', 'readonly IToolHost host;')
a=s.index('            tb("Clear cache"');b=s.index('            canvas = ',a)
s=s[:a]+'''            tb("Copy JSON", () => { Clipboard.SetText(P.ToJson()); Log("Pipeline copied."); });

'''+s[b:]
s=s.replace('            tb("Community ▾", () => CommunityMenu());','')
a=s.index('        void CommunityMenu()');b=s.index('        void AddMenu(',a);s=s[:a]+s[b:]
a=s.index('            if (n.Type == "python")');b=s.index('            inspector.ResumeLayout();',a);s=s[:a]+s[b:]
s=rep(s,'            if (n.Int("src", 0) < 4 && MainForm.Instance != null) { var mg = MainForm.Instance.GradeSnapshot(n.Int("src", 0)); if (mg != null && n.Get("grade") == "") g = mg; }','')
s=rep(s,'            Log("Forge Pipeline Studio — every engine of FFmpeg Forge as nodes. Templates ▾ for ready-made pipelines, right-click the canvas to add nodes.");','            Log("Pipeline Studio — editor only. Execution is not enabled in this candidate.");')
s=rep(s,'            Log("FFmpeg nodes are merged into one pass; engine nodes (◆) write a lossless intermediate that is cached and reused while nothing upstream changes.");','            Log("Open, edit, validate and save conventional .forgepipe graphs. Unsupported nodes are rejected.");')
s=rep(s,'base.OnHandleCreated(e); DarkTitle.Apply(Handle);','base.OnHandleCreated(e); DarkTitle.Apply(Handle); DarkNativeScroll.Attach(this);')
s=rep(s,'                string e; var p = Pipeline.FromJson(File.ReadAllText(f), out e);','                if (new FileInfo(f).Length > 1048576) { Log("Pipeline exceeds 1 MiB."); return; }\n                string e; var p = Pipeline.FromJson(File.ReadAllText(f), out e);')
s=rep(s,'            inspector.Controls.Clear();','            while (inspector.Controls.Count > 0) inspector.Controls[0].Dispose();')
s=rep(s,'            Snapshot();\n            var map = new Dictionary<int, int>();','            if (P.Nodes.Count + SelNodes.Count() > 128) { Log("Node limit reached."); return; }\n            Snapshot();\n            var map = new Dictionary<int, int>();')
s=s.replace('Snapshot(); var n = P.Add(tt.Key, at.X, at.Y);','if (P.Nodes.Count >= 128) { Log("Node limit reached."); return; } Snapshot(); var n = P.Add(tt.Key, at.X, at.Y);')
s=rep(s,'            var prev = lastSelected;','            var prev = lastSelected;\n            if (prev != null && !P.Nodes.Contains(prev)) return;')
s=rep(s,'            canvas.Edited += (s, e) => { Snapshot(); };','            canvas.Edited += (s, e) => { };')
# Snapshot before edits, not after. Upstream snapshots after drag and undo is ineffective.
s=rep(s,'public event EventHandler SelectionChanged, Edited;','public event EventHandler SelectionChanged, Edited, Editing;')
s=rep(s,'            if (e.Button == MouseButtons.Right) { drag = "rpan"; return; }','            if (e.Button == MouseButtons.Right) { drag = "rpan"; return; }\n            if (Editing != null) Editing(this, EventArgs.Empty);')
s=rep(s,'            canvas.Edited += (s, e) => { };','            canvas.Editing += (s, e) => Snapshot();')
s=rep(s,'if (!string.IsNullOrEmpty(t)) { grp.Title = t; Changed();','if (!string.IsNullOrEmpty(t)) { if (Editing != null) Editing(this, EventArgs.Empty); grp.Title = t; Changed();')
s=rep(s,'            string t = InputBox.Show("Group title:", "Group " + (P.Groups.Count + 1));','            if (P.Groups.Count >= 64) { Log("Group limit reached."); return; }\n            string t = InputBox.Show("Group title:", "Group " + (P.Groups.Count + 1));')
s=rep(s,'            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(Theme.S(1480), Theme.S(900)); MinimumSize = new Size(Theme.S(1100), Theme.S(680));','            StartPosition = FormStartPosition.CenterParent; var area = Screen.FromPoint(Cursor.Position).WorkingArea; ClientSize = new Size(Math.Min(Theme.S(1380),area.Width-40),Math.Min(Theme.S(820),area.Height-80)); MinimumSize = new Size(Theme.S(900),Theme.S(560));')
s=rep(s,'void Show(ContextMenuStrip m) { m.Show(Cursor.Position); }','void Show(ContextMenuStrip m) { m.Closed += (sender,e) => m.Dispose(); m.Show(Cursor.Position); }')
s=s.replace('Files to process','Reference files (grade preview)').replace("Several Encoder nodes = several files from one decode.","Several Encoder nodes describe multiple outputs.").replace("◆ = cached intermediate.","◆ = materialisation point.")
write("src/PipelineStudio.cs",s)
p=Path("src/MainForm.cs");s=p.read_text(encoding="utf-8-sig")
s=rep(s,'            m.Items.Add("Forge AutoPilot (diagnostics)…", null, (s, e) =>','''            m.Items.Add("Pipeline Studio (editor only)…", null, (s, e) =>
            {
                if (running) return;
                using (var f = new PipelineStudioForm(null)) f.ShowDialog(this);
            });
            m.Items.Add("Forge AutoPilot (diagnostics)…", null, (s, e) =>''')
write(p,s)
p=Path("build.bat");s=p.read_text(encoding="utf-8-sig")
s=rep(s,"/r:System.Windows.Forms.dll","/r:System.Web.Extensions.dll /r:System.Windows.Forms.dll")
p.write_bytes(s.encode("utf-8"))
print("Pipeline graph model and editor imported, no execution, code nodes, AI nodes or network catalogue.")
