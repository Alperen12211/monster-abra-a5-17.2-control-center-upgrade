using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace MonsterFan.Core
{
    public sealed class TopEntry
    {
        public string Name = "";
        public int Count;          // aynı adı taşıyan süreç sayısı (ör. tarayıcının alt süreçleri)
        public double Cpu;         // toplam işlemci yüzdesi (Görev Yöneticisi gibi: tüm mantıksal çekirdeklere göre)
        public double RamMb;       // WorkingSet64
    }

    /// <summary>
    /// En çok kaynak kullanan uygulamalar: CPU = TotalProcessorTime farkı / geçen süre / çekirdek sayısı, RAM = WorkingSet64.
    /// Aynı adlı süreçler tek satırda toplanır. Erişilemeyen (korumalı) süreçler atlanır. Bloklayıcıdır; arka planda çağır.
    /// </summary>
    public sealed class TopProcesses
    {
        private Dictionary<int, TimeSpan> _prevCpu = new Dictionary<int, TimeSpan>();
        private long _prevTicks;
        private readonly object _lock = new object();

        /// <summary>Sayfa gizlenince çağrılır; bir sonraki örnek eski veriyle ortalama alınmasın.</summary>
        public void Reset()
        {
            lock (_lock) { _prevCpu = new Dictionary<int, TimeSpan>(); _prevTicks = 0; }
        }

        public List<TopEntry> Sample(int take, bool byRam)
        {
            lock (_lock)
            {
                long now = Stopwatch.GetTimestamp();
                double wall = _prevTicks == 0 ? 0 : (now - _prevTicks) / (double)Stopwatch.Frequency;
                var cur = new Dictionary<int, TimeSpan>();
                var groups = new Dictionary<string, TopEntry>(StringComparer.OrdinalIgnoreCase);
                int cores = Environment.ProcessorCount;
                foreach (var p in Process.GetProcesses())
                {
                    using (p)
                    {
                        try
                        {
                            if (p.Id == 0) continue;   // Boşta süreci
                            string name = p.ProcessName;
                            double ram = p.WorkingSet64 / 1048576.0;
                            double cpu = 0;
                            try
                            {
                                var t = p.TotalProcessorTime;
                                cur[p.Id] = t;
                                if (wall > 0.2 && _prevCpu.TryGetValue(p.Id, out var before) && t >= before)
                                    cpu = (t - before).TotalSeconds / wall / cores * 100.0;
                            }
                            catch { }   // yetki yok: yalnız RAM'i sayılır
                            if (!groups.TryGetValue(name, out var e)) groups[name] = e = new TopEntry { Name = name };
                            e.Count++;
                            e.Cpu += cpu;
                            e.RamMb += ram;
                        }
                        catch { }
                    }
                }
                _prevCpu = cur;
                _prevTicks = now;
                var ordered = byRam ? groups.Values.OrderByDescending(x => x.RamMb) : groups.Values.OrderByDescending(x => x.Cpu).ThenByDescending(x => x.RamMb);
                return ordered.Take(take).ToList();
            }
        }
    }
}
