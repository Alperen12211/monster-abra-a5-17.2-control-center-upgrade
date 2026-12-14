using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MonsterFan.Core;

namespace MonsterFan.Controls
{
    /// <summary>Klavyenin canlı önizlemesi (tek bölge); efektleri motorla aynı hesapla canlandırır.</summary>
    public sealed class KeyboardPreview : FrameworkElement
    {
        // Satır başına tuş genişlikleri (1 = standart tuş)
        private static readonly double[][] Rows =
        {
            new double[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 },
            new double[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 1, 1 },
            new double[] { 1.5, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5, 1, 1 },
            new double[] { 1.8, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.2, 1, 1 },
            new double[] { 2.3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.7, 1, 1 },
            new double[] { 1.3, 1, 1, 1.3, 6.2, 1.3, 1, 1, 1, 1, 1, 1 },
        };

        private readonly DispatcherTimer _anim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        private double _t;
        private KbState _state;
        private int _selectedZone = -1;
        private SoftEffect _fx = SoftEffect.Static;
        private double _speed = 1;
        private Func<Rgb?> _live = () => null;

        public KeyboardPreview()
        {
            _anim.Tick += (s, e) => { _t += 0.04 * _speed; InvalidateVisual(); };
            IsVisibleChanged += (s, e) => UpdateTimer();
        }

        /// <param name="live">Motorun klavyeye en son yazdığı kare; varsa önizleme birebir onu gösterir.</param>
        public void Show(KbState state, int selectedZone, SoftEffect fx = SoftEffect.Static, double speed = 1, Func<Rgb?> live = null)
        {
            _state = state;
            _selectedZone = selectedZone;
            _fx = fx;
            _speed = speed;
            if (live != null) _live = live;
            UpdateTimer();
            InvalidateVisual();
        }

        private bool Animated => _state != null && _state.On && _fx != SoftEffect.Static;

        private void UpdateTimer()
        {
            if (Animated && IsVisible) _anim.Start(); else _anim.Stop();
        }

        /// <summary>Klavyeye giden kareyle aynı hesap (LightEngine.Compute).</summary>
        private Color ZoneColor(int zone, double xNorm)
        {
            var s = _state;
            var c = _fx == SoftEffect.Static
                ? (s.Effect == KbEffect.Zones ? s.Zones[zone] : s.All)
                : _live() ?? LightEngine.Compute(_fx, _t, s.All, SimulatedInputs());  // klavye tek bölge
            return Color.FromRgb(c.R, c.G, c.B);
        }

        /// <summary>Motor çalışmıyorken yeni efektlerin önizlemesi için sahte girdiler (Odak hızlandırılmış, ağ ve ısı döngülü).</summary>
        private LightInputs SimulatedInputs()
        {
            var inp = default(LightInputs);
            switch (_fx)
            {
                case SoftEffect.Focus:
                    inp.Elapsed = _t * 60;   // 30 sn'de bir tam döngü
                    break;
                case SoftEffect.DownloadBeacon:
                {
                    double c = _t % 14;      // 8 sn aktarım, 6 sn yeşil sönüm
                    if (c < 8) { inp.NetRate = 0.5f; inp.NetPhase = _t * 2.5; inp.SinceNetStop = 1e9; }
                    else inp.SinceNetStop = c - 8;
                    break;
                }
                case SoftEffect.ThermalTide:
                    inp.TempRate = 8 * Math.Sin(_t / 3.0);
                    break;
            }
            return inp;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            // Kasa
            var deck = new Rect(0, 0, w, h);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x0C, 0x0E, 0x10)), new Pen(new SolidColorBrush(Color.FromRgb(0x24, 0x28, 0x2D)), 1), deck, 16, 16);

            double pad = 18, gap = 5;
            // Satır genişliği = toplam * tuş + (toplam - 1) * boşluk; en geniş satır sığmalı.
            double units = 0;
            foreach (var row in Rows)
            {
                double t = 0;
                foreach (var u in row) t += u;
                units = Math.Max(units, t);
            }
            double keyW = (w - pad * 2 - gap * (units - 1)) / units;
            double keyH = Math.Min(keyW * 0.92, (h - pad * 2 - gap * (Rows.Length - 1)) / Rows.Length);
            double gridH = keyH * Rows.Length + gap * (Rows.Length - 1);
            double y = (h - gridH) / 2;

            bool on = _state != null && _state.On;
            double level = on ? Math.Clamp(_state.Level, 1, 4) / 4.0 : 0;
            var keyFace = new SolidColorBrush(Color.FromRgb(0x15, 0x18, 0x1B));

            foreach (var row in Rows)
            {
                double total = 0;
                foreach (var u in row) total += u;
                double rowW = total * keyW + (row.Length - 1) * gap;
                double x = (w - rowW) / 2;
                foreach (var u in row)
                {
                    double kw = u * keyW + (u - 1) * gap;
                    var r = new Rect(x, y, kw, keyH);
                    double cx = (x + kw / 2) / w;
                    int zone = cx < 1 / 3.0 ? 0 : cx < 2 / 3.0 ? 1 : 2;

                    dc.DrawRoundedRectangle(keyFace, null, r, 5, 5);
                    if (on)
                    {
                        var c = ZoneColor(zone, cx);
                        double a = 0.35 + 0.65 * level;
                        if (_selectedZone >= 0 && zone != _selectedZone) a *= 0.35;
                        var glow = new SolidColorBrush(Color.FromArgb((byte)(70 * a), c.R, c.G, c.B));
                        dc.DrawRoundedRectangle(glow, null, Inflate(r, 2.5), 7, 7);
                        var edge = new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * a), c.R, c.G, c.B)), 1.4);
                        dc.DrawRoundedRectangle(keyFace, edge, r, 5, 5);
                        var legend = new SolidColorBrush(Color.FromArgb((byte)(220 * a), c.R, c.G, c.B));
                        if (kw < keyW * 1.6)
                            dc.DrawRoundedRectangle(legend, null, new Rect(r.X + r.Width * 0.3, r.Y + r.Height * 0.3, r.Width * 0.18, r.Height * 0.14), 1, 1);
                    }
                    x += kw + gap;
                }
                y += keyH + gap;
            }

            if (_state == null || _state.Effect != KbEffect.Zones) return;
            // Bölge sınırları
            var dash = new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 1) { DashStyle = new DashStyle(new double[] { 2, 4 }, 0) };
            dc.DrawLine(dash, new Point(w / 3, 8), new Point(w / 3, h - 8));
            dc.DrawLine(dash, new Point(2 * w / 3, 8), new Point(2 * w / 3, h - 8));
        }

        private static Rect Inflate(Rect r, double d) => new Rect(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d);

        private static Color Scale(Color c, double k) =>
            Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

        public static Color Hue(double h)
        {
            h = ((h % 360) + 360) % 360;
            double x = 1 - Math.Abs(h / 60 % 2 - 1);
            (double r, double g, double b) = h < 60 ? (1.0, x, 0.0) : h < 120 ? (x, 1.0, 0.0) : h < 180 ? (0.0, 1.0, x)
                : h < 240 ? (0.0, x, 1.0) : h < 300 ? (x, 0.0, 1.0) : (1.0, 0.0, x);
            return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        }
    }
}
