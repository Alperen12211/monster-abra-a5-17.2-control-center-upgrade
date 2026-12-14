using System;

namespace MonsterFan.Core
{
    public enum KbEffect : byte
    {
        Random = 0,
        Zones = 1,
        Breathe = 2,
        Cycle = 3,
        Wave = 4,
        Dance = 5,
        Tempo = 6,
        Flash = 7,
        Single = 8,
    }

    public struct Rgb
    {
        [System.Text.Json.Serialization.JsonInclude] public byte R, G, B;
        public Rgb(byte r, byte g, byte b) { R = r; G = g; B = b; }
    }

    public sealed class KbState
    {
        public bool On;
        public int Level = 4;               // 1..4
        public KbEffect Effect = KbEffect.Single;
        public Rgb All = new Rgb(62, 232, 58);
        public Rgb[] Zones = { new Rgb(62, 232, 58), new Rgb(62, 232, 58), new Rgb(62, 232, 58) };
        public bool TimerOn;
        public int TimerSeconds = 30;
    }

    /// <summary>
    /// Tek bölgeli RGB klavye (Clevo tip 6; LedKeyboardSetting bu tipte yalnız tek renk sunuyor, efekt yok). Komutlar LedKeyboardSetting + FnKey'den, FnKey'in kendi
    /// komut günlüğüyle doğrulandı:
    ///   103 / 0xF0-0xF2  bölge rengi (B&lt;&lt;16 | R&lt;&lt;8 | G), FnKey değerleri yarıya bölerek yazar
    ///   103 / 0xF4       parlaklık 47/95/143/191, 0 = kapalı
    ///   103 / 0xE0       durum sözcüğü (açık: 0x7B001, kapalı: 7)
    ///   103 ham          efekt (ör. 0x70000000 rastgele)
    ///   121 / 0x18       uyku zamanlayıcı (saniye&lt;&lt;8 | 0xFF), 0 = kapalı
    /// Kalıcı kopya AppSettings sayfa 2'de; FnKey açılışta oradan geri yükler.
    /// </summary>
    public sealed class KeyboardService
    {
        private static readonly int[] LevelValue = { 0, 47, 95, 143, 191 };

        public bool Supported { get; }

        public KeyboardService()
        {
            try
            {
                int type = Dchu.GetBuffer(13)[15];
                Supported = type == 2 || type == 6 || type == 22;
            }
            catch { Supported = false; }
        }

        public KbState Read()
        {
            var p = Dchu.ReadApp(2, 0, 100);
            var s = new KbState
            {
                On = p[80] != 0,
                Effect = p[32] <= 8 ? (KbEffect)p[32] : KbEffect.Single,
                Level = Math.Clamp((int)p[35], 1, 4),
                All = new Rgb(p[81], p[82], p[83]),
                TimerOn = p[36] != 0,
                TimerSeconds = Math.Clamp(p[37] * 3600 + p[38] * 60 + p[39], 5, 7199),
            };
            for (int i = 0; i < 3; i++)
                s.Zones[i] = new Rgb(p[85 + 4 * i], p[86 + 4 * i], p[87 + 4 * i]);
            return s;
        }

        /// <param name="persist">false: sadece EC'ye yaz (otomasyonun geçici değişiklikleri), kayıtlı ayara dokunma.</param>
        public void Apply(KbState s, bool persist = true)
        {
            if (!s.On)
            {
                Set103(0xF4, 0);
                Set103(0xE0, 7);
            }
            else
            {
                // Sıra LedKeyboardSetting ile aynı: parlaklık → efekt/renk → durum sözcüğü.
                // Parlaklık efektten sonra gelirse EC efekti sabit ışığa döndürüyor.
                Set103(0xF4, (uint)LevelValue[Math.Clamp(s.Level, 1, 4)]);
                switch (s.Effect)
                {
                    case KbEffect.Zones:
                        WriteZones(s.Zones);
                        break;
                    case KbEffect.Single:
                        WriteZones(new[] { s.All, s.All, s.All });
                        break;
                    case KbEffect.Breathe:
                        WriteZones(s.Zones);
                        Dchu.SetRaw(103, 0x1002A000);
                        break;
                    default:
                        Dchu.SetRaw(103, EffectCode(s.Effect));
                        break;
                }
                // 0x1000|0x2000|0x8000|1 + sol/orta/sağ bölge açık bitleri
                Set103(0xE0, 0x1000 | 0x2000 | 0x8000 | 1 | (1 << 16) | (1 << 17) | (1 << 18));
            }
            int secs = Math.Clamp(s.TimerSeconds, 5, 7199);
            Dchu.Set(121, 0x18, s.TimerOn && s.On ? (uint)((secs << 8) | 0xFF) : 0u);
            if (persist) Persist(s);
        }

        private static uint EffectCode(KbEffect e) => e switch
        {
            KbEffect.Random => 0x70000000,
            KbEffect.Cycle => 0x33000000,
            KbEffect.Wave => 0xB0000000,
            KbEffect.Dance => 0x80000000,
            KbEffect.Tempo => 0x90000000,
            KbEffect.Flash => 0xA0000000,
            _ => 0x33000000,
        };

        /// <summary>
        /// Yazılım efekti için tek kare: sadece renk komutu, ayar kaydı yok. Bu klavye fiziksel olarak
        /// tek bölge ve yalnızca 0xF0 kanalını gösteriyor (test: F0 kırmızı, F1 yeşil, F2 mavi → düz kırmızı).
        /// </summary>
        public void WriteFrame(Rgb c) =>
            Set103(0xF0, (uint)(((c.B / 2) << 16) | ((c.R / 2) << 8) | (c.G / 2)));

        private static void WriteZones(Rgb[] zones)
        {
            for (int i = 0; i < 3; i++)
            {
                var c = zones[i];
                uint v = (uint)(((c.B / 2) << 16) | ((c.R / 2) << 8) | (c.G / 2));
                Set103(0xF0 + i, v);
            }
        }

        private static void Set103(int sub, uint value) => Dchu.Set(103, sub, value);

        /// <summary>Yalnızca kendi alanlarımıza dokunuyoruz; sayfa 2'nin geri kalanı FnKey ile paylaşımlı.</summary>
        private static void Persist(KbState s)
        {
            Dchu.WriteApp(2, 80, new[] { (byte)(s.On ? 1 : 0) });
            Dchu.WriteApp(2, 32, new[] { (byte)s.Effect });
            Dchu.WriteApp(2, 35, new[] { (byte)Math.Clamp(s.Level, 1, 4) });
            Dchu.WriteApp(2, 81, new[] { s.All.R, s.All.G, s.All.B });
            for (int i = 0; i < 3; i++)
            {
                var c = s.Zones[i];
                Dchu.WriteApp(2, 84 + 4 * i, new byte[] { 1, c.R, c.G, c.B });
            }
            int secs = Math.Clamp(s.TimerSeconds, 5, 7199);
            Dchu.WriteApp(2, 36, new[] { (byte)(s.TimerOn ? 1 : 0), (byte)(secs / 3600), (byte)(secs / 60 % 60), (byte)(secs % 60) });
        }
    }
}
