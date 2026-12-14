using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace MonsterFan.Core
{
    public sealed class AppSettings
    {
        public FanCurve CpuCurve { get; set; }
        public FanCurve GpuCurve { get; set; }

        // Eğriyi güç moduna bağla: açıkken her güç modunun (PowerMode adı) kendi CPU+GPU eğrisi saklanır.
        // Kaydı olmayan mod genel eğriyi (CpuCurve/GpuCurve) kullanır.
        public bool CurvePerPower { get; set; }
        public System.Collections.Generic.Dictionary<string, FanCurve> PowerCpuCurves { get; set; } = new System.Collections.Generic.Dictionary<string, FanCurve>();
        public System.Collections.Generic.Dictionary<string, FanCurve> PowerGpuCurves { get; set; } = new System.Collections.Generic.Dictionary<string, FanCurve>();

        // İlk kullanım turu gösterildi mi
        public bool TourDone { get; set; }
        public bool HeatGuard { get; set; } = true;
        public int HeatGuardLimit { get; set; } = 95;
        public bool TrayTemperature { get; set; } = true;
        public bool Hotkey { get; set; } = true;
        public bool CloseToTray { get; set; } = true;
        public SoftEffect LightEffect { get; set; } = SoftEffect.Static;
        public double LightSpeed { get; set; } = 1.0;
        public string CustomEffectName { get; set; } = "";
        public System.Collections.Generic.List<CustomEffect> CustomEffects { get; set; } = new System.Collections.Generic.List<CustomEffect>();

        // Otomasyon
        public System.Collections.Generic.List<AppProfile> Profiles { get; set; } = new System.Collections.Generic.List<AppProfile>();
        public bool BatteryAuto { get; set; }
        public bool NightAuto { get; set; }
        public int NightStartHour { get; set; } = 0;
        public int NightEndHour { get; set; } = 8;
        public bool NotifyHot { get; set; } = true;
        public bool NotifyBattery { get; set; } = true;
        public bool NotifyMic { get; set; }
        public bool NotifyCharge { get; set; }

        // Sistem
        public bool AutoRefreshRate { get; set; }
        public bool ExternalHzBeta { get; set; }
        public bool WinKeyLock { get; set; }
        public bool UntestedAccepted { get; set; }
        public bool Overlay { get; set; }
        public int OverlayCorner { get; set; }

        // Oyun modu: kapatılacak uygulamalar (yalnız kullanıcının eklediği .exe adları) ve yeniden açma tercihi
        public System.Collections.Generic.List<string> GameApps { get; set; } = new System.Collections.Generic.List<string>();
        public bool GameReopen { get; set; }
        // Kibar kapatma (pencereyi kapat) her zaman denenir; zorla sonlandırma yalnız burada adı olan uygulamalar için. Varsayılan: boş.
        public System.Collections.Generic.List<string> GameForceKill { get; set; } = new System.Collections.Generic.List<string>();

        // Makrolar
        public System.Collections.Generic.List<MacroItem> Macros { get; set; } = new System.Collections.Generic.List<MacroItem>();

        private static readonly string Dir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonsterFan");
        private static readonly string FilePath = Path.Combine(Dir, "ayarlar.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
                    s.Normalize();
                    return s;
                }
            }
            catch { }
            return new AppSettings();
        }

        /// <summary>
        /// Geçerli ama bozuk JSON ("Macros": null, geçersiz enum sayısı...) uygulamayı açılmaz hâle getirmesin:
        /// null liste/sözlükleri yenile, boş elemanları at, enum ve sayı aralıklarını doğrula.
        /// </summary>
        private void Normalize()
        {
            PowerCpuCurves = Clean(PowerCpuCurves);
            PowerGpuCurves = Clean(PowerGpuCurves);

            if (!Enum.IsDefined(typeof(SoftEffect), LightEffect)) LightEffect = SoftEffect.Static;
            if (double.IsNaN(LightSpeed)) LightSpeed = 1.0;
            LightSpeed = Math.Clamp(LightSpeed, 0.25, 3);
            CustomEffectName ??= "";
            CustomEffects = (CustomEffects ?? new System.Collections.Generic.List<CustomEffect>()).FindAll(c => c != null);
            foreach (var c in CustomEffects)
            {
                c.Name ??= "";
                c.Colors ??= new System.Collections.Generic.List<Rgb>();
                if (!Enum.IsDefined(typeof(CustomMode), c.Mode)) c.Mode = CustomMode.Fade;
                if (double.IsNaN(c.Seconds)) c.Seconds = 2;
                c.Seconds = Math.Clamp(c.Seconds, 0.3, 10);
            }

            Profiles = (Profiles ?? new System.Collections.Generic.List<AppProfile>()).FindAll(p => p != null && !string.IsNullOrWhiteSpace(p.Exe));
            foreach (var p in Profiles)
            {
                if (p.Power is PowerMode pm && !Enum.IsDefined(typeof(PowerMode), pm)) p.Power = null;
                if (p.Fan is FanMode fm && !Enum.IsDefined(typeof(FanMode), fm)) p.Fan = null;
                if (p.Light is SoftEffect le && !Enum.IsDefined(typeof(SoftEffect), le)) p.Light = null;
                if (p.Hz is int hz && (hz < 24 || hz > 500)) p.Hz = null;
                if (p.Brightness is int br) p.Brightness = Math.Clamp(br, 0, 100);
            }

            GameApps = (GameApps ?? new System.Collections.Generic.List<string>()).FindAll(x => !string.IsNullOrWhiteSpace(x));
            GameForceKill = (GameForceKill ?? new System.Collections.Generic.List<string>()).FindAll(x => !string.IsNullOrWhiteSpace(x));
            Macros = (Macros ?? new System.Collections.Generic.List<MacroItem>()).FindAll(m => m != null);
            foreach (var m in Macros)
            {
                m.Arg ??= "";
                m.Key ??= "";
                if (!Enum.IsDefined(typeof(MacroKind), m.Kind)) m.Kind = MacroKind.Open;
            }

            HeatGuardLimit = Math.Clamp(HeatGuardLimit, 60, 105);
            NightStartHour = Math.Clamp(NightStartHour, 0, 23);
            NightEndHour = Math.Clamp(NightEndHour, 0, 23);
            OverlayCorner = Math.Clamp(OverlayCorner, 0, 3);
        }

        private static System.Collections.Generic.Dictionary<string, FanCurve> Clean(System.Collections.Generic.Dictionary<string, FanCurve> d)
        {
            var r = new System.Collections.Generic.Dictionary<string, FanCurve>();
            if (d == null) return r;
            foreach (var kv in d) if (kv.Key != null && kv.Value != null) r[kv.Key] = kv.Value;
            return r;
        }

        private static readonly object SaveLock = new object();

        /// <summary>Geçici dosyaya yazıp atomik olarak yerine koyar: yarım kalan yazma ayarları bozmaz.</summary>
        public void Save()
        {
            try
            {
                lock (SaveLock)
                {
                    Directory.CreateDirectory(Dir);
                    var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
                    var tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, json);
                    if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                    else File.Move(tmp, FilePath);
                }
            }
            catch { }
        }

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "MonsterFan";

        public static bool Autostart
        {
            get
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey);
                return k?.GetValue(RunName) != null;
            }
            set
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) k.SetValue(RunName, $"\"{Environment.ProcessPath}\" --tray");
                else k.DeleteValue(RunName, false);
            }
        }
    }

    /// <summary>Bir program açıkken uygulanacak ayarlar; null = dokunma.</summary>
    public sealed class AppProfile
    {
        public string Exe { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public PowerMode? Power { get; set; } = PowerMode.Performance;
        public FanMode? Fan { get; set; } = FanMode.Max;
        public SoftEffect? Light { get; set; }
        public Rgb? Color { get; set; }   // oyuna özel ışık rengi (Sabit/Nefes gibi efektlerde taban renk)
        public int? Hz { get; set; }          // dahili ekranın yenileme hızı; null = dokunma
        public int? Brightness { get; set; }  // dahili panel parlaklığı (%); null = dokunma
    }
}
