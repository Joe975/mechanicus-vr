using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MechanicusVr
{
    // The renderer and both controller paths share surfaces in LOCAL tracking metres.
    internal sealed partial class VrSurface
    {
        readonly Plugin plugin;
        readonly SeatedRig rig;
        readonly LaserMouse mouse;
        readonly OverviewRotate overviewRotate;
        readonly AnchoredHud anchored;
        readonly BoardAim boardAim;
        Vec3 renderHead;
        Beam anchorPress;
        NoosphereHold noosphere;
        readonly ConfigEntry<float> triggerRelease;
        readonly ConfigEntry<float> distance, width, pitch, hudPitch, hudDistance, hudWidth, thickness, dot, deadZone, rescue;
        readonly ConfigEntry<bool> showHud, flipHud;
        readonly TableEdgePan edge = new TableEdgePan();
        readonly PanelHover panelHover = new PanelHover();
        readonly ConfigEntry<float> hoverDistance, hoverJitter;
        readonly ConfigEntry<bool> edgeEnabled;
        readonly ConfigEntry<float> edgePress, edgeStick;
        MonoBehaviour grid;
        Camera[] eyeCameras;
        bool panelRequested;
        readonly HoldToConfirm endTurn = new HoldToConfirm();
        readonly ClearAim clearAim = new ClearAim();
        bool HudVisible => showHud.Value && !clearAim.Hidden;

        public void UpdateAim(bool enabled, bool toggle, bool down)
        {
            bool wasHidden = clearAim.Hidden;
            clearAim.Update(enabled && Table, plugin.LiveContext, toggle, down);
            if (wasHidden != clearAim.Hidden)
                plugin.Records.Write(new JsonLine().Str("kind","clear-aim").Bool("hidden",clearAim.Hidden));
        }
        readonly UiRaycastQuery raycasts = new UiRaycastQuery();
        readonly ConfigEntry<bool> reuseRaycastData;
        readonly HandSample[] hands = new HandSample[2];
        readonly Beam[] beam = new Beam[2];
        int owner = 1;
        bool active, recenter, placed, pressed, dispatched;
        Vec3 seat, offset, gripStart;
        int gripMask;
        float size = 1, span;
        Quat yaw;
        Surface panel;
        Camera camera;
        float ground;
        public bool Table => camera != null;
        public bool Overview { get; private set; }

        struct Beam
        {
            public bool Visible, Valid, EndTurn, Floor, Hud;
            public Vec3 World, Pixel;
            public int X,Y,Anchor;
            public Vec3 Start,End;
            public string Target;
        }

        public VrSurface(Plugin plugin, ConfigFile config, SeatedRig rig)
        {
            this.plugin = plugin;
            this.rig = rig;
            reuseRaycastData = config.Bind("Controls", "ReuseRaycastData", false,
                "Reuse pointer data for UI hit tests. Always raycast again for each hand and pixel.");
            mouse = new LaserMouse(plugin,config);
            overviewRotate = new OverviewRotate(plugin,config);
            InitKeyboard(config);
            InitGuide(config);
            anchored = new AnchoredHud(plugin,config,rig);
            boardAim = new BoardAim(plugin,config,Occupied);
            edgeEnabled = config.Bind("EdgePan","Enabled",true,"Dwell on an offscreen battle tile to pan the desktop using cursor hover.");
            config.TryGetEntry("Controls","PressThreshold",out edgePress);
            config.TryGetEntry("Controls","ReleaseThreshold",out triggerRelease);
            config.TryGetEntry("Seated","DeadZone",out edgeStick);
            void Edge(string name, float value, float min, float max, string help, Action<float> apply)
            {
                var e = config.Bind("EdgePan", name, value, new ConfigDescription(help, new AcceptableValueRange<float>(min,max)));
                void Set() => apply(float.IsNaN(e.Value) ? value : e.Value);
                e.SettingChanged += (sender,args) => Set();
                Set();
            }
            Edge(nameof(edge.Dwell),edge.Dwell,.05f,2,"Seconds to hold a steady aim before panning.",v=>edge.Dwell=v);
            Edge(nameof(edge.MotionDegrees),edge.MotionDegrees,.5f,45,"Deliberate aim change to arm panning.",v=>edge.MotionDegrees=v);
            Edge(nameof(edge.DriftMetres),edge.DriftMetres,.005f,.2f,"Allowed drift at the tile, in tracking metres.",v=>edge.DriftMetres=v);
            Edge(nameof(edge.ReachMetres),edge.ReachMetres,.25f,5,"Maximum laser reach to pan.",v=>edge.ReachMetres=v);
            Edge(nameof(edge.MaxUpDegrees),edge.MaxUpDegrees,0,60,"Maximum upward aim on an inclined table.",v=>edge.MaxUpDegrees=v);
            Edge(nameof(edge.MaxDownDegrees),edge.MaxDownDegrees,0,85,"Maximum downward aim.",v=>edge.MaxDownDegrees=v);
            Edge(nameof(edge.Stall),edge.Stall,.1f,2,"Seconds without progress or fresh movement before stopping.",v=>edge.Stall=v);
            Edge(nameof(edge.Limit),edge.Limit,.2f,8,"Maximum seconds per pan.",v=>edge.Limit=v);
            Edge(nameof(edge.ProgressPixels),edge.ProgressPixels,1,100,"Required progress in client pixels per stall interval.",v=>edge.ProgressPixels=v);
            Edge(nameof(edge.Inset),edge.Inset,1,20,"Edge hover inset in client pixels.",v=>edge.Inset=v);
            Edge(nameof(edge.Margin),edge.Margin,21,250,"Stop this far inside the desktop in pixels.",v=>edge.Margin=v);
            Edge(nameof(edge.VerticalLane),edge.VerticalLane,.05f,.95f,"Fraction of client width for up/down hover.",v=>edge.VerticalLane=v);
            ConfigEntry<float> Setting(string key, float initial, float low, float high, string description) =>
                config.Bind("Panel", key, initial, new ConfigDescription(description, new AcceptableValueRange<float>(low,high)));
            distance = Setting("Distance",1.15f,.35f,4,"Menu distance in metres.");
            width = Setting("Width",1.68f,.25f,5,"Menu width in metres.");
            pitch = Setting("Pitch",8,-30,60,"Menu centre below seated horizon, degrees.");
            hudDistance = Setting("HudDistance",.66f,.3f,3,"HUD distance in metres.");
            hudWidth = Setting("HudWidth",1.04f,.25f,4,"HUD width in metres.");
            hudPitch = Setting("HudPitch",25,-30,65,"HUD centre below seated horizon, degrees.");
            thickness = Setting("LaserRadius",.001f,.0001f,.01f,"Laser radius in metres.");
            dot = Setting("SpotRadius",.006f,.001f,.03f,"Pointer spot radius in metres at one metre.");
            deadZone = Setting("ScrollDeadZone",.25f,0,.95f,"Right stick scroll dead zone.");
            hoverDistance = Setting("HoverTransferPixels",32,0,512,
                "Shift menu hover to the other laser after it moves this many pixels while the current laser rests. Zero disables.");
            hoverJitter = Setting("HoverJitterPixels",8,0,256,
                "Maximum motion of a resting menu laser, in pixels.");
            rescue = Setting("RecenterDistance",.8f,.1f,5,"Re-seat when the headset moves this far from calibration, metres.");
            showHud = config.Bind("Panel","Hud",true,"Draw the game's UI cameras on a transparent panel in battle.");
            flipHud = config.Bind("Panel","FlipHud",false,"Invert the HUD vertically for renderers that require it.");
        }

        public static Vector3 V(Vec3 v) => new Vector3(v.X,v.Y,v.Z);
        public static Quaternion Q(Quat q) => new Quaternion(q.X,q.Y,q.Z,q.W);
        static Vec3 C(Vector3 v) => new Vec3(v.x,v.y,v.z);
        static Vector3 Invalid => new Vector3(float.NaN,float.NaN,float.NaN);

        public void Place(Camera source, Vec3 head, Quat rotation, float dt, float scale)
        {
            bool centre = !placed || recenter || (head-seat).Length > rescue.Value;
            if (centre)
            {
                var f = rotation * Vec3.Forward;
                yaw = Quat.AxisAngle(Vec3.Up,(float)Math.Atan2(f.X,f.Z));
                seat = head;
                offset = Vec3.Zero;
                size = 1;
                placed = true;
                gripMask = 0;
                rig.Reset();
                plugin.Records.Write(new JsonLine().Str("kind","seat").Str("head",head.ToString()).Str("forward",f.ToString()));
            }
            recenter = false;
            if (centre || camera != source)
            {
                edge.Reset();
                grid = null;
            }
            camera = source;
            renderHead = head;
            if (Table)
            {
                var p = source.transform.parent;
                while (p != null && p.name != "Pivot") p = p.parent;
                ground = p != null ? p.position.y : 0;
                rig.Update(source,scale,V(head),Q(rotation),hands,active,centre,dt);
            }
            float tilt = Table ? hudPitch.Value : pitch.Value;
            var q = yaw * Quat.AxisAngle(Vec3.Right,tilt*Mathf.Deg2Rad);
            panel = new Surface(seat + q * Vec3.Forward * (Table ? hudDistance.Value : distance.Value) +
                (Table ? Vec3.Zero : offset), q, Table ? hudWidth.Value : width.Value * size, Screen.width,Screen.height);
        }

        public Vector3 PanelTarget(int x,int y)
        {
            // A script can aim at transparent HUD space. Disarm until the
            // controller moves again, even if the panel has no handler there.
            panelRequested = true;
            if (!placed) return Invalid;
            if (Table && anchored.Quads.Count > 0)
            {
                var target = UiTarget(x,y,out _,out var label);
                if (label != null) return target != null ? V(label.Pixel(x,y)) : Invalid;
            }
            return V(panel.Pixel(x,y));
        }

        // Back-project a desktop position to the board for the test controller. The controller
        // only emits a pose. The forward path below has no knowledge of requested pixels.
        public Vector3 WorldTarget(int x,int y)
        {
            if (!Table) return Invalid;
            if (boardAim.Enabled)
                return boardAim.TryTarget(camera, x, y, out var world) ? rig.ToLocal(world) : Invalid;
            Ray ray = camera.ScreenPointToRay(new Vector3(x+.5f, Screen.height-y-.5f, 0));
            var floor = new Plane(Vector3.up,new Vector3(0,ground,0));
            return floor.Raycast(ray,out var t) ? rig.ToLocal(ray.GetPoint(t)) : Invalid;
        }

        // Even a blocked anchored button must not turn into a click on the board.
        bool Occupied(int x, int y) => UiTarget(x,y,out _,out var label) != null || label != null;

        readonly List<MonoBehaviour> hoverParents = new List<MonoBehaviour>();

        GameObject HoverOwner(RaycastResult hit)
        {
            // Unity sends enter/exit up the first hit's entire parent chain.
            // Portrait health text and armour icons can be children of the handler.
            hit.gameObject.GetComponentsInParent(false, hoverParents);
            try
            {
                foreach (var component in hoverParents)
                {
                    if (!component || !(component is IPointerEnterHandler) || !(component is IPointerExitHandler)) continue;
                    var type = component.GetType();
                    if (HudHover.Accept(plugin.Build, type.Assembly.GetName().Name, type.FullName,
                        hit.module is UnityEngine.UI.GraphicRaycaster, component.isActiveAndEnabled))
                        return component.gameObject;
                }
                return null;
            }
            finally { hoverParents.Clear(); }
        }

        string UiTarget(int x, int y, out bool guarded, out HudQuad label) =>
            UiTarget(x, y, out guarded, out label, out _);

        string UiTarget(int x, int y, out bool guarded, out HudQuad label, out bool hoverOnly)
        {
            hoverOnly = false;
            label = null;
            guarded = false;
            var es = EventSystem.current;
            if (es == null) return null;
            var hits = raycasts.Query(es, x+.5f, Screen.height-y-.5f, reuseRaycastData.Value);
            for (int i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                if (hit.gameObject == null) continue;
                var go = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit.gameObject)
                    ?? ExecuteEvents.GetEventHandler<IPointerDownHandler>(hit.gameObject)
                    ?? ExecuteEvents.GetEventHandler<IDragHandler>(hit.gameObject);
                if (i == 0 && go == null)
                {
                    go = HoverOwner(hit);
                    hoverOnly = go != null;
                }
                if (go != null)
                {
                    label = anchored.Owner(go.transform);
                    if (label != null)
                    {
                        var button = go.GetComponent<UnityEngine.UI.Selectable>();
                        if (!label.CanPick(x,y,hit.gameObject == hits[0].gameObject,
                            !button || (button.isActiveAndEnabled && button.IsInteractable()))) return null;
                    }
                    var path = Probe.PathOf(go.transform);
                    if (hoverOnly) return path;
                    bool? isDelay = null;
                    if (path.Contains("BtnDelayTurn"))
                        foreach (var component in go.GetComponents<MonoBehaviour>())
                            if (component != null && component.GetType().Name == "UIBtnDelay")
                                isDelay = Observe.Field(component,"isDelay") as bool?;
                    guarded = HoldToConfirm.Guards(path,isDelay);
                    return path;
                }
            }
            return null;
        }

        // End the ray at the HUD even when a press is denied. A neutral
        // sample uses the ordinary laser mouse path for native hover.
        bool CanPoint(HandSample hand, bool hoverOnly) => !hoverOnly ||
            (edgePress != null && triggerRelease != null &&
             HudHover.Neutral(hand.Select, hand.Confirm, new Thresholds(edgePress.Value, triggerRelease.Value)));

        Beam Cast(HandSample hand)
        {
            if (!hand.Active || !hand.AimValid || !placed) return new Beam();
            Vec3 origin = hand.AimPosition, dir = hand.AimRotation * Vec3.Forward;
            var b = new Beam { Start = origin, End = origin + dir, Visible = true };
            if (panel.Hit(origin,dir,out var x,out var y,out var end))
            {
                var target = UiTarget(x,y,out var guarded,out var label,out var hoverOnly);
                b.Hud = HudVisible && target != null && label == null;
                if (!Table || (HudVisible && target != null && label == null))
                {
                    b.X = x; b.Y = y; b.End = end; b.Valid = CanPoint(hand,hoverOnly);
                    b.Target = target ?? "screen";
                    b.EndTurn = guarded;
                    return b;
                }
            }
            if (!Table) return b;
            // Topmost physical label first. A crop is not a button: the actual
            // desktop raycast must resolve a handler belonging to this same root.
            for (int i = anchored.Quads.Count-1; HudVisible && i >= 0; i--)
            {
                var q = anchored.Quads[i];
                if (!q.Hit(origin,dir,out x,out y,out end)) continue;
                var target = UiTarget(x,y,out var guarded,out var label,out var hoverOnly);
                if (label != q) continue;
                if (target == null) return b;
                b.X = x; b.Y = y; b.End = end; b.Valid = CanPoint(hand,hoverOnly);
                b.Target = target; b.EndTurn = guarded; b.Anchor = q.Id; b.Hud = true;
                return b;
            }
            var ray = new Ray(rig.ToWorld(V(origin)),rig.ToWorldRotation(Q(hand.AimRotation))*Vector3.forward);
            if (boardAim.Enabled)
            {
                b.Valid = boardAim.TryProject(camera,ray,out var point,out b.X,out b.Y,out b.Floor);
                if (!b.Valid && !b.Floor) return b;
                b.End = C(rig.ToLocal(point));
                b.World = C(point);
                var p = camera.WorldToScreenPoint(point);
                b.Pixel = new Vec3(p.x,Screen.height-p.y,p.z);
                if (!b.Valid)
                {
                    // Keep an actual off-screen ground contact for dwell panning only.
                    // A rejected ray pair never falls through to the old plane.
                    b.X = Mathf.FloorToInt(p.x);
                    b.Y = Screen.height-1-Mathf.FloorToInt(p.y);
                }
                b.Target = "table";
                return b;
            }
            var floor = new Plane(Vector3.up,new Vector3(0,ground,0));
            if (!floor.Raycast(ray,out var t)) return b;
            var pt = ray.GetPoint(t);
            var screen = camera.WorldToScreenPoint(pt);
            b.X = Mathf.FloorToInt(screen.x); b.Y = Screen.height - 1 - Mathf.FloorToInt(screen.y);
            b.End = C(rig.ToLocal(pt));
            b.Floor = ray.direction.y < 0;
            b.World = C(pt);
            b.Pixel = new Vec3(b.X,b.Y,screen.z);
            b.Valid = screen.z > 0 && b.X >= 0 && b.X < Screen.width && b.Y >= 0 && b.Y < Screen.height
                && !Occupied(b.X,b.Y);
            b.Target = "table";
            return b;
        }

        // The two rendered eyes, not the narrower monitor frustum. Fail
        // closed if the eye pair or the ground-grid data is unavailable.
        bool InBothEyes(Vec3 point)
        {
            if (eyeCameras == null) eyeCameras = Observe.Field(plugin.Xr?.Stereo,"eyes") as Camera[];
            if (eyeCameras == null || eyeCameras.Length != 2) return false;
            foreach (var eye in eyeCameras)
                if (!eye || !TableEdgePan.InEye(C(eye.WorldToViewportPoint(V(point))))) return false;
            return true;
        }

        // As in GameObserver.Grid, inspect the ground grid (build 14431362).
        // Resolve the manager lazily. Scan the bounds once per deliberate
        // pan, never for ordinary hover. Floor picking ignores tile height.
        bool OnGrid(Vec3 world)
        {
            if (!grid)
                foreach (var component in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
                    if (component && component.GetType().Name == "GridManager" &&
                        component.GetType().Namespace?.StartsWith("Mechanicus.", StringComparison.Ordinal) == true)
                    { grid = component; break; }

            if (!grid || !(Observe.Field(grid,"grids") is System.Collections.IDictionary grids) ||
                !grids.Contains(0) || !(Observe.Field(grids[0],"allGridNodes") is Array nodes)) return false;

            string[] field = { "bounds" };
            foreach (var node in nodes)
                if (Observe.Field(node,field) is Bounds box && world.X >= box.min.x && world.X <= box.max.x &&
                    world.Z >= box.min.z && world.Z <= box.max.z) return true;
            return false;
        }

        bool EdgeHover(bool free, string context, float now)
        {
            var h = hands[owner];
            var b = beam[owner];
            bool hud = panelRequested || b.Hud;
            panelRequested = false;
            bool ready = free && edgeEnabled.Value && Table && !Overview && edgePress != null && edgeStick != null &&
                TableEdgePan.Available(h,hands[1-owner],edgePress.Value,edgeStick.Value) && mouse.CanEdgeHover;
            bool moving = edge.Driving;
            var pixel = b.Pixel;
            if (ready && moving)
            {
                var p = camera.WorldToScreenPoint(V(edge.World));
                pixel = new Vec3(p.x, Screen.height - p.y, p.z);
            }
            bool offscreen = !PointerCursor.Inside(b.X,b.Y,Screen.width,Screen.height);
            bool hover = edge.Update(new EdgeAim {
                Ready = ready, Hud = hud, Context = context, Hand = owner, Width = Screen.width, Height = Screen.height,
                Floor = b.Floor, LocalHit = b.End, WorldHit = b.World, Pixel = pixel,
                Direction = yaw.Inverse * (h.AimRotation * Vec3.Forward), Distance = (b.End-b.Start).Length,
                Visible = ready && b.Floor && (offscreen || moving) && InBothEyes(b.World)
            }, now);
            if (hover)
            {
                try
                {
                    if (!moving && !OnGrid(edge.World)) edge.Reset("outside grid");
                    else if (Occupied(edge.X,edge.Y)) edge.Reset("edge covered");
                }
                catch (Exception e)
                {
                    // A scene change can invalidate the grid or UI. Never leave
                    // an unchecked edge request armed on the next frame.
                    edge.Reset("target check failed");
                    plugin.Log.LogWarning("Edge pan cancelled: " + e.Message);
                }
            }
            if (moving != edge.Driving || (hover && !edge.Driving))
                plugin.Records.Write(new JsonLine().Str("kind","edge-pan").Str("context",context)
                    .Str("event",edge.Driving ? "start" : edge.Stop).Int("hand",owner)
                    .Int("x",edge.X).Int("y",edge.Y).Num("tileX",pixel.X).Num("tileY",pixel.Y));
            return edge.Driving;
        }

        void MovePanel(int mask)
        {
            if (mask != 0)
            {
                var a = hands[0].GripPosition;
                var b = hands[1].GripPosition;
                var pos = mask == 3 ? (a+b)*.5f : mask == 1 ? a : b;
                float separation = (a-b).Length;
                if (mask == gripMask)
                {
                    offset += pos-gripStart;
                    if (mask == 3 && span > .01f) size = Mathf.Clamp(size*separation/span,.3f,3);
                }
                gripStart = pos;
                span = separation;
            }
            gripMask = mask;
        }

        public void Input(HandSample[] samples, AnalogButton[] select, AnalogButton[] confirm, AnalogButton[] squeeze,
            bool back, bool centre, bool overview, bool enabled, string context, float now, bool guideToggle, bool rightClickHeld)
        {
            active = enabled;
            if (!enabled || Table || guideToggle || guide.Capturing || keyboardCaptured) panelHover.Reset();
            // The general recognizers correctly disarm on every context change.
            // Keep only the already posted button down during its own hold view.
            // Keep its pixel pinned and ignore all other controls until release.
            if (noosphere.Source != null)
            {
                if (pressed && dispatched && !back && !centre && !overview &&
                    noosphere.Keep(context, samples[noosphere.Hand],
                        new Thresholds(edgePress.Value,triggerRelease.Value).Sanitised.Release,
                        mouse.LeftHeld, UnityEngine.Input.GetMouseButton(0)))
                {
                    active = false;
                    Array.Clear(beam,0,2);
                    mouse.Tick(true,noosphere.X,noosphere.Y,true,false,0,noosphere.Source,now);
                    return;
                }
                if (context != noosphere.Source || !select[noosphere.Hand].Down)
                {
                    noosphere = default;
                    if (plugin.LiveContext.Contains("GameContextBattleControlMeNoosphere"))
                    {
                        ResetInput();
                        return;
                    }
                }
            }
            if (centre) recenter = true;
            if (KeyboardInput(samples, select, confirm, squeeze, back,
                centre || overview, enabled, context)) { ResetGuide("keyboard"); return; }
            if (GuideInput(samples, select, confirm, squeeze, guideToggle, back || centre, overview, enabled)) return;
            // A pause or settings layer still has a battle context underneath.
            // Do not change the view the player will resume into.
            if (enabled && overview && Surface.Table(plugin.LiveContext, Surface.Battle)) Overview = !Overview;
            for (int h=0;h<2;h++)
            {
                hands[h] = samples[h];
                beam[h] = enabled ? Cast(hands[h]) : new Beam();
            }
            int mask = (hands[0].GripValid && squeeze[0].Down ? 1 : 0) | (hands[1].GripValid && squeeze[1].Down ? 2 : 0);
            MovePanel(!Table && enabled ? mask : 0);
            bool moving = edge.Driving;
            bool free = enabled && !pressed && !back && !centre && !overview && mask == 0;
            for (int h=0;h<2;h++)
                free &= !select[h].Down && !confirm[h].Down && !squeeze[h].Down;
            bool turning = overviewRotate.Tick(Overview && !Table, free && mouse.CanEdgeHover, context, hands);
            bool hover = EdgeHover(free,context,now);
            if (panelHover.Transfer(free && !Table && beam[0].Valid && beam[1].Valid && mouse.CanTransfer,
                context,owner,beam[0].X,beam[0].Y,beam[1].X,beam[1].Y,hoverDistance.Value,hoverJitter.Value))
                owner = 1-owner;
            if (!pressed)
            {
                if (!edge.Pending && !beam[owner].Valid && beam[1-owner].Valid) owner = 1-owner;
                if (select[1-owner].Pressed || confirm[1-owner].Pressed) owner = 1-owner;
            }
            var b = beam[owner];
            bool down = (select[owner].Down || confirm[owner].Down) && enabled;
            // The edge is never a click target. Park for one frame on exit,
            // and require a fresh press once the actual tile is in reach.
            bool valid = enabled && b.Valid && mask == 0 && !centre && !overview && !hover && !moving;
            // Keep the raw press latched below even when denied. Sliding onto a
            // different control with A/X held must never synthesize a new click.
            bool unplug = confirm[owner].Down && ActionConfirm.Unplug(context,b.Target);
            if (confirm[owner].Down && (select[owner].Down ||
                (!unplug && !ActionConfirm.Allowed(plugin.LiveContext,b.Target))))
                valid = false;
            if (edgeEnabled.Value && b.Floor && !hover && !edge.AllowFloorHover(b.X,b.Y,Screen.width,Screen.height))
                valid = false;
            if (hover || moving || (b.Floor && !valid)) beam[owner].Valid = false;
            // PointerDelivery latches a pixel during its hover delay. Cancel the
            // pending press if that pixel stops belonging to the original button.
            if (anchorPress.Anchor != 0)
            {
                var target = UiTarget(anchorPress.X,anchorPress.Y,out _,out var label);
                if (!valid || label?.Id != anchorPress.Anchor || target != anchorPress.Target ||
                    b.Anchor != anchorPress.Anchor || b.Target != anchorPress.Target)
                {
                    valid = false;
                    anchorPress = default;
                }
            }
            if (down && !pressed)
            {
                dispatched = valid && !b.EndTurn;
                if (dispatched && select[owner].Down) noosphere.Begin(context,b.Target,owner,b.X,b.Y);
                anchorPress = valid && b.Anchor != 0 ? b : default;
                plugin.Records.Write(new JsonLine().Str("kind","laser").Int("hand",owner).Str("context",context)
                    .Int("x",b.X).Int("y",b.Y).Str("target",b.Target).Int("anchor",b.Anchor)
                    .Str("hitLocal",b.End.ToString()).Bool("valid",valid).Bool("guard",b.EndTurn));
            }
            endTurn.HoldSeconds = plugin.EndTurnHoldSeconds.Value;
            if (endTurn.Update(down,valid && b.EndTurn,pressed ? Time.unscaledDeltaTime : 0)) dispatched = true;
            if (!down || !valid) dispatched = false;
            pressed = down;
            float x = hands[1].StickX, y = hands[1].StickY;
            Stick.DeadZone(ref x,ref y,deadZone.Value);
            if (hover) mouse.Tick(true,edge.X,edge.Y,false,false,0,context,now);
            else mouse.Tick(valid || (enabled && back), valid ? b.X : Screen.width/2,valid ? b.Y : Screen.height/2, dispatched, back,
                !turning && !Table && hands[1].Active && hands[1].AimValid ? y : 0, context, now, b.Target, unplug);
            x = hands[0].StickX; y = hands[0].StickY;
            Stick.DeadZone(ref x,ref y,deadZone.Value);
            mouse.Pan(enabled && hands[0].Active && hands[0].AimValid && plugin.LiveContext.Contains("GameContextExplorationIdle"),
                x,y);
            mouse.Scan(context,overview,enabled && !back && !centre && mask == 0 && rightClickHeld);
        }

        public void ResetInput()
        {
            raycasts.Clear();
            ResetGuide("reset");
            ResetKeyboard();
            overviewRotate.Reset();
            noosphere = default;
            active = pressed = dispatched = false;
            clearAim.Reset();
            panelHover.Reset();
            anchorPress = default;
            gripMask = 0;
            endTurn.Update(false,false,0);
            Array.Clear(hands,0,2);
            Array.Clear(beam,0,2);
            edge.Reset();
            panelRequested = false;
            mouse.Reset();
        }
    }
}
