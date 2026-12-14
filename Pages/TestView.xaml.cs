using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonsterFan.Controls;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    public partial class TestView : UserControl
    {
        private StressTest _test;
        private Func<string> _label;

        public event Action<string> Status;

        public TestView()
        {
            InitializeComponent();
        }

        /// <param name="label">O anki ayarların kısa özeti, ör. "Fan: Özel · Güç: Performans".</param>
        public void Attach(StressTest test, Func<string> label)
        {
            _test = test;
            _label = label;
            _test.Finished += r =>
            {
                StartButton.Content = "Testi başlat";
                LeftText.Text = "--";
                Progress.ScaleX = 0;
                Status?.Invoke(r.Aborted ? "Test durduruldu." : $"Test bitti: ortalama {r.CpuAvg}°C, puan {r.Score}");
                Refresh();
            };
            Refresh();
        }

        /// <summary>Sıcaklık sensörü (Clevo sürücüsü) yoksa test başlatılamaz: örnek gelmediği için zaten kendiliğinden kesilirdi.</summary>
        public void SetAvailable(bool ok)
        {
            StartButton.IsEnabled = ok;
            if (!ok) StartButton.ToolTip = "Stres testi sıcaklık okumasına ihtiyaç duyar; Clevo sürücüsüne bağlanılamadığı için kullanılamıyor.";
        }

        private int SelectedSeconds => D60.IsChecked == true ? 60 : D300.IsChecked == true ? 300 : 120;

        private void Start_Click(object sender, RoutedEventArgs e)
        {
            if (_test == null) return;
            if (_test.Running) { _test.Stop(); return; }
            _test.Start(SelectedSeconds, _label());
            StartButton.Content = "Durdur";
            Status?.Invoke("Stres testi çalışıyor…");
            Refresh();
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (_test == null) return;
            _test.Clear();
            Refresh();
        }

        /// <summary>Her saniye ana pencereden.</summary>
        public void Tick()
        {
            if (_test == null || !_test.Running) return;
            int left = Math.Max(0, _test.Duration - _test.Elapsed);
            LeftText.Text = $"{left / 60}:{left % 60:00}";
            var last = _test.Samples.LastOrDefault();
            if (last != null) TempText.Text = $"{last.CpuTemp}°";
            ScoreText.Text = $"{_test.LiveScore:0}";
            Progress.ScaleX = Math.Clamp(_test.Elapsed / (double)_test.Duration, 0, 1);
            DrawChart();
        }

        private void Refresh()
        {
            if (_test == null) return;
            ResultList.Children.Clear();
            var results = _test.Results;
            double best = results.Count > 0 ? results.Max(r => r.Score) : 0;
            for (int i = 0; i < results.Count; i++) ResultList.Children.Add(Row(results[i], i, best));
            if (results.Count == 0)
                ResultList.Children.Add(new TextBlock
                {
                    Text = "Sonuçlar burada listelenir: ortalama ve en yüksek sıcaklık, fan hızı ve performans puanı.",
                    Foreground = (Brush)FindResource("Muted"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
                });
            DrawChart();
        }

        private void DrawChart()
        {
            if (_test == null) return;
            var series = new List<(IReadOnlyList<byte>, Color, bool)>();
            var results = _test.Results.Take(RunChart.Palette.Length - (_test.Running ? 1 : 0)).ToList();
            for (int i = 0; i < results.Count; i++) series.Add((results[i].Temps, RunChart.Palette[i % RunChart.Palette.Length], false));
            int max = results.Select(r => r.Seconds).DefaultIfEmpty(SelectedSeconds).Max();
            if (_test.Running)
            {
                series.Add((_test.Samples.Select(s => (byte)s.CpuTemp).ToList(), Colors.White, true));
                max = Math.Max(max, _test.Duration);
            }
            Chart.SetData(series, max);
        }

        private UIElement Row(StressResult r, int index, double best)
        {
            var color = index < RunChart.Palette.Length ? RunChart.Palette[index] : Colors.Gray;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(color), Margin = new Thickness(0, 4, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            g.Children.Add(dot);

            var sp = new StackPanel();
            Grid.SetColumn(sp, 1);
            sp.Children.Add(new TextBlock
            {
                Text = r.Label + (r.Aborted ? "  (yarıda kesildi)" : ""), FontFamily = new FontFamily("Bahnschrift"), FontSize = 13.5,
                FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            int pct = best > 0 ? (int)Math.Round(r.Score / best * 100) : 0;
            sp.Children.Add(new TextBlock
            {
                Text = $"Ort. {r.CpuAvg}°  ·  En yüksek {r.CpuMax}°  ·  Fan {r.RpmAvg} RPM",
                FontSize = 12, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 3, 0, 0),
            });
            sp.Children.Add(new TextBlock
            {
                Text = $"Puan {r.Score:0} (%{pct})  ·  {r.Seconds / 60}:{r.Seconds % 60:00}  ·  {r.When:dd.MM HH:mm}",
                FontSize = 12, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 2, 0, 0),
            });
            g.Children.Add(sp);

            return new Border
            {
                Child = g, Background = (Brush)FindResource("PanelHi"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "Ortalama, testin ikinci yarısının (sıcaklık oturduktan sonra) ortalamasıdır. Puandaki yüzde, listedeki en hızlı teste göredir: %100'ün altı, o ayarda işlemcinin daha yavaş çalıştığını gösterir.",
            };
        }
    }
}
