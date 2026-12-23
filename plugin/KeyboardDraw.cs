using System;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        Texture2D keyAtlas;
        const string Glyphs = "0123456789+-ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

        // Five columns per glyph, low bit at the top. A small private atlas keeps
        // labels independent of the scene fonts, canvases and desktop capture.
        static Texture2D MakeKeyAtlas()
        {
            byte[] columns = { // mod-authored keyboard pixels
                62,81,73,69,62, 0,66,127,64,0, 98,81,73,73,70, 34,65,73,73,54, 24,20,18,127,16,
                39,69,69,69,57, 60,74,73,73,48, 1,113,9,5,3, 54,73,73,73,54, 6,73,73,41,30,
                8,8,62,8,8, 8,8,8,8,8,
                126,9,9,9,126, 127,73,73,73,54, 62,65,65,65,34, 127,65,65,34,28, 127,73,73,73,65,
                127,9,9,9,1, 62,65,73,73,122, 127,8,8,8,127, 0,65,127,65,0, 32,64,65,63,1,
                127,8,20,34,65, 127,64,64,64,64, 127,2,12,2,127, 127,4,8,16,127, 62,65,65,65,62,
                127,9,9,9,6, 62,65,81,33,94, 127,9,25,41,70, 70,73,73,73,49, 1,1,127,1,1,
                63,64,64,64,63, 31,32,64,32,31, 63,64,56,64,63, 99,20,8,20,99, 7,8,112,8,7, 97,81,73,69,67,
                32,84,84,84,120, 127,72,68,68,56, 56,68,68,68,40, 56,68,68,72,127, 56,84,84,84,24,
                8,126,9,1,2, 12,82,82,82,62, 127,8,4,4,120, 0,68,125,64,0, 32,64,68,61,0,
                127,16,40,68,0, 0,65,127,64,0, 124,4,24,4,120, 124,8,4,4,120, 56,68,68,68,56,
                126,18,18,18,12, 12,18,18,18,126, 124,8,4,4,8, 72,84,84,84,36, 4,63,68,64,32,
                60,64,64,32,124, 28,32,64,32,28, 60,64,48,64,60, 68,40,16,40,68, 14,80,80,80,62, 68,100,84,76,68
            };
            var pixels = new Color32[512 * 8];
            for (int i = 0; i < Glyphs.Length; i++)
                for (int x = 0; x < 5; x++)
                    for (int y = 0; y < 7; y++)
                        if ((columns[5*i+x] & (1<<y)) != 0)
                            pixels[(6-y)*512 + 8*i + x] = new Color32(255,255,255,255);
            var atlas = new Texture2D(512,8,TextureFormat.RGBA32,false);
            atlas.filterMode = FilterMode.Point;
            atlas.wrapMode = TextureWrapMode.Clamp;
            atlas.SetPixels32(pixels);
            atlas.Apply(false,true);
            return atlas;
        }

        Surface? tabSurface;
        Vec3 KeyPoint(float x, float y)
        {
            var face = tabSurface ?? panel;
            return face.At(x / face.W, 1 - y / face.H);
        }

        void KeyRect(float x, float y, float w, float h, float u = 0, float end = 1)
        {
            GL.TexCoord2(u,0); GL.Vertex(V(KeyPoint(x,y+h)));
            GL.TexCoord2(end,0); GL.Vertex(V(KeyPoint(x+w,y+h)));
            GL.TexCoord2(end,7f/8); GL.Vertex(V(KeyPoint(x+w,y)));
            GL.TexCoord2(u,7f/8); GL.Vertex(V(KeyPoint(x,y)));
        }

        void DrawKeyboard()
        {
            if (!keys.Visible) return;
            try
            {
                // Unity can deselect or hide a field between Update and eye capture.
                KeyGrid grid;
                Component field = keys.Grid.Binding ? BindingField(plugin.LiveContext + ":panel", out grid)
                    : FocusedField(out grid);
                if (!field || field != editing || !keys.Grid.Same(grid)) { ResetKeyboard(); return; }
                if (!keyAtlas) keyAtlas = MakeKeyAtlas();
                for (int pass = 0; pass < 2; pass++)
                {
                    draw.mainTexture = pass == 0 ? Texture2D.whiteTexture : keyAtlas;
                    if (!draw.SetPass(0)) throw new InvalidOperationException("Keyboard pass unavailable");
                    GL.Begin(GL.QUADS);
                    try
                    {
                        if (pass == 0)
                        {
                            GL.Color(new Color(.012f,.024f,.033f,1));
                            KeyRect(grid.X,grid.Y,grid.W*KeyGrid.Columns,grid.H*KeyGrid.Rows);
                        }
                        for (int i = 0; i < KeyGrid.Count; i++)
                        {
                            char k = grid.Cap(i,out int x,out int y,out int w,out int h);
                            if (k == '\0') continue;
                            if (pass == 0)
                            {
                                GL.Color(k == keys.Pressed ? new Color(.92f,.52f,.13f,1) :
                                    k == hot[0] || k == hot[1] ? new Color(.12f,.51f,.62f,1) :
                                    k == KeyGrid.Cancel ? new Color(.07f,.25f,.44f,1) :
                                    k == KeyGrid.Done || (k == KeyGrid.Case && keys.Upper) ? new Color(.05f,.39f,.31f,1) :
                                    new Color(.10f,.17f,.21f,1));
                                KeyRect(x,y,w,h);
                                continue;
                            }
                            GL.Color(k == keys.Pressed ? Color.black : Color.white);
                            string label = grid.Binding && k == KeyGrid.Erase ? "Bksp" : KeyGrid.Label(k,keys.Upper);
                            float scale = Math.Min(h / 12f, w / (6 * label.Length + 4f));
                            float left = x + (w - (label.Length * 6 - 1) * scale) / 2;
                            foreach (char ch in label)
                            {
                                int u = 8 * Glyphs.IndexOf(ch);
                                KeyRect(left, y+(h-7*scale)/2, 5*scale, 7*scale, u/512f, (u+5)/512f);
                                left += 6 * scale;
                            }
                        }
                    }
                    finally { GL.End(); }
                }
                keys.Painted();
            }
            catch (Exception e) { KeyboardFailure(e); }
        }

        void DisposeKeyboard()
        {
            if (keyAtlas) UnityEngine.Object.Destroy(keyAtlas);
            keyAtlas = null;
        }
    }
}
