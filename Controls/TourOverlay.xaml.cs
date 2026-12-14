using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MonsterFan.Controls
{
    /// <summary>İlk kullanım turu: ana pencerenin üstünde adım adım kısa açıklamalar.</summary>
    public partial class TourOverlay : UserControl
    {
        public sealed class Step
        {
            public string Title, Body;
            public bool Center;   // karşılama ve bitiş adımları ortada, diğerleri altta (arkadaki sayfa görünsün)
            public Step(string title, string body, bool center = false) { Title = title; Body = body; Center = center; }
        }

        private Step[] _steps = Array.Empty<Step>();
        private int _index;

        /// <summary>Adım değişince çağrılır (ana pencere ilgili sayfaya geçer).</summary>
        public event Action<int> StepChanged;
        /// <summary>Tur bitti (true) ya da atlandı (false).</summary>
        public event Action<bool> Closed;

        public bool IsRunning => Visibility == Visibility.Visible;

        public TourOverlay()
        {
            InitializeComponent();
        }

        public void Start(Step[] steps)
        {
            _steps = steps;
            BuildDots();
            Visibility = Visibility.Visible;
            Show(0);
            Focus();
        }

        private void BuildDots()
        {
            Dots.Children.Clear();
            for (int i = 0; i < _steps.Length; i++)
                Dots.Children.Add(new Ellipse { Width = 6, Height = 6, Margin = new Thickness(3, 0, 0, 0) });
        }

        private void Show(int i)
        {
            _index = Math.Clamp(i, 0, _steps.Length - 1);
            var s = _steps[_index];
            StepText.Text = $"{_index + 1} / {_steps.Length}";
            TitleText.Text = s.Title;
            BodyText.Text = s.Body;
            BackButton.Visibility = _index == 0 ? Visibility.Collapsed : Visibility.Visible;
            bool last = _index == _steps.Length - 1;
            NextButton.Content = last ? "Bitir" : "İleri";
            NextButton.ToolTip = last ? "Turu bitirir." : "Sonraki adıma geç.";
            SkipButton.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
            Box.VerticalAlignment = s.Center ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            Box.Margin = s.Center ? new Thickness(0) : new Thickness(0, 0, 0, 56);
            for (int d = 0; d < Dots.Children.Count; d++)
                ((Ellipse)Dots.Children[d]).Fill = d == _index ? (Brush)FindResource("Accent") : (Brush)FindResource("Line");
            StepChanged?.Invoke(_index);
        }

        private void Finish(bool completed)
        {
            Visibility = Visibility.Collapsed;
            Closed?.Invoke(completed);
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_index >= _steps.Length - 1) Finish(true); else Show(_index + 1);
        }

        private void Back_Click(object sender, RoutedEventArgs e) => Show(_index - 1);
        private void Skip_Click(object sender, RoutedEventArgs e) => Finish(false);

        private void Overlay_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Right || e.Key == Key.Enter) { Next_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.Left && _index > 0) { Back_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        }
    }
}
