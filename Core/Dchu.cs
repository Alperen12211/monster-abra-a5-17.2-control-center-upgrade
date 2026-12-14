using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace MonsterFan.Core
{
    /// <summary>DCHU çağrısı açıkça başarısız döndü (okuma ya da yazma).</summary>
    public sealed class DchuException : Exception
    {
        public DchuException(string message) : base(message) { }
    }

    /// <summary>
    /// Clevo/Insyde "DCHU" köprüsü. Control Center'ın kullandığı InsydeDCHU.dll'i çağırır;
    /// DLL de CCDCHUService + AcpiBridge1 sürücüsü üzerinden BIOS/EC'ye gider.
    ///
    /// Dönüş değeri sözleşmesi belgesiz. Gözlem: başarılı çağrılarda dönüş değeri komut numarasıyla aynı
    /// (SetDCHU_Data(103) → 103, GetDCHU_Data_Buffer(12) → 12), ReadAppSettings → 4096. Buna göre:
    ///   negatif dönüş her zaman başarısızlıktır;
    ///   0 dönüşü, sözleşmesi gözlenmiş çağrılarda (tampon okuma, 103 yazma) ya da aynı çağrı daha önce pozitif döndüyse başarısızlıktır.
    /// Bilinmeyen çağrılarda ilk 0 dönüşü yanlış alarm olmasın diye kabul edilir.
    /// </summary>
    internal static class Dchu
    {
        private const string Lib = "InsydeDCHU.dll";
        private static readonly object Gate = new object();
        private static bool _resolverSet;
        private static readonly HashSet<string> SeenPositive = new HashSet<string>();

        [DllImport(Lib)] private static extern int GetDCHU_Data_Buffer(int cmd, [In, Out] byte[] buffer);
        [DllImport(Lib)] private static extern int GetDCHU_Data_Integer(int cmd, ref int value);
        [DllImport(Lib)] private static extern int SetDCHU_Data(int cmd, byte[] data, int length);
        [DllImport(Lib)] private static extern int ReadAppSettings(int page, int offset, int length, [In, Out] byte[] buffer);
        [DllImport(Lib)] private static extern int WriteAppSettings(int page, int offset, int length, byte[] buffer);

        public static string LoadedFrom { get; private set; }

        /// <summary>Yüklenen DLL'in imza durumu (yalnız bilgi; Clevo DLL'leri imzasız olabilir).</summary>
        public static string LoadedSignature { get; private set; } = "";

        public static void Init()
        {
            if (_resolverSet) return;
            _resolverSet = true;
            NativeLibrary.SetDllImportResolver(typeof(Dchu).Assembly, Resolve);
        }

        private static IntPtr Resolve(string name, Assembly asm, DllImportSearchPath? path)
        {
            if (!string.Equals(name, Lib, StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
            foreach (var candidate in Candidates())
            {
                if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle))
                {
                    LoadedFrom = candidate;
                    LoadedSignature = DescribeSignature(candidate);
                    return handle;
                }
            }
            return IntPtr.Zero;
        }

        /// <summary>
        /// Yükleme sırası: (1) kullanıcının kendi Clevo paketindeki DLL'in yerel kopyası (içerik özeti kaynakla birebir aynı),
        /// (2) uygulama klasöründeki DLL, yalnız Clevo paketindeki DLL ile aynı SHA-256 özetindeyse,
        /// (3) ACPI köprü sürücüsünün DriverStore kopyası (yönetici yazma yetkisi gerektiren klasör).
        /// </summary>
        private static IEnumerable<string> Candidates()
        {
            // Clevo paketleri WindowsApps altında; normal kullanıcı o klasörü listeleyemez ama
            // paketin kök klasörü kullanıcının AppModel kayıtlarında yazılı.
            // Windows paket klasöründen başka bir programın kod yüklemesine izin vermiyor (erişim reddedildi),
            // ama okumaya izin veriyor: kullanıcının kendi Clevo kurulumundaki DLL'i yerel klasöre kopyalayıp oradan yüklüyoruz.
            var trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cachedList = new List<string>();
            foreach (var root in ClevoPackageRoots())
                foreach (var sub in new[] { "FanSpeedSetting", "ControlCenter30", "CC", Path.Combine("FnKey", "CC40") })
                {
                    var src = Path.Combine(root, sub, Lib);
                    var hash = Sha256(src);
                    if (hash == null) continue;
                    trusted.Add(hash);
                    var cached = CacheCopy(src, hash);
                    if (cached != null) cachedList.Add(cached);
                }
            foreach (var c in cachedList) yield return c;

            var local = Path.Combine(AppContext.BaseDirectory, Lib);
            var lh = Sha256(local);
            if (lh != null && trusted.Contains(lh)) yield return local;

            string[] dirs;
            // Son çare: ACPI köprü sürücüsünün kendi kopyası.
            var store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "DriverStore", "FileRepository");
            try { dirs = Directory.GetDirectories(store, "acpibridge*"); }
            catch { dirs = Array.Empty<string>(); }
            foreach (var d in dirs) yield return Path.Combine(d, Lib);
        }

        private static string Sha256(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return Convert.ToHexString(SHA256.HashData(fs));
            }
            catch { return null; }
        }

        /// <summary>Önbellek geçerliliği boyut/tarihe değil içerik özetine bakar; uyuşmazsa yeniden kopyalanır ve doğrulanır.</summary>
        private static string CacheCopy(string source, string sourceHash)
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonsterFan");
                Directory.CreateDirectory(dir);
                var dest = Path.Combine(dir, Lib);
                if (string.Equals(Sha256(dest), sourceHash, StringComparison.OrdinalIgnoreCase)) return dest;
                try { File.Copy(source, dest, true); } catch { }
                return string.Equals(Sha256(dest), sourceHash, StringComparison.OrdinalIgnoreCase) ? dest : null;
            }
            catch { return null; }
        }

        /// <summary>Authenticode imzası varsa imzalayanı söyler; yoksa "imzasız". Karar vermez, yalnız bilgi.</summary>
        private static string DescribeSignature(string file)
        {
            try
            {
#pragma warning disable SYSLIB0057
                var cert = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(file);
#pragma warning restore SYSLIB0057
                return "imzalı: " + cert.Subject;
            }
            catch { return "imzasız"; }
        }

        private static IEnumerable<string> ClevoPackageRoots()
        {
            var list = new List<string>();
            try
            {
                using var repo = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
                if (repo != null)
                    foreach (var name in repo.GetSubKeyNames())
                    {
                        if (!name.StartsWith("CLEVOCO.", StringComparison.OrdinalIgnoreCase)) continue;
                        using var k = repo.OpenSubKey(name);
                        if (k?.GetValue("PackageRootFolder") is string root) list.Add(root);
                    }
            }
            catch { }
            try { list.AddRange(Directory.GetDirectories(@"C:\Program Files\WindowsApps", "CLEVOCO.*")); }
            catch { }
            return list;
        }

        /// <summary>Dönüş değerini yukarıdaki sözleşmeye göre yargılar; başarısızsa DchuException atar.</summary>
        private static void Judge(string op, int cmd, int ret, bool zeroIsFailure)
        {
            string key = op + cmd;
            bool bad = ret < 0 || (ret == 0 && (zeroIsFailure || SeenPositive.Contains(key)));
            if (bad) throw new DchuException($"Clevo köprüsü {op} çağrısı başarısız (komut {cmd}, dönüş {ret}).");
            if (ret > 0) SeenPositive.Add(key);
        }

        public static byte[] GetBuffer(int cmd)
        {
            var buf = new byte[256];
            lock (Gate) Judge("okuma", cmd, GetDCHU_Data_Buffer(cmd, buf), zeroIsFailure: true);
            return buf;
        }

        public static int GetInteger(int cmd)
        {
            int v = 0;
            lock (Gate) Judge("sayı okuma", cmd, GetDCHU_Data_Integer(cmd, ref v), zeroIsFailure: false);
            return v;
        }

        /// <summary>4 baytlık komut; üst bayt alt komut (Clevo'nun 121/0x79 fan komutlarındaki gibi).</summary>
        public static int Set(int cmd, int sub, uint value)
        {
            var data = BitConverter.GetBytes(value);
            data[3] = (byte)sub;
            lock (Gate) { int r = SetDCHU_Data(cmd, data, 4); Judge("yazma", cmd, r, zeroIsFailure: cmd == 103); return r; }
        }

        /// <summary>Ham 4 baytlık değer (üst bayt zaten içinde, ör. 0x70000000).</summary>
        public static int SetRaw(int cmd, uint value)
        {
            var data = BitConverter.GetBytes(value);
            lock (Gate) { int r = SetDCHU_Data(cmd, data, 4); Judge("yazma", cmd, r, zeroIsFailure: cmd == 103); return r; }
        }

        public static int SetBuffer(int cmd, byte[] data256)
        {
            lock (Gate) { int r = SetDCHU_Data(cmd, data256, 256); Judge("tampon yazma", cmd, r, zeroIsFailure: false); return r; }
        }

        public static byte[] ReadApp(int page, int offset, int length)
        {
            var buf = new byte[length];
            lock (Gate) Judge("ayar okuma", page, ReadAppSettings(page, offset, length, buf), zeroIsFailure: false);
            return buf;
        }

        public static int WriteApp(int page, int offset, byte[] data)
        {
            lock (Gate) { int r = WriteAppSettings(page, offset, data.Length, data); Judge("ayar yazma", page, r, zeroIsFailure: false); return r; }
        }
    }
}
