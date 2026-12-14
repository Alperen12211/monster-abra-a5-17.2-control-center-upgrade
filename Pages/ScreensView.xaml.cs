using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    /// <summary>
    /// Ekranlar: bağlı her monitör için yenileme hızı ve parlaklık, ayrıca ana ekranın renk ayarı (gama).
    /// Parlaklık işlemleri (WMI, DDC/CI) yavaş olabildiği için hep arka planda yapılır; kaydırıcı en fazla ~150 ms'de bir yazar.
    /// Monitör takılıp çıkarılınca (DisplaySettingsChanged) liste yenilenir.
    /// </summary>
    public partial class ScreensView : UserControl
    {
        private AppSettings _s;
        private bool _syncing;
        private bool _dirty = true;
        private int _scanId;
        private List<MonitorInfo> _monitors = new List<MonitorInfo>();
        private readonly List<BrightnessWriter> _writers = new List<BrightnessWriter>();
        private readonly DispatcherTimer _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };

        public event Action<string> Status;

        /// <summary>Uygulama profili Hz ayarlıyken (profil bitince geri alınacak) otomatik "pilde 60 Hz" bekler.</summary>
        public bool AutoHzSuspended { get; set; }

        public ScreensView()
        {
            InitializeComponent();
            UpdateGammaLabels();
            // Kaydırıcıların ilk yerleşiminde tetiklenen ValueChanged olayları ekran rengini uygulamasın: hazır bayrağı ilk gösterimden sonra kalkar.
            Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(() => _gammaReady = true), DispatcherPriority.ApplicationIdle);
            _debounce.Tick += (s, e) =>
            {
                _debounce.Stop();
                if (IsVisible) Rebuild(); else _dirty = true;
            };
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            IsVisibleChanged += (s, e) => { if (IsVisible && _dirty) Rebuild(); };
        }

        public void Attach(AppSettings s)
        {
            _s = s;
            _syncing = true;
            OptAutoHz.IsChecked = s.AutoRefreshRate;
            OptExtHz.IsChecked = s.ExternalHzBeta;
            _syncing = false;
        }

        /// <summary>Sayfa açılınca: liste eskimişse yeniden tara.</summary>
        public void Refresh()
        {
            if (_dirty || _monitors.Count == 0) Rebuild();
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            // Bu olay arayüz dışı iş parçacığından gelir; monitör takılırken peş peşe birkaç kez tetiklenir.
            Dispatcher.BeginInvoke(new Action(() => { _debounce.Stop(); _debounce.Start(); }));
        }

        // ---------- Monitör kartları ----------

        private async void Rebuild()
        {
            _dirty = false;
            int id = ++_scanId;
            ScanText.Visibility = Visibility.Visible;
            List<MonitorInfo> list;
            try { list = await Task.Run(Displays.List); }
            catch { list = new List<MonitorInfo>(); }
            if (id != _scanId) return;

            _monitors = list;
            foreach (var w in _writers) w.Stop();
            _writers.Clear();
            MonitorList.Children.Clear();
            foreach (var m in list) MonitorList.Children.Add(Card(m, id));
            ScanText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ScanText.Text = "Ekran bulunamadı.";
        }

        private UIElement Card(MonitorInfo m, int scanId)
        {
            var root = new StackPanel();
            var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 12), Child = root };

            // Başlık: ad, çözünürlük, etiketler
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var names = new StackPanel();
            names.Children.Add(new TextBlock
            {
                Text = m.Name, FontFamily = new FontFamily("Bahnschrift"), FontSize = 16, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = "Monitörün adı. Ekranın kendi bilgisinden (EDID) okunur; okunamazsa Windows'un verdiği ad gösterilir.",
            });
            names.Children.Add(new TextBlock
            {
                Text = $"{m.Width} × {m.Height}" + (m.Hz > 1 ? $"  ·  {m.Hz} Hz" : ""), FontSize = 12, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 2, 0, 0),
                ToolTip = "Şu anki çözünürlük ve yenileme hızı.",
            });
            head.Children.Add(names);
            var tags = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            tags.Children.Add(TagBadge(m.Internal ? "DAHİLİ" : "HARİCİ", m.Internal
                ? "Laptopun kendi ekranı."
                : "Kabloyla (HDMI, DisplayPort, USB-C) bağlı harici monitör."));
            if (m.Primary) tags.Children.Add(TagBadge("ANA", "Windows'un ana ekranı: görev çubuğu ve yeni pencereler burada açılır. Aşağıdaki Ekran rengi kartı yalnız bunu etkiler."));
            Grid.SetColumn(tags, 1);
            head.Children.Add(tags);
            root.Children.Add(head);

            // Yenileme hızı
            root.Children.Add(new TextBlock
            {
                Text = "YENİLEME HIZI", Style = (Style)FindResource("Eyebrow"), Margin = new Thickness(0, 14, 0, 6),
                ToolTip = "Ekranın saniyede kaç kez yenilendiği. Yüksek değer oyunda ve kaydırmada daha akıcı görüntü verir, düşük değer pili uzatır. Yalnız bu monitörün mevcut çözünürlüğünün desteklediği hızlar listelenir.",
            });
            var hzPanel = new WrapPanel();
            // Harici monitörde Hz değişimi bazı monitörlerde siyah ekran yapabildiği için isteğe bağlı (beta).
            bool hzAllowed = m.Internal || (_s?.ExternalHzBeta ?? false);
            var rates = hzAllowed ? RefreshRate.Available(m.DeviceName).Where(h => h >= 48).ToArray() : Array.Empty<int>();
            if (!hzAllowed)
                hzPanel.Children.Add(new TextBlock
                {
                    Text = $"Şu an {m.Hz} Hz. Harici monitörde Hz değiştirmek için aşağıdaki \"Harici monitörlerde Hz ayarı (beta)\" anahtarını aç.",
                    FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap,
                });
            foreach (var hz in rates)
            {
                var btn = new Button
                {
                    Style = (Style)FindResource(hz == m.Hz ? "PrimaryButton" : "GhostButton"),
                    Content = $"{hz} Hz", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 6),
                    ToolTip = hz == m.Hz ? $"Şu an kullanılan hız ({hz} Hz)." : $"{m.Name} ekranını {hz} Hz'e alır.",
                };
                int target = hz;
                btn.Click += async (s, e) =>
                {
                    // Uygulama ve doğrulama birkaç saniye sürebilir; arayüz donmasın, çift tıklama olmasın.
                    hzPanel.IsEnabled = false;
                    Status?.Invoke($"{m.Name}: {target} Hz uygulanıyor…");
                    string dev = m.DeviceName;
                    int before = await System.Threading.Tasks.Task.Run(() => RefreshRate.Current(dev));
                    bool ok = await System.Threading.Tasks.Task.Run(() => RefreshRate.Set(target, dev));
                    if (ok && before > 1 && before != target && !ConfirmKeep(m.Name, target, before))
                    {
                        // Onay gelmedi: monitör bu hızı gösteremiyor olabilir (siyah ekran). Eski hıza dön.
                        await System.Threading.Tasks.Task.Run(() => RefreshRate.Set(before, dev));
                        Status?.Invoke($"{m.Name}: onay gelmedi, {before} Hz'e geri dönüldü.");
                    }
                    else
                    {
                        int now = await System.Threading.Tasks.Task.Run(() => RefreshRate.Current(dev));
                        Status?.Invoke(ok ? $"{m.Name}: {target} Hz" : $"Yenileme hızı değiştirilemedi; ekran şu an {now} Hz.");
                    }
                    Rebuild();   // gerçek değeri yeniden oku, doğru düğmeyi işaretle
                };
                hzPanel.Children.Add(btn);
            }
            if (rates.Length == 0 && hzAllowed)
                hzPanel.Children.Add(new TextBlock { Text = "Bu ekranın yenileme hızı listelenemedi.", FontSize = 12, Foreground = (Brush)FindResource("Muted") });
            root.Children.Add(hzPanel);

            // Parlaklık
            var brightBox = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var brightHead = new Grid();
            var brightText = new TextBlock { Text = "--", HorizontalAlignment = HorizontalAlignment.Right, FontFamily = new FontFamily("Bahnschrift"), FontSize = 12.5 };
            brightHead.Children.Add(new TextBlock { Text = "PARLAKLIK", Style = (Style)FindResource("Eyebrow") });
            brightHead.Children.Add(brightText);
            var slider = new Slider
            {
                Style = (Style)FindResource("Thin"), Minimum = 5, Maximum = 100, SmallChange = 1, LargeChange = 10, Value = 100,
                Margin = new Thickness(0, 6, 0, 0), IsEnabled = false,
            };
            brightBox.Children.Add(brightHead);
            brightBox.Children.Add(slider);
            ToolTipService.SetShowOnDisabled(slider, true);
            brightBox.ToolTip = "Parlaklık okunuyor…";
            root.Children.Add(brightBox);

            var writer = new BrightnessWriter(m, slider, brightText, t => Status?.Invoke(t));
            _writers.Add(writer);
            ReadBrightness(m, slider, brightText, brightBox, writer, scanId);
            return card;
        }

        private async void ReadBrightness(MonitorInfo m, Slider slider, TextBlock text, StackPanel box, BrightnessWriter writer, int scanId)
        {
            BrightnessState st;
            try { st = await Task.Run(() => Brightness.Read(m)); }
            catch { st = new BrightnessState(); }
            if (scanId != _scanId) return;
            if (!st.Supported)
            {
                text.Text = "--";
                box.ToolTip = m.Internal
                    ? "Bu panelin parlaklığı Windows üzerinden okunamadı ya da ayarlanamıyor. Klavyedeki parlaklık tuşlarını dene."
                    : "Bu monitör DDC/CI ile parlaklık ayarını desteklemiyor ya da monitör menüsünden DDC/CI kapalı";
                return;
            }
            writer.Load(Math.Clamp(st.Percent, 5, 100));
            slider.IsEnabled = true;
            box.ToolTip = st.Wmi
                ? "Dahili panelin gerçek arka ışık parlaklığı (Windows'un parlaklık ayarıyla aynı). Düşük parlaklık pili uzatır. Sürüklerken kısa aralıklarla uygulanır."
                : "Monitörün kendi parlaklığı (DDC/CI ile, monitörün düğmeleriyle aynı ayar). Monitörler yavaş yanıt verebilir; sürüklerken kısa bir gecikme olması normaldir.";
        }

        private Border TagBadge(string text, string tip) => new Border
        {
            Background = (Brush)FindResource("PanelHi"), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(6, 0, 0, 0),
            Child = new TextBlock { Text = text, FontFamily = new FontFamily("Bahnschrift"), FontSize = 10.5, Foreground = (Brush)FindResource("Muted") },
            ToolTip = tip,
        };

        /// <summary>Kaydırıcı sürüklenirken yazmaları ~150 ms aralıkla, arka planda yapar; en son değer her zaman yazılır.</summary>
        private sealed class BrightnessWriter
        {
            private readonly MonitorInfo _m;
            private readonly Slider _slider;
            private readonly TextBlock _text;
            private readonly Action<string> _status;
            private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            private int _pending = -1;
            private bool _busy, _loading;

            public BrightnessWriter(MonitorInfo m, Slider slider, TextBlock text, Action<string> status)
            {
                _m = m; _slider = slider; _text = text; _status = status;
                _timer.Tick += (s, e) => Flush();
                slider.ValueChanged += (s, e) =>
                {
                    if (_loading) return;
                    _text.Text = $"%{(int)e.NewValue}";
                    _pending = (int)e.NewValue;
                    if (!_timer.IsEnabled) _timer.Start();
                };
            }

            public void Load(int percent)
            {
                _loading = true;
                _slider.Value = percent;
                _text.Text = $"%{percent}";
                _loading = false;
            }

            public void Stop() { _timer.Stop(); _pending = -1; }

            private async void Flush()
            {
                if (_busy) return;
                if (_pending < 0) { _timer.Stop(); return; }
                int v = _pending;
                _pending = -1;
                _busy = true;
                bool ok;
                try { ok = await Task.Run(() => Brightness.Set(_m, v)); }
                catch { ok = false; }
                _busy = false;
                if (!ok) { _status("Parlaklık uygulanamadı: " + _m.Name); _timer.Stop(); return; }
                if (_pending < 0) { _timer.Stop(); _status($"{_m.Name}: parlaklık %{v}"); }
            }
        }

        // ---------- Dahili ekran: otomatik Hz ve uygulama profilleri ----------

        /// <summary>Şarj durumu değişince dahili ekranın yenileme hızı: pilde 60 Hz, prizde en yüksek. Harici monitöre dokunmaz.</summary>
        public void ApplyAutoHz(bool onBattery)
        {
            if (_s == null || !_s.AutoRefreshRate || AutoHzSuspended) return;
            var dev = Displays.Internal()?.DeviceName;
            if (dev == null) return;
            var all = RefreshRate.Available(dev);
            if (all.Length == 0) return;
            int target = onBattery ? (all.Contains(60) ? 60 : all.Min()) : all.Max();
            if (RefreshRate.Current(dev) != target && RefreshRate.Set(target, dev))
            {
                Status?.Invoke($"Dahili ekran {target} Hz ({(onBattery ? "pilde" : "prizde")})");
                _dirty = true;
                if (IsVisible) Rebuild();
            }
        }

        private void ExtHz_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing || _s == null) return;
            _s.ExternalHzBeta = OptExtHz.IsChecked == true;
            _s.Save();
            Rebuild();
        }

        private void AutoHz_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing || _s == null) return;
            _s.AutoRefreshRate = OptAutoHz.IsChecked == true;
            _s.Save();
            ApplyAutoHz(Automator.OnBattery);
        }

        /// <summary>Profil için: dahili ekranın şu anki hızı (yoksa null).</summary>
        public int? InternalHz()
        {
            var dev = Displays.Internal()?.DeviceName;
            if (dev == null) return null;
            int hz = RefreshRate.Current(dev);
            return hz > 1 ? hz : (int?)null;
        }

        /// <summary>
        /// Windows'un "Değişiklikler korunsun mu?" sorusu gibi: 15 sn içinde "Koru"ya basılmazsa false döner ve
        /// çağıran eski hıza döner. Monitör yeni hızı gösteremezse (siyah ekran) kullanıcı hiçbir şey yapmadan kurtulur.
        /// </summary>
        private bool ConfirmKeep(string monitor, int hz, int before)
        {
            int left = 15;
            bool keep = false;
            var text = new TextBlock { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Text"), Margin = new Thickness(0, 6, 0, 16) };
            void Update() => text.Text = $"{monitor} ekranı {hz} Hz'e alındı. Görüntü düzgünse \"Koru\"ya bas. {left} saniye içinde basmazsan {before} Hz'e geri dönülür.";
            Update();
            var keepBtn = new Button { Content = "Koru", Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(0, 0, 8, 0) };
            var undoBtn = new Button { Content = $"Geri al ({before} Hz)", Style = (Style)FindResource("GhostButton") };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(keepBtn); buttons.Children.Add(undoBtn);
            var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            panel.Children.Add(new TextBlock { Text = "YENİ YENİLEME HIZI", Style = (Style)FindResource("Eyebrow") });
            panel.Children.Add(text);
            panel.Children.Add(buttons);
            var dlg = new Window
            {
                Owner = Window.GetWindow(this), WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
                MaxWidth = 460, WindowStartupLocation = WindowStartupLocation.CenterOwner, Topmost = true, ShowInTaskbar = false,
                Background = (Brush)FindResource("Panel"), BorderBrush = (Brush)FindResource("Accent"), BorderThickness = new Thickness(1), Content = panel,
            };
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => { left--; Update(); if (left <= 0) { timer.Stop(); dlg.Close(); } };
            keepBtn.Click += (s, e) => { keep = true; timer.Stop(); dlg.Close(); };
            undoBtn.Click += (s, e) => { timer.Stop(); dlg.Close(); };
            timer.Start();
            dlg.ShowDialog();
            return keep;
        }

        public bool SetInternalHz(int hz)
        {
            var dev = Displays.Internal()?.DeviceName;
            return dev != null && RefreshRate.Set(hz, dev);
        }

        /// <summary>Profil için: dahili panelin şu anki parlaklığı (okunamazsa null). Arka planda çalışır.</summary>
        public Task<int?> InternalBrightnessAsync() => Task.Run<int?>(() =>
        {
            var m = Displays.Internal();
            if (m == null) return null;
            var st = Brightness.Read(m);
            return st.Supported ? st.Percent : (int?)null;
        });

        public Task<bool> SetInternalBrightnessAsync(int percent) => Task.Run(() =>
        {
            var m = Displays.Internal();
            return m != null && Brightness.Set(m, percent);
        });

        // ---------- Ekran rengi (gama rampası) ----------

        private bool _gammaReady;
        private bool _gammaSyncing;

        private void UpdateGammaLabels()
        {
            GmTempText.Text = $"{GmTemp.Value:0} K";
            GmBrightText.Text = $"%{GmBright.Value:0}";
            GmGammaText.Text = (GmGamma.Value / 100.0).ToString("0.00");
        }

        private void Preset_Checked(object sender, RoutedEventArgs e)
        {
            if (!_gammaReady || _gammaSyncing) return;
            var (name, temp, bright, gamma) = ScreenGamma.Presets[int.Parse((string)((RadioButton)sender).Tag)];
            _gammaSyncing = true;
            GmTemp.Value = temp; GmBright.Value = bright; GmGamma.Value = gamma * 100;
            _gammaSyncing = false;
            UpdateGammaLabels();
            ApplyGamma(name);
        }

        /// <summary>Kaydırıcıyla elle ayarlayınca hazır mod seçimi kalkar.</summary>
        private void Gamma_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_gammaReady || _gammaSyncing) return;
            _gammaSyncing = true;
            foreach (var rb in new[] { GmNormal, GmNight, GmFilm, GmGame }) rb.IsChecked = false;
            _gammaSyncing = false;
            UpdateGammaLabels();
            ApplyGamma(null);
        }

        private void ApplyGamma(string preset)
        {
            bool ok = ScreenGamma.Apply(GmTemp.Value, GmBright.Value, GmGamma.Value / 100.0);
            Status?.Invoke(!ok ? "Ekran sürücüsü renk ayarını kabul etmedi."
                : preset == "Normal" ? "Ekran rengi normale döndü."
                : $"Ekran rengi: {preset ?? "özel"} · {GmTemp.Value:0} K, %{GmBright.Value:0}, gama {GmGamma.Value / 100.0:0.00}");
        }

        /// <summary>Program kapanırken: olay aboneliğini bırak, kaydırıcı yazmalarını durdur, ekran rengini tam sıfırla.</summary>
        public void Shutdown()
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _debounce.Stop();
            foreach (var w in _writers) w.Stop();
            ScreenGamma.Reset();
        }
    }
}
