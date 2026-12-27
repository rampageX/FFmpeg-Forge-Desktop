using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace FFmpegForge
{
    /// 4.0 — Live hardware load for the status bar: CPU and RAM (Windows counters), GPU load and video memory
    /// (NVIDIA: nvidia-smi, installed with the driver; other GPUs: the Windows "GPU Engine" / "GPU Adapter Memory"
    /// counters of Windows 10 1709+). Read every 1.5 s on a background thread; nothing is written anywhere.
    public static class HwMonitor
    {
        public static double Cpu = -1, Gpu = -1, VramUsedGb = -1, VramTotalGb = -1, RamUsedGb = -1, RamTotalGb = -1, GpuTemp = -1, GpuPower = -1;      // 5.0: temperature (°C) and power (W) of the first NVIDIA GPU
        public static string GpuName = "";
        static Thread thread;
        static volatile bool stop;

        public static string Text
        {
            get
            {
                var p = new List<string>();
                if (Cpu >= 0) p.Add("CPU " + (int)Math.Round(Cpu) + " %");
                if (Gpu >= 0) p.Add("GPU " + (int)Math.Round(Gpu) + " %");
                if (VramUsedGb >= 0) p.Add("VRAM " + VramUsedGb.ToString("0.0", CultureInfo.InvariantCulture) + (VramTotalGb > 0 ? " / " + VramTotalGb.ToString("0.0", CultureInfo.InvariantCulture) : "") + " GB");
                if (RamUsedGb >= 0) p.Add("RAM " + RamUsedGb.ToString("0.0", CultureInfo.InvariantCulture) + " / " + RamTotalGb.ToString("0", CultureInfo.InvariantCulture) + " GB");
                return string.Join("     ", p.ToArray());
            }
        }

        public static void Start()
        {
            if (thread != null || !AppPaths.IsWindows) return;
            stop = false;
            thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "HwMonitor" };
            thread.Start();
        }

        public static void Stop() { stop = true; }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        public static string NvidiaSmi()
        {
            foreach (var c in new[] { Installers.System32("nvidia-smi.exe"),
                                      Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe") })
                try { if (Path.IsPathRooted(c) && File.Exists(c)) return c; } catch { }
            return null;
        }

        static void Loop()
        {
            PerformanceCounter cpu = null;
            try { cpu = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total"); cpu.NextValue(); }
            catch { try { cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total"); cpu.NextValue(); } catch { cpu = null; } }
            string smi = NvidiaSmi();
            List<PerformanceCounter> gpuEng = null, gpuMem = null;
            DateTime lastEnum = DateTime.MinValue;
            while (!stop)
            {
                Thread.Sleep(1500);
                try { if (cpu != null) Cpu = Math.Min(100, cpu.NextValue()); } catch { cpu = null; Cpu = -1; }
                try
                {
                    var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                    if (GlobalMemoryStatusEx(ref m)) { RamTotalGb = m.ullTotalPhys / 1073741824.0; RamUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0; }
                }
                catch { }
                bool gotGpu = false;
                if (smi != null)
                {
                    try
                    {
                        var psi = new ProcessStartInfo(smi, "--query-gpu=utilization.gpu,memory.used,memory.total,name,temperature.gpu,power.draw --format=csv,noheader,nounits")
                        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                        using (var p = Process.Start(psi))
                        {
                            string o = p.StandardOutput.ReadToEnd();
                            p.WaitForExit(3000);
                            var f = o.Split('\n')[0].Split(',');
                            double u, mu, mt;
                            if (f.Length >= 3 && double.TryParse(f[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out u) &&
                                double.TryParse(f[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out mu) &&
                                double.TryParse(f[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out mt))
                            { Gpu = u; VramUsedGb = mu / 1024.0; VramTotalGb = mt / 1024.0; GpuName = f.Length > 3 ? f[3].Trim() : ""; double tp; GpuTemp = f.Length > 4 && double.TryParse(f[4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out tp) ? tp : -1; GpuPower = f.Length > 5 && double.TryParse(f[5].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out tp) ? tp : -1; gotGpu = true; }
                        }
                    }
                    catch { smi = null; }
                }
                if (!gotGpu)
                {
                    try
                    {
                        if (gpuEng == null || (DateTime.Now - lastEnum).TotalSeconds > 15)
                        {
                            lastEnum = DateTime.Now;
                            gpuEng = new PerformanceCounterCategory("GPU Engine").GetInstanceNames().Where(n => n.Contains("engtype_3D") || n.Contains("engtype_Compute") || n.Contains("engtype_VideoEncode"))
                                         .Select(n => new PerformanceCounter("GPU Engine", "Utilization Percentage", n)).ToList();
                            gpuMem = new PerformanceCounterCategory("GPU Adapter Memory").GetInstanceNames()
                                         .Select(n => new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", n)).ToList();
                            foreach (var c in gpuEng) try { c.NextValue(); } catch { }
                        }
                        double best = 0;
                        foreach (var grp in gpuEng.GroupBy(c => c.InstanceName.Substring(c.InstanceName.IndexOf("engtype_", StringComparison.Ordinal))))
                        {
                            double sum = 0;
                            foreach (var c in grp) try { sum += c.NextValue(); } catch { }
                            best = Math.Max(best, sum);
                        }
                        Gpu = Math.Min(100, best);
                        double mem = 0;
                        foreach (var c in gpuMem) try { mem = Math.Max(mem, c.NextValue()); } catch { }
                        VramUsedGb = mem / 1073741824.0; VramTotalGb = -1;
                    }
                    catch { Gpu = -1; VramUsedGb = -1; }
                }
            }
        }
    }
}
