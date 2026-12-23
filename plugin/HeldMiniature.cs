using System.Collections.Generic;
using UnityEngine;

namespace MechanicusVr
{
    // Build a static display copy from live, visible geometry only. Never
    // instantiate a game prefab or move the real unit or its colliders.
    internal sealed class HeldMiniature
    {
        readonly List<Mesh> baked = new List<Mesh>();
        readonly List<Renderer> parts = new List<Renderer>();
        GameObject root;
        readonly List<Transform> pieces = new List<Transform>();
        readonly List<Mesh> shapes = new List<Mesh>();
        Quaternion initial;
        Vector3 held;
        public string SeeThrough { get; private set; }  // parts left off the copy
        public int Count { get; private set; }

        // Hold is the point, in world space, that stays in the fist.
        public bool Capture(Component model, Vector3 pivot, Quaternion grip, Vector3 hold)
        {
            Clear();
            held = hold-pivot;
            SeeThrough = null;
            initial = Quaternion.Inverse(grip);
            root = new GameObject("VR inspection");
            root.hideFlags = HideFlags.HideAndDontSave;
            root.SetActive(false);
            root.transform.position = pivot;
            model.GetComponentsInChildren(false,parts);
            foreach (var part in parts)
            {
                if (!part || !part.enabled || !part.isVisible) continue;
                // The tile marker under the unit is one of these.
                if (!MiniatureGlow.Solid(part))
                {
                    SeeThrough = (SeeThrough == null ? "" : SeeThrough+" ")+part.name;
                    continue;
                }
                Mesh mesh;
                if (part is SkinnedMeshRenderer skin && skin.sharedMesh)
                {
                    mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                    baked.Add(mesh);
                    skin.BakeMesh(mesh);
                }
                else if (part is MeshRenderer && part.GetComponent<MeshFilter>() is MeshFilter filter)
                    mesh = filter.sharedMesh;
                else continue;
                if (!mesh || mesh.vertexCount == 0) continue;
                var piece = new GameObject("VR detail");
                piece.hideFlags = HideFlags.HideAndDontSave;
                piece.transform.SetParent(root.transform,false);
                piece.layer = part.gameObject.layer;
                piece.transform.position = part.transform.position;
                piece.transform.rotation = part.transform.rotation;
                piece.transform.localScale = part.transform.lossyScale;
                piece.AddComponent<MeshFilter>().sharedMesh = mesh;
                pieces.Add(piece.transform);
                shapes.Add(mesh);
                var renderer = piece.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = part.sharedMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Count++;
            }
            parts.Clear();
            return Count > 0;
        }

        public void Pose(Vector3 centre, Quaternion grip)
        {
            root.transform.rotation = grip * initial;
            root.transform.position = centre - root.transform.rotation*held;
        }

        public Vector3 At(float height) => root.transform.position + root.transform.rotation*Vector3.up*height;

        // The matrix takes world space to the eye. See VrSurface.eyeView.
        public void DrawShape(Matrix4x4 eye)
        {
            for (int i=0; i<pieces.Count; i++)
                Graphics.DrawMeshNow(shapes[i],eye*pieces[i].localToWorldMatrix);
        }

        public void Show(bool visible)
        {
            if (root) root.SetActive(visible);
        }

        public void Clear()
        {
            Show(false);
            if (root) Object.Destroy(root);
            root = null;
            foreach (var mesh in baked) Object.Destroy(mesh);
            baked.Clear();
            parts.Clear();
            pieces.Clear();
            shapes.Clear();
            Count = 0;
        }
    }
}
