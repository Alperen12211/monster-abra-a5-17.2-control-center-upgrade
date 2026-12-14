using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    public partial class SystemView : UserControl
    {
        private AppSettings _s;
        private History _history;
        private KeyActivity _keys;
        private bool _syncing;
        private readonly DispatcherTimer _cleanTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private int _cleanLeft;

        // Ses (ekran rengi ve yenileme hızı Ekranlar sayfasına taşındı)
        private readonly VolumeControl _vol = new VolumeControl();
        private readonly DispatcherTimer _volTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };

        /// <summary>true: temizleme başladı (fanları Maks'a al), false: bitti (önceki moda dön).</summary>
        public event Action<bool> FanClean;
        public event Action<string> Status;

        public SystemView()
        {
            InitializeComponent();
            _cleanTimer.Tick += (s, e) =>
            {
                _cleanLeft--;
                CleanButton.Content = $"{_cleanLeft} sn";
                if (_cleanLeft <= 0) EndClean();
            };
            // Ses düzeyi Windows'tan ya da klavyeden değişebilir; sayfa görünürken yavaşça eşitle.
            _volTimer.Tick += (s, e) => RefreshVolume();
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) { RefreshVolume(); _volTimer.Start(); }
                else _volTimer.Stop();
            };
        }

        /// <summary>Fan sürücüsü yoksa fan temizleme düğmesi pasif olur.</summary>
        public void SetFanAvailable(bool ok)
        {
            CleanButton.IsEnabled = ok;
            ToolTipService.SetShowOnDisabled(CleanButton, true);
            if (!ok) CleanButton.ToolTip = "Fan temizleme için Clevo sürücüsüne bağlanılamadı.";
        }

        public void Attach(AppSettings s, History history, KeyActivity keys)
        {
            _s = s;
            _history = history;
            _keys = keys;
            _syncing = true;
            OptWinLock.IsChecked = s.WinKeyLock;
            _syncing = false;
            _keys.BlockWinKey = s.WinKeyLock || GameState.Active;
            _keys.Update();
            Refresh();
        }

        /// <summary>Sayfa açılınca: pil ve grafik.</summary>
        public void Refresh()
        {
            var b = BatteryHealth.Read();
            if (b.Present)
            {
                BatHealth.Text = b.HealthPercent.ToString();
                BatBar.Width = Math.Clamp(b.HealthPercent, 0, 100) / 100.0 * 290;
                BatBar.Background = b.HealthPercent >= 80 ? (Brush)FindResource("Accent")
                    : new SolidColorBrush(b.HealthPercent >= 60 ? Color.FromRgb(0xFF, 0xB0, 0x20) : Color.FromRgb(0xFF, 0x4D, 0x4D));
                BatDetail.Text = $"Yeniyken {b.DesignMWh / 1000.0:0.0} Wh, şimdi tam dolu {b.FullMWh / 1000.0:0.0} Wh."
                    + (b.Cycles >= 0 ? $"\nŞarj döngüsü: {b.Cycles}" : "")
                    + $"\nŞu an %{Automator.BatteryPercent} · {(Automator.OnBattery ? "pilde" : "prizde")}";
            }
            else
            {
                BatHealth.Text = "--";
                BatDetail.Text = System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
                    ? "Windows pil algılamıyor: pil çıkarılmış ya da arızalı olabilir. Laptop şu an yalnızca adaptörle çalışıyor; fiş çekilirse kapanır."
                    : "Pil bilgisi okunamadı.";
            }

            _syncing = true;
            var tp = Touchpad.IsEnabled;
            OptTouchpad.IsChecked = tp == true;
            OptTouchpad.IsEnabled = tp != null;
            _syncing = false;

            UpdateHistory();
        }

        private async void Touchpad_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            bool want = OptTouchpad.IsChecked == true;
            Touchpad.Set(want);
            await System.Threading.Tasks.Task.Delay(600);
            bool ok = Touchpad.IsEnabled == want;
            Status?.Invoke(ok ? (want ? "Dokunmatik yüzey açıldı" : "Dokunmatik yüzey kapatıldı") : "Dokunmatik yüzey değiştirilemedi.");
            _syncing = true; OptTouchpad.IsChecked = Touchpad.IsEnabled == true; _syncing = false;
        }

        public void UpdateHistory()
        {
            Chart.SetData(_history.Points);
            var (cpuMax, gpuMax, cpuAvg, gpuAvg, at) = _history.Stats();
            HistoryStats.Text = cpuMax == 0 ? ""
                : $"En yüksek: CPU {cpuMax}° ({at:HH:mm}), GPU {gpuMax}°   ·   Ortalama: CPU {cpuAvg}°, GPU {gpuAvg}°";
        }

        private void Clean_Click(object sender, RoutedEventArgs e)
        {
            if (_cleanTimer.IsEnabled) { EndClean(); return; }
            _cleanLeft = 30;
            CleanButton.Content = "30 sn";
            FanClean?.Invoke(true);
            _cleanTimer.Start();
        }

        private void EndClean()
        {
            _cleanTimer.Stop();
            CleanButton.Content = "Başlat";
            FanClean?.Invoke(false);
        }

        private void WinLock_Click(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            _s.WinKeyLock = OptWinLock.IsChecked == true;
            _s.Save();
            _keys.BlockWinKey = _s.WinKeyLock || GameState.Active;   // oyun modu açıkken kilit açık kalır
            _keys.Update();
        }

        /// <summary>Program kapanırken ses zamanlayıcısını ve oturumunu bırak.</summary>
        public void Shutdown()
        {
            _volTimer.Stop();
            _vol.Dispose();
        }

        // ---------- Ses ----------

        private bool _volSyncing;

        private void RefreshVolume()
        {
            if (VolSlider.IsMouseCaptureWithin) return;   // kullanıcı sürüklerken karışma
            var st = _vol.Read();
            _volSyncing = true;
            VolSlider.IsEnabled = VolMute.IsEnabled = st != null;
            if (st != null)
            {
                VolSlider.Value = st.Level * 100;
                VolText.Text = $"%{st.Level * 100:0}";
                VolMute.IsChecked = st.Muted;
                VolDevice.Text = st.Device;
            }
            else { VolText.Text = "--"; VolDevice.Text = "Çıkış aygıtı yok"; }
            _volSyncing = false;
        }

        private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_volSyncing || !IsLoaded) return;
            VolText.Text = $"%{e.NewValue:0}";
            _vol.SetLevel(e.NewValue / 100.0);
        }

        private void Mute_Click(object sender, RoutedEventArgs e)
        {
            if (_volSyncing) return;
            if (!_vol.SetMute(VolMute.IsChecked == true)) RefreshVolume();
        }
    }
}
