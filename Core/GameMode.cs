using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MonsterFan.Core
{
    /// <summary>Oyun modunun açık olup olmadığı. Windows tuşu kilidi gibi başka parçalar buna bakar.</summary>
    public static class GameState
    {
        public static bool Active;
    }

    /// <summary>
    /// Oyun modunda kapatılacak uygulamalar. Yalnızca kullanıcının listesindeki adlar işlenir; hiçbir otomatik liste yoktur.
    /// Sistem süreçlerine, oturum 0'a, Windows klasöründeki programlara ve bu programın kendisine asla dokunulmaz.
    /// </summary>
    public static class GameApps
    {
        private static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "svchost", "csrss", "winlogon", "wininit", "services", "lsass", "smss", "dwm", "system", "idle", "registry",
            "sihost", "fontdrvhost", "ctfmon", "taskhostw", "runtimebroker", "searchhost", "startmenuexperiencehost", "shellexperiencehost",
            "textinputhost", "securityhealthservice", "securityhealthsystray", "msmpeng", "nissrv", "audiodg", "spoolsv", "conhost",
            "dllhost", "wudfhost", "lsm", "dasHost", "monsterfan", "taskmgr",
        };

        private static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        /// <summary>Bu süreç kapatılabilir mi? Yol okunamıyorsa (yetkili/korumalı süreç) hayır.</summary>
        public static bool IsClosable(Process p, out string path)
        {
            path = null;
            try
            {
                if (p.Id == Environment.ProcessId || p.SessionId == 0) return false;
                if (Never.Contains(p.ProcessName)) return false;
                path = p.MainModule?.FileName;
                if (string.IsNullOrEmpty(path)) return false;
                if (path.StartsWith(WinDir, StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }
            catch { return false; }
        }

        public static bool IsAllowedName(string exe)
        {
            string n = Path.GetFileNameWithoutExtension(exe ?? "");
            return n.Length > 0 && !Never.Contains(n);
        }

        /// <summary>Çalışan, kapatılabilir ve penceresi olan uygulamaların adları (ekleme menüsü için).</summary>
        public static List<string> RunningWithWindow()
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try { if (p.MainWindowHandle != IntPtr.Zero && IsClosable(p, out _)) names.Add(p.ProcessName.ToLowerInvariant() + ".exe"); }
                    catch { }
                }
            }
            return names.ToList();
        }

        /// <summary>Kapatma sonucu: kapananların yolları (yeniden açmak için) ve kapanmayıp açık bırakılanların sayısı.</summary>
        public sealed class CloseResult
        {
            public List<string> Closed = new List<string>();
            public int Left;   // kibar kapatmaya yanıt vermeyen, zorla kapatma izni de olmadığı için açık bırakılan
        }

        /// <summary>
        /// Listedeki uygulamaları kapatır: önce pencereyi kapat der (kaydetme sorusu çıkabilir) ve 4 sn bekler.
        /// Kapanmayan uygulama yalnız <paramref name="forceKill"/> listesindeyse (uygulama başına ayrı tercih) zorla sonlandırılır;
        /// aksi hâlde açık bırakılır, kullanıcının kaydetme sorusu elinden alınmaz.
        /// </summary>
        public static Task<CloseResult> CloseAsync(IEnumerable<string> exeNames, ICollection<string> forceKill = null)
        {
            var force = new HashSet<string>((forceKill ?? new List<string>()).Select(n => Path.GetFileNameWithoutExtension(n)), StringComparer.OrdinalIgnoreCase);
            var wanted = new HashSet<string>(exeNames.Where(IsAllowedName).Select(n => Path.GetFileNameWithoutExtension(n)), StringComparer.OrdinalIgnoreCase);
            return Task.Run(() =>
            {
                var targets = new List<(Process p, string path)>();
                foreach (var p in Process.GetProcesses())
                {
                    if (wanted.Contains(p.ProcessName) && IsClosable(p, out var path)) targets.Add((p, path));
                    else p.Dispose();
                }
                foreach (var (p, _) in targets) { try { p.CloseMainWindow(); } catch { } }

                var limit = DateTime.UtcNow.AddSeconds(4);
                while (DateTime.UtcNow < limit && targets.Any(t => !Exited(t.p))) System.Threading.Thread.Sleep(200);
                var res = new CloseResult();
                var closed = new List<string>();
                foreach (var (p, path) in targets)
                {
                    try
                    {
                        if (!p.HasExited && force.Contains(p.ProcessName)) { p.Kill(); p.WaitForExit(1000); }
                        if (Exited(p)) closed.Add(path); else res.Left++;
                    }
                    catch { res.Left++; }
                }
                res.Closed = closed.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var (p, _) in targets) p.Dispose();
                return res;
            });
        }

        private static bool Exited(Process p) { try { return p.HasExited; } catch { return true; } }
    }
}
