using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MonsterFan.Core;

namespace MonsterFan.Controls
{
    /// <summary>Son 24 saatin CPU/GPU sıcaklığı; fare ile üstüne gelince o anın değerleri.</summary>
    public sealed class HistoryChart : FrameworkElement
    {
        private const double PadL = 36, PadR = 12, PadT = 12, PadB = 24;
        private const double TMin = 30, TMax = 100;
        private IReadOnlyList<HistoryPoint> _pts = Array.Empty<HistoryPoint>();
        private double _hoverX = double.NaN;

        public Color CpuColor { get; set; } = Color.FromRgb(0x3E, 0xE8, 0x3A);
        public Color GpuColor { get; set; } = Color.FromRgb(0xC9, 0xD3, 0xDC);

        public void SetData(IReadOnlyList<HistoryPoint> pts)
        {
            _pts = pts;
            InvalidateVisual();
        }

        private Rect Plot => new Rect(PadL, PadT, Math.Max(1, ActualWidth - PadL - PadR), Math.Max(1, ActualHeight - PadT - PadB));

        protected override void OnRender(DrawingContext dc)
        {
            var r = Plot;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), 1);
            var label = new SolidColorBrush(Color.FromRgb(0x6B, 0x75, 0x80));
            var face = new Typeface("Bahnschrift");
            var now = DateTime.Now;
            var start = now.AddHours(-24);

            double X(DateTime t) => r.Left + (t - start).TotalSeconds / (24 * 3600.0) * r.Width;
            double Y(double v) => r.Bottom - (Math.Clamp(v, TMin, TMax) - TMin) / (TMax - TMin) * r.Height;

            for (int v = 40; v <= 100; v += 20)
            {
                dc.DrawLine(grid, new Point(r.Left, Y(v)), new Point(r.Right, Y(v)));
                var ft = Text($"{v}°", face, 10.5, label, dip);
                dc.DrawText(ft, new Point(r.Left - ft.Width - 6, Y(v) - ft.Height / 2));
            }
            for (int h = 0; h <= 24; h += 4)
            {
                var t = start.AddHours(h);
                double x = X(t);
                dc.DrawLine(grid, new Point(x, r.Top), new Point(x, r.Bottom));
                var ft = Text(h == 24 ? "şimdi" : t.ToString("HH:mm"), face, 10.5, label, dip);
                dc.DrawText(ft, new Point(Math.Min(x - ft.Width / 2, r.Right - ft.Width), r.Bottom + 6));
            }

            if (_pts.Count < 2)
            {
                var ft = Text("Veri toplanıyor… Grafik program açık kaldıkça dolar.", face, 12, label, dip);
                dc.DrawText(ft, new Point(r.Left + (r.Width - ft.Width) / 2, r.Top + r.Height / 2 - ft.Height / 2));
                return;
            }

            Series(dc, p => p.Gpu, GpuColor, X, Y, false);
            Series(dc, p => p.Cpu, CpuColor, X, Y, true);

            if (!double.IsNaN(_hoverX))
            {
                var t = start.AddSeconds((_hoverX - r.Left) / r.Width * 24 * 3600);
                HistoryPoint best = _pts[0];
                foreach (var p in _pts) if (Math.Abs((p.Time - t).TotalSeconds) < Math.Abs((best.Time - t).TotalSeconds)) best = p;
                double x = X(best.Time);
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1), new Point(x, r.Top), new Point(x, r.Bottom));
                var ft = Text($"{best.Time:HH:mm}   CPU {best.Cpu}°  GPU {best.Gpu}°   fan %{best.CpuDuty}", face, 12, Brushes.White, dip);
                var box = new Rect(Math.Min(x + 8, r.Right - ft.Width - 16), r.Top + 4, ft.Width + 16, ft.Height + 8);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x1E, 0x22)), null, box, 6, 6);
                dc.DrawText(ft, new Point(box.Left + 8, box.Top + 4));
            }
        }

        private void Series(DrawingContext dc, Func<HistoryPoint, double> v, Color c, Func<DateTime, double> X, Func<double, double> Y, bool fill)
        {
            var line = new StreamGeometry();
            var area = new StreamGeometry();
            var r = Plot;
            using (var l = line.Open())
            using (var a = area.Open())
            {
                bool started = false;
                DateTime prev = DateTime.MinValue;
                foreach (var p in _pts)
                {
                    var pt = new Point(X(p.Time), Y(v(p)));
                    // Program kapalıyken oluşan boşlukları birleştirme
                    bool gap = started && (p.Time - prev).TotalMinutes > 2;
                    if (!started || gap) { l.BeginFigure(pt, false, false); started = true; }
                    else l.LineTo(pt, true, true);
                    prev = p.Time;
                }
                if (fill)
                {
                    a.BeginFigure(new Point(X(_pts[0].Time), r.Bottom), true, true);
                    foreach (var p in _pts) a.LineTo(new Point(X(p.Time), Y(v(p))), false, false);
                    a.LineTo(new Point(X(_pts[_pts.Count - 1].Time), r.Bottom), false, false);
                }
            }
            if (fill)
                dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(60, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90), null, area);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(c), 1.5) { LineJoin = PenLineJoin.Round }, line);
        }

        private static FormattedText Text(string s, Typeface f, double size, Brush b, double dip) =>
            new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, size, b, dip);

        protected override void OnMouseMove(MouseEventArgs e) { _hoverX = e.GetPosition(this).X; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { _hoverX = double.NaN; InvalidateVisual(); }
    }
}
