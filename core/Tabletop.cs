using System;

namespace MechanicusVr.Core
{
    // The seated tabletop, ported from Dawn of War IV VR (src/XrStereo/Tabletop.cs, class Table).
    // Positions are metres in the OpenXR local space converted to Unity axes (XrSpace.ToUnity).
    // Map() takes a tracked point into table space; the plugin then scales table space by the
    // game's units per metre and places it at the game's anchor (TableRig). A grabbed point stays
    // under the hand: one grip pulls, two grips twist about the vertical and scale.
    // Not ported yet: DoW4's zoom "approach" levelling and native-camera tracking. They depend on
    // the game camera (CameraContainer) and wait for the first live battle run.
    public class Tabletop
    {
        public Vec3 Offset { get; private set; }
        public Quat Rotation { get; private set; } = Quat.Identity;
        public float Scale { get; private set; } = 1f;

        // Grip state: 0 none, 1 left, 2 right, 3 both.
        int previous;
        Vec3 pivot, span;

        public Vec3 Map(Vec3 p) => Offset + (Rotation * p) * Scale;
        public Quat MapRotation(Quat q) => (Rotation * q).Normalized;

        public void Release() { previous = 0; }

        public void Reset()
        {
            Release();
            Offset = Vec3.Zero;
            Rotation = Quat.Identity;
            Scale = 1f;
        }

        // The game camera moved by `delta` (table units) under the table; keep the view still.
        public void Rebase(Vec3 delta) { Offset -= delta; }

        // Move along the floor in tracking metres, relative to the current table orientation.
        public void Translate(Vec3 metres) { Offset += (Rotation * metres) * Scale; }

        // Turn about the vertical through the head so the head keeps its table position.
        public void Snap(Vec3 head, Vec3 up, float radians)
        {
            var before = Map(head);
            Rotation = (Quat.AxisAngle(up, radians) * Rotation).Normalized;
            Offset = before - (Rotation * head) * Scale;
        }

        // grips: 1 left, 2 right, 3 both. Call every frame while a grip is held, and with 0 on release.
        public void Move(int grips, Vec3 left, Vec3 right, Vec3 up, float minSpan, float minScale, float maxScale)
        {
            Vec3 centre = grips == 3 ? (left + right) * 0.5f : grips == 1 ? left : right;
            Vec3 line = right - left;
            // Measure the twist about the table's vertical as seen in tracking space.
            var axis = Rotation.Inverse * up;
            Vec3 a = Horizontal(span, axis), b = Horizontal(line, axis);
            if (grips != 0 && grips == previous)
            {
                var fixedPoint = Map(pivot);
                if (grips == 3 && a.Length >= minSpan && b.Length >= minSpan)
                {
                    float angle = (float)Math.Atan2(Vec3.Dot(axis, Vec3.Cross(b, a)), Vec3.Dot(b, a));
                    Rotation = (Quat.AxisAngle(up, angle) * Rotation).Normalized;
                    Scale = Clamp(Scale * a.Length / b.Length, minScale, maxScale);
                }
                Offset = fixedPoint - (Rotation * centre) * Scale;
            }
            previous = grips;
            pivot = centre;
            span = line;
        }

        static Vec3 Horizontal(Vec3 v, Vec3 axis) => v - axis * Vec3.Dot(v, axis);

        internal static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }

    // Places table space in the game world: anchor pose plus a units-per-metre factor.
    public static class TableRig
    {
        public static Vec3 WorldPosition(Vec3 anchor, Quat anchorRotation, float unitsPerMetre, Tabletop table, Vec3 tracked) =>
            anchor + anchorRotation * (table.Map(tracked) * unitsPerMetre);

        public static Quat WorldRotation(Quat anchorRotation, Tabletop table, Quat tracked) =>
            (anchorRotation * table.MapRotation(tracked)).Normalized;
    }
}
