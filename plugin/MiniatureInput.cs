using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    internal sealed partial class VrSurface
    {
        internal readonly HeldMiniature Held = new HeldMiniature();
        readonly MiniatureGlow glow = new MiniatureGlow();
        readonly List<EnemyTiles.Piece> pieces = new List<EnemyTiles.Piece>();
        readonly List<MiniatureBody> bodies = new List<MiniatureBody>();
        readonly int[] choice = { -1,-1 }, lit = new int[2];
        readonly float[] gap = new float[2];
        ConfigEntry<bool> showHands, pickupEnabled, dropEnabled, freeMoves, tracePickup, pickupHint;
        ConfigEntry<float> handScale, grabRadius, lift, dropWithin, edgeReach, tileKeep, moveWait, palmForward, palmDown, holdReach, glowStrength, hintRange, holdHint;
        AimCue pickupCue;
        Vec3 pickupSpot;
        MiniatureGrip pickup;
        MonoBehaviour piece;
        DropCell homeCell;
        Vector3 startPivot, startPalm;
        float pieceHeight, grabbed;
        string searchError, gridError, tileNote;
        readonly MoveGrid moves = new MoveGrid();
        AutoMove autoMove;
        Retake retake;
        bool settled;
        DropCell dropCell;
        int dropX,dropY,dropTile,dropSpot;
        bool delivering, pickupLock;

        void InitHands(ConfigFile config)
        {
            ConfigEntry<float> Number(string name,float value,float min,float max,string help)
                => config.Bind("Hands",name,value,new ConfigDescription(help,new AcceptableValueRange<float>(min,max)));
            showHands = config.Bind("Hands","Visible",true,"Draw articulated mechanical hands in battle.");
            pickupEnabled = config.Bind("Hands","Pickup",true,"Grip a nearby miniature to inspect it.");
            dropEnabled = config.Bind("Hands","MovePreview",true,"Set the active piece down on a tile to move it there.");
            freeMoves = config.Bind("Hands","MoveOnRelease",true,"Letting go makes a move that costs nothing and draws no fire. Off, every move waits for A/X.");
            tracePickup = config.Bind("Test","TracePickup",false,"Record test contacts and pickup calibration in an isolated run.");
            InitGloves(config);
            handScale = Number("Scale",1,.5f,1.5f,"Glove size relative to the controller.");
            var bends = Enginseer.Bends.Full;
            knuckleBend = Number("KnuckleBend",bends.Knuckle,0,90,"Maximum knuckle curl in degrees.");
            middleBend = Number("MiddleBend",bends.Middle,0,100,"Maximum middle joint curl in degrees.");
            tipBend = Number("TipBend",bends.Tip,0,80,"Maximum fingertip curl in degrees.");
            thumbBend = Number("ThumbBend",bends.Thumb,0,90,"Maximum thumb base curl in degrees.");
            thumbTip = Number("ThumbTip",bends.ThumbTip,0,90,"Maximum thumb tip curl in degrees.");
            opposition = Number("Opposition",bends.Opposition,0,60,"Thumb rotation toward the palm in degrees.");
            palmForward = Number("PalmForward",MiniatureBody.PalmForward,-.1f,.2f,"Centre of the closed fist ahead of the grip in metres.");
            palmDown = Number("PalmDown",MiniatureBody.PalmDown,-.1f,.1f,"Centre of the closed fist below the grip, toward the palm, in metres.");
            grabRadius = Number("GrabRadius",.07f,.005f,.2f,"Distance in metres from the fist to the middle of a character, anywhere from feet to head.");
            holdReach = Number("HoldReach",.03f,0,.1f,"A character stays where the fist took it, up to this far from its middle in metres. A grip from further out pulls it in to here.");
            glowStrength = Number("Glow",.4f,0,1,"Light on the character a grip would pick up. Zero turns it off.");
            hintRange = Number("HintRange",.2f,0,.5f,"Distance in metres at which an empty hand is told to reach closer.");
            holdHint = Number("HoldHintSeconds",3,0,30,"Seconds to show how to put a character back after lifting it.");
            pickupHint = config.Bind("Hands","PickupHint",true,"Explain how to pick up a character. Turns itself off after the first one.");
            lift = Number("Lift",.025f,.005f,.2f,"Raise a piece this far in metres before a drop can preview a move.");
            dropWithin = Number("DropWithin",.2f,.02f,.6f,"Height of the character's feet above the board in metres below which letting go moves it. Higher puts it back.");
            edgeReach = Number("DropPastEdge",.08f,0,.3f,"How far past the last tile in metres a drop still lands on it.");
            tileKeep = Number("TileKeep",.012f,0,.05f,"How much closer in metres another tile must be before the landing tile changes.");
            moveWait = Number("MoveWait",2,.5f,5,"Seconds to wait for the game's preview before a free move is left for A/X.");
        }

        void PickupLog(string action,Vector3 point)
        {
            plugin.Records.Write(new JsonLine().Str("kind","miniature").Str("action",action)
                .Int("unit",pickup.Unit).Int("actor",pickup.Actor).Int("hand",pickup.Hand)
                .Int("parts",Held.Count).Int("x",dropX).Int("y",dropY)
                .Str("local",C(rig.ToLocal(point)).ToString()));
        }

        Matrix4x4 Seat
        {
            get
            {
                var frame = rig.WorldFrame;
                return Matrix4x4.TRS(V(frame.Position),Q(frame.Rotation),Vector3.one*frame.Scale);
            }
        }

        bool PickupContext => Table && pickupEnabled.Value && boardAim.Enabled &&
            (plugin.LiveContext == "GameContextBattleControlMe" || plugin.LiveContext == ActionConfirm.Move);

        bool PickupFree(AnalogButton[] select,AnalogButton[] confirm,bool enabled) => enabled && PickupContext &&
            !select[0].Down && !select[1].Down && !confirm[0].Down && !confirm[1].Down && !edit.Busy && !pressed &&
            !moveShortcut.Active && !edge.Driving && HudVisible;

        Vec3 Palm(int h) => MiniatureBody.Palm(hands[h].HandPosition,hands[h].HandRotation,palmForward.Value,palmDown.Value);

        bool Tracked(int h) => hands[h].Active && hands[h].GripValid && hands[h].AimValid;

        // Which piece each hand would take, before panels or the table claim
        // the grip. Returns true on a fresh grip over a lit piece.
        bool FindPieces(AnalogButton[] select,AnalogButton[] confirm,AnalogButton[] squeeze,int mask,bool enabled,string context)
        {
            choice[0] = choice[1] = -1;
            gap[0] = gap[1] = float.MaxValue;
            if (pickup.Unit != 0 || pickupLock || !enabled || !PickupContext) { lit[0] = lit[1] = 0; return false; }
            int fresh = (squeeze[0].Pressed ? 1 : 0) | (squeeze[1].Pressed ? 2 : 0);
            bool free = PickupFree(select,confirm,enabled) && mouse.CanTransfer;
            try
            {
                boardAim.Pieces.Near(rig.ToWorld(V(Palm(0))),rig.ToWorld(V(Palm(1))),.45f*rig.UnitsPerMetre,pieces);
                bodies.Clear();
                foreach (var p in pieces)
                    bodies.Add(new MiniatureBody(p.Unit.GetInstanceID(),C(rig.ToLocal(p.Pivot)),
                        C(rig.ToLocal(new Vector3(p.Pivot.x,Mathf.Max(p.Pivot.y,p.Top),p.Pivot.z)))));
                for (int h=0; h<2; h++)
                {
                    if (!Tracked(h)) { lit[h] = 0; continue; }
                    int found = MiniatureBody.Nearest(bodies,Palm(h),grabRadius.Value,lit[h],.01f,out gap[h]);
                    bool usable = found >= 0 && free && !beam[h].Tab && (mask & ~fresh) == 0;
                    if (usable) choice[h] = found;
                    else if ((fresh & (1<<h)) != 0) MissedGrip(h,found >= 0,free);
                    lit[h] = usable ? bodies[found].Unit : 0;
                    if (!usable || mask != 0) continue;
                    glow.Add(pieces[found].Model);
                }
                if (mask == 0 && free) ReachCue(context);
            }
            catch (Exception ex)
            {
                choice[0] = choice[1] = -1;
                string message = ex.GetBaseException().Message;
                if (message != searchError) plugin.Log.LogWarning("Pickup search failed: "+message);
                searchError = message;
            }
            int one = MiniatureGrip.Start(mask,fresh,true);
            return one >= 0 && choice[one] >= 0;
        }

        // A grip that pulled the table or a panel although a piece was near.
        void MissedGrip(int h,bool inReach,bool free)
        {
            string why = !inReach ? "far" : beam[h].Tab ? "panel tab" : free ? "other grip" : !HudVisible ? "hud hidden" : "busy";
            plugin.Records.Write(new JsonLine().Str("kind","miniature").Str("action","miss").Int("hand",h)
                .Str("why",why).Num("metres",gap[h] < 10 ? gap[h] : -1).Str("local",Palm(h).ToString()));
        }

        void ReachCue(string context)
        {
            if (!showAimCue.Value) return;
            // Prefer a hand that is ready over one that is only close.
            int h = choice[owner] >= 0 ? owner : choice[1-owner] >= 0 ? 1-owner : gap[owner] <= gap[1-owner] ? owner : 1-owner;
            string text = MiniatureBody.Cue(choice[h] >= 0,gap[h] <= hintRange.Value,pickupHint.Value);
            if (text == null) return;
            pickupCue = AimCue.Text(text);
            pickupSpot = choice[h] >= 0 ? bodies[choice[h]].Head : Palm(h);
            cueContext = context;
        }

        // Tell a new player that characters can be lifted, while the laser rests on one.
        void PickupReminder(Beam b,string context)
        {
            if (!pickupHint.Value || !showAimCue.Value || !HudVisible || !PickupContext || pickupCue.Visible ||
                aimCue.Visible || b.Target != "table" || !boardAim.Pieces.Occupied(b.World,.01f)) return;
            aimCue = AimCue.Text("Reach in and grip to lift");
            cueContext = context;
        }

        void DrawGlow()
        {
            if (glow.Count == 0 || glowStrength.Value <= 0) return;
            try { glow.Draw(eyeView*Seat,new Color(.2f,1,.86f,glowStrength.Value)); }
            finally { GL.Clear(true,false,Color.clear); }
        }

        void StopPickup(string reason)
        {
            PickupLog(reason,startPivot);
            Held.Clear();
            piece = null;
            pickup = default;
            retake = default;
            delivering = false;
            pickupLock = true;
            dropTile = -1;
            moves.Forget();
            mouse.Reset();
        }

        bool PickupInput(AnalogButton[] select,AnalogButton[] confirm,AnalogButton[] squeeze,
            int mask,bool enabled,string context,float now)
        {
            bool buttons = select[0].Down || select[1].Down || confirm[0].Down || confirm[1].Down;
            if (pickupLock)
            {
                active = false;
                if (!buttons && mask == 0) pickupLock = false;
                return true;
            }
            bool free = PickupFree(select,confirm,enabled);
            bool starting = pickup.Unit == 0;
            int h = starting ? MiniatureGrip.Start(mask,(squeeze[0].Pressed?1:0)|(squeeze[1].Pressed?2:0),free) : pickup.Hand;
            if (h < 0 || (starting && choice[h] < 0)) return false;
            try
            {
                var hand = hands[h];
                bool tracked = Tracked(h);
                var centre = Palm(h);
                var world = rig.ToWorld(V(centre));
                var rotation = rig.ToWorldRotation(Q(hand.HandRotation));
                bool turn = boardAim.TryTurn(out var actorPivot,out bool friendly,out int actor);
                if (!turn && retake.Closing) { turn = friendly = true; actor = pickup.Actor; }
                if (starting)
                {
                    if (!tracked || !turn) return false;
                    dropX = dropY = dropTile = -1;
                    dropSpot = 0;
                    autoMove.Cancel("pickup");
                    if (tracePickup.Value) PickupLog("actor",actorPivot);
                    var found = pieces[choice[h]];
                    var body = bodies[choice[h]];
                    piece = found.Unit;
                    startPivot = found.Pivot;
                    startPalm = world;
                    grabbed = now;
                    homeCell = MoveGrid.Cell(found.Cell);
                    pieceHeight = body.Height*rig.UnitsPerMetre;
                    pickup = new MiniatureGrip { Hand=h,Unit=piece.GetInstanceID(),Actor=actor };
                    if (!Held.Capture(found.Model,startPivot,rotation,
                        rig.ToWorld(V(body.Hold(centre,holdReach.Value))))) { StopPickup("no geometry"); active=false; return true; }
                    owner=h;
                    edge.Reset();
                    PickupLog("grab",startPivot);
                    if (tracePickup.Value) plugin.Records.Write(new JsonLine().Str("kind","held-piece").Int("parts",Held.Count)
                        .Str("feet",body.Feet.ToString()).Str("palm",centre.ToString()).Str("at",body.Hold(centre,holdReach.Value).ToString())
                        .Num("height",body.Height).Str("seeThrough",Held.SeeThrough));
                    if (plugin.LiveContext == ActionConfirm.Move && dropEnabled.Value && friendly && pickup.Unit == actor)
                        retake.Begin(now,moveWait.Value);
                }
                active = false;
                Array.Clear(beam,0,2);
                if (!MiniatureGrip.Uninterrupted(h,mask,tracked,free && turn,actor,pickup.Actor) ||
                    !EnemyTiles.Live(piece) || (delivering && mask != 0))
                {
                    StopPickup("cancel");
                    return true;
                }
                if (!delivering)
                {
                    Held.Pose(world,rotation);
                    if (!pickup.Lifted && world.y-startPalm.y >= lift.Value*rig.UnitsPerMetre)
                    {
                        pickup.Lifted=true;
                        if (pickupHint.Value) pickupHint.Value=false;
                        PickupLog("lift",world);
                    }
                }
                bool mover = dropEnabled.Value && pickup.Unit == actor && friendly;
                if (mask != 0 && retake.Closing)
                {
                    bool send = retake.Step(plugin.LiveContext,mouse.CanTransfer,now);
                    if (send) PickupLog("clear preview",startPivot);
                    if (retake.Closing)
                    {
                        mouse.Tick(true,Screen.width/2,Screen.height/2,false,send,0,context,now);
                        return true;
                    }
                }
                if (mask != 0)
                {
                    // The feet choose the tile. Look down from the hand or the head
                    // too, in case the player pushed the feet slightly into the board.
                    Vector3 ground = default;
                    bool valid = mover && pickup.Lifted && ChooseTile(Held.At(0),Mathf.Max(world.y,Held.At(pieceHeight).y),out ground);
                    if (!valid) dropX = dropY = dropTile = -1;
                    var cost = valid && moves.Hovered == dropTile ? moves.Cost(false) : default;
                    if (mover) NoteTile(valid,cost);
                    if (showAimCue.Value && (valid || now-grabbed < holdHint.Value))
                    {
                        string text = PieceDrop.Cue(mover,valid,freeMoves.Value,cost);
                        if (text != null) pickupCue = AimCue.Text(text);
                        pickupSpot = C(rig.ToLocal(Held.At(pieceHeight)));
                        cueContext = context;
                    }
                    if (valid) beam[h] = new Beam { Visible=true,Valid=true,Start=C(rig.ToLocal(Held.At(0))),End=C(rig.ToLocal(ground)) };
                    mouse.Tick(valid,dropX,dropY,false,false,0,context,now);
                    return true;
                }

                // Letting go clicks the tile that was lit in the last held frame,
                // so a tremor on release can't pick another. Recheck its pixel
                // through the hover delay. The game owns validation.
                int x = -1, y = -1;
                bool same = mover && pickup.Lifted && dropTile >= 0 && moves.Refresh() && dropTile < moves.Cells.Count &&
                    moves.Cells[dropTile].Centre.Equals(dropCell.Centre) &&
                    TilePixel(dropCell,dropSpot,out _,out x,out y) && MiniatureGrip.SamePixel(x,y,dropX,dropY);
                if (!same)
                {
                    StopPickup(delivering?"changed":"return");
                    return true;
                }
                if (!delivering)
                {
                    PickupLog("preview",V(dropCell.Centre));
                    Held.Clear();
                    if (freeMoves.Value) autoMove.Begin(now,moveWait.Value);
                }
                mouse.Tick(true,x,y,!delivering,false,0,context,now,"table",assistedUnit:actor);
                delivering = true;
                if (mouse.Idle) StopPickup("released");
                return true;
            }
            catch (Exception ex)
            {
                plugin.Log.LogWarning("Pickup cancelled: "+ex.GetBaseException().Message);
                active = false;
                StopPickup("error");
                return true;
            }
        }

        // The reachable tile nearest to the feet, if letting go here should move.
        bool ChooseTile(Vector3 feet,float hand,out Vector3 ground)
        {
            ground = default;
            if (!moves.Refresh())
            {
                if (moves.Refusal != gridError)
                    plugin.Records.Write(new JsonLine().Str("kind","miniature").Str("action","no tiles").Str("why",moves.Refusal));
                gridError = moves.Refusal;
                return false;
            }
            gridError = null;
            float unit = rig.UnitsPerMetre;
            var under = C(feet);
            int tile = PieceDrop.Nearest(moves.Cells,under,dropTile,tileKeep.Value*unit);
            if (tile < 0) return false;
            var cell = moves.Cells[tile];
            var over = new Vector3(feet.x,Mathf.Max(feet.y,hand),feet.z);
            boardAim.TryProject(camera,new Ray(over,Vector3.down),out _,out _,out _,out bool board);
            float height = (feet.y-cell.Centre.Y)/unit;
            if (!PieceDrop.Lands(cell,homeCell,under,height,dropWithin.Value,board,edgeReach.Value*unit)) return false;
            // Keep the spot that worked. Moving it would restart the game's hover.
            for (int i=0; i<=PieceDrop.Spots; i++)
            {
                int spot = i == 0 && tile == dropTile ? dropSpot : i-1;
                if (spot < 0 || !TilePixel(cell,spot,out ground,out int x,out int y)) continue;
                dropTile = tile;
                dropCell = cell;
                dropSpot = spot;
                dropX = x;
                dropY = y;
                return true;
            }
            return false;
        }

        // One row per change of landing tile or price, for the test scripts.
        void NoteTile(bool valid,RouteCost cost)
        {
            if (plugin.RunDir == null) return;
            string note = valid ? dropTile+cost.Why : "none";
            if (note == tileNote) return;
            tileNote = note;
            var under = C(Held.At(0));
            plugin.Records.Write(new JsonLine().Str("kind","miniature").Str("action","tile").Str("why",valid ? cost.Why : "none")
                .Int("tiles",moves.Cells.Count).Int("cognition",cost.Cognition).Int("shots",cost.Shots)
                .Num("cellX",valid ? dropCell.Centre.X : 0).Num("cellZ",valid ? dropCell.Centre.Z : 0)
                .Num("gap",valid ? dropCell.Gap(under)/rig.UnitsPerMetre : -1)
                .Int("spot",dropSpot).Int("x",dropX).Int("y",dropY));
        }

        bool TilePixel(DropCell cell,int spot,out Vector3 ground,out int x,out int y)
        {
            var from = V(PieceDrop.Spot(cell,spot));
            from.y = cell.Max.Y+rig.UnitsPerMetre*.05f;
            return boardAim.TryProject(camera,new Ray(from,Vector3.down),out ground,out x,out y,out bool floor) && floor &&
                cell.Contains(C(ground)) && x >= edge.Margin && y >= edge.Margin &&
                x < Screen.width-edge.Margin && y < Screen.height-edge.Margin;
        }

        // Finish a drop: the same press of the game's tick as A/X, once the game
        // shows this tile's preview and prices it at nothing.
        bool AutoPress(string blocker,float now)
        {
            if (!autoMove.Active || pickup.Unit != 0) return false;
            bool chosen = false;
            var cost = default(RouteCost);
            if (settled && blocker == null && plugin.LiveContext == ActionConfirm.Move && moves.Refresh())
            {
                int selected = moves.Selected;
                chosen = selected >= 0 && moves.Cells[selected].Centre.Equals(dropCell.Centre);
                if (chosen) cost = moves.Cost(true);
            }
            var step = autoMove.Step(plugin.LiveContext,chosen,cost,blocker != null,!settled,now);
            if (step == AutoStep.Press) return true;
            if (step == AutoStep.Stop) LogAuto(autoMove.Reason,cost,blocker);
            return false;
        }

        void LogAuto(string reason,RouteCost cost,string blocker = null)
        {
            moves.Forget();
            plugin.Records.Write(new JsonLine().Str("kind","miniature").Str("action","auto").Str("why",reason).Str("blocker",blocker)
                .Int("cognition",cost.Cognition).Int("shots",cost.Shots));
        }
    }
}
