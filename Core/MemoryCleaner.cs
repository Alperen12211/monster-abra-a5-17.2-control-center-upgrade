using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace MonsterFan.Core
{
    /// <summary>
    /// Süreçlerin çalışma kümesini (working set) kırpar. Bellek sayfaları diske/bekleme listesine gider, kullanılan RAM düşer;
    /// ama program ihtiyaç duyunca sayfaları geri alır, yani rahatlama geçicidir. Erişilemeyen süreçler sessizce atlanır.
    /// </summary>
    public static class MemoryCleaner
    {
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll", SetLastError = true)] private static extern bool EmptyWorkingSet(IntPtr h);

        private const uint PROCESS_QUERY_INFORMATION = 0x0400, PROCESS_SET_QUOTA = 0x0100;

        public sealed class Result
        {
            public double BeforeGb, AfterGb;
            public int Trimmed, Skipped;
            public double FreedGb => Math.Max(0, BeforeGb - AfterGb);
        }

        /// <summary>Arka plan iş parçacığından çağır; yaklaşık yarım saniye sürer.</summary>
        public static Result Clean()
        {
            var r = new Result { BeforeGb = SystemMonitor.Ram().usedGb };
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (p.Id <= 4) continue;
                    IntPtr h = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_SET_QUOTA, false, p.Id);
                    if (h == IntPtr.Zero) { r.Skipped++; continue; }
                    try { if (EmptyWorkingSet(h)) r.Trimmed++; else r.Skipped++; }
                    finally { CloseHandle(h); }
                }
            }
            Thread.Sleep(600);   // sayfaların bekleme listesine geçmesini bekle
            r.AfterGb = SystemMonitor.Ram().usedGb;
            return r;
        }
    }
}
