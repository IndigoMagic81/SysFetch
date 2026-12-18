using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace SysFetch
{
    sealed class LiveSnapshot
    {
        public bool Ready;
        public float Cpu = -1, Ram = -1, Gpu = -1, GpuTemp = -1;
        public double RamUsedGB, RamTotalGB, VramUsedGB = -1, VramTotalGB = -1;
        public int Procs;
    }

    sealed class LiveSampler
    {
        volatile LiveSnapshot snap = new LiveSnapshot();
        public LiveSnapshot Snap => snap;

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        public void Start()
        {
            var th = new Thread(Run) { IsBackground = true, Name = "SysFetch sampler", Priority = ThreadPriority.BelowNormal };
            th.Start();
        }

        void Run()
        {
            PerformanceCounter cpu = null;
            try { cpu = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total", true); cpu.NextValue(); }
            catch
            {
                try { cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total", true); cpu.NextValue(); }
                catch { cpu = null; }
            }

            bool nv = Nvml.Init();
            List<PerformanceCounter> eng = null;
            DateTime engAt = DateTime.MinValue;
            int procs = SysInfo.ProcessCount();
            int tick = 0;

            while (true)
            {
                Thread.Sleep(1000);
                tick++;
                var s = new LiveSnapshot { Ready = true };

                try { if (cpu != null) s.Cpu = Math.Max(0f, Math.Min(100f, cpu.NextValue())); } catch { }

                try
                {
                    var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                    if (GlobalMemoryStatusEx(ref m))
                    {
                        s.RamTotalGB = m.ullTotalPhys / 1073741824.0;
                        s.RamUsedGB = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                        s.Ram = (float)(s.RamUsedGB / s.RamTotalGB * 100.0);
                    }
                }
                catch { }

                if (nv && Nvml.Sample(out float util, out float temp, out double used, out double total))
                {
                    s.Gpu = util; s.GpuTemp = temp; s.VramUsedGB = used; s.VramTotalGB = total;
                }
                else
                {
                    try
                    {
                        if (eng == null || (DateTime.UtcNow - engAt).TotalSeconds > 15)
                        {
                            if (eng != null) foreach (var c in eng) c.Dispose();
                            eng = new List<PerformanceCounter>();
                            var cat = new PerformanceCounterCategory("GPU Engine");
                            foreach (var n in cat.GetInstanceNames().Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)))
                            {
                                try { var c = new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true); c.NextValue(); eng.Add(c); } catch { }
                            }
                            engAt = DateTime.UtcNow;
                        }
                        float sum = 0;
                        foreach (var c in eng) { try { sum += c.NextValue(); } catch { } }
                        s.Gpu = Math.Min(100f, sum);
                    }
                    catch { }
                }

                if (tick % 3 == 0) procs = SysInfo.ProcessCount();
                s.Procs = procs;
                snap = s;
            }
        }
    }

    static class Nvml
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string path);
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);
        [StructLayout(LayoutKind.Sequential)] struct Util { public uint gpu, memory; }
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Util u);
        [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong total, free, used; }
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Mem m);

        static IntPtr dev;

        public static bool Init()
        {
            try
            {
                IntPtr h = LoadLibrary("nvml.dll");
                if (h == IntPtr.Zero)
                {
                    string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvml.dll");
                    if (File.Exists(p)) h = LoadLibrary(p);
                }
                if (h == IntPtr.Zero) return false;
                if (nvmlInit_v2() != 0) return false;
                return nvmlDeviceGetHandleByIndex_v2(0, out dev) == 0;
            }
            catch { return false; }
        }

        public static bool Sample(out float util, out float temp, out double usedGB, out double totalGB)
        {
            util = -1; temp = -1; usedGB = -1; totalGB = -1;
            try
            {
                bool any = false;
                if (nvmlDeviceGetUtilizationRates(dev, out var u) == 0) { util = u.gpu; any = true; }
                if (nvmlDeviceGetTemperature(dev, 0, out var t) == 0) temp = t;
                if (nvmlDeviceGetMemoryInfo(dev, out var m) == 0) { usedGB = m.used / 1073741824.0; totalGB = m.total / 1073741824.0; }
                return any;
            }
            catch { return false; }
        }
    }
}
