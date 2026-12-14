using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MonsterFan.Controls;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    /// <summary>
    /// Canlı sistem izleyici. Yalnızca sayfa görünürken saniyede bir örnekler; örnekleme arayüzü kilitlememek için arka planda yapılır.
    /// </summary>
    public partial class MonitorView : UserControl
    {
        private readonly SystemMonitor _mon = new SystemMonitor();
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private bool _busy;
        private Border[] _coreFill;
        private Border[] _coreTrack;
        private readonly Dictionary<Sparkline, List<double>> _recent = new Dictionary<Sparkline, List<double>>();

        // En çok kullananlar: yalnız sayfa görünürken, 2 saniyede bir, arka planda
        private readonly TopProcesses _top = new TopProcesses();
        private readonly DispatcherTimer _topTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        private bool _topBusy;

        public MonitorView()
        {
            InitializeComponent();
            _timer.Tick += async (s, e) => await TickAsync();
            _topTimer.Tick += async (s, e) => await TopTickAsync();
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) { _timer.Start(); _topTimer.Start(); _ = TickAsync(); _ = TopTickAsync(); }
                else { _timer.Stop(); _topTimer.Stop(); _mon.Reset(); _top.Reset(); }
            };
        }

        /// <summary>Program kapanırken sayaçları bırak.</summary>
        public void Shutdown()
        {
            _timer.Stop();
            _topTimer.Stop();
            _mon.Dispose();
        }

        private void TopSort_Checked(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) _ = TopTickAsync();
        }

        private async Task TopTickAsync()
        {
            if (_topBusy) return;
            _topBusy = true;
            try
            {
                bool byRam = TopByRam.IsChecked == true;
                var list = await Task.Run(() => _top.Sample(8, byRam));
                if (IsVisible) ShowTop(list, byRam);
            }
            catch { }
            finally { _topBusy = false; }
        }

        private void ShowTop(List<TopEntry> list, bool byRam)
        {
            TopList.Children.Clear();
            double maxRam = list.Count > 0 ? Math.Max(1, list.Max(x => x.RamMb)) : 1;
            foreach (var t in list)
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
                var name = new TextBlock
                {
                    Text = t.Name + (t.Count > 1 ? $"  ×{t.Count}" : ""), FontFamily = new FontFamily("Bahnschrift"), FontSize = 13.5,
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = t.Count > 1 ? $"{t.Name}: {t.Count} süreç, toplamları gösteriliyor." : t.Name,
                };
                var cpu = new TextBlock
                {
                    Text = $"%{t.Cpu:0.#}", FontFamily = new FontFamily("Bahnschrift"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center, Foreground = t.Cpu >= 50 ? new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x20)) : (Brush)FindResource("Text"),
                };
                var ram = new TextBlock
                {
                    Text = t.RamMb >= 1024 ? $"{t.RamMb / 1024:0.0} GB" : $"{t.RamMb:0} MB", FontFamily = new FontFamily("Bahnschrift"), FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Muted"),
                };
                double frac = byRam ? t.RamMb / maxRam : Math.Clamp(t.Cpu / 100.0, 0, 1);
                var bar = new Grid { Height = 5, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x23, 0x27)) });
                bar.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(2.5), Background = (Brush)FindResource("Accent"), HorizontalAlignment = HorizontalAlignment.Left,
                    Width = Math.Max(2, 156 * Math.Clamp(frac, 0, 1)),
                });
                Grid.SetColumn(cpu, 1); Grid.SetColumn(ram, 2); Grid.SetColumn(bar, 3);
                g.Children.Add(name); g.Children.Add(cpu); g.Children.Add(ram); g.Children.Add(bar);
                TopList.Children.Add(g);
            }
            if (list.Count == 0)
                TopList.Children.Add(new TextBlock { Text = "Okunuyor…", FontSize = 12, Foreground = (Brush)FindResource("Muted") });
        }

        private async Task TickAsync()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                var snap = await Task.Run(() => _mon.Sample());
                if (IsVisible) Show(snap);
            }
            catch { }
            finally { _busy = false; }
        }

        private void Show(MonitorSnapshot s)
        {
            // İşlemci
            CpuText.Text = $"{s.Cpu:0}";
            CpuSpark.Push(s.Cpu);
            BuildCores(s.Cores.Length);
            for (int i = 0; i < s.Cores.Length && i < _coreFill.Length; i++)
            {
                double v = s.Cores[i];
                _coreFill[i].Height = Math.Max(1, 44 * v / 100.0);
                _coreFill[i].Background = v >= 90 ? new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x4D)) : v >= 70 ? new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x20)) : (Brush)FindResource("Accent");
                _coreTrack[i].ToolTip = $"Çekirdek {i + 1}: %{v:0}";
            }
            CoreCaption.Text = $"ÇEKİRDEKLER ({s.Cores.Length} mantıksal)";

            if (s.ClockMHz > 0)
            {
                ClockText.Text = (s.ClockMHz / 1000.0).ToString("0.00");
                ClockSpark.Max = Math.Max(2, Math.Ceiling(Math.Max(s.ClockMHz / 1000.0, ClockSpark.Max - 0.001)));
                ClockSpark.Push(s.ClockMHz / 1000.0);
            }
            else ClockText.Text = "--";

            // Bellek
            RamText.Text = $"{s.RamUsedGb:0.0} / {s.RamTotalGb:0.0}";
            RamSub.Text = $"%{s.RamPercent:0} dolu";
            RamSpark.Push(s.RamPercent);

            // Ekran kartı: sayaç yoksa kartları gizle, bellek kartı genişlesin
            bool gpu = s.Gpu >= 0;
            GpuCard.Visibility = gpu ? Visibility.Visible : Visibility.Collapsed;
            VramCard.Visibility = gpu && s.VramUsedGb >= 0 ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumnSpan(RamCard, gpu ? (VramCard.Visibility == Visibility.Visible ? 2 : 3) : 6);
            if (gpu)
            {
                Grid.SetColumnSpan(GpuCard, VramCard.Visibility == Visibility.Visible ? 2 : 3);
                Grid.SetColumn(GpuCard, VramCard.Visibility == Visibility.Visible ? 2 : 3);
                GpuText.Text = $"{s.Gpu:0}";
                GpuSpark.Push(s.Gpu);
            }
            if (VramCard.Visibility == Visibility.Visible)
            {
                if (s.VramTotalGb > 0)
                {
                    VramText.Text = $"{s.VramUsedGb:0.0} / {s.VramTotalGb:0.0}";
                    VramSub.Text = $"%{s.VramUsedGb / s.VramTotalGb * 100:0} dolu";
                    VramSpark.Push(Math.Min(100, s.VramUsedGb / s.VramTotalGb * 100));
                }
                else
                {
                    VramText.Text = $"{s.VramUsedGb:0.0}";
                    VramSub.Text = "Toplam bellek okunamadı";
                    VramSpark.Max = Math.Max(1, Math.Ceiling(Math.Max(s.VramUsedGb, VramSpark.Max - 0.001)));
                    VramSpark.Push(s.VramUsedGb);
                }
            }

            // Disk ve ağ (ölçek son değerlere göre)
            Rate(DiskReadText, DiskReadSpark, s.DiskRead);
            Rate(DiskWriteText, DiskWriteSpark, s.DiskWrite);
            Rate(NetDownText, NetDownSpark, s.NetDown);
            Rate(NetUpText, NetUpSpark, s.NetUp);
        }

        private void BuildCores(int n)
        {
            if (_coreFill != null && _coreFill.Length == n) return;
            CoreBars.Children.Clear();
            CoreBars.Columns = Math.Max(1, n);
            _coreFill = new Border[n];
            _coreTrack = new Border[n];
            for (int i = 0; i < n; i++)
            {
                var fill = new Border { VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(2), Height = 1 };
                var track = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x23, 0x27)), CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(1.5, 0, 1.5, 0), Child = fill,
                };
                _coreFill[i] = fill;
                _coreTrack[i] = track;
                CoreBars.Children.Add(track);
            }
        }

        private void Rate(TextBlock text, Sparkline spark, double bytesPerSec)
        {
            text.Text = FormatRate(bytesPerSec);
            if (!_recent.TryGetValue(spark, out var list)) _recent[spark] = list = new List<double>();
            list.Add(bytesPerSec);
            if (list.Count > 60) list.RemoveAt(0);
            // Ölçek: son değerlerin en yükseği, en az 100 KB/sn; grafik sıfırdan başlar
            spark.Max = Math.Max(100 * 1024, list.Max() * 1.15);
            spark.Push(bytesPerSec);
        }

        private static string FormatRate(double b)
        {
            if (b >= 1073741824) return $"{b / 1073741824:0.0} GB/sn";
            if (b >= 1048576) return $"{b / 1048576:0.0} MB/sn";
            if (b >= 1024) return $"{b / 1024:0} KB/sn";
            return $"{b:0} B/sn";
        }
    }
}
