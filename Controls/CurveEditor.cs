using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MonsterFan.Core;

namespace MonsterFan.Controls
{
    /// <summary>
    /// Sıcaklık → fan yüzdesi eğrisi. Ortadaki iki nokta sürüklenir; ilk nokta BIOS'a, son nokta 100°C/%100'e kilitli.
    /// </summary>
    public sealed class CurveEditor : FrameworkElement
    {
        private const double TMin = 20, TMax = 100;
        private const double PadL = 38, PadR = 16, PadT = 14, PadB = 28;
        private const double HitRadius = 16;

        private FanCurve _curve;
        private int _drag = -1, _hover = -1;

        public event EventHandler CurveChanged;

        public FanCurve Curve
        {
            get => _curve;
            set { _curve = value?.Clone(); InvalidateVisual(); }
        }

        public double LiveTemp { get; private set; } = double.NaN;
        public double LiveDuty { get; private set; } = double.NaN;

        public void SetLive(double temp, double duty)
        {
            LiveTemp = temp;
            LiveDuty = duty;
            InvalidateVisual();
        }

        public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
            nameof(Accent), typeof(Color), typeof(CurveEditor),
            new FrameworkPropertyMetadata(Color.FromRgb(0x3E, 0xE8, 0x3A), FrameworkPropertyMetadataOptions.AffectsRender));

        public Color Accent
        {
            get => (Color)GetValue(AccentProperty);
            set => SetValue(AccentProperty, value);
        }

        public CurveEditor()
        {
            Focusable = false;
            ClipToBounds = true;
        }

        private Rect Plot => new Rect(PadL, PadT, Math.Max(1, ActualWidth - PadL - PadR), Math.Max(1, ActualHeight - PadT - PadB));

        private Point ToPx(double t, double d)
        {
            var r = Plot;
            return new Point(r.Left + (t - TMin) / (TMax - TMin) * r.Width, r.Bottom - d / 100.0 * r.Height);
        }

        private (double t, double d) FromPx(Point p)
        {
            var r = Plot;
            return (TMin + (p.X - r.Left) / r.Width * (TMax - TMin), (r.Bottom - p.Y) / r.Height * 100.0);
        }

        private Point[] Points() => new[]
        {
            ToPx(_curve.T0, _curve.D0), ToPx(_curve.T1, _curve.D1),
            ToPx(_curve.T2, _curve.D2), ToPx(100, 100),
        };

        protected override void OnRender(DrawingContext dc)
        {
            var r = Plot;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), 1);
            var labelBrush = new SolidColorBrush(Color.FromRgb(0x6B, 0x75, 0x80));
            var face = new Typeface(new FontFamily("Bahnschrift"), FontStyles.Normal, FontWeights.Normal, FontStretches.SemiCondensed);

            for (int t = 20; t <= 100; t += 10)
            {
                var x = ToPx(t, 0).X;
                dc.DrawLine(gridPen, new Point(x, r.Top), new Point(x, r.Bottom));
                var ft = Text($"{t}°", face, 11, labelBrush, dip);
                dc.DrawText(ft, new Point(x - ft.Width / 2, r.Bottom + 7));
            }
            for (int d = 0; d <= 100; d += 20)
            {
                var y = ToPx(TMin, d).Y;
                dc.DrawLine(gridPen, new Point(r.Left, y), new Point(r.Right, y));
                var ft = Text($"%{d}", face, 11, labelBrush, dip);
                dc.DrawText(ft, new Point(r.Left - ft.Width - 8, y - ft.Height / 2));
            }

            if (_curve == null) return;
            var accent = Accent;
            var pts = Points();
            var start = ToPx(TMin, _curve.D0);

            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(start.X, r.Bottom), true, true);
                g.LineTo(start, false, false);
                foreach (var p in pts) g.LineTo(p, false, false);
                g.LineTo(new Point(pts[3].X, r.Bottom), false, false);
            }
            var fill = new LinearGradientBrush(Color.FromArgb(90, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B), 90);
            dc.DrawGeometry(fill, null, area);

            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(start, false, false);
                foreach (var p in pts) g.LineTo(p, true, true);
            }
            var glow = new Pen(new SolidColorBrush(Color.FromArgb(50, accent.R, accent.G, accent.B)), 8) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, glow, line);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(accent), 2.4) { LineJoin = PenLineJoin.Round }, line);

            if (!double.IsNaN(LiveTemp))
            {
                var white = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255));
                var dash = new Pen(white, 1) { DashStyle = new DashStyle(new double[] { 3, 4 }, 0) };
                var lp = ToPx(Math.Clamp(LiveTemp, TMin, TMax), Math.Clamp(LiveDuty, 0, 100));
                dc.DrawLine(dash, new Point(lp.X, r.Top), new Point(lp.X, r.Bottom));
                dc.DrawEllipse(Brushes.White, null, lp, 4, 4);
                var ft = Text($"ŞU AN {LiveTemp:0}° · %{LiveDuty:0}", face, 11, Brushes.White, dip);
                double tx = Math.Min(lp.X + 8, r.Right - ft.Width);
                dc.DrawText(ft, new Point(tx, r.Top + 2));
            }

            var bg = new SolidColorBrush(Color.FromRgb(0x0E, 0x11, 0x15));
            var accentBrush = new SolidColorBrush(accent);
            var lockedPen = new Pen(new SolidColorBrush(Color.FromRgb(0x55, 0x5E, 0x69)), 2);
            for (int i = 0; i < pts.Length; i++)
            {
                bool editable = i == 1 || i == 2;
                if (!editable)
                {
                    dc.DrawEllipse(bg, lockedPen, pts[i], 4.5, 4.5);
                    continue;
                }
                bool active = i == _drag || i == _hover;
                if (active)
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(55, accent.R, accent.G, accent.B)), null, pts[i], 15, 15);
                dc.DrawEllipse(bg, new Pen(accentBrush, 3), pts[i], 7, 7);
                if (active)
                {
                    int t = i == 1 ? _curve.T1 : _curve.T2;
                    int d = i == 1 ? _curve.D1 : _curve.D2;
                    var ft = Text($"{t}°C   %{d}", face, 13, Brushes.White, dip);
                    var box = new Rect(pts[i].X - ft.Width / 2 - 8, pts[i].Y - 40, ft.Width + 16, ft.Height + 8);
                    if (box.Left < 2) box.X = 2;
                    if (box.Right > ActualWidth - 2) box.X = ActualWidth - 2 - box.Width;
                    if (box.Top < 2) box.Y = pts[i].Y + 16;
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x22, 0x29)), new Pen(accentBrush, 1), box, 6, 6);
                    dc.DrawText(ft, new Point(box.Left + 8, box.Top + 4));
                }
            }
        }

        private static FormattedText Text(string s, Typeface face, double size, Brush brush, double dip) =>
            new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dip);

        private int HitTest(Point p)
        {
            if (_curve == null) return -1;
            var pts = Points();
            for (int i = 1; i <= 2; i++)
                if ((pts[i] - p).Length <= HitRadius) return i;
            return -1;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _drag = HitTest(e.GetPosition(this));
            if (_drag >= 0)
            {
                CaptureMouse();
                e.Handled = true;
                InvalidateVisual();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_drag < 0)
            {
                int h = HitTest(p);
                if (h != _hover) { _hover = h; InvalidateVisual(); }
                Cursor = h >= 0 ? Cursors.Hand : null;
                return;
            }

            var (t, d) = FromPx(p);
            int ti = (int)Math.Round(t), di = (int)Math.Round(d);
            var c = _curve;
            if (_drag == 1)
            {
                c.T1 = Math.Clamp(ti, c.T0 + 2, c.T2 - 2);
                c.D1 = Math.Clamp(di, c.D0 + 1, c.D2 - 1);
            }
            else
            {
                c.T2 = Math.Clamp(ti, c.T1 + 2, 98);
                c.D2 = Math.Clamp(di, c.D1 + 1, 99);
            }
            InvalidateVisual();
            CurveChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (_drag >= 0)
            {
                _drag = -1;
                ReleaseMouseCapture();
                InvalidateVisual();
            }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            if (_hover >= 0 && _drag < 0) { _hover = -1; InvalidateVisual(); }
        }
    }
}
