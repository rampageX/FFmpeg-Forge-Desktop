using System;
using System.IO;
using System.Xml.Serialization;
using System.Windows.Forms;

namespace FFmpegForge
{
    [Serializable]
    public sealed class LabWorkspaceConfig
    {
        public string TempRoot;
        public string OutputRoot;
    }

    public static class LabWorkspaceSettings
    {
        static readonly string ConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FFmpegForge", "EncodingLab", "workspace.xml");
        static string tempRoot = DefaultTempRoot;
        static string outputRoot = DefaultOutputRoot;

        public static string DefaultTempRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FFmpegForge", "EncodingLab", "Temp"); }
        }
        public static string DefaultOutputRoot
        {
            get {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if (string.IsNullOrEmpty(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                return Path.Combine(root, "FFmpeg Forge", "Encoding Lab Results");
            }
        }
        public static string TempRoot { get { return tempRoot; } }
        public static string OutputRoot { get { return outputRoot; } }

        static LabWorkspaceSettings()
        {
            try {
                if (!File.Exists(ConfigPath)) return;
                using (var s = File.OpenRead(ConfigPath)) {
                    var c = (LabWorkspaceConfig)new XmlSerializer(typeof(LabWorkspaceConfig)).Deserialize(s);
                    if (c != null) {
                        if (!string.IsNullOrWhiteSpace(c.TempRoot)) tempRoot = Path.GetFullPath(c.TempRoot);
                        if (!string.IsNullOrWhiteSpace(c.OutputRoot)) outputRoot = Path.GetFullPath(c.OutputRoot);
                    }
                }
            } catch { tempRoot = DefaultTempRoot; outputRoot = DefaultOutputRoot; }
        }

        static string ExistingFolder(string path)
        {
            string p=path;
            while(!string.IsNullOrEmpty(p)&&!Directory.Exists(p)){
                string parent=Path.GetDirectoryName(p);
                if(string.IsNullOrEmpty(parent)||string.Equals(parent,p,StringComparison.OrdinalIgnoreCase))break;
                p=parent;
            }
            if(Directory.Exists(p))return p;
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
        static string Writable(string path, string label)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException(label + " is empty.");
            string full = Path.GetFullPath(path.Trim());
            Directory.CreateDirectory(full);
            string probe = Path.Combine(full, ".forge-write-" + Guid.NewGuid().ToString("N"));
            try { using (var s = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) s.WriteByte(1); }
            finally { try { if (File.Exists(probe)) File.Delete(probe); } catch { } }
            return full;
        }
        public static string PrepareTempRoot(string path)
        {
            return Writable(string.IsNullOrWhiteSpace(path) ? TempRoot : path, "LAB temporary workspace");
        }
        public static string PrepareOutputRoot(string path)
        {
            return Writable(string.IsNullOrWhiteSpace(path) ? OutputRoot : path, "Retained clip folder");
        }
        public static void SetTempRoot(string path)
        {
            string next = PrepareTempRoot(path), old = tempRoot;
            tempRoot = next;
            try { Save(); } catch { tempRoot = old; throw; }
        }
        public static void SetOutputRoot(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Retained clip folder is empty.");
            string next = Path.GetFullPath(path.Trim()), old = outputRoot;
            outputRoot = next;
            try { Save(); } catch { outputRoot = old; throw; }
        }
        static void Save()
        {
            string dir = Path.GetDirectoryName(ConfigPath);
            Directory.CreateDirectory(dir);
            string temp = ConfigPath + ".tmp";
            using (var s = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                new XmlSerializer(typeof(LabWorkspaceConfig)).Serialize(s, new LabWorkspaceConfig { TempRoot = tempRoot, OutputRoot = outputRoot });
            if (File.Exists(ConfigPath)) File.Replace(temp, ConfigPath, null); else File.Move(temp, ConfigPath);
        }
        public static bool BrowseTempRoot(IWin32Window owner)
        {
            using (var d = new FolderBrowserDialog {
                Description = "Select the dedicated Encoding Lab working folder. Production encoding is unaffected.",
                SelectedPath = ExistingFolder(TempRoot),
                ShowNewFolderButton = true
            }) {
                if (d.ShowDialog(owner) != DialogResult.OK) return false;
                SetTempRoot(d.SelectedPath);
                return true;
            }
        }
        public static bool BrowseOutputRoot(IWin32Window owner)
        {
            using (var d = new FolderBrowserDialog {
                Description = "Select where retained Encoding Lab test clips are stored.",
                SelectedPath = ExistingFolder(OutputRoot),
                ShowNewFolderButton = true
            }) {
                if (d.ShowDialog(owner) != DialogResult.OK) return false;
                SetOutputRoot(d.SelectedPath);
                return true;
            }
        }
    }
}