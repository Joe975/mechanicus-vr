using System;
using System.Collections;
using System.Collections.Generic;
using MechanicusVr.Core;
using UnityEngine;
using static MechanicusVr.Core.Observe;

namespace MechanicusVr
{
    // Build 14431362. Read the current turn list once per targeting frame,
    // shared across both hands. No grid scan or cached combatant references.
    internal sealed class EnemyTiles
    {
        struct Entry
        {
            public Vec3 Min, Max, Pivot;
            public int Id, Hp;
            public bool Hostile;
        }

        readonly List<Entry> entries = new List<Entry>();
        readonly List<Renderer> models = new List<Renderer>();
        MonoBehaviour turns;
        UnityEngine.Object lastPlayer;
        string playerName;
        int sampled = -1;

        void Refresh()
        {
            if (sampled != Time.frameCount)
            {
                entries.Clear();
                Read();
                sampled = Time.frameCount;
            }
        }

        internal EnemyTile ById(int id)
        {
            Refresh();
            var tile = new EnemyTile();
            foreach (var entry in entries)
                if (entry.Id == id)
                    tile.Add(entry.Id,true,entry.Hp,entry.Hostile,entry.Pivot);
            return tile;
        }

        public EnemyTile At(Vec3 point,float tolerance)
        {
            Refresh();
            var tile = new EnemyTile();
            foreach (var entry in entries)
                if (EnemyTile.Contains(point,entry.Min,entry.Max,tolerance))
                    tile.Add(entry.Id,true,entry.Hp,entry.Hostile,entry.Pivot);
            return tile;
        }

        // Friend or foe. At() names only a lone hostile, for attacks.
        public bool Occupied(Vec3 point,float tolerance)
        {
            Refresh();
            foreach (var entry in entries)
                if (EnemyTile.Contains(point,entry.Min,entry.Max,tolerance)) return true;
            return false;
        }

        static Vec3 C(Vector3 p) => new Vec3(p.x,p.y,p.z);

        // Keep field paths out of the hot loop's allocation stream.
        static readonly string[] Actor = { "currentTurnEntity","nodeControllable" },
            Order = { "turnEntities" }, Unit = { "nodeControllable" }, Node = { "<Node>k__BackingField" },
            BoundsPath = { "data","rootGridNode","bounds" }, Active = { "data","isActive" },
            Life = { "data","life","hp" }, Pivot = { "pivot" }, Model = { "<Model>k__BackingField" },
            Player = { "player" }, Faction = { "player","faction" }, Relations = { "relations" },
            Other = { "otherFaction" }, Relation = { "relation" };

        MonoBehaviour CurrentActor()
        {
            if (!turns)
            {
                var type = Type.GetType("Mechanicus.Dungeon.Blackbox.TurnManager, Assembly-CSharp",true);
                var managers = UnityEngine.Object.FindObjectsOfType(type);
                if (managers.Length != 1) return null;
                turns = managers[0] as MonoBehaviour;
            }
            return turns && turns.isActiveAndEnabled ? Field(turns,Actor) as MonoBehaviour : null;
        }

        // Independent of target selection. An off-screen actor has no visible
        // renderer, so require the live turn, active unit and its own pivot.
        internal bool TryTurn(out Vector3 position,out bool friendly,out int id)
        {
            position = default;
            friendly = false;
            id = 0;
            var unit = CurrentActor();
            if (!unit || !unit.isActiveAndEnabled ||
                !(Field(unit,Active) is bool active) || !(Field(unit,Life) is int hp) ||
                !(Field(unit,Player) is UnityEngine.Object player) || !player ||
                !(Field(Field(unit,Node),Pivot) is Transform pivot) || !pivot || !pivot.gameObject.activeInHierarchy)
                return false;
            if (player != lastPlayer)
            {
                playerName = player.name;
                lastPlayer = player;
            }
            if (!TurnMarker.Eligible(active,hp,playerName)) return false;
            position = pivot.position;
            friendly = playerName == "Mechanicus";
            id = unit.GetInstanceID();
            return true;
        }

        internal static bool Live(MonoBehaviour unit) =>
            unit && unit.isActiveAndEnabled && Field(unit,Active) is bool active && active &&
            Field(unit,Life) is int hp && hp > 0;

        internal struct Piece
        {
            public MonoBehaviour Unit;
            public Component Model;
            public Vector3 Pivot;
            public float Top;
            public Bounds Cell;
        }

        // Every visible miniature near either hand. A unit can hold several
        // places in the turn order, so list each one once.
        internal void Near(Vector3 left,Vector3 right,float range,List<Piece> found)
        {
            found.Clear();
            if (!CurrentActor() || !(Field(turns,Order) is IList list)) return;
            float square = range*range;
            for (int i=0;i<list.Count;i++)
            {
                var unit = Field(list[i],Unit) as MonoBehaviour;
                if (!Live(unit)) continue;
                bool listed = false;
                foreach (var other in found) listed |= other.Unit == unit;
                if (listed) continue;
                object node = Field(unit,Node);
                if (!(Field(node,Pivot) is Transform pivot) || !pivot) continue;
                Vector3 at = pivot.position;
                if ((left-at).sqrMagnitude > square && (right-at).sqrMagnitude > square) continue;
                if (!(Field(node,BoundsPath) is Bounds box) || !VisibleModel(unit,out float top)) continue;
                var model = Field(unit,Model) as Component;
                found.Add(new Piece { Unit=unit,Model=model ? model : unit,Pivot=at,Top=top,Cell=box });
            }
        }

        void Read()
        {
            var actor = CurrentActor();
            if (!actor || !(Field(turns,Order) is IList list) ||
                !(Field(actor,Faction) is UnityEngine.Object faction) || !faction ||
                !(Field(faction,Relations) is Array relations)) return;

            for (int i=0; i<list.Count; i++)
            {
                if (!(Field(list[i],Unit) is MonoBehaviour unit) || !unit || !unit.isActiveAndEnabled ||
                    !(Field(unit,Active) is bool active) || !active ||
                    !(Field(unit,Life) is int hp) || hp <= 0) continue;
                object node = Field(unit,Node);
                if (!(Field(node,BoundsPath) is Bounds box)) continue;
                var pivot = Field(node,Pivot) as Transform;
                bool hostile = pivot && Hostile(relations,faction,Field(unit,Faction) as UnityEngine.Object)
                    && VisibleModel(unit);
                entries.Add(new Entry { Id = unit.GetInstanceID(), Min = C(box.min), Max = C(box.max),
                    Hp = hp, Hostile = hostile, Pivot = hostile ? C(pivot.position) : default });
            }
        }

        static bool Hostile(Array relations,UnityEngine.Object from,UnityEngine.Object to)
        {
            if (!to || to == from) return false;
            foreach (var rule in relations)
                if (Field(rule,Other) as UnityEngine.Object == to)
                    return Field(rule,Relation) is Enum relation && relation.ToString() == "HOSTILE";
            return false;
        }

        bool VisibleModel(MonoBehaviour unit) => VisibleModel(unit,out _);

        bool VisibleModel(MonoBehaviour unit,out float top)
        {
            top = float.MinValue;
            var model = Field(unit,Model) as Component;
            (model ? model : unit).GetComponentsInChildren(false,models);
            try
            {
                foreach (var renderer in models)
                    if (renderer && renderer.enabled && renderer.isVisible &&
                        (renderer is MeshRenderer || renderer is SkinnedMeshRenderer))
                        top = Mathf.Max(top,renderer.bounds.max.y);
                return top > float.MinValue;
            }
            finally { models.Clear(); }
        }
    }
}
