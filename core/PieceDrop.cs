using System;
using System.Collections.Generic;

namespace MechanicusVr.Core
{
    internal struct DropCell
    {
        public Vec3 Min, Max;
        public Vec3 Centre => (Min+Max)*.5f;
        public bool Contains(Vec3 p) => MiniatureGrip.Inside(p,Min,Max);

        // Horizontal gap to the tile's edge. Zero inside it.
        public float Gap(Vec3 p)
        {
            float x = Math.Max(0,Math.Max(Min.X-p.X,p.X-Max.X)), z = Math.Max(0,Math.Max(Min.Z-p.Z,p.Z-Max.Z));
            return (float)Math.Sqrt(x*x+z*z);
        }
    }

    // What the game itself says about a route. Unknown is never free.
    internal struct RouteCost
    {
        public bool Known;
        public int Cognition, Shots;
        public bool Free => Known && Cognition == 0 && Shots == 0;
        public string Why => !Known ? "unknown" : Cognition != 0 ? "cognition" : Shots != 0 ? "fire" : "free";
    }

    // Where a held piece would land. World units, board flat in X and Z.
    internal static class PieceDrop
    {
        // Nearest tile to the point under the feet. The current one keeps its
        // place until another is clearly closer, so a hand resting on an edge
        // doesn't flicker between two routes.
        public static int Nearest(IList<DropCell> cells,Vec3 under,int current,float keep)
        {
            int best = -1;
            float score = float.MaxValue;
            if (!BoardProjection.Finite(under)) return best;
            for (int i=0; i<cells.Count; i++)
            {
                var d = cells[i].Centre-under;
                // Height only separates tiles that overlap from above.
                float s = (float)Math.Sqrt(d.X*d.X+d.Z*d.Z+d.Y*d.Y*.0025f);
                if (i == current) s -= keep;
                if (!(s < score)) continue;
                score = s;
                best = i;
            }
            return best;
        }

        // Held high for a look, let go outside the board, or back over its own
        // tile: the piece returns and nothing is spent.
        public static bool Lands(DropCell cell,DropCell home,Vec3 under,float height,float limit,bool board,float reach) =>
            !home.Contains(under) && height <= limit && height >= -limit && (board || cell.Gap(under) <= reach);

        // Points to try for the game's own mouse ray: the middle, then towards
        // each corner when scenery or a unit covers it on the desktop view.
        public const int Spots = 5;
        public static Vec3 Spot(DropCell cell,int i)
        {
            var c = cell.Centre;
            if (i == 0) return c;
            float x = (cell.Max.X-cell.Min.X)*.3f, z = (cell.Max.Z-cell.Min.Z)*.3f;
            return new Vec3(c.X+((i & 1) == 0 ? x : -x),c.Y,c.Z+(i > 2 ? z : -z));
        }

        public static string Cue(bool mover,bool lands,bool free,RouteCost cost)
        {
            if (!mover) return "Let go to put back";
            if (!lands) return "Hold over a tile to move";
            if (!free) return "Let go to preview move";
            if (!cost.Known) return null;
            return cost.Free ? "Let go to move" :
                cost.Cognition != 0 ? "Preview - costs Cognition" : "Preview - draws fire";
        }
    }

    internal enum AutoStep { Wait, Press, Stop }

    // Taking the piece again while its route is showing. The banner over the old
    // tile covers its neighbours, so close that preview first, once, as B/Y does.
    // The change of context also forgets every button, so read the grip itself
    // until the piece is put down.
    internal struct Retake
    {
        float until;
        bool sent;
        public bool Closing { get; private set; }
        public bool OwnGrip { get; private set; }

        public void Begin(float now,float seconds)
        {
            Closing = OwnGrip = true;
            sent = false;
            until = now+seconds;
        }

        // True on the one frame that sends Back.
        public bool Step(string context,bool pointerFree,float now)
        {
            if (!Closing) return false;
            if (!(now <= until) || (sent && pointerFree && context != ActionConfirm.Move)) { Closing = false; return false; }
            bool send = !sent;
            sent = true;
            return send;
        }

        public int Grips(int mask,int hand,bool tracked,float squeeze,float release)
        {
            if (!OwnGrip) return mask;
            return tracked && squeeze >= release ? mask | (1<<hand) : mask & ~(1<<hand);
        }
    }

    // After a drop has clicked its tile. Presses the game's own move tick once,
    // only for that tile and only for a route the game reports as free.
    internal struct AutoMove
    {
        float until;
        public bool Active { get; private set; }
        public string Reason { get; private set; }

        public void Begin(float now,float seconds)
        {
            Active = true;
            Reason = null;
            until = now+seconds;
        }

        public void Cancel(string reason) { Active = false; Reason = reason; }

        AutoStep Stop(string reason) { Cancel(reason); return AutoStep.Stop; }

        // The game changes context between the click and its preview. Controls are
        // unread for that frame, which is no reason to give up.
        public AutoStep Step(string context,bool chosen,RouteCost cost,bool interrupted,bool changing,float now)
        {
            if (!Active) return AutoStep.Stop;
            if (changing && now <= until) return AutoStep.Wait;
            if (interrupted) return Stop("input");
            if (!(now <= until)) return Stop("timeout");
            bool preview = context == ActionConfirm.Move;
            if (!preview && context != "GameContextBattleControlMe") return Stop("context");
            // An earlier preview can still show until this click arrives.
            if (!preview || !chosen) return AutoStep.Wait;
            return cost.Free ? AutoStep.Press : Stop(cost.Why);
        }
    }
}
