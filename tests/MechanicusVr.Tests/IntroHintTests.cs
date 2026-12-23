using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class IntroHintTests
{
    const string Skip = "[Esc] Skip";
    static readonly HandSample Bound = new HandSample
        { Active = true, AimValid = true, Actions = HandActions.Back };

    [Fact]
    public void OnlyShowRealBindingsAndNeverSuggestHolding()
    {
        Assert.Equal("Tap B to skip",IntroHint.Label(Skip,Bound,XrBindings.Index,Bound,XrBindings.Index));
        Assert.Equal("Tap B or Y to skip",IntroHint.Label(Skip,Bound,XrBindings.Touch,Bound,XrBindings.Touch));
        Assert.Equal("Tap B to skip",IntroHint.Label(Skip,default,null,Bound,XrBindings.Touch));
        Assert.Equal("Tap Y to skip",IntroHint.Label(Skip,Bound,XrBindings.Touch,default,null));
    }

    [Fact]
    public void LeaveTheNativePromptAloneForUnknownDevicesTextOrInactiveInput()
    {
        Assert.Null(IntroHint.Label(Skip,Bound,"unverified",default,null));
        Assert.Null(IntroHint.Label("[Esc] Back",Bound,XrBindings.Index,Bound,XrBindings.Touch));
        Assert.Null(IntroHint.Label(null,Bound,XrBindings.Index,default,null));
        var missing = Bound;
        missing.Actions = HandActions.Confirm;
        Assert.Null(IntroHint.Label(Skip,missing,XrBindings.Index,default,XrBindings.Touch));
        missing = Bound;
        missing.AimValid = false;
        Assert.Null(IntroHint.Label(Skip,default,null,missing,XrBindings.Touch));
    }
}
