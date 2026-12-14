using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MonsterFan.Core;

namespace MonsterFan.Controls
{
    /// <summary>Sistem tepsisi simgesi: CPU sıcaklığını rakam olarak gösterir, sağ tıkta mod menüsü.</summary>
    public sealed class Tray : IDisposable
    {
        private readonly NotifyIcon _icon = new NotifyIcon();
        private readonly ToolStripMenuItem[] _modeItems;
        private readonly ToolStripMenuItem[] _powerItems;
        private readonly ToolStripMenuItem _gameItem;
        private IntPtr _hIcon;
        private int _lastTemp = -1;
        private bool _lastShowTemp;

        public event Action ShowRequested;
        public event Action ExitRequested;
        public event Action<FanMode> ModeRequested;
        public event Action GameRequested;
        public event Action<PowerMode> PowerRequested;

        public static readonly (FanMode mode, string name)[] Modes =
        {
            (FanMode.Silent, "Sessiz"),
            (FanMode.Auto, "Otomatik"),
            (FanMode.Custom, "Özel eğri"),
            (FanMode.Max, "Maksimum"),
        };

        public static readonly PowerMode[] PowerModes =
        {
            PowerMode.Quiet,
            PowerMode.PowerSaving,
            PowerMode.Entertainment,
            PowerMode.Performance,
        };

        private static readonly Color MenuBg = Color.FromArgb(0x14, 0x18, 0x1B);
        private static readonly Color MenuText = Color.FromArgb(0xEE, 0xF2, 0xF6);
        private static readonly Color MenuMuted = Color.FromArgb(0x7C, 0x84, 0x8C);
        private static readonly Color MenuAccent = Color.FromArgb(0x3E, 0xE8, 0x3A);

        /// <summary>Pasif küçük bölüm başlığı ("Fan", "Güç").</summary>
        private static ToolStripLabel Header(string text) => new ToolStripLabel(text)
        {
            Enabled = false,
            ForeColor = MenuMuted,
            Font = new Font(SystemFonts.MenuFont.FontFamily, 8f, FontStyle.Bold),
            Padding = new Padding(0, 2, 0, 0),
        };

        public Tray()
        {
            var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, BackColor = MenuBg, ForeColor = MenuText };
            menu.Renderer = new DarkRenderer();
            menu.Items.Add("Monster Control'ü aç", null, (s, e) => ShowRequested?.Invoke()).Font = new Font(SystemFonts.MenuFont, FontStyle.Bold);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Header("FAN"));
            _modeItems = new ToolStripMenuItem[Modes.Length];
            for (int i = 0; i < Modes.Length; i++)
            {
                var m = Modes[i].mode;
                _modeItems[i] = new ToolStripMenuItem(Modes[i].name, null, (s, e) => ModeRequested?.Invoke(m));
                menu.Items.Add(_modeItems[i]);
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Header("GÜÇ"));
            _powerItems = new ToolStripMenuItem[PowerModes.Length];
            for (int i = 0; i < PowerModes.Length; i++)
            {
                var pm = PowerModes[i];
                _powerItems[i] = new ToolStripMenuItem(Pages.PowerView.ModeName(pm), null, (s, e) => PowerRequested?.Invoke(pm));
                menu.Items.Add(_powerItems[i]);
            }
            menu.Items.Add(new ToolStripSeparator());
            _gameItem = new ToolStripMenuItem("Oyun modu (Ctrl+Shift+G)", null, (s, e) => GameRequested?.Invoke());
            menu.Items.Add(_gameItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Çıkış", null, (s, e) => ExitRequested?.Invoke());

            _icon.ContextMenuStrip = menu;
            _icon.Text = "Monster Control";
            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowRequested?.Invoke(); };
            Update(-1, false);
            _icon.Visible = true;
        }

        public void SetMode(FanMode mode)
        {
            for (int i = 0; i < Modes.Length; i++) _modeItems[i].Checked = Modes[i].mode == mode;
        }

        public void SetPower(PowerMode mode)
        {
            for (int i = 0; i < PowerModes.Length; i++) _powerItems[i].Checked = PowerModes[i] == mode;
        }

        public void SetGame(bool on) => _gameItem.Checked = on;

        public void SetTooltip(string text) => _icon.Text = text.Length > 127 ? text.Substring(0, 127) : text;

        public void Update(int temp, bool showTemp)
        {
            if (temp == _lastTemp && showTemp == _lastShowTemp && _hIcon != IntPtr.Zero) return;
            _lastTemp = temp;
            _lastShowTemp = showTemp;

            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                var accent = temp >= 90 ? Color.FromArgb(255, 77, 77) : temp >= 80 ? Color.FromArgb(255, 176, 32) : Color.FromArgb(62, 232, 58);
                using var bg = new SolidBrush(Color.FromArgb(14, 17, 21));
                using var rim = new Pen(accent, 2.5f);
                g.FillEllipse(bg, 1, 1, 30, 30);
                g.DrawEllipse(rim, 2, 2, 28, 28);
                if (showTemp && temp > 0)
                {
                    using var f = new Font("Bahnschrift", temp >= 100 ? 11f : 14f, FontStyle.Bold, GraphicsUnit.Pixel);
                    using var fg = new SolidBrush(Color.White);
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(temp.ToString(), f, fg, new RectangleF(0, 1, 32, 32), sf);
                }
                else
                {
                    using var blade = new SolidBrush(accent);
                    for (int i = 0; i < 4; i++)
                    {
                        var st = g.Save();
                        g.TranslateTransform(16, 16);
                        g.RotateTransform(i * 90 + 20);
                        g.FillEllipse(blade, -3, -12, 7, 11);
                        g.Restore(st);
                    }
                    g.FillEllipse(bg, 13, 13, 6, 6);
                }
            }

            var old = _hIcon;
            _hIcon = bmp.GetHicon();
            _icon.Icon = Icon.FromHandle(_hIcon);
            if (old != IntPtr.Zero) DestroyIcon(old);
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
        }

        /// <summary>Koyu menü çizimi: işareti ve yazı rengini kendimiz belirleriz.</summary>
        private sealed class DarkRenderer : ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? e.Item.ForeColor : MenuMuted;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var r = e.ImageRectangle;
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(MenuAccent, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                e.Graphics.DrawLines(pen, new[] { new PointF(cx - 4.5f, cy), new PointF(cx - 1.5f, cy + 3.5f), new PointF(cx + 4.5f, cy - 3.5f) });
            }
        }

        /// <summary>Koyu menü renkleri: zemin #14181B, vurgu satırı koyu yeşil.</summary>
        private sealed class DarkColors : ProfessionalColorTable
        {
            private static readonly Color Hover = Color.FromArgb(0x1C, 0x4A, 0x1E);
            private static readonly Color Line = Color.FromArgb(0x2A, 0x30, 0x36);
            public override Color ToolStripDropDownBackground => MenuBg;
            public override Color MenuBorder => Line;
            public override Color MenuItemBorder => Hover;
            public override Color MenuItemSelected => Hover;
            public override Color MenuItemSelectedGradientBegin => Hover;
            public override Color MenuItemSelectedGradientEnd => Hover;
            public override Color ImageMarginGradientBegin => MenuBg;
            public override Color ImageMarginGradientMiddle => MenuBg;
            public override Color ImageMarginGradientEnd => MenuBg;
            public override Color SeparatorDark => Line;
            public override Color SeparatorLight => MenuBg;
            public override Color CheckBackground => MenuBg;
            public override Color CheckSelectedBackground => MenuBg;
            public override Color CheckPressedBackground => MenuBg;
        }

        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
    }
}
