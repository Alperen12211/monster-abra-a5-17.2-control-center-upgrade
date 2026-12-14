using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace MonsterFan.Core
{
    /// <summary>Bağlı bir monitörün bilgisi. DeviceName, EnumDisplaySettings/ChangeDisplaySettingsEx'in aygıt adıdır (\\.\DISPLAY1).</summary>
    public sealed class MonitorInfo
    {
        public string DeviceName = "";
        public string Name = "";        // EDID'den okunabilir ad; yoksa aygıt adı
        public int Width, Height, Hz;
        public bool Internal, Primary;
        public IntPtr HMonitor;
        public string Path = "";        // \\?\DISPLAY#MODEL#instance#{guid}: WMI eşleştirmesi için
    }

    /// <summary>
    /// Monitör listesi: EnumDisplayMonitors (aygıt adı, çözünürlük) + QueryDisplayConfig/DisplayConfigGetDeviceInfo
    /// (EDID'den okunabilir ad ve dahili/harici bağlantı türü). Yönetici gerekmez.
    /// </summary>
    public static class Displays
    {
        private delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, IntPtr rect, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }
        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFOEX mi);
        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, IntPtr pathBuf, ref uint modes, IntPtr modeBuf, IntPtr topology);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(IntPtr header);

        private const uint QDC_ONLY_ACTIVE_PATHS = 2;
        private const int PathSize = 72, ModeSize = 64;

        /// <summary>Etkin monitörler, ana ekran önce.</summary>
        public static List<MonitorInfo> List()
        {
            var list = new List<MonitorInfo>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, dc, rc, d) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfo(h, ref mi) && !list.Any(x => string.Equals(x.DeviceName, mi.szDevice, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new MonitorInfo
                    {
                        DeviceName = mi.szDevice, HMonitor = h, Primary = (mi.dwFlags & 1) != 0,
                        Width = mi.rcMonitor.R - mi.rcMonitor.L, Height = mi.rcMonitor.B - mi.rcMonitor.T,
                        Hz = RefreshRate.Current(mi.szDevice), Name = mi.szDevice,
                    });
                return true;
            }, IntPtr.Zero);

            try { FillFromDisplayConfig(list); } catch { }
            for (int i = 0; i < list.Count; i++)
                if (list[i].Name == list[i].DeviceName) list[i].Name = list[i].Internal ? "Dahili ekran" : "Ekran " + (i + 1);
            return list.OrderByDescending(m => m.Primary).ThenBy(m => m.DeviceName).ToList();
        }

        /// <summary>Dahili panel (varsa); parlaklık ve profil yenileme hızı bunun üzerine uygulanır.</summary>
        public static MonitorInfo Internal() => List().FirstOrDefault(m => m.Internal);

        private static void FillFromDisplayConfig(List<MonitorInfo> list)
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint np, out uint nm) != 0 || np == 0) return;
            IntPtr paths = Marshal.AllocHGlobal((int)np * PathSize), modes = Marshal.AllocHGlobal((int)Math.Max(nm, 1) * ModeSize);
            try
            {
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return;
                for (int i = 0; i < np; i++)
                {
                    IntPtr p = paths + i * PathSize;
                    string gdi = SourceName(p);
                    var mon = list.FirstOrDefault(m => string.Equals(m.DeviceName, gdi, StringComparison.OrdinalIgnoreCase));
                    if (mon == null) continue;
                    var (friendly, tech, devPath) = TargetName(p);
                    // Dahili: INTERNAL (0x80000000), DISPLAYPORT_EMBEDDED (11), UDI_EMBEDDED (13)
                    bool internalPanel = tech == unchecked((int)0x80000000) || tech == 11 || tech == 13;
                    if (!string.IsNullOrWhiteSpace(friendly)) mon.Name = friendly.Trim();
                    mon.Path = devPath ?? "";
                    mon.Internal = internalPanel;
                }
            }
            finally { Marshal.FreeHGlobal(paths); Marshal.FreeHGlobal(modes); }
        }

        // DISPLAYCONFIG_PATH_INFO: kaynak (adapterId@0, id@8), hedef (adapterId@20, id@28, outputTechnology@36)
        private static string SourceName(IntPtr path)
        {
            const int size = 84;   // başlık 20 + viewGdiDeviceName[32] wchar
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                Header(buf, 1, size, Marshal.ReadInt64(path, 0), Marshal.ReadInt32(path, 8));
                if (DisplayConfigGetDeviceInfo(buf) != 0) return "";
                return Marshal.PtrToStringUni(buf + 20, 32).TrimEnd('\0');
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private static (string friendly, int tech, string devicePath) TargetName(IntPtr path)
        {
            const int size = 420;   // başlık 20 + flags 4 + tech 4 + mfr 2 + prod 2 + connector 4 + friendly[64] + path[128]
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                Header(buf, 2, size, Marshal.ReadInt64(path, 20), Marshal.ReadInt32(path, 28));
                if (DisplayConfigGetDeviceInfo(buf) != 0) return ("", 0, "");
                int tech = Marshal.ReadInt32(buf, 24);
                string friendly = Marshal.PtrToStringUni(buf + 36, 64).TrimEnd('\0');
                string devPath = Marshal.PtrToStringUni(buf + 164, 128).TrimEnd('\0');
                return (friendly, tech, devPath);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private static void Header(IntPtr buf, int type, int size, long luid, int id)
        {
            for (int i = 0; i < size; i += 4) Marshal.WriteInt32(buf, i, 0);
            Marshal.WriteInt32(buf, 0, type);
            Marshal.WriteInt32(buf, 4, size);
            Marshal.WriteInt64(buf, 8, luid);
            Marshal.WriteInt32(buf, 16, id);
        }
    }

    /// <summary>Bir monitörün parlaklık durumu. Supported=false ise ayar yapılamaz.</summary>
    public sealed class BrightnessState
    {
        public bool Supported;
        public int Percent;      // 0..100
        public bool Wmi;         // true: dahili panel (WMI), false: harici monitör (DDC/CI)
    }

    /// <summary>
    /// Parlaklık: dahili panelde WMI (root\wmi WmiMonitorBrightness okuma, WmiMonitorBrightnessMethods.WmiSetBrightness yazma),
    /// harici monitörde DDC/CI (dxva2.dll). İşlemler yavaş olabilir (DDC/CI yüzlerce ms); arka plan iş parçacığından çağır.
    /// </summary>
    public static class Brightness
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
        }
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMon, out uint n);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMon, uint n, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool SetMonitorBrightness(IntPtr h, uint value);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool DestroyPhysicalMonitors(uint n, [In] PHYSICAL_MONITOR[] arr);

        private static readonly object DdcLock = new object();   // DDC/CI tek hat; çağrılar sıraya girer

        public static BrightnessState Read(MonitorInfo m)
        {
            if (m.Internal)
            {
                var w = ReadWmi(m);
                if (w.Supported) return w;
            }
            return ReadDdc(m);
        }

        public static bool Set(MonitorInfo m, int percent)
        {
            percent = Math.Clamp(percent, 0, 100);
            if (m.Internal && SetWmi(m, percent)) return true;
            return SetDdc(m, percent);
        }

        // ---------- WMI (dahili panel) ----------

        private static bool InstanceMatches(string instance, MonitorInfo m)
        {
            // WMI: DISPLAY\DELA0E7\5&2a6d&0&UID8388688_0   —   yol: \\?\DISPLAY#DELA0E7#5&2a6d&0&UID8388688#{guid}
            if (string.IsNullOrEmpty(instance) || string.IsNullOrEmpty(m.Path)) return false;
            var parts = m.Path.Split('#');
            if (parts.Length < 3) return false;
            return instance.StartsWith("DISPLAY\\" + parts[1] + "\\" + parts[2], StringComparison.OrdinalIgnoreCase);
        }

        private static BrightnessState ReadWmi(MonitorInfo m)
        {
            try
            {
                using var s = new ManagementObjectSearcher(new ManagementScope(@"root\wmi"), new ObjectQuery("SELECT * FROM WmiMonitorBrightness"));
                var all = new List<(string inst, int cur)>();
                foreach (ManagementObject o in s.Get())
                    using (o) all.Add((o["InstanceName"] as string, Convert.ToInt32(o["CurrentBrightness"])));
                if (all.Count == 0) return new BrightnessState();
                var pick = all.FirstOrDefault(a => InstanceMatches(a.inst, m));
                if (pick.inst == null) pick = all[0];
                return new BrightnessState { Supported = true, Wmi = true, Percent = Math.Clamp(pick.cur, 0, 100) };
            }
            catch { return new BrightnessState(); }
        }

        private static bool SetWmi(MonitorInfo m, int percent)
        {
            try
            {
                using var s = new ManagementObjectSearcher(new ManagementScope(@"root\wmi"), new ObjectQuery("SELECT * FROM WmiMonitorBrightnessMethods"));
                var objs = new List<ManagementObject>();
                foreach (ManagementObject o in s.Get()) objs.Add(o);
                try
                {
                    if (objs.Count == 0) return false;
                    var pick = objs.FirstOrDefault(o => InstanceMatches(o["InstanceName"] as string, m)) ?? objs[0];
                    // WmiSetBrightness(uint32 Timeout, uint8 Brightness)
                    pick.InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)percent });
                    return true;
                }
                finally { foreach (var o in objs) o.Dispose(); }
            }
            catch { return false; }
        }

        // ---------- DDC/CI (harici monitör) ----------

        private static BrightnessState ReadDdc(MonitorInfo m)
        {
            lock (DdcLock)
            {
                var arr = Open(m, out uint n);
                if (arr == null) return new BrightnessState();
                try
                {
                    if (!GetMonitorBrightness(arr[0].hPhysicalMonitor, out uint min, out uint cur, out uint max) || max <= min)
                        return new BrightnessState();
                    return new BrightnessState { Supported = true, Wmi = false, Percent = (int)Math.Round((cur - min) * 100.0 / (max - min)) };
                }
                finally { DestroyPhysicalMonitors(n, arr); }
            }
        }

        private static bool SetDdc(MonitorInfo m, int percent)
        {
            lock (DdcLock)
            {
                var arr = Open(m, out uint n);
                if (arr == null) return false;
                try
                {
                    var h = arr[0].hPhysicalMonitor;
                    if (!GetMonitorBrightness(h, out uint min, out _, out uint max) || max <= min) return false;
                    return SetMonitorBrightness(h, (uint)Math.Round(min + (max - min) * percent / 100.0));
                }
                finally { DestroyPhysicalMonitors(n, arr); }
            }
        }

        private static PHYSICAL_MONITOR[] Open(MonitorInfo m, out uint n)
        {
            n = 0;
            try
            {
                if (m.HMonitor == IntPtr.Zero) return null;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(m.HMonitor, out n) || n == 0) return null;
                var arr = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(m.HMonitor, n, arr)) return null;
                return arr;
            }
            catch { return null; }
        }
    }
}
