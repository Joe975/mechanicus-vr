using System;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        readonly Enginseer glove = new Enginseer();
        readonly Enginseer.Link[] links = new Enginseer.Link[Enginseer.Parts];
        readonly Mesh[] gloveMeshes = new Mesh[Enginseer.Parts];
        Material gloveMaterial, gloveGlass;
        Texture2D gloveAtlas;
        ConfigEntry<float> knuckleBend, middleBend, tipBend, thumbBend, thumbTip, opposition;
        ConfigEntry<float> fitOut, fitUp, fitForward, fitPitch, fitYaw, fitRoll, triggerRest, triggerPull, fingerTime, heldGlove, heldFade;
        readonly float[] indexCurl = new float[2], glass = new float[2];
        float curled;
        bool gloveFailed;

        void LoadGloves()
        {
            var shader = Shader.Find("Unlit/Texture");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing Unlit/Texture");
            gloveMaterial = new Material(shader) { hideFlags=HideFlags.HideAndDontSave };
            glove.Load(png =>
            {
                gloveAtlas = new Texture2D(2,2,TextureFormat.RGBA32,true) { hideFlags=HideFlags.HideAndDontSave };
                if (!gloveAtlas.LoadImage(png,true)) throw new InvalidOperationException("Invalid hand atlas");
                gloveMaterial.mainTexture = gloveAtlas;
                // Built into every player. Without it the glove stays solid.
                var clear = Shader.Find("Sprites/Default");
                if (clear && clear.isSupported)
                    gloveGlass = new Material(clear) { hideFlags=HideFlags.HideAndDontSave, mainTexture=gloveAtlas };
            }, (slot, data, indices) =>
            {
                var vertices = new Vector3[data.Length/5];
                var uv = new Vector2[vertices.Length];
                for (int i=0,j=0; i<vertices.Length; i++,j+=5)
                {
                    vertices[i] = new Vector3(data[j],data[j+1],data[j+2]);
                    uv[i] = new Vector2(data[j+3],data[j+4]);
                }
                // Match the two-sided atlas material, including the mirrored hand.
                var faces = new int[indices.Length*2];
                Array.Copy(indices,faces,indices.Length);
                for (int i=0; i<indices.Length; i++) faces[faces.Length-1-i]=indices[i];
                var mesh = gloveMeshes[slot] = new Mesh { hideFlags=HideFlags.HideAndDontSave };
                mesh.vertices=vertices;
                mesh.uv=uv;
                mesh.triangles=faces;
                mesh.UploadMeshData(true);
            });
        }

        Enginseer.Bends Bends => new Enginseer.Bends {
            Knuckle=knuckleBend.Value, Middle=middleBend.Value, Tip=tipBend.Value,
            Thumb=thumbBend.Value, ThumbTip=thumbTip.Value, Opposition=opposition.Value
        };

        void InitGloves(ConfigFile config)
        {
            ConfigEntry<float> Number(string name,float value,float min,float max,string help)
                => config.Bind("Hands",name,value,new ConfigDescription(help,new AcceptableValueRange<float>(min,max)));
            fitOut = Number("OffsetOut",0,-.15f,.15f,"Move both gloves toward the little finger's side in metres.");
            fitUp = Number("OffsetUp",0,-.15f,.15f,"Move both gloves up through the back of the hand in metres.");
            fitForward = Number("OffsetForward",0,-.15f,.15f,"Move both gloves along the fingers in metres.");
            fitPitch = Number("OffsetPitch",0,-90,90,"Tip the fingers of both gloves toward the palm in degrees.");
            fitYaw = Number("OffsetYaw",0,-90,90,"Turn the fingers of both gloves toward the little finger's side in degrees.");
            fitRoll = Number("OffsetRoll",0,-90,90,"Roll both gloves about the fingers in degrees.");
            triggerRest = Number("TriggerRest",.35f,0,1,"Index finger curl while it rests on the trigger.");
            triggerPull = Number("TriggerPull",.5f,0,1,"Index finger curl with the trigger fully pulled.");
            heldGlove = Number("HeldGlove",.12f,0,1,"How solid the glove is while it holds a character. One keeps it solid.");
            heldFade = Number("HeldFadeSeconds",.15f,0,1,"Seconds for the glove to turn see-through.");
            fingerTime = Number("FingerSeconds",.2f,0,1,"Seconds for the index finger to close completely.");
        }

        // From the unfiltered laser pose, so the gloves never lag the controllers.
        void FitGloves(HandSample[] samples,float now)
        {
            var nudge = HandFit.Nudge(fitOut.Value,fitUp.Value,fitForward.Value,fitPitch.Value,fitYaw.Value,fitRoll.Value);
            float dt = now-curled;
            curled = now;
            for (int h=0; h<2; h++)
            {
                var s = samples[h];
                var pose = HandFit.Place(h,s.Touch,s.AimPosition,s.AimRotation,nudge);
                pointers[h].HandPosition = pose.Position;
                pointers[h].HandRotation = pose.Rotation;
                pointers[h].IndexCurl = indexCurl[h] = GlovePose.Toward(indexCurl[h],
                    GlovePose.Index(s.TriggerTouched,s.Select,triggerRest.Value,triggerPull.Value),dt,fingerTime.Value);
                glass[h] = GlovePose.Toward(glass[h],Holding(h) ? 1 : 0,dt,heldFade.Value);
            }
        }

        bool Holding(int h) => pickup.Unit != 0 && pickup.Hand == h && !delivering;

        void DrawGloves(bool front)
        {
            if (gloveFailed || (front && !over[0] && !over[1])) return;
            try
            {
                if (!gloveMaterial) LoadGloves();
                // Fingers in front of a held piece cover it, the palm behind it doesn't.
                if (Held.Count > 0 && glow.Depth()) Held.DrawShape(eyeView*Seat);
                var bends = Bends;
                for (int h=0; h<2; h++)
                {
                    var s = pointers[h];
                    if (over[h] != front || !s.Active || !s.GripValid || !s.AimValid) continue;
                    var root = Matrix4x4.TRS(V(s.HandPosition),Q(s.HandRotation),
                        new Vector3(GlovePose.Side(h),1,1)*handScale.Value);
                    glove.Pose(links,s.IndexCurl,s.Squeeze,Holding(h),bends);
                    float solid = 1-glass[h]*(1-heldGlove.Value);
                    // Depth first, so only the nearest surface of the glove is blended.
                    if (solid < .999f && gloveGlass && glow.Depth())
                    {
                        DrawGlove(root);
                        gloveGlass.color = new Color(1,1,1,solid);
                        if (!gloveGlass.SetPass(0)) throw new InvalidOperationException("Clear hand pass unavailable");
                    }
                    else if (!gloveMaterial.SetPass(0)) throw new InvalidOperationException("Hand pass unavailable");
                    DrawGlove(root);
                }
            }
            catch (Exception e)
            {
                gloveFailed=true;
                DisposeGloves();
                plugin.Log.LogWarning("Gloves unavailable: "+e.Message);
            }
            finally { GL.Clear(true,false,Color.clear); }
        }

        void DrawGlove(Matrix4x4 root)
        {
            for (int i=0; i<links.Length; i++)
            {
                var local = Matrix4x4.TRS(V(links[i].Position),Q(links[i].Rotation),Vector3.one);
                Graphics.DrawMeshNow(gloveMeshes[i],eyeView*root*local);
            }
        }

        void DisposeGloves()
        {
            if (gloveGlass) Object.Destroy(gloveGlass);
            foreach (var mesh in gloveMeshes) if (mesh) Object.Destroy(mesh);
            if (gloveMaterial) Object.Destroy(gloveMaterial);
            if (gloveAtlas) Object.Destroy(gloveAtlas);
        }
    }
}
