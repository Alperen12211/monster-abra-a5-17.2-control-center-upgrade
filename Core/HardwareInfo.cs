using System;
using System.Linq;
using System.Management;

namespace MonsterFan.Core
{
    /// <summary>
    /// Cihaz kimliği. Program herkese açık olduğu için hiçbir model bilgisi sabit yazılmaz;
    /// donanıma yazan özellikler yalnızca test edilmiş modellerde uyarısız çalışır.
    /// </summary>
    public sealed class HardwareInfo
    {
        public string Manufacturer { get; private set; } = "";
        public string Model { get; private set; } = "";
        public string Board { get; private set; } = "";
        public string Bios { get; private set; } = "";
        public string Cpu { get; private set; } = "";
        public string Gpu { get; private set; } = "";
        public string Serial { get; private set; } = "";

        /// <summary>Bu modellerde tüm komutlar Clevo yazılımından doğrulandı ve sahada denendi.</summary>
        private static readonly string[] Tested = { "ABRA A5 V17.2" };

        public bool IsTested => Tested.Any(t => Model.Equals(t, StringComparison.OrdinalIgnoreCase));

        public static HardwareInfo Read()
        {
            var h = new HardwareInfo();
            h.Manufacturer = First("Win32_ComputerSystem", "Manufacturer");
            h.Model = First("Win32_ComputerSystem", "Model");
            h.Board = First("Win32_BaseBoard", "Product");
            h.Bios = First("Win32_BIOS", "SMBIOSBIOSVersion");
            h.Serial = First("Win32_BIOS", "SerialNumber");
            h.Cpu = First("Win32_Processor", "Name");
            h.Gpu = All("Win32_VideoController", "Name").FirstOrDefault(n => n.Contains("NVIDIA") || n.Contains("Radeon RX"))
                    ?? All("Win32_VideoController", "Name").FirstOrDefault() ?? "";
            return h;
        }

        /// <summary>Başlıkta gösterilecek kısa ad, ör. "ABRA A5 V17.2".</summary>
        public string ShortName => string.IsNullOrWhiteSpace(Model) ? "Bilinmeyen model" : Model.Trim();

        private static string First(string cls, string prop) => All(cls, prop).FirstOrDefault() ?? "";

        private static string[] All(string cls, string prop)
        {
            try
            {
                using var s = new ManagementObjectSearcher($"SELECT {prop} FROM {cls}");
                return s.Get().Cast<ManagementObject>()
                    .Select(o => (o[prop]?.ToString() ?? "").Trim())
                    .Where(v => v.Length > 0 && !v.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            }
            catch { return Array.Empty<string>(); }
        }
    }
}
