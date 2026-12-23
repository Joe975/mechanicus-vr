using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // A standing miniature in seated metres, as the line from its feet to the
    // top of its model. The hand can take hold anywhere along it.
    internal readonly struct MiniatureBody
    {
        public const float PalmForward = .025f, PalmDown = .035f;
        public readonly int Unit;
        public readonly Vec3 Feet, Head;

        public MiniatureBody(int unit, Vec3 feet, Vec3 head)
        {
            Unit = unit; Feet = feet; Head = head;
        }

        public float Height => (Head-Feet).Length;

        // Share of the height level with a point, from zero at the feet to one.
        public float Along(Vec3 point)
        {
            Vec3 line = Head-Feet;
            float square = Vec3.Dot(line,line);
            float t = square > 1e-10f ? Vec3.Dot(point-Feet,line)/square : 0;
            return t > 0 ? t < 1 ? t : 1 : 0;
        }

        public float Distance(Vec3 point) => (point-(Feet+(Head-Feet)*Along(point))).Length;

        // The nearest piece wins. A piece that is already lit keeps the hand
        // until another is clearly nearer, so the light can't flicker between two.
        public static int Nearest(List<MiniatureBody> bodies, Vec3 palm, float radius, int lit,
            float margin, out float distance)
        {
            int best = -1;
            float score = float.MaxValue;
            distance = float.MaxValue;
            for (int i=0; i<bodies.Count; i++)
            {
                float d = bodies[i].Distance(palm);
                if (!(d >= 0)) continue;
                if (d < distance) distance = d;
                float s = bodies[i].Unit == lit ? d-margin : d;
                if (d > radius || s >= score) continue;
                score = s;
                best = i;
            }
            return best;
        }

        // Centre of the closed fist, below and ahead of the tracked grip point.
        public static Vec3 Palm(Vec3 grip, Quat rotation, float forward, float down)
            => grip + rotation*new Vec3(0,-down,forward);

        // The point of the piece that stays in the fist: where the player
        // gripped. A grip from further out than reach closes only that gap, so
        // the piece never floats beside the hand.
        public Vec3 Hold(Vec3 palm, float reach)
        {
            Vec3 middle = Feet+(Head-Feet)*Along(palm), side = palm-middle;
            float away = side.Length;
            return away > reach ? middle+side*(reach > 0 ? reach/away : 0) : palm;
        }

        public static string Cue(bool ready, bool near, bool hint)
        {
            if (ready) return "Squeeze grip to pick up";
            return hint && near ? "Reach closer to pick up" : null;
        }
    }
}
