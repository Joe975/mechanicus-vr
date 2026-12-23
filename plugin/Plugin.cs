using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using MechanicusVr.Core;
using UnityEngine;

namespace MechanicusVr
{
    [BepInPlugin(Guid, "Mechanicus VR", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "local.mechanicus-vr";
        public const string Version = "0.0.3";

        internal int Build;
        internal bool HooksAllowed => Build != GameBuild.Unknown;
        internal string PluginHash;
        internal string RunDir;   // set by scripts/run.ps1 through MECHVR_RUN_DIR; null otherwise
        internal Records Records;
        internal BepInEx.Logging.ManualLogSource Log => Logger;

        internal ConfigEntry<float> ProbeInterval;
        internal ConfigEntry<float> EndTurnHoldSeconds;
        internal ConfigEntry<bool> RunInBackground;
        internal ConfigEntry<string> MirrorCapture;

        DecalTexturePatch decalTextures;
        CursorMaterialPatch cursorMaterials;
        Probe probe;
        internal Canvas[] SceneCanvases => probe.SceneCanvases;
        GameObserver observer;
        ConfigEntry<bool> reuseContextText;
        internal string LiveContext => probe.Active.Live;
        internal int BattleId => probe.BattleId;
        internal string InputContext(bool table) => probe.Active.ForInput(table);
        FlatDriver driver;
        XrRuntime xr;
        internal XrRuntime Xr => xr;
        // Null except on selected Update -> end-of-frame intervals.
        internal ManagedGrowth Growth { get; private set; }
        DateTime configStamp;
        float nextConfigPoll;
        string lastError;

        void Awake()
        {
            ProbeInterval = Config.Bind("Probe", "IntervalSeconds", 1f,
                "How often the probe looks for camera, canvas and game-context changes (seconds).");
            reuseContextText = Config.Bind("Controls", "ReuseContextText", false,
                "Reuse identical game and input context strings. Still inspect every layer each update.");
            EndTurnHoldSeconds = Config.Bind("Controls", "EndTurnHoldSeconds", HoldToConfirm.DefaultSeconds,
                "Hold time on End Turn before it fires (CONTROLS.md).");
            RunInBackground = Config.Bind("Test", "RunInBackground", true,
                "Keep the game running without window focus. Only applies in test runs (MECHVR_RUN_DIR set).");
            MirrorCapture = Config.Bind("Test", "MirrorCapture", "",
                "openvr_mirror_capture.exe for the driver's mirror command (test runs only). Empty: off.");

            string assembly = Sha256(Path.Combine(Paths.ManagedPath, "Assembly-CSharp.dll"));
            string player = Sha256(Path.Combine(Paths.GameRootPath, "UnityPlayer.dll"));
            Build = GameBuild.Identify(assembly, player);
            PluginHash = Sha256(Info.Location);
            if (HooksAllowed)
                Logger.LogInfo("Game build " + Build + " is pinned: hooks allowed. Plugin SHA-256 " + PluginHash);
            else
                Logger.LogWarning("Unknown game build (Assembly-CSharp " + assembly + ", UnityPlayer " + player +
                                  "): hooks off, read-only probe only.");

            RunDir = Environment.GetEnvironmentVariable("MECHVR_RUN_DIR");
            if (!string.IsNullOrEmpty(RunDir) && !Directory.Exists(RunDir))
            {
                Logger.LogWarning("MECHVR_RUN_DIR does not exist: " + RunDir + ". Driver off.");
                RunDir = null;
            }
            if (string.IsNullOrEmpty(RunDir)) RunDir = null;
            Records = new Records(RunDir == null ? null : Path.Combine(RunDir, "probe.jsonl"), Logger);

            Records.Write(new JsonLine().Str("kind", "start").Str("plugin", Version).Str("pluginSha256", PluginHash)
                .Int("build", Build).Bool("hooksAllowed", HooksAllowed)
                .Str("assemblyCSharpSha256", assembly).Str("unityPlayerSha256", player));

            string expectedProfile = Environment.GetEnvironmentVariable("MECHVR_TEST_PROFILE");
            if (RunDir != null && !string.IsNullOrEmpty(expectedProfile))
            {
                bool matches = Application.companyName == "MechVRTestOnly" && Application.productName == "Mechanicus"
                    && string.Equals(Path.GetFullPath(Application.persistentDataPath), Path.GetFullPath(expectedProfile),
                                     StringComparison.OrdinalIgnoreCase);
                Records.Write(new JsonLine().Str("kind", "test-profile").Str("company", Application.companyName)
                    .Str("product", Application.productName).Bool("matches", matches));
                if (!matches)
                {
                    Logger.LogError("Unexpected test profile. Stopping before driver setup.");
                    enabled = false;
                    Application.Quit();
                    return;
                }
            }

            decalTextures = new DecalTexturePatch(this, Config);
            cursorMaterials = new CursorMaterialPatch(this, Config);
            probe = new Probe(this);
            xr = new XrRuntime(this, Config);
            StartCoroutine(EndOfFrames());
            if (RunDir != null)
            {
                if (RunInBackground.Value) Application.runInBackground = true;
                driver = new FlatDriver(this, probe, Path.Combine(RunDir, "commands.txt"));
                if (HooksAllowed) observer = new GameObserver(this, Config);
                Logger.LogInfo("Test run: records and driver in " + RunDir);
            }
        }

        void Update()
        {
            try
            {
                float now = Time.realtimeSinceStartup;
                if (now >= nextConfigPoll)
                {
                    nextConfigPoll = now + 1f;
                    var stamp = File.GetLastWriteTimeUtc(Config.ConfigFilePath);
                    if (LiveConfig.Poll(ref configStamp, stamp, Config.Reload))
                        Logger.LogInfo("Settings reloaded.");
                }
                decalTextures.Tick(now);
                Growth = xr.SelectGrowth();
                Growth?.Mark(GrowthPhase.Probe);
                probe.Tick(now);
                Growth?.Mark(GrowthPhase.Context);
                if (HooksAllowed) probe.UpdateActiveContexts(reuseContextText.Value);
                cursorMaterials.Tick();
                Growth?.Mark(GrowthPhase.Driver);
                if (driver != null) driver.Tick(now);
                Growth?.Mark(GrowthPhase.XrUpdate);
                xr.Tick(now);
                Growth?.Mark(GrowthPhase.Observer);
                if (observer != null) observer.Tick(now);
                Growth?.Mark(GrowthPhase.GameTail);
            }
            catch (Exception e)
            {
                Growth?.Cancel();
                Growth = null;
                // Log each distinct failure once; a broken probe must never stop the game.
                string text = e.GetType().Name + ": " + e.Message;
                if (text != lastError) { lastError = text; Logger.LogError(e.ToString()); }
            }
        }

        // The headset frame runs after Unity has rendered the game's own frame.
        System.Collections.IEnumerator EndOfFrames()
        {
            var end = new WaitForEndOfFrame();
            while (true)
            {
                yield return end;
                Growth?.Mark(GrowthPhase.XrFrame);
                try { xr.EndOfFrame(); }
                catch (Exception e) { Growth?.Cancel(); Logger.LogError(e.ToString()); }
                finally
                {
                    Growth?.Mark(GrowthPhase.None);
                    Growth = null;
                }
            }
        }

        void OnDestroy()
        {
            xr?.SelectGrowth(stop: true);
            cursorMaterials?.Dispose();
            decalTextures?.Dispose();
            if (xr != null) xr.Stop("plugin destroyed");
            if (Records != null) Records.Dispose();
        }

        internal static string Sha256(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                using (var sha = SHA256.Create())
                {
                    var sb = new StringBuilder(64);
                    foreach (byte b in sha.ComputeHash(stream)) sb.Append(b.ToString("X2"));
                    return sb.ToString();
                }
            }
            catch (Exception) { return null; }
        }
    }

    // JSON lines to the run folder (when there is one) with a short copy in the BepInEx log.
    internal class Records : IDisposable
    {
        readonly StreamWriter writer;
        readonly BepInEx.Logging.ManualLogSource log;

        public Records(string path, BepInEx.Logging.ManualLogSource log)
        {
            this.log = log;
            if (path == null) return;
            writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            writer.AutoFlush = true;
        }

        public void Write(JsonLine line)
        {
            line.Num("t", Time.realtimeSinceStartup).Int("frame", Time.frameCount)
                .Str("utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));
            string text = line.ToString();
            if (writer != null) writer.WriteLine(text);
            else log.LogInfo(text);
        }

        public void Dispose()
        {
            if (writer != null) writer.Dispose();
        }
    }
}
