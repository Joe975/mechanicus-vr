namespace MechanicusVr.Core
{
    // Owned by one PanelCapture. Only a successful panel frame can prime
    // the next read. The pixels themselves never survive as a reusable frame.
    internal sealed class PanelBeforeLocate
    {
        bool confirmed;
        int frame, width, height;
        string request;
        PanelFormat effective;

        public bool Pending => request != null;
        public bool Hit { get; private set; }

        // A scripted pose still uses the runtime's tracked eye offsets.
        // Only permit that path with the virtual input harness. This
        // decision is for capture alone and never grants input ownership.
        public static bool Tracked(bool runtimeTracked, bool scripted, bool virtualHands) =>
            runtimeTracked && (!scripted || virtualHands);

        // Same decision for speculation and actual camera selection. Don't
        // search for cameras or change the rig before locating the views.
        public static bool WantsTable(bool overview, string context, bool alreadyTable, string sourcePath) =>
            !overview && Surface.Table(context, Surface.Battle, alreadyTable) &&
            (string.IsNullOrEmpty(sourcePath) || sourcePath == Surface.Battle);

        public bool CanStart(bool stereo, bool shouldRender, bool expectsPanel) =>
            confirmed && stereo && shouldRender && expectsPanel && !Pending && !Hit;

        public void Captured(int frame, int width, int height, string request, PanelFormat effective)
        {
            this.frame = frame;
            this.width = width;
            this.height = height;
            this.request = request;
            this.effective = effective;
        }

        public bool Consume(int frame, int width, int height, string method, PanelFormat effective, bool valid)
        {
            Hit = Pending && valid && frame == this.frame && width == this.width && height == this.height &&
                effective == this.effective && request == (method ?? "").Trim();
            request = null;
            return Hit;
        }

        public void Discard()
        {
            request = null;
            Hit = false;
        }

        public void Finish(bool trackedPanel)
        {
            Discard();
            confirmed = trackedPanel;
        }
    }
}
