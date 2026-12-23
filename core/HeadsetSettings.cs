using System;
using System.Globalization;

namespace MechanicusVr.Core
{
    internal enum GuideAction
    {
        None, Close, Settings, Discard, Save, Undo,
        View, Controls, Hud, Hands, Flat, Seated, Steep, Raised,
        Less0, More0, Less1, More1, Less2, More2, Less3, More3, Less4, More4
    }

    internal sealed class HeadsetSettings
    {
        internal sealed class Option
        {
            public readonly string Section, Key, Label, Unit;
            public readonly int Factor, Step, Min, Max;
            public bool Toggle => Step == 0;
            public bool Layout => Key == "Layout";
            public Option(string path, string label, string unit = "", int factor = 1,
                int step = 0, int min = 0, int max = 0)
            {
                var names = path.Split('.');
                Section = names[0]; Key = names[1]; Label = label; Unit = unit;
                Factor = factor; Step = step; Min = min; Max = max;
            }

            public string Format(object value)
            {
                if (Layout) return (string)value == "" ? "Default" : "Custom";
                if (Toggle) return (bool)value ? "On" : "Off";
                float amount = (float)value;
                if (Key == "UnitsPerMetre")
                    return amount > 0 ? Math.Round(1050 / amount).ToString(CultureInfo.InvariantCulture)+" pct" : "Auto";
                return Math.Round(amount * Factor).ToString(CultureInfo.InvariantCulture)+Unit;
            }

            public object Change(object value, int direction)
            {
                if (Toggle) return !(bool)value;
                float amount = (float)value;
                if (Key == "UnitsPerMetre")
                {
                    // A larger miniature means fewer game units in a real metre.
                    float percent = amount > 0 ? 1050 / amount : 100;
                    return 1050f / Clamp(percent + direction * Step);
                }
                return Clamp(amount * Factor + direction * Step) / (float)Factor;
            }

            int Clamp(float value) => (int)Math.Max(Min, Math.Min(Max, Math.Round(value)));
        }

        public const int Rows = 5;
        public static readonly Option[] Options = {
            new Option("Seated.InclineDegrees","Table tilt"," deg",1,5,0,55),
            new Option("Seated.HeightMetres","Below eyes"," cm",100,5,20,90),
            new Option("Seated.ForwardMetres","Reach"," cm",100,5,30,130),
            new Option("Stereo.UnitsPerMetre","Piece size","",1,10,50,200),
            new Option("Seated.TravelMetresPerSecond","Travel speed"," cm s",100,10,0,200),

            new Option("Panel.AimSmoothingMs","Laser smoothing"," ms",1,5,0,100),
            new Option("BoardAim.WholeTile","Aim at tile"),
            new Option("Seated.SmoothTurn","Smooth turn"),
            new Option("Seated.SnapDegrees","Snap angle"," deg",1,5,5,90),
            new Option("Seated.TurnDegreesPerSecond","Smooth speed"," deg s",1,15,15,180),

            new Option("Panel.AnchorScale","Label size"," pct",100,10,40,200),
            new Option("Panel.HudWidth","HUD width"," cm",100,10,70,250),
            new Option("Panel.ActiveUnit","Turn marker"),
            new Option("BattlePanels.Enabled","Split panels"),
            new Option("BattlePanels.Layout","Panel positions"),

            new Option("Hands.Visible","Show hands"),
            new Option("Hands.Pickup","Grip to inspect"),
            new Option("Hands.MoveOnRelease","Drop to move"),
            new Option("Panel.AimCue","Button hints"),
            new Option("Panel.SpotRadius","Laser dot"," mm",1000,1,1,20),

            // No row of their own. The seat presets set them.
            new Option("Panel.HudPitch","HUD angle"," deg",1,5,-30,65),
            new Option("Panel.HudDistance","HUD distance"," cm",100,5,30,300)
        };
        const int HudPitch = 20, HudDistance = 21;

        public GuideAction Page { get; private set; } = GuideAction.View;
        public string Error;
        readonly object[] before = new object[Options.Length], draft = new object[Options.Length];
        readonly string[] labels = new string[Options.Length];
        int Index(int row) => (Page - GuideAction.View) * Rows + row;
        public Option Row(int row) => Options[Index(row)];
        public string Label(int row) => labels[Index(row)];
        public bool Changed(int row) => Dirty(Index(row));
        bool Dirty(int i) => !Equals(before[i],draft[i]);
        public bool Modified
        {
            get
            {
                for (int i=0;i<Options.Length;i++) if (Dirty(i)) return true;
                return false;
            }
        }
        public float Tilt => (float)draft[0];
        public float Drop => (float)draft[1];
        public float Reach => (float)draft[2];
        public float Scale => (float)draft[3];
        public float Smoothing => (float)draft[5];
        public float LabelSize => (float)draft[10];
        public float Dot => (float)draft[19];

        public HeadsetSettings(Func<Option, object> read)
        {
            for (int i=0;i<Options.Length;i++) Set(i,before[i]=read(Options[i]));
        }

        void Set(int i, object value)
        {
            draft[i] = value;
            labels[i] = Options[i].Format(value);
        }

        public void Edit(GuideAction action)
        {
            if (action >= GuideAction.View && action <= GuideAction.Hands) Page = action;
            else if (action == GuideAction.Undo)
            {
                for (int i=0;i<Options.Length;i++) Set(i,before[i]);
                Error = null;
            }
            else if (Page == GuideAction.View && action >= GuideAction.Flat && action <= GuideAction.Raised)
            {
                // Raised lifts the HUD clear of the board and puts it further away,
                // so its corners still fit in both eyes.
                bool raised = action == GuideAction.Raised;
                Set(0,action == GuideAction.Flat ? 0f : action == GuideAction.Steep ? 45f : 25f);
                Set(1,raised ? .61f : .45f); Set(2,raised ? .63f : .70f); Set(3,10.5f);
                Set(HudPitch,raised ? 0f : 19f); Set(HudDistance,raised ? 1.2f : .96f);
            }
            else if (action >= GuideAction.Less0 && action <= GuideAction.More4)
            {
                int offset = action - GuideAction.Less0, i = Index(offset/2);
                var option = Options[i];
                if (option.Layout) Set(i,Dirty(i) ? before[i] : "");
                else Set(i,option.Change(draft[i],offset%2 == 0 ? -1 : 1));
            }
        }

        // Never replace unrelated live settings. Refuse a stale edit before writing any value.
        public bool Commit(Func<Option,object> read, Action<Option,object> write, Action save)
        {
            for (int i=0;i<Options.Length;i++)
                if (Dirty(i) && !Equals(before[i],read(Options[i])))
                {
                    Error = "Config changed   Reopen settings";
                    return false;
                }
            int last = -1;
            try
            {
                for (int i=0;i<Options.Length;i++)
                    if (Dirty(i)) { last = i; write(Options[i],draft[i]); }
                if (last >= 0) save();
                return true;
            }
            catch
            {
                for (int i=last;i>=0;i--) if (Dirty(i)) write(Options[i],before[i]);
                throw;
            }
        }

        // The draw and hit passes share geometry, including single wide toggle targets.
        public GuideRect Button(GuideLayout g, GuideAction a)
        {
            switch (a)
            {
                case GuideAction.Discard: return g.Rect(750,50,202,68);
                case GuideAction.Save: return g.Rect(974,50,226,68);
                case GuideAction.Undo: return g.Rect(80,584,258,70);
            }
            if (a >= GuideAction.View && a <= GuideAction.Hands)
                return g.Rect(80+284*(a-GuideAction.View),142,268,65);
            if (a >= GuideAction.Flat && a <= GuideAction.Raised)
                return Page == GuideAction.View ? g.Rect(80,340+60*(a-GuideAction.Flat),258,52) : default;
            if (a < GuideAction.Less0 || a > GuideAction.More4) return default;
            int offset = a-GuideAction.Less0, row = offset/2, y = 233+87*row;
            if (Row(row).Toggle) return offset%2 == 0 ? default : g.Rect(855,y,345,70);
            return g.Rect(offset%2 == 0 ? 855 : 1105,y,95,70);
        }

        public GuideAction Hit(GuideLayout layout, int x, int y)
        {
            for (var a=GuideAction.Discard;a<=GuideAction.More4;a++)
                if (Button(layout,a).Contains(x,y)) return a;
            return GuideAction.None;
        }
    }
}
