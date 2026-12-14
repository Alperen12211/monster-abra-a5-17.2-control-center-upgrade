using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    /// <summary>Araçlar: oyun modu, bellek temizleyici, açılış uygulamaları.</summary>
    public partial class ToolsView : UserControl
    {
        private AppSettings _s;
        private bool _syncing;

        public event Action<bool> GameToggled;
        public event Action<string> Status;

        public ToolsView()
        {
            InitializeComponent();
        }

        public void Attach(AppSettings s)
        {
            _s = s;
            _syncing = true;
            OptReopen.IsChecked = s.GameReopen;
            _syncing = false;
            BuildGameApps();
            BuildStartup();
        }

        /// <summary>Sayfa açılınca: açılış listesini yeniden oku.</summary>
        public void Refresh()
        {
            if (_s != null) BuildStartup();
        }

        /// <summary>Oyun modu başka yoldan (kısayol, tepsi, makro) değişince anahtarı eşitle; olay tetiklenmez.</summary>
        public void SetGame(bool on, bool busy = false)
        {
            _syncing = true;
            OptGame.IsChecked = on;
            _syncing = false;
            OptGame.IsEnabled = !busy;
        }

        private void Game_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            GameToggled?.Invoke(OptGame.IsChecked == true);
        }

        private void Reopen_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            _s.GameReopen = OptReopen.IsChecked == true;
            _s.Save();
        }

        // ---------- Oyun modu uygulama listesi ----------

        private void BuildGameApps()
        {
            GameAppList.Children.Clear();
            if (_s.GameApps.Count == 0)
            {
                GameAppList.Children.Add(new TextBlock
                {
                    Text = "Liste boş. Oyun modu hiçbir uygulamayı kapatmaz. Kapatmak istediklerini ekle (ör. tarayıcı, sohbet programı).",
                    Foreground = (Brush)FindResource("Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18,
                });
                return;
            }
            foreach (var exe in _s.GameApps.ToList()) GameAppList.Children.Add(GameRow(exe));
        }

        private UIElement GameRow(string exe)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock
            {
                Text = exe, FontFamily = new FontFamily("Bahnschrift"), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = exe + " oyun modu açılınca kapatılır.",
            };
            var del = new Button
            {
                Style = (Style)FindResource("GhostButton"), Content = "Kaldır", Padding = new Thickness(10, 3, 10, 3), FontSize = 12,
                ToolTip = "Bu uygulamayı listeden çıkarır; oyun modu artık kapatmaz.",
            };
            del.Click += (s, e) => { _s.GameApps.Remove(exe); _s.GameForceKill.RemoveAll(x => x.Equals(exe, StringComparison.OrdinalIgnoreCase)); _s.Save(); BuildGameApps(); };
            Grid.SetColumn(del, 2);

            var force = new CheckBox
            {
                Style = (Style)FindResource("Switch"), Content = "Zorla kapat", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0),
                IsChecked = _s.GameForceKill.Contains(exe, StringComparer.OrdinalIgnoreCase),
                ToolTip = "Kapalıyken (önerilen) uygulama yalnızca kibarca kapatılır; kaydetme sorusu çıkarsa sen yanıtlarsın ve uygulama açık kalabilir. "
                    + "Açarsan 4 saniye içinde kapanmadığında zorla sonlandırılır; kaydedilmemiş iş kaybolabilir.",
            };
            force.Click += (s, e) =>
            {
                _s.GameForceKill.RemoveAll(x => x.Equals(exe, StringComparison.OrdinalIgnoreCase));
                if (force.IsChecked == true) _s.GameForceKill.Add(exe);
                _s.Save();
            };
            Grid.SetColumn(force, 1);
            g.Children.Add(name);
            g.Children.Add(force);
            g.Children.Add(del);
            return new Border
            {
                Background = (Brush)FindResource("PanelHi"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 5, 6, 5), Margin = new Thickness(0, 0, 0, 5), Child = g,
            };
        }

        private void AddGameApp_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = AddGameApp, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var browse = new MenuItem { Header = "Bilgisayardan .exe seç…" };
            browse.Click += (s, a) => Browse();
            menu.Items.Add(browse);
            menu.Items.Add(new Separator { Background = (Brush)FindResource("Line"), Margin = new Thickness(4) });
            foreach (var exe in GameApps.RunningWithWindow().Where(x => !_s.GameApps.Contains(x, StringComparer.OrdinalIgnoreCase)))
            {
                var name = exe;
                var mi = new MenuItem { Header = name };
                mi.Click += (s, a) => AddApp(name);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        }

        private void Browse()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Programlar (*.exe)|*.exe", Title = "Oyun modunda kapatılacak programı seç" };
            if (dlg.ShowDialog() == true) AddApp(Path.GetFileName(dlg.FileName).ToLowerInvariant());
        }

        private void AddApp(string exe)
        {
            if (!GameApps.IsAllowedName(exe)) { Status?.Invoke(exe + " bir sistem programı olduğu için eklenemez."); return; }
            if (_s.GameApps.Contains(exe, StringComparer.OrdinalIgnoreCase)) return;
            _s.GameApps.Add(exe);
            _s.Save();
            BuildGameApps();
        }

        // ---------- Bellek ----------

        private async void Mem_Click(object sender, RoutedEventArgs e)
        {
            MemButton.IsEnabled = false;
            MemButton.Content = "Temizleniyor…";
            try
            {
                var r = await System.Threading.Tasks.Task.Run(MemoryCleaner.Clean);
                MemResult.Text = $"Önce {r.BeforeGb:0.0} GB, sonra {r.AfterGb:0.0} GB kullanılıyor"
                    + (r.FreedGb >= 0.05 ? $" ({r.FreedGb:0.0} GB boşaldı)." : " (belirgin fark yok).")
                    + $"\n{r.Trimmed} süreç kısıldı, {r.Skipped} süreç atlandı.";
                Status?.Invoke($"Bellek: {r.BeforeGb:0.0} GB → {r.AfterGb:0.0} GB");
            }
            catch (Exception ex) { MemResult.Text = "Temizlenemedi: " + ex.Message; }
            finally { MemButton.Content = "Belleği boşalt"; MemButton.IsEnabled = true; }
        }

        // ---------- Açılış uygulamaları ----------

        private void RefreshStartup_Click(object sender, RoutedEventArgs e) => BuildStartup();

        private void BuildStartup()
        {
            StartupList.Children.Clear();
            var items = StartupApps.List();
            if (items.Count == 0)
            {
                StartupList.Children.Add(new TextBlock
                {
                    Text = "Açılışta başlayan uygulama bulunamadı.", Foreground = (Brush)FindResource("Muted"), FontSize = 12.5,
                });
                return;
            }
            foreach (var it in items) StartupList.Children.Add(StartupRow(it));
        }

        private UIElement StartupRow(StartupItem it)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var sw = new CheckBox
            {
                Style = (Style)FindResource("Switch"), IsChecked = it.Enabled, VerticalAlignment = VerticalAlignment.Center, IsEnabled = it.CanWrite,
                ToolTip = it.CanWrite
                    ? (it.Enabled ? "Açık: bu uygulama Windows açılırken başlar. Kapatırsan başlamaz; girdi silinmez." : "Kapalı: bu uygulama Windows açılırken başlamaz. Açarsan yeniden başlar.")
                    : it.WhyReadOnly,
            };
            ToolTipService.SetShowOnDisabled(sw, true);   // pasifken de nedeni görünsün
            sw.Click += (s, e) =>
            {
                bool want = sw.IsChecked == true;
                if (StartupApps.SetEnabled(it, want))
                {
                    it.Enabled = want;
                    Status?.Invoke($"{it.Name}: açılışta {(want ? "başlayacak" : "başlamayacak")}");
                }
                else
                {
                    sw.IsChecked = !want;
                    Status?.Invoke(it.Name + " değiştirilemedi (yetki yok).");
                }
            };
            g.Children.Add(sw);

            var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
            text.Children.Add(new TextBlock
            {
                Text = Path.GetFileNameWithoutExtension(it.Name), FontFamily = new FontFamily("Bahnschrift"), FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            text.Children.Add(new TextBlock
            {
                Text = it.Source + "  ·  " + it.Command, FontSize = 11, Foreground = (Brush)FindResource("Muted"), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Grid.SetColumn(text, 1);
            g.Children.Add(text);

            return new Border
            {
                Background = (Brush)FindResource("PanelHi"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 0, 6, 6), Child = g,
                ToolTip = $"{it.Name}\n{it.Source}\n{it.Command}",
            };
        }
    }
}
