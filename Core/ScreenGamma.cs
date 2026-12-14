using System;
using System.Runtime.InteropServices;

namespace MonsterFan.Core
{
    /// <summary>
    /// Ana ekranın renk sıcaklığı, parlaklığı ve gamasını gama rampasıyla (SetDeviceGammaRamp) değiştirir.
    /// Sınırlar ekranı okunmaz yapmayacak şekilde dar tutulur. Normal'de ve program kapanırken rampa tam sıfırlanır.
    /// </summary>
    public static class ScreenGamma
    {
        public const double MinTemp = 3400, MaxTemp = 6500;
        public const double MinBright = 40, MaxBright = 100;   // yüzde
        public const double MinGamma = 0.7, MaxGamma = 1.5;

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool SetDeviceGammaRamp(IntPtr dc, [In] ushort[] ramp);

        private static bool _changed;
        private static bool _exitHooked;

        public static readonly (string name, double temp, double bright, double gamma)[] Presets =
        {
            ("Normal", 6500, 100, 1.0),
            ("Gece", 3800, 80, 1.0),
            ("Film", 5000, 90, 1.1),
            ("Oyun", 6500, 100, 1.15),
        };

        /// <summary>Değerleri güvenli aralığa çekip uygular. Sürücü reddederse false.</summary>
        public static bool Apply(double temp, double bright, double gamma)
        {
            temp = Math.Clamp(temp, MinTemp, MaxTemp);
            bright = Math.Clamp(bright, MinBright, MaxBright);
            gamma = Math.Clamp(gamma, MinGamma, MaxGamma);
            if (temp >= MaxTemp && bright >= MaxBright && Math.Abs(gamma - 1) < 0.005) return Reset();

            var (r, g, b) = Tint(temp);
            var ramp = new ushort[768];
            for (int i = 0; i < 256; i++)
            {
                double v = Math.Pow(i / 255.0, 1.0 / gamma) * (bright / 100.0);
                ramp[i] = (ushort)Math.Round(Math.Clamp(v * r, 0, 1) * 65535);
                ramp[256 + i] = (ushort)Math.Round(Math.Clamp(v * g, 0, 1) * 65535);
                ramp[512 + i] = (ushort)Math.Round(Math.Clamp(v * b, 0, 1) * 65535);
            }
            bool ok = Set(ramp);
            if (ok) { _changed = true; HookExit(); }
            return ok;
        }

        /// <summary>Doğrusal (değişmemiş) rampa.</summary>
        public static bool Reset()
        {
            var ramp = new ushort[768];
            for (int i = 0; i < 256; i++)
            {
                ushort v = (ushort)(i * 257);
                ramp[i] = ramp[256 + i] = ramp[512 + i] = v;
            }
            bool ok = Set(ramp);
            if (ok) _changed = false;
            return ok;
        }

        private static bool Set(ushort[] ramp)
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return false;
            try { return SetDeviceGammaRamp(dc, ramp); }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }

        /// <summary>Program beklenmedik şekilde kapansa bile (ProcessExit) ayarı geri al.</summary>
        private static void HookExit()
        {
            if (_exitHooked) return;
            _exitHooked = true;
            AppDomain.CurrentDomain.ProcessExit += (s, e) => { if (_changed) Reset(); };
        }

        /// <summary>Renk sıcaklığına (Kelvin) karşılık kanal çarpanları, 0..1. Mavi en çok 0.55'e iner; ekran okunur kalır.</summary>
        private static (double r, double g, double b) Tint(double kelvin)
        {
            double t = kelvin / 100.0, r, g, b;
            r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
            g = t <= 66 ? 99.4708025861 * Math.Log(t) - 161.1195681661 : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
            b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
            double R = Math.Clamp(r / 255, 0, 1), G = Math.Clamp(g / 255, 0, 1), B = Math.Clamp(b / 255, 0, 1);
            return (Math.Max(R, 0.8), Math.Max(G, 0.7), Math.Max(B, 0.55));
        }
    }
}
