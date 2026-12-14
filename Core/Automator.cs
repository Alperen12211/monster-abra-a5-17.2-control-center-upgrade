using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace MonsterFan.Core
{
    /// <summary>Otomasyonun o an istediği geçici ayarlar. null = kullanıcının kendi seçimi geçerli.</summary>
    public sealed class Override
    {
        public string Reason;          // "Oyun: eldenring.exe", "Gece modu", "Pilde"
        public PowerMode? Power;
        public FanMode? Fan;
        public SoftEffect? Light;
        public Rgb? Color;
        public bool LightOff;
        public int? Hz;                // dahili ekran yenileme hızı (profil)
        public int? Brightness;        // dahili panel parlaklığı % (profil)

        public bool SameAs(Override o) =>
            o != null && o.Reason == Reason && o.Power == Power && o.Fan == Fan && o.Light == Light && o.Color.Equals(Color) && o.LightOff == LightOff
            && o.Hz == Hz && o.Brightness == Brightness;
    }

    /// <summary>
    /// Kurallar, öncelik sırasıyla: çalışan programın profili &gt; gece saatleri &gt; pil.
    /// Hiçbiri geçerli değilse null döner ve ana pencere kullanıcının elle seçtiği ayara geri döner.
    /// </summary>
    public sealed class Automator
    {
        private readonly AppSettings _s;
        private HashSet<string> _running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private DateTime _lastScan = DateTime.MinValue;

        public Automator(AppSettings s) { _s = s; }

        public static bool OnBattery => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
        public static int BatteryPercent => (int)Math.Round(SystemInformation.PowerStatus.BatteryLifePercent * 100);

        public Override Evaluate()
        {
            if (_s.Profiles.Any(p => p.Enabled) && DateTime.Now - _lastScan > TimeSpan.FromSeconds(3))
            {
                _lastScan = DateTime.Now;
                try { _running = new HashSet<string>(Process.GetProcesses().Select(p => p.ProcessName + ".exe"), StringComparer.OrdinalIgnoreCase); }
                catch { }
            }

            foreach (var p in _s.Profiles)
                if (p.Enabled && _running.Contains(p.Exe))
                    return new Override { Reason = "Profil: " + p.Exe, Power = p.Power, Fan = p.Fan, Light = p.Light, Color = p.Color, Hz = p.Hz, Brightness = p.Brightness };

            if (_s.NightAuto && InNight(DateTime.Now.Hour))
                return new Override { Reason = "Gece modu", Fan = FanMode.Silent, LightOff = true };

            if (_s.BatteryAuto && OnBattery)
                return new Override { Reason = "Pilde", Power = PowerMode.PowerSaving, Fan = FanMode.Silent, Light = SoftEffect.Static };

            return null;
        }

        private bool InNight(int h)
        {
            int a = _s.NightStartHour, b = _s.NightEndHour;
            return a == b ? false : a < b ? h >= a && h < b : h >= a || h < b;
        }
    }
}
