using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace MechanicusVr.Core
{
    // The controller gate compares the ordered names, including duplicates.
    // Keep only types between updates, never a game instance or a layer list.
    internal sealed class ContextText<T> where T : class
    {
        List<Type> previous = new List<Type>(), scratch = new List<Type>();
        string panel, table;
        bool cached;
        public string Current { get; private set; } = "";

        public void Read(object system, List<FieldInfo> fields, bool reuse)
        {
            if (reuse && system != null && Scan(system, fields))
            {
                if (cached && SameTypes()) return;
                var text = new StringBuilder();
                foreach (var type in scratch) Append(text, type.Name);
                Current = text.ToString();
                var swap = previous;
                previous = scratch;
                scratch = swap;
                cached = true;
            }
            else
            {
                cached = false;
                Current = system == null ? "" : Original(system, fields);
            }
            panel = table = null;
        }

        bool Scan(object system, List<FieldInfo> fields)
        {
            scratch.Clear();
            foreach (var field in fields)
            {
                object value = field.GetValue(system);
                if (value == null) continue;
                // A subclass could reimplement IEnumerable. Preserve the original
                // enumeration for anything except the pinned List<ScriptableObject>.
                if (value.GetType() != typeof(List<T>)) return false;
                var items = (List<T>)value;
                for (int i = 0; i < items.Count; i++)
                {
                    object item = items[i];
                    if (item != null) scratch.Add(item.GetType());
                }
            }
            return true;
        }

        bool SameTypes()
        {
            if (previous.Count != scratch.Count) return false;
            for (int i = 0; i < scratch.Count; i++)
                if (previous[i] != scratch[i]) return false;
            return true;
        }

        static string Original(object system, List<FieldInfo> fields)
        {
            var text = new StringBuilder();
            foreach (var field in fields)
            {
                var items = field.GetValue(system) as IEnumerable;
                if (items == null) continue;
                foreach (var item in items)
                    if (item != null) Append(text, item.GetType().Name);
            }
            return text.ToString();
        }

        static void Append(StringBuilder text, string name)
        {
            if (name == "GameContextNone") return;
            if (text.Length != 0) text.Append(' ');
            text.Append(name);
        }

        public string ForInput(bool onTable)
        {
            if (!cached) return Current + (onTable ? ":table" : ":panel");
            if (onTable) return table ?? (table = Current + ":table");
            return panel ?? (panel = Current + ":panel");
        }
    }
}
