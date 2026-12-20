using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MechanicusVr
{
    // Lookup only. Do not create a registry, change its membership or hold
    // its iterator across a render. Renderers and masks are still read live.
    internal sealed class CanvasDiscovery
    {
        readonly Plugin plugin;
        readonly ConfigEntry<string> choice;
        readonly CanvasRoster<Canvas> roster = new CanvasRoster<Canvas>(ActiveRoot);
        readonly FieldInfo instance;
        string last;
        int lastCount, audited;

        public CanvasDiscovery(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            choice = config.Bind("Panel","CanvasDiscovery","Scene",
                "Label isolation. Scene scans every frame. Registry uses live UI owners plus the latest probe. Audit cross-checks both every frame.");
            if (plugin.Build == GameBuild.Steam14431362)
                instance = typeof(GraphicRegistry).GetField("s_Instance", BindingFlags.Static | BindingFlags.NonPublic);
        }

        static Canvas ActiveRoot(Canvas c)
        {
            if (!c || !c.isActiveAndEnabled) return null;
            var root = c.isRootCanvas ? c : c.rootCanvas;
            return root && root.isActiveAndEnabled ? root : null;
        }

        public IList<Canvas> Find(Canvas anchor)
        {
            roster.Clear();
            string mode = choice.Value;
            bool audit = mode == "Audit";
            if (!audit && mode != "Registry")
            {
                Report("scene",0);
                return Object.FindObjectsOfType<Canvas>();
            }
            Canvas[] check = audit ? Object.FindObjectsOfType<Canvas>() : null;
            string reason = "missing registry";
            try
            {
                if (instance != null && Observe.Field(instance.GetValue(null),"m_Graphics") is IDictionary map)
                {
                    foreach (var key in map.Keys) roster.Add(key as Canvas);
                    if (roster.Complete(anchor,plugin.SceneCanvases,check))
                    {
                        if (audit) audited++;
                        Report(mode,roster.Live.Count);
                        return roster.Live;
                    }
                    reason = "incomplete canvas coverage";
                }
            }
            catch (Exception e) { reason = e.GetType().Name; }
            Report("fallback: "+reason,roster.Live.Count);
            roster.Clear();
            return check ?? Object.FindObjectsOfType<Canvas>();
        }

        void Report(string state,int count)
        {
            if (state == last && count == lastCount) return;
            if (state != "scene" || last != null)
                plugin.Records.Write(new JsonLine().Str("kind","canvas-discovery")
                    .Str("state",state).Int("roots",count).Int("auditFrames",audited));
            last = state;
            lastCount = count;
        }

        public void Reset()
        {
            roster.Clear();
            if (last != null && last != "scene") Report("inactive",0);
        }
    }
}
