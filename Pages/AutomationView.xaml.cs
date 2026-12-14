using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    public partial class AutomationView : UserControl
    {
        private AppSettings _s;
        private bool _syncing;

        public event Action TestNotify;

        private static readonly PowerMode?[] PowerCycle = { PowerMode.Performance, PowerMode.Entertainment, PowerMode.Quiet, PowerMode.PowerSaving, null };
        private static readonly FanMode?[] FanCycle = { FanMode.Max, FanMode.Custom, FanMode.Auto, FanMode.Silent, null };
        private static readonly SoftEffect?[] LightCycle =
        {
            null, SoftEffect.Static, SoftEffect.Rainbow, SoftEffect.Music, SoftEffect.KeyFlash, SoftEffect.Temperature, SoftEffect.Fire, SoftEffect.Breathe,
            SoftEffect.ScreenSync, SoftEffect.MusicBass, SoftEffect.MusicSpectrum,
            SoftEffect.Rain, SoftEffect.DoubleStar, SoftEffect.Focus, SoftEffect.DownloadBeacon, SoftEffect.ThermalTide,
        };

        public AutomationView()
        {
            InitializeComponent();
        }

        public void Attach(AppSettings s)
        {
            _s = s;
            _syncing = true;
            OptBattery.IsChecked = s.BatteryAuto;
            OptNight.IsChecked = s.NightAuto;
            OptHot.IsChecked = s.NotifyHot;
            OptLowBat.IsChecked = s.NotifyBattery;
            OptMic.IsChecked = s.NotifyMic;
            OptCharge.IsChecked = s.NotifyCharge;
            _syncing = false;
            UpdateNight();
            BuildList();
        }

        public void ShowActive(Override o) =>
            ActiveRule.Text = o == null ? "" : "● Şu an devrede: " + o.Reason;

        // ---------- Profil listesi ----------

        private void BuildList()
        {
            ProfileList.Children.Clear();
            if (_s.Profiles.Count == 0)
            {
                ProfileList.Children.Add(new TextBlock
                {
                    Text = "Henüz profil yok. Örneğin oyununu ekle: açınca Performans + Maksimum fan, kapatınca eski ayarların.",
                    Foreground = (Brush)FindResource("Muted"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 0),
                });
                return;
            }
            foreach (var p in _s.Profiles) ProfileList.Children.Add(Row(p));
        }

        private UIElement Row(AppProfile p)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            var card = new Border
            {
                Background = (Brush)FindResource("PanelHi"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 8, 10), Child = g,
            };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var sw = new CheckBox
            {
                Style = (Style)FindResource("Switch"), IsChecked = p.Enabled, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Bu profili geçici olarak kapatıp açar; listeden silmez.",
            };
            sw.Click += (s, e) => { p.Enabled = sw.IsChecked == true; _s.Save(); };
            g.Children.Add(sw);

            var name = new TextBlock
            {
                Text = Path.GetFileNameWithoutExtension(p.Exe), FontFamily = new FontFamily("Bahnschrift"), FontSize = 15, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = p.Exe,
            };
            Grid.SetColumn(name, 1);
            g.Children.Add(name);

            // Etiketler (güç, fan, ışık, renk, Hz, parlaklık) ikinci satırda, sığmazsa alta kayar.
            var chips = new WrapPanel { Margin = new Thickness(4, 10, 0, -6) };
            chips.Children.Add(Chip(() => "Güç: " + (p.Power is PowerMode pm ? PowerView.ModeName(pm) : "dokunma"),
                () => { p.Power = Next(PowerCycle, p.Power); },
                "Bu program açıkken kullanılacak güç modu. Tıklayarak değiştir; 'dokunma' seçersen güç modu değişmez."));
            chips.Children.Add(Chip(() => "Fan: " + (p.Fan is FanMode fm ? FanName(fm) : "dokunma"),
                () => { p.Fan = Next(FanCycle, p.Fan); },
                "Bu program açıkken kullanılacak fan modu. Tıklayarak değiştir; 'dokunma' seçersen fan modu değişmez."));
            chips.Children.Add(Chip(() => "Işık: " + (p.Light is SoftEffect le ? LightName(le) : "dokunma"),
                () => { p.Light = Next(LightCycle, p.Light); },
                "Bu program açıkken klavye efekti. Tıklayarak değiştir; 'dokunma' seçersen klavye değişmez."));
            chips.Children.Add(ColorChip(p));
            chips.Children.Add(Chip(() => "Hz: " + (p.Hz is int hz ? hz + " Hz" : "dokunma"),
                () => { p.Hz = NextValue(HzCycle(), p.Hz); },
                "Bu program açıkken laptopun kendi ekranının yenileme hızı. Tıklayarak değiştir; 'dokunma' seçersen hız değişmez. Program kapanınca önceki hıza dönülür."));
            chips.Children.Add(Chip(() => "Parlaklık: " + (p.Brightness is int br ? "%" + br : "dokunma"),
                () => { p.Brightness = NextValue(BrightCycle, p.Brightness); },
                "Bu program açıkken laptopun kendi ekranının parlaklığı. Tıklayarak değiştir; 'dokunma' seçersen parlaklık değişmez. Program kapanınca önceki parlaklığa dönülür."));
            Grid.SetRow(chips, 1);
            Grid.SetColumnSpan(chips, 3);
            g.Children.Add(chips);

            var del = new Button
            {
                Style = (Style)Resources["IconButton"], ToolTip = "Bu profili listeden siler.",
                Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L9,9 M9,0 L0,9"), StrokeThickness = 1.5, Stroke = Brushes.Gray },
            };
            del.Click += (s, e) => { _s.Profiles.Remove(p); _s.Save(); BuildList(); };
            Grid.SetColumn(del, 2);
            g.Children.Add(del);
            return card;
        }

        /// <summary>Profilin ışık rengi: tıklayınca palet menüsü açılır.</summary>
        private Button ColorChip(AppProfile p)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            var txt = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(dot); content.Children.Add(txt);
            void Refresh()
            {
                if (p.Color is Rgb c) { dot.Fill = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)); dot.Visibility = Visibility.Visible; txt.Text = "Renk"; }
                else { dot.Visibility = Visibility.Collapsed; txt.Text = "Renk: dokunma"; }
            }
            Refresh();
            var b = new Button { Style = (Style)Resources["Chip"], Content = content, Margin = new Thickness(0, 0, 6, 6),
                ToolTip = "Bu program açıkken klavyenin taban rengi (Sabit, Nefes, Tuş vuruşu gibi renk kullanan efektlerde). Tıklayıp paletten seç; 'dokunma' seçersen senin rengin kalır." };
            b.Click += (s, e) =>
            {
                var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                var none = new MenuItem { Header = "Dokunma (kendi rengim)" };
                none.Click += (s2, a) => { p.Color = null; _s.Save(); Refresh(); };
                menu.Items.Add(none);
                foreach (var (name, color) in KeyboardView.Palette)
                {
                    var col = color;
                    var head = new StackPanel { Orientation = Orientation.Horizontal };
                    head.Children.Add(new System.Windows.Shapes.Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(col), Margin = new Thickness(0, 0, 8, 0) });
                    head.Children.Add(new TextBlock { Text = name });
                    var mi = new MenuItem { Header = head };
                    mi.Click += (s2, a) => { p.Color = new Rgb(col.R, col.G, col.B); _s.Save(); Refresh(); };
                    menu.Items.Add(mi);
                }
                menu.IsOpen = true;
            };
            return b;
        }

        private Button Chip(Func<string> text, Action next, string tip)
        {
            var b = new Button { Style = (Style)Resources["Chip"], Content = text(), ToolTip = tip, Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (s, e) => { next(); _s.Save(); b.Content = text(); };
            return b;
        }

        private static readonly int?[] BrightCycle = { null, 30, 50, 70, 100 };

        /// <summary>Dahili ekranın desteklediği hızlar; ekran okunamazsa yaygın değerler.</summary>
        private static int?[] HzCycle()
        {
            var dev = Displays.Internal()?.DeviceName;
            var rates = dev == null ? Array.Empty<int>() : RefreshRate.Available(dev).Where(h => h >= 48).ToArray();
            if (rates.Length == 0) rates = new[] { 60, 120, 144 };
            return new int?[] { null }.Concat(rates.Select(h => (int?)h)).ToArray();
        }

        private static int? NextValue(int?[] cycle, int? cur)
        {
            int i = Array.FindIndex(cycle, x => x == cur);
            return cycle[(i + 1) % cycle.Length];
        }

        private static T? Next<T>(T?[] cycle, T? cur) where T : struct
        {
            int i = Array.FindIndex(cycle, x => Equals(x, cur));
            return cycle[(i + 1) % cycle.Length];
        }

        public static string FanName(FanMode m) => m switch
        {
            FanMode.Silent => "Sessiz", FanMode.Max => "Maksimum", FanMode.Custom => "Özel", _ => "Otomatik",
        };

        public static string LightName(SoftEffect e) => e switch
        {
            SoftEffect.Static => "Sabit", SoftEffect.Rainbow => "Gökkuşağı", SoftEffect.Music => "Müzik", SoftEffect.KeyFlash => "Tuş vuruşu",
            SoftEffect.Temperature => "Sıcaklık", SoftEffect.Fire => "Ateş", SoftEffect.Breathe => "Nefes", SoftEffect.Wave => "Dalga",
            SoftEffect.Heartbeat => "Kalp atışı", SoftEffect.Blink => "Yanıp sönme", SoftEffect.Police => "Polis", SoftEffect.Typing => "Yazma hızı",
            SoftEffect.ScreenSync => "Ekran senkronu", SoftEffect.MusicBass => "Müzik: bas", SoftEffect.MusicSpectrum => "Müzik: spektrum",
            SoftEffect.Rain => "Yağmur", SoftEffect.DoubleStar => "Çift yıldız", SoftEffect.Focus => "Odak",
            SoftEffect.DownloadBeacon => "İndirme feneri", SoftEffect.ThermalTide => "Termal gelgit",
            _ => e.ToString(),
        };

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = AddButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var browse = new MenuItem { Header = "Bilgisayardan .exe seç…" };
            browse.Click += (s, a) => Browse();
            menu.Items.Add(browse);
            menu.Items.Add(new Separator { Background = (Brush)FindResource("Line"), Margin = new Thickness(4) });

            string self = Process.GetCurrentProcess().ProcessName;
            var running = Process.GetProcesses()
                .Where(p => { try { return p.MainWindowHandle != IntPtr.Zero && p.ProcessName != self && p.ProcessName != "explorer"; } catch { return false; } })
                .Select(p => p.ProcessName + ".exe")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(x => !_s.Profiles.Any(pr => pr.Exe.Equals(x, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
            foreach (var exe in running)
            {
                var mi = new MenuItem { Header = exe };
                mi.Click += (s, a) => AddProfile(exe);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        }

        private void Browse()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Programlar (*.exe)|*.exe", Title = "Profil eklenecek programı seç" };
            if (dlg.ShowDialog() == true) AddProfile(Path.GetFileName(dlg.FileName));
        }

        private void AddProfile(string exe)
        {
            if (_s.Profiles.Any(p => p.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))) return;
            _s.Profiles.Add(new AppProfile { Exe = exe });
            _s.Save();
            BuildList();
        }

        // ---------- Kurallar ----------

        private void Option_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            _s.BatteryAuto = OptBattery.IsChecked == true;
            _s.NightAuto = OptNight.IsChecked == true;
            _s.NotifyHot = OptHot.IsChecked == true;
            _s.NotifyBattery = OptLowBat.IsChecked == true;
            _s.NotifyMic = OptMic.IsChecked == true;
            _s.NotifyCharge = OptCharge.IsChecked == true;
            _s.Save();
        }

        private void UpdateNight()
        {
            NightStartText.Text = $"{_s.NightStartHour:00}:00";
            NightEndText.Text = $"{_s.NightEndHour:00}:00";
        }

        private static int Wrap(int h) => (h + 24) % 24;
        private void NightChanged() { UpdateNight(); _s.Save(); }
        private void NightStartDown(object sender, RoutedEventArgs e) { _s.NightStartHour = Wrap(_s.NightStartHour - 1); NightChanged(); }
        private void NightStartUp(object sender, RoutedEventArgs e) { _s.NightStartHour = Wrap(_s.NightStartHour + 1); NightChanged(); }
        private void NightEndDown(object sender, RoutedEventArgs e) { _s.NightEndHour = Wrap(_s.NightEndHour - 1); NightChanged(); }
        private void NightEndUp(object sender, RoutedEventArgs e) { _s.NightEndHour = Wrap(_s.NightEndHour + 1); NightChanged(); }

        private void TestNotify_Click(object sender, RoutedEventArgs e) => TestNotify?.Invoke();
    }
}
