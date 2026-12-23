using System;
using System.IO;
using System.Runtime.InteropServices;
using MechanicusVr.Core;

namespace MechanicusVr
{
    // The game plays sound through FMOD Studio and leaves Unity's own audio off,
    // so send the key click to the Windows default device, as the game does.
    internal sealed class KeySound : IDisposable
    {
        const uint Async = 1, NoDefault = 2, Memory = 4;
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

        byte[] original;
        GCHandle pinned;
        float level = -1;
        bool failed;

        public bool Play(float volume)
        {
            if (failed || !(volume > 0)) return false;
            try
            {
                if (original == null)
                    using (var stream = typeof(KeySound).Assembly.GetManifestResourceStream("KeyClick.wav"))
                    {
                        var bytes = new byte[stream.Length];
                        if (stream.Read(bytes,0,bytes.Length) != bytes.Length) throw new EndOfStreamException();
                        original = bytes;
                    }
                if (level != volume)
                {
                    Release();
                    pinned = GCHandle.Alloc(WavGain.Scale(original,volume),GCHandleType.Pinned);
                    level = volume;
                }
                return PlaySound(pinned.AddrOfPinnedObject(),IntPtr.Zero,Async|NoDefault|Memory);
            }
            catch (Exception) { failed = true; return false; }
        }

        // Stop first: Windows reads the pinned samples while they play.
        void Release()
        {
            if (!pinned.IsAllocated) return;
            PlaySound(IntPtr.Zero,IntPtr.Zero,0);
            pinned.Free();
        }

        public void Dispose()
        {
            Release();
            level = -1;
        }
    }
}
