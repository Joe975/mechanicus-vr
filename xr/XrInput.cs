using System;
using System.Collections.Generic;
using MechanicusVr.Core;

namespace MechanicusVr.Xr
{
    [Flags]
    internal enum HandActions
    {
        None = 0, Aim = 1, Grip = 2, Select = 4, Squeeze = 8, Confirm = 16, Back = 32, Stick = 64, StickClick = 128,
        All = Aim | Grip | Select | Squeeze | Confirm | Back | Stick | StickClick
    }

    // One sample of one hand, in Unity axes (XrSpace.ToUnity) relative to the LOCAL space.
    internal struct HandSample
    {
        public HandActions Actions;       // usable action states (pose bits require active tracking)
        public bool AimValid, GripValid;   // grip also requires usable aim, trigger and squeeze
        public bool Can(HandActions action) => Active && AimValid && (Actions & action) == action;
        public Vec3 AimPosition, GripPosition;
        public Quat AimRotation, GripRotation;
        public bool Touch;                 // Oculus Touch controller, otherwise Index
        public bool TriggerTouched;        // finger resting on the trigger, for the drawn hand only
        public Vec3 HandPosition;          // where the drawn glove sits (HandFit)
        public Quat HandRotation;
        public float IndexCurl;
        public bool Active;                // the select action is bound and active on this hand
        public float Select, Squeeze, Confirm, Back, StickClick, StickX, StickY;
    }

    // The tabletop action set from XrBindings: create, suggest for Index and Touch, attach,
    // then per frame Sync and Read. Ported from DoW4's XrHands.
    internal sealed unsafe class XrInput
    {
        readonly OpenXrApi api;
        readonly ulong instance, session;
        ulong set;
        readonly Dictionary<ulong, string> profiles = new Dictionary<ulong, string>();
        readonly string[] current = { "", "" };
        public bool Ready { get; private set; }
        public int? SyncResult { get; private set; }
        readonly ulong[] hands = new ulong[2];
        readonly Dictionary<string, ulong> actions = new Dictionary<string, ulong>();
        readonly ulong[] aimSpaces = new ulong[2], gripSpaces = new ulong[2];
        public readonly Dictionary<string, int> SuggestResults = new Dictionary<string, int>();

        public XrInput(OpenXrApi api, ulong instance, ulong session, Action<string> log)
        {
            this.api = api;
            this.instance = instance;
            this.session = session;
            // Session and swapchains remain usable even if the input API is unavailable.
            if (api.InputError != null) { log("OpenXR input disabled: " + api.InputError); return; }
            try { Setup(log); }
            catch (XrException e) { log("OpenXR input disabled: " + e.Message); }
        }

        void Setup(Action<string> log)
        {
            for (int i = 0; i < 2; i++) hands[i] = api.Path(instance, XrBindings.Hands[i]);

            var setInfo = new XrActionSetCreateInfo { Type = XrT.ActionSetCreateInfo };
            XrT.Put(setInfo.Name, 64, XrBindings.ActionSet);
            XrT.Put(setInfo.Label, 128, XrBindings.ActionSetLabel);
            ulong s;
            OpenXrApi.Check(api.CreateActionSet(instance, &setInfo, &s), "xrCreateActionSet");
            set = s;

            fixed (ulong* sub = hands)
                foreach (var def in XrBindings.Actions)
                {
                    var info = new XrActionCreateInfo { Type = XrT.ActionCreateInfo, ActionType = (int)def.Kind, CountSubactionPaths = 2, SubactionPaths = (IntPtr)sub };
                    XrT.Put(info.Name, 64, def.Name);
                    XrT.Put(info.Label, 128, def.Label);
                    ulong a;
                    OpenXrApi.Check(api.CreateAction(set, &info, &a), "xrCreateAction " + def.Name);
                    actions[def.Name] = a;
                }

            bool accepted = false;
            foreach (var profile in XrBindings.Profiles)
            {
                int code;
                try { code = Suggest(profile, true); }
                catch (XrException e) { code = e.Result; }
                if (code != XrResults.Success)
                {
                    log("OpenXR bindings for " + profile + ": " + XrResults.Name(code) + ", trying without optional inputs");
                    try { code = Suggest(profile, false); }
                    catch (XrException e) { code = e.Result; }
                }
                SuggestResults[profile] = code;
                log("OpenXR bindings for " + profile + ": " + XrResults.Name(code));
                accepted |= code == XrResults.Success;
            }
            if (!accepted) { log("OpenXR input disabled: no controller bindings accepted"); return; }

            var attachSets = stackalloc ulong[1];
            attachSets[0] = set;
            var attach = new XrSessionActionSetsAttachInfo { Type = XrT.SessionActionSetsAttachInfo, CountActionSets = 1, ActionSets = (IntPtr)attachSets };
            OpenXrApi.Check(api.AttachSessionActionSets(session, &attach), "xrAttachSessionActionSets");

            for (int i = 0; i < 2; i++)
            {
                aimSpaces[i] = ActionSpace(actions[XrBindings.Aim], hands[i]);
                gripSpaces[i] = ActionSpace(actions[XrBindings.Grip], hands[i]);
            }
            Ready = true;
        }

        int Suggest(string profile, bool optional)
        {
            ulong path = api.Path(instance, profile);
            profiles[path] = profile;
            var list = XrBindings.For(profile);
            if (!optional) list.RemoveAll(b => b.Optional);
            var bindings = new XrActionSuggestedBinding[list.Count];
            for (int i = 0; i < list.Count; i++)
                bindings[i] = new XrActionSuggestedBinding { Action = actions[list[i].Action], Binding = api.Path(instance, list[i].Path) };
            fixed (XrActionSuggestedBinding* b = bindings)
            {
                var request = new XrInteractionProfileSuggestedBinding
                {
                    Type = XrT.InteractionProfileSuggestedBinding, InteractionProfile = path,
                    CountSuggestedBindings = (uint)bindings.Length, SuggestedBindings = (IntPtr)b
                };
                return api.SuggestInteractionProfileBindings(instance, &request);
            }
        }

        ulong ActionSpace(ulong action, ulong hand)
        {
            var info = new XrActionSpaceCreateInfo { Type = XrT.ActionSpaceCreateInfo, Action = action, SubactionPath = hand, PoseInActionSpace = XrPosef.Identity };
            ulong space;
            OpenXrApi.Check(api.CreateActionSpace(session, &info, &space), "xrCreateActionSpace");
            return space;
        }

        // Missing sync or profile information must never reuse the last good hand.
        public bool Sync()
        {
            current[0] = current[1] = "";
            if (!Ready) return false;
            var active = new XrActiveActionSet { ActionSet = set };
            var info = new XrActionsSyncInfo { Type = XrT.ActionsSyncInfo, CountActiveActionSets = 1, ActiveActionSets = (IntPtr)(&active) };
            SyncResult = api.SyncActions(session, &info);
            if (SyncResult != XrResults.Success) return false;
            for (int h = 0; h < 2; h++)
            {
                var state = new XrInteractionProfileState { Type = XrT.InteractionProfileState };
                if (api.GetCurrentInteractionProfile(session, hands[h], &state) != XrResults.Success)
                    current[h] = "unavailable";
                else if (state.InteractionProfile != 0)
                    current[h] = profiles.TryGetValue(state.InteractionProfile, out string name) ? name : "unsupported";
            }
            return true;
        }

        public string Profile(int hand) => current[hand];

        public bool Accepted(int hand) => SyncResult == XrResults.Success &&
            SuggestResults.TryGetValue(current[hand], out int code) && code == XrResults.Success;

        public HandSample Read(int hand, ulong baseSpace, long time)
        {
            var s = new HandSample();
            if (!Accepted(hand)) return s;
            s.AimValid = Locate(XrBindings.Aim, hand, aimSpaces[hand], baseSpace, time, out s.AimPosition, out s.AimRotation);
            bool grip = Locate(XrBindings.Grip, hand, gripSpaces[hand], baseSpace, time, out s.GripPosition, out s.GripRotation);
            if (s.AimValid) s.Actions |= HandActions.Aim;
            if (grip) s.Actions |= HandActions.Grip;
            s.Select = Float(XrBindings.Select, hand, HandActions.Select, ref s.Actions);
            s.Squeeze = Float(XrBindings.Squeeze, hand, HandActions.Squeeze, ref s.Actions);
            s.Confirm = Float(XrBindings.Confirm, hand, HandActions.Confirm, ref s.Actions);
            s.Back = Float(XrBindings.Back, hand, HandActions.Back, ref s.Actions);
            s.StickClick = Float(XrBindings.StickClick, hand, HandActions.StickClick, ref s.Actions);
            var unused = HandActions.None;
            s.TriggerTouched = Float(XrBindings.TriggerTouch, hand, HandActions.None, ref unused) > .5f;
            s.Touch = current[hand] == XrBindings.Touch;
            s.Active = (s.Actions & HandActions.Select) != 0;
            s.GripValid = s.Can(HandActions.Grip | HandActions.Squeeze);
            var q = Query(XrBindings.Stick, hand);
            var v = new XrActionStateVector2f { Type = XrT.ActionStateVector2f };
            if (api.GetActionStateVector2f(session, &q, &v) == XrResults.Success && v.IsActive != 0 &&
                Math.Abs(v.X) <= 1 && Math.Abs(v.Y) <= 1)
            {
                s.Actions |= HandActions.Stick;
                s.StickX = v.X;
                s.StickY = v.Y;
            }
            return s;
        }

        XrActionStateGetInfo Query(string action, int hand) => new XrActionStateGetInfo
        {
            Type = XrT.ActionStateGetInfo, Action = actions[action], SubactionPath = hands[hand]
        };

        float Float(string action, int hand, HandActions bit, ref HandActions mask)
        {
            var q = Query(action, hand);
            var v = new XrActionStateFloat { Type = XrT.ActionStateFloat };
            if (api.GetActionStateFloat(session, &q, &v) != XrResults.Success || v.IsActive == 0 ||
                !(v.CurrentState >= 0 && v.CurrentState <= 1)) return 0;
            mask |= bit;
            return v.CurrentState;
        }

        // The runtime's result, or null when nothing was sent.
        public int? Buzz(int hand, float seconds, float amplitude)
        {
            if (!Ready || api.ApplyHapticFeedback == null || !(seconds > 0) || !(amplitude > 0)) return null;
            var info = new XrHapticActionInfo { Type = XrT.HapticActionInfo, Action = actions[XrBindings.Buzz], SubactionPath = hands[hand] };
            var pulse = new XrHapticVibration { Type = XrT.HapticVibration, Duration = (long)(seconds*1e9), Amplitude = Math.Min(1,amplitude) };
            return api.ApplyHapticFeedback(session, &info, &pulse);
        }

        public const ulong ValidPose = XrT.LocationOrientationValid | XrT.LocationPositionValid;
        public const ulong TrackedPose = ValidPose | XrT.LocationOrientationTracked | XrT.LocationPositionTracked;

        bool Locate(string action, int hand, ulong space, ulong baseSpace, long time, out Vec3 position, out Quat rotation)
        {
            position = Vec3.Zero;
            rotation = Quat.Identity;
            var q = Query(action, hand);
            var state = new XrActionStatePose { Type = XrT.ActionStatePose };
            if (api.GetActionStatePose(session, &q, &state) != XrResults.Success || state.IsActive == 0) return false;
            var loc = new XrSpaceLocation { Type = XrT.SpaceLocation };
            if (api.LocateSpace(space, baseSpace, time, &loc) != XrResults.Success ||
                (loc.LocationFlags & TrackedPose) != TrackedPose) return false;
            position = XrSpace.ToUnity(loc.Pose.Px, loc.Pose.Py, loc.Pose.Pz);
            rotation = XrSpace.ToUnity(loc.Pose.Qx, loc.Pose.Qy, loc.Pose.Qz, loc.Pose.Qw);
            float norm = rotation.X * rotation.X + rotation.Y * rotation.Y + rotation.Z * rotation.Z + rotation.W * rotation.W;
            return Vec3.Dot(position, position) < float.PositiveInfinity && norm > 0 && norm < float.PositiveInfinity;
        }
    }
}
