using System;

namespace MechanicusVr.Core
{
    internal static class TextureLabel
    {
        public static string Of(string name,int width,int height,string format,bool created)
        {
            const string prefix = "TempBuffer ";
            if (name.StartsWith(prefix,StringComparison.Ordinal) && name.Length > prefix.Length &&
                name[prefix.Length] >= '0' && name[prefix.Length] <= '9') name = "TempBuffer";
            return name + " " + width + "x" + height + " " + format + (created ? " created" : " idle");
        }
    }
}
