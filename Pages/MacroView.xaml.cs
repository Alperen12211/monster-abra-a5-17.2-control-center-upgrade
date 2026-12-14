using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MonsterFan.Core;

namespace MonsterFan.Pages
{
    /// <summary>Makrolar: Ctrl/Alt/Shift + tuş kısayolu seç, bir eylem ata. Liste AppSettings'e kaydedilir.</summary>
    public partial class MacroView : UserControl
    {
        private AppSettings _s;
        private MacroManager _mgr;

        private bool _capturing;
        private uint _mods, _vk;
        private string _keyName;
        private MacroKind? _kind;
        private string _arg = "";
        private string _actionText;

        private static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x4D));

        public MacroView()
        {
            InitializeComponent();
        }

        public void Attach(AppSettings s, MacroManager mgr)
        {
            _s = s;
            _mgr = mgr;
            BuildList();
        }

        private void Info(string text, bool bad = false)
        {
            Message.Text = text;
            Message.Foreground = bad ? Bad : (Brush)FindResource("Muted");
        }

        // ---------- Kısayol yakalama ----------

        private void Key_Click(object sender, RoutedEventArgs e)
        {
            _capturing = true;
            KeyButton.Content = "Tuşlara bas…";
            Info("İstediğin tuş birleşimine bas. Esc iptal eder.");
            KeyButton.Focus();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturing) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (key == Key.Escape)
            {
                _capturing = false;
                KeyButton.Content = _vk != 0 ? Shortcut() : "Kısayol seç…";
                Info("Kısayol seçimi iptal edildi.");
                return;
            }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
                return;   // yalnız değiştirici tuş: asıl tuşu bekle

            var m = Keyboard.Modifiers;
            if ((m & ModifierKeys.Windows) != 0) { Info("Windows tuşlu kısayollar desteklenmiyor.", true); return; }
            uint mods = ((m & ModifierKeys.Alt) != 0 ? 1u : 0) | ((m & ModifierKeys.Control) != 0 ? 2u : 0) | ((m & ModifierKeys.Shift) != 0 ? 4u : 0);
            if (mods == 0) { Info("Kısayolda Ctrl, Alt ya da Shift'ten en az biri olmalı. Tekrar dene.", true); return; }
            if ((mods & 1) != 0 && key is Key.Tab or Key.F4) { Info("Alt+Tab ve Alt+F4 Windows'a ayrılmış, başka bir tuş seç.", true); return; }

            _mods = mods;
            _vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            _keyName = KeyName(key);
            _capturing = false;
            KeyButton.Content = Shortcut();
            Info("Şimdi bir eylem seç.");
        }

        private static string KeyName(Key k)
        {
            string s = k.ToString();
            if (s.Length == 2 && s[0] == 'D' && char.IsDigit(s[1])) return s.Substring(1);
            if (s.StartsWith("NumPad")) return "Num" + s.Substring(6);
            return s;
        }

        private string Shortcut() =>
            new MacroItem { Mods = _mods, Key = _keyName }.ShortcutText;

        // ---------- Eylem seçimi ----------

        private void Action_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = ActionButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string header, MacroKind kind, string arg, string text)
            {
                var mi = new MenuItem { Header = header };
                mi.Click += (s, a) => { _kind = kind; _arg = arg; _actionText = text; ActionButton.Content = text; Info("Hazırsan Ekle'ye bas."); };
                menu.Items.Add(mi);
            }
            var open = new MenuItem { Header = "Program ya da dosya aç…" };
            open.Click += (s, a) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Açılacak program ya da dosyayı seç", Filter = "Tüm dosyalar (*.*)|*.*" };
                if (dlg.ShowDialog() != true) return;
                _kind = MacroKind.Open; _arg = dlg.FileName; _actionText = "Aç: " + System.IO.Path.GetFileName(dlg.FileName);
                ActionButton.Content = _actionText;
                Info("Hazırsan Ekle'ye bas.");
            };
            menu.Items.Add(open);
            menu.Items.Add(new Separator { Background = (Brush)FindResource("Line"), Margin = new Thickness(4) });
            foreach (var f in new[] { FanMode.Silent, FanMode.Auto, FanMode.Custom, FanMode.Max })
                Add("Fan modu: " + AutomationView.FanName(f), MacroKind.Fan, f.ToString(), "Fan modu: " + AutomationView.FanName(f));
            menu.Items.Add(new Separator { Background = (Brush)FindResource("Line"), Margin = new Thickness(4) });
            foreach (var p in new[] { PowerMode.Quiet, PowerMode.PowerSaving, PowerMode.Entertainment, PowerMode.Performance })
                Add("Güç modu: " + PowerView.ModeName(p), MacroKind.Power, p.ToString(), "Güç modu: " + PowerView.ModeName(p));
            menu.Items.Add(new Separator { Background = (Brush)FindResource("Line"), Margin = new Thickness(4) });
            Add("Oyun modunu aç/kapa", MacroKind.Game, "", "Oyun modunu aç/kapa");
            Add("Klavye ışığını aç/kapa", MacroKind.KeyboardLight, "", "Klavye ışığını aç/kapa");
            menu.IsOpen = true;
        }

        // ---------- Ekle ----------

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            if (_vk == 0) { Info("Önce bir kısayol seç.", true); return; }
            if (_kind == null) { Info("Önce bir eylem seç.", true); return; }
            string err = _mgr.Check(_mods, _vk);
            if (err != null) { Info(err, true); return; }

            _s.Macros.Add(new MacroItem { Mods = _mods, Vk = _vk, Key = _keyName, Kind = _kind.Value, Arg = _arg });
            _s.Save();
            _mgr.RegisterAll();
            BuildList();
            string done = $"{Shortcut()} → {_actionText} eklendi.";
            _vk = 0; _mods = 0; _kind = null; _arg = "";
            KeyButton.Content = "Kısayol seç…";
            ActionButton.Content = "Eylem seç ▾";
            Info(done);
        }

        // ---------- Liste ----------

        private void BuildList()
        {
            MacroList.Children.Clear();
            if (_s.Macros.Count == 0)
            {
                MacroList.Children.Add(new TextBlock
                {
                    Text = "Henüz makro yok. Yukarıdan bir kısayol ve eylem seçip ekle.", Foreground = (Brush)FindResource("Muted"), FontSize = 12.5,
                });
                return;
            }
            foreach (var m in _s.Macros.ToList()) MacroList.Children.Add(Row(m));
        }

        private UIElement Row(MacroItem m)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var sw = new CheckBox
            {
                Style = (Style)FindResource("Switch"), IsChecked = m.Enabled, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Bu makroyu geçici olarak kapatıp açar; listeden silmez.",
            };
            sw.Click += (s, e) => { m.Enabled = sw.IsChecked == true; _s.Save(); _mgr.RegisterAll(); BuildList(); };
            g.Children.Add(sw);

            var key = new TextBlock
            {
                Text = m.ShortcutText, FontFamily = new FontFamily("Bahnschrift"), FontSize = 15, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "Bu kısayola basınca eylem çalışır.",
            };
            Grid.SetColumn(key, 1);
            g.Children.Add(key);

            var act = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            act.Children.Add(new TextBlock { Text = m.ActionText, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = m.Kind == MacroKind.Open ? m.Arg : m.ActionText });
            if (m.Failure != null)
                act.Children.Add(new TextBlock { Text = m.Failure, FontSize = 11, Foreground = Bad, TextWrapping = TextWrapping.Wrap,
                    ToolTip = "Windows bu kısayolu kaydetmedi, makro çalışmaz. Başka bir kısayol seçip yeniden ekle." });
            Grid.SetColumn(act, 2);
            g.Children.Add(act);

            var del = new Button
            {
                Style = (Style)FindResource("GhostButton"), Content = "Sil", Padding = new Thickness(12, 4, 12, 4), FontSize = 12,
                ToolTip = "Bu makroyu listeden siler ve kısayolu serbest bırakır.",
            };
            del.Click += (s, e) => { _s.Macros.Remove(m); _s.Save(); _mgr.RegisterAll(); BuildList(); };
            Grid.SetColumn(del, 3);
            g.Children.Add(del);

            return new Border
            {
                Background = (Brush)FindResource("PanelHi"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 8, 9), Margin = new Thickness(0, 0, 6, 8), Child = g,
            };
        }
    }
}
