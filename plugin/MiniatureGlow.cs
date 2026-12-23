using System.Collections.Generic;
using UnityEngine;

namespace MechanicusVr
{
    // Light up the miniature a grip would pick up. Draws an extra copy of its
    // live geometry into the finished eye. The game's own materials and
    // renderers stay as they are.
    internal sealed class MiniatureGlow
    {
        readonly List<Renderer> parts = new List<Renderer>();
        readonly List<Mesh> baked = new List<Mesh>(), shapes = new List<Mesh>();
        readonly List<Matrix4x4> places = new List<Matrix4x4>();
        readonly List<Component> models = new List<Component>();
        Material flat;
        bool missing;
        int frame = -1;

        public int Count => models.Count;
        public void Clear() => models.Clear();

        public void Add(Component model)
        {
            if (model && !models.Contains(model)) models.Add(model);
        }

        // Fill the depth buffer without touching the colour.
        public bool Depth() => Pass(Color.white,0,1,true);

        bool Pass(Color color,int source,int destination,bool write)
        {
            if (missing) return false;
            if (!flat)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (!shader || !shader.isSupported) { missing = true; return false; }
                flat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                flat.SetInt("_Cull",0);
                flat.SetInt("_ZTest",(int)UnityEngine.Rendering.CompareFunction.LessEqual);
            }
            flat.SetInt("_SrcBlend",source);
            flat.SetInt("_DstBlend",destination);
            flat.SetInt("_ZWrite",write ? 1 : 0);
            flat.SetColor("_Color",color);
            return flat.SetPass(0);
        }

        // Tile markers and effect volumes hang off the model too, as see-through
        // materials. Only the solid body lights up or hides the fingers.
        public static bool Solid(Renderer part)
        {
            foreach (var material in part.sharedMaterials)
                if (material && material.renderQueue <= (int)UnityEngine.Rendering.RenderQueue.GeometryLast) return true;
            return false;
        }

        // Bake after the game has animated the model, once for both eyes.
        void Bake()
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            shapes.Clear();
            places.Clear();
            int used = 0;
            foreach (var model in models)
            {
                if (!model) continue;
                model.GetComponentsInChildren(false,parts);
                foreach (var part in parts)
                {
                    if (!part || !part.enabled || !part.isVisible || !Solid(part)) continue;
                    Mesh mesh = null;
                    if (part is SkinnedMeshRenderer skin && skin.sharedMesh)
                    {
                        if (used == baked.Count) baked.Add(new Mesh { hideFlags = HideFlags.HideAndDontSave });
                        mesh = baked[used++];
                        skin.BakeMesh(mesh);
                    }
                    else if (part is MeshRenderer && part.GetComponent<MeshFilter>() is MeshFilter filter)
                        mesh = filter.sharedMesh;
                    if (!mesh || mesh.vertexCount == 0) continue;
                    var at = part.transform;
                    shapes.Add(mesh);
                    places.Add(Matrix4x4.TRS(at.position,at.rotation,at.lossyScale));
                }
                parts.Clear();
            }
        }

        // Middle of the lit geometry, in world space.
        public Vector3 Centre
        {
            get
            {
                Bake();
                var sum = Vector3.zero;
                for (int i=0; i<shapes.Count; i++) sum += places[i].MultiplyPoint3x4(shapes[i].bounds.center);
                return shapes.Count == 0 ? sum : sum/shapes.Count;
            }
        }

        // Depth first, so overlapping parts add their light only once.
        // The matrix takes world space to the eye. See VrSurface.eyeView.
        public void Draw(Matrix4x4 eye,Color color)
        {
            if (models.Count == 0) return;
            Bake();
            if (Depth()) All(eye);
            if (Pass(color,(int)UnityEngine.Rendering.BlendMode.SrcAlpha,
                (int)UnityEngine.Rendering.BlendMode.One,false)) All(eye);
        }

        void All(Matrix4x4 eye)
        {
            for (int i=0; i<shapes.Count; i++) Graphics.DrawMeshNow(shapes[i],eye*places[i]);
        }

        public void Dispose()
        {
            foreach (var mesh in baked) Object.Destroy(mesh);
            baked.Clear();
            models.Clear();
            shapes.Clear();
            places.Clear();
            if (flat) Object.Destroy(flat);
            flat = null;
        }
    }
}
