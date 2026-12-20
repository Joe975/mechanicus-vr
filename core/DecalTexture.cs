using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace MechanicusVr.Core
{
    internal enum DecalTextureMode { Stock, Audit, Reuse, Invalid }
    internal enum DepthDecision
    {
        OtherPath, InvalidOwner, OtherBuffers, Missing, Unsupported, SizeMismatch,
        NoScriptFlag, WrongFormat, Incompatible, UnknownDraw, LazyDraw, KeepIdle, KeepCreated
    }

    // No Unity references or camera/texture lifetime extension in the policy.
    internal struct DecalDepth
    {
        public bool SingleTarget, Owned, OtherBuffers, Present, Supported, ScriptFlag, RgFloat, Compatible;
        public int Width, Height, CameraWidth, CameraHeight, Groups, DepthBits, Samples;
        public bool ShaderReplacement, Created;

        public DepthDecision Inspect()
        {
            if (!SingleTarget) return DepthDecision.OtherPath;
            if (!Owned) return DepthDecision.InvalidOwner;
            if (OtherBuffers) return DepthDecision.OtherBuffers;
            if (!Present) return DepthDecision.Missing;
            if (!Supported) return DepthDecision.Unsupported;
            if (Width <= 0 || Height <= 0 || Width != CameraWidth || Height != CameraHeight)
                return DepthDecision.SizeMismatch;
            if (!ScriptFlag) return DepthDecision.NoScriptFlag;
            if (!RgFloat || DepthBits != 24 || Samples != 1) return DepthDecision.WrongFormat;
            if (!Compatible) return DepthDecision.Incompatible;
            if (Groups < 0 || (Groups != 0 && !ShaderReplacement)) return DepthDecision.UnknownDraw;
            if (Created) return DepthDecision.KeepCreated;
            // The global assignment still needs a live object while idle. On
            // wake or after device loss let the game prepare its draw target.
            return Groups == 0 ? DepthDecision.KeepIdle : DepthDecision.LazyDraw;
        }
    }

    internal sealed class DecalTextureWindow
    {
        public static DecalTextureMode Parse(string value)
        {
            if (string.Equals(value, "Stock", StringComparison.OrdinalIgnoreCase)) return DecalTextureMode.Stock;
            if (string.Equals(value, "Audit", StringComparison.OrdinalIgnoreCase)) return DecalTextureMode.Audit;
            if (string.Equals(value, "Reuse", StringComparison.OrdinalIgnoreCase)) return DecalTextureMode.Reuse;
            return DecalTextureMode.Invalid;
        }

        // SHA-256 over the exact managed method body returned by GetILAsByteArray.
        public static bool Verified(int build, byte[] il)
        {
            if (build != GameBuild.Steam14431362 || il == null || il.Length != 134) return false;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(il)).Replace("-", "") ==
                    "A8700D8905BFB49706D013EA4AADC6F6B84C022187E4AABB15DEB4A3BC4D6301";
        }

        readonly int[] counts = new int[Enum.GetValues(typeof(DepthDecision)).Length];
        // Observe the incoming depth ID by camera, never hold a Unity object.
        // A changed ID alone does not establish whether the pool released it.
        readonly Dictionary<int, int> previous = new Dictionary<int, int>();
        public int Calls, Skipped, Eyes, Ui, Idle, Uncreated, Changed, Observations;

        public void Observe(int camera, int texture, DecalDepth sample)
        {
            if (previous.TryGetValue(camera, out int last))
            {
                Observations++;
                if (last != texture) Changed++;
            }
            previous[camera] = texture;
            if (sample.Groups == 0) Idle++;
            if (!sample.Created) Uncreated++;
        }

        public int Count(DepthDecision decision) => counts[(int)decision];

        public bool RunOriginal(DecalTextureMode mode, DepthDecision decision)
        {
            Calls++;
            counts[(int)decision]++;
            if (mode != DecalTextureMode.Reuse ||
                (decision != DepthDecision.KeepIdle && decision != DepthDecision.KeepCreated)) return true;
            Skipped++;
            return false;
        }

        public void Reset()
        {
            Array.Clear(counts, 0, counts.Length);
            previous.Clear();
            Calls = Skipped = Eyes = Ui = Idle = Uncreated = Changed = Observations = 0;
        }
    }
}
