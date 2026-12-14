using System;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Threading;

namespace MonsterFan.Core
{
    public enum SoftEffect
    {
        Static,
        Breathe,
        Rainbow,
        Wave,
        Heartbeat,
        Blink,
        Temperature,
        Police,
        Fire,
        Music,
        KeyFlash,
        Typing,
        // Renk temaları (palet geçişleri)
        Sakura,
        Sunset,
        PinkBreathe,
        SunsetBreathe,
        Ocean,
        Aurora,
        Lava,
        Neon,
        // Sonradan eklenenler (kayıtlı sayılar bozulmasın diye sona)
        ScreenSync,
        MusicBass,
        MusicSpectrum,
        Custom,
        // Yazılım efektleri, sonradan eklenenler
        Rain,
        DoubleStar,
        Focus,
        DownloadBeacon,
        ThermalTide,
    }

    /// <summary>Efektlerin dış girdileri (motor ve önizleme aynı değerleri kullanır).</summary>
    public struct LightInputs
    {
        public int CpuTemp;
        public float Audio;          // 0..1
        public float Bass, Mid, Treble;   // 0..1 bant seviyeleri
        public float Beat;           // bas vuruşu zarfı: vuruşta 1, hızla söner
        public Rgb Screen;           // ekran senkronu rengi
        public double SinceKey;      // son tuştan beri saniye
        public double KeysPerSecond;
        public CustomEffect Custom;  // "Kendi efektin" tanımı
        public double Elapsed;       // efekt başlayalı geçen gerçek saniye (hızdan etkilenmez; Odak için)
        public float NetRate;        // 0..1, ağ hızının logaritmik ölçeği (0 = aktarım yok)
        public double NetPhase;      // aktarım sürerken biriken darbe fazı (tam sayı = bir darbe)
        public double SinceNetStop;  // aktarım bitişinden beri saniye (hiç aktarım olmadıysa çok büyük)
        public double TempRate;      // CPU sıcaklığının değişim hızı, °C/dk (+ ısınıyor)
    }

    /// <summary>
    /// Klavye donanımı efekt desteklemediği için efektleri biz üretiyoruz: rengi saniyede ~55 kez
    /// EC'ye yazarak. Yalnızca renk komutu gider (AppSettings'e kare kare yazılmaz).
    /// Üst üste katmanlar (öncelik sırasıyla): bildirim yanıp sönmesi > şarj animasyonu > mikrofon nabzı > efekt.
    /// Efekt değişince 300 ms çapraz geçiş yapılır; parlaklığa algısal gamma (2.2) uygulanır.
    /// </summary>
    public sealed class LightEngine : IDisposable
    {
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

        private const double PeriodMs = 18;     // hedef kare aralığı
        private const double FadeSeconds = 0.3; // efekt değişiminde çapraz geçiş
        private const double Gamma = 2.2;

        private readonly KeyboardService _kb;
        private readonly Func<int> _cpuTemp;
        private readonly AudioLevel _audio;
        private readonly KeyActivity _keys;
        private readonly ScreenColor _screen;
        private Thread _thread;
        private volatile bool _run;
        private int _gen;                                   // her çalıştırmanın kimliği: eski işçi, yenisi başlayınca kendiliğinden çıkar
        private readonly object _writeGate = new object();  // kare yazmaları sıralı; eski nesil yazma kilidinde elenir
        private NetRateMeter _net;
        private double _netPhase, _netStopAt = -1;
        private bool _netActive, _netEnded;
        private readonly System.Collections.Generic.Queue<(double t, int temp)> _tempHist = new System.Collections.Generic.Queue<(double, int)>();
        private double _tempSampleAt;
        private SoftEffect _effect;
        private CustomEffect _custom;
        private float _speed = 1f;
        private Rgb _base;
        private bool _effectOn, _kbOn;
        private double _changeAt = -1;
        private Rgb _notifyColor;
        private double _notifyUntil = -1, _notifyStart;
        private bool _micPulse;
        private double _chargeStart = -1;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly object _gate = new object();

        public LightEngine(KeyboardService kb, Func<int> cpuTemp, AudioLevel audio, KeyActivity keys, ScreenColor screen = null)
        {
            _kb = kb;
            _cpuTemp = cpuTemp;
            _audio = audio;
            _keys = keys;
            _screen = screen;
        }

        public bool Running => _run;

        /// <summary>Klavyeye en son gönderilen renk (önizleme için).</summary>
        public Rgb? LastFrame { get; private set; }

        /// <summary>Son EC yazmasının süresi (ms); Stopwatch ile ölçülür.</summary>
        public double LastWriteMs { get; private set; }

        /// <summary>true iken durum ışıkları (mikrofon, şarj) bastırılır; gece modu gibi ışığın kapalı olması gereken durumlar için.</summary>
        public bool Quiet { get; set; }

        public static bool NeedsAudio(SoftEffect e) => e == SoftEffect.Music || e == SoftEffect.MusicBass || e == SoftEffect.MusicSpectrum;
        public static bool NeedsKeys(SoftEffect e) => e == SoftEffect.KeyFlash || e == SoftEffect.Typing;
        public static bool NeedsScreen(SoftEffect e) => e == SoftEffect.ScreenSync;
        public static bool NeedsNet(SoftEffect e) => e == SoftEffect.DownloadBeacon;

        /// <summary>Efekti başlatır/günceller. Static ise motor sadece bildirim varken çalışır.</summary>
        public void Set(SoftEffect effect, Rgb baseColor, double speed, bool on, CustomEffect custom = null)
        {
            lock (_gate)
            {
                if (effect != _effect || !ReferenceEquals(custom, _custom)) _changeAt = _clock.Elapsed.TotalSeconds;
                _effect = effect;
                _custom = custom;
                _base = baseColor;
                _speed = (float)speed;
                _kbOn = on;
                _effectOn = on && effect != SoftEffect.Static;
            }
            if (_effectOn) EnsureThread();
        }

        /// <summary>Klavyeyi birkaç saniye verilen renkte yanıp söndürür, sonra efekte döner.</summary>
        public void Notify(Rgb color, double seconds = 4)
        {
            lock (_gate)
            {
                _notifyColor = color;
                _notifyStart = _clock.Elapsed.TotalSeconds;
                _notifyUntil = _notifyStart + seconds;
            }
            EnsureThread();
        }

        /// <summary>Mikrofon kapalıyken yavaş kırmızı nabız (durum ışığı).</summary>
        public void SetMicPulse(bool on)
        {
            lock (_gate) _micPulse = on;
            if (on && _kbOn && !Quiet) EnsureThread();
        }

        /// <summary>Şarja takılınca kısa yeşil "dolum" animasyonu (durum ışığı).</summary>
        public void PlayCharge()
        {
            if (!_kbOn || Quiet) return;
            lock (_gate) _chargeStart = _clock.Elapsed.TotalSeconds;
            EnsureThread();
        }

        private void EnsureThread()
        {
            lock (_gate)
            {
                if (_run) return;
                _run = true;
                int g = ++_gen;
                _thread = new Thread(() => Loop(g)) { IsBackground = true, Name = "MonsterFan.Light", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
            }
        }

        public void Stop()
        {
            Thread t;
            lock (_gate)
            {
                _effectOn = false;
                _notifyUntil = -1;
                _chargeStart = -1;
                _run = false;
                _gen++;   // eski işçi DLL çağrısında takılı kalsa bile bir sonraki turda çıkar ve artık yazamaz
                t = _thread;
                _thread = null;
            }
            if (t != null && t != Thread.CurrentThread) t.Join(500);
        }

        public void Dispose() => Stop();

        private void Loop(int gen)
        {
            timeBeginPeriod(1);
            try { Run(gen); }
            finally { timeEndPeriod(1); }
        }

        /// <summary>Kareyi yalnız hâlâ geçerli nesil yazabilir; false = bu işçi artık eski.</summary>
        private bool Write(Rgb c, int gen)
        {
            lock (_writeGate)
            {
                if (gen != Volatile.Read(ref _gen)) return false;
                _kb.WriteFrame(c);
                return true;
            }
        }

        private void Run(int gen)
        {
            double phase = 0, last = _clock.Elapsed.TotalSeconds;
            int pr = -1, pg = -1, pb = -1;
            Rgb raw = new Rgb(), fadeFrom = new Rgb();
            double fadeStart = -10, seenChange = -2;
            bool haveRaw = false;
            while (_run && gen == Volatile.Read(ref _gen))
            {
                long t0 = Stopwatch.GetTimestamp();
                double now = _clock.Elapsed.TotalSeconds;
                float dt = (float)(now - last);
                SoftEffect e; Rgb b; bool on, kbOn, mic; Rgb nc; double nUntil, nStart, charge, changeAt; float speed; CustomEffect cu;
                lock (_gate)
                {
                    e = _effect; b = _base; on = _effectOn; nc = _notifyColor; nUntil = _notifyUntil; nStart = _notifyStart; speed = _speed;
                    cu = _custom; kbOn = _kbOn; mic = _micPulse; charge = _chargeStart; changeAt = _changeAt;
                }
                phase += dt * speed;   // hız değişince zıplamasın
                last = now;

                bool notifying = now < nUntil;
                bool allowStatus = kbOn && !Quiet;
                bool charging = allowStatus && charge >= 0 && now - charge < 1.8;
                bool micOn = allowStatus && mic;
                if (!on && !notifying && !charging && !micOn)
                {
                    // Bildirim bitti ve efekt yok: sabit renge dön, motoru kapat.
                    try { Write(b, gen); } catch { }
                    lock (_gate) { if (gen == _gen && !_effectOn && _clock.Elapsed.TotalSeconds >= _notifyUntil && !(_micPulse && _kbOn && !Quiet)) { _run = false; _thread = null; } }
                    if (!_run || gen != Volatile.Read(ref _gen)) break;
                    Thread.Sleep(33);
                    continue;
                }

                Rgb frame;
                if (notifying)
                {
                    frame = ((now - nStart) * 4) % 1 < 0.5 ? nc : new Rgb(0, 0, 0);
                }
                else if (charging)
                {
                    // Yeşil dolum: 0,7 sn'de karanlıktan tam parlaklığa dolar, kalan sürede söner.
                    double p = (now - charge) / 1.8;
                    double k = p < 0.7 ? 0.5 - 0.5 * Math.Cos(Math.PI * p / 0.7) : 1 - (p - 0.7) / 0.3;
                    frame = Scale(new Rgb(62, 232, 58), 0.03 + 0.97 * Math.Clamp(k, 0, 1));
                }
                else if (micOn)
                {
                    frame = Scale(new Rgb(255, 0, 0), 0.06 + 0.94 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * now / 3.0)));
                }
                else
                {
                    var inp = new LightInputs { Custom = cu };
                    if (e == SoftEffect.Temperature) { try { inp.CpuTemp = _cpuTemp(); } catch { } }
                    if (NeedsAudio(e))
                    {
                        inp.Audio = _audio.Sample(dt);
                        inp.Bass = _audio.Bass; inp.Mid = _audio.Mid; inp.Treble = _audio.Treble; inp.Beat = _audio.Beat;
                    }
                    if (NeedsKeys(e)) { inp.SinceKey = _keys.SinceLastPress; inp.KeysPerSecond = _keys.KeysPerSecond; }
                    if (NeedsScreen(e) && _screen != null) inp.Screen = _screen.Current;
                    if (e == SoftEffect.Focus) inp.Elapsed = changeAt >= 0 ? now - changeAt : now;
                    if (NeedsNet(e)) FillNet(ref inp, now, dt); else _net = null;
                    if (e == SoftEffect.ThermalTide) inp.TempRate = TempRate(now);
                    frame = Compute(e, phase, b, inp);

                    // Efekt değişti: önceki kareden yeni efekte 300 ms yumuşak geçiş.
                    if (changeAt != seenChange)
                    {
                        seenChange = changeAt;
                        fadeFrom = haveRaw ? raw : b;
                        fadeStart = now;
                    }
                    raw = frame; haveRaw = true;
                    double f = (now - fadeStart) / FadeSeconds;
                    if (f < 1) frame = Mix(fadeFrom, frame, 0.5 - 0.5 * Math.Cos(Math.PI * Math.Clamp(f, 0, 1)));
                }

                frame = ApplyGamma(frame);
                LastFrame = frame;
                // EC değeri 7 bit (renk/2): aynı değeri tekrar yazma.
                if (frame.R >> 1 != pr || frame.G >> 1 != pg || frame.B >> 1 != pb)
                {
                    long w0 = Stopwatch.GetTimestamp();
                    try { Write(frame, gen); } catch { }
                    LastWriteMs = (Stopwatch.GetTimestamp() - w0) * 1000.0 / Stopwatch.Frequency;
                    pr = frame.R >> 1; pg = frame.G >> 1; pb = frame.B >> 1;
                }
                double spent = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                Thread.Sleep((int)Math.Max(1, PeriodMs - spent));
            }
        }

        /// <summary>İndirme feneri girdisi: ağ hızı, darbe fazı ve aktarım bitişi (yalnız bu efekt seçiliyken çağrılır).</summary>
        private void FillNet(ref LightInputs inp, double now, float dt)
        {
            if (_net == null) { _net = new NetRateMeter(); _netActive = false; _netEnded = false; _netStopAt = -1; }
            double bps = _net.BytesPerSecond();
            // Histerezis: 150 KB/sn üstünde aktarım başlar, 40 KB/sn altı 2 sn sürerse biter.
            if (!_netActive)
            {
                if (bps > 150_000) { _netActive = true; _netEnded = false; _netStopAt = -1; }
            }
            else if (bps >= 40_000) _netStopAt = -1;
            else
            {
                if (_netStopAt < 0) _netStopAt = now;
                if (now - _netStopAt > 2) { _netActive = false; _netEnded = true; _netStopAt = now; }
            }

            if (_netActive)
            {
                float n = (float)Math.Clamp(Math.Log10(Math.Max(bps, 1e5) / 1e5) / 3.0, 0, 1);
                _netPhase += dt * (1.0 + 4.0 * n);   // saniyede 1 ile 5 darbe
                inp.NetRate = Math.Max(0.02f, n);
                inp.NetPhase = _netPhase;
                inp.SinceNetStop = 1e9;
            }
            else
            {
                inp.NetRate = 0;
                inp.SinceNetStop = _netEnded ? now - _netStopAt : 1e9;
            }
        }

        /// <summary>Son ~30 saniyedeki sıcaklık değişim hızı (°C/dk); veri azken 0.</summary>
        private double TempRate(double now)
        {
            if (now - _tempSampleAt >= 1)
            {
                _tempSampleAt = now;
                try { _tempHist.Enqueue((now, _cpuTemp())); } catch { }
                while (_tempHist.Count > 0 && now - _tempHist.Peek().t > 30) _tempHist.Dequeue();
            }
            if (_tempHist.Count < 2) return 0;
            var first = _tempHist.Peek();
            (double t, int temp) last = default;
            foreach (var x in _tempHist) last = x;
            double span = last.t - first.t;
            return span < 8 ? 0 : (last.temp - first.temp) / span * 60.0;
        }

        /// <summary>Algısal parlaklık düzeltmesi: renk tonunu bozmadan, en parlak kanalın parlaklığına gamma uygular.</summary>
        private static Rgb ApplyGamma(Rgb c)
        {
            int m = Math.Max(c.R, Math.Max(c.G, c.B));
            if (m == 0 || m == 255) return c;
            double k = Math.Pow(m / 255.0, Gamma - 1);
            return new Rgb((byte)(c.R * k + 0.5), (byte)(c.G * k + 0.5), (byte)(c.B * k + 0.5));
        }

        /// <summary>"Kendi efektin": renk listesi, geçiş türü ve süreye göre renk üretir.</summary>
        public static Rgb CustomColor(CustomEffect ce, double t, Rgb fallback)
        {
            if (ce == null || ce.Colors == null || ce.Colors.Count == 0) return fallback;
            var pal = ce.Colors.ToArray();
            double sec = Math.Max(0.2, ce.Seconds);
            if (pal.Length == 1) return ce.Mode == CustomMode.Breathe ? Scale(pal[0], 0.06 + 0.94 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * t / sec))) : pal[0];
            switch (ce.Mode)
            {
                case CustomMode.Breathe:
                {
                    double pos = t / sec;
                    int i = (int)Math.Floor(pos) % pal.Length;
                    double f = pos - Math.Floor(pos);
                    return Scale(pal[i], 0.04 + 0.96 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * f)));
                }
                case CustomMode.Flash:
                    return pal[(int)Math.Floor(t / sec) % pal.Length];
                default:
                    return Sweep(pal, t, sec);
            }
        }

        /// <summary>Hem motor hem önizleme bunu kullanır; t saniye cinsinden (hızla çarpılmış).</summary>
        public static Rgb Compute(SoftEffect e, double t, Rgb b, LightInputs inp)
        {
            switch (e)
            {
                case SoftEffect.Breathe:
                    return Scale(b, 0.06 + 0.94 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 3.0)));
                case SoftEffect.Rainbow:
                    return Hue(t * 60);
                case SoftEffect.Wave:
                    return Hue(t * 140);
                case SoftEffect.Heartbeat:
                {
                    double p = t % 1.2;
                    double k = Math.Max(Math.Exp(-Math.Pow(p / 0.07, 2)), 0.65 * Math.Exp(-Math.Pow((p - 0.28) / 0.07, 2)));
                    return Scale(b, 0.05 + 0.95 * k);
                }
                case SoftEffect.Blink:
                    return t % 1.0 < 0.5 ? b : new Rgb(0, 0, 0);
                case SoftEffect.Temperature:
                    return TempColor(inp.CpuTemp);
                case SoftEffect.Police:
                    return (int)(t * 4) % 2 == 0 ? new Rgb(255, 0, 0) : new Rgb(0, 40, 255);
                case SoftEffect.Fire:
                {
                    double n = Noise(t * 3.0);
                    return new Rgb((byte)(255 * (0.55 + 0.45 * n)), (byte)(40 + 90 * n * n), 0);
                }
                case SoftEffect.Music:
                {
                    // Üç frekans bandı rengi kurar; bas vuruşu kısa sıcak bir vurgu ekler.
                    double m = Math.Max(0.001, Math.Max(inp.Bass, Math.Max(inp.Mid, inp.Treble)));
                    var spectral = new Rgb((byte)(255 * Math.Pow(inp.Bass / m, 1.35)),
                        (byte)(255 * Math.Pow(inp.Mid / m, 1.35)), (byte)(255 * Math.Pow(inp.Treble / m, 1.35)));
                    var color = Mix(spectral, new Rgb(255, 205, 120), Math.Clamp(inp.Beat * 0.72, 0, 0.72));
                    double glow = 0.035 + 0.62 * Math.Clamp(inp.Audio, 0, 1) + 0.36 * Math.Clamp(inp.Beat, 0, 1);
                    return Scale(color, Math.Clamp(glow, 0.035, 1));
                }
                case SoftEffect.ScreenSync:
                    return inp.Screen;
                case SoftEffect.MusicBass:
                {
                    // Her bas vuruşu seçili renkte belirgin nabız; arada müziğin seviyesi hafifçe görünür.
                    double beat = Math.Clamp(inp.Beat, 0, 1);
                    var hit = Mix(b, new Rgb(255, 220, 150), beat * 0.58);
                    return Scale(hit, 0.055 + 0.24 * Math.Clamp(inp.Bass, 0, 1) + 0.70 * beat);
                }
                case SoftEffect.MusicSpectrum:
                {
                    // Bas, orta ve tiz ayrı renklerle akar; kick anında kısa beyaz vurguyla müziğe kilitlenir.
                    double r = inp.Bass, g = inp.Mid, bl = inp.Treble, m = Math.Max(r, Math.Max(g, bl));
                    if (m < 0.025) return new Rgb(0, 0, 0);
                    var c = new Rgb((byte)(255 * Math.Pow(r / m, 1.6)), (byte)(255 * Math.Pow(g / m, 1.6)), (byte)(255 * Math.Pow(bl / m, 1.6)));
                    c = Mix(c, new Rgb(230, 245, 255), Math.Clamp(inp.Beat * 0.65, 0, 0.65));
                    return Scale(c, Math.Clamp(0.06 + 0.72 * Math.Clamp(inp.Audio, 0, 1) + 0.30 * Math.Clamp(inp.Beat, 0, 1), 0, 1));
                }
                case SoftEffect.Custom:
                    return CustomColor(inp.Custom, t, b);
                case SoftEffect.Rain:
                    return RainColor(t);
                case SoftEffect.DoubleStar:
                {
                    // Sıcak (amber) ve soğuk (mavi) iki zarf farklı periyotlarda döner; toplanınca kesişim beyaza gider.
                    double warm = Math.Pow(0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 7.3), 1.5);
                    double cool = Math.Pow(0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 11.1 + 1.7), 1.5);
                    double r = 255 * warm + 40 * cool, g = 150 * warm + 110 * cool, bl = 20 * warm + 255 * cool;
                    return Add(new Rgb(6, 4, 10), r, g, bl);
                }
                case SoftEffect.Focus:
                    return FocusColor(inp.Elapsed);
                case SoftEffect.DownloadBeacon:
                {
                    if (inp.NetRate > 0)
                    {
                        // Kısa mavi darbe: hız arttıkça darbeler sıklaşır (faz motordan gelir).
                        double f = inp.NetPhase - Math.Floor(inp.NetPhase);
                        double k = Math.Pow(Math.Max(0, 1 - f / 0.35), 2);
                        return Scale(new Rgb(20, 120, 255), 0.05 + 0.95 * k);
                    }
                    if (inp.SinceNetStop < 14)
                        return Scale(new Rgb(62, 232, 58), 0.05 + 0.95 * Math.Exp(-inp.SinceNetStop / 4.0));   // aktarım bitti: uzun yeşil sönüm
                    return Scale(new Rgb(20, 120, 255), 0.04);
                }
                case SoftEffect.ThermalTide:
                {
                    // Sıcaklığın kendisi değil değişim hızı: ısınırken amber yükselir, soğurken mavi çekilir, sabitken soluk nötr.
                    double r = inp.TempRate;
                    double wave = 0.88 + 0.12 * Math.Sin(2 * Math.PI * t / 4.0);
                    var neutral = Scale(new Rgb(200, 212, 225), (0.09 + 0.04 * Math.Sin(2 * Math.PI * t / 7.0)));
                    double up = SmoothStep(0.8, 2.5, r), down = SmoothStep(0.8, 2.5, -r);
                    if (up > 0) return Mix(neutral, Scale(new Rgb(255, 150, 10), (0.2 + 0.8 * Math.Clamp(r / 12.0, 0, 1)) * wave), up);
                    if (down > 0) return Mix(neutral, Scale(new Rgb(30, 120, 255), (0.2 + 0.8 * Math.Clamp(-r / 10.0, 0, 1)) * wave), down);
                    return neutral;
                }
                case SoftEffect.KeyFlash:
                {
                    // Tuşta kısa, net bir vuruş; beyaz çekirdek seçili renge karışıp yumuşakça söner.
                    double age = Math.Max(0, inp.SinceKey);
                    double impact = Math.Exp(-age * 8.5);
                    double tail = Math.Exp(-age * 2.4);
                    var flash = Mix(b, new Rgb(235, 248, 255), 0.82 * impact);
                    return Scale(flash, 0.045 + 0.82 * impact + 0.13 * tail);
                }
                case SoftEffect.Typing:
                {
                    // Tempo yükseldikçe soğuk camgöbeğinden amber ve kırmızıya akar.
                    double rate = Math.Max(0, inp.KeysPerSecond);
                    double warm = SmoothStep(1.2, 4.0, rate);
                    double hot = SmoothStep(4.5, 8.5, rate);
                    var cool = Mix(b, new Rgb(35, 205, 255), 0.52);
                    var amber = Mix(cool, new Rgb(255, 142, 24), warm);
                    var color = Mix(amber, new Rgb(255, 38, 22), hot);
                    double age = Math.Max(0, inp.SinceKey);
                    double activity = Math.Exp(-age * 1.15);
                    double cadence = Math.Clamp(rate / 7.0, 0, 1);
                    double glow = 0.055 + activity * (0.45 + 0.45 * cadence);
                    return Scale(color, glow);
                }
                case SoftEffect.Sakura: return Sweep(Themes[SoftEffect.Sakura], t, 2.5);
                case SoftEffect.Sunset: return Sweep(Themes[SoftEffect.Sunset], t, 3.0);
                case SoftEffect.Ocean: return Sweep(Themes[SoftEffect.Ocean], t, 3.0);
                case SoftEffect.Aurora: return Sweep(Themes[SoftEffect.Aurora], t, 3.5);
                case SoftEffect.Lava: return Scale(Sweep(Themes[SoftEffect.Lava], t, 1.6), 0.75 + 0.25 * Noise(t * 2));
                case SoftEffect.Neon: return Sweep(Themes[SoftEffect.Neon], t, 0.9);
                case SoftEffect.PinkBreathe:
                case SoftEffect.SunsetBreathe:
                    return Scale(Themes[e][0], 0.06 + 0.94 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 3.0)));
                default:
                    return b;
            }
        }

        // ---- Yeni efekt yardımcıları (hepsi t'nin saf fonksiyonu; durum tutmaz) ----

        private static double Hash01(long n, int salt)
        {
            ulong x = unchecked((ulong)n * 0x9E3779B97F4A7C15UL + (ulong)salt * 0xBF58476D1CE4E5B9UL);
            x ^= x >> 30; x *= 0xBF58476D1CE4E5B9UL; x ^= x >> 27; x *= 0x94D049BB133111EBUL; x ^= x >> 31;
            return (x >> 11) / (double)(1UL << 53);
        }

        private static double SmoothStep(double a, double b, double x)
        {
            double k = Math.Clamp((x - a) / (b - a), 0, 1);
            return k * k * (3 - 2 * k);
        }

        /// <summary>Kanalları toplar (taşan 255'te kırpılır); üst üste gelen ışık şiddetleri birleşir.</summary>
        private static Rgb Add(Rgb baseColor, double r, double g, double b) =>
            new Rgb((byte)Math.Clamp(baseColor.R + r, 0, 255), (byte)Math.Clamp(baseColor.G + g, 0, 255), (byte)Math.Clamp(baseColor.B + b, 0, 255));

        /// <summary>Yağmur: üç şeritte düzensiz aralıklı damlalar; her biri kısa beyaz parlama + maviye kayan uzun sönüm.</summary>
        private static Rgb RainColor(double t)
        {
            double r = 0, g = 0, b = 0;
            double[] len = { 1.1, 1.7, 2.3 };
            for (int lane = 0; lane < 3; lane++)
            {
                double shifted = t + lane * 0.37;
                // Bu şeritte hâlâ görünür olabilecek son iki zaman dilimine bak (sönüm bir sonraki dilime taşar).
                long n0 = (long)Math.Floor(shifted / len[lane]);
                for (long n = n0 - 1; n <= n0; n++)
                {
                    if (Hash01(n, lane + 1) > 0.72) continue;                       // bazı dilimlerde damla yok
                    double offset = Hash01(n, lane + 11) * len[lane] * 0.6;
                    double age = shifted - (n * len[lane] + offset);
                    if (age < 0 || age > 3) continue;
                    double flash = Math.Exp(-age / 0.06);
                    double tail = Math.Exp(-age / 0.8);
                    r += 255 * flash + 10 * tail;
                    g += 255 * flash + 90 * tail;
                    b += 255 * flash + 230 * tail;
                }
            }
            return Add(new Rgb(0, 5, 18), r, g, b);
        }

        /// <summary>Odak (Pomodoro): 25 dk çalışma (yeşilden ambere), mola başında üç turkuaz nabız, 5 dk soluk turkuaz.</summary>
        private static Rgb FocusColor(double elapsed)
        {
            const double Work = 25 * 60, Break = 5 * 60;
            double p = elapsed % (Work + Break);
            var turquoise = new Rgb(0, 230, 200);
            if (p < Work)
            {
                double f = p / Work;
                var c = Mix(new Rgb(62, 232, 58), new Rgb(255, 176, 0), f);
                return Scale(c, 0.9 + 0.1 * Math.Cos(2 * Math.PI * p / 8.0));
            }
            double q = p - Work;
            if (q < 9)
                return Scale(turquoise, 0.05 + 0.95 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * q / 3.0)));   // 3 sn'lik üç nabız
            return Scale(turquoise, 0.14 + 0.05 * Math.Cos(2 * Math.PI * q / 10.0));
        }

        /// <summary>Tema paletleri; arayüz düğmelerinin gradyanı da buradan çizilir.</summary>
        public static readonly System.Collections.Generic.Dictionary<SoftEffect, Rgb[]> Themes = new System.Collections.Generic.Dictionary<SoftEffect, Rgb[]>
        {
            [SoftEffect.Sakura] = new[] { new Rgb(255, 110, 168), new Rgb(255, 158, 207), new Rgb(200, 107, 250), new Rgb(139, 92, 246) },
            [SoftEffect.Sunset] = new[] { new Rgb(255, 110, 168), new Rgb(255, 126, 95), new Rgb(254, 180, 123) },
            [SoftEffect.PinkBreathe] = new[] { new Rgb(255, 110, 168) },
            [SoftEffect.SunsetBreathe] = new[] { new Rgb(255, 126, 95) },
            [SoftEffect.Ocean] = new[] { new Rgb(0, 198, 255), new Rgb(0, 114, 255), new Rgb(0, 245, 212) },
            [SoftEffect.Aurora] = new[] { new Rgb(62, 232, 58), new Rgb(0, 245, 212), new Rgb(123, 97, 255), new Rgb(200, 107, 250) },
            [SoftEffect.Lava] = new[] { new Rgb(255, 42, 0), new Rgb(255, 122, 0), new Rgb(179, 0, 0) },
            [SoftEffect.Neon] = new[] { new Rgb(255, 0, 160), new Rgb(0, 240, 255), new Rgb(180, 255, 0) },
        };

        public static bool IsTheme(SoftEffect e) => Themes.ContainsKey(e);

        /// <summary>Palet renkleri arasında yumuşak (kosinüs) geçiş; her renkte 'period' saniye.</summary>
        private static Rgb Sweep(Rgb[] pal, double t, double period)
        {
            double pos = t / period;
            int i = (int)Math.Floor(pos) % pal.Length;
            double f = pos - Math.Floor(pos);
            f = 0.5 - 0.5 * Math.Cos(Math.PI * f);
            return Mix(pal[i], pal[(i + 1) % pal.Length], f);
        }

        /// <summary>50°C yeşil → 70°C sarı → 85°C+ kırmızı.</summary>
        public static Rgb TempColor(int t)
        {
            if (t <= 50) return new Rgb(62, 232, 58);
            if (t <= 70)
            {
                double k = (t - 50) / 20.0;
                return new Rgb((byte)(62 + (255 - 62) * k), (byte)(232 - (232 - 200) * k), (byte)(58 * (1 - k)));
            }
            if (t <= 85)
            {
                double k = (t - 70) / 15.0;
                return new Rgb(255, (byte)(200 * (1 - k)), 0);
            }
            return new Rgb(255, 0, 0);
        }

        private static double Noise(double x)
        {
            // Yumuşak sözde-rastgele titreme (birkaç sinüsün toplamı), 0..1
            double v = Math.Sin(x * 1.7) + 0.6 * Math.Sin(x * 3.9 + 1.3) + 0.35 * Math.Sin(x * 7.3 + 2.1);
            return Math.Clamp((v + 1.95) / 3.9, 0, 1);
        }

        private static Rgb Mix(Rgb a, Rgb b, double k) =>
            new Rgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));

        private static Rgb Scale(Rgb c, double k) =>
            new Rgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

        public static Rgb Hue(double h)
        {
            h = ((h % 360) + 360) % 360;
            double x = 1 - Math.Abs(h / 60 % 2 - 1);
            (double r, double g, double bl) = h < 60 ? (1.0, x, 0.0) : h < 120 ? (x, 1.0, 0.0) : h < 180 ? (0.0, 1.0, x)
                : h < 240 ? (0.0, x, 1.0) : h < 300 ? (x, 0.0, 1.0) : (1.0, 0.0, x);
            return new Rgb((byte)(r * 255), (byte)(g * 255), (byte)(bl * 255));
        }
    }

    /// <summary>
    /// Ağ hızı ölçer (indirme + yükleme, bayt/sn): çalışır durumdaki gerçek bağdaştırıcıların sayaçlarının farkı.
    /// Yalnız İndirme feneri efekti seçiliyken oluşturulur; yarım saniyede bir okur, 30 sn'de bir bağdaştırıcı listesini yeniler.
    /// </summary>
    internal sealed class NetRateMeter
    {
        private NetworkInterface[] _nics = Array.Empty<NetworkInterface>();
        private long _prev = -1;
        private long _prevTicks;
        private double _rate;
        private long _scanTicks;

        public double BytesPerSecond()
        {
            long now = Stopwatch.GetTimestamp();
            if (_prev >= 0 && (now - _prevTicks) * 1000.0 / Stopwatch.Frequency < 500) return _rate;
            try
            {
                if (_nics.Length == 0 || (now - _scanTicks) / (double)Stopwatch.Frequency > 30)
                {
                    _scanTicks = now;
                    var list = new System.Collections.Generic.List<NetworkInterface>();
                    foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                        if (n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                            && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel) list.Add(n);
                    _nics = list.ToArray();
                }
                long total = 0;
                foreach (var n in _nics)
                {
                    var st = n.GetIPv4Statistics();
                    total += st.BytesReceived + st.BytesSent;
                }
                if (_prev >= 0)
                {
                    double sec = (now - _prevTicks) / (double)Stopwatch.Frequency;
                    _rate = sec > 0 && total >= _prev ? (total - _prev) / sec : 0;
                }
                _prev = total;
                _prevTicks = now;
            }
            catch { _rate = 0; }
            return _rate;
        }
    }
}
