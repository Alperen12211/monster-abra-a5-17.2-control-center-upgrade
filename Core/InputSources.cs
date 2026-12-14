using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MonsterFan.Core
{
    /// <summary>
    /// Bilgisayardan çıkan sesin seviyesi (WASAPI loopback: hoparlöre gideni dinler, mikrofon kullanmaz).
    /// Yalnızca bir efekt bunu istediğinde açılır.
    /// </summary>
    public sealed class AudioLevel : IDisposable
    {
        private WasapiLoopbackCapture _cap;
        private float _peak, _level, _avg = 0.05f;
        private readonly object _gate = new object();

        public bool Running => _cap != null;

        public void Start()
        {
            if (_cap != null) return;
            try
            {
                _cap = new WasapiLoopbackCapture();
                _cap.DataAvailable += OnData;
                _cap.RecordingStopped += (s, e) => { };
                _cap.StartRecording();
            }
            catch { _cap = null; }
        }

        public void Stop()
        {
            var c = _cap;
            _cap = null;
            if (c == null) return;
            try { c.StopRecording(); c.Dispose(); } catch { }
            _level = _bassLvl = _midLvl = _trebLvl = _beat = 0;
        }

        // Bant ayırma: tek kutuplu alçak geçiren süzgeçler (bas < ~150 Hz, orta < ~2 kHz, tiz geri kalan).
        private float _lp1a, _lp1b, _lp2;
        private double _eBass, _eMid, _eTreb;
        private int _nSamples;
        private float _bassAvg = 0.02f, _midAvg = 0.02f, _trebAvg = 0.01f, _bassFast;
        private float _bassLvl, _midLvl, _trebLvl, _beat;
        private double _sinceBeat = 1;

        /// <summary>Bas / orta / tiz seviyeleri (0..1) ve bas vuruşu zarfı (vuruşta 1, hızla söner). Sample() ile güncellenir.</summary>
        public float Bass => _bassLvl;
        public float Mid => _midLvl;
        public float Treble => _trebLvl;
        public float Beat => _beat;

        private void OnData(object sender, WaveInEventArgs e)
        {
            var fmt = _cap?.WaveFormat;
            if (fmt == null || fmt.Encoding != WaveFormatEncoding.IeeeFloat) return;
            int ch = Math.Max(1, fmt.Channels);
            float ka = 1f - (float)Math.Exp(-2 * Math.PI * 150 / fmt.SampleRate);
            float kb = 1f - (float)Math.Exp(-2 * Math.PI * 2000 / fmt.SampleRate);
            float peak = 0;
            double eb = 0, em = 0, et = 0; int n = 0;
            for (int i = 0; i + 4 * ch <= e.BytesRecorded; i += 4 * ch)
            {
                float x = 0;
                for (int c = 0; c < ch; c++)
                {
                    float v = BitConverter.ToSingle(e.Buffer, i + 4 * c);
                    if (Math.Abs(v) > peak) peak = Math.Abs(v);
                    x += v;
                }
                x /= ch;
                _lp1a += ka * (x - _lp1a);
                _lp1b += ka * (_lp1a - _lp1b);       // iki kutup: bas daha keskin ayrılır
                _lp2 += kb * (x - _lp2);
                float bass = _lp1b, mid = _lp2 - _lp1b, tre = x - _lp2;
                eb += bass * bass; em += mid * mid; et += tre * tre; n++;
            }
            lock (_gate)
            {
                _peak = Math.Max(_peak, peak);
                _eBass += eb; _eMid += em; _eTreb += et; _nSamples += n;
            }
        }

        /// <summary>0..1 arası; ortalamaya göre normalize edilir, böylece düşük sesle de tepki verir.</summary>
        public float Sample(float dt)
        {
            float p; double eb, em, et; int n;
            lock (_gate)
            {
                p = _peak; _peak = 0;
                eb = _eBass; em = _eMid; et = _eTreb; n = _nSamples;
                _eBass = _eMid = _eTreb = 0; _nSamples = 0;
            }
            _avg += (p - _avg) * Math.Min(1f, dt * 0.5f);
            float target = Math.Clamp(p / Math.Max(0.08f, _avg * 2.2f), 0, 1);
            // hızlı yükselme, yavaş düşüş
            _level = target > _level ? target : _level + (target - _level) * Math.Min(1f, dt * 6f);

            float rb = n > 0 ? (float)Math.Sqrt(eb / n) : 0, rm = n > 0 ? (float)Math.Sqrt(em / n) : 0, rt = n > 0 ? (float)Math.Sqrt(et / n) : 0;
            _bassAvg += (rb - _bassAvg) * Math.Min(1f, dt * 0.5f);
            _midAvg += (rm - _midAvg) * Math.Min(1f, dt * 0.5f);
            _trebAvg += (rt - _trebAvg) * Math.Min(1f, dt * 0.5f);
            _bassLvl = Follow(_bassLvl, Math.Clamp(rb / Math.Max(0.015f, _bassAvg * 2.2f), 0, 1), dt);
            _midLvl = Follow(_midLvl, Math.Clamp(rm / Math.Max(0.01f, _midAvg * 2.2f), 0, 1), dt);
            _trebLvl = Follow(_trebLvl, Math.Clamp(rt / Math.Max(0.005f, _trebAvg * 2.2f), 0, 1), dt);

            // Yeterince belirgin bir bas başlangıcını yakala; kick'in üst harmonikleri eşik yüzünden kaybolmasın.
            _sinceBeat += dt;
            float onset = rb - _bassFast;
            bool bassDominant = rb > (rm + rt) * 0.50f;
            if (bassDominant && rb > 0.011f && onset > Math.Max(0.005f, _bassFast * 0.38f) && _sinceBeat > 0.18) { _beat = 1; _sinceBeat = 0; }
            _bassFast += (rb - _bassFast) * Math.Min(1f, dt * (rb > _bassFast ? 7f : 2.5f));
            _beat *= (float)Math.Exp(-dt * 5.2);
            return _level;
        }

        private static float Follow(float cur, float target, float dt) =>
            target > cur ? target : cur + (target - cur) * Math.Min(1f, dt * 6f);

        public void Dispose() => Stop();
    }

    /// <summary>
    /// Tuş vuruşlarını sayar (hangi tuşa basıldığını kaydetmez). Windows tuşu kilidi de burada.
    /// Global klavye kancası yalnızca bir efekt ya da Windows kilidi açıkken kurulur.
    /// </summary>
    public sealed class KeyActivity : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
        private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string name);

        private readonly HookProc _proc;
        private IntPtr _hook;
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private readonly double[] _recent = new double[64];
        private int _head;
        private double _lastPress = -10;

        public bool CountKeys { get; set; }
        public bool BlockWinKey { get; set; }

        public KeyActivity() { _proc = Hook; }

        /// <summary>Kancayı gerektiği kadar açık tutar. UI iş parçacığından çağrılmalı.</summary>
        public void Update()
        {
            bool need = CountKeys || BlockWinKey;
            if (need && _hook == IntPtr.Zero)
                _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            else if (!need && _hook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
        }

        private IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
            {
                int vk = Marshal.ReadInt32(lParam);
                if (BlockWinKey && (vk == VK_LWIN || vk == VK_RWIN)) return (IntPtr)1;
                if (CountKeys)
                {
                    double now = _sw.Elapsed.TotalSeconds;
                    lock (_recent)
                    {
                        _recent[_head] = now;
                        _head = (_head + 1) % _recent.Length;
                        _lastPress = now;
                    }
                }
            }
            return CallNextHookEx(_hook, code, wParam, lParam);
        }

        /// <summary>Son tuştan bu yana geçen süre (saniye).</summary>
        public double SinceLastPress
        {
            get { lock (_recent) return _sw.Elapsed.TotalSeconds - _lastPress; }
        }

        /// <summary>Son 1,5 saniyedeki saniye başına tuş sayısı; yazma efektinin tepkisini canlı tutar.</summary>
        public double KeysPerSecond
        {
            get
            {
                double now = _sw.Elapsed.TotalSeconds;
                int n = 0;
                lock (_recent) foreach (var t in _recent) if (t > 0 && now - t <= 1.5) n++;
                return n / 1.5;
            }
        }

        public void Dispose()
        {
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
