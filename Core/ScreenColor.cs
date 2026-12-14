using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace MonsterFan.Core
{
    /// <summary>
    /// Birincil ekranın baskın rengi: ekran ~20 fps küçük bir kopyaya (64x36) indirilir, siyah/gri pikseller az,
    /// doygun pikseller çok ağırlıkla ortalanır, sonra yumuşatılıp doygunluk biraz artırılır.
    /// Görüntü yalnızca bellekte tutulur; diske ya da ağa hiçbir şey yazılmaz. Yalnızca Start() ile açıkken çalışır.
    /// </summary>
    public sealed class ScreenColor : IDisposable
    {
        private const int W = 64, H = 36;
        private const uint SRCCOPY = 0x00CC0020;
        private const int HALFTONE = 4;

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
        }

        private Thread _thread;
        private volatile bool _run;
        private readonly object _gate = new object();
        private Rgb _current = new Rgb(0, 0, 0);

        public bool Running => _run;

        /// <summary>Yumuşatılmış ekran rengi.</summary>
        public Rgb Current { get { lock (_gate) return _current; } }

        public void Start()
        {
            if (_run) return;
            _run = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "MonsterFan.Screen", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public void Stop()
        {
            _run = false;
            var t = _thread; _thread = null;
            if (t != null && t != Thread.CurrentThread) t.Join(500);
        }

        public void Dispose() => Stop();

        private void Loop()
        {
            IntPtr screen = IntPtr.Zero, mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                screen = GetDC(IntPtr.Zero);
                mem = CreateCompatibleDC(screen);
                var bi = new BITMAPINFO { Size = Marshal.SizeOf<BITMAPINFO>(), Width = W, Height = -H, Planes = 1, BitCount = 32 };
                bmp = CreateDIBSection(screen, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
                if (bmp == IntPtr.Zero) return;
                old = SelectObject(mem, bmp);
                SetStretchBltMode(mem, HALFTONE);
                var buf = new byte[W * H * 4];
                double r = 0, g = 0, b = 0, br = 0, last = 0;
                bool first = true;
                var sw = Stopwatch.StartNew();
                while (_run)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    int sx = GetSystemMetrics(0), sy = GetSystemMetrics(1);   // birincil ekran
                    if (sx > 0 && sy > 0 && StretchBlt(mem, 0, 0, W, H, screen, 0, 0, sx, sy, SRCCOPY))
                    {
                        Marshal.Copy(bits, buf, 0, buf.Length);
                        Analyze(buf, out double ar, out double ag, out double ab, out double bright);
                        double now = sw.Elapsed.TotalSeconds, dt = now - last;
                        last = now;
                        double k = first ? 1 : 1 - Math.Exp(-dt * 6);   // üstel yumuşatma
                        first = false;
                        r += (ar - r) * k; g += (ag - g) * k; b += (ab - b) * k; br += (bright - br) * k;
                        var c = Finish(r, g, b, br);
                        lock (_gate) _current = c;
                    }
                    double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    Thread.Sleep((int)Math.Max(5, 50 - ms));   // ~20 fps
                }
            }
            catch { }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(mem, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                if (mem != IntPtr.Zero) DeleteDC(mem);
                if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
                _run = false;
            }
        }

        /// <summary>Doygunluk ve parlaklıkla ağırlıklı ortalama; bir de genel parlaklık (0..1).</summary>
        private static void Analyze(byte[] px, out double r, out double g, out double b, out double bright)
        {
            double sr = 0, sg = 0, sb = 0, sw = 0, sv = 0;
            int n = W * H;
            for (int i = 0; i < n; i++)
            {
                double B = px[i * 4], G = px[i * 4 + 1], R = px[i * 4 + 2];
                double mx = Math.Max(R, Math.Max(G, B)), mn = Math.Min(R, Math.Min(G, B));
                double v = mx / 255.0, s = mx <= 0 ? 0 : (mx - mn) / mx;
                sv += v;
                double w = 0.01 + s * s * v * v * 4;     // gri/siyah neredeyse sayılmaz
                sr += R * w; sg += G * w; sb += B * w; sw += w;
            }
            r = sr / sw; g = sg / sw; b = sb / sw; bright = sv / n;
        }

        /// <summary>Doygunluğu artırıp parlaklığı ekranın genel parlaklığına bağlar (HSV üzerinden).</summary>
        private static Rgb Finish(double r, double g, double b, double bright)
        {
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            if (mx < 1) return new Rgb(0, 0, 0);
            double d = mx - mn, h;
            if (d < 1e-6) h = 0;
            else if (mx == r) h = 60 * (((g - b) / d + 6) % 6);
            else if (mx == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            double s = Math.Min(1, (d / mx) * 1.3 + 0.05);
            double v = 0.25 + 0.75 * Math.Min(1, bright * 1.8);
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            (double rr, double gg, double bb) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x)
                : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
            return new Rgb((byte)((rr + m) * 255), (byte)((gg + m) * 255), (byte)((bb + m) * 255));
        }
    }
}
