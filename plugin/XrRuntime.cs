using System;
using System.IO;
using BepInEx.Configuration;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using UnityEngine;

namespace MechanicusVr
{
    // The OpenXR session inside the game, off by default ([OpenXR] Enabled). When on, it opens a
    // session on Unity's D3D11 device and records controller presses to probe.jsonl. With
    // [Stereo] Enabled (default) each frame renders two eye cameras cloned from the game camera
    // (StereoView) and submits them as a projection layer. Threads, as in the Dawn of War IV mod:
    // the game thread waits for the frame (xrWaitFrame, at end of frame), locates the views and
    // renders the eyes; the render thread (GL.IssuePluginEvent) begins the frame, copies each eye
    // into its swapchain image and ends the frame. Begin can run in a separate event before
    // location. Missing runtime, unknown build or non-D3D11 device leaves VR off.
    internal class XrRuntime : IFrameCommands
    {
        readonly Plugin plugin;
        readonly ConfigEntry<bool> enabled;
        readonly ConfigEntry<string> loaderPath;
        readonly ConfigEntry<float> retrySeconds, renderScale, press, release, backHold;

        XrSession xr;
        internal string InputProfile(int hand) => xr?.Input?.Profile(hand);
        internal int? Buzz(int hand, float seconds, float amplitude) => xr?.Input?.Buzz(hand,seconds,amplitude);
        IntPtr device, context;
        D3D11.Copier copier;
        public readonly StereoView Stereo;
        readonly ConfigEntry<string> flipMethod;
        readonly ConfigEntry<float> submitTimeoutMs, firstSubmitTimeoutMs, stallRestartSeconds, stallWindowSeconds;
        readonly ConfigEntry<int> stallRestarts;
        readonly StallRestarts restarts = new StallRestarts();
        readonly FirstSubmission startup = new FirstSubmission();
        readonly ConfigEntry<bool> runtimePacing;
        DisplayPacing monitorSync, gameCap;
        bool pacing;
        long lastDisplayTime;
        int submitted, empty;
        float nextStats;
        string emptyReason;
        readonly LayerGaps gaps = new LayerGaps();

        // Render-thread hand-off: one frame in flight (FrameGate), its data in these fields.
        static volatile XrRuntime current;
        delegate void RenderEventFn(int id);
        static readonly RenderEventFn renderEvent = OnRenderEvent;
        static IntPtr renderEventPtr;
        static readonly Func<long> ticks = System.Diagnostics.Stopwatch.GetTimestamp;
        static readonly Action yieldThread = () => System.Threading.Thread.Sleep(0);
        readonly FrameDispatch dispatch;
        FrameGate gate => dispatch.Gate;
        readonly ConfigEntry<bool> earlyBegin, inputOverlap, queueBegin, panelBeforeLocate;
        readonly ConfigEntry<bool> refreshBattleViews;
        readonly BattleViews battleViews = new BattleViews();
        readonly Action beforeSessionChange;
        readonly ConfigEntry<float> earlyWaitMs;
        readonly EarlyBeginTrial trial = new EarlyBeginTrial();
        string pendingStop;
        readonly FrameDiagnostics timings;
        internal readonly FrameTrace Trace = new FrameTrace();
        readonly XrView[] located = new XrView[2], layerViews = new XrView[2];
        long slotTime;
        bool slotRows;
        int slotGeneration;
        readonly EyeTextures textures = new EyeTextures(p => System.Runtime.InteropServices.Marshal.AddRef(p),
            p => D3D11.Release(p));
        float nextAttempt, lastTick;
        bool blocked;          // a non-transient failure: wait for the setting to be toggled
        bool wasEnabled;
        string lastReason;

        readonly AnalogButton[] select = { new AnalogButton(), new AnalogButton() };
        readonly AnalogButton[] squeeze = { new AnalogButton(), new AnalogButton() };
        readonly AnalogButton[] confirm = { new AnalogButton(), new AnalogButton() };
        readonly TapOrHold[] back = { new TapOrHold(), new TapOrHold() };
        readonly AnalogButton overview = new AnalogButton();
        readonly AnalogButton clearAim = new AnalogButton();
        readonly VirtualHands virtualHands;
        readonly HandSample[] hands = new HandSample[2];
        bool viewReady, trackedView;
        ControlGate controls = new ControlGate();
        string inputContext;
        static readonly string[] HandNames = { "left", "right" };

        public XrRuntime(Plugin plugin, ConfigFile config)
        {
            this.plugin = plugin;
            dispatch = new FrameDispatch(this, Trace);
            beforeSessionChange = DrainSessionChange;
            panelBeforeLocate = config.Bind("Panel", "BeforeLocate", false,
                "Trial: read the completed desktop before LocateViews on consecutive tracked panel frames.");
            inputOverlap = config.Bind("Stereo", "InputOverlap", false,
                "Allow Update input during the previous render submission. Always drain before session changes and WaitFrame.");
            timings = new FrameDiagnostics(plugin,Trace,config);
            earlyBegin = config.Bind("Stereo", "EarlyBegin", false,
                "Experimental render-thread Begin before view location. Toggle off then on to retry after a timeout.");
            refreshBattleViews = config.Bind("Stereo", "RefreshBattleViews", false,
                "Locate tracked table eyes again after HUD capture for the same display time. No refresh during queued Begin.");
            queueBegin = config.Bind("Stereo", "QueueBegin", false,
                "Experimental. After locating views queue Begin while Unity draws. Requires EarlyBegin off.");
            earlyWaitMs = config.Bind("Stereo", "EarlyBeginWaitMs", 16f,
                new ConfigDescription("Maximum game-thread wait for the early event in ms.",
                    new AcceptableValueRange<float>(1f, 30f)));
            runtimePacing = config.Bind("Stereo","RuntimePacing",false,
                "Let OpenXR pace active stereo instead of the desktop refresh and game frame cap. Restore on exit.");
            enabled = config.Bind("OpenXR", "Enabled", false,
                "Open an OpenXR session for headset rendering and controller input. Off by default.");
            loaderPath = config.Bind("OpenXR", "LoaderPath", "",
                "openxr_loader.dll to use. Empty: one next to the plugin, else the active runtime's (SteamVR ships one).");
            retrySeconds = config.Bind("OpenXR", "RetrySeconds", 10f,
                "Wait before retrying when no runtime or headset is available.");
            renderScale = config.Bind("OpenXR", "RenderScale", 1f,
                "Eye resolution as a fraction of the runtime's recommended size (0.2-2).");
            press = config.Bind("Controls", "PressThreshold", Thresholds.DefaultPress,
                "Trigger, grip and button value that counts as pressed (0-1).");
            release = config.Bind("Controls", "ReleaseThreshold", Thresholds.DefaultRelease,
                "Value below which a pressed control is released; must be below PressThreshold.");
            backHold = config.Bind("Controls", "BackHoldSeconds", 1f,
                "Hold B/Y this long to recentre; a shorter press backs out.");
            flipMethod = config.Bind("Stereo", "FlipMethod", "Rows",
                "Rows reverses the rows during swapchain copy. Blit flips a staging pair on the GPU. None is upside down for diagnostics.");
            submitTimeoutMs = config.Bind("Stereo", "SubmitTimeoutMs", 500f,
                "Longest wait for the render thread to finish the previous frame before the headset session restarts.");
            stallRestarts = config.Bind("OpenXR", "StallRestarts", 3,
                new ConfigDescription("Headset session restarts allowed after stalled frames within StallWindowSeconds. Zero leaves VR off.",
                    new AcceptableValueRange<int>(0, 16)));
            stallWindowSeconds = config.Bind("OpenXR", "StallWindowSeconds", 600f,
                "Forget a stall restart after this many seconds.");
            stallRestartSeconds = config.Bind("OpenXR", "StallRestartSeconds", 1f,
                "Wait before opening the headset session again after a stalled frame.");
            firstSubmitTimeoutMs = config.Bind("Stereo", "FirstSubmitTimeoutMs", FirstSubmission.DefaultMs,
                new ConfigDescription("During startup let Unity advance while the first submit is in flight. Zero selects the ordinary blocking gate.",
                    new AcceptableValueRange<float>(0f, 60000f)));
            Stereo = new StereoView(plugin, config);
            virtualHands = new VirtualHands(plugin, config);
        }

        internal ManagedGrowth SelectGrowth(bool stop = false) => timings.SelectGrowth(stop);

        public void Tick(float now)
        {
            lastTick = now;
            if (pendingStop != null)
            {
                if (gate.Idle) Close(pendingStop);
                return;
            }
            bool on = enabled.Value;
            if (on != wasEnabled)
            {
                wasEnabled = on;
                blocked = false;
                nextAttempt = 0f;
                lastReason = null;
                if (!on) Stop("setting off");
            }
            if (!on) return;
            if (xr == null)
            {
                if (blocked || now < nextAttempt) return;
                TryStart(now);
                return;
            }
            timings.Update();
            try { Frame(now); timings.InputDone(); }
            catch (SubmitStallException e) { Stalled(e, now); }
            catch (Exception e)
            {
                plugin.Growth?.Cancel();
                try { Off("OpenXR failed while running: " + e.Message, true); }
                finally { Stop("error"); }
            }
        }

        // The stalled submit still owns the session. Stop defers closing it until
        // that submit returns, then Tick opens a new one.
        void Stalled(SubmitStallException e, float now)
        {
            plugin.Growth?.Cancel();
            bool again = restarts.Allow(now, stallRestarts.Value, stallWindowSeconds.Value);
            try { Off(e.Message + (again ? "; restarting" : ""), !again); }
            finally { Stop("stall"); }
            nextAttempt = now + Mathf.Max(0, stallRestartSeconds.Value);
        }

        void TryStart(float now)
        {
            if (!plugin.HooksAllowed) { Off("unknown game build", true); return; }
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
            {
                Off("the game runs on " + SystemInfo.graphicsDeviceType + "; the mod needs Direct3D 11", true);
                return;
            }
            string manifest;
            System.Collections.Generic.List<string> tried;
            string loader = XrRuntimeInfo.FindLoader(loaderPath.Value, Path.GetDirectoryName(plugin.Info.Location), out manifest, out tried);
            if (loader == null)
            {
                Off("no OpenXR loader (active runtime " + (manifest ?? "none") + "; tried " + string.Join("; ", tried.ToArray()) + ")", false);
                nextAttempt = now + retrySeconds.Value;
                return;
            }
            try
            {
                xr = new XrSession(loader, s => plugin.Log.LogInfo(s));
                var probe = new RenderTexture(4, 4, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                probe.Create();
                device = D3D11.DeviceFromResource(probe.GetNativeTexturePtr());
                probe.Release();
                UnityEngine.Object.Destroy(probe);
                bool mt = D3D11.EnableMultithreadProtection(device);
                context = D3D11.ImmediateContext(device);
                copier = new D3D11.Copier(context);
                xr.Start(device, renderScale.Value);
                dispatch.Reset();
                startup.Reset();
                controls = new ControlGate();
                foreach (var result in xr.Input.SuggestResults)
                    plugin.Records.Write(new JsonLine().Str("kind","xr-bindings")
                        .Str("profile",result.Key).Str("result",XrResults.Name(result.Value)));
                lastReason = null;
                plugin.Records.Write(new JsonLine().Str("kind", "xr").Str("event", "session-created")
                    .Str("loader", loader).Str("runtime", xr.RuntimeName).Str("runtimeVersion", xr.RuntimeVersion)
                    .Str("system", xr.SystemName).Int("width", xr.Width).Int("height", xr.Height).Bool("multithreadProtected", mt));
            }
            catch (XrException e)
            {
                bool transient = XrResults.Transient(e.Result);
                Off(e.Message + (transient ? " (no headset or runtime; retrying)" : ""), !transient);
                Stop("start failed");
                nextAttempt = now + retrySeconds.Value;
            }
            catch (Exception e)
            {
                Off("OpenXR start failed: " + e.Message, true);
                Stop("start failed");
            }
        }

        void Pace(bool active)
        {
            if (!active && !pacing) return;
            int sync = QualitySettings.vSyncCount;
            int cap = Application.targetFrameRate;
            int nextSync = monitorSync.Next(active, sync, 0);
            int nextCap = gameCap.Next(active, cap, -1);
            if (nextSync != sync) QualitySettings.vSyncCount = nextSync;
            if (nextCap != cap) Application.targetFrameRate = nextCap;
            if (nextSync != sync || nextCap != cap || pacing != active)
                plugin.Records.Write(new JsonLine().Str("kind","pacing").Bool("active",active)
                    .Int("oldSync",sync).Int("oldCap",cap).Int("sync",QualitySettings.vSyncCount)
                    .Int("cap",Application.targetFrameRate));
            pacing = active;
        }

        void Frame(float now)
        {
            if (startup.Pending)
            {
                long stamp = ticks();
                long frequency = System.Diagnostics.Stopwatch.Frequency;
                if (!startup.Ready(gate.Idle, stamp, frequency, firstSubmitTimeoutMs.Value)) return;
                if (startup.Deferred > 0)
                    plugin.Records.Write(new JsonLine().Str("kind","xr").Str("event","first-submit-retired")
                        .Int("deferredUpdates",startup.Deferred).Num("observedMs",startup.Elapsed(stamp,frequency)));
            }
            // OpenXR xr.xml: BeginFrame/EndFrame exclude each other. PollEvent,
            // action queries and LocateSpace have no such exclusion with them.
            // Update owns the input state. Only the render callback uses the
            // submitted views, swapchain images and retained eye textures.
            if (dispatch.NeedsInputWait(inputOverlap.Value)) WaitForRenderThread();
            if (!xr.PollEvents(beforeSessionChange))
            {
                // The runtime ended it (SteamVR quit, headset lost). Don't retry on a timer:
                // xrCreateInstance would relaunch SteamVR. Toggle the setting to try again.
                Off("the OpenXR session ended (" + xr.Life.State + "); toggle [OpenXR] Enabled to restart", true);
                Stop("session ended");
                return;
            }
            // Frames are submitted from EndOfFrame; input uses that frame's display time.
            Pace(runtimePacing.Value && xr.Life.SubmitFrames && Stereo.Enabled && viewReady);
            if (!xr.Life.SubmitFrames || lastDisplayTime == 0) { Neutralise(); return; }
            plugin.Growth?.Mark(GrowthPhase.Input);
            long displayTime = lastDisplayTime;
            bool test = virtualHands.Enabled;
            long syncStart = timings.InputStart();
            bool synced = xr.Input.Sync();
            timings.Synced(syncStart);
            bool desktop = Application.isFocused && Win32.ForegroundGame(Win32.GetForegroundWindow());
            var block = ControlGate.Check(viewReady && Stereo.Enabled, desktop, xr.Life.InputActive,
                trackedView, synced, test, Stereo.Scripted);
            bool live = block == ControlBlock.None;
            if (live && !test)
                for (int h = 0; h < 2; h++) hands[h] = xr.Input.Read(h, xr.Space, displayTime);
            else
                Array.Clear(hands, 0, hands.Length);

            // A callback may have failed while polling or reading actions.
            if (dispatch.Error != null) WaitForRenderThread();
            bool reset = controls.Observe(block, test, xr.Input, hands, xr.InputInterrupted(test));
            if (controls.Changed) ReportControls(block, test, reset);
            if (!live || reset) Neutralise();
            if (!live) return;
            if (test)
            {
                plugin.Growth?.Mark(GrowthPhase.VirtualHands);
                virtualHands.Tick(now, hands, Stereo.SurfaceView.PanelTarget, Stereo.SurfaceView.WorldTarget);
                for (int h = 0; h < 2; h++) hands[h].Actions = HandActions.All;
            }
            plugin.Growth?.Mark(GrowthPhase.Delivery);
            var context = plugin.InputContext(Stereo.SurfaceView.Table);
            bool changed = inputContext != context;
            inputContext = context;
            var t = new Thresholds(press.Value, release.Value);
            for (int h = 0; h < 2; h++)
            {
                var s = hands[h];
                Edge(h, "select", select[h], !changed && s.Can(HandActions.Select), s.Select, t);
                Edge(h, "squeeze", squeeze[h], !changed && s.GripValid, s.Squeeze, t);
                Edge(h, "confirm", confirm[h], !changed && s.Can(HandActions.Confirm), s.Confirm, t);
                back[h].Update(!changed && s.Can(HandActions.Back), s.Back >= t.Sanitised.Press, now, backHold.Value);
                if (back[h].Tapped) Report(h, "back-tap", s.Back);
                if (back[h].Held) Report(h, "back-hold", s.Back);
            }
            overview.Update(!changed && hands[1].Can(HandActions.StickClick), hands[1].StickClick, t);
            clearAim.Update(!changed && hands[0].Can(HandActions.StickClick), hands[0].StickClick, t);
            Stereo.SurfaceView.UpdateAim(!changed && !overview.Pressed, clearAim.Pressed,
                select[0].Down || select[1].Down || confirm[0].Down || confirm[1].Down ||
                UnityEngine.Input.GetMouseButton(0) || UnityEngine.Input.GetMouseButtonUp(0));
            Stereo.SurfaceView.Input(hands, select, confirm, squeeze,
                back[0].Tapped || back[1].Tapped, back[0].Held || back[1].Held,
                overview.Pressed, !changed, context, now, clearAim.Pressed, overview.Down);
        }

        // Game thread, after the frame's rendering (WaitForEndOfFrame): wait for the headset's
        // frame, render the eyes, hand the submit to the render thread.
        public void EndOfFrame()
        {
            // If Update yielded, wait for another Update even if the callback
            // has since finished. Do not change the trace or issue WaitFrame.
            if (xr == null || pendingStop != null || startup.Pending || !xr.Life.SubmitFrames) return;
            try
            {
                long beforeGate = timings.BeforeGate();
                WaitForRenderThread();
                timings.Next(beforeGate);
                if (renderEventPtr == IntPtr.Zero)
                    renderEventPtr = System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(renderEvent);
                current = this;
                bool requested = earlyBegin.Value;
                var fs = xr.WaitFrame();
                Trace.Mark(Phase.Wait);
                slotTime = lastDisplayTime = fs.PredictedDisplayTime;
                bool early = trial.Select(requested, Stereo.Enabled && fs.ShouldRender != 0);
                bool queue = !requested && queueBegin.Value && Stereo.Enabled && fs.ShouldRender != 0;
                int beginEvent = dispatch.Open(early);
                bool layer = false, validViews = false;
                try
                {
                    viewReady = trackedView = slotRows = false;
                    Trace.Set(Phase.PredictedDisplay, slotTime);
                    Trace.Set(Phase.PredictedPeriod, fs.PredictedDisplayPeriod);
                    Trace.Set(Phase.Width, xr.Width);
                    Trace.Set(Phase.Height, xr.Height);
                    Trace.Set(Phase.Early, trial.Refused ? 3 : early ? 1 : queue ? 4 : 0);
                    bool delivered = !early || IssueBegin(beginEvent);
                    if (delivered && dispatch.Prepare())
                        layer = Prepare(fs.ShouldRender, queue, out validViews);
                    else if (delivered && dispatch.Error != null)
                        throw new InvalidOperationException(dispatch.Error);
                    else
                    {
                        // Begin may still be queued or executing. Drain this
                        // same ticket empty. Never race it with a second Begin.
                        trial.Timeout();
                        Trace.Set(Phase.Early, 2);
                        emptyReason = "early Begin timeout";
                        plugin.Log.LogWarning("Early Begin timed out. Using late Begin until toggled.");
                        plugin.Records.Write(new JsonLine().Str("kind","xr").Str("event","early-begin-timeout")
                            .Num("limitMs",earlyWaitMs.Value));
                    }
                }
                finally
                {
                    Stereo.SurfaceView.FinishPanel(layer && pendingStop == null,
                        layer && PanelBeforeLocate.Tracked(xr.ViewsTracked,Stereo.Scripted,virtualHands.Enabled));
                    slotGeneration = textures.Generation;
                    layer = layer && pendingStop == null;
                    int submitEvent = dispatch.Seal(layer);
                    if (startup.Armed)
                        startup.Issued(ticks(), firstSubmitTimeoutMs.Value);
                    Trace.Mark(Phase.Issued);
                    try { GL.IssuePluginEvent(renderEventPtr, submitEvent); }
                    catch
                    {
                        // If queuing threw after delivery the duplicate ID is inert.
                        if (!gate.Idle) GL.IssuePluginEvent(renderEventPtr, submitEvent);
                        throw;
                    }
                }
                if (layer) submitted++; else empty++;
                var gap = gaps.Observe(Time.frameCount,layer,pendingStop ?? emptyReason);
                if (gap != null)
                    plugin.Records.Write(gap.Str("state",xr.Life.State.ToString())
                        .Int("shouldRender",(int)fs.ShouldRender).Bool("validViews",validViews)
                        .Bool("tracked",xr.ViewsTracked).Str("source",Stereo.SourceName)
                        .Str("context",plugin.LiveContext)
                        .Str("scene",UnityEngine.SceneManagement.SceneManager.GetActiveScene().name));
                float now = Time.realtimeSinceStartup;
                if (now >= nextStats)
                {
                    nextStats = now + 5f;
                    plugin.Records.Write(new JsonLine().Str("kind", "xr").Str("event", "frames").Int("submitted", submitted)
                        .Int("empty", empty).Str("emptyReason", emptyReason).Int("rendered", Stereo.Rendered)
                        .Bool("inputOverlap", inputOverlap.Value)
                        .Bool("queueBegin", queue)
                        .Bool("earlyBegin",early && !trial.Refused).Bool("earlyRefused",trial.Refused)
                        .Str("state", xr.Life.State.ToString()).Bool("tracked", xr.ViewsTracked).Bool("validViews", validViews).Int("shouldRender", (int)fs.ShouldRender)
                        .Str("source", Stereo.SourceName).Num("unitsPerMetre", Stereo.LastUnitsPerMetre)
                        .Str("head", Stereo.Scripted ? "scripted" : "tracked"));
                }
            }
            catch (SubmitStallException e) { Stalled(e, lastTick); }
            catch (Exception e)
            {
                plugin.Growth?.Cancel();
                try { Off("OpenXR frame failed: " + e.Message, true); }
                finally { Stop("error"); }
            }
        }

        bool IssueBegin(int id)
        {
            // Unity 2017 GL.Flush targets the driver queue. It does not
            // guarantee delivery of a managed plugin event. Only trust the
            // callback, and yield for a finite interval if Unity defers it.
            double budget = EarlyBeginTrial.Budget(earlyWaitMs.Value);
            long start = ticks();
            Trace.Mark(Phase.BeginIssued);
            GL.IssuePluginEvent(renderEventPtr, id);
            return dispatch.AwaitBegin(start, budget * System.Diagnostics.Stopwatch.Frequency / 1000.0,
                ticks, yieldThread);
        }

        bool Prepare(uint shouldRender, bool queue, out bool validViews)
        {
            // WaitFrame and any blocking Begin are complete. Queued Begin
            // still runs after Locate. Do not move any view-dependent work.
            if (panelBeforeLocate.Value)
            {
                Trace.Set(Phase.PanelBefore, 1);
                Stereo.SurfaceView.CaptureBeforeLocate(Stereo.Enabled, shouldRender != 0, Stereo.PanelExpected);
            }
            Trace.Mark(Phase.LocateCall);
            validViews = xr.LocateViews(slotTime, located);
            Trace.Mark(Phase.Locate);
            trackedView = xr.ViewsTracked && !Stereo.Scripted;
            bool refresh = refreshBattleViews.Value;
            Trace.Set(Phase.RefreshBattle, refresh ? 1 : 0);
            if (queue)
            {
                int id = dispatch.QueueBegin();
                Trace.Mark(Phase.BeginIssued);
                GL.IssuePluginEvent(renderEventPtr, id);
            }
            bool layer = false;
            if (!Stereo.Enabled) emptyReason = "stereo off";
            else if (shouldRender == 0 && !Stereo.RenderWhenIdle.Value) emptyReason = "shouldRender=0";
            else if (!validViews && !Stereo.Scripted) emptyReason = "no valid view";
            else
            {
                string reason;
                plugin.Growth?.Mark(GrowthPhase.StereoSetup);
                bool eligible = BattleViews.Eligible(refresh, shouldRender != 0, queue, validViews, xr.ViewsTracked);
                bool rendered = Stereo.Render(located, layerViews, xr.Width, xr.Height, Time.unscaledDeltaTime,
                    submitted, eligible, out reason);
                plugin.Growth?.Mark(GrowthPhase.XrFrame);
                layer = rendered && shouldRender != 0;
                viewReady = layer || (rendered && virtualHands.Enabled && Stereo.Scripted);
                emptyReason = rendered ? (layer ? null : "shouldRender=0 (rendered for snapshots)") : reason;
            }
            if (layer)
            {
                int old = textures.Generation;
                slotRows = Stereo.PrepareSubmission(flipMethod.Value, xr.Width, xr.Height, gate, textures);
                if (old != textures.Generation)
                    plugin.Records.Write(new JsonLine().Str("kind","stereo").Str("event","native-pair")
                        .Int("generation",textures.Generation).Str("source",Stereo.SourceName));
            }
            Trace.Mark(Phase.Native);
            Trace.Set(Phase.Mode,!layer ? 0 : Stereo.SurfaceView.Table ? 2 : 1);
            Trace.Set(Phase.Rows,slotRows ? 1 : 0);
            Trace.Set(Phase.Generation,textures.Generation);
            return layer;
        }

        // Synchronous inside Prepare. Early Begin has returned or late
        // Begin cannot run until Seal. QueueBegin was excluded above.
        internal bool RefreshBattleViews(XrView[] views) =>
            battleViews.Refresh(xr, slotTime, views, Trace, ref trackedView) == BattleRefreshResult.Accepted;

        void DrainSessionChange()
        {
            WaitForRenderThread();
            gaps.Reset();
            Stereo.SurfaceView.FinishPanel(false, false);
            // PollEvents can end and restart the same session without Dispose.
            // XrLifecycle calls us before changing Running.
            if (xr.Life.Running) Stereo.CancelSnapshots();
        }

        void WaitForRenderThread()
        {
            if (!gate.Idle)
            {
                long waitStart = timings.InputStart();
                float limit = submitTimeoutMs.Value;
                limit = float.IsNaN(limit) ? 500f : Math.Max(10f, Math.Min(limit, 60000f));
                double perMs = System.Diagnostics.Stopwatch.Frequency / 1000.0;
                var wait = StallWait.Start(ticks() / perMs);
                while (!gate.Idle)
                {
                    if (wait.Over(ticks() / perMs, limit))
                        throw new SubmitStallException("render thread still submitting after " + limit + " ms");
                    yieldThread();
                }
                timings.GateWaited(waitStart);
            }
            if (dispatch.Error != null)
                throw new InvalidOperationException("render thread: " + dispatch.Error);
        }

        static void OnRenderEvent(int id) => current?.dispatch.Callback(id);

        void IFrameCommands.Begin() => xr.BeginFrame();

        void IFrameCommands.Copy()
        {
            if (slotGeneration != textures.Generation || textures.Left == IntPtr.Zero || textures.Right == IntPtr.Zero)
                throw new InvalidOperationException("eye texture pair changed before submission");
            for (int eye = 0; eye < 2; eye++)
            {
                int index = xr.AcquireImage(eye);
                try
                {
                    Trace.Mark(eye == 0 ? Phase.AcquiredL : Phase.AcquiredR);
                    var texture = eye == 0 ? textures.Left : textures.Right;
                    if (slotRows) copier.CopyFlippedRows(xr.Images[eye][index], texture, xr.Width, xr.Height);
                    else copier.Copy(xr.Images[eye][index], texture);
                    Trace.Mark(eye == 0 ? Phase.CopiedL : Phase.CopiedR);
                }
                finally { xr.ReleaseImage(eye); }
                Trace.Mark(eye == 0 ? Phase.ReleasedL : Phase.ReleasedR);
            }
        }

        void IFrameCommands.End(bool layer) => xr.EndFrame(slotTime, layer ? layerViews : null);

        void Edge(int hand, string name, AnalogButton b, bool valid, float value, Thresholds t)
        {
            b.Update(valid, value, t);
            if (b.Pressed) Report(hand, name + "-down", value);
            if (b.Released) Report(hand, name + "-up", value);
        }

        void Report(int hand, string ev, float value) =>
            plugin.Records.Write(new JsonLine().Str("kind", "xr-input").Str("hand", HandNames[hand])
                .Str("event", ev).Num("value", value));

        // Only format strings and serialize on transitions, never per pose sample.
        void ReportControls(ControlBlock block, bool test, bool reset)
        {
            var input = xr.Input;
            var line = new JsonLine().Str("kind","xr-controls").Str("blocked",block.ToString())
                .Bool("virtual",test).Bool("reset",reset).Bool("ready",input.Ready)
                .Str("sync",input.SyncResult.HasValue ? XrResults.Name(input.SyncResult.Value) : "unavailable");
            for (int h = 0; h < 2; h++)
            {
                var s = hands[h];
                var row = new JsonLine().Str("profile",input.Profile(h)).Bool("accepted",input.Accepted(h));
                if (!test && block == ControlBlock.None)
                    row.Str("actions",s.Actions.ToString()).Bool("aim",s.AimValid).Bool("grip",s.GripValid)
                        .Num("select",s.Select).Num("squeeze",s.Squeeze).Num("confirm",s.Confirm).Num("back",s.Back);
                if (!test && s.AimValid && s.GripValid)
                {
                    // The two poses are rigid on one controller. Compare with HandFit.
                    var held = new PanelPose(s.GripPosition,s.GripRotation).RelativeTo(new PanelPose(s.AimPosition,s.AimRotation));
                    row.Str("gripFromAim",held.Position.ToString()).Str("gripAhead",(held.Rotation*Vec3.Forward).ToString())
                        .Bool("triggerTouched",s.TriggerTouched);
                }
                line.Obj(HandNames[h], row);
            }
            plugin.Records.Write(line);
        }

        // Focus or tracking lost: release everything so nothing stays held.
        void Neutralise()
        {
            inputContext = null;
            virtualHands.Reset(Stereo.SurfaceView.CapturingOverlay);
            Stereo.SurfaceView.ResetInput();
            overview.Update(false, 0, new Thresholds());
            clearAim.Update(false, 0, new Thresholds());
            var t = new Thresholds(press.Value, release.Value);
            float now = Time.realtimeSinceStartup;
            for (int h = 0; h < 2; h++)
            {
                Edge(h, "select", select[h], false, 0f, t);
                Edge(h, "squeeze", squeeze[h], false, 0f, t);
                Edge(h, "confirm", confirm[h], false, 0f, t);
                back[h].Update(false, false, now, backHold.Value);
            }
        }

        void Off(string reason, bool block)
        {
            if (block) blocked = true;
            if (reason == lastReason) return;
            lastReason = reason;
            plugin.Log.LogWarning("VR off: " + reason);
            plugin.Records.Write(new JsonLine().Str("kind", "xr").Str("event", "off").Str("reason", reason));
        }

        public void Stop(string why)
        {
            Stereo.CancelSnapshots();
            Pace(false);
            viewReady = false;
            if (xr == null) return;
            pendingStop = why;
            Neutralise();
            if (!gate.Idle && !plugin.isActiveAndEnabled)
            {
                // OnDestroy may be our last game-thread call. Give a running
                // submit a bounded chance to finish before retaining it.
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (!gate.Idle && watch.ElapsedMilliseconds < 1000) System.Threading.Thread.Sleep(1);
            }
            if (!gate.Idle)
            {
                // Unity may deliver deferred events only when we return.
                // Retain the session, pair and context until Tick can drain.
                plugin.Log.LogWarning("Deferring OpenXR shutdown until the render callback retires.");
                return;
            }
            Close(why);
        }

        void Close(string why)
        {
            gaps.Reset();
            if (current == this) current = null;
            pendingStop = null;
            timings.Next(0);
            textures.Set(gate, IntPtr.Zero, IntPtr.Zero);
            Stereo.Dispose();
            try { xr.Dispose(); }
            catch (Exception e) { plugin.Log.LogError("OpenXR shutdown: " + e.Message); }
            xr = null;
            if (context != IntPtr.Zero) { D3D11.Release(context); context = IntPtr.Zero; }
            if (device != IntPtr.Zero) { D3D11.Release(device); device = IntPtr.Zero; }
            copier = null;
            lastDisplayTime = 0;
            plugin.Log.LogInfo("OpenXR session closed (" + why + ").");
        }
    }
}
