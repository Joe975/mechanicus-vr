using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        MoveShortcut moveShortcut;

        // The active shortcut is reserved for a fresh A/X press and its delivery.
        // Use the same native pointer route as the trigger in both battle views.
        bool DirectMove(AnalogButton[] select, AnalogButton[] confirm, bool ready,
            string context, float now)
        {
            bool starting = !moveShortcut.Active;
            string blocker = !ready ? "controls" : pressed ? "press" : confirm[0].Down || confirm[1].Down ? "confirm" :
                select[0].Down || select[1].Down ? "trigger" : null;
            bool dropped = starting && AutoPress(blocker,now);
            if (dropped && !mouse.CanTransfer) return false;
            int hand = !starting || dropped ? owner : MoveShortcut.Hand(plugin.LiveContext,owner,
                confirm[0].Pressed,confirm[1].Pressed);
            if (starting && hand < 0) return false;
            bool aim = !starting || dropped || MoveShortcut.FreeAim(beam[hand].Target,beam[hand].Hud,beam[hand].Reserved);
            if (starting && (!ready || pressed || !mouse.CanTransfer || !aim))
            {
                RefuseMove(hand,MoveShortcut.Refusal(ready,!pressed && mouse.CanTransfer,aim),context);
                return false;
            }

            if (!ready || !placed || (Table && !HudVisible) ||
                select[0].Down || select[1].Down || !hands[hand].Can(HandActions.Confirm) ||
                !ResolveMoveTick(ref moveShortcut))
            {
                if (dropped) return false; // The tick can still be appearing. AutoMove has its own time limit.
                if (starting)
                {
                    RefuseMove(hand,MoveShortcut.Refusal(true,true,true),context);
                    return false;
                }
                moveShortcut = default;
                mouse.Reset();
                return false;
            }

            if (dropped && !mouse.Armed(context))
            {
                mouse.Tick(true,moveShortcut.X,moveShortcut.Y,false,false,0,context,now,moveShortcut.Path);
                moveShortcut = default;
                return true;
            }

            if (starting)
            {
                owner = hand;
                anchorPress = default;
                if (dropped)
                {
                    autoMove.Cancel("pressed");
                    LogAuto("pressed",default);
                }
                plugin.Records.Write(new JsonLine().Str("kind","laser").Int("hand",hand)
                    .Str("context",context).Str("target",moveShortcut.Path)
                    .Int("x",moveShortcut.X).Int("y",moveShortcut.Y).Bool("directMove",true).Bool("dropped",dropped)
                    .Str("aimLocal",beam[hand].Start.ToString()).Str("hitLocal",beam[hand].End.ToString())
                    .Bool("valid",true).Bool("guard",false));
            }
            // A single tap, even if the player holds A/X or moves the laser.
            pressed = confirm[hand].Down;
            dispatched = false;
            mouse.Tick(true,moveShortcut.X,moveShortcut.Y,starting,false,0,context,now,moveShortcut.Path);
            if (mouse.Idle) moveShortcut = default;
            return true;
        }

        // A press on the tick itself continues as an ordinary click.
        void RefuseMove(int hand, string reason, string context)
        {
            if (ActionConfirm.Allowed(plugin.LiveContext,beam[hand].Target)) return;
            plugin.Records.Write(new JsonLine().Str("kind","move-refused").Int("hand",hand)
                .Str("reason",reason).Str("context",context).Str("target",beam[hand].Target)
                .Str("reserved",beam[hand].Reserved.ToString()));
        }

        bool ResolveMoveTick(ref MoveShortcut candidateTick)
        {
            var es = EventSystem.current;
            if (!es || !es.isActiveAndEnabled || plugin.Build != GameBuild.Steam14431362) return false;
            Selectable tick = null;
            string path = null;
            int count = 0;
            foreach (var s in Selectable.allSelectables)
            {
                if (!s || !s.isActiveAndEnabled || s.name != "BtnValidate" || !s.IsInteractable()) continue;
                string candidate = Probe.PathOf(s.transform);
                if (!ActionConfirm.Allowed(ActionConfirm.Move,candidate)) continue;
                tick = s;
                path = candidate;
                count++;
            }
            if (!tick || !(tick.transform is RectTransform rect)) return false;
            var canvas = tick.GetComponentInParent<Canvas>();
            if (!canvas || !canvas.isActiveAndEnabled) return false;
            var root = canvas.rootCanvas;
            if (!root || !root.isActiveAndEnabled || root.targetDisplay != 0) return false;
            var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            var centre = rect.TransformPoint(rect.rect.center);
            if (root.renderMode != RenderMode.ScreenSpaceOverlay &&
                (!cam || !cam.isActiveAndEnabled || cam.targetTexture || cam.targetDisplay != 0 ||
                 cam.WorldToScreenPoint(centre).z <= 0)) return false;
            foreach (var group in tick.GetComponentsInParent<CanvasGroup>())
                if (group.alpha <= 0) return false;

            var p = RectTransformUtility.WorldToScreenPoint(cam,centre);
            if (!(p.x >= 0 && p.x < Screen.width && p.y >= 0 && p.y < Screen.height)) return false;
            int x = Mathf.FloorToInt(p.x), y = Screen.height-1-Mathf.FloorToInt(p.y);
            var hits = raycasts.Query(es,x+.5f,Screen.height-y-.5f,reuseRaycastData.Value);
            bool top = hits.Count > 0 && hits[0].gameObject && hits[0].module is GraphicRaycaster &&
                ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) == tick.gameObject;
            return candidateTick.Accept(plugin.LiveContext,count,tick.GetInstanceID(),path,x,y,top);
        }
    }
}
