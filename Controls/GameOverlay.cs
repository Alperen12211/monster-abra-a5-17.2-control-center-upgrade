using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using MonsterFan.Core;

namespace MonsterFan.Controls
{
    /// <summary>
    /// Oyunun üstünde köşede duran küçük gösterge. Tıklamalar içinden geçer, odak çalmaz.
    /// Pencereli ve kenarlıksız tam ekran oyunlarda görünür; özel (exclusive) tam ekranda görünmeyebilir.
    /// </summary>
    public sealed class GameOverlay : Window
    {
        private readonly TextBlock _cpu = Value(), _gpu = Value(), _fan = Value(), _mode = new TextBlock();
        private int _corner;   // 0 sol üst, 1 sağ üst, 2 sol alt, 3 sağ alt

        private static readonly Color Hot = Color.FromRgb(0xFF, 0x4D, 0x4D), Warm = Color.FromRgb(0xFF, 0xB0, 0x20);

        public GameOverlay()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            Focusable = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;

            _mode.FontFamily = new FontFamily("Bahnschrift");
            _mode.FontSize = 11;
            _mode.Foreground = new SolidColorBrush(Color.FromRgb(0x3E, 0xE8, 0x3A));
            _mode.Margin = new Thickness(0, 4, 0, 0);

            var grid = new Grid { Margin = new Thickness(12, 9, 12, 9) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void AddRow(string name, TextBlock v, int row)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = name, FontFamily = new FontFamily("Bahnschrift"), FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAC)), Margin = new Thickness(0, 1, 14, 1) };
                Grid.SetRow(l, row); Grid.SetRow(v, row); Grid.SetColumn(v, 1);
                grid.Children.Add(l); grid.Children.Add(v);
            }
            AddRow("CPU", _cpu, 0);
            AddRow("GPU", _gpu, 1);
            AddRow("FAN", _fan, 2);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_mode, 3); Grid.SetColumnSpan(_mode, 2);
            grid.Children.Add(_mode);

            Content = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(185, 0x07, 0x08, 0x0A)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 0x3E, 0xE8, 0x3A)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Child = grid,
            };
            SizeChanged += (s, e) => Place();
        }

        private static TextBlock Value() => new TextBlock
        {
            FontFamily = new FontFamily("Bahnschrift"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
        };

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var h = new WindowInteropHelper(this).Handle;
            const int GWL_EXSTYLE = -20;
            const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE);
        }

        public int Corner
        {
            get => _corner;
            set { _corner = value; Place(); }
        }

        private void Place()
        {
            var wa = SystemParameters.WorkArea;
            const double m = 14;
            Left = _corner % 2 == 0 ? wa.Left + m : wa.Right - ActualWidth - m;
            Top = _corner < 2 ? wa.Top + m : wa.Bottom - ActualHeight - m;
        }

        public void Update(FanStatus s, string mode)
        {
            _cpu.Text = $"{s.CpuTemp}°";
            _gpu.Text = $"{s.GpuTemp}°";
            _fan.Text = $"{s.CpuRpm} / {s.GpuRpm}";
            _cpu.Foreground = Brush(s.CpuTemp);
            _gpu.Foreground = Brush(s.GpuTemp);
            _mode.Text = mode;
            // Oyunlar kendini öne alabiliyor; her saniye odak çalmadan en üste geri tırman.
            // Kenarlıksız/pencereli tam ekranda işe yarar; özel tam ekranda hiçbir pencere görünmez (bkz. RtssOsd).
            var h = new WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero)
                SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private static Brush Brush(int t) =>
            t >= 90 ? new SolidColorBrush(Hot) : t >= 80 ? new SolidColorBrush(Warm) : Brushes.White;

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    }
}
