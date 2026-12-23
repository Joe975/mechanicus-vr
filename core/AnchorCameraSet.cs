namespace MechanicusVr.Core
{
    // Only for a label-only pass. Keep every camera intersecting the union,
    // in native order. Never prune the complete battle panel.
    internal struct AnchorCameraSet
    {
        public int LabelLayers { get; private set; }
        int cameraLayers;
        public int Count { get; private set; }
        public int Matching { get; private set; }

        public void Label(int layer) => LabelLayers |= 1 << layer;

        // All labels must have been registered before visiting cameras.
        public bool Camera(int mask, bool ownsPanel = false)
        {
            Count++;
            cameraLayers |= mask;
            if (!ownsPanel && (mask & LabelLayers) == 0) return false;
            Matching++;
            return true;
        }

        public bool Filter(bool requested, bool pinned, int batch) =>
            requested && pinned && batch > 0 && Matching > 0 && Matching < Count &&
            (cameraLayers & LabelLayers) == LabelLayers;
    }
}
