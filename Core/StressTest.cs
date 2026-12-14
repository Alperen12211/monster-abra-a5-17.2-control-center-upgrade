using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace MonsterFan.Core
{
    /// <summary>Bir stres testinin sonucu: hangi ayarlarla, kaç derece, ne kadar performans.</summary>
    public sealed class StressResult
    {
        public DateTime When { get; set; }
        public string Label { get; set; } = "";
        public int Seconds { get; set; }
        public int CpuAvg { get; set; }        // son yarının ortalaması (ısınma bittikten sonra)
        public int CpuMax { get; set; }
        public int GpuMax { get; set; }
        public int RpmAvg { get; set; }
        public double Score { get; set; }      // milyon işlem / saniye
        public bool Aborted { get; set; }
        public List<byte> Temps { get; set; } = new List<byte>();
    }

    /// <summary>
    /// Tüm mantıksal çekirdeklere kayan nokta yükü verir. Sıcaklık örneklerini ana pencerenin
    /// saniyelik okumasından alır (EC'yi ikinci kez okumamak için).
    /// </summary>
    public sealed class StressTest
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonsterFan", "testler.json");

        // Yük iş parçacıkları _run'a bakar; test "çalışıyor" durumu _active'tir. Süre ve zaman aşımı sistem saatinden
        // (DateTime) değil monoton Stopwatch'tan ölçülür; sensör okuması kesilse bile Tick() ve işçilerin kendi sınırı testi bitirir.
        private const double SensorTimeoutSeconds = 5;
        private Thread[] _workers = Array.Empty<Thread>();
        private volatile bool _run;
        private volatile bool _active;
        private long _ops;
        private readonly Stopwatch _clock = new Stopwatch();
        private double _lastSampleAt;
        private int _duration;
        private int _hotSeconds;
        private readonly List<FanStatus> _samples = new List<FanStatus>();
        private string _label = "";

        public List<StressResult> Results { get; private set; } = new List<StressResult>();
        public bool Running => _active;
        public int Elapsed => _active ? (int)_clock.Elapsed.TotalSeconds : 0;
        public int Duration => _duration;
        public IReadOnlyList<FanStatus> Samples => _samples;

        /// <summary>Test bitince (normal ya da güvenlik nedeniyle) çağrılır.</summary>
        public event Action<StressResult> Finished;

        public void Load()
        {
            try { if (File.Exists(FilePath)) Results = JsonSerializer.Deserialize<List<StressResult>>(File.ReadAllText(FilePath)) ?? Results; }
            catch { }
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Results));
            }
            catch { }
        }

        public void Clear()
        {
            Results.Clear();
            Save();
        }

        public void Start(int seconds, string label)
        {
            if (_active) return;
            _duration = seconds;
            _label = label;
            _samples.Clear();
            _hotSeconds = 0;
            Interlocked.Exchange(ref _ops, 0);
            _clock.Restart();
            _lastSampleAt = 0;
            _active = true;
            _run = true;
            _workers = Enumerable.Range(0, Environment.ProcessorCount).Select(_ =>
            {
                var t = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "MonsterFan.Stress" };
                t.Start();
                return t;
            }).ToArray();
        }

        public void Stop() => Finish(aborted: true);

        /// <summary>
        /// Ana pencerenin saniyelik zamanlayıcısı; sensör okuması başarılı olsun olmasın çağrılır.
        /// Süre dolduysa, işçiler kendi sınırına çarpıp durduysa ya da ~5 sn örnek gelmediyse yükü keser.
        /// </summary>
        public void Tick()
        {
            if (!_active) return;
            double now = _clock.Elapsed.TotalSeconds;
            if (now >= _duration) { Finish(aborted: false); return; }
            if (!_run) { Finish(aborted: true); return; }
            if (now - _lastSampleAt >= SensorTimeoutSeconds) Finish(aborted: true);
        }

        /// <summary>Ana pencerenin saniyelik okuması.</summary>
        public void Sample(FanStatus s)
        {
            if (!_active) return;
            _lastSampleAt = _clock.Elapsed.TotalSeconds;
            _samples.Add(s);
            // Güvenlik: 99°C'de 5 saniye kalırsa testi kes.
            _hotSeconds = s.CpuTemp >= 99 ? _hotSeconds + 1 : 0;
            if (_hotSeconds >= 5) { Finish(aborted: true); return; }
            if (_clock.Elapsed.TotalSeconds >= _duration) Finish(aborted: false);
        }

        public double LiveScore
        {
            get
            {
                double sec = Math.Max(1, _clock.Elapsed.TotalSeconds);
                return Interlocked.Read(ref _ops) / sec / 1e6;
            }
        }

        private void Finish(bool aborted)
        {
            if (!_active) return;
            double sec = Math.Max(1, _clock.Elapsed.TotalSeconds);
            double score = Interlocked.Read(ref _ops) / sec / 1e6;
            _run = false;
            _active = false;
            _clock.Stop();
            foreach (var t in _workers) t.Join(200);

            var tail = _samples.Skip(_samples.Count / 2).ToList();
            var r = new StressResult
            {
                When = DateTime.Now,
                Label = _label,
                Seconds = (int)sec,
                CpuAvg = tail.Count > 0 ? (int)Math.Round(tail.Average(x => x.CpuTemp)) : 0,
                CpuMax = _samples.Count > 0 ? _samples.Max(x => x.CpuTemp) : 0,
                GpuMax = _samples.Count > 0 ? _samples.Max(x => x.GpuTemp) : 0,
                RpmAvg = tail.Count > 0 ? (int)Math.Round(tail.Average(x => x.CpuRpm)) : 0,
                Score = Math.Round(score, 1),
                Aborted = aborted,
                Temps = _samples.Select(x => (byte)x.CpuTemp).ToList(),
            };
            Results.Insert(0, r);
            if (Results.Count > 12) Results.RemoveRange(12, Results.Count - 12);
            Save();
            Finished?.Invoke(r);
        }

        private void Work()
        {
            double a = 1.0001, b = 0.9999, c = 0.5;
            // Ana pencere donsa bile işçiler süre + 3 sn sonra kendiliğinden durur.
            long hardLimit = (long)((_duration + 3) * 1000.0);
            while (_run)
            {
                if (_clock.ElapsedMilliseconds > hardLimit) { _run = false; break; }
                for (int i = 0; i < 200_000; i++)
                {
                    c = c * a + b;
                    c = Math.Sqrt(c * c + 1.0) - c * 0.5;
                    a = a * 0.999999 + 0.000001;
                }
                Interlocked.Add(ref _ops, 200_000);
            }
            GC.KeepAlive(c);
        }
    }
}
