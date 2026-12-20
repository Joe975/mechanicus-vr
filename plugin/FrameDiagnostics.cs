using System;
using System.IO;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace MechanicusVr
{
    internal sealed class FrameDiagnostics
    {
        readonly Plugin plugin;
        readonly ConfigEntry<bool> enabled, managedBytes, managedGrowth;
        readonly ConfigEntry<int> window, growthStride, growthBatch;
        ManagedGrowth growth;
        bool growthFailed;
        readonly FrameTrace trace;
        BinaryWriter output;
        bool failed;
        long update, inputDone, flushed, inputGate, inputSync;
        bool Active => plugin.RunDir != null && enabled.Value && !failed;

        public FrameDiagnostics(Plugin plugin, FrameTrace trace, ConfigFile config)
        {
            this.plugin = plugin;
            this.trace = trace;
            enabled = config.Bind("Timing","Enabled",false,
                "Test runs only. Record frame phases and completed OpenXR submissions to frames.bin.");
            window = config.Bind("Timing","Window",0,"Tag captured frames for a controlled timing window.");
            managedBytes = config.Bind("Timing","ManagedBytes",false,
                "With timing enabled, sample managed heap usage before the eye render. Does not force a collection.");
            managedGrowth = config.Bind("Timing","ManagedGrowth",false,
                "With timing enabled in a pinned test run, sample signed managed heap changes by phase in probe.jsonl.");
            growthStride = config.Bind("Timing","ManagedGrowthStride",30,
                new ConfigDescription("Mean updates between samples, varied by up to half the stride.",
                    new AcceptableValueRange<int>(4, 600)));
            growthBatch = config.Bind("Timing","ManagedGrowthBatch",16,
                new ConfigDescription("Sampled frames per report. Changing Window or stopping flushes partial reports.",
                    new AcceptableValueRange<int>(8, 4096)));
        }

        // Main thread only, independent of the render callback and frames.bin.
        internal ManagedGrowth SelectGrowth(bool stop)
        {
            if (growthFailed) return null;
            try
            {
                if (growth?.Failure != null) throw growth.Failure;
                if (stop || !Active || !managedGrowth.Value || !plugin.HooksAllowed)
                {
                    growth?.Flush();
                    growth = null;
                    return null;
                }
                if (growth == null) growth = new ManagedGrowth(plugin.Records.Write);
                return growth.Next(Time.frameCount, window.Value, growthStride.Value, growthBatch.Value);
            }
            catch (Exception e)
            {
                growthFailed = true;
                growth = null;
                plugin.Log.LogWarning("Managed growth sampling disabled: " + e.Message);
                return null;
            }
        }

        public void Update()
        {
            update = Active ? Stopwatch.GetTimestamp() : 0;
            inputDone = inputGate = inputSync = 0;
        }
        // The callback still owns the previous FrameTrace. Save Update-only
        // counters locally until that trace has retired at end of frame.
        public long InputStart() => update != 0 && inputDone == 0 ? Stopwatch.GetTimestamp() : 0;
        public void GateWaited(long start)
        {
            if (start != 0) inputGate += Stopwatch.GetTimestamp() - start;
        }
        public void Synced(long start)
        {
            if (start != 0) inputSync = Stopwatch.GetTimestamp() - start;
        }
        public void InputDone() => inputDone = Active ? Stopwatch.GetTimestamp() : 0;
        public long BeforeGate() => Active ? Stopwatch.GetTimestamp() : 0;

        // Called only after the outstanding render callback has finished.
        public void Next(long beforeGate)
        {
            if (output == null && beforeGate == 0) return;
            try
            {
                if (output != null)
                {
                    trace.Finish(output);
                    if (beforeGate == 0)
                    {
                        output.Close();
                        output = null;
                        return;
                    }
                    if (beforeGate - flushed >= Stopwatch.Frequency)
                    {
                        output.Flush();
                        flushed = beforeGate;
                    }
                }
                else
                {
                    var path = Path.Combine(plugin.RunDir,"frames.bin");
                    var stream = new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.Read);
                    output = new BinaryWriter(stream);
                    FrameTrace.Header(output);
                }
                trace.Start(Time.frameCount,window.Value,update,inputDone,beforeGate);
                trace.Set(Phase.InputGateTicks,inputGate);
                trace.Set(Phase.InputSyncTicks,inputSync);
                trace.Set(Phase.VSync,QualitySettings.vSyncCount);
                trace.Set(Phase.Cap,Application.targetFrameRate);
                if (managedBytes.Value) trace.Set(Phase.ManagedBytes,GC.GetTotalMemory(false));
                trace.Set(Phase.Gc,GC.CollectionCount(0));
                trace.Set(Phase.Focus,Application.isFocused ? 1 : 0);
            }
            catch (Exception e)
            {
                // A full disk or an unsupported counter must not stop VR.
                failed = true;
                try { output?.Close(); } catch (IOException) {}
                output = null;
                plugin.Log.LogWarning("Frame tracing paused: " + e.Message);
            }
        }
    }
}
