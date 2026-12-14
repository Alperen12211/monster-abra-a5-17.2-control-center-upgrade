using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace MonsterFan.Core
{
    public sealed class StartupItem
    {
        public string Name;          // Run değer adı ya da başlangıç klasöründeki dosya adı
        public string Command;       // çalıştırılan komut / dosya yolu
        public string Source;        // arayüzde gösterilen kaynak
        public bool Enabled;
        public bool CanWrite;        // bu kaynağa yazma yetkisi var mı
        public string WhyReadOnly;   // CanWrite=false ise nedeni

        internal bool Machine;       // HKLM tarafı
        internal string ApprovedKey; // StartupApproved alt anahtarı
    }

    /// <summary>
    /// Açılış uygulamaları. Etkin/devre dışı durumu, Görev Yöneticisi'nin kullandığı StartupApproved kayıtlarıyla tutulur:
    /// Run girdisi ya da kısayol dosyası SİLİNMEZ, yalnızca 12 baytlık onay değeri değişir (02 = etkin, 03 = devre dışı + zaman).
    /// </summary>
    public static class StartupApps
    {
        private const string Base = @"Software\Microsoft\Windows\CurrentVersion";
        private const string Approved = Base + @"\Explorer\StartupApproved\";

        private sealed class Source
        {
            public string Label;
            public bool Machine;
            public string RunPath;        // null: başlangıç klasörü
            public string ApprovedName;   // Run, Run32, StartupFolder
            public string Folder;
        }

        private static readonly Source[] Sources =
        {
            new Source { Label = "Kullanıcı", Machine = false, RunPath = Base + @"\Run", ApprovedName = "Run" },
            new Source { Label = "Tüm kullanıcılar", Machine = true, RunPath = Base + @"\Run", ApprovedName = "Run" },
            new Source { Label = "Tüm kullanıcılar (32 bit)", Machine = true, RunPath = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", ApprovedName = "Run32" },
            new Source { Label = "Başlangıç klasörü", Machine = false, ApprovedName = "StartupFolder",
                Folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup) },
            new Source { Label = "Başlangıç klasörü (tümü)", Machine = true, ApprovedName = "StartupFolder",
                Folder = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) },
        };

        private static RegistryKey Root(bool machine) =>
            RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);

        /// <summary>HKLM'ye yazma yetkisi var mı? (Anahtarı oluşturmadan, yalnızca yazmak üzere açmayı dener.)</summary>
        private static bool CanWriteMachine(string approvedName)
        {
            try
            {
                using var k = Root(true).OpenSubKey(Approved + approvedName, writable: true);
                return k != null;
            }
            catch { return false; }
        }

        public static List<StartupItem> List()
        {
            var list = new List<StartupItem>();
            foreach (var src in Sources)
            {
                bool canWrite = !src.Machine || CanWriteMachine(src.ApprovedName);
                string why = canWrite ? null : "Bu girdi tüm kullanıcılar için kayıtlı; değiştirmek yönetici yetkisi ister. Programı yönetici olarak çalıştırmadığın için anahtar pasif. Görev Yöneticisi > Başlangıç sekmesinden değiştirebilirsin.";
                try
                {
                    var approved = ReadApproved(src);
                    if (src.RunPath != null)
                    {
                        using var run = Root(src.Machine).OpenSubKey(src.RunPath);
                        if (run == null) continue;
                        foreach (var name in run.GetValueNames())
                            list.Add(Make(src, name, run.GetValue(name)?.ToString() ?? "", approved, canWrite, why));
                    }
                    else if (Directory.Exists(src.Folder))
                    {
                        foreach (var f in Directory.GetFiles(src.Folder))
                        {
                            if (string.Equals(Path.GetFileName(f), "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                            list.Add(Make(src, Path.GetFileName(f), f, approved, canWrite, why));
                        }
                    }
                }
                catch { }
            }
            return list.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static StartupItem Make(Source src, string name, string cmd, Dictionary<string, byte[]> approved, bool canWrite, string why)
        {
            bool enabled = !approved.TryGetValue(name, out var b) || b == null || b.Length == 0 || (b[0] & 1) == 0;
            return new StartupItem
            {
                Name = name, Command = cmd, Source = src.Label, Enabled = enabled, CanWrite = canWrite, WhyReadOnly = why,
                Machine = src.Machine, ApprovedKey = src.ApprovedName,
            };
        }

        private static Dictionary<string, byte[]> ReadApproved(Source src)
        {
            var d = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var k = Root(src.Machine).OpenSubKey(Approved + src.ApprovedName);
                if (k != null)
                    foreach (var n in k.GetValueNames()) d[n] = k.GetValue(n) as byte[];
            }
            catch { }
            return d;
        }

        /// <summary>Yalnızca StartupApproved değerini yazar. Başarısızsa false.</summary>
        public static bool SetEnabled(StartupItem item, bool enabled)
        {
            try
            {
                using var root = Root(item.Machine);
                // HKCU'da anahtar yoksa oluşturulabilir; HKLM'de var olan anahtar yazılabilir açılır.
                using var k = item.Machine ? root.OpenSubKey(Approved + item.ApprovedKey, writable: true)
                                           : root.CreateSubKey(Approved + item.ApprovedKey);
                if (k == null) return false;
                var data = new byte[12];
                if (enabled) data[0] = 2;
                else
                {
                    data[0] = 3;
                    BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
                }
                k.SetValue(item.Name, data, RegistryValueKind.Binary);
                return true;
            }
            catch { return false; }
        }
    }
}
