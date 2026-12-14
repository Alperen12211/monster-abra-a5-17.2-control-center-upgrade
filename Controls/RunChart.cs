using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace MonsterFan.Controls
{
    /// <summary>Stres testlerinin CPU sıcaklık eğrileri üst üste: hangi ayar daha serin, bir bakışta.</summary>
    public sealed class RunChart : FrameworkElement
    {
        private const double PadL = 36, PadR = 12, PadT = 12, PadB = 24;
        private const double TMin = 40, TMax = 100;

        public static readonly Color[] Palette =
        {
            Color.FromRgb(0x3E, 0xE8, 0x3A), Color.FromRgb(0x3D, 0xA9, 0xFF), Color.FromRgb(0xFF, 0xB0, 0x20),
            Color.FromRgb(0xE0, 0x5C, 0xFF), Color.FromRgb(0xFF, 0x5C, 0x5C), Color.FromRgb(0xC9, 0xD3, 0xDC),
        };

        private List<(IReadOnlyList<byte> temps, Color color, bool live)> _series = new List<(IReadOnlyList<byte>, Color, bool)>();
        private int _maxSeconds = 120;

        public void SetData(IEnumerable<(IReadOnlyList<byte> temps, Color color, bool live)> series, int maxSeconds)
        {
            _series = series.ToList();
            _maxSeconds = Math.Max(30, maxSeconds);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var r = new Rect(PadL, PadT, Math.Max(1, ActualWidth - PadL - PadR), Math.Max(1, ActualHeight - PadT - PadB));
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), 1);
            var label = new SolidColorBrush(Color.FromRgb(0x6B, 0x75, 0x80));
            var face = new Typeface("Bahnschrift");

            double X(int s) => r.Left + s / (double)_maxSeconds * r.Width;
            double Y(double v) => r.Bottom - (Math.Clamp(v, TMin, TMax) - TMin) / (TMax - TMin) * r.Height;

            for (int v = 40; v <= 100; v += 10)
            {
                dc.DrawLine(grid, new Point(r.Left, Y(v)), new Point(r.Right, Y(v)));
                var ft = Text($"{v}°", face, 10.5, label, dip);
                dc.DrawText(ft, new Point(r.Left - ft.Width - 6, Y(v) - ft.Height / 2));
            }
            int step = _maxSeconds <= 120 ? 30 : 60;
            for (int s = 0; s <= _maxSeconds; s += step)
            {
                var ft = Text(s < 60 ? $"{s} sn" : $"{s / 60}:{s % 60:00}", face, 10.5, label, dip);
                dc.DrawText(ft, new Point(Math.Min(X(s) - ft.Width / 2, r.Right - ft.Width), r.Bottom + 6));
            }

            if (_series.Count == 0)
            {
                var ft = Text("Henüz test yok. Bir test başlat; her ayarın eğrisi burada üst üste görünür.", face, 12, label, dip);
                dc.DrawText(ft, new Point(r.Left + (r.Width - ft.Width) / 2, r.Top + r.Height / 2 - ft.Height / 2));
                return;
            }

            // Eskiler önce, canlı olan en üstte
            foreach (var (temps, color, live) in _series.OrderBy(s => s.live))
            {
                if (temps.Count < 2) continue;
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(X(0), Y(temps[0])), false, false);
                    for (int i = 1; i < temps.Count; i++) c.LineTo(new Point(X(i), Y(temps[i])), true, true);
                }
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(live ? (byte)255 : (byte)190, color.R, color.G, color.B)), live ? 2.4 : 1.6) { LineJoin = PenLineJoin.Round };
                dc.DrawGeometry(null, pen, g);
                if (live) dc.DrawEllipse(new SolidColorBrush(color), null, new Point(X(temps.Count - 1), Y(temps[temps.Count - 1])), 4, 4);
            }
        }

        private static FormattedText Text(string s, Typeface f, double size, Brush b, double dip) =>
            new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, size, b, dip);
    }
}
