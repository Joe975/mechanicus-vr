using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MechanicusVr.Core
{
    // Reload a settings file when its timestamp changes (ported from Dawn of War IV VR).
    // A writer that still holds the file leaves the change pending for the next poll.
    public static class LiveConfig
    {
        const int SharingViolation = 32, LockViolation = 33;

        public static bool Poll(ref DateTime previous, DateTime stamp, Action reload)
        {
            if (previous == default(DateTime)) { previous = stamp; return false; }
            if (stamp == previous) return false;
            try { reload(); }
            catch (IOException error)
            {
                // .NET 3.5 has no public Exception.HResult, and old Mono exception filters are
                // avoided, so check and rethrow by hand.
                int code = Marshal.GetHRForException(error) & 0xffff;
                if (code == SharingViolation || code == LockViolation) return false;
                throw;
            }
            previous = stamp;
            return true;
        }
    }
}
