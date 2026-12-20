namespace MechanicusVr.Core
{
    // Take ownership only while the session supplies a clock. Remember a new
    // in-game preference if it replaces our value. Leave unrelated edits alone.
    internal struct DisplayPacing
    {
        bool owns;
        int saved, applied;

        public int Next(bool active, int observed, int wanted)
        {
            if (owns && observed != applied) owns = false;
            if (!active)
            {
                if (!owns) return observed;
                owns = false;
                return saved;
            }
            if (!owns && observed != wanted)
            {
                saved = observed;
                owns = true;
            }
            applied = wanted;
            return wanted;
        }
    }
}
