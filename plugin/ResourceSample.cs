using System.Collections.Generic;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.Profiling;
using Object = UnityEngine.Object;

namespace MechanicusVr
{
    // Only on a test observer request, outside timed windows. These are counts
    // of loaded Unity objects, including inactive assets. No unload or forced GC.
    internal static class ResourceSample
    {
        static void Count<T>(JsonLine totals, JsonLine data, string group=null) where T : Object
        {
            var items = Resources.FindObjectsOfTypeAll<T>();
            totals.Int(typeof(T).Name,items.Length);
            if (group == null) return;
            var counts = new Dictionary<string,int>();
            foreach (T item in items)
            {
                if (!item) continue;
                string name = item.name ?? "";
                if (item is RenderTexture rt)
                    name = TextureLabel.Of(name,rt.width,rt.height,rt.format.ToString(),rt.IsCreated());
                counts.TryGetValue(name,out int n);
                counts[name] = n+1;
            }
            var ordered = new List<KeyValuePair<string,int>>(counts);
            ordered.Sort((a,b) => b.Value.CompareTo(a.Value));
            var rows = new List<JsonLine>();
            foreach (var pair in ordered)
                rows.Add(new JsonLine().Str("name",pair.Key).Int("count",pair.Value));
            data.Objs(group,rows);
        }

        internal static void Read(JsonLine data)
        {
            var totals = new JsonLine().Int("allocated",Profiler.GetTotalAllocatedMemoryLong())
                .Int("reserved",Profiler.GetTotalReservedMemoryLong())
                .Int("monoUsed",Profiler.GetMonoUsedSizeLong()).Int("monoHeap",Profiler.GetMonoHeapSizeLong());
            Count<Canvas>(totals,data);
            Count<Camera>(totals,data);
            Count<Material>(totals,data,"materials");
            Count<RenderTexture>(totals,data,"targets");
            Count<Texture2D>(totals,data);
            Count<Mesh>(totals,data,"meshes");
            Count<GameObject>(totals,data);
            data.Obj("resources",totals);
        }
    }
}
