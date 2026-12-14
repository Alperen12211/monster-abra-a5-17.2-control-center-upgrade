using System;
using NAudio.CoreAudioApi;

namespace MonsterFan.Core
{
    /// <summary>Windows varsayılan kayıt aygıtının (mikrofon) sesinin kapalı olup olmadığı. Ses kaydı yapmaz, yalnız mute bayrağını okur.</summary>
    public sealed class MicState : IDisposable
    {
        private MMDeviceEnumerator _enum;
        private MMDevice _dev;
        private DateTime _got = DateTime.MinValue;

        public bool IsMuted()
        {
            try
            {
                _enum ??= new MMDeviceEnumerator();
                if (_dev == null || DateTime.Now - _got > TimeSpan.FromSeconds(30))
                {
                    _dev?.Dispose();
                    _dev = _enum.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                    _got = DateTime.Now;
                }
                return _dev.AudioEndpointVolume.Mute;
            }
            catch { _dev = null; return false; }   // kayıt aygıtı yok
        }

        public void Dispose() { try { _dev?.Dispose(); _enum?.Dispose(); } catch { } }
    }

    public enum CustomMode { Fade, Breathe, Flash }

    /// <summary>Kullanıcının tanımladığı efekt: 2–6 renk, geçiş türü ve her renk için süre (saniye).</summary>
    public sealed class CustomEffect
    {
        public string Name { get; set; } = "";
        public System.Collections.Generic.List<Rgb> Colors { get; set; } = new System.Collections.Generic.List<Rgb>();
        public CustomMode Mode { get; set; } = CustomMode.Fade;
        public double Seconds { get; set; } = 2;
    }
}
