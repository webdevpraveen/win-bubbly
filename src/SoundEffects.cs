using System;
using System.IO;
using System.Media;

namespace Bubbly
{
    internal static class SoundEffects
    {
        private static readonly object _lock = new object();
        private static byte[] _chimeWavBytes;
        private static DateTime _lastPlayedUtc = DateTime.MinValue;

        public static void PlaySoftChime()
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                lock (_lock)
                {
                    if ((now - _lastPlayedUtc).TotalMilliseconds < 900)
                        return;
                    _lastPlayedUtc = now;
                    if (_chimeWavBytes == null)
                        _chimeWavBytes = BuildSoftChimeWav();
                }

                // SoundPlayer streams asynchronously on a background thread when calling Play().
                var ms = new MemoryStream(_chimeWavBytes, writable: false);
                var player = new SoundPlayer(ms);
                player.Play();
            }
            catch
            {
            }
        }

        private static byte[] BuildSoftChimeWav()
        {
            const int sampleRate = 22050;
            const double durationSec = 0.24;
            int sampleCount = (int)(sampleRate * durationSec);
            int dataBytes = sampleCount * 2;

            using (var ms = new MemoryStream(44 + dataBytes))
            using (var bw = new BinaryWriter(ms))
            {
                // Standard 16-bit mono PCM WAV header
                bw.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                bw.Write(36 + dataBytes);
                bw.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
                bw.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                bw.Write(dataBytes);

                // Two-note gentle marimba-like ping (C6 -> E6) with smooth attack & decay
                for (int i = 0; i < sampleCount; i++)
                {
                    double t = (double)i / sampleRate;
                    double sample = 0.0;

                    if (t < 0.14)
                    {
                        double env1 = Math.Min(1.0, t / 0.012) * Math.Exp(-t * 22.0);
                        sample += Math.Sin(2.0 * Math.PI * 1046.5 * t) * env1 * 0.45;
                    }
                    if (t >= 0.075)
                    {
                        double t2 = t - 0.075;
                        double env2 = Math.Min(1.0, t2 / 0.012) * Math.Exp(-t2 * 18.0);
                        sample += Math.Sin(2.0 * Math.PI * 1318.5 * t2) * env2 * 0.55;
                    }

                    short pcm = (short)Math.Max(-32767, Math.Min(32767, sample * 9000.0));
                    bw.Write(pcm);
                }

                return ms.ToArray();
            }
        }
    }
}
