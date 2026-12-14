using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace MonsterFan.Controls
{
    /// <summary>Son N saniyenin küçük alan grafiği.</summary>
    public sealed class Sparkline : FrameworkElement
    {
        private readonly List<double> _values = new List<double>();

        public int Capacity { get; set; } = 90;
        public double Min { get; set; } = 30;
        public double Max { get; set; } = 100;

        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
            nameof(Stroke), typeof(Brush), typeof(Sparkline),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Stroke
        {
            get => (Brush)GetValue(StrokeProperty);
            set => SetValue(StrokeProperty, value);
        }

        public void Push(double v)
        {
            _values.Add(v);
            if (_values.Count > Capacity) _values.RemoveAt(0);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (_values.Count < 2 || w <= 0 || h <= 0) return;

            double step = w / (Capacity - 1);
            double x0 = w - step * (_values.Count - 1);
            Point P(int i) => new Point(x0 + step * i, h - (Clamp(_values[i]) - Min) / (Max - Min) * h);

            var line = new StreamGeometry();
            var area = new StreamGeometry();
            using (var l = line.Open())
            using (var a = area.Open())
            {
                l.BeginFigure(P(0), false, false);
                a.BeginFigure(new Point(x0, h), true, true);
                a.LineTo(P(0), false, false);
                for (int i = 1; i < _values.Count; i++)
                {
                    l.LineTo(P(i), true, true);
                    a.LineTo(P(i), false, false);
                }
                a.LineTo(new Point(w, h), false, false);
            }
            line.Freeze();
            area.Freeze();

            var color = (Stroke as SolidColorBrush)?.Color ?? Colors.White;
            var fill = new LinearGradientBrush(
                Color.FromArgb(70, color.R, color.G, color.B),
                Color.FromArgb(0, color.R, color.G, color.B), 90);
            fill.Freeze();
            dc.DrawGeometry(fill, null, area);
            dc.DrawGeometry(null, new Pen(Stroke, 1.6) { LineJoin = PenLineJoin.Round }, line);

            var last = P(_values.Count - 1);
            dc.DrawEllipse(Stroke, null, last, 2.6, 2.6);
        }

        private double Clamp(double v) => v < Min ? Min : v > Max ? Max : v;
    }
}
