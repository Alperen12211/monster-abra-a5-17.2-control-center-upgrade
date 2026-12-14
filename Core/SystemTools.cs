using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace MonsterFan.Core
{
    public sealed class BatteryHealth
    {
        public int DesignMWh, FullMWh, Cycles = -1;
        public bool Present => DesignMWh > 0;
        public int HealthPercent => DesignMWh > 0 ? (int)Math.Round(100.0 * FullMWh / DesignMWh) : 0;

        /// <summary>Windows'un ACPI pil sınıflarından (root\wmi) okur; yönetici gerekmez.</summary>
        public static BatteryHealth Read()
        {
            var b = new BatteryHealth
            {
                DesignMWh = (int)WmiFirst("BatteryStaticData", "DesignedCapacity"),
                FullMWh = (int)WmiFirst("BatteryFullChargedCapacity", "FullChargedCapacity"),
                Cycles = (int)WmiFirst("BatteryCycleCount", "CycleCount", -1),
            };
            return b;
        }

        private static long WmiFirst(string cls, string prop, long fallback = 0)
        {
            try
            {
                using var s = new ManagementObjectSearcher(new ManagementScope(@"root\wmi"), new ObjectQuery($"SELECT {prop} FROM {cls}"));
                foreach (ManagementObject o in s.Get())
                    if (o[prop] != null) return Convert.ToInt64(o[prop]);
            }
            catch { }
            return fallback;
        }
    }

    /// <summary>
    /// Windows Precision Touchpad aç/kapa. Clevo da EC kullanmıyor: Windows'un yerleşik Ctrl+Win+F24
    /// kısayolunu gönderiyor ve durumu HKCU\...\PrecisionTouchPad\Status\Enabled'dan okuyor.
    /// </summary>
    public static class Touchpad
    {
        private const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status";

        public static bool? IsEnabled
        {
            get
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key);
                var v = k?.GetValue("Enabled");
                return v == null ? null : Convert.ToInt32(v) != 0;
            }
        }

        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);

        /// <summary>Durum zaten istenen gibiyse hiçbir şey göndermez (kısayol bir aç/kapa anahtarıdır).</summary>
        public static void Set(bool on)
        {
            if (IsEnabled == on) return;
            const byte Ctrl = 17, LWin = 91, F24 = 135;
            const int Up = 2;
            keybd_event(Ctrl, 0, 0, IntPtr.Zero);
            keybd_event(LWin, 0, 0, IntPtr.Zero);
            keybd_event(F24, 0, 0, IntPtr.Zero);
            keybd_event(Ctrl, 0, Up, IntPtr.Zero);
            keybd_event(LWin, 0, Up, IntPtr.Zero);
            keybd_event(F24, 0, Up, IntPtr.Zero);
        }
    }

    /// <summary>
    /// Ekran yenileme hızı (Windows ekran API'si; Clevo'dan bağımsız). Aygıt adı (\.\DISPLAY1) verilirse o monitör,
    /// null verilirse ana ekran işlenir.
    /// </summary>
    public static class RefreshRate
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);
        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, IntPtr pathBuf, ref uint modes, IntPtr modeBuf, IntPtr topology);
        [DllImport("user32.dll")] private static extern int SetDisplayConfig(uint paths, IntPtr pathBuf, uint modes, IntPtr modeBuf, uint flags);

        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int DM_POSITION = 0x20, DM_BITSPERPEL = 0x40000, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;
        private const int CDS_UPDATEREGISTRY = 0x1, CDS_NORESET = 0x10000000;
        private const uint QDC_ONLY_ACTIVE_PATHS = 2;
        private const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20, SDC_APPLY = 0x80, SDC_SAVE_TO_DATABASE = 0x200, SDC_ALLOW_CHANGES = 0x400;
        private const int PathSize = 72, ModeSize = 64;

        private static DEVMODE New() => new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };

        public static int Current(string device = null)
        {
            var dm = New();
            return EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref dm) ? dm.dmDisplayFrequency : 0;
        }

        /// <summary>Mevcut çözünürlükte desteklenen hızlar, küçükten büyüğe.</summary>
        public static int[] Available(string device = null)
        {
            var cur = New();
            if (!EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref cur)) return Array.Empty<int>();
            var list = new SortedSet<int>();
            var dm = New();
            for (int i = 0; EnumDisplaySettings(device, i, ref dm); i++)
            {
                if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmBitsPerPel == cur.dmBitsPerPel && dm.dmDisplayFrequency > 1)
                    list.Add(dm.dmDisplayFrequency);
                dm = New();
            }
            return list.ToArray();
        }

        /// <summary>
        /// Çok ekranlı düzende güvenli Hz değişimi. Yalnız DM_DISPLAYFREQUENCY ile doğrudan uygulamak Windows'un
        /// bütün düzeni kayıttan yeniden kurmasına ve diğer ekranın kapanmasına yol açabiliyordu. Şimdi:
        /// 1) mevcut düzenin anlık görüntüsü alınır, 2) yalnız bu monitörün kaydı (çözünürlük + konum korunarak)
        /// CDS_NORESET ile hazırlanır, 3) tek seferde uygulanır, 4) etkin ekran sayısı azaldıysa eski düzen geri yüklenir.
        /// </summary>
        public static bool Set(int hz, string device = null)
        {
            var dm = New();
            if (!EnumDisplaySettings(device, ENUM_CURRENT_SETTINGS, ref dm)) return false;
            if (dm.dmDisplayFrequency == hz) return true;

            using var snapshot = Topology.Capture();

            dm.dmDisplayFrequency = hz;
            dm.dmFields = DM_DISPLAYFREQUENCY | DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL | DM_POSITION;
            // 1) Yalnız kayda yaz (uygulama yok). 2) Yalnız bu aygıta dinamik uygula.
            // Genel "bekleyenleri uygula" çağrısı yapılmaz: o çağrı bütün düzeni kayıttan yeniden kurup
            // kapalı ekranları açmaya ya da açık olanı kapatmaya çalışabiliyordu.
            if (ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY | CDS_NORESET, IntPtr.Zero) != 0) return false;
            int r = ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, 0, IntPtr.Zero);

            // Düzen değiştiyse (ekran kayboldu ya da kapalı ekran açıldı) eskisine dön.
            if (snapshot != null && Topology.ActiveCount() != snapshot.Active)
            {
                snapshot.Restore();
                return false;
            }
            if (r != 0) return false;

            // Monitör yeni hıza geçerken 1-2 sn kararabilir; gerçek değeri birkaç kez dene.
            for (int i = 0; i < 12; i++)
            {
                if (Current(device) == hz) return true;
                System.Threading.Thread.Sleep(250);
            }
            return false;
        }

        /// <summary>Etkin ekran düzeninin (QueryDisplayConfig) anlık görüntüsü; gerekirse aynen geri yüklenir.</summary>
        private sealed class Topology : IDisposable
        {
            private IntPtr _paths, _modes;
            private uint _np, _nm;
            public int Active => (int)_np;

            public static Topology Capture()
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint np, out uint nm) != 0 || np == 0) return null;
                var t = new Topology { _np = np, _nm = nm };
                t._paths = Marshal.AllocHGlobal((int)np * PathSize);
                t._modes = Marshal.AllocHGlobal((int)Math.Max(nm, 1) * ModeSize);
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref t._np, t._paths, ref t._nm, t._modes, IntPtr.Zero) != 0) { t.Dispose(); return null; }
                return t;
            }

            public static int ActiveCount()
            {
                using var t = Capture();
                return t?.Active ?? 0;
            }

            public void Restore() =>
                SetDisplayConfig(_np, _paths, _nm, _modes, SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES);

            public void Dispose()
            {
                if (_paths != IntPtr.Zero) Marshal.FreeHGlobal(_paths);
                if (_modes != IntPtr.Zero) Marshal.FreeHGlobal(_modes);
                _paths = _modes = IntPtr.Zero;
            }
        }
    }
}
