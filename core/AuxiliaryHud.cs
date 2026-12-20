namespace MechanicusVr.Core
{
    internal enum AuxiliaryRoot { Battle, Loading, Tutorial }
    internal enum AuxiliaryReason
    {
        Incomplete, Build, Scene, Context, Stack, Camera, Components, Commands, Canvas,
        Hierarchy, Graphics, Changed, Error, SplitFailed, Empty
    }

    // One proof per split. The two depth-50 cameras have interchangeable order
    // but must be distinct, each with its own known, completely empty canvas.
    internal struct AuxiliaryHud
    {
        public const int BattleMask = 1 << 5, AuxiliaryMask = 1 << 26;
        int battle, first, second, loading, tutorial;
        bool inspected, anchor;
        AuxiliaryReason failure;

        public AuxiliaryHud(int build, string scene, string context, int cameras, AnchorCameraSet stack)
        {
            this = default;
            inspected = true;
            if (build != GameBuild.Steam14431362) Reject(AuxiliaryReason.Build);
            else if (scene != "Ekropis_B_01" && scene != "Ekropis_B_10") Reject(AuxiliaryReason.Scene);
            else if (context != "GameContextBattleDeploy" && context != "GameContextBattleControlMe" &&
                context != "GameContextBattleControlMe GameContextBattleConfirmMove") Reject(AuxiliaryReason.Context);
            else if (cameras != 6 || stack.Count != 3 || stack.Matching != 1 || stack.LabelLayers != BattleMask)
                Reject(AuxiliaryReason.Stack);
        }

        public void Reject(AuxiliaryReason reason)
        {
            if (failure == default) failure = reason;
        }

        // Camera.allCameras is already sorted by depth for the native HUD stack.
        public void Camera(int id, int mask, float depth, bool signature, int commandBuffers)
        {
            if (!signature || id == 0 || id == battle || id == first || id == second)
                Reject(AuxiliaryReason.Camera);
            else if (battle == 0 && mask == BattleMask && depth == 10) battle = id;
            else if (battle == 0 || mask != AuxiliaryMask || depth != 50) Reject(AuxiliaryReason.Camera);
            else if (commandBuffers != 0) Reject(AuxiliaryReason.Commands);
            else if (first == 0) first = id;
            else if (second == 0) second = id;
            else Reject(AuxiliaryReason.Camera);
        }

        public void Root(AuxiliaryRoot role, int camera, int activeRenderers)
        {
            if (role == AuxiliaryRoot.Battle)
            {
                if (anchor || camera != battle || activeRenderers <= 0) Reject(AuxiliaryReason.Canvas);
                anchor = true;
                return;
            }
            if (camera == 0 || (camera != first && camera != second) || camera == loading || camera == tutorial)
                Reject(AuxiliaryReason.Canvas);
            else if (role == AuxiliaryRoot.Loading && loading == 0) loading = camera;
            else if (role == AuxiliaryRoot.Tutorial && tutorial == 0) tutorial = camera;
            else Reject(AuxiliaryReason.Canvas);
            if (activeRenderers != 0) Reject(AuxiliaryReason.Graphics);
        }

        public AuxiliaryReason Reason => failure != default ? failure :
            inspected && battle != 0 && anchor && loading != 0 && tutorial != 0
                ? AuxiliaryReason.Empty : AuxiliaryReason.Incomplete;

        public bool Skip(string mode, int batch) =>
            batch == 0 && mode == "SkipEmpty" && Reason == AuxiliaryReason.Empty;
    }
}
