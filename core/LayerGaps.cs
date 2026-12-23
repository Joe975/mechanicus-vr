namespace MechanicusVr.Core
{
    // Report the game thread's choice of projection layer. A successful
    // enqueue alone cannot tell us which pixels reached the headset.
    internal sealed class LayerGaps
    {
        int first, count;
        string cause;

        public void Reset()
        {
            count = 0;
            cause = null;
        }

        public JsonLine Observe(int frame, bool layer, string reason)
        {
            if (layer && count == 0) return null;
            string change;
            if (layer)
                change = "resume";
            else
            {
                if (count == 0) first = frame;
                count++;
                if (count > 1 && cause == reason) return null;
                change = count == 1 ? "start" : "change";
                cause = reason;
            }
            var row = new JsonLine().Str("kind","layer-gap").Str("event",change)
                .Int("firstFrame",first).Int("emptyFrames",count).Str("reason",cause);
            if (layer) Reset();
            return row;
        }
    }
}
