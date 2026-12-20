using System;

namespace MechanicusVr.Core
{
    internal sealed class MenuScan
    {
        readonly Func<int,bool,bool> send;
        string origin;
        int held;

        internal MenuScan(Func<int,bool,bool> send) { this.send = send; }

        internal static bool Available(string context) => context == "GameContextArkMission:panel" ||
            context == "GameContextMainMenu:panel";

        internal void Update(string context, bool fresh, bool down, int key)
        {
            if (held != 0)
            {
                if (origin != context || !down || key != held) Reset();
                return;
            }
            if (fresh && down && key != 0 && Available(context) && send(key,true))
            {
                held = key;
                origin = context;
            }
        }

        internal void Reset()
        {
            if (held != 0 && send(held,false)) held = 0;
        }
    }
}
