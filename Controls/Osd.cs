using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MonsterFan.Controls
{
    /// <summary>Kısayolla mod değişince ekranın altında beliren kısa bildirim.</summary>
    public sealed class Osd : Window
    {
        private readonly TextBlock _title = new TextBlock();
        private readonly TextBlock _sub = new TextBlock();
        private readonly DispatcherTimer _hide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };

        public Osd()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            IsHitTestVisible = false;

            _title.FontFamily = new FontFamily("Bahnschrift");
            _title.FontSize = 26;
            _title.FontWeight = FontWeights.SemiBold;
            _title.Foreground = Brushes.White;
            _sub.FontFamily = new FontFamily("Bahnschrift");
            _sub.FontSize = 12;
            _sub.Foreground = new SolidColorBrush(Color.FromRgb(0x3E, 0xE8, 0x3A));
            _sub.Margin = new Thickness(0, 0, 0, 2);

            var stack = new StackPanel { Margin = new Thickness(26, 14, 26, 16) };
            stack.Children.Add(_sub);
            stack.Children.Add(_title);
            Content = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(240, 0x0B, 0x0D, 0x0F)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(140, 0x3E, 0xE8, 0x3A)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Child = stack,
            };
            _hide.Tick += (s, e) =>
            {
                _hide.Stop();
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
                fade.Completed += (_, __) => Hide();
                BeginAnimation(OpacityProperty, fade);
            };
        }

        public void Flash(string sub, string title)
        {
            _sub.Text = sub.ToUpperInvariant();
            _title.Text = title;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Show();
            UpdateLayout();
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - ActualWidth) / 2;
            Top = wa.Bottom - ActualHeight - 80;
            _hide.Stop();
            _hide.Start();
        }
    }
}
