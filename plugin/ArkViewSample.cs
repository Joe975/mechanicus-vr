using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MechanicusVr
{
    // Test-only candidate inventory. No camera cloning, render requests,
    // activation or mesh buffer access. A frustum hit does not prove visibility.
    internal static class ArkViewSample
    {
        static JsonLine Vector(Vector3 p) => Observe.Local(new Vec3(p.x, p.y, p.z));

        internal static void Read(JsonLine row)
        {
            if (SceneManager.GetActiveScene().name != "ArkGlobal")
                throw new InvalidOperationException("Expected ArkGlobal");
            var views = new List<JsonLine>();
            var renderers = Object.FindObjectsOfType<Renderer>();
            foreach (var cam in Resources.FindObjectsOfTypeAll<Camera>())
            {
                if (!cam || !cam.gameObject.scene.isLoaded ||
                    !(cam.name.StartsWith("Ark", StringComparison.Ordinal) ||
                      cam.transform.root.name.StartsWith("Ark", StringComparison.Ordinal))) continue;
                var view = new JsonLine().Str("camera", cam.name).Str("path", Probe.PathOf(cam.transform))
                    .Bool("active", cam.isActiveAndEnabled);
                views.Add(view);
                if (!cam.isActiveAndEnabled) continue;

                var planes = GeometryUtility.CalculateFrustumPlanes(cam);
                var items = new List<JsonLine>();
                foreach (var r in renderers)
                {
                    if (!r || !r.enabled || !r.gameObject.activeInHierarchy ||
                        (cam.cullingMask & (1 << r.gameObject.layer)) == 0 ||
                        !GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
                    var p = cam.WorldToViewportPoint(r.bounds.center);
                    var entry = new JsonLine().Str("type", r.GetType().Name)
                        .Str("path", Probe.PathOf(r.transform)).Str("scene", r.gameObject.scene.name)
                        .Num("u", p.x).Num("v", p.y).Num("depth", p.z).Obj("size", Vector(r.bounds.size));
                    Mesh mesh = null;
                    if (r is SkinnedMeshRenderer skin) mesh = skin.sharedMesh;
                    else if (r is MeshRenderer && r.GetComponent<MeshFilter>() is MeshFilter filter)
                        mesh = filter.sharedMesh;
                    if (mesh) entry.Int("vertices", mesh.vertexCount).Obj("localSize", Vector(mesh.bounds.size));
                    items.Add(entry);
                }
                view.Bool("orthographic", cam.orthographic).Num("fov", cam.fieldOfView)
                    .Num("near", cam.nearClipPlane).Num("far", cam.farClipPlane)
                    .Obj("position", Vector(cam.transform.position)).Objs("renderers", items);
            }
            row.Objs("arkViews", views);
        }
    }
}
