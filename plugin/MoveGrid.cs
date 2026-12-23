using System;
using System.Collections;
using System.Collections.Generic;
using MechanicusVr.Core;
using UnityEngine;
using static MechanicusVr.Core.Observe;

namespace MechanicusVr
{
    // Build 14431362. Reads the move task that is listening for tile clicks:
    // the tiles it accepts, the one it has chosen, and that route's price.
    // Nothing here calls into the game or changes its state.
    internal sealed class MoveGrid
    {
        readonly List<DropCell> cells = new List<DropCell>();
        readonly Dictionary<object,int> index = new Dictionary<object,int>();
        readonly HashSet<object> route = new HashSet<object>();
        Type manager, control, interpreter, taskType;
        object task, tiles;
        int count;

        public IList<DropCell> Cells => cells;
        public string Refusal { get; private set; }

        public void Forget()
        {
            task = tiles = null;
            count = 0;
            cells.Clear();
            index.Clear();
        }

        bool Refuse(string why)
        {
            Forget();
            Refusal = why;
            return false;
        }

        public bool Refresh()
        {
            if (manager == null)
            {
                manager = Type.GetType("BulwarkStudios.Inputs.InputManager, Assembly-CSharp",true);
                var game = manager.Assembly;
                control = game.GetType("Mechanicus.Dungeon.Input.InputContextControlUnit",true);
                interpreter = game.GetType("Mechanicus.Dungeon.Input.InputInterpreterGridNode",true);
                taskType = game.GetType("Mechanicus.Dungeon.Blackbox.Tasks.TaskINodeSkillableSkillMovePrepare",true);
            }
            string reason = OverviewTurn.FindInterpreter(manager,control,interpreter,out var input);
            if (reason != null) return Refuse(reason);
            object found = null;
            if (Field(input,"OnSelected") is Delegate clicks)
                foreach (var listener in clicks.GetInvocationList())
                {
                    if (listener.Target == null || listener.Target.GetType() != taskType) continue;
                    if (found != null && found != listener.Target) return Refuse("two move tasks");
                    found = listener.Target;
                }
            if (found == null) return Refuse("no move task");
            if (!(Field(found,"moveStarted") is bool started) || started) return Refuse("already moving");
            var set = Field(found,"baseWalkableNodes");
            if (!(set is IEnumerable nodes)) return Refuse("no tiles");
            int size = 0;
            foreach (var _ in nodes) size++;
            if (task != found || tiles != set || count != size)
            {
                Forget();
                foreach (var node in nodes)
                {
                    if (node == null || !(Field(node,"bounds") is Bounds box)) continue;
                    index[node] = cells.Count;
                    cells.Add(Cell(box));
                }
                task = found;
                tiles = set;
                count = size;
            }
            Refusal = cells.Count == 0 ? "no tiles" : null;
            return cells.Count > 0;
        }

        public static DropCell Cell(Bounds box) => new DropCell {
            Min = new Vec3(box.min.x,box.min.y,box.min.z), Max = new Vec3(box.max.x,box.max.y,box.max.z) };

        int Find(string field)
        {
            var node = task == null ? null : Field(task,field);
            return node != null && index.TryGetValue(node,out int i) ? i : -1;
        }

        // Compare by index within one Refresh. The list can be rebuilt between turns.
        public int Hovered => Find("hoveredNode");
        public int Selected => Find("selectedNode");

        public RouteCost Cost(bool selected)
        {
            string which = selected ? "Selected" : "Hover";
            if (task == null || !(Field(task,"tacticalPointCast"+which) is int cognition) ||
                !(Field(task,"opportunityGridNodesWithAttackers"+which) is IDictionary shots) ||
                !(Field(task,"path"+which,"pathGridNode") is IEnumerable steps)) return default;
            route.Clear();
            foreach (var step in steps) if (step != null) route.Add(step);
            if (route.Count == 0) return default;
            int fire = shots.Count;
            foreach (string kind in Watched)
            {
                if (!(Field(task,kind) is IDictionary watchers)) return default;
                foreach (var area in watchers.Values)
                {
                    if (!(area is IEnumerable covered)) return default;
                    foreach (var node in covered) if (node != null && route.Contains(node)) { fire++; break; }
                }
            }
            return new RouteCost { Known = true, Cognition = cognition, Shots = fire };
        }

        static readonly string[] Watched = { "turretsTarget","deathmarkTargets" };
    }
}
