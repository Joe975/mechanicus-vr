using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static MechanicusVr.Core.Observe;

namespace MechanicusVr
{
    // Test-only. A changed request samples one Update, including when timeScale is zero.
    internal sealed class GameObserver
    {
        readonly Plugin plugin;
        readonly ConfigEntry<float> interval;
        readonly ConfigEntry<int> visibilityTiles;
        readonly string requestPath, outputPath;
        string lastRequest, lastError;
        float nextPoll;
        BattleWatch battle = new BattleWatch();

        internal GameObserver(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            if (!Allowed(plugin.Build, plugin.RunDir)) return;
            try
            {
                interval = config.Bind("Observer", "PollSeconds", 0.25f,
                    "Real seconds between checks for observe.request. Zero or negative disables observation.");
                visibilityTiles = config.Bind("Observer", "VisibilityTiles", 128,
                    new ConfigDescription("Maximum common tiles to ray-test per visibility request. Zero disables floor rays.",
                        new AcceptableValueRange<int>(0, 256)));
                requestPath = Path.Combine(plugin.RunDir, "observe.request");
                outputPath = Path.Combine(plugin.RunDir, "observations.jsonl");
            }
            catch (Exception e) { Warn(e); }
        }

        internal void Tick(float now)
        {
            if (outputPath == null || now < nextPoll || !Allowed(plugin.Build, plugin.RunDir)) return;
            try
            {
                float delay = interval.Value;
                if (!(delay > 0) || float.IsInfinity(delay)) return;
                nextPoll = now + delay;
                // Keep unsolicited results in the probe. They must never
                // displace an observe.request response in observations.jsonl.
                if (battle.Active)
                {
                    try
                    {
                        var result = battle.Poll(SceneManager.GetActiveScene().name);
                        if (result != null) plugin.Records.Write(result);
                    }
                    catch (Exception e)
                    {
                        battle = new BattleWatch();
                        Warn(e);
                    }
                }
                if (!File.Exists(requestPath)) return;
                string request = File.ReadAllText(requestPath).Trim();
                if (request == lastRequest || request.Length == 0) return;
                string mode = request.Split(' ')[0];
                if (mode == "visibility")
                {
                    lastRequest = request;
                    var stereo = plugin.Xr?.Stereo;
                    plugin.StartCoroutine(Visibility(request, stereo, stereo?.Rendered ?? -1, Time.frameCount));
                    return;
                }
                var row = Header(request, now);
                if (mode == "ui" || mode == "full" || mode == "grid" || mode == "travel" || mode == "ark")
                {
                    try { new Snapshot(row,plugin.Xr?.Stereo, watch:battle).Read(mode); }
                    catch (Exception e) { row.Str("error", e.GetType().Name + ": " + e.Message); }
                }
                else if (mode == "resources")
                {
                    row.Int("width",Screen.width).Int("height",Screen.height)
                        .Str("scene",SceneManager.GetActiveScene().name);
                    try { ResourceSample.Read(row); }
                    catch (Exception e) { row.Str("error", e.GetType().Name + ": " + e.Message); }
                }
                else row.Str("error", "Expected ui, full, grid, travel, ark, resources or visibility followed by a space and request id.");
                Write(row);
                lastRequest = request;
            }
            catch (Exception e) { Warn(e); }
        }

        static JsonLine Header(string request, float now) =>
            new JsonLine().Str("request", request).Num("t", now).Int("frame", Time.frameCount)
                .Str("utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));

        void Write(JsonLine row)
        {
            using (var stream = new FileStream(outputPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.WriteLine(row.ToString());
        }

        // One shot after the normal XR coroutine. Never enqueue a pending driver
        // snapshot or read an eye from a previous frame if XR skipped submission.
        IEnumerator Visibility(string request, StereoView stereo, int before, int frame)
        {
            yield return new WaitForEndOfFrame();
            try
            {
                if (!Allowed(plugin.Build, plugin.RunDir)) yield break;
                var row = Header(request, Time.realtimeSinceStartup);
                try
                {
                    if (stereo == null || stereo != plugin.Xr?.Stereo ||
                        !VisibilityPlan.Fresh(frame, Time.frameCount, before, stereo.Rendered) || !stereo.SurfaceView.Table)
                        throw new InvalidOperationException("No fresh table pair at end of frame");
                    var visibility = new VisibilitySample(stereo, visibilityTiles.Value);
                    new Snapshot(row, stereo, visibility).Read("grid");
                    visibility.Finish(row);
                    if (request.EndsWith(" capture", StringComparison.Ordinal))
                        visibility.Capture(row, plugin.RunDir);
                }
                catch (Exception e) { row.Str("error", e.GetType().Name + ": " + e.Message); }
                Write(row);
            }
            catch (Exception e) { Warn(e); }
        }

        void Warn(Exception e)
        {
            if (e.Message == lastError) return;
            lastError = e.Message;
            plugin.Log.LogWarning("Observer: " + e.Message);
        }

        sealed class Snapshot
        {
            readonly JsonLine row;
            readonly int width = Screen.width, height = Screen.height;
            readonly List<string> errors = new List<string>();
            readonly Vector3[] corners = new Vector3[4];

            readonly StereoView stereo;
            readonly VisibilitySample visibility;
            readonly BattleWatch watch;
            internal Snapshot(JsonLine row, StereoView stereo, VisibilitySample visibility = null,
                BattleWatch watch = null)
            {
                this.row = row;
                this.stereo = stereo;
                this.visibility = visibility;
                this.watch = watch;
            }

            bool travel;
            internal void Read(string mode)
            {
                travel = mode == "travel";
                if (travel) stereo?.ObserveTravel(row);
                row.Int("width", width).Int("height", height).Str("scene", SceneManager.GetActiveScene().name);
                try { Contexts(); } catch (Exception e) { Error("contexts", e); }
                try { UI(); } catch (Exception e) { Error("ui", e); }
                if (mode == "full" && SceneManager.GetActiveScene().name == "ArkGlobal")
                    try { ArkScan(); } catch (Exception e) { Error("ark scan", e); }
                if (mode == "ark")
                    try { ArkViewSample.Read(row); } catch (Exception e) { Error("ark views", e); }
                else if (mode != "ui")
                    try { World(mode == "grid" || travel); } catch (Exception e) { Error("world", e); }
                if (mode == "grid" && stereo != null)
                    try { stereo.SurfaceView.ObservePanels(row,stereo); } catch (Exception e) { Error("panels",e); }
                row.Strs("errors", errors);
            }

            void ArkScan()
            {
                var scan = new JsonLine().Num("weight", Shader.GetGlobalFloat("Nooslider"));
                var type = Type.GetType("Mechanicus.ArkMechanicus.ArkMechanicusNoosphere, Assembly-CSharp",false);
                if (type != null) Values(scan,Object.FindObjectOfType(type),"isNoosphere");
                var mission = GameObject.Find("Canvas/UIArkMechanicus/ArkMission");
                var tiresus = mission ? mission.transform.Find(
                    "PositionMissionDetail-NEED_TO_BE_ACTIVE/Other-NEED_TO_BE_ACTIVE/Tiresus") : null;
                if (tiresus)
                {
                    scan.Bool("active",tiresus.gameObject.activeInHierarchy);
                    var group = tiresus.GetComponent<CanvasGroup>();
                    if (group) scan.Num("alpha",group.alpha);
                    foreach (var c in tiresus.GetComponents<MonoBehaviour>())
                    {
                        if (!c) continue;
                        string name = c.GetType().Name;
                        if (name == "UIPanel" || name == "UIStateButton")
                            scan.Obj(name, Values(new JsonLine(),c,"state"));
                    }
                }
                row.Obj("arkScan",scan);
            }

            void Error(string stage, Exception e)
            {
                string text = stage + ": " + e.GetType().Name + " " + e.Message;
                if (!errors.Contains(text)) errors.Add(text);
            }

            static object Static(Type type, string name) =>
                type?.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);

            void Contexts()
            {
                // Same existing singleton as Probe. Never invoke an Instance getter.
                var type = Type.GetType("BulwarkStudios.GameSystems.Contexts.GameContextSystem, Assembly-CSharp", false);
                object system = Static(type?.BaseType, "instance");
                if (system == null) { errors.Add("contexts unavailable"); return; }
                Values(row, system, "layer");
                var names = new List<string>();
                foreach (var f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (f.Name != "contexts" && !f.Name.EndsWith("Contexts")) continue;
                    if (f.Name == "availableContexts" || !(f.GetValue(system) is IList list)) continue;
                    foreach (object item in list)
                        if (item != null) names.Add(f.Name + "/" + item.GetType().Name);
                }
                row.Strs("contexts", names);
            }

            void UI()
            {
                var labels = new Dictionary<Selectable, List<string>>();
                var texts = new List<JsonLine>();
                foreach (var graphic in Object.FindObjectsOfType<Graphic>())
                {
                    try
                    {
                        if (!graphic || !graphic.isActiveAndEnabled || graphic.color.a <= 0) continue;
                        string text;
                        if (graphic is Text legacy) text = legacy.text;
                        else if (graphic is not Image && graphic is not RawImage)
                            text = Field(graphic, "m_text") as string; // TMP_Text, including subclasses
                        else
                        {
                            if (visibility != null &&
                                (!(graphic is Image img) || img.type != Image.Type.Filled || img.fillAmount > 0))
                                BoundsOf(graphic.rectTransform, graphic, true, false);
                            continue;
                        }
                        if (string.IsNullOrEmpty(text) || text.Trim().Length == 0) continue;
                        var box = BoundsOf(graphic.rectTransform, graphic, visibility != null, true);
                        if (box == null) continue;
                        var parent = graphic.GetComponentInParent<Selectable>();
                        if (parent)
                        {
                            if (!labels.TryGetValue(parent, out var parts))
                                labels[parent] = parts = new List<string>();
                            parts.Add(text.Trim());
                        }
                        texts.Add(box.Str("path", Probe.PathOf(graphic.transform)).Str("text", text.Trim())
                            .Bool("button", parent != null));
                    }
                    catch (Exception e) { Error("text", e); }
                }
                row.Objs("texts", texts);
                var buttons = new List<JsonLine>();
                foreach (var s in Selectable.allSelectables)
                {
                    try
                    {
                        if (!s || !s.isActiveAndEnabled) continue;
                        var box = BoundsOf(s.transform as RectTransform, s.targetGraphic);
                        if (box == null) continue;
                        string label = labels.TryGetValue(s, out var parts) ? string.Join(" / ", parts.ToArray()) : "";
                        buttons.Add(box.Str("path", Probe.PathOf(s.transform)).Str("label", label)
                            .Str("type", s.GetType().Name).Bool("interactable", s.IsInteractable() && !Blocked(s)));
                    }
                    catch (Exception e) { Error("button", e); }
                }
                row.Objs("buttons", buttons);
            }

            static bool Blocked(Selectable s)
            {
                foreach (var g in s.GetComponentsInParent<CanvasGroup>())
                {
                    if (!g.blocksRaycasts) return true;
                    if (g.ignoreParentGroups) break;
                }
                return false;
            }

            JsonLine BoundsOf(RectTransform rect, Graphic graphic, bool hud = false, bool text = false)
            {
                if (!rect) return null;
                var canvas = rect.GetComponentInParent<Canvas>();
                if (!canvas || !canvas.isActiveAndEnabled || !canvas.rootCanvas.isActiveAndEnabled) return null;
                var root = canvas.rootCanvas;
                var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
                if (cam && !cam.isActiveAndEnabled) return null;
                if (root.renderMode == RenderMode.WorldSpace && !cam) return null;
                if (graphic)
                {
                    var renderer = graphic.GetComponent<CanvasRenderer>();
                    if (renderer && (renderer.cull || (hud && renderer.GetAlpha() <= 0))) return null;
                }
                foreach (var group in rect.GetComponentsInParent<CanvasGroup>())
                    if (group.alpha <= 0) return null;

                float x0 = 0, y0 = 0, x1 = width, y1 = height;
                for (Transform t = rect; t; t = t.parent)
                {
                    if (!(t is RectTransform rt)) continue;
                    if (t != rect)
                    {
                        var mask = t.GetComponent<Mask>();
                        var clip = t.GetComponent<RectMask2D>();
                        if (!(mask && mask.isActiveAndEnabled) && !(clip && clip.isActiveAndEnabled)) continue;
                    }
                    rt.GetWorldCorners(corners);
                    var lo = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                    var hi = -lo;
                    foreach (var p in corners)
                    {
                        if (cam && cam.WorldToScreenPoint(p).z <= 0) return null;
                        var point = RectTransformUtility.WorldToScreenPoint(cam, p);
                        lo = Vector2.Min(lo, point);
                        hi = Vector2.Max(hi, point);
                    }
                    x0 = Math.Max(x0, lo.x); y0 = Math.Max(y0, lo.y);
                    x1 = Math.Min(x1, hi.x); y1 = Math.Min(y1, hi.y);
                }
                if (hud && x1 > x0 && y1 > y0)
                    visibility.Hud(graphic, root, x0, height - y1, x1, height - y0, text);
                return Observe.Rect(x0, y0, x1, y1, width, height);
            }

            Camera camera;
            readonly List<JsonLine> units = new List<JsonLine>(), rooms = new List<JsonLine>(),
                players = new List<JsonLine>(), skills = new List<JsonLine>(), portraits = new List<JsonLine>(),
                objectives = new List<JsonLine>(), cells = new List<JsonLine>(), handlers = new List<JsonLine>();

            void World(bool includeGrid)
            {
                if (visibility != null) camera = visibility.Desktop;
                else foreach (var cam in Camera.allCameras)
                    if (cam.name == "Main Camera" && Probe.PathOf(cam.transform).Contains("/CameraContainer/"))
                    { camera = cam; break; }
                if (camera) row.Str("camera", Probe.PathOf(camera.transform));

                // One opt-in pass. Keep the inactive/off-screen distinction for live combatants.
                foreach (var component in Object.FindObjectsOfType<MonoBehaviour>())
                {
                    if (!component) continue;
                    Type t = component.GetType();
                    if (t.Namespace == null || !t.Namespace.StartsWith("Mechanicus.", StringComparison.Ordinal)) continue;
                    try
                    {
                        switch (t.Name)
                        {
                            case "DungeonManager":
                                var mission = Static(t, "mission");
                                row.Str("mission", Name(mission));
                                Values(row, mission, "missionName");
                                Values(row, Static(t, "dungeonAwakeGauge"), "awakeValue");
                                break;
                            case "BattleManager":
                                string state = watch == null
                                    ? (Field(Static(t, "battleData"), "state") as Enum)?.ToString()
                                    : watch.Sample(t, SceneManager.GetActiveScene().name, Time.frameCount);
                                row.Str("battle", state)
                                    .Str("room", Name(Static(t, "room")));
                                break;
                            case "UIArkMechRewardWindow":
                                var deployment = Field(component, "deployment");
                                Values(row, deployment, "missionState", "dataEarned");
                                row.Str("rewardMission", Name(Field(deployment, "<Mission>k__BackingField")));
                                break;
                            case "TurnManager":
                                if (Field(component, "nbTurn") is int n) row.Int("turn", n);
                                object turn = Field(component, "currentTurnEntity");
                                row.Str("turnType", turn?.GetType().Name);
                                Link(row, "actor", Field(turn, "nodeControllable"));
                                break;
                            case "NodePlayer":
                                var player = Field(component, "data");
                                var stats = Values(new JsonLine(), player, "tacticalPoint", "missionEnded", "resourceData")
                                    .Str("player", Name(Field(player, "player")));
                                if (Field(player, "room") is Vector2 room) stats.Num("roomX", room.x).Num("roomY", room.y);
                                players.Add(stats);
                                break;
                            case "RoomTile":
                                var mesh = Field(component, "meshRoom") as Renderer;
                                var target = Target(mesh ? mesh.bounds.center : component.transform.position);
                                Values(target, component, "interactable");
                                var data = Field(component, "data");
                                if (Field(data, "position") is Vector2 pos) target.Num("roomX", pos.x).Num("roomY", pos.y);
                                rooms.Add(Values(target, data, "roomType", "revealEvent"));
                                break;
                            case "UIObjective":
                                var obj = Field(component, "objective");
                                if (obj != null)
                                    objectives.Add(Values(Values(new JsonLine(), obj, "objectiveName"),
                                        Field(obj, "data"), "isStarted", "isCompleted").Str("type", obj.GetType().Name));
                                break;
                            case "UIBtnCharacter":
                                var portrait = BoundsOf(component.transform as RectTransform, null);
                                if (portrait == null) break;
                                Link(portrait, "unit", Field(component, "nodePlayable"));
                                if (Field(component, "<IsSelected>k__BackingField") is bool selected)
                                    portrait.Bool("selected", selected);
                                portraits.Add(Values(portrait, component, "disable"));
                                break;
                            case "UIBtnSkill":
                            case "UIBtnSkillBase":
                            case "UIBtnEquipmentWeapon":
                            case "UIBtnSkillReload":
                                Skill(component);
                                break;
                            case "GridManager":
                                if (includeGrid && camera) Grid(component);
                                break;
                            default:
                                if (t.BaseType?.Name == "NodeControllable`4") Unit(component);
                                else if (component.isActiveAndEnabled && component is IPointerClickHandler)
                                    Handler(component);
                                break;
                        }
                    }
                    catch (Exception e) { Error(t.Name, e); }
                }
                row.Objs("units", units).Objs("players", players).Objs("rooms", rooms)
                    .Objs("portraits", portraits).Objs("skills", skills).Objs("objectives", objectives)
                    .Objs("handlers", handlers);
                if (includeGrid) row.Objs("cells", cells);
            }

            static string Name(object value) => value is Object obj && obj ? obj.name : null;

            static void Link(JsonLine target, string key, object value)
            {
                if (value is Component c && c) target.Int(key, c.GetInstanceID());
            }

            JsonLine Target(Vector3 position)
            {
                if (camera)
                {
                    Vector3 p = camera.WorldToScreenPoint(position);
                    var pixel = Pixel(p.x, p.y, p.z, width, height);
                    if (pixel != null) return pixel;
                }
                return new JsonLine();
            }

            void Unit(MonoBehaviour unit)
            {
                var data = Field(unit, "data");
                var node = Field(unit, "<Node>k__BackingField");
                var cell = Field(node, "data", "rootGridNode");
                var entry = Stats(data).Int("id", unit.GetInstanceID()).Str("type", unit.GetType().Name)
                    .Str("player", Name(Field(unit, "player"))).Str("cell", Cell(cell))
                    .Obj("at", Target(unit.transform.position));
                // A destination can be outside the native lens. Keep its ground
                // coordinates separate from the list of clickable screen cells.
                if (travel && Field(cell, "bounds") is Bounds ground)
                    entry.Obj("ground", Local(new Vec3(ground.center.x, ground.center.y, ground.center.z)));
                if (Field(node, "pivot") is Transform pivot && pivot) entry.Obj("pivot", Target(pivot.position));
                visibility?.Unit(unit, entry);
                units.Add(entry);
            }

            // Some controls handle pointer events directly. Do not advertise them as
            // enabled Selectables when we only know the handler and its geometry.
            void Handler(MonoBehaviour component)
            {
                var box = BoundsOf(component.transform as RectTransform, null);
                if (box == null) return;
                box.Str("type", component.GetType().Name).Str("path", Probe.PathOf(component.transform));
                if (Field(component, "<IsSelected>k__BackingField") is bool selected)
                    box.Bool("selected", selected);
                if (Field(component, "<Mission>k__BackingField") is Object mission && mission)
                    box.Str("mission", mission.name);
                handlers.Add(Values(box, component, "isDelay", "disabled", "isDisabled"));
            }

            void Skill(MonoBehaviour component)
            {
                var button = Field(component, "button") as Button;
                var skill = Field(component, "skill");
                if (!button || !button.isActiveAndEnabled || skill == null) return;
                var box = BoundsOf(button.transform as RectTransform, button.targetGraphic);
                if (box == null) return;
                box.Str("name", Name(Field(skill, "refSkill")) ?? Name(skill) ?? skill.GetType().Name)
                    .Bool("interactable", button.IsInteractable() && !Blocked(button) &&
                        !Equals(Field(component, "isDisabled"), true))
                    .Str("path", Probe.PathOf(button.transform));
                Link(box, "unit", Field(component, "nodeSkillable") ?? Field(skill, "nodeSkillable"));
                skills.Add(Values(box, Field(skill, "data"), "nbUseInTurn", "nbUseInFight",
                    "nbUseTotal", "cooldown", "nbCognitionPointSpent"));
            }

            void Grid(MonoBehaviour manager)
            {
                var grids = Field(manager, "grids") as IDictionary;
                // Build 14431362 stores Grid_1x1 under integer key 0, flying under 1.
                if (grids == null || !(Field(grids[0], "allGridNodes") is Array nodes)) return;
                foreach (object node in nodes)
                {
                    if (!(Field(node, "bounds") is Bounds bounds)) continue;
                    Vector3 p = camera.WorldToScreenPoint(bounds.center);
                    var pixel = Pixel(p.x, p.y, p.z, width, height);
                    if (pixel != null)
                    {
                        stereo?.ProjectCell(pixel,bounds.center);
                        visibility?.Tile(node, bounds);
                        if (travel) pixel.Num("worldX", bounds.center.x).Num("worldZ", bounds.center.z);
                        cells.Add(pixel.Str("cell", Cell(node)).Num("worldY",bounds.center.y));
                    }
                }
            }
        }
    }
}
