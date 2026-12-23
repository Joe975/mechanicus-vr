using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    // World geometry only. VrSurface owns panel priority, HUD blocking, LOCAL transforms
    // and mouse delivery. When enabled, a rejected pair must not retry on the pivot plane.
    internal sealed class BoardAim : IBoardView
    {
        readonly Plugin plugin;
        readonly ConfigEntry<bool> enabled, trace, throughPlatform, typedPhysics;
        readonly ConfigEntry<float> maxError;
        readonly Func<int, int, bool> blocked;
        bool hudBlocked;
        public bool HudBlocked => hudBlocked;
        Query query;
        Camera camera;
        BoardHits native;
        string lastError;

        public BoardAim(Plugin plugin, ConfigFile config, Func<int, int, bool> blocksWorld = null)
        {
            this.plugin = plugin;
            if (blocksWorld != null) blocked = (x, y) => hudBlocked = blocksWorld(x, y);
            enabled = config.Bind("BoardAim", "Enabled", false,
                "Experimental battle targeting on native Ground and targetable colliders. Off uses the pivot plane.");
            wholeTile = config.Bind("BoardAim","WholeTile",true,
                "Assist single-target attacks on visible hostile units using the occupied cell.");
            typedPhysics = config.Bind("BoardAim", "TypedPhysics", false,
                "Read physics hits directly. On failure use reflection until switched off and back on.");
            throughPlatform = config.Bind("BoardAim", "ThroughPlatform", true,
                "Ignore EmergePlatform navigation volumes for movement and single-target attacks.");
            maxError = config.Bind("BoardAim", "MaxError", .1f,
                "Maximum world-space distance between hand and native contacts, in game units.");
            trace = config.Bind("BoardAim", "Trace", false,
                "Log every board query to the test run. Enable briefly to check the two hits and final pixel.");
        }

        public bool Enabled => enabled.Value && plugin.Build == GameBuild.Steam14431362;

        // Test hand only. No request is retained for use in the live hand path.
        public bool TryTarget(Camera source, int x, int y, out Vector3 world)
        {
            world = default;
            if (!Enabled || !source) return false;
            try
            {
                camera = source;
                native = default;
                hudBlocked = false;
                var hit = BoardProjection.Target(this, Screen.width, Screen.height, x, y, blocked);
                Log("target", x, y, default, hit.Valid);
                if (!hit.Valid) return false;
                world = V(hit.Point);
                return true;
            }
            catch (Exception e) { return Failed(e); }
            finally { camera = null; }
        }

        // A real hand supplies only a world ray. Pass blocksWorld from VrSurface or
        // check UI at the returned pixel there, even if the ray missed the tracked HUD.
        public bool TryProject(Camera source, Ray ray, out Vector3 world, out int x, out int y, out bool floor)
        {
            AssistedUnit = 0;
            hudBlocked = false;
            floor = false;
            world = default;
            x = y = -1;
            if (!Enabled || !source) return false;
            try
            {
                camera = source;
                native = default;
                var hand = Cast(ray);
                var aim = hand.Nearest;
                if (aim.Valid) world = V(aim.Point);
                floor = aim.Valid && aim.Unit == 0 && ray.direction.y < 0;
                bool paired = BoardProjection.Pair(this, Screen.width, Screen.height, aim, maxError.Value, out x, out y, blocked);
                if (wholeTile.Value && aim.Valid && aim.Unit != 0 && (!paired || hand.OnHatch) &&
                    plugin.LiveContext == EnemyTile.Attack && !hudBlocked &&
                    PointerCursor.Inside(x,y,Screen.width,Screen.height) &&
                    (!hand.OnHatch || ray.direction.y < 0))
                {
                    var tile = hand.OnHatch ? enemies.At(aim.Point,maxError.Value) : enemies.ById(aim.Unit);
                    var pick = tile.Recover(plugin.LiveContext,hand,native,maxError.Value);
                    if (pick != TilePick.None)
                    {
                        // Keep the exact pixel for a depth mismatch. A hatch or a
                        // silhouette miss needs a new, independently verified pixel.
                        var target = pick == TilePick.Direct ? native.Native :
                            Resolve(tile,ray.origin,out x,out y,true);
                        Log(pick == TilePick.Direct ? "unit" : "surface",x,y,hand,target.Valid);
                        if (!target.Valid) return false;
                        AssistedUnit = target.Unit;
                        if (pick == TilePick.Surface) world = V(target.Point);
                        return true;
                    }
                }
                if (wholeTile.Value && floor && EnemyTile.Eligible(plugin.LiveContext,aim) &&
                    !hudBlocked && native.Native.Valid)
                {
                    var tile = enemies.At(aim.Point,maxError.Value);
                    // A seated ray can hit the floor when the same native
                    // pixel already lands on the miniature. Never switch an
                    // obstructed pixel away from some other unit.
                    if (tile.Unit != 0 && (paired || native.Native.Unit == tile.Unit))
                    {
                        var target = Resolve(tile,ray.origin,out x,out y);
                        Log("tile",x,y,hand,target.Valid);
                        if (!target.Valid) return false;
                        AssistedUnit = target.Unit;
                        world = V(target.Point);
                        floor = false;
                        return true;
                    }
                }
                Log("pair", x, y, hand, paired);
                return paired;
            }
            catch (Exception e) { floor = false; return Failed(e); }
            finally { camera = null; }
        }

        readonly EnemyTiles enemies = new EnemyTiles();
        internal EnemyTiles Pieces => enemies;
        internal bool TryTurn(out Vector3 position,out bool friendly,out int id) =>
            enemies.TryTurn(out position,out friendly,out id);
        readonly ConfigEntry<bool> wholeTile;
        public int AssistedUnit { get; private set; }

        // Only called over empty overview pixels, after the game's UI raycast.
        // A failed assist leaves the ordinary flat mouse route intact.
        public int OverviewUnit(Camera source,ref int x,ref int y)
        {
            if (!Enabled || !wholeTile.Value || plugin.LiveContext != EnemyTile.Attack ||
                !source || !source.isActiveAndEnabled || source.targetTexture) return 0;
            try
            {
                camera = source;
                var ray = source.ScreenPointToRay(new Vector3(x,Screen.height-1-y,0));
                var hits = Cast(ray);
                var hit = hits.Native;
                if (!EnemyTile.Eligible(plugin.LiveContext,hit)) return 0;
                var tile = enemies.At(hit.Point,maxError.Value);
                if (tile.Unit == 0) return 0;
                var target = Resolve(tile,ray.origin,out int px,out int py);
                if (!target.Valid) return 0;
                x = px;
                y = py;
                Log("tile-overview",x,y,hits,true);
                return target.Unit;
            }
            catch (Exception e) { Failed(e); return 0; }
            finally { camera = null; }
        }

        BoardHit Resolve(EnemyTile tile,Vector3 origin,out int x,out int y,bool surface = false)
        {
            var center = V(tile.Pivot);
            var sight = Cast(new Ray(origin,center-origin)).Nearest;
            if (surface && sight.Valid && sight.Unit == tile.Unit && sight.Point.Y > center.y)
            {
                // The base and the near rim may both project onto the hatch.
                // Recast to the centre at the observed contact height instead.
                center.y = sight.Point.Y;
                sight = Cast(new Ray(origin,center-origin)).Nearest;
            }
            return tile.Project(this,Screen.width,Screen.height,sight,blocked,out x,out y,surface);
        }

        Vec3 IBoardView.Project(Vec3 world)
        {
            Vector3 p = camera.WorldToScreenPoint(V(world));
            return p.z >= camera.nearClipPlane && p.z <= camera.farClipPlane ? C(p) : Vec3.Zero;
        }

        BoardHit IBoardView.Native(int x, int bottomY)
        {
            var ray = camera.ScreenPointToRay(new Vector3(x, bottomY, 0));
            native = Cast(ray);
            return native.Native;
        }

        BoardHits Cast(Ray ray)
        {
            if (!BoardProjection.Finite(C(ray.origin)) || !BoardProjection.Finite(C(ray.direction)) ||
                ray.direction.sqrMagnitude == 0) return default;
            if (query == null) query = new Query(plugin);
            return query.Cast(ray, throughPlatform.Value && BoardHits.ThroughPlatform(plugin.LiveContext), typedPhysics.Value);
        }

        static Vec3 C(Vector3 v) => new Vec3(v.x, v.y, v.z);
        static Vector3 V(Vec3 v) => new Vector3(v.X, v.Y, v.Z);

        bool Failed(Exception e)
        {
            string message = e.GetBaseException().Message;
            if (message != lastError) plugin.Log.LogWarning("Board aim rejected: " + message);
            lastError = message;
            return false;
        }

        static JsonLine Contact(BoardHit hit, bool platform = false) => new JsonLine().Int("collider", hit.Collider)
            .Int(platform ? "platform" : "unit", hit.Unit).Str("layer", LayerMask.LayerToName(hit.Layer))
            .Num("distance", hit.Distance).Num("x", hit.Point.X).Num("y", hit.Point.Y).Num("z", hit.Point.Z);

        void Log(string operation, int x, int y, BoardHits hand, bool valid)
        {
            if (!trace.Value || plugin.RunDir == null) return;
            var row = new JsonLine().Str("kind", "board-aim").Str("operation", operation)
                .Bool("typedEnabled", typedPhysics.Value && query != null && !query.TypedRefused)
                .Bool("valid", valid).Bool("hudBlocked", hudBlocked).Int("x", x).Int("y", y);
            if (hand.Nearest.Valid) row.Obj("handHit", Contact(hand.Nearest));
            if (native.Native.Valid) row.Obj("nativeHit", Contact(native.Native));
            if (hand.Platform.Valid) row.Obj("handPlatform", Contact(hand.Platform, true));
            if (native.Platform.Valid) row.Obj("nativePlatform", Contact(native.Platform, true));
            if (hand.Ignored.Valid) row.Obj("handIgnored", Contact(hand.Ignored, true));
            if (native.Ignored.Valid) row.Obj("nativeIgnored", Contact(native.Ignored, true));
            if (!valid)
            {
                string reason = operation == "pair" ? hand.Rejection(false) : null;
                if (reason != null) reason = "hand-" + reason;
                else if (hudBlocked) reason = "hud";
                else if (!PointerCursor.Inside(x, y, Screen.width, Screen.height)) reason = "off-screen";
                else reason = native.Rejection(true) ?? "pair-mismatch";
                row.Str("reason", reason);
                if (!hand.Nearest.Valid && hand.Candidate.Valid) row.Obj("handCandidate", Contact(hand.Candidate));
                if (!native.Native.Valid && native.Candidate.Valid) row.Obj("nativeCandidate", Contact(native.Candidate));
                if (native.FirstUnit != 0) row.Int("firstUnit", native.FirstUnit);
                if (native.OtherUnit != 0) row.Int("otherUnit", native.OtherUnit);
            }
            plugin.Records.Write(row);
        }

        // 14431362: InputInterpreterGridNode -> ScreenToWorldPointFloor checks the Ground
        // layer. InputInterpreterComponent<T> -> ScreenUtils.GetObjectsHit checks components
        // on the hit transform and its parents, excluding Ragdoll. Only Unity queries here.
        sealed class Query : BoardRaycast<Ray>
        {
            readonly Plugin plugin;
            readonly int ground = LayerMask.NameToLayer("Ground");
            readonly int ragdoll = LayerMask.NameToLayer("Ragdoll");
            readonly int obstacle = LayerMask.NameToLayer("Obstacle4");
            readonly int notWalkable = LayerMask.NameToLayer("NotWalkable");
            readonly Type emerge = Type.GetType("Mechanicus.Dungeon.Entities.EmergePlatform, Assembly-CSharp", true);
            readonly Type trap = Type.GetType("Mechanicus.Dungeon.Entities.NodeScarabsTrap, Assembly-CSharp");
            readonly MethodInfo raycast;
            readonly PropertyInfo point, distance, collider, transform;
            readonly Type[] owners;
            readonly List<MonoBehaviour> parents = new List<MonoBehaviour>();
            readonly object[] args = new object[4];

            internal Query(Plugin plugin)
                : this(plugin, Type.GetType("UnityEngine.RaycastHit, UnityEngine.PhysicsModule", true)) { }

            Query(Plugin plugin, Type hitType) : base(hitType)
            {
                this.plugin = plugin;
                if (ground < 0) throw new InvalidOperationException("Missing Ground layer.");
                Type physics = hitType.Assembly.GetType("UnityEngine.Physics", true);
                raycast = physics.GetMethod("RaycastNonAlloc", new[] {
                    typeof(Ray), hitType.MakeArrayType(), typeof(float), typeof(int) });
                if (raycast == null) throw new MissingMethodException("Physics.RaycastNonAlloc");
                point = hitType.GetProperty("point");
                distance = hitType.GetProperty("distance");
                collider = hitType.GetProperty("collider");
                transform = hitType.GetProperty("transform");
                args[2] = float.PositiveInfinity;
                args[3] = -1; // all layers, filtered below by ground or native component identity
                Type Owner(string name) => Type.GetType("Mechanicus.Dungeon.Entities.INode" + name + ", Assembly-CSharp", true);
                owners = new[] { Owner("Controllable"), Owner("Playable"), Owner("Destroyable"),
                    Owner("Interactive"), Owner("ServoskullFollowable"), Owner("TacticalPointCollectable") };
            }

            protected override void Refused(Exception error) =>
                plugin.Log.LogWarning("BoardAim.TypedPhysics unavailable, using reflection: " + error.GetBaseException().Message);

            // Keep direct PhysicsModule references out of the reflection path's
            // JIT compilation. Both paths use the overload with global triggers.
            [MethodImpl(MethodImplOptions.NoInlining)]
            static int CastTyped(Ray ray, Array buffer) =>
                Physics.RaycastNonAlloc(ray, (RaycastHit[])buffer, float.PositiveInfinity, -1);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static Component ReadTyped(Array buffer, int i, out Vector3 position, out float length)
            {
                var hit = ((RaycastHit[])buffer)[i];
                position = hit.point;
                length = hit.distance;
                return hit.collider;
            }

            // The hit transform can be a rigidbody parent. Only query it for
            // non-ground colliders, exactly as in the original lookup.
            [MethodImpl(MethodImplOptions.NoInlining)]
            static Transform RootTyped(Array buffer, int i) => ((RaycastHit[])buffer)[i].transform;

            protected override int Fill(Ray ray, Array buffer, bool typed)
            {
                if (typed) return CastTyped(ray, buffer);
                args[0] = ray;
                args[1] = buffer;
                return (int)raycast.Invoke(null, args);
            }

            protected override BoardHits Collect(Array buffer, int count, bool throughPlatform, bool typed)
            {
                var hits = new BoardHits();
                for (int i = 0; i < count; i++)
                {
                    object raw = null;
                    Vector3 position = default;
                    float length = 0;
                    Component shape;
                    if (typed) shape = ReadTyped(buffer, i, out position, out length);
                    else
                    {
                        raw = buffer.GetValue(i);
                        shape = collider.GetValue(raw, null) as Component;
                    }
                    if (!shape) continue;
                    int unit = 0;
                    int layer = shape.gameObject.layer;
                    bool scenery = false, platform = false, hatch = false;
                    if (layer != ground)
                    {
                        var root = typed ? RootTyped(buffer, i) : transform.GetValue(raw, null) as Transform;
                        if (!root || root.gameObject.layer == ragdoll) continue;
                        var owner = Owner(root);
                        if (!owner) continue;
                        unit = owner.GetInstanceID();
                        hatch = layer == notWalkable && owner.GetType() == trap && owner.transform != shape.transform;
                        // Ekropis_B_01: EmergePlatform implements INodeInteractive but also
                        // parents terrace walls and path blockers. Only classify inherited
                        // scenery here. A closer component still owns its own collider.
                        platform = emerge.IsInstanceOfType(owner);
                        scenery = platform && (layer == obstacle || layer == notWalkable) &&
                            owner.transform != shape.transform;
                    }
                    if (!typed)
                    {
                        position = (Vector3)point.GetValue(raw, null);
                        length = (float)distance.GetValue(raw, null);
                    }
                    hits.Add(new BoardHit(C(position), length, shape.GetInstanceID(), unit, layer),
                        scenery, platform && throughPlatform,hatch);
                }
                return hits;
            }

            MonoBehaviour Owner(Transform root)
            {
                try
                {
                    root.GetComponentsInParent(false, parents);
                    foreach (var component in parents)
                        if (component)
                            foreach (var type in owners)
                                if (type.IsInstanceOfType(component)) return component;
                    return null;
                }
                finally { parents.Clear(); }
            }
        }
    }
}
