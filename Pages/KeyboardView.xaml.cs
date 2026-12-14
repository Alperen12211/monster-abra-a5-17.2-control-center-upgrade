using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonsterFan.Controls;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    public partial class KeyboardView : UserControl
    {
        internal static readonly (string name, Color color)[] Palette =
        {
            ("Monster yeşili", Color.FromRgb(62, 232, 58)), ("Beyaz", Color.FromRgb(255, 255, 255)),
            ("Kırmızı", Color.FromRgb(255, 0, 0)), ("Turuncu", Color.FromRgb(255, 110, 0)),
            ("Sarı", Color.FromRgb(255, 220, 0)), ("Camgöbeği", Color.FromRgb(0, 230, 255)),
            ("Mavi", Color.FromRgb(0, 60, 255)), ("Mor", Color.FromRgb(150, 0, 255)),
            ("Pembe", Color.FromRgb(255, 0, 170)), ("Buz mavisi", Color.FromRgb(120, 200, 255)),
        };

        private KeyboardService _kb;
        private AppSettings _settings;
        private LightEngine _engine;
        private AudioLevel _audio;
        private KeyActivity _keys;
        private ScreenColor _screen;
        private (RadioButton rb, SoftEffect fx)[] _radios;
        private KbState _state;
        private bool _syncing;

        public event Action<string> Status;

        public KeyboardView()
        {
            InitializeComponent();
            _radios = new[]
            {
                (FxStatic, SoftEffect.Static), (FxBreathe, SoftEffect.Breathe), (FxRainbow, SoftEffect.Rainbow), (FxWave, SoftEffect.Wave),
                (FxHeart, SoftEffect.Heartbeat), (FxBlink, SoftEffect.Blink), (FxTemp, SoftEffect.Temperature), (FxPolice, SoftEffect.Police),
                (FxFire, SoftEffect.Fire), (FxMusic, SoftEffect.Music), (FxKey, SoftEffect.KeyFlash), (FxTyping, SoftEffect.Typing),
                (FxScreen, SoftEffect.ScreenSync), (FxBass, SoftEffect.MusicBass), (FxSpectrum, SoftEffect.MusicSpectrum),
                (FxRain, SoftEffect.Rain), (FxStars, SoftEffect.DoubleStar), (FxFocus, SoftEffect.Focus),
                (FxBeacon, SoftEffect.DownloadBeacon), (FxTide, SoftEffect.ThermalTide),
            };
            foreach (var (name, color) in Palette)
            {
                var b = new Button { Style = (Style)Resources["Swatch"], Background = new SolidColorBrush(color), ToolTip = name, Tag = color };
                b.Click += (s, e) => PickColor((Color)((Button)s).Tag, apply: true);
                Swatches.Children.Add(b);
            }
            foreach (var (fx, name, tip) in ThemeList)
            {
                var pal = LightEngine.Themes[fx];
                var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                for (int i = 0; i < pal.Length; i++)
                    grad.GradientStops.Add(new GradientStop(Color.FromRgb(pal[i].R, pal[i].G, pal[i].B), pal.Length == 1 ? 0 : i / (double)(pal.Length - 1)));
                if (pal.Length == 1) grad.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(pal[0].R / 3), (byte)(pal[0].G / 3), (byte)(pal[0].B / 3)), 1));
                var label = new TextBlock { Text = name, FontFamily = new FontFamily("Bahnschrift"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
                label.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.9, Color = Colors.Black };
                var border = new Border { Background = grad, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), Child = label, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent };
                var btn = new Button { Content = border, Margin = new Thickness(0, 0, 6, 6), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip, Tag = fx };
                btn.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
                btn.Click += (s, e) => PickTheme(fx);
                ThemeButtons.Children.Add(btn);
            }
        }

        private static readonly (SoftEffect fx, string name, string tip)[] ThemeList =
        {
            (SoftEffect.Sakura, "Sakura", "Kiraz çiçeği pembesinden mora yumuşak geçiş."),
            (SoftEffect.Sunset, "Gün batımı", "Pembe, mercan ve turuncu tonlarında gün batımı geçişi."),
            (SoftEffect.PinkBreathe, "Pembe nefes", "Sakura pembesi nefes alır gibi yavaşça kararıp parlar."),
            (SoftEffect.SunsetBreathe, "Gün batımı nefes", "Mercan rengi nefes alır gibi yavaşça kararıp parlar."),
            (SoftEffect.Ocean, "Okyanus", "Camgöbeği ve derin mavi arasında dalgalanan deniz tonları."),
            (SoftEffect.Aurora, "Aurora", "Kuzey ışıkları: yeşilden turkuaza, mora akan renkler."),
            (SoftEffect.Lava, "Lav", "Kızıl ve turuncu arasında hafif titreyen erimiş lav."),
            (SoftEffect.Neon, "Neon", "Pembe, camgöbeği ve limon yeşili arasında hızlı neon geçişi."),
        };

        // ---------- Kendi efektlerin ----------

        private void BuildCustomButtons()
        {
            CustomButtons.Children.Clear();
            foreach (var ce in _settings.CustomEffects)
            {
                var cur = ce;
                var brd = new Border { Background = CustomBrush(cur), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent };
                var label = new TextBlock { Text = cur.Name, FontFamily = new FontFamily("Bahnschrift"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
                label.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 0.9, Color = Colors.Black };
                brd.Child = label;
                var btn = new Button { Content = brd, Margin = new Thickness(0, 0, 6, 6), Cursor = System.Windows.Input.Cursors.Hand, Tag = cur,
                    ToolTip = "Kendi yaptığın efekt: tıkla uygula. Düzenlemek ya da silmek için sağ tıkla." };
                btn.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
                btn.Click += (s, e) => PickCustom(cur);
                var menu = new ContextMenu();
                var edit = new MenuItem { Header = "Düzenle" };
                edit.Click += (s, e) => EditCustom(cur);
                var del = new MenuItem { Header = "Sil" };
                del.Click += (s, e) => DeleteCustom(cur);
                menu.Items.Add(edit); menu.Items.Add(del);
                btn.ContextMenu = menu;
                CustomButtons.Children.Add(btn);
            }
            var add = new Button { Style = (Style)FindResource("GhostButton"), Content = "+ Yeni efekt", Padding = new Thickness(10, 5, 10, 5), FontSize = 12, Margin = new Thickness(0, 0, 6, 6),
                ToolTip = "2 ile 6 arası renk, geçiş türü ve süre seçerek kendi efektini oluştur. Kaydedince buraya eklenir." };
            add.Click += (s, e) => EditCustom(null);
            CustomButtons.Children.Add(add);
        }

        internal static Brush CustomBrush(CustomEffect ce)
        {
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            int n = ce.Colors.Count;
            for (int i = 0; i < n; i++)
                grad.GradientStops.Add(new GradientStop(Color.FromRgb(ce.Colors[i].R, ce.Colors[i].G, ce.Colors[i].B), n == 1 ? 0 : i / (double)(n - 1)));
            if (n == 1) grad.GradientStops.Add(new GradientStop(Colors.Black, 1));
            return grad;
        }

        private void PickCustom(CustomEffect ce)
        {
            if (_state == null) return;
            _settings.CustomEffectName = ce.Name;
            PickTheme(SoftEffect.Custom);
        }

        private void EditCustom(CustomEffect existing)
        {
            var dlg = new CustomEffectDialog(existing, _settings.CustomEffects) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() != true) return;
            if (dlg.Deleted) DeleteCustom(existing);
            else
            {
                if (existing != null) { existing.Name = dlg.Result.Name; existing.Colors = dlg.Result.Colors; existing.Mode = dlg.Result.Mode; existing.Seconds = dlg.Result.Seconds; }
                else _settings.CustomEffects.Add(dlg.Result);
                _settings.Save();
                BuildCustomButtons();
                PickCustom(existing ?? dlg.Result);
            }
        }

        private void DeleteCustom(CustomEffect ce)
        {
            _settings.CustomEffects.Remove(ce);
            bool wasActive = Fx == SoftEffect.Custom && _settings.CustomEffectName == ce.Name;
            if (wasActive)
            {
                _settings.CustomEffectName = "";
                _syncing = true; FxStatic.IsChecked = true; _syncing = false;
                SetFx(SoftEffect.Static);
            }
            _settings.Save();
            BuildCustomButtons();
            if (wasActive) Apply(); else UpdateUi();
        }

        private void PickTheme(SoftEffect fx)
        {
            if (_state == null) return;
            SetFx(fx);
            _syncing = true;
            foreach (var (r, _) in _radios) r.IsChecked = false;
            PowerSwitch.IsChecked = true;
            _syncing = false;
            _state.On = true;
            Apply();
        }

        private void MarkThemes()
        {
            foreach (Button b in ThemeButtons.Children)
                ((Border)b.Content).BorderBrush = (SoftEffect)b.Tag == Fx ? Brushes.White : Brushes.Transparent;
            foreach (UIElement u in CustomButtons.Children)
                if (u is Button cb && cb.Tag is CustomEffect ce)
                    ((Border)cb.Content).BorderBrush = Fx == SoftEffect.Custom && ce.Name == _settings.CustomEffectName ? Brushes.White : Brushes.Transparent;
        }

        /// <summary>Bildirim ışığı vb. için ana pencere de kullanır.</summary>
        public LightEngine Engine => _engine;

        public void Attach(KeyboardService kb, AppSettings settings, Func<int> cpuTemp, AudioLevel audio, KeyActivity keys)
        {
            _kb = kb;
            _settings = settings;
            _audio = audio;
            _keys = keys;
            if (!kb.Supported)
            {
                Unsupported.Visibility = Visibility.Visible;
                return;
            }
            _screen = new ScreenColor();
            _engine = new LightEngine(kb, cpuTemp, audio, keys, _screen);
            _syncing = true;
            SpeedSlider.Value = Math.Clamp(settings.LightSpeed, 0.25, 3);
            BuildCustomButtons();
            if (!LightEngine.IsTheme(settings.LightEffect) && settings.LightEffect != SoftEffect.Custom) FxRadio(settings.LightEffect).IsChecked = true;
            _syncing = false;
            Refresh();
            // Açılışta kayıtlı rengi bir kez yeniden bas (başka bir program değiştirmiş olabilir).
            try { if (_state != null && _state.On) _kb.Apply(_state); } catch { }
            SyncEngine();
        }

        /// <summary>Fn tuşlarıyla değişmiş olabilir; kayıtlı durumu yeniden okur.</summary>
        public void Refresh()
        {
            if (_kb == null || !_kb.Supported) return;
            try { _state = _kb.Read(); }
            catch (Exception ex) { Status?.Invoke("Klavye durumu okunamadı: " + ex.Message); return; }
            // Tip 6 klavye donanımda tek renk; efektleri LightEngine üretiyor.
            _state.Effect = KbEffect.Single;
            _syncing = true;
            PowerSwitch.IsChecked = _state.On;
            (_state.Level switch { 1 => L1, 2 => L2, 3 => L3, _ => L4 }).IsChecked = true;
            TimerSwitch.IsChecked = _state.TimerOn;
            (_state.TimerSeconds <= 15 ? T15 : _state.TimerSeconds <= 30 ? T30 : _state.TimerSeconds <= 60 ? T60 : T300).IsChecked = true;
            _syncing = false;
            UpdateUi();
        }

        /// <summary>Program kapanırken: motoru durdur, klavyede seçili renk sabit kalsın.</summary>
        public void Shutdown()
        {
            if (_engine == null) return;
            _audio?.Stop();
            _screen?.Stop();
            if (!_engine.Running) return;
            _engine.Stop();
            try { if (_state != null && _state.On) _kb.Apply(_state); } catch { }
        }

        private bool _overridden;

        /// <summary>Otomasyonun geçici isteği (gece: ışık kapalı, profil: efekt). Kayıtlı ayara yazılmaz.</summary>
        public void SetOverride(SoftEffect? fx, bool off, Rgb? color = null)
        {
            if (_engine == null || _state == null) return;
            _overridden = true;
            try
            {
                _engine.Quiet = off;
                if (off)
                {
                    _engine.Stop();
                    _audio.Stop();
                    _screen.Stop();
                    var dark = new KbState { On = false, Level = _state.Level, All = _state.All, TimerOn = _state.TimerOn, TimerSeconds = _state.TimerSeconds };
                    _kb.Apply(dark, persist: false);
                }
                else
                {
                    if (!_state.On) return;
                    var e = fx ?? Fx;
                    var st = _state;
                    if (color is Rgb c)
                    {
                        // Profilin rengi taban renk olur (Sabit, Nefes, Tuş vuruşu vb.).
                        st = new KbState { On = _state.On, Level = _state.Level, Effect = _state.Effect, All = c, TimerOn = _state.TimerOn, TimerSeconds = _state.TimerSeconds };
                        for (int i = 0; i < 3; i++) st.Zones[i] = c;
                    }
                    _kb.Apply(st, persist: false);
                    UpdateSources(e, true);
                    _engine.Set(e, st.All, SpeedSlider.Value, true, CustomFor(e));
                }
            }
            catch (Exception ex) { Status?.Invoke("Klavye ışığı uygulanamadı: " + ex.Message); }
        }

        /// <summary>Efektin istediği girdi kaynaklarını (ses, tuş sayacı, ekran) açar; gerekmeyenleri kapatır.</summary>
        private void UpdateSources(SoftEffect e, bool on)
        {
            if (on && LightEngine.NeedsAudio(e)) _audio.Start(); else _audio.Stop();
            if (on && LightEngine.NeedsScreen(e)) _screen.Start(); else _screen.Stop();
            _keys.CountKeys = on && LightEngine.NeedsKeys(e);
            _keys.Update();
        }

        private CustomEffect CustomFor(SoftEffect e) =>
            e == SoftEffect.Custom ? _settings.CustomEffects.Find(c => c.Name == _settings.CustomEffectName) : null;

        public void ClearOverride()
        {
            if (!_overridden || _state == null) return;
            _overridden = false;
            _engine.Quiet = false;
            try { _kb.Apply(_state, persist: false); } catch { }
            SyncEngine();
        }

        private SoftEffect Fx => _settings?.LightEffect ?? SoftEffect.Static;

        private RadioButton FxRadio(SoftEffect e)
        {
            foreach (var (rb, fx) in _radios) if (fx == e) return rb;
            return FxStatic;
        }

        private void SyncEngine()
        {
            if (_engine == null || _state == null) return;
            bool on = _state.On && Fx != SoftEffect.Static;
            UpdateSources(Fx, on);
            _engine.Set(Fx, _state.All, SpeedSlider.Value, _state.On, CustomFor(Fx));
        }

        private void UpdateUi()
        {
            if (_state == null) return;
            var c = _state.All;
            CurrentDot.Fill = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            HexText.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            MarkThemes();
            Preview.Show(_state, -1, Fx, SpeedSlider.Value, () => _engine?.Running == true ? _engine.LastFrame : null);
            ColorHint.Text = !_state.On ? "Klavye ışığı kapalı. Bir renge tıklarsan ya da üstteki anahtarı açarsan yanar."
                : UsesOwnColors(Fx)
                    ? "Bu efekt kendi renklerini kullanır; seçtiğin renk Sabit'e dönünce geçerli olur."
                    : "Seçtiğin renk bütün klavyeye hemen uygulanır.";
        }

        private void Apply()
        {
            UpdateUi();
            try
            {
                if (!_state.On) { _engine?.Stop(); _audio?.Stop(); _screen?.Stop(); }
                _kb.Apply(_state);
                SyncEngine();
                Status?.Invoke($"Klavye ışığı güncellendi · {DateTime.Now:HH:mm:ss}");
            }
            catch (Exception ex) { Status?.Invoke("Klavye ışığı uygulanamadı: " + ex.Message); }
        }

        private void PickColor(Color col, bool apply)
        {
            if (_state == null) return;
            var rgb = new Rgb(col.R, col.G, col.B);
            _state.All = rgb;
            for (int i = 0; i < 3; i++) _state.Zones[i] = rgb;
            _state.On = true;
            _syncing = true;
            PowerSwitch.IsChecked = true;
            _syncing = false;
            if (apply)
            {
                // Renk kullanmayan bir efekt açıksa önce sabite geç, yoksa renk görünmez.
                if (UsesOwnColors(Fx))
                {
                    _syncing = true; FxStatic.IsChecked = true; _syncing = false;
                    SetFx(SoftEffect.Static);
                }
                Apply();
            }
            else
            {
                if (_engine?.Running == true) _engine.Set(Fx, rgb, SpeedSlider.Value, _state.On, CustomFor(Fx));
                UpdateUi();
            }
        }

        private static bool UsesOwnColors(SoftEffect e) =>
            e is SoftEffect.Rainbow or SoftEffect.Wave or SoftEffect.Temperature or SoftEffect.Police or SoftEffect.Fire or SoftEffect.Music
            or SoftEffect.ScreenSync or SoftEffect.MusicSpectrum or SoftEffect.Custom
            or SoftEffect.Rain or SoftEffect.DoubleStar or SoftEffect.Focus or SoftEffect.DownloadBeacon or SoftEffect.ThermalTide
            || LightEngine.IsTheme(e);

        private void SetFx(SoftEffect fx)
        {
            _settings.LightEffect = fx;
            _settings.Save();
        }

        private void Power_Click(object sender, RoutedEventArgs e)
        {
            if (_state == null) return;
            _state.On = PowerSwitch.IsChecked == true;
            Apply();
        }

        /// <summary>Makro kısayolu için: klavye ışığını aç/kapa (sayfadaki anahtarla aynı iş).</summary>
        public void TogglePower()
        {
            if (_kb == null || !_kb.Supported) return;
            Refresh();
            if (_state == null) return;
            _state.On = !_state.On;
            _syncing = true; PowerSwitch.IsChecked = _state.On; _syncing = false;
            Apply();
        }

        private void Level_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing || _state == null) return;
            _state.Level = sender == L1 ? 1 : sender == L2 ? 2 : sender == L3 ? 3 : 4;
            _state.On = true;
            _syncing = true; PowerSwitch.IsChecked = true; _syncing = false;
            Apply();
        }

        private void Fx_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing || _state == null) return;
            var fx = SoftEffect.Static;
            foreach (var (rb, f) in _radios) if (rb == sender) fx = f;
            SetFx(fx);
            _state.On = true;
            _syncing = true; PowerSwitch.IsChecked = true; _syncing = false;
            Apply();
        }

        private void Speed_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_syncing || _state == null) return;
            if (_engine?.Running == true) _engine.Set(Fx, _state.All, e.NewValue, _state.On, CustomFor(Fx));
            UpdateUi();
        }

        private void Speed_Commit(object sender, RoutedEventArgs e)
        {
            if (_settings == null) return;
            _settings.LightSpeed = SpeedSlider.Value;
            _settings.Save();
        }

        private void Zone_Checked(object sender, RoutedEventArgs e) => UpdateUi();

        private void Hue_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_syncing || _state == null || !IsLoaded) return;
            PickColor(KeyboardPreview.Hue(e.NewValue), apply: false);
        }

        private void Hue_Commit(object sender, RoutedEventArgs e)
        {
            if (_state == null) return;
            PickColor(KeyboardPreview.Hue(HueSlider.Value), apply: true);
        }

        private void Timer_Click(object sender, RoutedEventArgs e)
        {
            if (_state == null) return;
            _state.TimerOn = TimerSwitch.IsChecked == true;
            Apply();
        }

        private void TimerLen_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing || _state == null) return;
            _state.TimerSeconds = int.Parse((string)((RadioButton)sender).Tag);
            if (_state.TimerOn) Apply();
        }
    }
}
