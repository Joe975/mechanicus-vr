using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class AnchoredHud
    {
        // The game parents a damage preview to the affected unit, not UIMouseInfo.
        // Never infer its owner from the controller while the cursor catches up.
        DamagePreview<Transform> DamageLine(Component[] labels)
        {
            var preview = new DamagePreview<Transform>();
            string context = plugin.LiveContext;
            if (!panels.Enabled || context != EnemyTile.Attack) return preview;
            foreach (var label in labels)
            {
                var pivot = label.transform.Find("HUDTextInfo(Clone)/Pivot");
                if (!pivot || !pivot.gameObject.activeInHierarchy) continue;
                for (int i=0; i<pivot.childCount; i++)
                {
                    var child = pivot.GetChild(i);
                    if (child.gameObject.activeInHierarchy)
                        preview.Consider(context,label.transform,child,child.name,true);
                }
            }
            return preview;
        }

        // Relative to the pinned battle canvas. Missing/inactive subtrees stay native.
        void CollectPanels(Camera ui, Surface hud, bool hasDetails)
        {
            HudQuad check = null, warning = null;
            for (int i=0; i<roots.Count; i++)
            {
                switch (roots[i].name)
                {
                    case "HUDMoveValidation(Clone)": check = quads[i]; break;
                    case "HUDMoveOpportunity(Clone)": warning = quads[i]; break;
                }
            }
            if (check != null)
            {
                var initial = new PanelPose(check.Face.Center,check.Face.Rotation);
                var pose = panels.Resolve(PanelPart.Move,initial);
                check.PlaceMove(initial,pose,true);
                warning?.PlaceMove(initial,pose,false);
            }

            var shaker = container.transform.parent;
            const string bar = "Battle/UIBottomBar/";
            const string skills = bar+"SkillBarContainer/";
            const string meta = "Common/UIMeta/";
            void Add(PanelPart part, string path) => CollectPanel(shaker.Find(path),part,ui,hud);
            barPivot = null;
            if (panels.Grouped)
            {
                // The rest of the native layout stays together on the main panel.
                Main = new HudQuad(0,0,0,hud.W,hud.H,PanelPart.Status,hud.W*.5f,hud.H*.5f,
                    panels.Resolve(PanelPart.Status,new PanelPose(hud.Center,hud.Rotation)),hud.Width/hud.W,nothing,1);
                Main.Join(PanelPart.Status,true,null);
                barPivot = shaker.Find(skills+"UISkills");
            }
            else
            {
                Add(PanelPart.Roster,"Battle/UITurnEntities");
                Add(PanelPart.Noosphere,"Battle/UINoosphere/BtnNoosphere");
                Add(PanelPart.Resources,meta+"PivotTopRight/Resources");
                Add(PanelPart.Objectives,meta+"PivotTopRight2/UIObjectives");
            }
            Add(PanelPart.Cognition,bar+"UICognition");
            Add(PanelPart.Canticles,skills+"UICanticles");
            Add(PanelPart.EndTurn,skills+"UIEnd");
            Add(panels.Weapons,skills+"UISkills");
            // More than one Offset sibling can exist. Only take the live strip.
            var deployment = shaker.Find(bar+"UIDeployment");
            if (deployment && deployment.gameObject.activeInHierarchy)
                for (int i=0; i<deployment.childCount; i++)
                {
                    var offset = deployment.GetChild(i);
                    if (offset.name != "Offset") continue;
                    var strip = offset.Find("DeployBar/Container");
                    if (!strip || !strip.gameObject.activeInHierarchy) continue;
                    // Keep DeployBar's opaque backing in the same capture as its cards.
                    // Left on the base canvas, it draws over the detached portraits.
                    CollectPanel(strip.parent,PanelPart.Deployment,ui,hud);
                    break;
                }
            if (!hasDetails) Add(PanelPart.Details,"UIMouseInfo");
        }

        const string TutorialPath = "UITutoDialog/UITutoStoryManager";

        static bool HasTutorial(Canvas root)
        {
            if (!root || !root.isRootCanvas || !root.isActiveAndEnabled ||
                root.renderMode != RenderMode.ScreenSpaceCamera || !root.worldCamera ||
                !VrSurface.HudCamera(root.worldCamera)) return false;
            var story = root.transform.Find(TutorialPath);
            return story && story.gameObject.activeInHierarchy;
        }

        // Tutorial and battle both use UI/Canvas, with separate cameras.
        // Leave the full-screen advance target on the base canvas.
        Camera CollectTutorial(IList<Canvas> canvases, Surface hud)
        {
            var canvas = CanvasRoster<Canvas>.Unique(canvases,HasTutorial);
            if (!canvas) return null;
            var story = canvas.transform.Find(TutorialPath);
            for (int i=0; i<story.childCount; i++)
            {
                var child = story.GetChild(i);
                if (!child.gameObject.activeInHierarchy ||
                    !child.name.StartsWith("PR_StoryMessage_Tuto",StringComparison.Ordinal)) continue;
                int before = quads.Count;
                CollectPanel(child,PanelPart.Dialogue,canvas.worldCamera,hud);
                if (quads.Count > before) return canvas.worldCamera;
            }
            return null;
        }

        void CollectPanel(Transform root, PanelPart part, Camera ui, Surface hud)
        {
            if (!root || !root.gameObject.activeInHierarchy ||
                !Bounds(root,ui,hud,out var l,out var t,out var r,out var b)) return;
            var group = root.GetComponent<CanvasGroup>();
            if (group && group.alpha <= 0) return;
            int pad = padding.Value;
            int x = Math.Max(0,Mathf.FloorToInt(l)-pad), y = Math.Max(0,Mathf.FloorToInt(t)-pad);
            int right = Math.Min(hud.W,Mathf.CeilToInt(r)+pad), bottom = Math.Min(hud.H,Mathf.CeilToInt(b)+pad);
            if (x >= right || y >= bottom) return;

            float cx = (x+right)*.5f, cy = (y+bottom)*.5f;
            var key = panels.GroupOf(part);
            bool bar = barPivot && key == panels.Weapons;
            // Anchor expanding subtrees at their native pivot, not the tooltip's centre.
            if (bar || part == PanelPart.Skills || part == PanelPart.Console || part == PanelPart.Roster || part == PanelPart.Canticles ||
                part == PanelPart.Deployment)
            {
                var pivot = ui.WorldToScreenPoint(bar ? barPivot.position : root.position);
                cx = pivot.x;
                cy = hud.H-pivot.y;
                // The bar hangs from its lower edge. Place the console by its keys.
                if (key == PanelPart.Console) cy -= hud.H*.05f;
            }
            var pose = panels.Resolve(key,panels.Initial(key,hud,cx,cy,(bottom-y)*hud.Width/hud.W));
            var quad = new HudQuad(root.GetInstanceID(),x,y,right,bottom,part,cx,cy,pose,
                hud.Width/hud.W,quads,limit.Value);
            if (bar)
            {
                bool lead = true;
                foreach (var q in quads) lead &= q.Group != key;
                quad.Join(key,lead,(panels.BarTab+(key == PanelPart.Console ? .05f : 0))*hud.H*hud.Width/hud.W);
            }
            Register(quad,root,root.position);
            if (part == PanelPart.Console) CollectKeys(root,quad,ui,hud);
            else if (bar && key == PanelPart.Console && part != PanelPart.Cognition) CollectBarKeys(root,quad,ui,hud);
        }

        // Canticles, Delay and End Turn stand beside the weapons on the same bar.
        void CollectBarKeys(Transform root, HudQuad quad, Camera ui, Surface hud)
        {
            if (!barButtons.TryGetValue(root,out var held) || Time.unscaledTime >= held.Next)
            {
                if (held == null)
                {
                    if (barButtons.Count > 8) barButtons.Clear();
                    barButtons[root] = held = new BarButtons();
                }
                held.Next = Time.unscaledTime + .1f;
                held.Buttons.Clear();
                root.GetComponentsInChildren(false,barFound);
                foreach (var b in barFound) if (WeaponConsole.IsBarButton(b.name)) held.Buttons.Add(b);
            }
            foreach (var b in held.Buttons)
                if (b && b.isActiveAndEnabled) AddKey(b,quad,ui,hud,true);
        }

        sealed class BarButtons
        {
            public readonly List<UnityEngine.UI.Button> Buttons = new List<UnityEngine.UI.Button>();
            public float Next;
        }
        readonly Dictionary<Transform,BarButtons> barButtons = new Dictionary<Transform,BarButtons>();
        readonly List<UnityEngine.UI.Button> barFound = new List<UnityEngine.UI.Button>();

        // The game swaps these buttons as the acting unit changes. Look for new
        // ones a few times a second and read their state every frame.
        void CollectKeys(Transform root, HudQuad quad, Camera ui, Surface hud)
        {
            if (keyRoot != root || Time.unscaledTime >= nextKeys)
            {
                keyRoot = root;
                nextKeys = Time.unscaledTime + .1f;
                buttons.Clear();
                root.GetComponentsInChildren(false,found);
                foreach (var c in found)
                    if (c && WeaponConsole.IsKey(c.GetType())) buttons.Add(c);
            }
            Console = quad;
            foreach (var c in buttons)
            {
                if (!c || !c.isActiveAndEnabled || Observe.Field(c,"skill") == null) continue;
                var button = Observe.Field(c,"button") as UnityEngine.UI.Button;
                if (button && button.isActiveAndEnabled) AddKey(button,quad,ui,hud,false);
            }
        }

        void AddKey(UnityEngine.UI.Button button, HudQuad quad, Camera ui, Surface hud, bool aside)
        {
            var rect = button.transform as RectTransform;
            if (!rect) return;
            rect.GetWorldCorners(corners);
            float l = hud.W, t = hud.H, r = 0, b = 0;
            foreach (var p in corners)
            {
                var pixel = ui.WorldToScreenPoint(p);
                l = Mathf.Min(l,pixel.x); r = Mathf.Max(r,pixel.x);
                t = Mathf.Min(t,hud.H-pixel.y); b = Mathf.Max(b,hud.H-pixel.y);
            }
            // The round buttons may reach just past the bottom of the screen. One
            // that is sliding in or out isn't a key yet.
            if (aside && b > hud.H && b-hud.H < (b-t)*.1f) b = hud.H;
            var key = new ConsoleKey { Button = button, Quad = quad, X = Mathf.CeilToInt(l), Y = Mathf.CeilToInt(t),
                Right = Mathf.FloorToInt(r), Bottom = Mathf.FloorToInt(b) };
            if (key.Right-key.X < 4 || key.Bottom-key.Y < 4 || !quad.Contains(key.X,key.Y) ||
                !quad.Contains(key.Right-1,key.Bottom-1)) return;
            var low = WeaponConsole.Local(quad.Pose,quad.Edge(key.X,key.Bottom));
            var high = WeaponConsole.Local(quad.Pose,quad.Edge(key.Right,key.Y));
            Keys.Add(new PokeKey { Id = button.GetInstanceID(), Left = low.X, Bottom = low.Y, Right = high.X, Top = high.Y,
                Live = button.IsInteractable(), Aside = aside });
            Faces.Add(key);
        }

        // The same index in Keys and Faces is one button.
        internal struct ConsoleKey
        {
            public UnityEngine.UI.Button Button;
            public HudQuad Quad;
            public int X, Y, Right, Bottom;
        }
        // The main panel's handle. It draws nothing itself.
        public HudQuad Main { get; private set; }
        readonly List<HudQuad> nothing = new List<HudQuad>();
        Transform barPivot;
        readonly List<MonoBehaviour> buttons = new List<MonoBehaviour>(), found = new List<MonoBehaviour>();
        Transform keyRoot;
        float nextKeys;
        public HudQuad Console { get; private set; }
        public readonly List<PokeKey> Keys = new List<PokeKey>();
        public readonly List<ConsoleKey> Faces = new List<ConsoleKey>();
    }
}
