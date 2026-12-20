using System;
using System.Reflection;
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
        readonly LaserKeyboard keys = new LaserKeyboard();
        readonly Vector3[] fieldCorners = new Vector3[4];
        readonly char[] hot = new char[2];
        ConfigEntry<bool> keyboardEnabled;
        ConfigEntry<float> keyWidth, keyHeight, keyInset;
        Component editing;
        bool keyboardCaptured;
        string keyboardError;

        void InitKeyboard(ConfigFile config)
        {
            keyboardEnabled = config.Bind("Keyboard", "Enabled", false,
                "Show laser keys on a tracked menu for a focused text field or native key binding prompt.");
            bindingTimeout = config.Bind("Keyboard", "BindingTimeout", 1f, new ConfigDescription(
                "Seconds to observe native key edges and the refreshed settings row.",
                new AcceptableValueRange<float>(.1f,5f)));
            ConfigEntry<float> Fraction(string name, float value, float min, float max, string help) =>
                config.Bind("Keyboard", name, value, new ConfigDescription(help, new AcceptableValueRange<float>(min,max)));
            keyWidth = Fraction("Width", .66f, .3f, 1, "Fraction of panel width used by the keyboard.");
            keyHeight = Fraction("Height", .40f, .2f, .5f, "Fraction of panel height used by the keyboard.");
            keyInset = Fraction("Inset", .05f, 0, .2f, "Gap on each edge as a fraction of the short key dimension.");
        }

        void ResetKeyboard()
        {
            binding.Reset(PostBinding);
            listener = null;
            keys.Reset();
            keyboardCaptured = false;
            editing = null;
            hot[0] = hot[1] = '\0';
        }

        // The pinned save and Tech-Priest name fields use TMP_InputField.
        // TMP and IMGUI aren't plugin references. Resolve only the public field
        // APIs shared with uGUI, never a game callback or a global event queue.
        static object Property(object obj, string name) => obj.GetType().GetProperty(name).GetValue(obj, null);

        static bool VisibleGraphic(Graphic g) => g && g.isActiveAndEnabled && g.color.a > 0 &&
            g.canvasRenderer.GetAlpha() > 0 && !g.canvasRenderer.cull;

        Selectable FocusedField(out KeyGrid grid)
        {
            grid = default;
            var es = EventSystem.current;
            if (!keyboardEnabled.Value || !plugin.HooksAllowed || !placed || Table || !es || !es.isActiveAndEnabled ||
                !es.currentSelectedGameObject || !Application.isFocused || !Win32.ForegroundGame(Win32.GetForegroundWindow()) ||
                panel.W != Screen.width || panel.H != Screen.height) return null;
            var field = es.currentSelectedGameObject.GetComponent<Selectable>();
            if (!field || !field.isActiveAndEnabled || !field.IsInteractable() ||
                (!(field is InputField) && field.GetType().FullName != "TMPro.TMP_InputField") ||
                !(bool)Property(field, "isFocused") || (bool)Property(field, "readOnly") ||
                Property(field, "inputType").ToString() == "Password") return null;

            var rect = field.transform as RectTransform;
            var canvas = field.GetComponentInParent<Canvas>();
            if (!rect || !canvas || !canvas.isActiveAndEnabled) return null;
            var root = canvas.rootCanvas;
            if (!root || !root.isActiveAndEnabled || root.renderMode == RenderMode.WorldSpace || root.targetDisplay != 0) return null;
            var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            if (root.renderMode != RenderMode.ScreenSpaceOverlay &&
                (!cam || !cam.isActiveAndEnabled || cam.targetTexture || cam.targetDisplay != 0)) return null;
            foreach (var group in field.GetComponentsInParent<CanvasGroup>())
                if (group.alpha <= 0) return null;

            rect.GetWorldCorners(fieldCorners);
            float top = panel.H, bottom = 0;
            foreach (var corner in fieldCorners)
            {
                if (cam && cam.WorldToScreenPoint(corner).z <= 0) return null;
                var p = RectTransformUtility.WorldToScreenPoint(cam, corner);
                top = Mathf.Min(top, panel.H - p.y);
                bottom = Mathf.Max(bottom, panel.H - p.y);
            }
            var centre = RectTransformUtility.WorldToScreenPoint(cam, rect.TransformPoint(rect.rect.center));
            if (!(centre.x >= 0 && centre.x < panel.W && centre.y >= 0 && centre.y < panel.H)) return null;
            var hits = raycasts.Query(es, centre.x, centre.y, reuseRaycastData.Value);
            if (hits.Count == 0 || !hits[0].gameObject || !(hits[0].module is GraphicRaycaster) ||
                !hits[0].gameObject.transform.IsChildOf(rect)) return null;
            // A transparent raycast target alone does not prove that the input is visible.
            if (!VisibleGraphic(field.targetGraphic) && !VisibleGraphic(Property(field, "textComponent") as Graphic) &&
                !VisibleGraphic(Property(field, "placeholder") as Graphic)) return null;
            grid = KeyGrid.Place(panel.W, panel.H, Mathf.FloorToInt(top), Mathf.CeilToInt(bottom),
                keyWidth.Value, keyHeight.Value, keyInset.Value);
            return grid.W > 0 ? field : null;
        }

        void SendKey(char key)
        {
            if (key == KeyGrid.Case || key == KeyGrid.Hide) return;
            if (key == KeyGrid.Done)
            {
                // Native deselection ends editing. Save and rename still need their own button.
                EventSystem.current.SetSelectedGameObject(null);
                return;
            }
            var type = editing.GetType();
            if (key == KeyGrid.Clear) type.GetProperty("text").SetValue(editing, string.Empty, null);
            else
            {
                var process = type.GetMethod("ProcessEvent", BindingFlags.Public | BindingFlags.Instance);
                var eventType = process.GetParameters()[0].ParameterType;
                var e = Activator.CreateInstance(eventType);
                var kind = eventType.GetProperty("type");
                kind.SetValue(e, Enum.Parse(kind.PropertyType, "KeyDown"), null);
                if (key == KeyGrid.Erase) eventType.GetProperty("keyCode").SetValue(e, KeyCode.Backspace, null);
                else eventType.GetProperty("character").SetValue(e, key, null);
                process.Invoke(editing, new[] { e });
            }
            if (editing && EventSystem.current && EventSystem.current.currentSelectedGameObject == editing.gameObject)
                type.GetMethod("ForceLabelUpdate").Invoke(editing, null);
        }

        bool KeyboardInput(HandSample[] samples, AnalogButton[] select, AnalogButton[] confirm, AnalogButton[] squeeze,
            bool back, bool interrupt, bool enabled, string context)
        {
            if (keyboardEnabled == null) return false;
            try
            {
                int down = 0, tracked = 0;
                for (int i = 0; i < 2; i++)
                {
                    if (select[i].Down) down |= 1 << i;
                    if (confirm[i].Down) down |= 4 << i;
                    var s = samples[i];
                    if (s.Active && s.AimValid && s.Select >= 0 && s.Select <= 1 && s.Confirm >= 0 && s.Confirm <= 1) tracked |= 1 << i;
                }
                KeyGrid grid = default;
                bool pending = binding.Busy;
                if (pending) SampleBinding(context);
                bool modal = pending || BindingWaiting(context);
                if (!modal) listener = null;
                Component field = null;
                if (enabled && !interrupt && tracked != 0 && !pending)
                    field = modal ? BindingField(context,out grid) : FocusedField(out grid);
                bool opened = field && (!keys.Visible || editing != field || !keys.Grid.Same(grid));
                if (!keys.Capture(field ? field.GetInstanceID() : 0, context, grid, down == 0 && !back, modal))
                {
                    keyboardCaptured = false;
                    editing = null;
                    return false;
                }
                // Release any pending pointer operation at its old pixel. Neither the
                // caps nor the space between them may dispatch a desktop click.
                if (!keyboardCaptured) mouse.Reset();
                keyboardCaptured = true;
                Array.Clear(hands, 0, 2);
                pressed = dispatched = panelRequested = false;
                gripMask = 0;
                edge.Reset();
                anchorPress = default;
                endTurn.Update(false, false, 0);
                Array.Clear(beam, 0, 2);
                editing = field;
                if (!keys.Visible) return true;
                if (opened)
                {
                    plugin.Records.Write(new JsonLine().Str("kind","keyboard").Str("event","open")
                        .Str("mode",grid.Binding ? "binding" : "text")
                        .Int("field",field.GetInstanceID()).Int("x",grid.X).Int("y",grid.Y)
                        .Int("cellWidth",grid.W).Int("cellHeight",grid.H).Int("inset",grid.Inset));
                }
                for (int i = 0; i < 2; i++)
                {
                    hot[i] = '\0';
                    if ((tracked & (1 << i)) == 0) continue;
                    var s = samples[i];
                    var dir = s.AimRotation * Vec3.Forward;
                    var b = new Beam { Visible = true, Start = s.AimPosition, End = s.AimPosition + dir };
                    if (panel.Hit(b.Start, dir, out b.X, out b.Y, out var end))
                    {
                        b.End = end;
                        hot[i] = grid.Hit(b.X, b.Y);
                        b.Valid = hot[i] != '\0';
                    }
                    beam[i] = b;
                }
                char key = keys.Update(down, tracked, hot[0], hot[1],
                    squeeze[0].Down || squeeze[1].Down || UnityEngine.Input.GetMouseButton(0), back);
                if (key != '\0')
                {
                    if (grid.Binding)
                    {
                        RequestBinding(key, context, back);
                        return true;
                    }
                    var hit = beam[keys.Hand];
                    int id = field.GetInstanceID();
                    string before = (string)Property(field, "text");
                    SendKey(key);
                    // A native validator can refuse a character. Report the actual effect
                    // separately from the release, without recording the field contents.
                    var row = new JsonLine().Str("kind","keyboard").Str("event","release")
                        .Int("field",id).Int("hand",keys.Hand).Int("x",hit.X).Int("y",hit.Y);
                    if (field)
                    {
                        string after = (string)Property(field, "text");
                        row.Bool("textChanged",before != after).Int("length",after?.Length ?? 0)
                            .Bool("focused",(bool)Property(field,"isFocused"));
                    }
                    plugin.Records.Write(row);
                }
                return true;
            }
            catch (Exception e) { KeyboardFailure(e); return true; }
        }

        void KeyboardFailure(Exception e)
        {
            ResetKeyboard();
            mouse.Reset();
            Array.Clear(beam, 0, 2);
            string message = e.GetBaseException().Message;
            if (keyboardError != message) plugin.Log.LogWarning("Keyboard cancelled: " + message);
            keyboardError = message;
        }
    }
}
