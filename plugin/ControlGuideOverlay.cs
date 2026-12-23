using System;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        readonly ControlGuide guide = new ControlGuide();
        HeadsetSettings settings;
        ConfigEntry<bool> guideEnabled, guideHint;
        ConfigEntry<float> guideSize, guideGap;
        GuideMenu guideMenu;
        Selectable guideAnchor;
        string guideError;

        void InitGuide(ConfigFile config)
        {
            guideEnabled = config.Bind("Guide", "Enabled", false,
                "Click the left stick on the main menu or a pause menu for VR controls.");
            guideHint = config.Bind("Guide", "Hint", true, "Show intro skip and main menu control hints.");
            guideSize = config.Bind("Guide", "Scale", 1f, new ConfigDescription(
                "Size of the controls and hint relative to the fitted panel.",
                new AcceptableValueRange<float>(.7f,1f)));
            guideGap = config.Bind("Guide", "HintGap", 16f, new ConfigDescription(
                "Gap above the main menu in guide layout pixels.",
                new AcceptableValueRange<float>(4,100)));
        }

        GuideLayout CurrentLayout => new GuideLayout(panel.W,panel.H,
            float.IsNaN(guideSize.Value) ? (float)guideSize.DefaultValue : guideSize.Value);

        static Selectable GuideButton(string path)
        {
            var button = GameObject.Find(path);
            var control = button ? button.GetComponent<Selectable>() : null;
            return control && control.isActiveAndEnabled && control.IsInteractable() ? control : null;
        }

        // Check a live menu button, including the top raycast. A popup or
        // fade can already own the panel while LiveContext still names the menu.
        int GuideWindow(GuideMenu menu)
        {
            if (menu == GuideMenu.None || !guideEnabled.Value || !placed || Table ||
                plugin.Build != GameBuild.Steam14431362 || keys.Visible || keyboardCaptured ||
                panel.W != Screen.width || panel.H != Screen.height || !Application.isFocused ||
                !Win32.ForegroundGame(Win32.GetForegroundWindow())) return 0;
            var es = EventSystem.current;
            if (!es || !es.isActiveAndEnabled) return 0;
            if (menu != guideMenu || !guideAnchor || !guideAnchor.isActiveAndEnabled)
            {
                guideMenu = menu;
                if (menu == GuideMenu.Main)
                    guideAnchor = GuideButton("UI/Canvas/MainMenu/Container/Menu/ButtonSettings");
                else
                {
                    string content = menu == GuideMenu.Dungeon
                        ? "UI/Canvas/Shaker/WindowsContainer/MenuPauseWindowDungeon/WindowC/BG/Content/"
                        : "Canvas/WindowsContainer/MenuPauseWindow/WindowC/BG/Content/";
                    guideAnchor = GuideButton(content+"BtnSettings") ?? GuideButton(content+"BtnBackGame")
                        ?? GuideButton(content+"BtnSaveGame");
                }
            }
            if (!guideAnchor || !guideAnchor.isActiveAndEnabled || !guideAnchor.IsInteractable()) return 0;
            var rect = guideAnchor.transform as RectTransform;
            var canvas = guideAnchor.GetComponentInParent<Canvas>();
            if (!rect || !canvas || !canvas.isActiveAndEnabled) return 0;
            var root = canvas.rootCanvas;
            if (!root || !root.isActiveAndEnabled || root.renderMode == RenderMode.WorldSpace) return 0;
            var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            if (root.renderMode != RenderMode.ScreenSpaceOverlay &&
                (!cam || !cam.isActiveAndEnabled || cam.targetTexture || cam.targetDisplay != 0)) return 0;
            var centre = RectTransformUtility.WorldToScreenPoint(cam,rect.TransformPoint(rect.rect.center));
            var hits = raycasts.Query(es, centre.x, centre.y, reuseRaycastData.Value);
            if (hits.Count == 0 || !hits[0].gameObject || !(hits[0].module is GraphicRaycaster) ||
                !hits[0].gameObject.transform.IsChildOf(rect)) return 0;
            return guideAnchor.GetInstanceID();
        }

        void GuideRecord(string reason, GuideFrame f)
        {
            if (plugin.RunDir == null) return;
            var close = f.Layout.Close;
            try
            {
                var row = new JsonLine().Str("kind","guide").Str("event",reason)
                    .Str("context",f.Context).Int("window",f.Window)
                    .Int("closeX",close.CenterX).Int("closeY",close.CenterY);
                if (reason == "close")
                {
                    int hand = f.Triggers == 1 ? 0 : 1;
                    row.Int("hand",hand).Int("x",beam[hand].X).Int("y",beam[hand].Y);
                }
                plugin.Records.Write(row);
            }
            catch (Exception e)
            {
                // Logging must never interrupt ResetInput's pending mouse release.
                if (guideError != e.Message) plugin.Log.LogWarning("Guide trace failed: " + e.Message);
                guideError = e.Message;
            }
        }

        void ResetGuide(string reason)
        {
            settings = null;
            bool visible = guide.Visible;
            var frame = guide.Frame;
            guide.Reset(reason);
            if (visible) GuideRecord(reason,frame);
        }

        bool GuideInput(HandSample[] samples, AnalogButton[] select, AnalogButton[] confirm,
            AnalogButton[] squeeze, bool toggle, bool back, bool overview, bool enabled)
        {
            if (!guideEnabled.Value && !guide.Capturing) return false;
            var context = plugin.LiveContext;
            var menu = ControlGuide.Menu(context);
            if (menu == GuideMenu.None && !guide.Capturing) { guide.Reset("context"); return false; }
            bool captured = guide.Capturing;
            bool wasOpen = guide.Visible;
            var before = guide.Frame;
            try
            {
                var f = new GuideFrame {
                    Context = context, Layout = CurrentLayout,
                    Toggle = toggle, Back = back,
                    Busy = overview || pressed || mouse.LeftHeld || UnityEngine.Input.GetMouseButton(0) ||
                        UnityEngine.Input.GetMouseButton(1) || UnityEngine.Input.GetMouseButtonUp(0)
                };
                if (enabled && (toggle || wasOpen || (menu == GuideMenu.Main && guideHint.Value)))
                    f.Window = GuideWindow(menu);
                float release = new Thresholds(edgePress.Value,triggerRelease.Value).Sanitised.Release;
                for (int i = 0; i < 2; i++)
                {
                    var s = samples[i];
                    int bit = 1 << i;
                    if (select[i].Down) f.Triggers |= bit;
                    f.Busy |= confirm[i].Down || squeeze[i].Down || (s.Can(HandActions.Back) && s.Back >= release);
                    if (s.Can(HandActions.Select) && s.Select >= 0 && s.Select <= 1) f.Tracked |= bit;
                    if (!wasOpen && !toggle) continue;
                    var b = new Beam();
                    if ((f.Tracked & bit) != 0)
                    {
                        Vec3 dir = s.AimRotation * Vec3.Forward;
                        b.Visible = true;
                        b.Start = s.AimPosition;
                        b.End = b.Start + dir;
                        if (panel.Hit(b.Start,dir,out b.X,out b.Y,out var end))
                        {
                            b.End = end;
                            var hit = settings != null ? settings.Hit(f.Layout,b.X,b.Y) :
                                f.Layout.Settings.Contains(b.X,b.Y) ? GuideAction.Settings :
                                f.Layout.Close.Contains(b.X,b.Y) ? GuideAction.Close : GuideAction.None;
                            b.Valid = hit != GuideAction.None;
                            if (hit == GuideAction.Close) f.OverClose |= bit;
                            if (i == 0) f.Left = hit;
                            else f.Right = hit;
                        }
                    }
                    beam[i] = b;
                }
                if (!guide.Update(f)) return false;
                if (!captured) mouse.Reset();
                if (!guide.Visible) settings = null;
                else if (guide.Click != GuideAction.None) SettingsClick(guide.Click);
                if (guide.Visible != wasOpen) GuideRecord(guide.Reason,guide.Visible ? f : before);
            }
            catch (Exception e)
            {
                GuideFailure(e);
                if (!captured && !toggle) return false;
            }
            // No mouse, panning, overview, grip, back or hold delivery below
            // the card. Discard any pending hover and grip state.
            active = pressed = dispatched = panelRequested = false;
            anchorPress = default;
            gripMask = 0;
            Array.Clear(hands,0,2);
            if (!guide.Visible) Array.Clear(beam,0,2);
            overviewRotate.Reset();
            edge.Reset();
            endTurn.Reset();
            return true;
        }

        void GuideFailure(Exception e)
        {
            settings = null;
            guide.Reset("error");
            if (guideError != e.Message) plugin.Log.LogWarning("Guide unavailable: " + e.Message);
            guideError = e.Message;
        }
    }
}
