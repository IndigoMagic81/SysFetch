using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SysFetch
{
    enum Sty { Value, Sub, Accent }

    sealed class Seg
    {
        public string Text; public Sty Style;
        public Seg(string t, Sty s) { Text = t; Style = s; }
    }

    sealed class Line
    {
        public List<Seg> Segs = new List<Seg>();
        public Line(params Seg[] s) { Segs.AddRange(s); }
        public string Plain => string.Concat(Segs.Select(x => x.Text));
    }

    sealed class Row
    {
        public string Label;
        public List<Line> Lines = new List<Line>();
        public Row(string l) { Label = l; }
        public Row V(string t) { if (!string.IsNullOrWhiteSpace(t)) Lines.Add(new Line(new Seg(t, Sty.Value))); return this; }
        public Row S(string t) { if (!string.IsNullOrWhiteSpace(t)) Lines.Add(new Line(new Seg(t, Sty.Sub))); return this; }
        public Row Add(Line l) { Lines.Add(l); return this; }
    }

    static class SysInfo
    {
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static List<Row> Collect()
        {
            var rows = new List<Row>();
            void Try(string label, Func<Row> f)
            {
                Row r;
                try { r = f(); } catch { r = null; }
                if (r == null || r.Lines.Count == 0) r = new Row(label).S("unavailable");
                rows.Add(r);
            }
            Try("OS", Os);
            Try("Board", Board);
            Try("BIOS", Bios);
            Try("CPU", Cpu);
            Try("GPU", Gpu);
            Try("Memory", Memory);
            Try("Disk", Disk);
            Try("Network", Network);
            return rows;
        }

        // ---------- WMI helpers ----------
        static List<ManagementBaseObject> Wmi(string query, string ns = @"root\CIMV2")
        {
            try
            {
                using (var s = new ManagementObjectSearcher(ns, query))
                    return s.Get().Cast<ManagementBaseObject>().ToList();
            }
            catch { return new List<ManagementBaseObject>(); }
        }

        static string Str(ManagementBaseObject mo, string p)
        {
            try { return mo?[p]?.ToString()?.Trim() ?? ""; } catch { return ""; }
        }

        static ulong U(ManagementBaseObject mo, string p)
        {
            try { var v = mo?[p]; return v == null ? 0 : Convert.ToUInt64(v, Inv); } catch { return 0; }
        }

        static string Clean(string s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();

        static string Vendor(string m)
        {
            var l = (m ?? "").ToLowerInvariant();
            if (l.Contains("asus")) return "ASUS";
            if (l.Contains("micro-star") || l.StartsWith("msi")) return "MSI";
            if (l.Contains("gigabyte")) return "Gigabyte";
            if (l.Contains("asrock")) return "ASRock";
            if (l.Contains("american megatrends")) return "AMI";
            if (l.Contains("phoenix")) return "Phoenix";
            if (l.Contains("insyde")) return "Insyde";
            if (l.Contains("biostar")) return "Biostar";
            if (l.Contains("dell")) return "Dell";
            if (l.Contains("lenovo")) return "Lenovo";
            if (l.Contains("hewlett") || l == "hp") return "HP";
            return Regex.Replace(m ?? "", @"[\s,]*(Inc\.?|Co\.?,?\s*Ltd\.?|Ltd\.?|Corporation|Corp\.?|LLC\.?|International)\s*$", "", RegexOptions.IgnoreCase).Trim();
        }

        // ---------- Sections ----------
        static Row Os()
        {
            var mo = Wmi("SELECT Caption FROM Win32_OperatingSystem").FirstOrDefault();
            string cap = Regex.Replace(Str(mo, "Caption"), @"^Microsoft\s+", "");
            if (cap == "") cap = "Windows";
            string sub = "";
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                if (k != null)
                {
                    string ver = (k.GetValue("DisplayVersion") ?? k.GetValue("ReleaseId") ?? "").ToString();
                    string build = (k.GetValue("CurrentBuild") ?? k.GetValue("CurrentBuildNumber") ?? "").ToString();
                    object ubr = k.GetValue("UBR");
                    if (build != "") build += ubr != null ? "." + Convert.ToInt64(ubr, Inv) : "";
                    sub = (ver + (build != "" ? $" (build {build})" : "")).Trim();
                }
            }
            return new Row("OS").V(cap).S(sub);
        }

        static Row Board()
        {
            var mo = Wmi("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
            return new Row("Board").V(Clean(Vendor(Str(mo, "Manufacturer")) + " " + Str(mo, "Product")));
        }

        static Row Bios()
        {
            var mo = Wmi("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
            string date = Str(mo, "ReleaseDate");
            if (date.Length >= 8 && DateTime.TryParseExact(date.Substring(0, 8), "yyyyMMdd", Inv, DateTimeStyles.None, out var d))
                date = d.ToString("MM/dd/yyyy", Inv);
            else date = "";
            return new Row("BIOS").V(Clean(Vendor(Str(mo, "Manufacturer")) + " " + Str(mo, "SMBIOSBIOSVersion"))).S(date);
        }

        static Row Cpu()
        {
            var cpus = Wmi("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, SocketDesignation FROM Win32_Processor");
            if (cpus.Count == 0) return null;
            var mo = cpus[0];
            string name = Clean(Str(mo, "Name"));
            name = Regex.Replace(name, @"\((R|TM)\)|®|™", "", RegexOptions.IgnoreCase);
            name = Regex.Replace(name, @"\s+\d+-Core Processor\s*$", "", RegexOptions.IgnoreCase);
            name = Regex.Replace(name, @"\s+(CPU\s+)?@\s*[\d.]+\s*GHz\s*$", "", RegexOptions.IgnoreCase);
            name = Regex.Replace(name, @"\s+Processor\s*$", "", RegexOptions.IgnoreCase);
            name = Clean(name);
            ulong cores = (ulong)cpus.Sum(c => (long)U(c, "NumberOfCores"));
            ulong threads = (ulong)cpus.Sum(c => (long)U(c, "NumberOfLogicalProcessors"));
            string sock = Str(mo, "SocketDesignation");
            string sub = $"{cores}C/{threads}T";
            if (Regex.IsMatch(sock, @"^(AM\d|FM\d|LGA|sTR|SP\d|TR\d|BGA)", RegexOptions.IgnoreCase)) sub += " · " + sock;
            if (cpus.Count > 1) name = cpus.Count + "× " + name;
            return new Row("CPU").V(name).S(sub);
        }

        static Dictionary<string, ulong> VramFromRegistry()
        {
            var map = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return map;
                    foreach (var sk in cls.GetSubKeyNames())
                    {
                        if (!Regex.IsMatch(sk, @"^\d{4}$")) continue;
                        try
                        {
                            using (var k = cls.OpenSubKey(sk))
                            {
                                if (k == null) continue;
                                string desc = (k.GetValue("DriverDesc") ?? "").ToString();
                                if (desc == "") continue;
                                ulong v = ToU64(k.GetValue("HardwareInformation.qwMemorySize"));
                                if (v == 0) v = ToU64(k.GetValue("HardwareInformation.MemorySize"));
                                if (v > 0 && (!map.ContainsKey(desc) || map[desc] < v)) map[desc] = v;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return map;
        }

        static ulong ToU64(object v)
        {
            switch (v)
            {
                case long l: return (ulong)l;
                case int i: return (uint)i;
                case byte[] b when b.Length >= 8: return BitConverter.ToUInt64(b, 0);
                case byte[] b when b.Length >= 4: return BitConverter.ToUInt32(b, 0);
                default: return 0;
            }
        }

        static string Bytes2(ulong v)
        {
            if (v >= 1UL << 30) return Math.Round(v / 1073741824.0).ToString("0", Inv) + " GB";
            return (v / 1048576).ToString(Inv) + " MB";
        }

        static string NvidiaVersion(string drv)
        {
            var p = drv.Split('.');
            if (p.Length != 4) return drv;
            string d = p[2] + p[3];
            if (d.Length < 5) return drv;
            d = d.Substring(d.Length - 5);
            return d.Substring(0, 3) + "." + d.Substring(3);
        }

        static Row Gpu()
        {
            var vram = VramFromRegistry();
            var list = new List<(string name, ulong mem, string drv)>();
            foreach (var mo in Wmi("SELECT Name, DriverVersion, AdapterRAM, PNPDeviceID FROM Win32_VideoController"))
            {
                string name = Clean(Str(mo, "Name"));
                if (name == "") continue;
                string pnp = Str(mo, "PNPDeviceID");
                if (pnp.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) || pnp.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase)) continue;
                ulong mem = vram.TryGetValue(name, out var m) ? m : U(mo, "AdapterRAM");
                string drv = Str(mo, "DriverVersion");
                if (name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) drv = NvidiaVersion(drv);
                list.Add((name, mem, drv));
            }
            if (list.Count > 1) list.RemoveAll(g => g.name.IndexOf("Microsoft Basic", StringComparison.OrdinalIgnoreCase) >= 0);
            var row = new Row("GPU");
            foreach (var g in list.OrderByDescending(g => g.mem))
            {
                row.V(g.name);
                var parts = new List<string>();
                if (g.mem > 0) parts.Add(Bytes2(g.mem));
                if (g.drv != "") parts.Add(g.drv);
                row.S(string.Join(" · ", parts));
            }
            return row;
        }

        static string RamType(ulong smbios)
        {
            switch (smbios)
            {
                case 34: return "DDR5";
                case 35: return "LPDDR5";
                case 26: return "DDR4";
                case 30: return "LPDDR4";
                case 24: return "DDR3";
                case 29: return "LPDDR3";
                default: return "";
            }
        }

        static string RamVendor(string m)
        {
            var l = (m ?? "").ToLowerInvariant().Trim();
            if (l.Contains("g skill") || l.Contains("g.skill") || l.Contains("gskill") || l.StartsWith("04cd")) return "G.Skill";
            if (l.Contains("kingston") || l.StartsWith("0198")) return "Kingston";
            if (l.Contains("corsair") || l.StartsWith("029e")) return "Corsair";
            if (l.Contains("samsung") || l.StartsWith("ce00") || l == "80ce") return "Samsung";
            if (l.Contains("hynix") || l.StartsWith("ad00") || l == "80ad") return "SK Hynix";
            if (l.Contains("micron") || l.StartsWith("2c00") || l == "802c") return "Micron";
            if (l.Contains("crucial") || l == "859b") return "Crucial";
            if (l.Contains("team") || l == "04ef") return "TeamGroup";
            if (l.Contains("patriot")) return "Patriot";
            if (l.Contains("adata") || l == "04cb") return "ADATA";
            return Clean(m);
        }

        static string Slot(string loc, string bank)
        {
            string L = (loc ?? "").ToUpperInvariant(), B = (bank ?? "").ToUpperInvariant();
            var m = Regex.Match(L, @"(?<![A-Z])([A-H])(\d)\b");
            if (m.Success) return m.Groups[1].Value + m.Groups[2].Value;
            m = Regex.Match(L.Replace("_", " ").Replace("-", " "), @"\b([A-H])(\d)\b");
            if (m.Success) return m.Groups[1].Value + m.Groups[2].Value;
            var ch = Regex.Match(L + " " + B, @"CHANNEL\s*([A-H])");
            var num = Regex.Match(L, @"(\d+)\s*$");
            if (ch.Success && num.Success) return ch.Groups[1].Value + num.Groups[1].Value;
            return Clean(loc);
        }

        static Row Memory()
        {
            var sticks = Wmi("SELECT Capacity, ConfiguredClockSpeed, Speed, SMBIOSMemoryType, Manufacturer, PartNumber, DeviceLocator, BankLabel FROM Win32_PhysicalMemory");
            if (sticks.Count == 0) return null;
            ulong total = (ulong)sticks.Sum(s => (decimal)U(s, "Capacity"));
            string type = RamType(U(sticks[0], "SMBIOSMemoryType"));
            ulong speed = U(sticks[0], "ConfiguredClockSpeed");
            if (speed == 0) speed = U(sticks[0], "Speed");
            string head = Bytes2(total) + (type != "" ? " " + type : "") + (speed > 0 ? $" @ {speed} MT/s" : "");
            var row = new Row("Memory").V(head);

            ulong slots = 0;
            foreach (var a in Wmi("SELECT MemoryDevices, Use FROM Win32_PhysicalMemoryArray"))
            {
                ulong use = U(a, "Use");
                if (use == 3 || use == 0) slots += U(a, "MemoryDevices");
            }
            if (slots >= (ulong)sticks.Count) row.S($"{sticks.Count}/{slots} slots");

            foreach (var s in sticks.Select(s => new { s, slot = Slot(Str(s, "DeviceLocator"), Str(s, "BankLabel")) }).OrderBy(x => x.slot))
            {
                row.Add(new Line(new Seg(s.slot, Sty.Accent), new Seg("  " + Bytes2(U(s.s, "Capacity")), Sty.Value)));
                row.S(Clean(RamVendor(Str(s.s, "Manufacturer")) + " " + Str(s.s, "PartNumber")));
            }
            return row;
        }

        static string DiskSize(ulong b)
        {
            double tb = b / 1e12;
            if (tb >= 0.995)
            {
                double r = Math.Round(tb, 1);
                return (Math.Abs(r - Math.Round(r)) < 0.001 ? r.ToString("0", Inv) : r.ToString("0.0", Inv)) + " TB";
            }
            return Math.Round(b / 1e9).ToString("0", Inv) + " GB";
        }

        static Row Disk()
        {
            var row = new Row("Disk");
            var pd = Wmi("SELECT DeviceId, FriendlyName, Size, MediaType, BusType FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage");
            if (pd.Count > 0)
            {
                foreach (var d in pd.OrderBy(d => int.TryParse(Str(d, "DeviceId"), out var n) ? n : 999))
                {
                    ulong bus = U(d, "BusType"), media = U(d, "MediaType");
                    if (bus == 15) continue; // file-backed virtual
                    string busS = bus == 17 ? "NVMe" : bus == 11 ? "SATA" : bus == 7 ? "USB" : bus == 10 ? "SAS" : bus == 8 ? "RAID" : bus == 3 ? "ATA" : bus == 12 ? "SD" : "";
                    string medS = media == 3 ? "HDD" : media == 4 ? "SSD" : "";
                    string kind = busS == "NVMe" ? "NVMe" : Clean(busS + " " + medS);
                    row.V(Clean(Str(d, "FriendlyName")));
                    row.S(DiskSize(U(d, "Size")) + (kind != "" ? " · " + kind : ""));
                }
            }
            else
            {
                foreach (var d in Wmi("SELECT Model, Size, InterfaceType, Index FROM Win32_DiskDrive").OrderBy(d => U(d, "Index")))
                {
                    row.V(Clean(Str(d, "Model")));
                    string it = Str(d, "InterfaceType");
                    row.S(DiskSize(U(d, "Size")) + (it != "" ? " · " + it : ""));
                }
            }
            return row;
        }

        static string LinkSpeed(long bps)
        {
            if (bps <= 0) return "";
            if (bps >= 1_000_000_000) return (bps / 1e9).ToString("0.#", Inv) + " Gbps";
            return (bps / 1e6).ToString("0", Inv) + " Mbps";
        }

        static Row Network()
        {
            var cands = new List<(NetworkInterface nic, string ip, bool gw, bool virt)>();
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up) continue;
                if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                IPInterfaceProperties p;
                try { p = n.GetIPProperties(); } catch { continue; }
                var ip = p.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address?.ToString();
                if (ip == null) continue;
                bool gw = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && g.Address.ToString() != "0.0.0.0");
                bool virt = Regex.IsMatch(n.Description + " " + n.Name, @"Hyper-V|VirtualBox|VMware|vEthernet|TAP-|Npcap|WSL|Bluetooth|Loopback|ZeroTier|Tailscale|WireGuard", RegexOptions.IgnoreCase);
                cands.Add((n, ip, gw, virt));
            }
            var best = cands.OrderByDescending(c => c.gw).ThenBy(c => c.virt).FirstOrDefault();
            if (best.nic == null) return new Row("Network").V("Disconnected");
            string spd = "";
            try { spd = LinkSpeed(best.nic.Speed); } catch { }
            return new Row("Network").V(Clean(best.nic.Description)).S(spd != "" ? spd + " · " + best.ip : best.ip);
        }

        // ---------- Dynamic ----------
        public static string Uptime()
        {
            TimeSpan t;
            try { t = TimeSpan.FromMilliseconds(GetTickCount64()); }
            catch { t = TimeSpan.FromMilliseconds((uint)Environment.TickCount); }
            var parts = new List<string>();
            string P(int n, string w) => n + " " + w + (n == 1 ? "" : "s");
            if (t.Days > 0) parts.Add(P(t.Days, "day"));
            if (t.Hours > 0) parts.Add(P(t.Hours, "hour"));
            parts.Add(P(t.Minutes, "min"));
            return string.Join(", ", parts);
        }

        public static int ProcessCount()
        {
            try
            {
                var ps = Process.GetProcesses();
                int n = ps.Length;
                foreach (var p in ps) p.Dispose();
                return n;
            }
            catch { return 0; }
        }
    }
}
