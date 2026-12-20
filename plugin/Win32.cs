using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MechanicusVr
{
    // Window-message input for the laser and the flat test driver.
    internal static class Win32
    {
        public const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_MOUSEMOVE = 0x0200,
            WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202,
            WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205, WM_MOUSEWHEEL = 0x020A;
        public const int MK_LBUTTON = 0x0001, MK_RBUTTON = 0x0002;

        [DllImport("user32.dll", SetLastError = true)] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref Point p);

        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);

        // Put the desktop cursor on a client pixel of the window; returns where it was.
        public static void CursorTo(IntPtr hwnd, int x, int y, out Point previous)
        {
            GetCursorPos(out previous);
            var p = new Point { X = x, Y = y };
            ClientToScreen(hwnd, ref p);
            SetCursorPos(p.X, p.Y);
        }

        static IntPtr cached;
        static readonly uint self = (uint)Process.GetCurrentProcess().Id;
        static readonly StringBuilder className = new StringBuilder(64);

        // Called on Unity's main thread. Check even cached handles: Windows can
        // recycle an HWND, including while the mod owes the old window an up.
        public static bool IsGameWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid != self)
                return false;
            const string unity = "UnityWndClass";
            className.Length = 0;
            if (GetClassName(hwnd, className, className.Capacity) != unity.Length) return false;
            for (int i = 0; i < unity.Length; i++)
                if (className[i] != unity[i]) return false;
            return true;
        }

        public static bool ForegroundGame(IntPtr hwnd) =>
            GetForegroundWindow() == hwnd && IsGameWindow(hwnd) && IsWindowVisible(hwnd);

        // The visible UnityWndClass window owned by this process.
        public static IntPtr GameWindow()
        {
            if (IsGameWindow(cached) && IsWindowVisible(cached)) return cached;
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                if (!IsGameWindow(h) || !IsWindowVisible(h)) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            cached = found;
            return found;
        }
    }
}
