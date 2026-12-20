using System;
using System.Collections.Generic;
using System.Reflection;

namespace MechanicusVr.Core
{
    // Pure observation helpers shared by the Unity adapter and synthetic tests.
    internal static class Observe
    {
        internal static bool Allowed(int build, string runDir) =>
            build == GameBuild.Steam14431362 && !string.IsNullOrEmpty(runDir);

        // Screen coordinates are bottom-left in Unity and top-left in the driver.
        // Clip before finding the centre, including partially visible scroll items.
        internal static JsonLine Rect(float minX, float minY, float maxX, float maxY, int width, int height)
        {
            float left = Math.Max(0, minX), right = Math.Min(width, maxX);
            float top = Math.Max(0, height - maxY), bottom = Math.Min(height, height - minY);
            if (!(left < right && top < bottom)) return null;
            return new JsonLine().Int("x", (int)((left + right) / 2)).Int("y", (int)((top + bottom) / 2))
                .Int("left", (int)left).Int("top", (int)top)
                .Int("right", (int)Math.Ceiling(right)).Int("bottom", (int)Math.Ceiling(bottom));
        }

        internal static JsonLine Pixel(float x, float y, float depth, int width, int height)
        {
            if (!(depth > 0 && x >= 0 && x < width && y >= 0 && y < height)) return null;
            return new JsonLine().Int("x", Math.Min(width - 1, (int)Math.Round(x)))
                .Int("y", Math.Min(height - 1, (int)Math.Round(height - y)));
        }

        // Keep points outside the eye for fitting the board plane. Reject points behind it.
        internal static void Eye(JsonLine row,string eye,float u,float v,float depth)
        {
            if (!(depth > 0) || float.IsInfinity(u) || float.IsInfinity(v) || float.IsNaN(u) || float.IsNaN(v)) return;
            row.Num(eye+"U",u).Num(eye+"V",1f-v);
        }

        // The observer runs on the main thread. Cache metadata only, never scene objects.
        static readonly Dictionary<Type, Dictionary<string, FieldInfo>> fields =
            new Dictionary<Type, Dictionary<string, FieldInfo>>();

        internal static object Field(object target, params string[] path)
        {
            foreach (string name in path)
            {
                if (target == null) return null;
                Type type = target.GetType();
                if (!fields.TryGetValue(type, out var lookup))
                {
                    lookup = new Dictionary<string, FieldInfo>();
                    fields.Add(type, lookup);
                }
                if (!lookup.TryGetValue(name, out var field))
                {
                    for (var t = type; t != null && field == null; t = t.BaseType)
                        field = t.GetField(name, BindingFlags.DeclaredOnly | BindingFlags.Instance |
                            BindingFlags.Public | BindingFlags.NonPublic);
                    lookup.Add(name, field);
                }
                target = field?.GetValue(target);
            }
            return target;
        }

        internal static JsonLine Values(JsonLine row, object source, params string[] fields)
        {
            foreach (var key in fields)
            {
                var value = Field(source, key);
                if (value is int n) row.Int(key, n);
                else if (value is bool b) row.Bool(key, b);
                else if (value is string s) row.Str(key, s);
                else if (value is Enum e) row.Str(key, e.ToString());
            }
            return row;
        }

        internal static JsonLine Stats(object data)
        {
            var row = Values(new JsonLine(), data, "firstname", "lastname", "isActive",
                "hasEndedTurn", "nbActionThisTurn", "nbCollectThisTurn", "reviveCountdown");
            return Values(row, Field(data, "life"), "hp", "hpMax", "armorPhysical", "armorEnergetic");
        }

        internal static string Cell(object node)
        {
            if (Field(node, "x") is int x && Field(node, "y") is int y && Field(node, "z") is int z)
                return x + "," + y + "," + z;
            return null;
        }
    }
}
