using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace MonsterFan.Core
{
    public enum MacroKind { Open, Fan, Power, Game, KeyboardLight }

    /// <summary>Bir kısayol ve ona bağlı eylem. Tuş yazdırma/enjekte etme yok; yalnızca bu programın kendi işleri ve dosya açma.</summary>
    public sealed class MacroItem
    {
        public uint Mods { get; set; }          // 1 Alt, 2 Ctrl, 4 Shift (RegisterHotKey değerleri)
        public uint Vk { get; set; }
        public MacroKind Kind { get; set; }
        public string Arg { get; set; } = "";   // Open: yol, Fan: FanMode adı, Power: PowerMode adı
        public bool Enabled { get; set; } = true;
        public string Key { get; set; } = "";   // tuşun görünen adı ("G", "F5")

        [System.Text.Json.Serialization.JsonIgnore] public string Failure;   // kayıt başarısızsa nedeni (kaydedilmez)

        public string ShortcutText =>
            string.Join("+", new[] { (Mods & 2) != 0 ? "Ctrl" : null, (Mods & 1) != 0 ? "Alt" : null, (Mods & 4) != 0 ? "Shift" : null, Key }.Where(x => x != null));

        public string ActionText => Kind switch
        {
            MacroKind.Open => "Aç: " + System.IO.Path.GetFileName(Arg.TrimEnd('\\', '/')),
            MacroKind.Fan => "Fan modu: " + (Enum.TryParse(Arg, out FanMode f) ? Pages.AutomationView.FanName(f) : Arg),
            MacroKind.Power => "Güç modu: " + (Enum.TryParse(Arg, out PowerMode p) ? Pages.PowerView.ModeName(p) : Arg),
            MacroKind.Game => "Oyun modunu aç/kapa",
            _ => "Klavye ışığını aç/kapa",
        };
    }

    /// <summary>Makro kısayollarını RegisterHotKey ile kaydeder; çakışanı reddeder ve nedenini söyler.</summary>
    public sealed class MacroManager
    {
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public const int BaseId = 0x5200, MaxMacros = 64, ProbeId = 0x52FF;
        private const uint NoRepeat = 0x4000;

        private readonly IntPtr _hwnd;
        private readonly List<MacroItem> _items;
        private readonly (uint mods, uint vk, string owner)[] _reserved;
        private int _registered;

        /// <param name="reserved">Programın kendi kısayolları (örn. Ctrl+Shift+F/O/G).</param>
        public MacroManager(IntPtr hwnd, List<MacroItem> items, (uint mods, uint vk, string owner)[] reserved)
        {
            _hwnd = hwnd; _items = items; _reserved = reserved;
        }

        public bool Owns(int id) => id >= BaseId && id < BaseId + _registered;
        public MacroItem ById(int id) => id - BaseId < _items.Count ? _items[id - BaseId] : null;

        /// <summary>Yeni bir kısayol eklenebilir mi? Uygun değilse nedenini döndürür, uygunsa null.</summary>
        public string Check(uint mods, uint vk)
        {
            if (mods == 0) return "Kısayolda en az bir değiştirici tuş (Ctrl, Alt ya da Shift) olmalı.";
            if (_items.Count >= MaxMacros) return $"En fazla {MaxMacros} makro eklenebilir.";
            foreach (var r in _reserved)
                if (r.mods == mods && r.vk == vk) return $"Bu kısayol programda zaten kullanılıyor ({r.owner}).";
            var dup = _items.FirstOrDefault(m => m.Mods == mods && m.Vk == vk);
            if (dup != null) return "Bu kısayol başka bir makroya atanmış.";

            // Windows'a kısa süre kaydettirip başka bir program kullanıyor mu diye dene.
            if (!RegisterHotKey(_hwnd, ProbeId, mods | NoRepeat, vk))
                return Marshal.GetLastWin32Error() == 1409
                    ? "Bu kısayol başka bir program ya da Windows tarafından kullanılıyor."
                    : "Windows bu kısayolu kabul etmedi.";
            UnregisterHotKey(_hwnd, ProbeId);
            return null;
        }

        /// <summary>Tüm etkin makroları yeniden kaydeder. Kaydedilemeyenin Failure alanı doldurulur.</summary>
        public void RegisterAll()
        {
            UnregisterAll();
            for (int i = 0; i < _items.Count && i < MaxMacros; i++)
            {
                var m = _items[i];
                m.Failure = null;
                if (!m.Enabled) continue;
                if (!RegisterHotKey(_hwnd, BaseId + i, m.Mods | NoRepeat, m.Vk))
                    m.Failure = Marshal.GetLastWin32Error() == 1409 ? "Kısayol başka bir program tarafından kullanılıyor." : "Kısayol kaydedilemedi.";
            }
            _registered = Math.Min(_items.Count, MaxMacros);
        }

        public void UnregisterAll()
        {
            for (int i = 0; i < _registered; i++) UnregisterHotKey(_hwnd, BaseId + i);
            _registered = 0;
        }
    }
}
