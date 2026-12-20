using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MechanicusVr.Core
{
    // One JSON object per line for probe and driver records (.NET 3.5 has no JSON writer).
    public class JsonLine
    {
        readonly StringBuilder sb = new StringBuilder("{");
        bool any;

        public JsonLine Str(string key, string value)
        {
            Key(key);
            if (value == null) sb.Append("null"); else Quote(value);
            return this;
        }

        public JsonLine Num(string key, double value)
        {
            Key(key);
            if (double.IsNaN(value) || double.IsInfinity(value)) sb.Append("null");
            else sb.Append(value.ToString("R", CultureInfo.InvariantCulture));
            return this;
        }

        public JsonLine Int(string key, long value)
        {
            Key(key);
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        public JsonLine Bool(string key, bool value)
        {
            Key(key);
            sb.Append(value ? "true" : "false");
            return this;
        }

        public JsonLine Strs(string key, IEnumerable<string> values)
        {
            Key(key);
            sb.Append('[');
            bool first = true;
            foreach (var v in values)
            {
                if (!first) sb.Append(',');
                first = false;
                if (v == null) sb.Append("null"); else Quote(v);
            }
            sb.Append(']');
            return this;
        }

        // A nested object written by another JsonLine.
        public JsonLine Obj(string key, JsonLine value)
        {
            Key(key);
            sb.Append(value.ToString());
            return this;
        }

        public JsonLine Objs(string key, IEnumerable<JsonLine> values)
        {
            Key(key);
            sb.Append('[');
            bool first = true;
            foreach (var v in values)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(v.ToString());
            }
            sb.Append(']');
            return this;
        }

        public override string ToString() => sb.ToString() + "}";

        void Key(string key)
        {
            if (any) sb.Append(',');
            any = true;
            Quote(key);
            sb.Append(':');
        }

        void Quote(string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c == (char)0x2028 || c == (char)0x2029)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
