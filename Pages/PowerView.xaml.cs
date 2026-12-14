using System;
using System.Windows;
using System.Windows.Controls;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    public partial class PowerView : UserControl
    {
        private PowerService _power;
        private bool _syncing;
        private PowerMode _current;

        public event Action<string> Status;
        public event Action<PowerMode> Changed;

        public PowerView()
        {
            InitializeComponent();
        }

        public void Attach(PowerService power)
        {
            _power = power;
            Refresh();
        }

        public PowerMode Current => _current;

        /// <summary>Dışarıdan (tepsi menüsü) güç modu seç; Güç sayfasındaki seçimle aynı yoldan uygulanır. Başarılıysa true.</summary>
        public bool Select(PowerMode m)
        {
            if (_power == null) return false;
            if (RadioFor(m).IsChecked != true) RadioFor(m).IsChecked = true;   // Mode_Checked uygular
            return _current == m && RadioFor(m).IsChecked == true;
        }

        public static string ModeName(PowerMode m) => m switch
        {
            PowerMode.Quiet => "Sessiz",
            PowerMode.PowerSaving => "Güç tasarrufu",
            PowerMode.Performance => "Performans",
            _ => "Eğlence",
        };

        /// <summary>Fn tuşuyla dışarıdan değişmiş olabilir; ayardan yeniden okur.</summary>
        public void Refresh()
        {
            if (_power == null) return;
            var m = _power.Read();
            if (m == _current && RadioFor(m).IsChecked == true) return;
            _current = m;
            _syncing = true;
            RadioFor(m).IsChecked = true;
            _syncing = false;
            Changed?.Invoke(m);
        }

        // ---------- Windows güç planı ve işlemci Turbo (Clevo'dan bağımsız) ----------

        private bool _planSyncing;

        private RadioButton TurboRadio(bool ac, TurboMode m) => (ac, m) switch
        {
            (true, TurboMode.Off) => TurboAc0, (true, TurboMode.Enabled) => TurboAc1, (true, TurboMode.Aggressive) => TurboAc2,
            (false, TurboMode.Off) => TurboDc0, (false, TurboMode.Enabled) => TurboDc1, _ => TurboDc2,
        };

        /// <summary>Sayfa açılınca: Windows planlarını listele, aktif olanı ve Turbo değerlerini oku.</summary>
        public void RefreshPlan()
        {
            _planSyncing = true;
            try
            {
                PlanList.Children.Clear();
                var active = PowerPlan.Active();
                var plans = PowerPlan.List();
                foreach (var p in plans)
                {
                    var rb = new RadioButton
                    {
                        Style = (Style)FindResource("Segment"), GroupName = "plan", Content = p.Name, Tag = p.Id, IsChecked = active == p.Id,
                        ToolTip = $"{p.Name} güç planına geç. Seçince hemen geçerli olur.",
                    };
                    rb.Checked += Plan_Checked;
                    PlanList.Children.Add(rb);
                }
                PlanHint.Text = plans.Count == 0 ? "Windows güç planları okunamadı." : "";

                var ac = PowerPlan.ReadTurbo(true);
                var dc = PowerPlan.ReadTurbo(false);
                bool ok = ac != null && dc != null;
                TurboPanel.IsEnabled = ok;
                ToolTipService.SetShowOnDisabled(TurboPanel, true);
                if (!ok)
                {
                    TurboHint.Text = "Bu bilgisayarda işlemci Turbo ayarı okunamadı ya da değiştirilemiyor.";
                }
                else
                {
                    TurboHint.Text = "Kapalı = daha serin ve sessiz, daha düşük performans.";
                    TurboRadio(true, ac.Value).IsChecked = true;
                    TurboRadio(false, dc.Value).IsChecked = true;
                }
            }
            catch { TurboPanel.IsEnabled = false; }
            finally { _planSyncing = false; }
        }

        private void Plan_Checked(object sender, RoutedEventArgs e)
        {
            if (_planSyncing) return;
            var rb = (RadioButton)sender;
            var id = (Guid)rb.Tag;
            if (PowerPlan.SetActive(id)) Status?.Invoke($"Windows güç planı: {rb.Content} · {DateTime.Now:HH:mm:ss}");
            else Status?.Invoke("Windows güç planı değiştirilemedi.");
            RefreshPlan();   // seçilen planın Turbo değerlerini göster
        }

        private void Turbo_Checked(object sender, RoutedEventArgs e)
        {
            if (_planSyncing) return;
            var rb = (RadioButton)sender;
            bool ac = rb == TurboAc0 || rb == TurboAc1 || rb == TurboAc2;
            var mode = (TurboMode)int.Parse((string)rb.Tag);
            uint r = PowerPlan.WriteTurbo(ac, mode);
            if (r == 0)
            {
                string name = mode == TurboMode.Off ? "Kapalı" : mode == TurboMode.Enabled ? "Etkin" : "Agresif";
                Status?.Invoke($"İşlemci Turbo ({(ac ? "prizde" : "pilde")}): {name} · {DateTime.Now:HH:mm:ss}");
                return;
            }
            if (r == 5)
            {
                RefreshPlan();
                TurboPanel.IsEnabled = false;
                TurboHint.Text = "Windows bu ayarı değiştirmeye yetki vermedi (yönetici izni gerekiyor).";
                Status?.Invoke("İşlemci Turbo değiştirilemedi: yetki yok.");
                return;
            }
            Status?.Invoke($"İşlemci Turbo değiştirilemedi (Windows hata kodu {r}).");
            RefreshPlan();
        }

        private RadioButton RadioFor(PowerMode m) => m switch
        {
            PowerMode.Quiet => Quiet,
            PowerMode.PowerSaving => Saving,
            PowerMode.Performance => Performance,
            _ => Entertainment,
        };

        private void Mode_Checked(object sender, RoutedEventArgs e)
        {
            if (_syncing || _power == null) return;
            var m = sender == Quiet ? PowerMode.Quiet : sender == Saving ? PowerMode.PowerSaving
                  : sender == Performance ? PowerMode.Performance : PowerMode.Entertainment;
            try
            {
                _power.Set(m);
                _current = m;
                Status?.Invoke($"Güç modu: {ModeName(m)} · {DateTime.Now:HH:mm:ss}");
                Changed?.Invoke(m);
            }
            catch (Exception ex)
            {
                Status?.Invoke("Güç modu uygulanamadı: " + ex.Message);
                _syncing = true;
                RadioFor(_current).IsChecked = true;
                _syncing = false;
            }
        }
    }
}
