using System.Collections.Generic;

namespace MechanicusVr.Core
{
    // The mod's OpenXR actions and the bindings it suggests per controller (CONTROLS.md).
    // Pure data so the mapping is tested without a runtime. Index: "A/X" is the lower face
    // button (a), "B/Y" the upper (b), grip is the squeeze value. Touch: the left hand has X/Y.
    public enum XrActionKind { Boolean = 1, Float = 2, Vector2 = 3, Pose = 4, Vibration = 100 }

    public sealed class XrActionDef
    {
        public readonly string Name, Label;
        public readonly XrActionKind Kind;
        public XrActionDef(string name, string label, XrActionKind kind) { Name = name; Label = label; Kind = kind; }
    }

    public sealed class XrBinding
    {
        public readonly string Action, Path;
        public readonly bool Optional; // nothing but the drawn hand depends on it
        public XrBinding(string action, string path, bool optional = false) { Action = action; Path = path; Optional = optional; }
        public override string ToString() => Action + " -> " + Path;
    }

    public static class XrBindings
    {
        public const string ActionSet = "tabletop", ActionSetLabel = "Tabletop";
        public const string Index = "/interaction_profiles/valve/index_controller";
        public const string Touch = "/interaction_profiles/oculus/touch_controller";
        public static readonly string[] Hands = { "/user/hand/left", "/user/hand/right" };

        // Names are OpenXR action names: lower case, digits, '-', '_' and '.' only.
        public const string Aim = "aim", Grip = "grip", Select = "select", Squeeze = "squeeze",
            Confirm = "confirm", Back = "back", Stick = "stick", StickClick = "stick_click", Buzz = "buzz",
            TriggerTouch = "trigger_touch";

        public static readonly XrActionDef[] Actions =
        {
            new XrActionDef(Aim, "Laser pose", XrActionKind.Pose),
            new XrActionDef(Grip, "Hand pose", XrActionKind.Pose),
            new XrActionDef(Select, "Select and click (trigger)", XrActionKind.Float),
            new XrActionDef(Squeeze, "Grab the table (grip)", XrActionKind.Float),
            new XrActionDef(Confirm, "Confirm move or skill (A/X)", XrActionKind.Float),
            new XrActionDef(Back, "Back, hold to recentre (B/Y)", XrActionKind.Float),
            new XrActionDef(Stick, "Travel and turn (thumbstick)", XrActionKind.Vector2),
            new XrActionDef(StickClick, "Clear HUD (left) or tactical overview (right)", XrActionKind.Float),
            new XrActionDef(TriggerTouch, "Finger resting on the trigger", XrActionKind.Float),
            new XrActionDef(Buzz, "Console key feedback", XrActionKind.Vibration),
        };

        public static readonly string[] Profiles = { Index, Touch };

        public static List<XrBinding> For(string profile)
        {
            var list = new List<XrBinding>();
            bool index = profile == Index, touch = profile == Touch;
            if (!index && !touch) return list;
            for (int hand = 0; hand < 2; hand++)
            {
                string root = Hands[hand] + "/input/";
                bool touchLeft = touch && hand == 0;
                list.Add(new XrBinding(Aim, root + "aim/pose"));
                list.Add(new XrBinding(Grip, root + "grip/pose"));
                list.Add(new XrBinding(Select, root + "trigger/value"));
                list.Add(new XrBinding(Squeeze, root + "squeeze/value"));
                // Lower face button confirms, upper backs out. Booleans bind to float actions
                // as 0/1 (OpenXR 1.0 section 11.4), which keeps one read path for everything.
                list.Add(new XrBinding(Confirm, root + (touchLeft ? "x" : "a") + "/click"));
                list.Add(new XrBinding(Back, root + (touchLeft ? "y" : "b") + "/click"));
                list.Add(new XrBinding(Stick, root + "thumbstick"));
                list.Add(new XrBinding(StickClick, root + "thumbstick/click"));
                // Index and Touch controllers both sense a finger resting on the trigger.
                list.Add(new XrBinding(TriggerTouch, root + "trigger/touch", true));
                list.Add(new XrBinding(Buzz, Hands[hand] + "/output/haptic"));
            }
            return list;
        }
    }
}
