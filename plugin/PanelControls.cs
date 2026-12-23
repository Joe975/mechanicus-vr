using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        readonly BattlePanels panels;
        readonly PanelEdit edit = new PanelEdit();

        bool TabsVisible => Table && hasHud && HudVisible && panels.Enabled && (anchored.Quads.Count != 0 || anchored.Main != null);

        // Test observer only. Use the same local surfaces as HitTab and the
        // renderer, without resolving a saved anchor or touching the UI.
        internal void ObservePanels(JsonLine row, StereoView stereo)
        {
            if (!TabsVisible) return;
            JsonLine Point(Vec3 p)
            {
                var sample = Observe.Local(p);
                stereo.Project(sample,rig.ToWorld(V(p)));
                return sample;
            }
            var items = new List<JsonLine>();
            for (int i=anchored.Main == null ? 0 : -1; i<anchored.Quads.Count; i++)
            {
                var q = i < 0 ? anchored.Main : anchored.Quads[i];
                var item = Observe.Panel(q,panels.Mode(q.Group),panels.Automatic(q.Group),panels.TabWidth,Point);
                if (item != null) items.Add(item);
            }
            ObserveConsole(row,Point);
            row.Objs("panels",items);
            if (panels.CanReset) row.Obj("panelReset",Point(Tab(null).Center));
        }

        // Use the same tracking-space rectangle for both eye draws and both hand rays.
        // The reset control is independent of any moved or offscreen panel.
        Surface Tab(HudQuad q)
        {
            float w = panels.TabWidth;
            if (q == null) return new Surface(panels.Home(nativePanel),nativePanel.Rotation,w*2,240,40);
            return q.Tab(w);
        }

        bool HitTab(ref Beam b,Vec3 dir)
        {
            for (int i=anchored.Quads.Count; i>=-1; i--)
            {
                var q = i < 0 ? anchored.Main : i == anchored.Quads.Count ? null : anchored.Quads[i];
                if (q == null ? i < 0 || !panels.CanReset : q.Part == PanelPart.None || !q.Lead) continue;
                if (!Tab(q).Hit(b.Start,dir,out _,out _,out var end)) continue;
                b.Hud = b.Tab = true;
                b.Handle = q;
                b.End = end;
                return true;
            }
            return false;
        }

        bool PanelInput(AnalogButton[] select,AnalogButton[] confirm,AnalogButton[] squeeze,int grips,bool ready)
        {
            if (!edit.Busy && (!ready || !TabsVisible ||
                (!beam[0].Tab && !beam[1].Tab && grips == 0))) return false;
            int triggers=0, confirms=0, freshGrip=0, freshTrigger=0, tracked=0, handles=0, home=0, bodies=0;
            for (int h=0; h<2; h++)
            {
                int bit = 1 << h;
                if (select[h].Down) triggers |= bit;
                if (confirm[h].Down) confirms |= bit;
                if (squeeze[h].Pressed) freshGrip |= bit;
                if (select[h].Pressed) freshTrigger |= bit;
                if (hands[h].GripValid && hands[h].Active) tracked |= bit;
                if (!beam[h].Tab)
                {
                    if (beam[h].Handle != null) bodies |= bit;
                    continue;
                }
                if (beam[h].Handle == null) home |= bit;
                else handles |= bit;
            }
            var grab = panels.Grab;
            if (grab.Holding)
            {
                bool present = anchored.Main != null && grab.Part == PanelPart.Status;
                foreach (var q in anchored.Quads)
                    if (q.Group == grab.Part) { present = true; break; }
                ready &= present;
            }
            var action = edit.Tick(ready && TabsVisible,!pressed && mouse.CanTransfer && !edge.Driving,
                grips,triggers,confirms,freshGrip,freshTrigger,tracked,handles,home,Time.unscaledDeltaTime,panels.Hold,bodies,panels.MoveHold);
            if (action == EditAction.Pass) return false;

            active = pressed = dispatched = false;
            gripMask = 0;
            anchorPress = default;
            endTurn.Reset();
            panelHover.Reset();
            edge.Reset();
            int hand = edit.Hand;
            var handle = beam[hand].Handle;
            var part = grab.Holding ? grab.Part : handle?.Group ?? PanelPart.None;
            var grip = new PanelPose(hands[hand].GripPosition,hands[hand].GripRotation);
            switch (action)
            {
                // Hold the panel still from the press, so a tap or a drag acts on
                // what the player aimed at. The drag includes any motion since then.
                case EditAction.Press:
                case EditAction.Begin:
                    if (grab.Holding) break;
                    grab.Begin(handle.Group,hand,handle.Pose,grip);
                    break;
                case EditAction.Move:
                    panels.Move(grip,edit.TwoHands,(hands[1].GripPosition-hands[0].GripPosition).Length);
                    break;
                case EditAction.Store:
                    if (grab.Holding) panels.Store(grab.Part,grab.Pose,false);
                    grab.Cancel();
                    break;
                case EditAction.Cancel: grab.Cancel(); break;
                case EditAction.Cycle:
                    if (grab.Holding) panels.Store(grab.Part,grab.Pose,true);
                    grab.Cancel();
                    break;
                case EditAction.Reset: panels.Reset(); break;
            }
            if (action != EditAction.Consume && action != EditAction.Move)
                plugin.Records.Write(new JsonLine().Str("kind","panel-edit").Str("action",action.ToString())
                    .Int("hand",hand).Str("part",part.ToString())
                    .Str("mode",panels.Mode(part).ToString()).Str("pose",Describe(grab.Pose)));
            return true;
        }

        static string Describe(PanelPose p) => string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "{0:F4} {1:F4} {2:F4} {3:F4} {4:F4} {5:F4} {6:F4} {7:F3}",p.Position.X,p.Position.Y,p.Position.Z,
            p.Rotation.X,p.Rotation.Y,p.Rotation.Z,p.Rotation.W,p.Scale);

        // Everything else first, then the console over it, then its own tab.
        void DrawPanelTabs(bool console)
        {
            if (console && anchored.Console == null) return;
            if (!keyAtlas) keyAtlas = MakeKeyAtlas();
            try
            {
                for (int pass=0; pass<2; pass++)
                {
                    draw.mainTexture = pass == 0 ? Texture2D.whiteTexture : keyAtlas;
                    if (!draw.SetPass(0)) throw new InvalidOperationException("Panel tab pass unavailable");
                    GL.Begin(GL.QUADS);
                    try
                    {
                        foreach (var q in anchored.Quads)
                            if (q.Part != PanelPart.None && q.Lead && (q.Group == anchored.Console?.Group) == console) DrawTab(q,pass == 1);
                        if (console) continue;
                        if (anchored.Main != null) DrawTab(anchored.Main,pass == 1);
                        if (panels.CanReset) DrawTab(null,pass == 1);
                    }
                    finally { GL.End(); }
                }
            }
            finally { tabSurface = null; }
        }

        void DrawTab(HudQuad q,bool text)
        {
            var face = Tab(q);
            tabSurface = face;
            bool hover = (beam[0].Tab && HudQuad.SamePanel(beam[0].Handle,q)) ||
                (beam[1].Tab && HudQuad.SamePanel(beam[1].Handle,q));
            bool held = q != null && q.Group == panels.Grab.Part, moving = held && edit.Dragging;
            if (q != null && (hover || held) && !moving)
            {
                // Beyond the tab, away from the panel's own controls.
                var box = new GuideRect(-20,q.TabBelow ? face.H+4 : -26,face.W+40,22);
                if (text) GuideText(new GuideRect(box.X+6,box.Y+4,box.W-12,14),"Hold to move",guideInk,true);
                else GuideBox(box,guidePaper);
            }
            if (!text)
            {
                GuideBox(new GuideRect(0,0,face.W,face.H),moving ? guideGold : hover ? guideTeal : guideLine);
                GuideBox(new GuideRect(2,2,face.W-4,face.H-4),guidePaper);
                if (q == null) GuideBox(new GuideRect(0,34,face.W*edit.Progress,6),guideGold);
                else if (held && !moving) GuideBox(new GuideRect(0,34,face.W*edit.PressProgress,6),guideGold);
                return;
            }
            Pin pin = q == null ? Pin.Seat : panels.Mode(q.Group);
            string label = q == null ? "HOLD RESET" : moving ? "MOVE" :
                panels.Automatic(q.Group) ? "AUTO" : pin == Pin.World ? "WORLD" : pin == Pin.View ? "VIEW" : "SEAT";
            GuideText(new GuideRect(8,9,face.W-16,22),label,hover || moving ? guideGold : guideTeal,true);
        }
    }
}
