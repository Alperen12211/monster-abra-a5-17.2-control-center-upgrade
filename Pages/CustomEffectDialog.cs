using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    /// <summary>"Kendi efektini yap" penceresi: isim, 2–6 renk, geçiş türü ve süre. Kod ile kurulan karanlık tema penceresi.</summary>
    public sealed class CustomEffectDialog : Window
    {
        private readonly CustomEffect _existing;
        private readonly List<CustomEffect> _all;
        private readonly List<Rgb> _colors = new List<Rgb>();
        private CustomMode _mode = CustomMode.Fade;
        private readonly TextBox _name = new TextBox();
        private readonly StackPanel _chips = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly Slider _secs = new Slider { Minimum = 0.3, Maximum = 10, Value = 2 };
        private readonly TextBlock _secText = new TextBlock();
        private readonly TextBlock _error = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(255, 107, 107)), FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Border _preview = new Border { Height = 34, CornerRadius = new CornerRadius(8) };
        private readonly Button _add;
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        private double _t;

        public CustomEffect Result { get; private set; }
        public bool Deleted { get; private set; }

        private Brush R(string key) => (Brush)Application.Current.FindResource(key);

        public CustomEffectDialog(CustomEffect existing, List<CustomEffect> all)
        {
            _existing = existing;
            _all = all;
            Title = existing == null ? "Yeni efekt" : "Efekti düzenle";
            Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = R("Bg"); Foreground = R("Text");
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

            if (existing != null) { _colors.AddRange(existing.Colors); _mode = existing.Mode; _secs.Value = Math.Clamp(existing.Seconds, 0.3, 10); _name.Text = existing.Name; }
            else { _colors.Add(new Rgb(255, 0, 170)); _colors.Add(new Rgb(0, 230, 255)); }

            var root = new StackPanel { Margin = new Thickness(22) };
            root.Children.Add(Eyebrow("İSİM"));
            _name.Background = R("PanelHi"); _name.Foreground = R("Text"); _name.CaretBrush = R("Accent"); _name.BorderBrush = R("Line");
            _name.Padding = new Thickness(10, 7, 10, 7); _name.FontSize = 14; _name.MaxLength = 20;
            _name.ToolTip = "Efektin adı; renk temalarının yanındaki listede bu isimle görünür.";
            root.Children.Add(_name);

            root.Children.Add(Eyebrow("RENKLER (2–6)", 16));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_chips);
            _add = new Button { Style = (Style)Application.Current.FindResource("GhostButton"), Content = "+ Renk", Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Efekte yeni bir renk ekler (en fazla 6)." };
            _add.Click += (s, e) => { if (_colors.Count < 6) { _colors.Add(KeyboardView.Palette[_colors.Count % KeyboardView.Palette.Length].color is Color c ? new Rgb(c.R, c.G, c.B) : new Rgb()); RebuildChips(); } };
            row.Children.Add(_add);
            root.Children.Add(row);

            root.Children.Add(Eyebrow("GEÇİŞ TÜRÜ", 16));
            var seg = new Border { Background = R("Bg"), CornerRadius = new CornerRadius(9), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(ModeButton("Yumuşak geçiş", CustomMode.Fade, "Renkler birbirine yavaşça karışarak akar."));
            sp.Children.Add(ModeButton("Nefes", CustomMode.Breathe, "Her renk nefes alır gibi parlayıp söner, sonra sıradaki renge geçilir."));
            sp.Children.Add(ModeButton("Çakma", CustomMode.Flash, "Renkler aniden, geçişsiz değişir."));
            seg.Child = sp;
            root.Children.Add(seg);

            var sg = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            sg.Children.Add(new TextBlock { Text = "SÜRE (HER RENK)", Style = (Style)Application.Current.FindResource("Eyebrow"), VerticalAlignment = VerticalAlignment.Center });
            _secText.HorizontalAlignment = HorizontalAlignment.Right; _secText.FontFamily = new FontFamily("Bahnschrift"); _secText.FontSize = 13;
            sg.Children.Add(_secText);
            root.Children.Add(sg);
            _secs.Style = (Style)Application.Current.FindResource("Thin"); _secs.Margin = new Thickness(0, 6, 0, 0);
            _secs.ToolTip = "Her renkte kaç saniye kalınacağı. Düşük değer hızlı, yüksek değer yavaş efekt demek.";
            _secs.ValueChanged += (s, e) => UpdateSecText();
            root.Children.Add(_secs);

            root.Children.Add(Eyebrow("ÖNİZLEME", 16));
            _preview.ToolTip = "Efektin klavyedeki gibi canlı önizlemesi.";
            root.Children.Add(_preview);
            root.Children.Add(_error);

            var btns = new Grid { Margin = new Thickness(0, 18, 0, 0) };
            if (existing != null)
            {
                var del = new Button { Style = (Style)Application.Current.FindResource("GhostButton"), Content = "Sil", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 14, 6),
                    ToolTip = "Bu efekti kalıcı olarak siler." };
                del.Click += (s, e) => { Deleted = true; DialogResult = true; };
                btns.Children.Add(del);
            }
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Style = (Style)Application.Current.FindResource("GhostButton"), Content = "Vazgeç", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), IsCancel = true,
                ToolTip = "Değişiklikleri kaydetmeden kapatır." };
            var save = new Button { Style = (Style)Application.Current.FindResource("PrimaryButton"), Content = "Kaydet ve uygula", Padding = new Thickness(16, 6, 16, 6), IsDefault = true,
                ToolTip = "Efekti kaydeder ve klavyeye uygular." };
            save.Click += Save_Click;
            right.Children.Add(cancel); right.Children.Add(save);
            btns.Children.Add(right);
            root.Children.Add(btns);
            Content = root;

            RebuildChips();
            UpdateSecText();
            _timer.Tick += (s, e) => { _t += 0.04; _preview.Background = new SolidColorBrush(PreviewColor()); };
            _timer.Start();
            Closed += (s, e) => _timer.Stop();
        }

        private TextBlock Eyebrow(string text, double top = 0) =>
            new TextBlock { Text = text, Style = (Style)Application.Current.FindResource("Eyebrow"), Margin = new Thickness(0, top, 0, 8) };

        private RadioButton ModeButton(string text, CustomMode m, string tip)
        {
            var rb = new RadioButton { Style = (Style)Application.Current.FindResource("Segment"), Content = text, GroupName = "cm", IsChecked = _mode == m, ToolTip = tip };
            rb.Checked += (s, e) => _mode = m;
            return rb;
        }

        private void UpdateSecText() => _secText.Text = $"{_secs.Value:0.0} sn";

        private Color PreviewColor()
        {
            var c = LightEngine.CustomColor(new CustomEffect { Colors = _colors, Mode = _mode, Seconds = _secs.Value }, _t, new Rgb(0, 0, 0));
            return Color.FromRgb(c.R, c.G, c.B);
        }

        private void RebuildChips()
        {
            _chips.Children.Clear();
            for (int i = 0; i < _colors.Count; i++)
            {
                int idx = i;
                var c = _colors[i];
                var b = new Button { Width = 30, Height = 30, Margin = new Thickness(0, 0, 8, 0), Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "Rengi değiştirmek için tıkla; listeden başka renk seçebilir ya da bu rengi kaldırabilirsin." };
                b.Template = new ControlTemplate(typeof(Button))
                {
                    VisualTree = Ellipse(Color.FromRgb(c.R, c.G, c.B)),
                };
                b.Click += (s, e) => ChipMenu(b, idx);
                _chips.Children.Add(b);
            }
            _add.IsEnabled = _colors.Count < 6;
        }

        private static FrameworkElementFactory Ellipse(Color c)
        {
            var f = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
            f.SetValue(System.Windows.Shapes.Shape.FillProperty, new SolidColorBrush(c));
            f.SetValue(System.Windows.Shapes.Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(0x4A, 0x52, 0x5A)));
            f.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.5);
            return f;
        }

        private void ChipMenu(Button anchor, int idx)
        {
            var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var (name, color) in KeyboardView.Palette)
            {
                var col = color;
                var dot = new System.Windows.Shapes.Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(col), Margin = new Thickness(0, 0, 8, 0) };
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(dot); head.Children.Add(new TextBlock { Text = name });
                var mi = new MenuItem { Header = head };
                mi.Click += (s, e) => { _colors[idx] = new Rgb(col.R, col.G, col.B); RebuildChips(); };
                menu.Items.Add(mi);
            }
            if (_colors.Count > 2)
            {
                menu.Items.Add(new Separator());
                var rm = new MenuItem { Header = "Bu rengi kaldır" };
                rm.Click += (s, e) => { _colors.RemoveAt(idx); RebuildChips(); };
                menu.Items.Add(rm);
            }
            menu.IsOpen = true;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string name = _name.Text.Trim();
            if (name.Length == 0) { _error.Text = "Efekte bir isim ver."; return; }
            if (_all.Any(c => c != _existing && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) { _error.Text = "Bu isimde bir efekt zaten var."; return; }
            if (_colors.Count < 2) { _error.Text = "En az 2 renk seç."; return; }
            Result = new CustomEffect { Name = name, Colors = new List<Rgb>(_colors), Mode = _mode, Seconds = Math.Round(_secs.Value, 1) };
            DialogResult = true;
        }
    }
}
