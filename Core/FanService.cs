using System;

namespace MonsterFan.Core
{
    public enum FanMode : byte
    {
        Auto = 0,
        Max = 1,
        Silent = 3,
        MaxQ = 5,
        Custom = 6,
    }

    public sealed class FanStatus
    {
        public int CpuRpm, GpuRpm;
        public int CpuDuty, GpuDuty;
        public int CpuTemp, GpuTemp;
    }

    /// <summary>
    /// EC fan eğrisi: 4 nokta. (T0,D0) BIOS'tan gelir ve yazılamaz, (100°C,%100) sabittir;
    /// kullanıcı ortadaki iki noktayı düzenler.
    /// </summary>
    public sealed class FanCurve
    {
        public int T0 { get; set; }
        public int D0 { get; set; }
        public int T1 { get; set; }
        public int D1 { get; set; }
        public int T2 { get; set; }
        public int D2 { get; set; }

        public FanCurve Clone() => (FanCurve)MemberwiseClone();

        public bool IsValid =>
            T0 > 0 && T0 < T1 && T1 < T2 && T2 < 100 &&
            D0 < D1 && D1 < D2 && D2 < 100;

        public double DutyAt(double t)
        {
            if (t <= T0) return D0;
            if (t <= T1) return Lerp(T0, D0, T1, D1, t);
            if (t <= T2) return Lerp(T1, D1, T2, D2, t);
            if (t <= 100) return Lerp(T2, D2, 100, 100, t);
            return 100;
        }

        private static double Lerp(double x0, double y0, double x1, double y1, double x) =>
            y0 + (y1 - y0) * (x - x0) / (x1 - x0);

        /// <summary>Clevo'nun EC'ye gönderdiği eğim değerleri: Δduty% / Δ°C * 2.55 * 16.</summary>
        internal int[] Slopes() => new[]
        {
            Slope(D0, D1, T0, T1),
            Slope(D1, D2, T1, T2),
            Slope(D2, 100, T2, 100),
        };

        private static int Slope(int d0, int d1, int t0, int t1) =>
            (int)Math.Round((double)(d1 - d0) / (t1 - t0) * 2.55 * 16.0, 0);
    }

    /// <summary>
    /// Control Center 3.0 / FanSpeedSetting'den çıkarılan komutlar:
    ///   12  oku   fan RPM, duty, sıcaklık
    ///   13  oku   EC fan tablosu (fan başına 8 bayt, 16'dan başlar)
    ///   14  yaz   özel fan tablosu
    ///   121 yaz   alt 1: fan modu, alt 14: fan hız takviyesi
    ///   AppSettings sayfa 4: 5 = mod, 7 = takviye %, 16..69 = kayıtlı özel tablo
    /// </summary>
    public sealed class FanService
    {
        private const int CmdStatus = 12;
        private const int CmdTable = 13;
        private const int CmdWriteTable = 14;
        private const int CmdFan = 121;
        private const int SubMode = 1;
        private const int SubOffset = 14;

        public bool Available { get; private set; }
        public string Error { get; private set; }

        public FanService()
        {
            try
            {
                Dchu.Init();
                // İlk okuma sürücü uyanırken bir kez başarısız olabilir; ikinci denemeye izin ver.
                for (int attempt = 0; ; attempt++)
                {
                    try { Available = Dchu.GetBuffer(CmdStatus) != null; break; }
                    catch (DchuException) when (attempt < 2) { System.Threading.Thread.Sleep(150); }
                }
            }
            catch (Exception ex)
            {
                Available = false;
                Error = ex.Message;
            }
        }

        public FanStatus ReadStatus()
        {
            var b = Dchu.GetBuffer(CmdStatus);
            return new FanStatus
            {
                CpuRpm = Rpm((b[2] << 8) | b[3]),
                GpuRpm = Rpm((b[4] << 8) | b[5]),
                CpuDuty = Pct(b[16]),
                GpuDuty = Pct(b[19]),
                CpuTemp = b[18],
                GpuTemp = b[21],
            };
        }

        // FanSpeedSetting: 60 / (5.565217391304348E-05 * raw) * 2
        private static int Rpm(int raw)
        {
            if (raw == 0) return 0;
            var rpm = (int)Math.Round(2156250.0 / raw);
            return rpm > 12000 ? 0 : rpm;
        }

        private static int Pct(byte raw) => (int)Math.Round(raw / 255.0 * 100.0);
        private static byte Raw(int pct) => (byte)Math.Round(pct / 100.0 * 255.0);

        /// <summary>EC'deki güncel tabloyu okur. [0]=CPU fanı, [1]=GPU fanı.</summary>
        public FanCurve[] ReadCurves(out bool supported)
        {
            var b = Dchu.GetBuffer(CmdTable);
            int fanCount = b[12];
            supported = fanCount > 1 && ((b[43] >> 1) & 1) == 0;
            var curves = new FanCurve[2];
            for (int i = 0; i < 2; i++)
            {
                int o = 16 + 8 * i;
                curves[i] = new FanCurve
                {
                    T0 = b[o], D0 = Pct(b[o + 1]),
                    T1 = b[o + 2], D1 = Pct(b[o + 3]),
                    T2 = b[o + 4], D2 = Pct(b[o + 5]),
                };
            }
            return curves;
        }

        public FanMode ReadStoredMode()
        {
            var m = Dchu.ReadApp(4, 5, 1)[0];
            return Enum.IsDefined(typeof(FanMode), m) ? (FanMode)m : FanMode.Auto;
        }

        public int ReadStoredOffset() => Dchu.ReadApp(4, 7, 1)[0];

        public void SetMode(FanMode mode)
        {
            Dchu.Set(CmdFan, SubMode, (uint)mode);
            Dchu.WriteApp(4, 5, new[] { (byte)mode });
            SyncProfileSlots();
        }

        public void SetOffset(int pct)
        {
            pct = Math.Clamp(pct, 0, 100);
            Dchu.Set(CmdFan, SubOffset, Raw(pct));
            Dchu.WriteApp(4, 7, new[] { (byte)pct });
            SyncProfileSlots();
        }

        /// <summary>Özel eğriyi EC'ye yazar, Control Center'ın kayıt alanına da işler ve Özel moda geçer.</summary>
        public void ApplyCustom(FanCurve cpu, FanCurve gpu)
        {
            if (!cpu.IsValid || !gpu.IsValid) throw new ArgumentException("Eğri geçersiz.");
            var fans = new[] { cpu, gpu };

            var table = new byte[256];
            for (int i = 0; i < fans.Length; i++)
            {
                var c = fans[i];
                table[2 + 4 * i] = (byte)c.T1;
                table[3 + 4 * i] = Raw(c.D1);
                table[4 + 4 * i] = (byte)c.T2;
                table[5 + 4 * i] = Raw(c.D2);
                var s = c.Slopes();
                for (int k = 0; k < 3; k++)
                {
                    table[14 + 6 * i + 2 * k] = (byte)(s[k] >> 8);
                    table[15 + 6 * i + 2 * k] = (byte)s[k];
                }
            }
            Dchu.SetBuffer(CmdWriteTable, table);

            // Control Center'ın açılışta geri yüklediği kopya (sayfa 4, 16..69).
            var block = Dchu.ReadApp(4, 0, 256);
            for (int i = 0; i < fans.Length; i++)
            {
                var c = fans[i];
                int o = 16 + 18 * i;
                block[o] = (byte)c.D0; block[o + 1] = (byte)c.D1; block[o + 2] = (byte)c.D2; block[o + 3] = 100;
                block[o + 4] = (byte)c.D1; block[o + 5] = (byte)c.D2;
                block[o + 6] = (byte)c.T0; block[o + 7] = (byte)c.T1; block[o + 8] = (byte)c.T2; block[o + 9] = 100;
                block[o + 10] = (byte)c.T1; block[o + 11] = (byte)c.T2;
                var s = c.Slopes();
                for (int k = 0; k < 3; k++)
                {
                    block[o + 12 + 2 * k] = (byte)s[k];
                    block[o + 13 + 2 * k] = (byte)(s[k] >> 8);
                }
            }
            block[5] = (byte)FanMode.Custom;
            Dchu.WriteApp(4, 0, block);

            SetMode(FanMode.Custom);
        }

        /// <summary>
        /// Control Center her güç profili (sayfa 4, 70..77) için modu/takviyeyi ayrı saklar;
        /// profil değişince bizim ayarın ezilmemesi için aynısını yapıyoruz. Maks profilde saklanmaz.
        /// </summary>
        private void SyncProfileSlots()
        {
            var mode = Dchu.ReadApp(4, 5, 1);
            if (mode[0] == (byte)FanMode.Max) mode[0] = 0;
            var offset = Dchu.ReadApp(4, 7, 1);
            int profile = Dchu.ReadApp(1, 1, 1)[0];
            int slot = profile switch { 1 => 1, 2 => 2, 3 => 3, _ => 0 };
            Dchu.WriteApp(4, 70 + slot, mode);
            Dchu.WriteApp(4, 74 + slot, offset);
        }
    }
}
