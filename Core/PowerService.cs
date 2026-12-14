using System;

namespace MonsterFan.Core
{
    public enum PowerMode : byte
    {
        Quiet = 0,
        PowerSaving = 1,
        Performance = 2,
        Entertainment = 3,
    }

    /// <summary>
    /// Güç profili. Clevo'da bunu FnKey.exe yapıyor; bu cihazda (BIOS özellik listesine göre)
    /// zincir şu: AppSettings(1,1)=mod, AppSettings(1,16)=mod, DCHU 121 alt 25 = mod.
    /// FnKey açılışta/uyanışta (1,1)'i okuyup EC'ye yeniden yazdığı için kalıcı kaynak orası.
    /// </summary>
    public sealed class PowerService
    {
        public PowerMode Read()
        {
            var m = Dchu.ReadApp(1, 1, 1)[0];
            return m <= 3 ? (PowerMode)m : PowerMode.Entertainment;
        }

        public void Set(PowerMode mode)
        {
            uint value = (byte)mode;
            if (mode == PowerMode.Performance)
            {
                // FnKey Performans'ta bu iki bayrağa göre ek bit koyuyor; bu cihazda ikisi de 0.
                // Farklıysa koşulun tamamını bilmediğimiz için yazmıyoruz.
                if (Dchu.ReadApp(1, 32, 1)[0] != 0 || Dchu.ReadApp(4, 8, 1)[0] != 0)
                    throw new InvalidOperationException("Bu BIOS ayarında Performans modu Control Center üzerinden açılmalı.");
            }
            Dchu.WriteApp(1, 1, new[] { (byte)mode });
            Dchu.WriteApp(1, 16, new[] { (byte)mode });
            Dchu.Set(121, 25, value);
        }
    }
}
