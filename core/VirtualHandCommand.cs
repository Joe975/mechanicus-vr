using System;
using System.Globalization;

namespace MechanicusVr.Core
{
    // One complete hands.txt line. Parsing never invokes the target resolver or changes a hand.
    internal sealed class VirtualHandCommand
    {
        public readonly int Line;
        public readonly string Text, Marker;
        public int Hand = 1;
        public string Verb, Button;
        public int X, Y;
        public Vec3 Position, Direction;
        public float StickX, StickY, Level, Seconds;
        public bool Pulse, Hold;

        public VirtualHandCommand(int line, string text)
        {
            Line = line;
            Text = text;
            int at = text.LastIndexOf('@');
            if (at > 0 && char.IsWhiteSpace(text[at - 1]) && at + 1 < text.Length &&
                text.IndexOfAny(new[] { ' ', '\t' }, at) < 0)
                Marker = text.Substring(at + 1);
        }

        public bool Parse(float clickSeconds, float recenterSeconds)
        {
            var a = Text.ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            int end = a.Length - (Marker == null ? 0 : 1);
            int i = 0;
            if (a[i] == "l" || a[i] == "r") Hand = a[i++] == "l" ? 0 : 1;
            if (i >= end) return false;
            Verb = a[i++];
            int n = end - i;
            switch (Verb)
            {
                case "wait":
                    return n == 1 && Number(a[i], out Seconds) && Seconds >= 0;
                case "release":
                    return n == 0;
                case "stick":
                    return n == 2 && Number(a[i], out StickX) && Math.Abs(StickX) <= 1 &&
                        Number(a[i + 1], out StickY) && Math.Abs(StickY) <= 1;
                case "pose":
                case "glove":
                    return n == 6 && Vector(a, i, out Position) && Vector(a, i + 3, out Direction);
                case "recenter":
                    Button = "back";
                    Pulse = Hold = true;
                    Seconds = recenterSeconds;
                    return n == 0;
                case "panel":
                case "world":
                    if (n < 2 || !Pixel(a[i++], out X) || !Pixel(a[i++], out Y)) return false;
                    if (i == end || (i + 1 == end && a[i] == "hover")) return true;
                    Button = "select";
                    break;
                case "select":
                case "confirm":
                case "back":
                case "grip":
                case "stickclick":
                case "touch":
                    Button = Verb;
                    break;
                default:
                    return false;
            }

            if (i == end || (i + 1 == end && a[i] == "click"))
            {
                Pulse = true;
                Seconds = clickSeconds;
                return true;
            }
            if (i + 2 == end && a[i] == "hold")
            {
                Pulse = Hold = true;
                return Number(a[i + 1], out Seconds) && Seconds > 0;
            }
            if (i + 1 != end) return false;
            if (a[i] == "down") { Level = 1; return true; }
            if (a[i] == "up") return true;
            return Number(a[i], out Level) && Level >= 0 && Level <= 1;
        }

        static bool Pixel(string value, out int pixel) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out pixel);

        static bool Number(string value, out float f) =>
            float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out f) && Finite(f);

        public static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        static bool Vector(string[] a, int i, out Vec3 v)
        {
            v = Vec3.Zero;
            return Number(a[i], out v.X) && Number(a[i + 1], out v.Y) && Number(a[i + 2], out v.Z);
        }
    }
}
