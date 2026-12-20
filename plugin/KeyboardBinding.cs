using System;
using System.Reflection;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.UI;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        readonly KeyboardBinding binding = new KeyboardBinding();
        ConfigEntry<float> bindingTimeout;
        Type bindingType;
        FieldInfo waiting;
        MonoBehaviour listener;
        RectTransform prompt;
        Graphic keyLabel;
        GameObject duplicateWarning;
        string original, bindingContext;
        IntPtr bindingWindow;
        KeyCode sentKey;
        int scan;

        // Read-only inspection of the pinned settings controls. Only the game's
        // actual listener may change a binding, close a prompt or save preferences.
        bool BindingWaiting(string context)
        {
            if (!KeyboardBinding.SettingsLayer(plugin.Build, context)) return false;
            if (waiting == null)
            {
                bindingType = Type.GetType("UIKeyBindingItem, Assembly-CSharp", true);
                waiting = bindingType.GetField("aKeyIsWaiting", BindingFlags.Static | BindingFlags.Public);
            }
            return (bool)waiting.GetValue(null);
        }

        string RowKey => keyLabel ? Property(keyLabel, "text") as string : null;
        bool Listening => listener && Observe.Field(listener, "isListening") is true;
        bool PromptOpen => prompt && prompt.gameObject.activeInHierarchy;
        bool Duplicate => duplicateWarning && duplicateWarning.activeInHierarchy;

        // Scan only on entry and before a request. Reject competing listeners.
        MonoBehaviour FindListener(out string otherBound)
        {
            otherBound = null;
            MonoBehaviour found = null;
            var rows = UnityEngine.Object.FindObjectsOfType(bindingType);
            foreach (MonoBehaviour row in rows)
            {
                if (!row.isActiveAndEnabled || !(Observe.Field(row,"isListening") is true)) continue;
                if (found) return null;
                found = row;
            }
            if (!found) return null;
            var dialog = Observe.Field(found,"ButtonDialog") as RectTransform;
            if (!dialog || !dialog.gameObject.activeInHierarchy) return null;
            // An unusual existing key (e.g. a modifier) is never injected.
            // Another actual binding in this same dialog can force rejection.
            foreach (MonoBehaviour row in rows)
            {
                if (row == found || !row.isActiveAndEnabled ||
                    (Observe.Field(row,"ButtonDialog") as RectTransform) != dialog) continue;
                var label = Observe.Field(row, "keyLabel") as Graphic;
                string code = label ? Property(label,"text") as string : null;
                if (KeyboardBinding.VirtualKey(code) != 0) { otherBound = code; break; }
            }
            return found;
        }

        MonoBehaviour BindingField(string context, out KeyGrid grid)
        {
            grid = default;
            if (!KeyboardBinding.Settings(plugin.Build,context) ||
                !keyboardEnabled.Value || !placed || Table || panel.W != Screen.width || panel.H != Screen.height ||
                !Application.isFocused || !Win32.ForegroundGame(Win32.GetForegroundWindow()) ||
                !BindingWaiting(context)) return null;
            if (!Listening || bindingContext != context)
            {
                listener = FindListener(out _);
                if (!listener) return null;
                bindingContext = context;
                prompt = Observe.Field(listener,"ButtonDialog") as RectTransform;
                keyLabel = Observe.Field(listener,"keyLabel") as Graphic;
                duplicateWarning = Observe.Field(listener,"windowAlreadyUse") as GameObject;
                original = RowKey;
            }
            if (!listener.isActiveAndEnabled || !PromptOpen || Duplicate || string.IsNullOrEmpty(original) ||
                RowKey != original) return null;

            // ButtonDialog can be a full-screen blocker. Use its actual rendered
            // prompt text for placement, independent of resolution and language.
            var canvas = prompt.GetComponentInParent<Canvas>();
            if (!canvas || !canvas.isActiveAndEnabled) return null;
            var root = canvas.rootCanvas;
            if (!root || !root.isActiveAndEnabled || root.renderMode == RenderMode.WorldSpace || root.targetDisplay != 0)
                return null;
            var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
            if (root.renderMode != RenderMode.ScreenSpaceOverlay &&
                (!cam || !cam.isActiveAndEnabled || cam.targetTexture || cam.targetDisplay != 0)) return null;
            int top = panel.H, bottom = 0;
            foreach (var text in prompt.GetComponentsInChildren<Graphic>())
            {
                if (!VisibleGraphic(text) || string.IsNullOrEmpty(Observe.Field(text, "m_text") as string)) continue;
                foreach (var group in text.GetComponentsInParent<CanvasGroup>())
                    if (group.alpha <= 0) return null;
                text.rectTransform.GetWorldCorners(fieldCorners);
                foreach (var corner in fieldCorners)
                {
                    if (cam && cam.WorldToScreenPoint(corner).z <= 0) return null;
                    var p = RectTransformUtility.WorldToScreenPoint(cam, corner);
                    if (!(p.x >= 0 && p.x <= panel.W)) return null;
                    top = Math.Min(top, Mathf.FloorToInt(panel.H - p.y));
                    bottom = Math.Max(bottom, Mathf.CeilToInt(panel.H - p.y));
                }
            }
            grid = KeyGrid.Place(panel.W,panel.H,top,bottom,keyWidth.Value,keyHeight.Value,keyInset.Value,true);
            return grid.W > 0 ? listener : null;
        }

        bool PostBinding(int vk, bool up)
        {
            if (up && !Win32.IsGameWindow(bindingWindow)) return true;
            if (!up)
            {
                bindingWindow = Win32.GetForegroundWindow();
                scan = (int)Win32.MapVirtualKey((uint)vk, 0);
                sentKey = (KeyCode)Enum.Parse(typeof(KeyCode), binding.Requested);
                if (scan == 0 || Win32.MapVirtualKey((uint)scan, 1) != vk ||
                    !Application.isFocused || !Win32.ForegroundGame(bindingWindow) ||
                    UnityEngine.Input.anyKey || UnityEngine.Input.GetKey(sentKey)) return false;
            }
            return Win32.PostMessage(bindingWindow, up ? Win32.WM_KEYUP : Win32.WM_KEYDOWN,
                (IntPtr)vk, (IntPtr)KeyNames.KeyLParam(scan, up));
        }

        JsonLine BindingLog(string action) => new JsonLine().Str("kind","keyboard-binding").Str("event",action)
            .Int("row",listener ? listener.GetInstanceID() : 0).Str("before",binding.Before)
            .Str("requested",binding.Requested).Bool("cancel",binding.Cancel);

        void RequestBinding(char cap, string context, bool back)
        {
            if (listener != editing || !BindingWaiting(context) || !Listening || !PromptOpen || Duplicate ||
                FindListener(out var other) != listener || RowKey != original) return;
            bool sent = binding.Begin(cap,original,other,Time.realtimeSinceStartup,PostBinding);
            var row = BindingLog("request").Bool("posted",sent).Bool("back",back);
            if (!back) row.Int("hand",keys.Hand).Int("x",beam[keys.Hand].X).Int("y",beam[keys.Hand].Y);
            keys.Reset();
            plugin.Records.Write(row);
        }

        void SampleBinding(string context)
        {
            bool same = context == bindingContext && listener && listener.isActiveAndEnabled &&
                prompt && keyLabel && (Observe.Field(listener,"ButtonDialog") as RectTransform) == prompt &&
                (Observe.Field(listener,"keyLabel") as Graphic) == keyLabel &&
                Win32.ForegroundGame(bindingWindow) && Application.isFocused;
            bool down = UnityEngine.Input.GetKeyDown(sentKey);
            bool held = UnityEngine.Input.GetKey(sentKey);
            bool up = UnityEngine.Input.GetKeyUp(sentKey);
            bool listening = Listening, visible = PromptOpen, duplicate = Duplicate;
            bool closed = same && !listening && !visible && !BindingWaiting(context);
            string after = RowKey;
            float timeout = bindingTimeout.Value;
            string result = binding.Poll(PostBinding,Time.realtimeSinceStartup,
                float.IsNaN(timeout) ? (float)bindingTimeout.DefaultValue : timeout,
                same,down,held,up,closed,duplicate,after);
            if (down || up || result != null)
                plugin.Records.Write(BindingLog("sample").Bool("unityDown",down).Bool("unityHeld",held)
                    .Bool("unityUp",up).Bool("upPending",binding.OwesUp));
            if (result != null)
                plugin.Records.Write(BindingLog("result").Str("status",result).Str("after",after)
                    .Bool("listening",listening).Bool("prompt",visible).Bool("duplicate",duplicate)
                    .Bool("sawDown",binding.SawDown).Bool("sawUp",binding.SawUp));
        }
    }
}
