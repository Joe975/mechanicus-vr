using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MechanicusVr
{
    // Test-run-only driver: reads commands appended to <run>/commands.txt (see core/Driver.cs).
    // "click" sends pointer events straight to a uGUI button. That navigates menus without
    // taking over the desktop mouse, but it bypasses the game's input path, so it is never
    // evidence that the VR input route works.
    internal class FlatDriver
    {
        readonly Plugin plugin;
        readonly Probe probe;
        readonly string commandsPath;
        readonly Queue<DriverCommand> queue = new Queue<DriverCommand>();
        int consumed;
        float nextRead, waitUntil;

        public FlatDriver(Plugin plugin, Probe probe, string commandsPath)
        {
            this.plugin = plugin;
            this.probe = probe;
            this.commandsPath = commandsPath;
        }

        public void Tick(float now)
        {
            if (now >= nextRead)
            {
                nextRead = now + 0.25f;
                ReadCommands();
            }
            TickPending(now);
            if (now < waitUntil) return;
            if (untilButtons >= 0f)
            {
                if (Selectables(out _, out _).Count > 0) { Result("until-buttons", true, "after " + (now - untilStart).ToString("0.0") + " s"); untilButtons = -1f; }
                else if (now >= untilButtons) { Result("until-buttons", false, "no interactable button within the limit"); untilButtons = -1f; }
                return;
            }
            if (untilTarget != null)
            {
                Selectables(out var up, out var ul);
                int hit = ButtonMatch.Find(up, ul, untilTarget, out _);
                if (hit >= 0) { Result("until " + untilTarget, true, "after " + (now - untilStart).ToString("0.0") + " s: " + up[hit]); untilTarget = null; }
                else if (now >= untilLimit) { Result("until " + untilTarget, false, "not present within the limit"); untilTarget = null; }
                return;
            }
            if (clickWhile != null)
            {
                var found = Selectables(out var cp, out var cl);
                int hit = ButtonMatch.Find(cp, cl, clickWhileTarget, out _);
                switch (clickWhile.Update(now, hit >= 0))
                {
                    case ClickWhileStep.Click: Press(found[hit].gameObject); break;
                    case ClickWhileStep.Done:
                        Result("click-while " + clickWhileTarget, true, clickWhile.Clicks + " clicks");
                        clickWhile = null;
                        break;
                    case ClickWhileStep.Fail:
                        Result("click-while " + clickWhileTarget, false, "still present at the limit after " + clickWhile.Clicks + " clicks");
                        clickWhile = null;
                        break;
                }
                return;
            }
            if (queue.Count == 0) return;
            Run(queue.Dequeue(), now);   // one command per frame
        }

        float untilButtons = -1f, untilStart, untilLimit;
        string untilTarget, clickWhileTarget;
        ClickWhile clickWhile;

        void ReadCommands()
        {
            if (!File.Exists(commandsPath)) return;
            string[] lines;
            try
            {
                using (var stream = new FileStream(commandsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                    lines = reader.ReadToEnd().Replace("\r\n", "\n").Split('\n');
            }
            catch (IOException) { return; }   // try again on the next read
            // A final line without a newline may still be being written.
            int complete = lines.Length - 1;
            var whole = new string[complete];
            Array.Copy(lines, whole, complete);
            foreach (var line in DriverCommand.NewLines(whole, ref consumed))
            {
                if (DriverCommand.TryParse(line, out var command, out var error)) queue.Enqueue(command);
                else if (error != "empty") Result(line, false, error);
            }
        }

        void Run(DriverCommand c, float now)
        {
            switch (c.Verb)
            {
                case Verb.Wait:
                    waitUntil = now + c.Seconds;
                    Result("wait", true, null);
                    break;
                case Verb.Probe:
                    probe.Observe(true);
                    Result("probe", true, null);
                    break;
                case Verb.Shot:
                    string file = Path.Combine(plugin.RunDir, c.Arg + ".png");
                    ScreenCapture.CaptureScreenshot(file);
                    Result("shot " + c.Arg, true, file);
                    // The file is written at the end of a later frame; a quit straight after loses it.
                    waitUntil = now + 0.5f;
                    break;
                case Verb.UntilButtons:
                    untilStart = now;
                    untilButtons = now + c.Seconds;
                    break;
                case Verb.Until:
                    untilStart = now;
                    untilLimit = now + c.Seconds;
                    untilTarget = c.Arg;
                    break;
                case Verb.ClickWhile:
                    clickWhile = new ClickWhile(now, c.Seconds);
                    clickWhileTarget = c.Arg;
                    break;
                case Verb.Buttons:
                    ListButtons();
                    break;
                case Verb.Click:
                    Click(c.Arg);
                    break;
                case Verb.Quit:
                    Result("quit", true, null);
                    Application.Quit();
                    break;
                case Verb.Mouse:
                case Verb.Key:
                    PostInput(c, now);
                    break;
                case Verb.Eyes:
                    // Written (and reported) after the next eye render; nothing if VR is off.
                    plugin.Xr.Stereo.RequestSnapshot(Path.Combine(plugin.RunDir, c.Arg));
                    waitUntil = now + 0.5f;
                    break;
                case Verb.TimeScale:
                    Time.timeScale = c.Seconds;
                    Result("timescale " + c.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), true, null);
                    break;
                case Verb.Head:
                    plugin.Xr.Stereo.SetHeadPath(c.Arg);
                    Result("head " + c.Arg, true, null);
                    break;
                case Verb.Mirror:
                    Mirror(c.Arg);
                    waitUntil = now + 1f;
                    break;
            }
        }

        // Window-message input: reaches the game's own Input.* reads without moving the desktop
        // cursor or needing focus. The release is posted a few frames later so the game sees a
        // press on one frame and a release on another.
        void PostInput(DriverCommand c, float now)
        {
            IntPtr hwnd = Win32.GameWindow();
            string what = c.Verb == Verb.Mouse ? "mouse " + c.X + " " + c.Y : "key " + c.Arg;
            if (hwnd == IntPtr.Zero) { Result(what, false, "no game window found"); return; }
            if (c.Verb == Verb.Mouse)
            {
                IntPtr pos = (IntPtr)KeyNames.MouseLParam(c.X, c.Y);
                // Unity reads the pointer position from the desktop cursor, not from posted
                // WM_MOUSEMOVE (run 20261220-164649: posted 640,655, Unity saw 1212,340). So the
                // cursor is put on the target for the click and put back after the release.
                Win32.CursorTo(hwnd, c.X, c.Y, out savedCursor);
                Win32.PostMessage(hwnd, Win32.WM_MOUSEMOVE, IntPtr.Zero, pos);
                pendingAt = now + 0.05f;
                pending = () => Win32.PostMessage(hwnd, Win32.WM_LBUTTONDOWN, (IntPtr)Win32.MK_LBUTTON, pos);
                pending2 = () =>
                {
                    // What the game sees while the button is down (Unity's origin is bottom-left).
                    var m = Input.mousePosition;
                    plugin.Records.Write(new JsonLine().Str("kind", "driver-input").Int("x", c.X).Int("y", c.Y)
                        .Num("unityX", m.x).Num("unityY", Screen.height - m.y).Bool("buttonHeld", Input.GetMouseButton(0))
                        .Bool("focused", Application.isFocused));
                    Win32.PostMessage(hwnd, Win32.WM_LBUTTONUP, IntPtr.Zero, pos);
                };
                pending3 = () => Win32.SetCursorPos(savedCursor.X, savedCursor.Y);
            }
            else
            {
                int scan = (int)Win32.MapVirtualKey((uint)c.X, 0);
                Win32.PostMessage(hwnd, Win32.WM_KEYDOWN, (IntPtr)c.X, (IntPtr)KeyNames.KeyLParam(scan, false));
                pendingAt = now + 0.1f;
                pending = () => Win32.PostMessage(hwnd, Win32.WM_KEYUP, (IntPtr)c.X, (IntPtr)KeyNames.KeyLParam(scan, true));
                pending2 = null;
                pending3 = null;
            }
            waitUntil = now + 0.4f;
            Result(what, true, "posted to window 0x" + hwnd.ToInt64().ToString("X"));
        }

        Action pending, pending2, pending3;
        Win32.Point savedCursor;
        float pendingAt;

        public void TickPending(float now)
        {
            if (pending == null || now < pendingAt) return;
            pending();
            pending = pending2;
            pending2 = pending3;
            pending3 = null;
            pendingAt = now + 0.1f;
        }

        // SteamVR's own mirror of both eyes, from a separate OpenVR background process.
        void Mirror(string name)
        {
            string exe = plugin.MirrorCapture.Value;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { Result("mirror " + name, false, "[Test] MirrorCapture not set or missing: " + exe); return; }
            try
            {
                var info = new System.Diagnostics.ProcessStartInfo(exe, "\"" + Path.Combine(plugin.RunDir, name) + "\" snap 4")
                { UseShellExecute = false, CreateNoWindow = true };
                var p = System.Diagnostics.Process.Start(info);
                Result("mirror " + name, true, "started PID " + p.Id);
            }
            catch (Exception e) { Result("mirror " + name, false, e.Message); }
        }

        void ListButtons()
        {
            var found = Selectables(out var paths, out var labels);
            var items = new List<JsonLine>();
            for (int i = 0; i < found.Count; i++)
                items.Add(new JsonLine().Str("path", paths[i]).Str("label", labels[i]).Str("type", found[i].GetType().Name));
            plugin.Records.Write(new JsonLine().Str("kind", "buttons").Objs("buttons", items));
        }

        void Click(string target)
        {
            var found = Selectables(out var paths, out var labels);
            int i = ButtonMatch.Find(paths, labels, target, out string reason);
            if (i < 0) { Result("click " + target, false, reason); return; }
            bool handled = Press(found[i].gameObject);
            Result("click " + target, handled, paths[i] + " (" + labels[i] + ")");
        }

        static bool Press(GameObject go)
        {
            var data = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(go, data, ExecuteEvents.pointerEnterHandler);
            ExecuteEvents.Execute(go, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(go, data, ExecuteEvents.pointerUpHandler);
            bool handled = ExecuteEvents.Execute(go, data, ExecuteEvents.pointerClickHandler);
            ExecuteEvents.Execute(go, data, ExecuteEvents.pointerExitHandler);
            return handled;
        }

        // Active, interactable selectables, with a hierarchy path and their visible text.
        static List<Selectable> Selectables(out List<string> paths, out List<string> labels)
        {
            var found = new List<Selectable>();
            paths = new List<string>();
            labels = new List<string>();
            foreach (var s in Selectable.allSelectables)
            {
                if (s == null || !s.IsActive() || !s.IsInteractable()) continue;
                found.Add(s);
                paths.Add(Probe.PathOf(s.transform));
                labels.Add(Label(s.gameObject));
            }
            return found;
        }

        static string Label(GameObject go)
        {
            var parts = new List<string>();
            foreach (var t in go.GetComponentsInChildren<Text>()) Add(parts, t.text);
            // TextMeshPro by reflection, so the plugin needn't reference the game's TMP build.
            foreach (var c in go.GetComponentsInChildren<Component>())
            {
                if (c == null) continue;
                var type = c.GetType();
                if (type.Name != "TextMeshProUGUI" && type.Name != "TextMeshPro") continue;
                var p = type.GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
                if (p != null) Add(parts, p.GetValue(c, null) as string);
            }
            return string.Join(" / ", parts.ToArray());
        }

        static void Add(List<string> parts, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var sb = new StringBuilder();
            bool space = false;
            foreach (char ch in text.Trim())
            {
                if (char.IsWhiteSpace(ch)) { if (!space) sb.Append(' '); space = true; }
                else { sb.Append(ch); space = false; }
            }
            if (sb.Length > 0) parts.Add(sb.ToString());
        }

        void Result(string command, bool ok, string detail)
        {
            plugin.Records.Write(new JsonLine().Str("kind", "driver").Str("command", command).Bool("ok", ok).Str("detail", detail));
        }
    }
}
