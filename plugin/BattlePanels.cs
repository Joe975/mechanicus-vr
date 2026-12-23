using System;
using BepInEx.Configuration;
using MechanicusVr.Core;

namespace MechanicusVr
{
    internal sealed class BattlePanels
    {
        readonly Plugin plugin;
        readonly ConfigEntry<bool> enabled;
        readonly ConfigEntry<float> homeX, homeY;
        readonly ConfigEntry<float> detailLift;
        public Vec3? HoverPoint;
        readonly ConfigEntry<string> saved;
        readonly ConfigEntry<float> min, max, reach, span, tab, hold, moveHold, resources, cognition, end, dialogue;
        readonly BattleLayout layout = new BattleLayout();
        public readonly PanelGrab Grab = new PanelGrab();
        int room;
        PanelPose seat;
        readonly ConfigEntry<bool> console, grouped;
        readonly ConfigEntry<float> barTab;
        readonly ConfigEntry<float> consoleX, consoleY, consoleZ, consoleTilt, consoleSize;
        string loaded;
        const string Section = "BattlePanels";

        public BattlePanels(Plugin plugin, ConfigFile cfg)
        {
            this.plugin = plugin;
            enabled = cfg.Bind(Section,"Enabled",true,"Split the anchored battle HUD into adjustable panels.");
            saved = cfg.Bind(Section,"Layout","","Saved battle panel positions. Clear for defaults.");
            ConfigEntry<float> Setting(string key,float value,float low,float high,string note) =>
                cfg.Bind(Section,key,value,new ConfigDescription(note,new AcceptableValueRange<float>(low,high)));
            min = Setting("MinimumScale",.4f,.1f,1,"Smallest panel relative to the HUD.");
            max = Setting("MaximumScale",3,1,8,"Largest panel relative to the HUD.");
            reach = Setting("Reach",5,.5f,20,"Maximum saved distance in metres.");
            span = Setting("GripSpan",.06f,.01f,.5f,"Minimum starting distance between grips in metres.");
            tab = Setting("TabWidth",.085f,.025f,.25f,"Handle width in metres.");
            hold = Setting("ResetHold",.9f,.2f,4,"Seconds to hold the trigger to restore all panels.");
            moveHold = Setting("TriggerMoveHold",.3f,.1f,2,"Seconds to hold the trigger on a tab before it moves the panel. A shorter pull changes the pin.");
            const string x = "Default horizontal centre as a fraction of the battle HUD width.";
            resources = Setting("ResourcesX",.16f,0,1,x);
            cognition = Setting("CognitionX",.16f,0,1,x);
            end = Setting("EndTurnX",.84f,0,1,x);
            dialogue = Setting("DialogueX",.78f,0,1,x);
            homeX = Setting("ResetAcross",.5f,0,1,"Reset centre from left as a fraction of HUD width.");
            homeY = Setting("ResetAbove",.1f,-1,1,"Reset centre above the unmoved HUD as a fraction of its height.");
            barTab = Setting("BarTab",.027f,-.1f,.3f,"Handle below the bottom bar's middle as a fraction of HUD height.");
            grouped = cfg.Bind(Section,"Group",true,"Keep the bottom bar and the top of the HUD as two pieces. Off gives every part its own tab.");
            console = cfg.Bind("Console","Enabled",true,"Put the acting character's weapons and skills on a console within reach, with keys to push by hand.");
            ConfigEntry<float> Near(string key,float value,float low,float high,string note) =>
                cfg.Bind("Console",key,value,new ConfigDescription(note,new AcceptableValueRange<float>(low,high)));
            consoleX = Near("X",-.02f,-1,1,"Console position right of the seat in metres, until it is moved by its tab.");
            consoleY = Near("Y",-.43f,-1,.5f,"Console height from the seated eyes in metres.");
            consoleZ = Near("Z",.30f,.1f,1.2f,"Console distance ahead of the seat in metres.");
            consoleTilt = Near("Tilt",45,0,90,"Console slope in degrees. Zero lies flat, 90 stands upright.");
            consoleSize = Near("Size",1.3f,.5f,2.5f,"Console size relative to the HUD.");
            detailLift = Setting("DetailLift",.10f,0,.5f,"Lift above the unit's damage line or a confirmed hover point in metres.");
        }

        public bool Enabled => enabled.Value;
        public float TabWidth => tab.Value;
        public float BarTab => barTab.Value;
        public bool Grouped => grouped.Value;
        public PanelPart GroupOf(PanelPart part) => BattleLayout.GroupOf(part,Weapons,grouped.Value);
        // Nothing moved, nothing to reset.
        public bool CanReset => !grouped.Value || layout.AnyEdited(Weapons,true);
        // The main panel, where the player left it.
        public Surface Main(Surface native)
        {
            if (!enabled.Value || !grouped.Value) return native;
            var p = Resolve(PanelPart.Status,new PanelPose(native.Center,native.Rotation));
            return new Surface(p.Position,p.Rotation,native.Width*p.Scale,native.W,native.H);
        }
        public PanelPart Weapons => console.Value ? PanelPart.Console : PanelPart.Skills;
        public float Hold => hold.Value;
        public float MoveHold => moveHold.Value;
        public Vec3 Home(Surface panel) => panel.At(homeX.Value,1+homeY.Value);

        public void Frame(PanelPose seat, PanelPose view, SeatedRig rig)
        {
            this.seat = seat;
            layout.Frame(seat,view,rig.WorldFrame);
            if (room != rig.Placement)
            {
                room = rig.Placement;
                layout.NewRoom();
                Grab.Cancel();
            }
            layout.MinScale = min.Value;
            layout.MaxScale = max.Value;
            layout.Reach = reach.Value;
            if (loaded == saved.Value) return;
            loaded = saved.Value;
            if (!layout.Load(loaded)) plugin.Log.LogWarning("Some saved battle panel positions are invalid and were skipped");
        }

        public PanelPose Initial(PanelPart part, Surface hud, float x, float y, float height)
        {
            if (part == PanelPart.Console)
                return WeaponConsole.Place(seat,consoleX.Value,consoleY.Value,consoleZ.Value,consoleTilt.Value,consoleSize.Value);
            if (part == PanelPart.Details && HoverPoint.HasValue)
                return new PanelPose(HoverPoint.Value + hud.Rotation*Vec3.Up*(detailLift.Value+height*.5f),hud.Rotation);
            float u = part == PanelPart.Resources ? resources.Value :
                part == PanelPart.Cognition ? cognition.Value : part == PanelPart.EndTurn ? end.Value :
                part == PanelPart.Dialogue ? dialogue.Value : x/hud.W;
            return new PanelPose(hud.At(u,1-y/hud.H),hud.Rotation);
        }

        public PanelPose Resolve(PanelPart key, PanelPose initial) =>
            Grab.Part == key ? Grab.Pose : layout.Resolve(key,initial);

        public void Move(PanelPose grip, bool both, float distance) =>
            Grab.Move(grip,both,distance,span.Value,min.Value,max.Value);

        public Pin Mode(PanelPart key) => layout.Mode(key);
        public float DetailLift => detailLift.Value;
        public bool Automatic(PanelPart key) =>
            (key == PanelPart.Move || key == PanelPart.Details) && !layout.Edited(key);

        public void Store(PanelPart key, PanelPose pose, bool cycle)
        {
            Pin mode = Mode(key);
            if (cycle) mode = mode == Pin.Seat ? Pin.World : mode == Pin.World ? Pin.View : Pin.Seat;
            if (layout.Store(key,mode,pose)) Save();
            else plugin.Log.LogWarning("Battle panel out of range, restoring previous position");
        }

        public void Reset() { layout.Reset(); Save(); }

        void Save()
        {
            try { saved.Value = loaded = layout.Save(); }
            catch (Exception e) { plugin.Log.LogWarning("Cannot save battle panels: " + e.Message); }
        }
    }
}
