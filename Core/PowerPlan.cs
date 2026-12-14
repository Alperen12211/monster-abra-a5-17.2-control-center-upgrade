using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MonsterFan.Core
{
    /// <summary>İşlemci Turbo Boost politikası (PERFBOOSTMODE) için sadeleştirilmiş üç seçenek.</summary>
    public enum TurboMode { Off = 0, Enabled = 1, Aggressive = 2 }

    public sealed class WinPlan
    {
        public Guid Id;
        public string Name = "";
    }

    /// <summary>
    /// Windows güç planları ve işlemci Turbo politikası (powrprof.dll). Clevo'dan bağımsızdır; EC'ye dokunmaz.
    /// Turbo: aktif şemanın SUB_PROCESSOR / PERFBOOSTMODE ayarı, priz (AC) ve pil (DC) için ayrı; yazınca şema yeniden etkinleştirilir.
    /// </summary>
    public static class PowerPlan
    {
        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint flags, uint index, IntPtr buffer, ref uint size);
        [DllImport("powrprof.dll")] private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, IntPtr buffer, ref uint size);
        [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr mem);

        private const uint AccessScheme = 16;
        private static Guid SubProcessor = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        private static Guid PerfBoostMode = new Guid("be337238-0d82-4146-a960-4f3749d470c7");

        public static Guid? Active()
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr p) != 0 || p == IntPtr.Zero) return null;
            try { return Marshal.PtrToStructure<Guid>(p); }
            finally { LocalFree(p); }
        }

        /// <summary>Kullanılabilir tüm güç planları (Windows'un kendi adlarıyla).</summary>
        public static List<WinPlan> List()
        {
            var plans = new List<WinPlan>();
            IntPtr buf = Marshal.AllocHGlobal(16);
            try
            {
                for (uint i = 0; i < 64; i++)
                {
                    uint size = 16;
                    if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, AccessScheme, i, buf, ref size) != 0) break;
                    var id = Marshal.PtrToStructure<Guid>(buf);
                    plans.Add(new WinPlan { Id = id, Name = FriendlyName(id) });
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return plans;
        }

        private static string FriendlyName(Guid id)
        {
            uint size = 0;
            PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
            if (size == 0 || size > 4096) return id.ToString();
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0) return id.ToString();
                return Marshal.PtrToStringUni(buf) ?? id.ToString();
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public static bool SetActive(Guid id) => PowerSetActiveScheme(IntPtr.Zero, ref id) == 0;

        /// <summary>Etkin şemanın Turbo politikası. Okunamazsa null (ayar bu sistemde yok ya da erişilemiyor).</summary>
        public static TurboMode? ReadTurbo(bool ac)
        {
            var scheme = Active();
            if (scheme == null) return null;
            var s = scheme.Value;
            uint v;
            uint r = ac ? PowerReadACValueIndex(IntPtr.Zero, ref s, ref SubProcessor, ref PerfBoostMode, out v)
                        : PowerReadDCValueIndex(IntPtr.Zero, ref s, ref SubProcessor, ref PerfBoostMode, out v);
            if (r != 0) return null;
            // 0 Kapalı; 1 Etkin, 3 Verimli etkin; 2, 4, 5, 6 çeşitli agresif türleri
            return v == 0 ? TurboMode.Off : (v == 1 || v == 3) ? TurboMode.Enabled : TurboMode.Aggressive;
        }

        /// <summary>
        /// Turbo politikasını yazar ve şemayı yeniden etkinleştirir. Ayar "gizli" olsa da yazılabilir.
        /// Dönüş: 0 başarılı; 5 yetki yok (ERROR_ACCESS_DENIED); diğer Windows hata kodları.
        /// </summary>
        public static uint WriteTurbo(bool ac, TurboMode mode)
        {
            var scheme = Active();
            if (scheme == null) return 1;
            var s = scheme.Value;
            uint r = ac ? PowerWriteACValueIndex(IntPtr.Zero, ref s, ref SubProcessor, ref PerfBoostMode, (uint)mode)
                        : PowerWriteDCValueIndex(IntPtr.Zero, ref s, ref SubProcessor, ref PerfBoostMode, (uint)mode);
            if (r != 0) return r;
            return PowerSetActiveScheme(IntPtr.Zero, ref s);
        }
    }
}
