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

        // A final enemy turn can load Exploration before the next request.
        // Follow only the instance identified by a real battle snapshot.
        // No scene object or battle data is kept alive for the observer.
        internal sealed class BattleWatch
        {
            FieldInfo field;
            WeakReference fight;
            string scene;
            int fromFrame;

            internal bool Active => fight != null;

            internal string Sample(Type manager, string current, int frame)
            {
                fight = null;
                field = manager.GetField("battleData", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                object data = field?.GetValue(null);
                string state = (Field(data, "state") as Enum)?.ToString();
                if (state == "IN_PROGRESS")
                {
                    fight = new WeakReference(data);
                    scene = current;
                    fromFrame = frame;
                }
                return state;
            }

            internal JsonLine Poll(string current)
            {
                if (!Active) return null;
                object data = fight.Target;
                if (data == null || scene != current || !ReferenceEquals(data, field.GetValue(null)))
                {
                    fight = null;
                    return null;
                }
                string state = (Field(data, "state") as Enum)?.ToString();
                if (state == "IN_PROGRESS") return null;
                fight = null;
                return new JsonLine().Str("kind", "battle-outcome").Str("scene", scene)
                    .Int("fromFrame", fromFrame).Str("battle", state);
            }
        }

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

        internal static JsonLine Local(Vec3 p) => new JsonLine().Num("x",p.X).Num("y",p.Y).Num("z",p.Z);

        internal static JsonLine Travel(SeatedTable table, PlayArea area)
        {
            var row = new JsonLine().Obj("focus", Local(table.BoardFocus))
                .Obj("wanted", Local(table.RequestedFocus)).Bool("limited", table.Limited)
                .Num("unitsPerMetre", table.UnitsPerMetre).Bool("guard", area != null);
            if (area == null) return row;
            var bounds = new List<JsonLine>();
            foreach (var t in area.Bounds())
                bounds.Add(new JsonLine().Bool("span", bounds.Count >= area.Count)
                    .Num("left", t.Left).Num("right", t.Right).Num("back", t.Back).Num("front", t.Front));
            return row.Num("margin", area.Margin).Num("obstacleWidth", area.ObstacleWidth).Objs("bounds", bounds);
        }

        // Pose is the pin's reference pixel. A growing description can
        // move the visible centre and tab without changing that reference.
        internal static JsonLine Panel(HudQuad q, Pin pin, bool automatic, float tabWidth,
            Func<Vec3,JsonLine> point)
        {
            if (q == null || q.Part == PanelPart.None) return null;
            var f = q.Face;
            return new JsonLine().Int("id",q.Id).Str("part",q.Part.ToString())
                .Str("group",q.Group.ToString()).Bool("lead",q.Lead)
                .Str("pin",automatic ? "Auto" : pin.ToString()).Num("scale",q.Pose.Scale)
                .Int("left",q.X).Int("top",q.Y).Int("right",q.Right).Int("bottom",q.Bottom)
                .Obj("origin",point(q.Pose.Position)).Obj("center",point(f.Center))
                .Obj("tab",point(q.Tab(tabWidth).Center))
                .Objs("corners",new[] {point(f.At(0,1)),point(f.At(1,1)),point(f.At(1,0)),point(f.At(0,0))});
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
