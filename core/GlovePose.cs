using System;

namespace MechanicusVr.Core
{
    internal static class GlovePose
    {
        // Controller animation, not finger tracking. Finger zero is the index.
        public static float Curl(int finger,float trigger,float grip,bool holding)
        {
            float value = finger == 0 ? trigger : grip;
            value = float.IsNaN(value) ? 0 : Math.Max(0,Math.Min(1,value));
            return holding && finger == 0 ? .48f : value;
        }
        // A finger resting on the trigger lies on it, and pulling squeezes from
        // there. Lifted off, it points.
        public static float Index(bool touched,float trigger,float rest,float pull)
        {
            trigger = trigger > 0 ? Math.Min(1,trigger) : 0;
            return touched || trigger > 0 ? rest + (Math.Max(rest,pull)-rest)*trigger : 0;
        }

        // The sensor only says on or off, so let the finger travel.
        public static float Toward(float now,float target,float dt,float seconds)
        {
            if (!(seconds > 0) || !(dt >= 0)) return target;
            float step = dt/seconds;
            return Math.Abs(target-now) <= step ? target : now + Math.Sign(target-now)*step;
        }

        public static float Side(int hand) => hand == 0 ? 1 : -1;
    }
}
