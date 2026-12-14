using System;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace MonsterFan.Core
{
    /// <summary>
    /// RivaTuner Statistics Server (RTSS) üzerinden oyun içi gösterge. Normal pencereler özel (exclusive)
    /// tam ekran oyunların üstünde görünemez; RTSS ise oyunun içine çizer. Biz koda dokunmayız, yalnız RTSS'in
    /// herkese açık paylaşımlı bellek arayüzüne ("RTSSSharedMemoryV2") metin yazarız. RTSS kurulu ve açık değilse hiçbir şey yapmaz.
    /// Düzen RTSSSharedMemory.h'deki sürüm 2 yapısına göre; imza ve sürüm doğrulanmadan yazılmaz.
    /// </summary>
    public sealed class RtssOsd : IDisposable
    {
        private const string MapName = "RTSSSharedMemoryV2";
        private const uint Signature = 0x52545353;   // 'RTSS'
        private const string Owner = "MonsterControl";

        // Başlık alanlarının bayt konumları (DWORD dizisi)
        private const int OffVersion = 4, OffOsdEntrySize = 20, OffOsdArrOffset = 24, OffOsdArrSize = 28, OffOsdFrame = 32;
        // OSD girdisi içinde: szOSD[256], szOSDOwner[256], (v2.7+) szOSDEx[4096]
        private const int OsdLen = 256, OwnerOffset = 256, OwnerLen = 256, OsdExOffset = 512, OsdExLen = 4096;

        public static bool Available
        {
            get
            {
                try { using var m = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read); return true; }
                catch { return false; }
            }
        }

        /// <summary>Metni RTSS göstergesine yazar. Başarılıysa true.</summary>
        public bool Update(string text)
        {
            try
            {
                using var map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.ReadWrite);
                using var v = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.ReadWrite);
                if (v.ReadUInt32(0) != Signature) return false;
                uint version = v.ReadUInt32(OffVersion);
                if (version < 0x00020000) return false;
                int entrySize = (int)v.ReadUInt32(OffOsdEntrySize);
                int arrOffset = (int)v.ReadUInt32(OffOsdArrOffset);
                int arrSize = (int)v.ReadUInt32(OffOsdArrSize);
                if (entrySize < OwnerOffset + OwnerLen || arrSize <= 1) return false;
                bool ex = version >= 0x00020007 && entrySize >= OsdExOffset + OsdExLen;

                // 1. geçiş: zaten bize ait girdi; 2. geçiş: boş girdi. Girdi 0 RTSS'e ayrılmış.
                for (int pass = 0; pass < 2; pass++)
                    for (int i = 1; i < arrSize; i++)
                    {
                        long e = arrOffset + (long)i * entrySize;
                        string owner = ReadAnsi(v, e + OwnerOffset, OwnerLen);
                        if (pass == 0 ? owner != Owner : owner.Length != 0) continue;
                        if (pass == 1) WriteAnsi(v, e + OwnerOffset, OwnerLen, Owner);
                        if (ex) WriteAnsi(v, e + OsdExOffset, OsdExLen, text);
                        else WriteAnsi(v, e, OsdLen, text);
                        v.Write(OffOsdFrame, v.ReadUInt32(OffOsdFrame) + 1);
                        return true;
                    }
            }
            catch { }
            return false;
        }

        /// <summary>Bize ait girdiyi boşaltır (gösterge kapanınca ya da program çıkarken).</summary>
        public void Clear()
        {
            try
            {
                using var map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.ReadWrite);
                using var v = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.ReadWrite);
                if (v.ReadUInt32(0) != Signature) return;
                int entrySize = (int)v.ReadUInt32(OffOsdEntrySize);
                int arrOffset = (int)v.ReadUInt32(OffOsdArrOffset);
                int arrSize = (int)v.ReadUInt32(OffOsdArrSize);
                if (entrySize < OwnerOffset + OwnerLen) return;
                for (int i = 1; i < arrSize; i++)
                {
                    long e = arrOffset + (long)i * entrySize;
                    if (ReadAnsi(v, e + OwnerOffset, OwnerLen) != Owner) continue;
                    var zero = new byte[entrySize];
                    v.WriteArray(e, zero, 0, zero.Length);
                    v.Write(OffOsdFrame, v.ReadUInt32(OffOsdFrame) + 1);
                }
            }
            catch { }
        }

        public void Dispose() => Clear();

        private static string ReadAnsi(MemoryMappedViewAccessor v, long pos, int len)
        {
            var b = new byte[len];
            v.ReadArray(pos, b, 0, len);
            int n = Array.IndexOf(b, (byte)0);
            return Encoding.ASCII.GetString(b, 0, n < 0 ? len : n);
        }

        private static void WriteAnsi(MemoryMappedViewAccessor v, long pos, int len, string s)
        {
            // RTSS ANSI bekler; Türkçe karakterleri sadeleştir.
            var b = new byte[len];
            var src = Encoding.ASCII.GetBytes(Simplify(s));
            Array.Copy(src, b, Math.Min(src.Length, len - 1));
            v.WriteArray(pos, b, 0, len);
        }

        private static string Simplify(string s) => s
            .Replace('ı', 'i').Replace('İ', 'I').Replace('ş', 's').Replace('Ş', 'S').Replace('ğ', 'g').Replace('Ğ', 'G')
            .Replace('ü', 'u').Replace('Ü', 'U').Replace('ö', 'o').Replace('Ö', 'O').Replace('ç', 'c').Replace('Ç', 'C')
            .Replace("°", "C");
    }
}
