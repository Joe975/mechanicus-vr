using System;

namespace MechanicusVr.Core
{
    internal enum GuideMenu { None, Main, Dungeon, Ark }

    // Logical panel pixels. The same fitted rectangle drives both the drawing
    // and the two hand rays, including displaced and resized panels.
    internal readonly struct GuideRect
    {
        public readonly float X, Y, W, H;
        public GuideRect(float x, float y, float w, float h)
        {
            X = x; Y = y; W = w; H = h;
        }
        public int CenterX => (int)(X + W / 2);
        public int CenterY => (int)(Y + H / 2);
        public bool Contains(int x, int y) =>
            x + .5f >= X && x + .5f < X + W && y + .5f >= Y && y + .5f < Y + H;
    }

    internal readonly struct GuideLayout
    {
        public readonly int Width, Height;
        public readonly float Scale;
        public GuideLayout(int width, int height, float size)
        {
            Width = width;
            Height = height;
            Scale = Math.Min(width / 1280f, height / 720f) * size;
        }
        public bool Same(GuideLayout other) =>
            Width == other.Width && Height == other.Height && Scale == other.Scale;
        public GuideRect Rect(float x, float y, float w, float h) =>
            new GuideRect(Width / 2f + (x-640)*Scale, Height / 2f + (y-360)*Scale, w*Scale, h*Scale);
        public GuideRect Close => Rect(974, 52, 226, 74);
        public GuideRect Settings => Rect(692, 52, 256, 74);
        // Keep the entire hint above the panel, even on a narrow display.
        public GuideRect Hint(float gap) =>
            new GuideRect(Width - 352*Scale, -(gap+80)*Scale, 332*Scale, 80*Scale);
    }

    internal struct GuideFrame
    {
        public string Context;
        public GuideLayout Layout;
        public int Window, Tracked, Triggers, OverClose;
        public GuideAction Left, Right;
        public GuideAction Target(int hand) => (OverClose & hand) != 0 ? GuideAction.Close :
            hand == 1 ? Left : hand == 2 ? Right : GuideAction.None;
        public bool Toggle, Back, Busy;
    }

    internal sealed class ControlGuide
    {
        public static GuideMenu Menu(string context)
        {
            // Contexts are ordered by layer. A child such as Load, Settings or
            // Warning must never inherit its parent's stick click.
            if (context == "GameContextMainMenu") return GuideMenu.Main;
            if (string.IsNullOrEmpty(context)) return GuideMenu.None;
            if (context == "GameContextDungeonPauseMenu" ||
                context.EndsWith(" GameContextDungeonPauseMenu", StringComparison.Ordinal)) return GuideMenu.Dungeon;
            if (context == "GameContextArkPauseMenu" ||
                context.EndsWith(" GameContextArkPauseMenu", StringComparison.Ordinal)) return GuideMenu.Ark;
            return GuideMenu.None;
        }

        public bool Visible { get; private set; }
        public bool Hint { get; private set; }
        public bool Capturing => Visible || draining;
        public GuideFrame Frame { get; private set; }
        public int Press { get; private set; }
        public GuideAction Origin { get; private set; }
        public GuideAction Click { get; private set; }
        public string Reason { get; private set; }
        bool painted, draining;
        int previous;

        public void Painted() => painted = Visible;

        public void Reset(string reason)
        {
            if (Visible) { draining = true; Reason = reason; }
            Hint = Visible = painted = false;
            previous = Press = 0;
            Origin = Click = GuideAction.None;
            Frame = default;
        }

        // True owns the full input frame, even if a laser misses the card.
        // Drain a neutral frame after close so neither the release nor a second
        // held control becomes a click, Back, grip or stick action on the menu.
        public bool Update(GuideFrame f)
        {
            Click = GuideAction.None;
            GuideMenu menu = Menu(f.Context);
            bool ready = menu != GuideMenu.None && f.Window != 0 && f.Tracked != 0;
            bool idle = !f.Busy && !f.Back && f.Triggers == 0;
            Hint = false;
            if (draining)
            {
                if (idle && !f.Toggle) draining = false;
                return true;
            }
            if (!Visible)
            {
                Frame = f;
                if (!ready) return false;
                Hint = menu == GuideMenu.Main;
                if (!f.Toggle || (f.Tracked & 1) == 0 || f.Busy || f.Back) return false;
                Hint = false;
                if (f.Triggers != 0)
                {
                    // An ambiguous opening chord is neither a toggle nor a menu click.
                    draining = true;
                    return true;
                }
                Visible = true;
                Reason = "open";
                return true;
            }
            if (!ready || f.Context != Frame.Context || f.Window != Frame.Window ||
                f.Tracked != Frame.Tracked || !Frame.Layout.Same(f.Layout) || !painted)
                Reset("interrupted");
            else if (f.Back || f.Toggle) Reset(f.Back ? "back" : "stick");
            else
            {
                painted = false;
                Frame = f;
                if (f.Busy || f.Triggers == 3) Press = 0;
                else if (previous == 0 && f.Triggers != 0)
                {
                    Origin = f.Target(f.Triggers & f.Tracked);
                    Press = Origin == GuideAction.None ? 0 : f.Triggers;
                }
                else if (Press != 0)
                {
                    if (f.Target(Press) != Origin || (f.Triggers != 0 && f.Triggers != Press)) Press = 0;
                    else if (f.Triggers == 0)
                    {
                        Press = 0;
                        if (Origin == GuideAction.Close) Reset("close");
                        else Click = Origin;
                    }
                }
                previous = f.Triggers;
            }
            return true;
        }
    }
}
