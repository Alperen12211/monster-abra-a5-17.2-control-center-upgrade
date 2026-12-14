using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MonsterFan.Controls;
using MonsterFan.Core;

namespace MonsterFan
{
    public partial class MainWindow : Window
    {
        private readonly FanService _fan;
        private readonly AppSettings _settings = AppSettings.Load();
        private readonly Tray _tray = new Tray();
        private readonly Osd _osd = new Osd();
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        private FanCurve _cpuCurve, _gpuCurve;
        private FanCurve _ecCpu, _ecGpu;     // EC'den okunan eğriler: ilk nokta (T0,D0) buradan gelir
        private PowerMode? _powerNow;        // bilinen güç modu (eğri güç moduna bağlıyken kullanılır)
        private FanMode _mode;
        private bool _syncing;
        private RadioButton _navNow;
        private RadioButton _tourReturn;
        private bool _polling;
        private bool _exiting;
        private bool _shutDone;           // Cleanup bir kez çalışır; her kapanış yolu aynı yordamı çağırır
        private int? _savedHz, _savedBright;          // uygulama profili dahili ekranı değiştirirken önceki değerler
        private Task _screenTask = Task.CompletedTask;
        private FanStatus _last;
        private int _tick;

        // Cihaz, otomasyon, girdiler
        private readonly HardwareInfo _hw = HardwareInfo.Read();
        private readonly History _history = new History();
        private readonly AudioLevel _audio = new AudioLevel();
        private readonly KeyActivity _keys = new KeyActivity();
        private PowerService _power;
        private Automator _automator;
        private Override _override;
        private PowerMode _basePower;
        private bool _writable;          // test edilmemiş modelde kullanıcı onay verene kadar false
        private bool _cleaning;
        private bool _lastOnBattery = Automator.OnBattery;
        private bool _batNotified;
        private int _hotNotifyTicks;
        private readonly MicState _mic = new MicState();
        private DateTime _lastHotNotify = DateTime.MinValue;

        // Isı koruması
        private bool _guardActive;
        private int _hotTicks, _coolTicks;

        private const int HotkeyId = 0x4D46;
        private const int OverlayHotkeyId = 0x4D47;
        private const int GameHotkeyId = 0x4D48;

        // Oyun modu: en yüksek öncelikli geçici durum. Açıkken otomasyon beklemeye alınır.
        private bool _gameMode, _gameBusy;
        private PowerMode? _gamePower;                         // oyun modundan önceki (kullanıcının) güç modu
        private List<string> _gameClosed = new List<string>(); // kapatılan uygulamaların yolları
        private MacroManager _macros;
        private readonly GameOverlay _overlay = new GameOverlay();
        private readonly StressTest _stress = new StressTest();
        private HwndSource _hwnd;

        private static readonly Color Hot = Color.FromRgb(0xFF, 0x4D, 0x4D);
        private static readonly Color Warm = Color.FromRgb(0xFF, 0xB0, 0x20);

        public MainWindow()
        {
            InitializeComponent();
            _fan = new FanService();

            _tray.ShowRequested += ShowFromTray;
            _tray.ExitRequested += ExitApp;
            _tray.ModeRequested += m => { if (_writable) ChangeMode(m, fromUser: true); };
            _tray.PowerRequested += OnTrayPower;
            Tour.StepChanged += Tour_StepChanged;
            Tour.Closed += Tour_Closed;

            new WindowInteropHelper(this).EnsureHandle();
            _hwnd = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _hwnd.AddHook(WndProc);

            _syncing = true;
            OptAutostart.IsChecked = AppSettings.Autostart;
            OptGuard.IsChecked = _settings.HeatGuard;
            OptTrayTemp.IsChecked = _settings.TrayTemperature;
            OptHotkey.IsChecked = _settings.Hotkey;
            OptCurvePower.IsChecked = _settings.CurvePerPower;
            OptOverlay.IsChecked = _settings.Overlay;
            (new[] { Oc0, Oc1, Oc2, Oc3 })[Math.Clamp(_settings.OverlayCorner, 0, 3)].IsChecked = true;
            _overlay.Corner = _settings.OverlayCorner;
            _syncing = false;
            UpdateHotkey();
            InitExtras();

            // Kapanış yolları (tepsi, pencere, oturum sonu, uygulama çıkışı) hep aynı temizleme yordamına gider.
            Application.Current.SessionEnding += (s, e) => Cleanup();
            Application.Current.Exit += (s, e) => Cleanup();

            ModelText.Text = _hw.ShortName.ToUpperInvariant();
            BindPages();   // sürücü olmasa da çalışan sayfalar (test, sistem, ekranlar, otomasyon) her koşulda bağlanır
            if (!_fan.Available)
            {
                StatusText.Text = "Clevo sürücüsü bulunamadı" + (string.IsNullOrEmpty(_fan.Error) ? "" : ": " + _fan.Error);
                DriverBanner.Visibility = Visibility.Visible;
                StatusText.Foreground = new SolidColorBrush(Hot);
                SystemView.SetFanAvailable(false);
                TestView.SetAvailable(false);
                IsEnabled = true;
                return;
            }

            LoadFromEc();

            if (_hw.IsTested || _settings.UntestedAccepted) InitWritable();
            else
            {
                UntestedText.Text = $"Bu program {_hw.Manufacturer} {_hw.Model} üzerinde henüz denenmedi. Fan, güç ve klavye komutları Clevo tabanlı "
                    + "Monster laptoplarda ortak olsa da her modelde aynı çalışacağının garantisi yok. Devam edersen ayarlar donanıma yazılır; "
                    + "bir sorun görürsen Clevo Control Center ile eski hâline döndürebilirsin.";
                UntestedBanner.Visibility = Visibility.Visible;
                SetWritableUi(false);
            }

            // Stres testinin süre/zaman aşımı denetimi, sensör okuması başarısız olsa bile her saniye çalışır.
            _timer.Tick += async (s, e) => { _stress.Tick(); await Poll(); };
            _timer.Start();
            _ = Poll();
        }

        /// <summary>Fan sürücüsünden bağımsız sayfaların olay ve veri bağlantıları.</summary>
        private void BindPages()
        {
            _history.Load();
            PowerView.Status += t => StatusText.Text = t;
            PowerView.Changed += OnPowerChanged;
            KeyboardView.Status += t => StatusText.Text = t;
            AutomationView.TestNotify += () => KeyboardView.Engine?.Notify(new Rgb(255, 0, 0));
            SystemView.FanClean += OnFanClean;
            SystemView.Attach(_settings, _history, _keys);
            AutomationView.Attach(_settings);
            ScreensView.Status += t => StatusText.Text = t;
            ScreensView.Attach(_settings);
            _stress.Load();
            TestView.Status += t => StatusText.Text = t;
            TestView.Attach(_stress, () => $"Fan: {ModeName(EffectiveFan)} · Güç: {SidePower.Text}");
            _automator = new Automator(_settings);
        }

        private void LoadFromEc()
        {
            try { LoadFromEcCore(); }
            catch (Exception ex)
            {
                // EC okunamadı: eğri düzenleyicisi varsayılanlarla açılır, özel eğri kapalı kalır.
                _cpuCurve ??= new FanCurve { T0 = 40, D0 = 20, T1 = 60, D1 = 45, T2 = 80, D2 = 80 };
                _gpuCurve ??= _cpuCurve.Clone();
                _ecCpu ??= _cpuCurve.Clone();
                _ecGpu ??= _cpuCurve.Clone();
                ModeCustom.IsEnabled = false;
                ApplyButton.IsEnabled = false;
                CurveHint.Text = "BIOS fan tablosu okunamadı.";
                ShowCurve();
                StatusText.Text = "BIOS verisi okunamadı: " + ex.Message;
            }
        }

        private void LoadFromEcCore()
        {
            var ec = _fan.ReadCurves(out bool supported);
            _ecCpu = ec[0];
            _ecGpu = ec[1];
            _cpuCurve = Merge(_settings.CpuCurve, ec[0]);
            _gpuCurve = Merge(_settings.GpuCurve, ec[1]);
            if (!supported)
            {
                ModeCustom.IsEnabled = false;
                ApplyButton.IsEnabled = false;
                CurveHint.Text = "Bu BIOS özel fan eğrisini desteklemiyor.";
            }
            ShowCurve();
            UpdateCurveLabel();

            _mode = _fan.ReadStoredMode();
            _syncing = true;
            RadioFor(_mode).IsChecked = true;
            OffsetSlider.Value = _fan.ReadStoredOffset();
            OffsetText.Text = $"+%{(int)OffsetSlider.Value}";
            _syncing = false;
            _tray.SetMode(_mode);
            SideMode.Text = ModeName(_mode);
            StatusText.Text = "Bağlı · InsydeDCHU";
            SysInfo.Text = $"Model: {_hw.Manufacturer} {_hw.Model} ({_hw.Board})\nBIOS: {_hw.Bios}\nİşlemci: {_hw.Cpu}\nEkran kartı: {_hw.Gpu}"
                + $"\nSeri no: {MaskSerial(_hw.Serial)}\nUyumluluk: {(_hw.IsTested ? "test edildi" : "test edilmedi")}"
                + $"\nSürücü köprüsü: {Dchu.LoadedFrom} ({Dchu.LoadedSignature})\nAyar dosyası: %AppData%\\MonsterFan\\ayarlar.json";
        }

        // ---------- Donanıma yazma izni ----------

        /// <summary>Açılışta donanıma yazan parçalar (klavye rengini geri basma vb.) yalnızca izin varsa başlar.</summary>
        private void InitWritable()
        {
            if (_writable) return;
            _writable = true;
            _power = new PowerService();
            PowerView.Attach(_power);
            KeyboardView.Attach(new KeyboardService(), _settings, () => _last?.CpuTemp ?? 0, _audio, _keys);
            ScreensView.ApplyAutoHz(_lastOnBattery);
            SetWritableUi(true);
        }

        private void SetWritableUi(bool on)
        {
            ModePanel.IsEnabled = on;
            CurvePanel.IsEnabled = on;
            PowerView.IsEnabled = on;
            KeyboardView.IsEnabled = on;
            AutomationView.IsEnabled = on;
        }

        private void AcceptUntested_Click(object sender, RoutedEventArgs e)
        {
            _settings.UntestedAccepted = true;
            _settings.Save();
            UntestedBanner.Visibility = Visibility.Collapsed;
            InitWritable();
            TryStartTour();
        }

        private void WatchOnly_Click(object sender, RoutedEventArgs e)
        {
            UntestedBanner.Visibility = Visibility.Collapsed;
            StatusText.Text = "Sadece izleme modu: hiçbir ayar değiştirilmiyor.";
            TryStartTour();
        }

        private FanMode EffectiveFan => _gameMode ? FanMode.Max : _override?.Fan ?? _mode;

        /// <summary>
        /// Fan yazmalarının tek öncelik sırası: ısı koruması > fan temizleme > oyun modu > otomasyon > kullanıcı seçimi.
        /// Koruma ya da temizleme sürerken kullanıcının seçimi yalnız bekleyen tercih (_mode) olarak saklanır.
        /// </summary>
        private FanMode DesiredFan => (_guardActive || _cleaning) ? FanMode.Max : EffectiveFan;

        /// <summary>Öncelik hesabının sonucunu fana yazar.</summary>
        private bool SyncFan() => _writable && ApplyMode(DesiredFan);

        /// <summary>Ekran görüntüsü paylaşılınca seri numarasının tamamı görünmesin.</summary>
        private static string MaskSerial(string s) =>
            string.IsNullOrEmpty(s) || s.Length <= 4 ? s : new string('•', s.Length - 4) + s.Substring(s.Length - 4);

        // ---------- Otomasyon ----------

        private void RunAutomation()
        {
            if (_gameMode) return;   // oyun modu otomasyondan önce gelir
            var o = _automator.Evaluate();
            if (o == null && _override == null) return;
            if (o != null && o.SameAs(_override)) return;
            if (_override == null) _basePower = _power.Read();
            _override = o;

            SyncFan();
            var pw = o?.Power ?? _basePower;
            try { if (_power.Read() != pw) _power.Set(pw); } catch { }
            ApplyScreenOverride(o);
            PowerView.Refresh();
            if (o != null && (o.LightOff || o.Light != null || o.Color != null)) KeyboardView.SetOverride(o.Light, o.LightOff, o.Color);
            else KeyboardView.ClearOverride();

            AutomationView.ShowActive(o);
            SideMode.Text = ModeName(EffectiveFan);
            StatusText.Text = o == null ? "Otomatik kural bitti, kendi ayarların geri yüklendi." : "Otomatik: " + o.Reason;
        }

        private void Notifications(FanStatus s)
        {
            var engine = KeyboardView.Engine;
            _hotNotifyTicks = s.CpuTemp >= 90 ? _hotNotifyTicks + 1 : 0;
            if (_settings.NotifyHot && _hotNotifyTicks >= 5 && DateTime.Now - _lastHotNotify > TimeSpan.FromMinutes(2))
            {
                engine?.Notify(new Rgb(255, 0, 0));
                _lastHotNotify = DateTime.Now;
            }

            engine?.SetMicPulse(_settings.NotifyMic && _mic.IsMuted());

            bool onBat = Automator.OnBattery;
            if (onBat != _lastOnBattery)
            {
                _lastOnBattery = onBat;
                ScreensView.ApplyAutoHz(onBat);
                if (!onBat) { _batNotified = false; if (_settings.NotifyCharge) engine?.PlayCharge(); }
            }
            if (_settings.NotifyBattery && onBat && !_batNotified && Automator.BatteryPercent <= 20)
            {
                engine?.Notify(new Rgb(255, 110, 0));
                _batNotified = true;
            }
        }

        private void OnFanClean(bool start)
        {
            if (!_writable) return;
            _cleaning = start;
            if (start) _osd.Flash("Fan temizleme", "30 saniye tam hız");
            SyncFan();
        }

        // ---------- Uygulama profili: dahili ekran Hz ve parlaklık ----------

        /// <summary>Profil dahili ekranın Hz ve/veya parlaklığını istiyorsa uygular, profil bitince önceki değere döner.</summary>
        private void ApplyScreenOverride(Override o)
        {
            try
            {
                int? hz = o?.Hz;
                ScreensView.AutoHzSuspended = hz != null;
                if (hz != null)
                {
                    _savedHz ??= ScreensView.InternalHz();
                    if (_savedHz != null && ScreensView.InternalHz() != hz) ScreensView.SetInternalHz(hz.Value);
                }
                else if (_savedHz != null)
                {
                    ScreensView.SetInternalHz(_savedHz.Value);
                    _savedHz = null;
                    ScreensView.ApplyAutoHz(_lastOnBattery);
                }
            }
            catch { }
            QueueBrightness(o?.Brightness);
        }

        /// <summary>Parlaklık işlemleri (WMI) arayüzü kilitlemesin diye arka planda, sırayla çalışır.</summary>
        private void QueueBrightness(int? target)
        {
            if (target == null && _savedBright == null) return;
            _screenTask = _screenTask.ContinueWith(async _ =>
            {
                try
                {
                    if (target != null)
                    {
                        _savedBright ??= await ScreensView.InternalBrightnessAsync();
                        await ScreensView.SetInternalBrightnessAsync(target.Value);
                    }
                    else if (_savedBright != null)
                    {
                        int v = _savedBright.Value;
                        _savedBright = null;
                        await ScreensView.SetInternalBrightnessAsync(v);
                    }
                }
                catch { }
            }, TaskScheduler.Default).Unwrap();
        }


        // ---------- Menü ----------

        private static void OpenUrl(string url)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        private void DriverMonster_Click(object sender, RoutedEventArgs e) => OpenUrl("https://support.monsternotebook.com/tr/drivers/");
        private void DriverWu_Click(object sender, RoutedEventArgs e) => OpenUrl("ms-settings:windowsupdate-optionalupdates");
        private void DriverStore_Click(object sender, RoutedEventArgs e) => OpenUrl("ms-windows-store://search/?query=Control%20Center%20Clevo");
        private void DriverSkip_Click(object sender, RoutedEventArgs e) => NavMonitor.IsChecked = true;

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (FanPage == null) return;
            _navNow = sender as RadioButton ?? _navNow;
            // Sürücü yoksa yardım kartı yalnız sürücü gerektiren sayfaların üstünde görünür.
            if (DriverBanner != null && _fan != null && !_fan.Available)
                DriverBanner.Visibility = sender == NavFan || sender == NavPower || sender == NavKeyboard || sender == NavAuto
                    ? Visibility.Visible : Visibility.Collapsed;
            FanPage.Visibility = sender == NavFan ? Visibility.Visible : Visibility.Collapsed;
            PowerPage.Visibility = sender == NavPower ? Visibility.Visible : Visibility.Collapsed;
            KeyboardPage.Visibility = sender == NavKeyboard ? Visibility.Visible : Visibility.Collapsed;
            SettingsPage.Visibility = sender == NavSettings ? Visibility.Visible : Visibility.Collapsed;
            AutomationView.Visibility = sender == NavAuto ? Visibility.Visible : Visibility.Collapsed;
            SystemView.Visibility = sender == NavSystem ? Visibility.Visible : Visibility.Collapsed;
            ScreensView.Visibility = sender == NavScreens ? Visibility.Visible : Visibility.Collapsed;
            TestView.Visibility = sender == NavTest ? Visibility.Visible : Visibility.Collapsed;
            MonitorView.Visibility = sender == NavMonitor ? Visibility.Visible : Visibility.Collapsed;
            ToolsView.Visibility = sender == NavTools ? Visibility.Visible : Visibility.Collapsed;
            MacroView.Visibility = sender == NavMacro ? Visibility.Visible : Visibility.Collapsed;
            if (sender == NavTools) ToolsView.Refresh();
            if (sender == NavSystem) SystemView.Refresh();
            if (sender == NavKeyboard) KeyboardView.Refresh();
            if (sender == NavPower) { PowerView.Refresh(); PowerView.RefreshPlan(); }
            if (sender == NavScreens) ScreensView.Refresh();
            (PageTitle.Text, PageSub.Text) =
                sender == NavPower ? ("Güç modu", "İşlemci ve ekran kartının performans profili") :
                sender == NavKeyboard ? ("Klavye ışığı", "Renk, parlaklık ve uyku zamanlayıcı") :
                sender == NavSettings ? ("Ayarlar", "Başlangıç, koruma, kısayollar ve cihaz bilgisi") :
                sender == NavAuto ? ("Otomasyon", "Program profilleri, şarj ve gece kuralları, bildirim ışıkları") :
                sender == NavSystem ? ("Sistem", "Pil sağlığı, sıcaklık geçmişi ve araçlar") :
                sender == NavScreens ? ("Ekranlar", "Her monitör için yenileme hızı, parlaklık ve ekran rengi") :
                sender == NavMonitor ? ("İzleyici", "İşlemci, bellek, ekran kartı, disk ve ağ canlı olarak") :
                sender == NavTools ? ("Araçlar", "Oyun modu, bellek temizleyici ve açılış uygulamaları") :
                sender == NavMacro ? ("Makrolar", "Kendi kısayollarına eylem ata") :
                sender == NavTest ? ("Stres testi", "Ayarlarının sıcaklığa ve performansa etkisini ölç") :
                ("Fan kontrolü", "Sıcaklıklar, fan modları ve özel eğri");
        }

        /// <summary>Kayıtlı eğriyi kullan ama ilk nokta her zaman EC'den gelir (yazılamıyor).</summary>
        private static FanCurve Merge(FanCurve saved, FanCurve ec)
        {
            if (saved == null) return ec.Clone();
            var c = saved.Clone();
            c.T0 = ec.T0;
            c.D0 = ec.D0;
            return c.IsValid ? c : ec.Clone();
        }

        // ---------- Güç moduna bağlı eğri ----------

        private static string PowerKey(PowerMode m) => m.ToString();

        /// <summary>Editördeki eğrileri bugünkü ayara göre yükler: bağlama açıksa güç modunun kaydı, yoksa (ya da kapalıysa) genel eğri.</summary>
        private void LoadCurvesForPower()
        {
            // T0/D0 BIOS'tan geldiği için güç profili değişince EC'yi yeniden okuruz; okunamazsa eskisi kalır.
            try
            {
                var ec = _fan.ReadCurves(out _);
                _ecCpu = ec[0];
                _ecGpu = ec[1];
            }
            catch { }
            FanCurve cpu = _settings.CpuCurve, gpu = _settings.GpuCurve;
            if (_settings.CurvePerPower && _powerNow != null)
            {
                var key = PowerKey(_powerNow.Value);
                if (_settings.PowerCpuCurves.TryGetValue(key, out var c) && c != null) cpu = c;
                if (_settings.PowerGpuCurves.TryGetValue(key, out var g) && g != null) gpu = g;
            }
            _cpuCurve = Merge(cpu, _ecCpu);
            _gpuCurve = Merge(gpu, _ecGpu);
            ShowCurve();
            ApplyButton.Content = "Uygula";
            UpdateCurveLabel();
        }

        private void UpdateCurveLabel()
        {
            CurveModeLabel.Visibility = _settings.CurvePerPower ? Visibility.Visible : Visibility.Collapsed;
            CurveModeLabel.Text = _powerNow != null
                ? $"{Pages.PowerView.ModeName(_powerNow.Value)} modunun eğrisi"
                : "Güç modu okunamadı, genel eğri";
        }

        /// <summary>Anahtar ya da güç modu değişince: fan modu Özel eğri ise yeni eğri EC'ye yazılır, değilse yalnız editör güncellenir.</summary>
        private void ReloadCurves()
        {
            LoadCurvesForPower();
            if (_writable && DesiredFan == FanMode.Custom && ModeCustom.IsEnabled) ApplyMode(FanMode.Custom);
        }

        private void CurvePower_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing || _cpuCurve == null) return;
            _settings.CurvePerPower = OptCurvePower.IsChecked == true;
            _settings.Save();
            ReloadCurves();
        }

        /// <summary>Güç modu hangi yoldan değişirse değişsin (Güç sayfası, Fn, tepsi, otomasyon, oyun modu, makro) burası çalışır.</summary>
        private void OnPowerChanged(PowerMode m)
        {
            SidePower.Text = Pages.PowerView.ModeName(m);
            _tray.SetPower(m);
            if (_powerNow == m) return;
            _powerNow = m;
            if (_cpuCurve != null && _settings.CurvePerPower) ReloadCurves();
            else UpdateCurveLabel();
        }

        private void OnTrayPower(PowerMode m)
        {
            if (!_writable) return;
            if (PowerView.Select(m)) _osd.Flash("Güç modu", Pages.PowerView.ModeName(m));
        }

        private FanCurve EditingCurve => TabGpu.IsChecked == true ? _gpuCurve : _cpuCurve;

        private void ShowCurve()
        {
            bool gpu = TabGpu.IsChecked == true;
            Editor.Accent = (Color)FindResource(gpu ? "GpuColor" : "AccentColor");
            Editor.Curve = EditingCurve;
            if (_last != null) UpdateEditorLive();
        }

        private void UpdateEditorLive()
        {
            bool gpu = TabGpu.IsChecked == true;
            Editor.SetLive(gpu ? _last.GpuTemp : _last.CpuTemp, gpu ? _last.GpuDuty : _last.CpuDuty);
        }

        // ---------- Canlı okuma ----------

        private async Task Poll()
        {
            if (_polling) return;
            _polling = true;
            try
            {
                var s = await Task.Run(() => _fan.ReadStatus());
                _last = s;
                Render(s);
                if (_history.Add(s) && SystemView.IsVisible) SystemView.UpdateHistory();
                if (_writable)
                {
                    HeatGuard(s);
                    Notifications(s);
                    RunAutomation();
                    // Fn tuşuyla değiştirilen güç modunu yakala
                    if (++_tick % 3 == 0) PowerView.Refresh();
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Okuma hatası: " + ex.Message;
            }
            finally { _polling = false; }
        }

        private void Render(FanStatus s)
        {
            _tray.Update(s.CpuTemp, _settings.TrayTemperature);
            _stress.Sample(s);
            if (_overlay.IsVisible)
            {
                _overlay.Update(s, $"{ModeName(EffectiveFan)} · {SidePower.Text}");
                // RTSS açıksa göstergeyi oyunun içine de yaz (özel tam ekranda tek çalışan yol).
                _rtss.Update($"CPU {s.CpuTemp}° GPU {s.GpuTemp}°\nFan {s.CpuRpm}/{s.GpuRpm}\n{ModeName(EffectiveFan)} · {SidePower.Text}");
            }
            if (TestView.IsVisible) TestView.Tick();
            _tray.SetTooltip($"Monster Control · {ModeName(_mode)}\nCPU {s.CpuTemp}°  GPU {s.GpuTemp}°\nFan {s.CpuRpm} / {s.GpuRpm} RPM");
            if (!IsVisible) return;

            SideCpu.Text = $"{s.CpuTemp}°";
            SideGpu.Text = $"{s.GpuTemp}°";
            SideCpu.Foreground = TempBrush(s.CpuTemp);
            SideGpu.Foreground = TempBrush(s.GpuTemp);

            CpuTempText.Text = s.CpuTemp.ToString();
            GpuTempText.Text = s.GpuTemp.ToString();
            CpuTempText.Foreground = TempBrush(s.CpuTemp);
            GpuTempText.Foreground = TempBrush(s.GpuTemp);
            CpuSpark.Push(s.CpuTemp);
            GpuSpark.Push(s.GpuTemp);
            CpuRpmText.Text = s.CpuRpm.ToString();
            GpuRpmText.Text = s.GpuRpm.ToString();
            CpuDutyText.Text = $"%{s.CpuDuty}";
            GpuDutyText.Text = $"%{s.GpuDuty}";
            Animate(CpuDutyScale, s.CpuDuty / 100.0);
            Animate(GpuDutyScale, s.GpuDuty / 100.0);
            UpdateEditorLive();
        }

        private static void Animate(ScaleTransform t, double to)
        {
            t.BeginAnimation(ScaleTransform.ScaleXProperty,
                new System.Windows.Media.Animation.DoubleAnimation(Math.Clamp(to, 0, 1), TimeSpan.FromMilliseconds(600)));
        }

        private Brush TempBrush(int t) =>
            t >= 90 ? new SolidColorBrush(Hot) : t >= 80 ? new SolidColorBrush(Warm) : (Brush)FindResource("Text");

        private void HeatGuard(FanStatus s)
        {
            int peak = Math.Max(s.CpuTemp, s.GpuTemp);
            if (!_guardActive)
            {
                bool risky = EffectiveFan == FanMode.Silent || EffectiveFan == FanMode.Custom;
                _hotTicks = _settings.HeatGuard && risky && peak >= _settings.HeatGuardLimit ? _hotTicks + 1 : 0;
                if (_hotTicks >= 5)
                {
                    _guardActive = true;
                    _coolTicks = 0;
                    if (SyncFan())
                    {
                        _osd.Flash("Isı koruması", $"{peak}°C · Maksimum");
                        StatusText.Text = $"Isı koruması devrede ({peak}°C). Soğuyunca {ModeName(_mode)} moduna dönülecek.";
                    }
                    else
                    {
                        // Fan komutu uygulanamadı: koruma devrede sayılmaz, bir sonraki saniyede yeniden denenir.
                        _guardActive = false;
                        StatusText.Text = $"Isı koruması fanı hızlandıramadı ({peak}°C)!";
                    }
                }
            }
            else
            {
                _coolTicks = peak <= _settings.HeatGuardLimit - 20 ? _coolTicks + 1 : 0;
                if (_coolTicks >= 15 || !_settings.HeatGuard) EndGuard(restore: true);
            }
        }

        private void EndGuard(bool restore)
        {
            if (!_guardActive) return;
            _guardActive = false;
            _hotTicks = 0;
            if (restore) SyncFan();
            StatusText.Text = "Bağlı · InsydeDCHU";
        }

        // ---------- Mod ----------

        private RadioButton RadioFor(FanMode m) => m switch
        {
            FanMode.Silent => ModeSilent,
            FanMode.Max => ModeMax,
            FanMode.Custom => ModeCustom,
            _ => ModeAuto,
        };

        private static string ModeName(FanMode m) => m switch
        {
            FanMode.Silent => "Sessiz",
            FanMode.Max => "Maksimum",
            FanMode.Custom => "Özel eğri",
            FanMode.MaxQ => "MaxQ",
            _ => "Otomatik",
        };

        private void Mode_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            var m = sender == ModeSilent ? FanMode.Silent : sender == ModeMax ? FanMode.Max : sender == ModeCustom ? FanMode.Custom : FanMode.Auto;
            ChangeMode(m, fromUser: false);
        }

        private void ChangeMode(FanMode m, bool fromUser)
        {
            if (m == FanMode.Custom && !ModeCustom.IsEnabled) return;
            if (_gameMode)
            {
                // Oyun modunda fan Maksimum'da kalır; seçim kaydedilir, mod kapanınca uygulanır.
                _mode = m;
                _syncing = true;
                RadioFor(m).IsChecked = true;
                _syncing = false;
                _tray.SetMode(m);
                StatusText.Text = $"Oyun modu açık: {ModeName(m)} seçimi oyun modu kapanınca uygulanır.";
                return;
            }
            if (_guardActive || _cleaning)
            {
                // Isı koruması ya da fan temizleme fanı Maksimum'da tutar; seçim bekletilir, bitince uygulanır.
                _mode = m;
                _syncing = true;
                RadioFor(m).IsChecked = true;
                _syncing = false;
                _tray.SetMode(m);
                StatusText.Text = _guardActive
                    ? $"Isı koruması devrede: {ModeName(m)} seçimi sıcaklık düşünce uygulanacak."
                    : $"Fan temizleme sürüyor: {ModeName(m)} seçimi bitince uygulanacak.";
                return;
            }
            if (!ApplyMode(m)) return;
            _mode = m;
            _syncing = true;
            RadioFor(m).IsChecked = true;
            _syncing = false;
            _tray.SetMode(m);
            SideMode.Text = ModeName(m);
            if (fromUser) _osd.Flash("Fan modu", ModeName(m));
        }

        private bool ApplyMode(FanMode m)
        {
            try
            {
                if (m == FanMode.Custom) _fan.ApplyCustom(_cpuCurve, _gpuCurve);
                else _fan.SetMode(m);
                StatusText.Text = $"{ModeName(m)} uygulandı · {DateTime.Now:HH:mm:ss}";
                return true;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Uygulanamadı: " + ex.Message;
                _syncing = true;
                RadioFor(_mode).IsChecked = true;
                _syncing = false;
                return false;
            }
        }

        // ---------- Eğri ----------

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (Editor != null && _cpuCurve != null) ShowCurve();
        }

        private void Editor_CurveChanged(object sender, EventArgs e)
        {
            var c = Editor.Curve;
            if (TabGpu.IsChecked == true) _gpuCurve = c; else _cpuCurve = c;
            ApplyButton.Content = "Uygula •";
        }

        private void Preset_Click(object sender, RoutedEventArgs e)
        {
            var c = EditingCurve.Clone();
            (c.T1, c.D1, c.T2, c.D2) = (string)((Button)sender).Tag switch
            {
                "quiet" => (65, 35, 85, 70),
                "aggressive" => (55, 55, 72, 90),
                _ => (60, 45, 80, 80),
            };
            c.T1 = Math.Max(c.T1, c.T0 + 2);
            c.T2 = Math.Max(c.T2, c.T1 + 2);
            c.D1 = Math.Max(c.D1, c.D0 + 1);
            c.D2 = Math.Max(c.D2, c.D1 + 1);
            if (TabGpu.IsChecked == true) _gpuCurve = c; else _cpuCurve = c;
            Editor.Curve = c;
            ApplyButton.Content = "Uygula •";
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (_settings.CurvePerPower && _powerNow != null)
            {
                // Bu güç modunun kendi eğrisi; genel eğriye dokunulmaz.
                _settings.PowerCpuCurves[PowerKey(_powerNow.Value)] = _cpuCurve.Clone();
                _settings.PowerGpuCurves[PowerKey(_powerNow.Value)] = _gpuCurve.Clone();
            }
            else
            {
                _settings.CpuCurve = _cpuCurve.Clone();
                _settings.GpuCurve = _gpuCurve.Clone();
            }
            _settings.Save();
            ChangeMode(FanMode.Custom, fromUser: false);
            ApplyButton.Content = "Uygula";
        }

        // ---------- Takviye ----------

        private void OffsetSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (OffsetText != null) OffsetText.Text = $"+%{(int)e.NewValue}";
        }

        private void OffsetSlider_Commit(object sender, RoutedEventArgs e)
        {
            if (_syncing || !_fan.Available) return;
            try
            {
                _fan.SetOffset((int)OffsetSlider.Value);
                StatusText.Text = $"Takviye +%{(int)OffsetSlider.Value} · {DateTime.Now:HH:mm:ss}";
            }
            catch (Exception ex) { StatusText.Text = "Uygulanamadı: " + ex.Message; }
        }

        // ---------- Seçenekler ----------

        private void Option_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            if (sender == OptAutostart)
            {
                try { AppSettings.Autostart = OptAutostart.IsChecked == true; }
                catch (Exception ex) { StatusText.Text = ex.Message; }
                return;
            }
            _settings.HeatGuard = OptGuard.IsChecked == true;
            _settings.TrayTemperature = OptTrayTemp.IsChecked == true;
            _settings.Hotkey = OptHotkey.IsChecked == true;
            _settings.Overlay = OptOverlay.IsChecked == true;
            _settings.Save();
            ShowOverlay(_settings.Overlay);
            UpdateHotkey();
            if (_last != null) _tray.Update(_last.CpuTemp, _settings.TrayTemperature);
        }

        private readonly RtssOsd _rtss = new RtssOsd();

        private void ShowOverlay(bool on)
        {
            if (on)
            {
                _overlay.Show();
                if (_last != null) _overlay.Update(_last, $"{ModeName(EffectiveFan)} · {SidePower.Text}");
                _overlay.Corner = _settings.OverlayCorner;
            }
            else { _overlay.Hide(); _rtss.Clear(); }
        }

        private void OverlayCorner_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing || _settings == null) return;
            _settings.OverlayCorner = int.Parse((string)((RadioButton)sender).Tag);
            _settings.Save();
            _overlay.Corner = _settings.OverlayCorner;
        }

        // ---------- Kısayol ----------

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        private const uint ModCtrl = 0x2, ModShift = 0x4, ModNoRepeat = 0x4000;

        private void UpdateHotkey()
        {
            var h = _hwnd.Handle;
            UnregisterHotKey(h, HotkeyId);
            UnregisterHotKey(h, OverlayHotkeyId);
            UnregisterHotKey(h, GameHotkeyId);
            if (!RegisterHotKey(h, GameHotkeyId, ModCtrl | ModShift | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key.G)))
                StatusText.Text = "Ctrl+Shift+G başka bir program tarafından kullanılıyor.";
            RegisterHotKey(h, OverlayHotkeyId, ModCtrl | ModShift | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key.O));
            if (_settings.Hotkey && !RegisterHotKey(h, HotkeyId, ModCtrl | ModShift | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key.F)))
                StatusText.Text = "Ctrl+Shift+F başka bir program tarafından kullanılıyor.";
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WmHotkey = 0x0312;
            if (msg == WmHotkey)
            {
                int id = wParam.ToInt32();
                if (id == GameHotkeyId)
                {
                    _ = SetGameModeAsync(!_gameMode);
                    handled = true;
                    return IntPtr.Zero;
                }
                if (_macros != null && _macros.Owns(id))
                {
                    var macro = _macros.ById(id);
                    if (macro != null) RunMacro(macro);
                    handled = true;
                    return IntPtr.Zero;
                }
            }
            if (msg == WmHotkey && wParam.ToInt32() == OverlayHotkeyId)
            {
                _settings.Overlay = !_overlay.IsVisible;
                _settings.Save();
                _syncing = true; OptOverlay.IsChecked = _settings.Overlay; _syncing = false;
                ShowOverlay(_settings.Overlay);
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == WmHotkey && wParam.ToInt32() == HotkeyId && _fan.Available && _writable)
            {
                var order = Tray.Modes;
                int i = Array.FindIndex(order, x => x.mode == _mode);
                for (int step = 1; step <= order.Length; step++)
                {
                    var next = order[(i + step + order.Length) % order.Length].mode;
                    if (next == FanMode.Custom && !ModeCustom.IsEnabled) continue;
                    ChangeMode(next, fromUser: true);
                    break;
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        // ---------- Yeni özellikler: ilk kurulum ----------

        /// <summary>Fan sürücüsü olmasa da çalışan sayfalar (izleyici, araçlar, ekran/ses, makrolar) burada bağlanır.</summary>
        private void InitExtras()
        {
            SystemView.Status += t => StatusText.Text = t;
            ToolsView.Status += t => StatusText.Text = t;
            ToolsView.GameToggled += on => _ = SetGameModeAsync(on);
            ToolsView.Attach(_settings);
            _tray.GameRequested += () => _ = SetGameModeAsync(!_gameMode);

            _macros = new MacroManager(_hwnd.Handle, _settings.Macros, new[]
            {
                (ModCtrl | ModShift, (uint)KeyInterop.VirtualKeyFromKey(Key.F), "fan modunu değiştirme"),
                (ModCtrl | ModShift, (uint)KeyInterop.VirtualKeyFromKey(Key.O), "oyun içi gösterge"),
                (ModCtrl | ModShift, (uint)KeyInterop.VirtualKeyFromKey(Key.G), "oyun modu"),
            });
            _macros.RegisterAll();
            MacroView.Attach(_settings, _macros);
        }

        // ---------- Oyun modu ----------

        private void UpdateGameUi()
        {
            ToolsView.SetGame(_gameMode, _gameBusy);
            _tray.SetGame(_gameMode);
            SideGame.Visibility = _gameMode ? Visibility.Visible : Visibility.Collapsed;
        }

        private async Task SetGameModeAsync(bool on)
        {
            if (_gameBusy || on == _gameMode) return;
            _gameBusy = true;
            UpdateGameUi();
            try
            {
                if (on) await StartGameMode();
                else await StopGameMode();
            }
            catch (Exception ex) { StatusText.Text = "Oyun modu: " + ex.Message; }
            finally { _gameBusy = false; UpdateGameUi(); }
        }

        private async Task StartGameMode()
        {
            _gameMode = true;
            GameState.Active = true;
            var done = new List<string>();

            if (_writable)
            {
                try
                {
                    _gamePower = _override != null ? _basePower : _power.Read();
                    if (_power.Read() != PowerMode.Performance) _power.Set(PowerMode.Performance);
                    done.Add("güç Performans");
                }
                catch (Exception ex) { _gamePower = null; done.Add("güç ayarlanamadı (" + ex.Message + ")"); }
                if (SyncFan()) done.Add("fan Maksimum");
                PowerView.Refresh();
                SideMode.Text = ModeName(EffectiveFan);
            }
            else done.Add("fan ve güç için donanım izni verilmedi");

            _keys.BlockWinKey = true;
            _keys.Update();
            done.Add("Windows tuşu kilitli");

            if (_settings.GameApps.Count > 0)
            {
                StatusText.Text = "Oyun modu: uygulamalar kapatılıyor…";
                var res = await GameApps.CloseAsync(_settings.GameApps, _settings.GameForceKill);
                _gameClosed = res.Closed;
                done.Add($"{_gameClosed.Count} uygulama kapatıldı"
                    + (res.Left > 0 ? $", {res.Left} tanesi kapanmadı (kaydetme sorusu olabilir, açık bırakıldı)" : ""));
            }

            _osd.Flash("Oyun modu", "Açık");
            StatusText.Text = "Oyun modu açık: " + string.Join(", ", done) + ".";
        }

        private async Task StopGameMode()
        {
            _gameMode = false;
            GameState.Active = false;
            RestoreAfterGame();

            string note = "";
            if (_settings.GameReopen && _gameClosed.Count > 0)
            {
                var paths = _gameClosed;
                await Task.Run(() =>
                {
                    foreach (var path in paths)
                    {
                        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(path) }); }
                        catch { }
                    }
                });
                note = $" {paths.Count} uygulama yeniden açıldı.";
            }
            _gameClosed = new List<string>();
            _osd.Flash("Oyun modu", "Kapalı");
            StatusText.Text = "Oyun modu kapandı, ayarların geri yüklendi." + note;
        }

        /// <summary>Oyun modundan çıkış: fan, güç ve Windows tuşu kilidi kullanıcının (ya da devredeki otomasyonun) durumuna döner.</summary>
        private void RestoreAfterGame()
        {
            _keys.BlockWinKey = _settings.WinKeyLock;
            _keys.Update();
            if (!_writable) return;
            SyncFan();
            var pw = _override?.Power ?? _gamePower;
            if (pw != null)
            {
                try { if (_power.Read() != pw.Value) _power.Set(pw.Value); } catch { }
            }
            _gamePower = null;
            PowerView.Refresh();
            SideMode.Text = ModeName(EffectiveFan);
        }

        // ---------- Makrolar ----------

        private void RunMacro(MacroItem m)
        {
            try
            {
                switch (m.Kind)
                {
                    case MacroKind.Open:
                        Process.Start(new ProcessStartInfo(m.Arg) { UseShellExecute = true });
                        StatusText.Text = "Makro: " + m.ActionText;
                        break;
                    case MacroKind.Game:
                        _ = SetGameModeAsync(!_gameMode);
                        break;
                    default:
                        if (!_writable) { StatusText.Text = "Makro çalışmadı: bu işlem için donanım izni gerekli."; break; }
                        if (m.Kind == MacroKind.Fan && Enum.TryParse(m.Arg, out FanMode fm)) ChangeMode(fm, fromUser: true);
                        else if (m.Kind == MacroKind.Power && Enum.TryParse(m.Arg, out PowerMode pm))
                        {
                            _power.Set(pm);
                            PowerView.Refresh();
                            _osd.Flash("Güç modu", Pages.PowerView.ModeName(pm));
                        }
                        else if (m.Kind == MacroKind.KeyboardLight)
                        {
                            KeyboardView.TogglePower();
                            StatusText.Text = "Makro: klavye ışığı değiştirildi.";
                        }
                        break;
                }
            }
            catch (Exception ex) { StatusText.Text = "Makro çalışmadı: " + ex.Message; }
        }

        // ---------- Pencere ----------

        public void ShowFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (_last != null) Render(_last);
            TryStartTour();
        }

        // ---------- İlk kullanım turu ----------

        private static readonly TourOverlay.Step[] TourSteps =
        {
            new TourOverlay.Step("Hoş geldin",
                "Monster Control, Monster ve Clevo laptoplarda fanı, güç modunu ve klavye ışığını tek yerden yönetmeni sağlar. "
                + "Resmî bir program değildir; Monster ya da Clevo ile bağlantısı yoktur. Kısa bir turla ana bölümlere bakalım.", center: true),
            new TourOverlay.Step("Fan",
                "Burada sıcaklığı ve fan devrini canlı görürsün. Sessiz, Otomatik, Özel eğri veya Maksimum modunu seçebilirsin. "
                + "Özel eğri için grafikteki yeşil noktaları sürükle, sonra Uygula'ya bas."),
            new TourOverlay.Step("Güç modu",
                "Laptopun performans profilini seçersin: Sessiz, Güç tasarrufu, Eğlence veya Performans. "
                + "Profil işlemci ve ekran kartının güç sınırlarını belirler. Fn tuşuyla yapılan değişiklik de burada görünür."),
            new TourOverlay.Step("Klavye ışığı",
                "Klavye arka ışığının rengini, parlaklığını, efektini ve uyku zamanlayıcısını buradan ayarlarsın."),
            new TourOverlay.Step("Otomasyon",
                "Belirli bir program açılınca güç ve fan modunu değiştiren profiller, şarj aleti ve gece kuralları "
                + "ve sıcaklık ya da pil için klavye bildirim ışıkları burada."),
            new TourOverlay.Step("İzleyici ve Araçlar",
                "İzleyici; işlemci, bellek, ekran kartı, disk ve ağ kullanımını canlı gösterir. "
                + "Araçlar sayfasında oyun modu, bellek temizleyici ve Windows açılış uygulamaları var."),
            new TourOverlay.Step("Tepsi ve kısayollar",
                "Pencereyi kapatınca program saatin yanındaki tepside çalışmaya devam eder. Simgeye sağ tıklayıp fan ve güç modunu değiştirebilirsin. "
                + "Kısayollar: Ctrl+Shift+F fan modu, Ctrl+Shift+G oyun modu, Ctrl+Shift+O oyun içi gösterge."),
            new TourOverlay.Step("Hazırsın",
                "Tur bitti. İstediğin zaman Ayarlar sayfasındaki \"Turu tekrar göster\" düğmesiyle yeniden izleyebilirsin.", center: true),
        };

        /// <summary>Tur ilk kez ve yalnız pencere görünürken, model uyarısı kapandıktan sonra başlar.</summary>
        private void TryStartTour()
        {
            if (_settings.TourDone || Tour.IsRunning || !IsVisible) return;
            if (UntestedBanner.Visibility == Visibility.Visible) return;
            StartTour();
        }

        private void StartTour()
        {
            _tourReturn = _navNow ?? NavFan;
            Tour.Start(TourSteps);
        }

        private void Tour_StepChanged(int i)
        {
            var nav = i switch
            {
                2 => NavPower,
                3 => NavKeyboard,
                4 => NavAuto,
                5 => NavMonitor,
                6 => NavSettings,
                _ => NavFan,
            };
            nav.IsChecked = true;
        }

        private void Tour_Closed(bool completed)
        {
            _settings.TourDone = true;
            _settings.Save();
            (_tourReturn ?? NavFan).IsChecked = true;
        }

        private void ReplayTour_Click(object sender, RoutedEventArgs e)
        {
            if (UntestedBanner.Visibility == Visibility.Visible) { StatusText.Text = "Tur için önce model uyarısını yanıtla."; return; }
            if (!Tour.IsRunning) StartTour();
        }

        private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>
        /// Tepsiye gizlenince arayüzün bellekte tuttuğu sayfaları serbest bırak; program arka planda
        /// yalnız fan/otomasyon için çalışırken gereksiz RAM tutmasın. Pencere açılınca Windows geri yükler.
        /// </summary>
        private static void TrimSelf()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_exiting && _settings.CloseToTray)
            {
                e.Cancel = true;
                Hide();
                TrimSelf();
                return;
            }
            // Gerçek kapanış (CloseToTray kapalıyken pencerenin kapatma düğmesi dahil): temizle ve süreci bitir.
            _exiting = true;
            Cleanup();
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            Cleanup();
            Application.Current.Shutdown();
        }

        private void ExitApp()
        {
            _exiting = true;
            Cleanup();
            Close();
            Application.Current.Shutdown();
        }

        /// <summary>
        /// Tek, tekrar çağrılabilir kapanış temizliği: tepsi çıkışı, pencere kapatma, oturum sonu ve uygulama çıkışı hepsi buraya gelir.
        /// İlk çağrıda çalışır, sonrakiler hiçbir şey yapmaz.
        /// </summary>
        private void Cleanup()
        {
            if (_shutDone) return;
            _shutDone = true;
            try { _timer.Stop(); } catch { }
            try
            {
                if (_gameMode)
                {
                    _gameMode = false;
                    GameState.Active = false;
                    RestoreAfterGame();
                }
                if (_writable)
                {
                    // Otomatik kural ya da koruma devredeyse kullanıcının kendi ayarlarını geri bırak.
                    bool restoreFan = _guardActive || _cleaning || _override?.Fan != null;
                    _guardActive = false;
                    _cleaning = false;
                    if (_override != null)
                    {
                        if (_override.Power != null) { try { _power.Set(_basePower); } catch { } }
                        _override = null;
                    }
                    if (restoreFan) ApplyMode(_mode);
                    KeyboardView.Shutdown();
                }
            }
            catch { }
            // Profilin değiştirdiği dahili ekran ayarları eski hâline dönsün.
            try
            {
                if (_savedHz != null) { ScreensView.SetInternalHz(_savedHz.Value); _savedHz = null; }
                QueueBrightness(null);
                _screenTask.Wait(2000);
            }
            catch { }
            try { if (_stress.Running) _stress.Stop(); } catch { }
            try { _overlay.Close(); } catch { }
            _rtss.Clear();
            try { _history.Save(); } catch { }
            try { _keys.Dispose(); } catch { }
            try { _audio.Dispose(); } catch { }
            try { _mic.Dispose(); } catch { }
            try
            {
                UnregisterHotKey(_hwnd.Handle, HotkeyId);
                UnregisterHotKey(_hwnd.Handle, OverlayHotkeyId);
                UnregisterHotKey(_hwnd.Handle, GameHotkeyId);
                _macros?.UnregisterAll();
            }
            catch { }
            try { MonitorView.Shutdown(); } catch { }
            try { ScreensView.Shutdown(); } catch { }   // ekran gamasını tam sıfırlar
            try { SystemView.Shutdown(); } catch { }
            try { _tray.Dispose(); } catch { }
            try { _osd.Close(); } catch { }
        }
    }
}
