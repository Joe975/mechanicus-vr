using System;

namespace MechanicusVr.Core
{
    internal enum DecalMode { Disabled, Active, Preview }

    // The production adapter is a struct. Constrained calls keep the per-eye path
    // free of boxing and delegate allocations, and keep Unity out of these tests.
    internal interface IDecalEye<TType>
    {
        bool IsSource { get; }
        bool Enabled { get; set; }
        TType Type { get; set; }
        void Draw();
    }

    internal static class DecalEligibility
    {
        internal static DecalMode Resolve(int build, string requested)
        {
            if (build != GameBuild.Steam14431362) return DecalMode.Disabled;
            if (string.Equals(requested, "Active", StringComparison.OrdinalIgnoreCase)) return DecalMode.Active;
            if (string.Equals(requested, "Preview", StringComparison.OrdinalIgnoreCase)) return DecalMode.Preview;
            return DecalMode.Disabled;
        }

        internal static void Render<TEye, TType>(TEye eye, TType preview, DecalMode mode)
            where TEye : IDecalEye<TType>
        {
            if (eye.IsSource) throw new ArgumentException("The source camera cannot be a decal eye.");
            if (mode == DecalMode.Active && !eye.Enabled)
            {
                try
                {
                    eye.Enabled = true;
                    eye.Draw();
                }
                finally { eye.Enabled = false; }
            }
            else if (mode == DecalMode.Preview)
            {
                var previous = eye.Type;
                try
                {
                    eye.Type = preview;
                    eye.Draw();
                }
                finally { eye.Type = previous; }
            }
            else eye.Draw();
        }
    }
}
