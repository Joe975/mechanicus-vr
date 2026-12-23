using System;

namespace MechanicusVr.Core
{
    internal static class WavGain
    {
        // 16-bit PCM with the plain 44-byte header that audio-forge writes.
        public static byte[] Scale(byte[] wav, float gain)
        {
            if (wav.Length < 46 || BitConverter.ToInt32(wav,36) != 0x61746164 || BitConverter.ToInt16(wav,34) != 16)
                throw new ArgumentException("Expected a plain 16-bit WAV");
            var result = (byte[])wav.Clone();
            for (int i=44; i+1<wav.Length; i+=2)
            {
                int sample = (int)Math.Max(short.MinValue,Math.Min(short.MaxValue,BitConverter.ToInt16(wav,i)*gain));
                result[i] = (byte)sample;
                result[i+1] = (byte)(sample>>8);
            }
            return result;
        }
    }
}
