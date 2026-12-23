using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MechanicusVr
{
    // One instance for both hands and for scripted input. Call Tick then Pan
    // from Update, and Reset before disabling input or disposing the records.
    internal sealed class LaserMouse : IPointerSink
    {
        readonly Plugin plugin;
        readonly PointerDelivery pointer;
        readonly PointerPan pan;
        readonly MenuScan scan;
        KeyCode scanKey;
        readonly ConfigEntry<float> panEnter, panExit;
        readonly PointerCursor cursor = new PointerCursor();
        readonly ConfigEntry<float> delay, hold, timeout, tolerance, drag, deadZone, interval;
        readonly ConfigEntry<int> margin;
        readonly ConfigEntry<bool> uiScroll;
        readonly ConfigEntry<float> uiScrollDelta;

        IntPtr window;
        bool initial = true, hovering, observe, failedUp, traceFailed;
        string context, lastError;
        int lastX, lastY;

        public LaserMouse(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            pointer = new PointerDelivery(this);
            pan = new PointerPan(Key);
            scan = new MenuScan(Key);
            panEnter = config.Bind("LaserMouse", "PanDiagonalEnter", PointerPan.DefaultEnter,
                "Minimum smaller/larger stick axis ratio to start diagonal map travel (0 to 1, above zero).");
            panExit = config.Bind("LaserMouse", "PanDiagonalExit", PointerPan.DefaultExit,
                "Minimum axis ratio to stay diagonal (above zero, at most PanDiagonalEnter).");
            delay = config.Bind("LaserMouse", "PressDelay", pointer.Delay, "Seconds to hover before mouse down.");
            hold = config.Bind("LaserMouse", "MinimumHold", pointer.Hold, "Minimum mouse or Escape hold in seconds.");
            timeout = config.Bind("LaserMouse", "ResponseTimeout", pointer.Timeout, "Extra seconds to wait for Unity input.");
            tolerance = config.Bind("LaserMouse", "PixelTolerance", pointer.Tolerance, "Allowed Unity pixel error before pressing.");
            drag = config.Bind("LaserMouse", "DragPixels", pointer.DragPixels, "Motion in pixels before following a held ray.");
            deadZone = config.Bind("LaserMouse", "ScrollDeadZone", pointer.DeadZone, "Stick Y magnitude below which scrolling stops.");
            interval = config.Bind("LaserMouse", "ScrollInterval", pointer.WheelInterval, "Seconds per wheel notch at full stick.");
            uiScroll = config.Bind("LaserMouse", "UiScroll", false,
                "Route each laser wheel notch to the hovered Unity scroll handler instead of posting WM_MOUSEWHEEL.");
            uiScrollDelta = config.Bind("LaserMouse", "UiScrollDelta", 1f,
                "Positive Unity scroll delta per notch when UiScroll is enabled.");
            margin = config.Bind("LaserMouse", "EdgeMargin", 32, "Park centrally instead of restoring within this many pixels of an edge.");
        }

        internal bool Idle => pointer.CanTransfer;
        internal bool Armed(string context) => pointer.Armed(context) && CanEdgeHover;
        internal bool LeftHeld => pointer.LeftHeld;
        internal bool CanTransfer => pointer.CanTransfer && CanEdgeHover;

        public void Tick(bool active, int x, int y, bool pressed, bool back, float scroll, string context, float now,
            string target = null, bool unplug = false, bool neutralMiss = false, int assistedUnit = 0)
        {
            if (!plugin.HooksAllowed) return;
            if (wheelProbe != null && wheelProbe.Sample(Time.frameCount,now,
                this.context == context && active && !pressed && !back && CanEdgeHover,
                Input.mouseScrollDelta.y,ContentY)) FinishWheel();
            if (observe)
            {
                observe = false;
                Record("sample");
            }

            IntPtr foreground = Win32.GetForegroundWindow();
            if (!Application.isFocused || !Win32.ForegroundGame(foreground))
            {
                if (active || hovering) Error("game unfocused");
                Reset();
                return;
            }
            if (window != foreground)
            {
                Reset();
                if (failedUp) return;
                window = foreground;
            }
            this.context = context;
            pan.BeginFrame(true, context);
            if (active && !InClient(x, y))
            {
                lastX = x;
                lastY = y;
                Error("outside client");
                active = false;
            }
            bool rightHeld = Input.GetMouseButton(1);
            if (!active || (rightHeld && !pointer.RightHeld))
            {
                bool miss = neutralMiss && !active && !rightHeld && !Input.GetMouseButton(0);
                pointer.Tick(false, x, y, pressed, back, scroll, context, now, 0, 0, false, neutralMiss:miss);
                // Restoring a saved desktop pixel can point at a different tile.
                // Keep a safe interior hover, but never leave edge scrolling active.
                if (miss && cursor.Owned && PointerCursor.Interior(lastX,lastY,Screen.width,Screen.height,margin.Value))
                {
                    hovering = false;
                    return;
                }
                // Give the game one Update to consume an interrupted drag's up
                // before moving the desktop cursor to the parking position.
                if (!Input.GetMouseButton(0) && !rightHeld) Park(initial);
                initial = hovering = false;
                return;
            }
            initial = false;
            pointer.Delay = Setting(delay);
            pointer.Hold = Setting(hold);
            pointer.Timeout = Setting(timeout, true);
            pointer.Tolerance = Setting(tolerance);
            pointer.DragPixels = Setting(drag);
            pointer.DeadZone = Mathf.Clamp01(Setting(deadZone));
            pointer.WheelInterval = Setting(interval);
            pointer.UiScroll = uiScroll.Value;
            var m = Input.mousePosition;
            // BoardProjection.Target casts the integer pixel at height-1-y.
            // Compare that exact sample for an assist. Preserve the ordinary UI convention.
            float sampleY = assistedUnit != 0 ? Screen.height - 1 - m.y : Screen.height - m.y;
            pointer.Tick(true, x, y, pressed, back, scroll, context, now, m.x, sampleY,
                Input.GetMouseButton(0), target, unplug, assistedUnit:assistedUnit);
            if (pointer.Error != null) Error(pointer.Error);
        }

        static float Setting(ConfigEntry<float> entry, bool positive = false)
        {
            float value = entry.Value;
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0 || (positive && value == 0))
                return (float)entry.DefaultValue;
            return value;
        }

        // Independent of whether a laser intersects the map. Pass zero for
        // each axis in the stick dead zone and active=false outside the map.
        public void Pan(bool active, float x, float y)
        {
            active = active && context == PointerPan.Map && plugin.HooksAllowed && Focused();
            pan.EnterRatio = panEnter.Value;
            pan.ExitRatio = panExit.Value;
            pan.Pan(active, x, y, active ? GameBindings.Pan(plugin.Build) : default);
        }

        public void Scan(string current, bool fresh, bool down)
        {
            int vk = 0;
            if (down && MenuScan.Available(current) && current == context && Focused() &&
                GameBindings.TryNoosphere(plugin.Build, out var key, out var mapped))
            {
                if (!fresh || !Input.GetKey(key)) vk = mapped;
                if (fresh) scanKey = key;
            }
            scan.Update(current, fresh, down, vk);
        }

        public void Reset()
        {
            FinishWheel(true);
            failedUp = false;
            pointer.Reset();
            pan.Reset();
            scan.Reset();
            if (Focused() && !Input.GetMouseButton(0) && !Input.GetMouseButton(1)) Park(false);
            else cursor.Forget();
            hovering = false;
            initial = true;
            if (!failedUp) window = IntPtr.Zero;
        }

        // A pan request is a hover through Tick. It may neither acquire
        // desktop focus nor move the cursor during a physical button hold.
        internal bool CanEdgeHover => plugin.HooksAllowed && Focused() && !pointer.RightHeld &&
            !Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2) &&
            !Input.GetKey(KeyCode.Escape);

        bool Focused() => window != IntPtr.Zero && Application.isFocused && Win32.ForegroundGame(window);

        bool InClient(int x, int y) => Win32.GetClientRect(window, out var r) &&
            PointerCursor.Inside(x, y, r.Right, r.Bottom);

        bool Target(int x, int y, out Win32.Point screen)
        {
            screen = new Win32.Point { X = x, Y = y };
            return Focused() && InClient(x, y) && Win32.ClientToScreen(window, ref screen) &&
                Win32.WindowFromPoint(screen) == window;
        }

        // Unity polls the desktop cursor. A posted WM_MOUSEMOVE is insufficient.
        bool Move(int x, int y, bool own)
        {
            if (!Win32.GetCursorPos(out var before) || !Target(x, y, out var p))
                return Error("cursor target unavailable");
            bool set = p.X != before.X || p.Y != before.Y;
            if (set && !Win32.SetCursorPos(p.X, p.Y))
                return Error("SetCursorPos failed");
            if (own) cursor.Moved(before.X, before.Y, p.X, p.Y);
            bool read = Win32.GetCursorPos(out var actual);
            if (!read || actual.X != p.X || actual.Y != p.Y)
                return Error("cursor clipped or moved", PointerCursor.Miss(x, y, own, set, read,
                    actual.X == before.X && actual.Y == before.Y));
            return true;
        }

        void Park(bool first)
        {
            if (!first && !cursor.Owned) return;
            var origin = new Win32.Point();
            if (!Win32.GetClientRect(window, out var r) || !Win32.ClientToScreen(window, ref origin) ||
                !Win32.GetCursorPos(out var current))
            {
                cursor.Forget();
                return;
            }
            if (cursor.Park(current.X, current.Y, origin.X, origin.Y, r.Right, r.Bottom,
                Math.Max(0, margin.Value), first, out int x, out int y) && Move(x, y, false))
            {
                lastX = x;
                lastY = y;
                Record("park");
            }
        }

        bool IPointerSink.Send(PointerEvent action, int x, int y, bool held)
        {
            bool release = action == PointerEvent.Up || action == PointerEvent.RightUp;
            if (release && WindowGone()) return true;
            if (action == PointerEvent.EscapeDown || action == PointerEvent.EscapeUp)
                return Key(0x1B, action == PointerEvent.EscapeDown);

            int param = KeyNames.MouseLParam(x, y);
            int flags = held ? Win32.MK_LBUTTON : 0;
            uint message;
            switch (action)
            {
                case PointerEvent.Move:
                    if (!Move(x, y, true)) return false;
                    message = Win32.WM_MOUSEMOVE;
                    break;
                case PointerEvent.Down:
                    if (!Target(x, y, out _)) return Error("press target unavailable");
                    message = Win32.WM_LBUTTONDOWN;
                    break;
                case PointerEvent.Up:
                    message = Win32.WM_LBUTTONUP;
                    break;
                case PointerEvent.RightDown:
                    if (!Target(x, y, out _)) return Error("cancel target unavailable");
                    flags = Win32.MK_RBUTTON;
                    message = Win32.WM_RBUTTONDOWN;
                    break;
                case PointerEvent.RightUp:
                    flags = 0;
                    message = Win32.WM_RBUTTONUP;
                    break;
                case PointerEvent.WheelUp:
                case PointerEvent.WheelDown:
                case PointerEvent.UiScrollUp:
                case PointerEvent.UiScrollDown:
                    return Scroll(action,x,y);
                default: return Error("unknown pointer event");
            }
            lastX = x;
            lastY = y;
            if (!Post(message, flags, param, release)) return false;
            if (!hovering || action != PointerEvent.Move)
            {
                Record(action.ToString());
                observe = true;
            }
            hovering = true;
            return true;
        }

        readonly List<RaycastResult> wheelHits = new List<RaycastResult>();
        PointerWheelProbe wheelProbe;
        ScrollRect wheelList;
        RectTransform wheelContent;
        JsonLine wheelResult;

        // Never attribute a different list's offset to this notch.
        float? ContentY => wheelList && wheelList.isActiveAndEnabled && wheelContent &&
            wheelList.content == wheelContent && wheelContent.gameObject.activeInHierarchy
                ? (float?)wheelContent.anchoredPosition.y : null;

        bool Scroll(PointerEvent action, int x, int y)
        {
            FinishWheel();
            if (!CanEdgeHover || !Target(x,y,out var screen)) return Error("wheel target unavailable");

            bool ui = action == PointerEvent.UiScrollUp || action == PointerEvent.UiScrollDown;
            float delta = PointerWheelProbe.Delta(action,Setting(uiScrollDelta,true));
            var es = EventSystem.current;
            PointerEventData data = null;
            GameObject hit = null, handler = null;
            if (es)
            {
                // Match the pointer module: first raycast only. Never search
                // through an overlay for a list behind the hovered object.
                data = new PointerEventData(es) {
                    pointerId = -1, position = Input.mousePosition, scrollDelta = new Vector2(0,delta)
                };
                wheelHits.Clear();
                es.RaycastAll(data,wheelHits);
                if (wheelHits.Count != 0)
                {
                    data.pointerCurrentRaycast = wheelHits[0];
                    hit = data.pointerEnter = wheelHits[0].gameObject;
                    if (hit) handler = ExecuteEvents.GetEventHandler<IScrollHandler>(hit);
                }
                wheelHits.Clear();
            }
            if (ui && !handler) return Error("no hovered scroll handler");
            var list = hit ? hit.GetComponentInParent<ScrollRect>() : null;
            wheelList = list;
            wheelContent = list ? list.content : null;
            var before = ContentY;
            float? overflow = null;
            if (wheelContent)
            {
                var viewport = list.viewport ? list.viewport : list.transform as RectTransform;
                if (viewport) overflow = wheelContent.rect.height - viewport.rect.height;
            }
            var result = new JsonLine().Str("kind","laser-mouse").Str("event","wheel-result")
                .Str("context",context).Str("route",ui ? "ui" : "window")
                .Int("requestFrame",Time.frameCount).Int("x",x).Int("y",y).Num("delta",delta)
                .Str("hit",hit ? Probe.PathOf(hit.transform) : null)
                .Str("handler",handler ? Probe.PathOf(handler.transform) : null);
            if (list) result.Num("sensitivity",list.scrollSensitivity);
            if (overflow.HasValue) result.Num("overflowY",overflow.Value);
            if (before.HasValue) result.Num("contentBefore",before.Value);

            if (ui)
            {
                if (!Focused() || EventSystem.current != es) return Error("scroll target changed");
                if (!ExecuteEvents.ExecuteHierarchy(hit,data,ExecuteEvents.scrollHandler))
                    return Error("scroll event unhandled");
            }
            else
            {
                // WM_MOUSEWHEEL alone expects signed screen coordinates.
                if (!Post(Win32.WM_MOUSEWHEEL,PointerCursor.WheelParam(delta > 0,false),
                    KeyNames.MouseLParam(screen.X,screen.Y),false)) return false;
            }
            wheelResult = result;
            wheelProbe = new PointerWheelProbe(Time.frameCount,Time.realtimeSinceStartup,pointer.Timeout,before);
            lastError = null;
            Record(action.ToString());
            observe = true;
            return true;
        }

        void FinishWheel(bool interrupted = false)
        {
            if (wheelProbe == null)
            {
                wheelList = null;
                wheelContent = null;
                return;
            }
            var p = wheelProbe;
            var line = wheelResult;
            wheelProbe = null;
            wheelResult = null;
            wheelList = null;
            wheelContent = null;
            interrupted |= p.Interrupted;
            line.Int("samples",p.Samples).Num("wheelPeak",p.Peak).Bool("interrupted",interrupted);
            if (!interrupted && p.Motion.HasValue)
                line.Num("contentAfter",p.After.Value).Num("movedY",p.Motion.Value);
            Write(line);
        }

        bool Key(int vk, bool down)
        {
            if (!down && WindowGone()) return true;
            int scan = (int)Win32.MapVirtualKey((uint)vk, 0);
            if (!Post(down ? Win32.WM_KEYDOWN : Win32.WM_KEYUP, vk, GameBindingLookup.KeyLParam(vk, scan, !down), !down))
                return false;
            string name = vk == 0x1B ? "Escape" : vk == 0x20 ? "Space" : vk == 8 ? "Backspace" :
                vk == 0x25 ? "LeftArrow" : vk == 0x26 ? "UpArrow" : vk == 0x27 ? "RightArrow" :
                vk == 0x28 ? "DownArrow" : ((char)vk).ToString();
            Record(name + (down ? "Down" : "Up"));
            observe = true;
            return true;
        }

        // A destroyed window has nothing left to release. Drop the debt
        // without reporting a successful delivery to a stale HWND.
        bool WindowGone()
        {
            if (Win32.IsGameWindow(window)) return false;
            Error("release skipped: game window gone");
            return true;
        }

        bool Post(uint message, int flags, int param, bool release)
        {
            // Only releases may go to the original window after losing focus.
            if (!release && !Focused()) return Error("game unfocused");
            if (Win32.PostMessage(window, message, (IntPtr)flags, (IntPtr)param))
            {
                lastError = null;
                return true;
            }
            if (release) failedUp = true;
            return Error("PostMessage " + message + " failed " + Marshal.GetLastWin32Error());
        }

        bool Error(string reason, JsonLine attempt = null)
        {
            if (lastError != reason) Record("error", reason, attempt);
            lastError = reason;
            return false;
        }

        // A sample is Unity input, not evidence that the game acted on it.
        void Record(string action, string error = null, JsonLine attempt = null)
        {
            var m = Input.mousePosition;
            var line = new JsonLine().Str("kind", "laser-mouse").Str("event", action).Str("context", context)
                .Int("x", lastX).Int("y", lastY).Num("unityX", m.x).Num("unityY", Screen.height - m.y)
                .Bool("buttonHeld", Input.GetMouseButton(0)).Bool("rightHeld", Input.GetMouseButton(1))
                .Bool("escapeHeld", Input.GetKey(KeyCode.Escape))
                .Bool("focused", Application.isFocused).Bool("foreground", Focused());
            if (error != null) line.Str("error", error);
            if (attempt != null) line.Obj("attempt", attempt);
            if (action == "sample")
                line.Num("wheel", Input.mouseScrollDelta.y)
                    .Bool("w", Input.GetKey(KeyCode.W)).Bool("a", Input.GetKey(KeyCode.A))
                    .Bool("s", Input.GetKey(KeyCode.S)).Bool("d", Input.GetKey(KeyCode.D));
            var map = pan.Bindings;
            if (action == "sample" && scanKey != KeyCode.None)
                line.Str("scanKey",scanKey.ToString()).Bool("scanHeld",Input.GetKey(scanKey))
                    .Bool("scanDown",Input.GetKeyDown(scanKey)).Bool("scanUp",Input.GetKeyUp(scanKey));
            if (action == "sample" && map.Valid)
                line.Bool("panLeft", Input.GetKey((KeyCode)map.Left)).Bool("panRight", Input.GetKey((KeyCode)map.Right))
                    .Bool("panDown", Input.GetKey((KeyCode)map.Down)).Bool("panUp", Input.GetKey((KeyCode)map.Up));
            Write(line);
        }

        void Write(JsonLine line)
        {
            // A logging failure after a successful down must not stop its
            // caller from remembering which keys/buttons need releasing.
            try { plugin.Records.Write(line); }
            catch (Exception e)
            {
                if (!traceFailed) plugin.Log.LogWarning("Laser probe failed: " + e.Message);
                traceFailed = true;
            }
        }
    }
}
