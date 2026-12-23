using System;
using System.IO;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;

namespace MechanicusVr
{
    // Keep one instance for the run. Only the recognizers downstream of Tick see these samples.
    internal sealed class VirtualHands
    {
        readonly Plugin plugin;
        readonly VirtualHandScript script;
        readonly ConfigEntry<bool> enabled;
        readonly ConfigEntry<float> x, y, z, aim, click, recenter, idle, poll;
        readonly Func<bool, int, int, Vec3> resolve;
        Func<int, int, Vector3> panel, world;
        float nextRead;
        string readError;

        public VirtualHands(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            script = new VirtualHandScript(line => plugin.Records.Write(line));
            resolve = Resolve;
            enabled = config.Bind("Test", "VirtualHands", false,
                "Replace both raw controller samples from hands.txt in a test run only.");
            x = config.Bind("Test", "VirtualHandX", script.Origin.X, "Right hand X in LOCAL metres, mirrored on the left.");
            y = config.Bind("Test", "VirtualHandY", script.Origin.Y, "Hand Y in LOCAL metres.");
            z = config.Bind("Test", "VirtualHandZ", script.Origin.Z, "Hand Z in LOCAL metres.");
            aim = config.Bind("Test", "VirtualAimSeconds", script.AimSeconds, "Time to settle on a target before a button change.");
            click = config.Bind("Test", "VirtualClickSeconds", script.ClickSeconds, "Length of a simulated tap.");
            recenter = config.Bind("Test", "VirtualRecenterSeconds", script.RecenterSeconds, "Back hold duration for recenter.");
            idle = config.Bind("Test", "VirtualIdleSeconds", script.IdleSeconds, "Release leftover controls after this much idle time.");
            poll = config.Bind("Test", "VirtualPollSeconds", .05f, "Time between hands.txt reads.");
            enabled.SettingChanged += (sender, args) => Reset();
        }

        public bool Enabled => plugin.RunDir != null && enabled.Value;

        public void Reset(bool overlayLost = false)
        {
            nextRead = 0;
            script.Reset(overlayLost);
        }

        public void Tick(float now, HandSample[] hands, Func<int, int, Vector3> panelTarget,
                         Func<int, int, Vector3> worldTarget)
        {
            if (!Enabled) return;
            if (now >= nextRead)
            {
                nextRead = now + Value(poll);
                ReadCommands();
            }
            script.Origin = new Vec3(Value(x, true), Value(y, true), Value(z, true));
            script.AimSeconds = Value(aim);
            script.ClickSeconds = Value(click);
            script.RecenterSeconds = Value(recenter);
            script.IdleSeconds = Value(idle);
            panel = panelTarget;
            world = worldTarget;
            script.Tick(now, hands, resolve);
        }

        static float Value(ConfigEntry<float> entry, bool signed = false)
        {
            float f = entry.Value;
            return VirtualHandCommand.Finite(f) && (signed || f >= 0) ? f : (float)entry.DefaultValue;
        }

        Vec3 Resolve(bool isWorld, int px, int py)
        {
            var target = isWorld ? world : panel;
            if (target == null) return new Vec3(float.NaN, 0, 0);
            var p = target(px, py);
            return new Vec3(p.x, p.y, p.z);
        }

        void ReadCommands()
        {
            string path = Path.Combine(plugin.RunDir, "hands.txt");
            if (!File.Exists(path)) return;
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    script.Read(file);
                readError = null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // An exclusive append can overlap a poll. Retry without pausing a timed release.
                if (readError != e.Message) plugin.Log.LogWarning("Will retry hands.txt: " + e.Message);
                readError = e.Message;
            }
        }
    }
}
