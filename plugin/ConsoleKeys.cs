using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;

namespace MechanicusVr
{
    // The acting unit's weapon bar as raised keys. A fingertip pushes one down
    // and the ordinary laser click selects it, so the game sees no new input.
    internal sealed partial class VrSurface
    {
        readonly FingerPoke[] poke = { new FingerPoke(), new FingerPoke() };
        readonly KeyFist[] fist = new KeyFist[2];
        readonly bool[] over = new bool[2];
        readonly int[] hoverKey = new int[2], aimKey = new int[2];
        readonly float[] aimUntil = new float[2];
        readonly Beam[] aim = new Beam[2];
        readonly Vec3[] tip = new Vec3[2];
        readonly List<int> keyOrder = new List<int>();
        readonly KeySound keySound = new KeySound();
        ConfigEntry<float> keyRaise, keyPress, keyRelease, keySlip, keyNear, keySlack, keyWait, buzz, clickVolume;
        PokeClick pokeClick;
        readonly PokeHold pokeHold = new PokeHold();
        bool pokeSent;
        string pokeTarget;
        int pokeX, pokeY, lastKey;

        void InitConsole(ConfigFile config)
        {
            var d = new FingerPoke();
            ConfigEntry<float> Number(string name,float value,float min,float max,string help)
                => config.Bind("Console",name,value,new ConfigDescription(help,new AcceptableValueRange<float>(min,max)));
            keyRaise = Number("KeyHeight",d.Raise,.004f,.04f,"How far a usable key stands off the console in metres.");
            keyPress = Number("PressDepth",d.PressAt,.002f,.03f,"How far a key must be pushed to select it, in metres.");
            keyRelease = Number("ReleaseDepth",d.ReleaseAt,.001f,.02f,"Depth in metres a pushed key must rise past before it can be pushed again.");
            keySlip = Number("Slip",d.Slip,.003f,.05f,"Sideways motion in metres that cancels a push, so brushing past does nothing.");
            keyNear = Number("Near",d.Near,.01f,.15f,"Distance in metres at which a hand works the keys instead of its laser.");
            keySlack = Number("TriggerSlack",.1f,.02f,.9f,"Keys ignore a hand whose trigger is pulled further than this, because that curls the finger.");
            keyWait = Number("Wait",.5f,.1f,2,"Seconds a push may wait for the pointer.");
            buzz = Number("Buzz",.6f,0,1,"Controller vibration when a key is pushed. Zero turns it off.");
            clickVolume = Number("ClickVolume",.35f,0,1,"Key click volume. Zero turns it off.");
        }

        bool ConsoleReady => TabsVisible && anchored.Console != null && anchored.Keys.Count > 0 &&
            showHands.Value && gloveMaterial && !gloveFailed;

        void ResetConsole()
        {
            for (int h=0; h<2; h++)
            {
                poke[h].Reset();
                over[h] = false;
                hoverKey[h] = aimKey[h] = 0;
            }
            pokeClick = default;
            pokeHold.Reset();
            pokeSent = false;
        }

        int FaceOf(int id)
        {
            for (int i=0; i<anchored.Keys.Count; i++) if (anchored.Keys[i].Id == id) return i;
            return -1;
        }

        int KeyAt(int x,int y)
        {
            for (int i=0; i<anchored.Faces.Count; i++)
            {
                var f = anchored.Faces[i];
                if (x >= f.X && x < f.Right && y >= f.Y && y < f.Bottom) return anchored.Keys[i].Id;
            }
            return 0;
        }

        // Runs after the lasers are cast. Returns the grips that still mean the
        // table: closing a fist to point at the keys must not pull it.
        int PokeHands(AnalogButton[] select,AnalogButton[] confirm,AnalogButton[] squeeze,int mask,bool ready,float now)
        {
            bool on = ConsoleReady;
            for (int h=0; h<2; h++)
            {
                if (!fist[h].Update(squeeze[h].Down,squeeze[h].Pressed,
                    on && poke[h].Close && lit[h] == 0 && pickup.Unit == 0)) continue;
                mask &= ~(1<<h);
                hands[h].Squeeze = 0;
            }
            for (int h=0; h<2; h++)
            {
                over[h] = false;
                if (!on || !Tracked(h))
                {
                    poke[h].Reset();
                    hoverKey[h] = 0;
                    continue;
                }
                var s = hands[h];
                var pose = anchored.Console.Pose;
                glove.Pose(links,s.IndexCurl,pointers[h].Squeeze,false,Bends);
                tip[h] = glove.PointAt(links,h,handScale.Value,s.HandPosition,s.HandRotation);
                var p = poke[h];
                p.Raise = keyRaise.Value; p.PressAt = Math.Min(keyPress.Value,keyRaise.Value);
                p.ReleaseAt = keyRelease.Value; p.Slip = keySlip.Value; p.Near = keyNear.Value;
                bool free = WeaponConsole.Ready(true,pickup.Unit != 0 || pickupLock,mask != 0,
                    s.Select > keySlack.Value,!ready || edit.Busy || pressed);
                int touched = p.Key;
                var e = p.Step(free,WeaponConsole.Local(pose,tip[h]),anchored.Keys,now);
                over[h] = WeaponConsole.Local(pose,s.HandPosition).Z > -.05f && (s.HandPosition-pose.Position).Length < .6f*pose.Scale;
                if (e == PokeEvent.Press && !pokeSent)
                {
                    KeyTarget(p.Key,out _,out _,out _,out var guarded);
                    if (!guarded) pokeClick.Begin(p.Key,h,now,keyWait.Value);
                    else if (pokeHold.Key == 0 || pokeHold.Hand == h || !poke[pokeHold.Hand].Pressed)
                    {
                        pokeHold.Begin(p.Key,h);
                        if (buzz.Value > 0) plugin.Xr?.Buzz(h,.015f,buzz.Value*.5f);
                    }
                }
                if (e != PokeEvent.None) LogPoke(e.ToString(),h,p.Key != 0 ? p.Key : touched,null);
                if (p.Close && free && !confirm[h].Down)
                {
                    beam[h] = KeyBeam(p.Hover,h,now);
                    // The finger names a weapon just as a laser would. A press by
                    // the other hand still takes the pointer back.
                    if (p.Hover != 0 && p.Hover != hoverKey[h] && !confirm[1-h].Down && !select[1-h].Down &&
                        !moveShortcut.Active && mouse.CanTransfer) owner = h;
                }
                hoverKey[h] = p.Close ? p.Hover : 0;
            }
            HoldKey(on,now);
            return mask;
        }

        void HoldKey(bool on,float now)
        {
            int key = pokeHold.Key, h = pokeHold.Hand;
            if (key == 0) return;
            if (!on) { pokeHold.Reset(); return; }
            var before = pokeHold.Guard.Prompt;
            pokeHold.Guard.HoldSeconds = plugin.EndTurnHoldSeconds.Value;
            KeyTarget(key,out _,out _,out _,out var guarded);
            if (pokeHold.Step(poke[h].Pressed && poke[h].Key == key,guarded,Time.unscaledDeltaTime,now,cancelNotice.Value))
                pokeClick.Begin(key,h,now,keyWait.Value,true);
            if (before != pokeHold.Guard.Prompt && plugin.RunDir != null)
                plugin.Records.Write(new JsonLine().Str("kind","end-turn").Str("prompt",pokeHold.Guard.Prompt.ToString())
                    .Int("hand",h).Int("key",key).Num("held",pokeHold.Guard.HeldFor).Bool("finger",true));
        }

        // Resting a finger only shows the key's details, so ask the game which
        // button it is ten times a second. A push always checks again.
        Beam KeyBeam(int id,int h,float now)
        {
            if (id != aimKey[h] || !(now < aimUntil[h]))
            {
                aimKey[h] = id;
                aimUntil[h] = now+.1f;
                var found = new Beam { Hud = true };
                found.Valid = id != 0 && KeyTarget(id,out found.X,out found.Y,out found.Target,out found.EndTurn);
                aim[h] = found;
            }
            var b = aim[h];
            b.Start = b.End = tip[h];
            int face = FaceOf(id);
            b.Handle = face < 0 ? anchored.Console : anchored.Faces[face].Quad;
            if (b.Valid) b.Anchor = b.Handle.Id;
            return b;
        }

        bool KeyTarget(int id,out int x,out int y,out string target,out bool guarded)
        {
            guarded = false;
            x = y = -1;
            target = null;
            int i = FaceOf(id);
            if (i < 0) return false;
            var f = anchored.Faces[i];
            x = (f.X+f.Right)/2;
            y = (f.Y+f.Bottom)/2;
            target = UiTarget(x,y,out guarded,out var label);
            return target != null && label != null && label == f.Quad;
        }

        // Deliver one push through the same native click as the laser. True while
        // the click owns the pointer.
        bool PokePress(bool ready,string context,float now)
        {
            if (!pokeClick.Waiting) return false;
            bool start = false;
            if (!pokeSent)
            {
                if (pokeClick.Expired(now) || !ready)
                {
                    LogPoke("refused",pokeClick.Hand,pokeClick.Key,ready ? "pointer" : "transition");
                    pokeClick = default;
                    return false;
                }
                if (pressed || !mouse.CanTransfer || !KeyTarget(pokeClick.Key,out pokeX,out pokeY,out pokeTarget,out var guarded) ||
                    !pokeClick.Suits(guarded)) return false;
                if (!mouse.Armed(context))
                {
                    mouse.Tick(true,pokeX,pokeY,false,false,0,context,now,pokeTarget);
                    return true;
                }
                pokeSent = start = true;
                owner = pokeClick.Hand;
                anchorPress = default;
                lastKey = pokeClick.Key;
                int? felt = buzz.Value > 0 ? plugin.Xr?.Buzz(owner,.03f,buzz.Value) : null;
                bool heard = keySound.Play(clickVolume.Value);
                plugin.Records.Write(new JsonLine().Str("kind","poke").Str("event","click").Int("hand",owner).Int("key",lastKey)
                    .Int("x",pokeX).Int("y",pokeY).Str("target",pokeTarget).Str("context",context).Bool("sound",heard)
                    .Str("buzz",felt.HasValue ? XrResults.Name(felt.Value) : "none"));
            }
            else if (!ready)
            {
                pokeClick = default;
                pokeSent = false;
                mouse.Reset();
                return false;
            }
            dispatched = false;
            mouse.Tick(true,pokeX,pokeY,start,false,0,context,now,pokeTarget);
            if (mouse.Idle) { pokeClick = default; pokeSent = false; }
            return true;
        }

        void LogPoke(string name,int hand,int key,string why)
        {
            var local = anchored.Console == null ? tip[hand] : WeaponConsole.Local(anchored.Console.Pose,tip[hand]);
            plugin.Records.Write(new JsonLine().Str("kind","poke").Str("event",name).Int("hand",hand).Int("key",key)
                .Str("why",why).Num("u",local.X).Num("v",local.Y).Num("height",local.Z));
        }

        // Which weapon the player chose, while the game waits for its target.
        bool Chosen(int id) => id == lastKey && plugin.LiveContext != null &&
            plugin.LiveContext.StartsWith("GameContextBattleControlSkill",StringComparison.Ordinal);

        void ObserveConsole(JsonLine row,Func<Vec3,JsonLine> point)
        {
            if (anchored.Console == null) return;
            var pose = anchored.Console.Pose;
            var rows = new List<JsonLine>();
            for (int i=0; i<anchored.Keys.Count; i++)
            {
                var k = anchored.Keys[i];
                rows.Add(new JsonLine().Int("id",k.Id).Bool("live",k.Live).Bool("chosen",Chosen(k.Id))
                    .Str("path",anchored.Faces[i].Button ? Probe.PathOf(anchored.Faces[i].Button.transform) : null)
                    .Num("width",k.Right-k.Left).Num("height",k.Top-k.Bottom)
                    .Obj("top",point(WeaponConsole.At(pose,k.Centre.X,k.Centre.Y,k.Live ? keyRaise.Value : 0)))
                    .Obj("base",point(WeaponConsole.At(pose,k.Centre.X,k.Centre.Y,0))));
            }
            row.Objs("keys",rows).Obj("leftTip",point(tip[0])).Obj("rightTip",point(tip[1]));
        }

        static readonly Color plateColor = new Color(.010f,.007f,.006f,1), wallFront = new Color(.12f,.05f,.032f,1),
            wallSide = new Color(.04f,.018f,.013f,1), rimColor = new Color(.26f,.12f,.07f,1);

        void DrawConsole(Vec3 eye)
        {
            var q = anchored.Console;
            if (q == null) return;
            var pose = q.Pose;
            var keys = anchored.Keys;
            Vec3 P(float x,float y,float h) => WeaponConsole.At(pose,x,y,h);
            void Face(Vec3 a,Vec3 b,Vec3 c,Vec3 d,Color color) { GL.Color(color); Quad(a,b,c,d,false); }
            var seen = WeaponConsole.Local(pose,eye);
            float Height(int i)
            {
                var k = keys[i];
                if (!k.Live) return .003f;
                float sink = 0;
                for (int h=0; h<2; h++) if (poke[h].Key == k.Id) sink = Math.Max(sink,poke[h].Sink);
                return Math.Max(.003f,keyRaise.Value-sink);
            }
            void Box(float l,float r,float b,float t,float low,float high)
            {
                if (seen.Y < b) Face(P(l,b,low),P(r,b,low),P(r,b,high),P(l,b,high),wallFront);
                if (seen.Y > t) Face(P(l,t,low),P(r,t,low),P(r,t,high),P(l,t,high),wallSide);
                if (seen.X < l) Face(P(l,b,low),P(l,t,low),P(l,t,high),P(l,b,high),wallSide);
                if (seen.X > r) Face(P(r,b,low),P(r,t,low),P(r,t,high),P(r,b,high),wallSide);
            }
            void Rim(float l,float r,float b,float t,float h,float w,Color color)
            {
                Face(P(l,b,h),P(r,b,h),P(r,b+w,h),P(l,b+w,h),color);
                Face(P(l,t-w,h),P(r,t-w,h),P(r,t,h),P(l,t,h),color);
                Face(P(l,b,h),P(l+w,b,h),P(l+w,t,h),P(l,t,h),color);
                Face(P(r-w,b,h),P(r,b,h),P(r,t,h),P(r-w,t,h),color);
            }
            void Begin(Texture face)
            {
                draw.mainTexture = face;
                if (!draw.SetPass(0)) throw new InvalidOperationException("console pass unavailable");
                GL.Begin(GL.QUADS);
            }

            if (keys.Count > 0)
            {
                Begin(Texture2D.whiteTexture);
                float l = float.MaxValue, b = float.MaxValue, r = float.MinValue, t = float.MinValue;
                foreach (var k in keys)
                {
                    if (k.Aside) continue;
                    l = Math.Min(l,k.Left); r = Math.Max(r,k.Right);
                    b = Math.Min(b,k.Bottom); t = Math.Max(t,k.Top);
                }
                const float m = WeaponConsole.Margin;
                l -= m; r += m; b -= m; t += m;
                Box(l,r,b,t,-.018f,0);
                Face(P(l,b,0),P(r,b,0),P(r,t,0),P(l,t,0),plateColor);
                Rim(l,r,b,t,0,.0015f,rimColor);
                GL.End();
            }

            var texture = anchored.Layer(q);
            bool flip = flipHud.Value;
            Begin(texture);
            GL.Color(Color.white);
            Crop(q,texture,q.X,q.Y,q.Right,q.Bottom,q.Face.At(0,0),q.Face.At(1,0),q.Face.At(1,1),q.Face.At(0,1),flip);
            GL.End();
            if (keys.Count == 0) return;

            // Far keys first. The plate faces the player, so nearer keys may
            // cover part of the ones behind but never the reverse.
            keyOrder.Clear();
            for (int i=0; i<keys.Count; i++) keyOrder.Add(i);
            keyOrder.Sort((a,b) => (P(keys[b].Centre.X,keys[b].Centre.Y,0)-eye).Length
                .CompareTo((P(keys[a].Centre.X,keys[a].Centre.Y,0)-eye).Length));
            const float gap = .0012f;
            Begin(Texture2D.whiteTexture);
            foreach (int i in keyOrder)
            {
                var k = keys[i];
                float h = Height(i);
                Face(P(k.Left,k.Bottom,0),P(k.Right,k.Bottom,0),P(k.Right,k.Top,0),P(k.Left,k.Top,0),plateColor);
                Box(k.Left+gap,k.Right-gap,k.Bottom+gap,k.Top-gap,0,h);
                Face(P(k.Left+gap,k.Bottom+gap,h),P(k.Right-gap,k.Bottom+gap,h),
                    P(k.Right-gap,k.Top-gap,h),P(k.Left+gap,k.Top-gap,h),plateColor);
            }
            GL.End();
            texture = null;
            foreach (int i in keyOrder)
            {
                var k = keys[i];
                var f = anchored.Faces[i];
                float h = Height(i);
                var layer = anchored.Layer(f.Quad);
                if (layer != texture)
                {
                    if (texture != null) GL.End();
                    Begin(texture = layer);
                }
                GL.Color(k.Live ? Color.white : new Color(.45f,.45f,.45f,1));
                Crop(f.Quad,texture,f.X,f.Y,f.Right,f.Bottom,P(k.Left+gap,k.Bottom+gap,h),P(k.Right-gap,k.Bottom+gap,h),
                    P(k.Right-gap,k.Top-gap,h),P(k.Left+gap,k.Top-gap,h),flip);
            }
            GL.End();
            Begin(Texture2D.whiteTexture);
            foreach (int i in keyOrder)
            {
                var k = keys[i];
                bool hover = poke[0].Hover == k.Id || poke[1].Hover == k.Id;
                bool down = (poke[0].Pressed && poke[0].Key == k.Id) || (poke[1].Pressed && poke[1].Key == k.Id);
                var color = down ? Color.white : Chosen(k.Id) ? guideGold : hover ? guideTeal : k.Live ? rimColor : wallSide;
                Rim(k.Left+gap,k.Right-gap,k.Bottom+gap,k.Top-gap,Height(i),
                    down || hover || Chosen(k.Id) ? .0022f : .0012f,color);
                if (pokeHold.Key != k.Id || !(pokeHold.Guard.Progress > 0)) continue;
                // Fills from the left while the push is held.
                float top = Height(i)+.0006f, fill = k.Left+gap+(k.Right-k.Left-2*gap)*pokeHold.Guard.Progress;
                Face(P(k.Left+gap,k.Bottom+gap,top),P(fill,k.Bottom+gap,top),
                    P(fill,k.Bottom+gap+.012f,top),P(k.Left+gap,k.Bottom+gap+.012f,top),guideGold);
            }
            for (int h=0; h<2; h++)
            {
                if (!over[h] || !poke[h].Close) continue;
                // A shadow under the fingertip shows how far it still has to go.
                var at = WeaponConsole.Local(pose,tip[h]);
                int i = poke[h].Hover != 0 ? FaceOf(poke[h].Hover) : -1;
                float top = i >= 0 ? Height(i) : 0, away = Mathf.Clamp01((at.Z-top)/.05f), s = .004f+.006f*away;
                GL.Color(new Color(0,0,0,.65f*(1-away*.7f)));
                Quad(P(at.X,at.Y-s,top),P(at.X+s,at.Y,top),P(at.X,at.Y+s,top),P(at.X-s,at.Y,top),false);
            }
            GL.End();
        }

        static void Crop(HudQuad q,RenderTexture texture,int x,int y,int right,int bottom,Vec3 a,Vec3 b,Vec3 c,Vec3 d,bool flip)
        {
            float u0 = x/(float)texture.width, u1 = right/(float)texture.width;
            float v0 = q.V(bottom,texture.height,flip), v1 = q.V(y,texture.height,flip);
            GL.TexCoord2(u0,v0); GL.Vertex(V(a));
            GL.TexCoord2(u1,v0); GL.Vertex(V(b));
            GL.TexCoord2(u1,v1); GL.Vertex(V(c));
            GL.TexCoord2(u0,v1); GL.Vertex(V(d));
        }
    }
}
