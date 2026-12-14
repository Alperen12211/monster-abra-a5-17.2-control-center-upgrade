using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MonsterFan.Core
{
    /// <summary>Bir andaki sistem ölçümü. Null/negatif alanlar "bu bilgi yok" demektir.</summary>
    public sealed class MonitorSnapshot
    {
        public double Cpu;                 // 0..100
        public double[] Cores = Array.Empty<double>();
        public double ClockMHz;            // 0 = bilinmiyor
        public double RamUsedGb, RamTotalGb;
        public double RamPercent;
        public double Gpu = -1;            // -1 = sayaç yok
        public double VramUsedGb = -1, VramTotalGb;
        public double DiskRead, DiskWrite; // bayt/sn
        public double NetDown, NetUp;      // bayt/sn
    }

    /// <summary>
    /// Canlı ölçümler. Yalnızca Windows'un kendi sayaçları: CPU için çekirdek zamanları, RAM için GlobalMemoryStatusEx,
    /// geri kalanı performans sayaçları (GPU Engine / GPU Adapter Memory / PhysicalDisk / Network Interface).
    /// Sample() bloklayıcıdır; arka plan iş parçacığından çağrılmalı. Yönetici gerekmez.
    /// </summary>
    public sealed class SystemMonitor : IDisposable
    {
        // ---- CPU çekirdek zamanları ----
        [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
        private const int SystemProcessorPerformanceInformation = 8;
        private const int CoreStructSize = 48;   // 5 x long + 2 x uint
        private readonly int _coreCount = Environment.ProcessorCount;
        private long[] _prevIdle, _prevTotal;

        // ---- RAM ----
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        public static (double usedGb, double totalGb) Ram()
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref m)) return (0, 0);
            return ((m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0, m.ullTotalPhys / 1073741824.0);
        }

        // ---- Sayaçlar ----
        private PerformanceCounter _perf, _freq, _diskR, _diskW;
        private bool _countersTried;
        private List<(PerformanceCounter rx, PerformanceCounter tx)> _nics = new List<(PerformanceCounter, PerformanceCounter)>();
        private DateTime _nicScan = DateTime.MinValue;

        private bool _gpuOk = true;
        private readonly Dictionary<string, CounterSample> _gpuPrev = new Dictionary<string, CounterSample>();
        private double _vramTotalGb = -1;

        /// <summary>Sayfa gizlenince çağrılır: bir sonraki açılışta eski örneklerle ortalama alınmasın.</summary>
        public void Reset()
        {
            lock (_lock)
            {
                _prevIdle = null;
                _prevTotal = null;
                _gpuPrev.Clear();
            }
        }

        // Sample (arka plan), Reset (arayüz) ve Dispose (kapanış) farklı iş parçacıklarından gelir; hepsi bu kilitle sıralanır.
        private readonly object _lock = new object();
        private bool _disposed;

        public MonitorSnapshot Sample()
        {
            lock (_lock)
            {
                if (_disposed) return new MonitorSnapshot();
                return SampleLocked();
            }
        }

        private MonitorSnapshot SampleLocked()
        {
            var s = new MonitorSnapshot();
            SampleCpu(s);
            (s.RamUsedGb, s.RamTotalGb) = Ram();
            s.RamPercent = s.RamTotalGb > 0 ? s.RamUsedGb / s.RamTotalGb * 100 : 0;
            EnsureCounters();
            s.ClockMHz = Clock();
            try { s.DiskRead = _diskR?.NextValue() ?? 0; s.DiskWrite = _diskW?.NextValue() ?? 0; } catch { }
            SampleNet(s);
            SampleGpu(s);
            return s;
        }

        private void SampleCpu(MonitorSnapshot s)
        {
            int n = _coreCount;
            IntPtr buf = Marshal.AllocHGlobal(n * CoreStructSize);
            try
            {
                if (NtQuerySystemInformation(SystemProcessorPerformanceInformation, buf, n * CoreStructSize, out _) != 0) return;
                var idle = new long[n];
                var total = new long[n];
                for (int i = 0; i < n; i++)
                {
                    long id = Marshal.ReadInt64(buf, i * CoreStructSize);
                    long kernel = Marshal.ReadInt64(buf, i * CoreStructSize + 8);
                    long user = Marshal.ReadInt64(buf, i * CoreStructSize + 16);
                    idle[i] = id;
                    total[i] = kernel + user;   // çekirdek zamanı boşta süresini de içerir
                }
                if (_prevIdle != null && _prevIdle.Length == n)
                {
                    var cores = new double[n];
                    double sumIdle = 0, sumTotal = 0;
                    for (int i = 0; i < n; i++)
                    {
                        double dt = total[i] - _prevTotal[i], di = idle[i] - _prevIdle[i];
                        cores[i] = dt > 0 ? Math.Clamp((dt - di) / dt * 100, 0, 100) : 0;
                        sumIdle += di; sumTotal += dt;
                    }
                    s.Cores = cores;
                    s.Cpu = sumTotal > 0 ? Math.Clamp((sumTotal - sumIdle) / sumTotal * 100, 0, 100) : 0;
                }
                else s.Cores = new double[n];
                _prevIdle = idle;
                _prevTotal = total;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private void EnsureCounters()
        {
            if (_countersTried) return;
            _countersTried = true;
            _perf = Make("Processor Information", "% Processor Performance", "_Total");
            _freq = Make("Processor Information", "Processor Frequency", "_Total");
            _diskR = Make("PhysicalDisk", "Disk Read Bytes/sec", "_Total");
            _diskW = Make("PhysicalDisk", "Disk Write Bytes/sec", "_Total");
            // İlk NextValue 0 döner; ısıtma için bir kez oku.
            foreach (var c in new[] { _perf, _freq, _diskR, _diskW }) { try { c?.NextValue(); } catch { } }
        }

        private static PerformanceCounter Make(string cat, string name, string inst)
        {
            try { return new PerformanceCounter(cat, name, inst, true); } catch { return null; }
        }

        /// <summary>Gerçek saat hızı = taban hız x "% Processor Performance" (Görev Yöneticisi'yle aynı yöntem).</summary>
        private double Clock()
        {
            try
            {
                if (_perf != null && _freq != null)
                {
                    double mhz = _freq.NextValue() * _perf.NextValue() / 100.0;
                    if (mhz > 100) return mhz;
                }
            }
            catch { }
            return PowerClock();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESSOR_POWER_INFORMATION { public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState; }
        [DllImport("powrprof.dll")] private static extern int CallNtPowerInformation(int level, IntPtr inBuf, int inLen, IntPtr outBuf, int outLen);

        private double PowerClock()
        {
            int size = Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>();
            IntPtr buf = Marshal.AllocHGlobal(size * _coreCount);
            try
            {
                if (CallNtPowerInformation(11, IntPtr.Zero, 0, buf, size * _coreCount) != 0) return 0;
                double sum = 0;
                for (int i = 0; i < _coreCount; i++)
                    sum += Marshal.PtrToStructure<PROCESSOR_POWER_INFORMATION>(buf + i * size).CurrentMhz;
                return sum / _coreCount;
            }
            catch { return 0; }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private void SampleNet(MonitorSnapshot s)
        {
            try
            {
                if (DateTime.Now - _nicScan > TimeSpan.FromSeconds(30))
                {
                    _nicScan = DateTime.Now;
                    foreach (var (rx, tx) in _nics) { rx.Dispose(); tx.Dispose(); }
                    var list = new List<(PerformanceCounter, PerformanceCounter)>();
                    foreach (var name in new PerformanceCounterCategory("Network Interface").GetInstanceNames())
                    {
                        string l = name.ToLowerInvariant();
                        if (l.Contains("loopback") || l.Contains("isatap") || l.Contains("teredo") || l.Contains("pseudo")) continue;
                        var rx = Make("Network Interface", "Bytes Received/sec", name);
                        var tx = Make("Network Interface", "Bytes Sent/sec", name);
                        if (rx != null && tx != null) { rx.NextValue(); tx.NextValue(); list.Add((rx, tx)); }
                    }
                    _nics = list;
                }
                foreach (var (rx, tx) in _nics) { s.NetDown += rx.NextValue(); s.NetUp += tx.NextValue(); }
            }
            catch { }
        }

        /// <summary>GPU kullanımı: "GPU Engine" örneklerini (süreç x motor) motor türüne göre topla, en yoğun olanı al (Görev Yöneticisi gibi).</summary>
        private void SampleGpu(MonitorSnapshot s)
        {
            if (!_gpuOk) return;
            try
            {
                if (!PerformanceCounterCategory.Exists("GPU Engine")) { _gpuOk = false; return; }
                var data = new PerformanceCounterCategory("GPU Engine").ReadCategory();
                if (!data.Contains("Utilization Percentage")) { _gpuOk = false; return; }

                var sums = new Dictionary<string, double>();
                var seen = new HashSet<string>();
                foreach (InstanceData inst in data["Utilization Percentage"].Values)
                {
                    seen.Add(inst.InstanceName);
                    if (_gpuPrev.TryGetValue(inst.InstanceName, out var prev))
                    {
                        double v = CounterSample.Calculate(prev, inst.Sample);
                        string key = Key(inst.InstanceName);
                        sums[key] = (sums.TryGetValue(key, out var cur) ? cur : 0) + v;
                    }
                    _gpuPrev[inst.InstanceName] = inst.Sample;
                }
                foreach (var gone in _gpuPrev.Keys.Where(k => !seen.Contains(k)).ToList()) _gpuPrev.Remove(gone);
                if (sums.Count > 0) s.Gpu = Math.Clamp(sums.Values.Max(), 0, 100);

                if (PerformanceCounterCategory.Exists("GPU Adapter Memory"))
                {
                    var mem = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
                    if (mem.Contains("Dedicated Usage"))
                    {
                        long best = 0;
                        foreach (InstanceData inst in mem["Dedicated Usage"].Values) best = Math.Max(best, inst.RawValue);
                        s.VramUsedGb = best / 1073741824.0;
                        if (_vramTotalGb < 0) _vramTotalGb = ReadVramTotalGb();
                        s.VramTotalGb = _vramTotalGb;
                    }
                }
            }
            catch { _gpuOk = false; }
        }

        /// <summary>"..._luid_0x..._0x..._phys_0_eng_3_engtype_3D" → "luid..|3D"</summary>
        private static string Key(string inst)
        {
            int l = inst.IndexOf("luid_", StringComparison.Ordinal), p = inst.IndexOf("_phys", StringComparison.Ordinal);
            int e = inst.IndexOf("engtype_", StringComparison.Ordinal);
            string luid = l >= 0 && p > l ? inst.Substring(l, p - l) : "";
            string eng = e >= 0 ? inst.Substring(e) : "";
            return luid + "|" + eng;
        }

        /// <summary>Toplam VRAM: ekran bağdaştırıcısı kayıtlarından en büyüğü (ayrık kart). Okunamazsa 0.</summary>
        private static double ReadVramTotalGb()
        {
            double best = 0;
            try
            {
                using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                if (cls == null) return 0;
                foreach (var name in cls.GetSubKeyNames())
                {
                    using var k = cls.OpenSubKey(name);
                    var v = k?.GetValue("HardwareInformation.qwMemorySize");
                    if (v == null) v = k?.GetValue("HardwareInformation.MemorySize");
                    long bytes = v switch
                    {
                        long l => l,
                        int i => (uint)i,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                        byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
                        _ => 0,
                    };
                    best = Math.Max(best, bytes / 1073741824.0);
                }
            }
            catch { }
            return best;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                foreach (var c in new[] { _perf, _freq, _diskR, _diskW }) c?.Dispose();
                foreach (var (rx, tx) in _nics) { rx.Dispose(); tx.Dispose(); }
                _nics.Clear();
            }
        }
    }
}
