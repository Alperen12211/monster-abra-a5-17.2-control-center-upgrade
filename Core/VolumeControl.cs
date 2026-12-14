using System;
using NAudio.CoreAudioApi;

namespace MonsterFan.Core
{
    /// <summary>
    /// Varsayılan çıkış aygıtının ana ses düzeyi ve sessiz durumu (NAudio CoreAudio). Aygıt değiştirme yok:
    /// bunun için belgelenmemiş IPolicyConfig arayüzü gerekir, güvenilir olmadığı için eklenmedi.
    /// Her çağrıda varsayılan aygıt yeniden sorulur; Windows'ta aygıt değişirse takip edilir.
    /// </summary>
    public sealed class VolumeControl : IDisposable
    {
        private readonly MMDeviceEnumerator _enum = new MMDeviceEnumerator();

        public sealed class State
        {
            public string Device;
            public double Level;   // 0..1
            public bool Muted;
        }

        public State Read()
        {
            try
            {
                using var d = _enum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var v = d.AudioEndpointVolume;
                return new State { Device = d.FriendlyName, Level = v.MasterVolumeLevelScalar, Muted = v.Mute };
            }
            catch { return null; }
        }

        public bool SetLevel(double level)
        {
            try
            {
                using var d = _enum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                d.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(level, 0, 1);
                return true;
            }
            catch { return false; }
        }

        public bool SetMute(bool mute)
        {
            try
            {
                using var d = _enum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                d.AudioEndpointVolume.Mute = mute;
                return true;
            }
            catch { return false; }
        }

        public void Dispose() => _enum.Dispose();
    }
}
