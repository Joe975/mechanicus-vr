using MechanicusVr.Xr;

namespace MechanicusVr.Core
{
    internal static class IntroHint
    {
        // Only cover the verified English keyboard prompt. The atlas cannot
        // reproduce arbitrary localized strings, so preserve all other text.
        public static string Label(string native,HandSample left,string leftProfile,
            HandSample right,string rightProfile)
        {
            if (native != "[Esc] Skip") return null;
            bool b = (right.Can(HandActions.Back) && (rightProfile == XrBindings.Index ||
                        rightProfile == XrBindings.Touch)) ||
                     (left.Can(HandActions.Back) && leftProfile == XrBindings.Index);
            bool y = left.Can(HandActions.Back) && leftProfile == XrBindings.Touch;
            return y ? (b ? "Tap B or Y to skip" : "Tap Y to skip") : b ? "Tap B to skip" : null;
        }
    }
}
