using System;
using System.Collections;
using System.Reflection;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    // Snapshot the ground grid at placement. Rebuild on a new room or
    // recenter, never scan the node array in the steady-state render loop.
    internal sealed class BattleFootprint
    {
        readonly Plugin plugin;
        readonly ConfigEntry<bool> enabled;
        readonly ConfigEntry<float> margin, retry, obstacleWidth;
        readonly PlayArea pending = new PlayArea();
        PlayArea area;
        MonoBehaviour manager;
        Array nodes;
        float retryAt;
        bool limited;
        string reason;

        public BattleFootprint(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            enabled = config.Bind("Seated", "PlayAreaGuard", true,
                "Keep travel within the battle footprint. Hold horizontal travel while waiting for the grid.");
            obstacleWidth = config.Bind("Seated", "ObstacleWidth", pending.ObstacleWidth,
                new ConfigDescription("Maximum gap between floor tiles the camera can cross in game units. Zero for walkable tiles only.",
                    new AcceptableValueRange<float>(0, 20)));
            margin = config.Bind("Seated", "PlayAreaMargin", pending.Margin,
                new ConfigDescription("Extra game units around each walkable tile for the calibrated board centre.",
                    new AcceptableValueRange<float>(0, 5)));
            retry = config.Bind("Seated", "PlayAreaRetrySeconds", .5f,
                new ConfigDescription("Seconds between attempts while battle ground data is unavailable.",
                    new AcceptableValueRange<float>(.1f, 10)));
        }

        public void Reset()
        {
            Report(null, Vec3.Zero);
            Forget();
        }

        void Forget()
        {
            manager = null;
            nodes = null;
            area = null;
            retryAt = 0;
            reason = null;
        }

        // 14431362 GridManager.grids uses integer key 0 for the ground
        // GridRoom. Key 1 is flying and can include holes and scenery.
        static readonly string[] Grids = { "grids" }, Nodes = { "allGridNodes" };
        static readonly object Ground = 0;

        static Array GroundNodes(MonoBehaviour owner)
        {
            if (!owner || !owner.gameObject.activeInHierarchy ||
                !(Observe.Field(owner, Grids) is IDictionary grids) || !grids.Contains(Ground)) return null;
            return Observe.Field(grids[Ground], Nodes) as Array;
        }

        internal PlayArea Current => enabled.Value ? area ?? pending : null;

        public PlayArea Read(bool placing)
        {
            if (placing || !enabled.Value) Reset();
            if (!enabled.Value) return null;
            if (plugin.Build != GameBuild.Steam14431362) { reason = "build"; return pending; }
            try
            {
                if (area != null && !ReferenceEquals(nodes, GroundNodes(manager))) Forget();
                if (area == null && Time.realtimeSinceStartup >= retryAt)
                {
                    retryAt = Time.realtimeSinceStartup + Setting(retry);
                    Load();
                }
            }
            catch (Exception e)
            {
                // A failed retry does not end the current limit episode.
                Forget();
                reason = e.GetType().Name;
                retryAt = Time.realtimeSinceStartup + Setting(retry);
            }
            var current = area ?? pending;
            current.Margin = Setting(margin);
            current.ObstacleWidth = Setting(obstacleWidth);
            return current;
        }

        static float Setting(ConfigEntry<float> value) =>
            float.IsNaN(value.Value) ? (float)value.DefaultValue : value.Value;

        void Load()
        {
            var type = Type.GetType("Mechanicus.Dungeon.Data.Grid.GridManager, Assembly-CSharp", true);
            var found = UnityEngine.Object.FindObjectsOfType(type);
            if (found.Length != 1) { reason = "grid-manager"; return; }
            var owner = found[0] as MonoBehaviour;
            var ground = GroundNodes(owner);
            if (ground == null) { reason = "ground-grid"; return; }

            var cell = type.Assembly.GetType("BulwarkStudios.PathFinding.GridNode", true);
            const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var graph = cell.GetField("graphNode", fields);
            var bounds = cell.GetField("bounds", fields);
            var walkable = cell.GetProperty("Walkable", fields);
            var snapshot = new PlayArea();
            foreach (var node in ground)
            {
                // Walkable delegates to graphNode, which can be absent during construction.
                if (node == null || graph.GetValue(node) == null || !(bounds.GetValue(node) is Bounds box)) continue;
                snapshot.Add(Equals(walkable.GetValue(node, null), true), box.min.x, box.max.x, box.min.z, box.max.z);
            }
            if (snapshot.Count == 0) { reason = "no-walkable-ground"; return; }
            manager = owner;
            nodes = ground;
            area = snapshot;
            reason = "edge";
        }

        public void Report(SeatedTable table, Vec3 head)
        {
            bool next = table != null && table.Limited;
            if (limited == next) return;
            limited = next;
            var row = new JsonLine().Str("kind", "play-area").Str("event", next ? "enter" : "exit")
                .Str("reason", table == null ? "reset" : reason).Int("tiles", area?.Count ?? 0);
            if (table != null)
            {
                var eye = table.ToWorld(head);
                row.Num("eyeX", eye.X).Num("eyeY", eye.Y).Num("eyeZ", eye.Z);
                row.Num("wantedX", table.RequestedFocus.X).Num("wantedZ", table.RequestedFocus.Z)
                    .Num("focusX", table.BoardFocus.X).Num("focusZ", table.BoardFocus.Z)
                    .Num("margin", Setting(margin)).Num("obstacleWidth",Setting(obstacleWidth))
                    .Num("unitsPerMetre", table.UnitsPerMetre);
            }
            plugin.Records.Write(row);
        }
    }
}
