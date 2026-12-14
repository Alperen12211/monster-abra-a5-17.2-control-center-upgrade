using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MonsterFan.Core
{
    public struct HistoryPoint
    {
        public DateTime Time;
        public byte Cpu, Gpu, CpuDuty, GpuDuty;
    }

    /// <summary>Son 24 saatin sıcaklık/fan kaydı: 10 saniyede bir nokta, %AppData%\MonsterFan\gecmis.csv'de saklanır.</summary>
    public sealed class History
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonsterFan", "gecmis.csv");
        private static readonly TimeSpan Window = TimeSpan.FromHours(24);
        private static readonly TimeSpan Step = TimeSpan.FromSeconds(10);

        private readonly List<HistoryPoint> _points = new List<HistoryPoint>();
        private DateTime _lastAdd = DateTime.MinValue, _lastSave = DateTime.Now;
        private int _cpuMax, _gpuMax, _n, _cpuDuty, _gpuDuty;

        public IReadOnlyList<HistoryPoint> Points => _points;

        public void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var cutoff = DateTime.Now - Window;
                foreach (var line in File.ReadLines(FilePath))
                {
                    var p = line.Split(',');
                    if (p.Length < 5 || !long.TryParse(p[0], out var ticks)) continue;
                    var t = new DateTime(ticks);
                    if (t < cutoff) continue;
                    _points.Add(new HistoryPoint { Time = t, Cpu = byte.Parse(p[1]), Gpu = byte.Parse(p[2]), CpuDuty = byte.Parse(p[3]), GpuDuty = byte.Parse(p[4]) });
                }
            }
            catch { }
        }

        /// <summary>Her saniye çağrılır; 10 saniyelik aralığın en yüksek sıcaklığını kaydeder.</summary>
        public bool Add(FanStatus s)
        {
            _cpuMax = Math.Max(_cpuMax, s.CpuTemp);
            _gpuMax = Math.Max(_gpuMax, s.GpuTemp);
            _cpuDuty += s.CpuDuty; _gpuDuty += s.GpuDuty; _n++;
            var now = DateTime.Now;
            if (now - _lastAdd < Step) return false;
            _points.Add(new HistoryPoint
            {
                Time = now, Cpu = (byte)_cpuMax, Gpu = (byte)_gpuMax,
                CpuDuty = (byte)(_cpuDuty / _n), GpuDuty = (byte)(_gpuDuty / _n),
            });
            _lastAdd = now;
            _cpuMax = _gpuMax = _cpuDuty = _gpuDuty = _n = 0;
            var cutoff = now - Window;
            int drop = 0;
            while (drop < _points.Count && _points[drop].Time < cutoff) drop++;
            if (drop > 0) _points.RemoveRange(0, drop);
            if (now - _lastSave > TimeSpan.FromMinutes(10)) Save();
            return true;
        }

        public void Save()
        {
            _lastSave = DateTime.Now;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, _points.Select(p =>
                    string.Join(",", p.Time.Ticks.ToString(CultureInfo.InvariantCulture), p.Cpu, p.Gpu, p.CpuDuty, p.GpuDuty)));
            }
            catch { }
        }

        public (int cpuMax, int gpuMax, int cpuAvg, int gpuAvg, DateTime cpuMaxAt) Stats()
        {
            if (_points.Count == 0) return (0, 0, 0, 0, DateTime.MinValue);
            var top = _points.OrderByDescending(p => p.Cpu).First();
            return (top.Cpu, _points.Max(p => p.Gpu), (int)_points.Average(p => p.Cpu), (int)_points.Average(p => p.Gpu), top.Time);
        }
    }
}
