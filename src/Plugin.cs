using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.InputSystem;

[assembly: AssemblyVersion("0.9.6.0")]
[assembly: AssemblyInformationalVersion("0.9.6-beta.4")]
namespace ER2Artillery
{
    [BepInPlugin(Id, "Artillery Crew", "0.9.6")]
    [BepInProcess("Easy Red 2.exe")]
    public sealed class Plugin : BasePlugin
    {
        internal const string Id = "er2.artillery.crew";
        internal static bool InBattle, Paused;
        internal static bool FollowEnabled
        {
            get => follow.Value;
            set { follow.Value = value; if (!value) Camera.Reset(); }
        }
        internal static readonly RoundCamera Camera = new();
        internal static readonly TargetMarker Marker = new();
        internal static readonly Deployment Deployment = new();
        private static ManualLogSource logger;
        private static ConfigEntry<bool> follow, spatialAudio, keyboardAim, crew, recoil, mapMarker, terrainRange;
        private static ConfigEntry<bool> impactMarkers, cursorCorrection, directionalCorrection, postImpactZoom;
        // Give each slider its own pending value. Dragging one must not
        // postpone or overwrite a pending change to the other one.
        private sealed class DispersionSetting
        {
            private readonly ConfigEntry<int> entry;
            private readonly string label;
            private int pending = -1;
            private float saveAt;

            internal DispersionSetting(ConfigEntry<int> entry, string label)
            {
                this.entry = entry;
                this.label = label;
                entry.Value = Math.Clamp(entry.Value, 0, 200);
            }

            internal int Percent
            {
                get => pending >= 0 ? pending : Math.Clamp(entry.Value, 0, 200);
                set
                {
                    int percent = Math.Clamp(value, 0, 200);
                    if (Percent == percent) return;
                    pending = percent;
                    saveAt = Time.realtimeSinceStartup + .25f;
                }
            }

            internal void Save(bool force)
            {
                if (pending < 0 || (!force && Time.realtimeSinceStartup < saveAt)) return;
                entry.Value = pending;
                pending = -1;
                Info($"{label} dispersion = {entry.Value}%");
            }
        }
        private static DispersionSetting single, salvo;
        internal static bool DispersionAvailable { get; private set; }
        internal static int DispersionPercent
        {
            get => single?.Percent ?? 100;
            set => single.Percent = value;
        }
        internal static int SalvoDispersionPercent
        {
            get => salvo?.Percent ?? 100;
            set => salvo.Percent = value;
        }
        internal static void SaveDispersion(bool force = true)
        {
            single?.Save(force);
            salvo?.Save(force);
        }
        internal static bool CrewEnabled
        {
            get => crew.Value;
            set
            {
                crew.Value = value;
                if (!value) Deployment.Reset(InBattle);
            }
        }
        internal static bool RecoilAffectsAim
        {
            get => recoil.Value;
            set => recoil.Value = value;
        }
        internal static bool TerrainRange
        {
            get => terrainRange?.Value == true;
            set => terrainRange.Value = value;
        }
        // Keep these preferences independent when the map or shell camera is off.
        internal static bool ImpactMarkers
        {
            get => impactMarkers?.Value ?? true;
            set => impactMarkers.Value = value;
        }
        internal static bool CursorCorrection
        {
            get => cursorCorrection?.Value ?? true;
            set => cursorCorrection.Value = value;
        }
        internal static bool DirectionalCorrection
        {
            get => directionalCorrection?.Value ?? false;
            set => directionalCorrection.Value = value;
        }
        internal static bool SpatialAudio
        {
            get => spatialAudio?.Value ?? true;
            set => spatialAudio.Value = value;
        }
        internal static bool PostImpactZoom
        {
            get => postImpactZoom?.Value ?? true;
            set => postImpactZoom.Value = value;
        }
        internal static bool MapMarkerEnabled
        {
            get => mapMarker.Value;
            set
            {
                mapMarker.Value = value;
                if (!value) { MapControls.DisableMap(); Marker.Reset(); }
            }
        }
        internal static double FlightPixelBudget { get; private set; } = 2073600d;
        internal static int RenderHeight(int requested, int memoryMb)
        {
            if (requested is 720 or 1080 or 1440) return requested;
            if (memoryMb > 0 && memoryMb <= 2048) return 720;
            return memoryMb > 4096 ? 1440 : 1080;
        }
        internal static bool KeyboardAim
        {
            get => keyboardAim.Value;
            set => keyboardAim.Value = value;
        }
        private static int battleId;
        private static string side;
        private static readonly System.Collections.Generic.HashSet<string> failures = new();
        internal static void Info(string s) => logger.LogInfo(s);
        internal static void Warn(string s) => logger.LogWarning(s);
        internal static void Notify(string text)
        {
            try { if (PlayerGUI.instance) PlayerGUI.ShowShortText(text, false); }
            catch (Exception e) { Report("HUD notification", e); }
        }
        internal static void Report(string module, Exception error)
        {
            if (failures.Add(module + error.GetType().Name))
                Warn(module + " failed. " + error);
        }
        public override void Load()
        {
            logger = Log;
            follow = Config.Bind("Camera", "FollowRounds", false,
                "Follow your own artillery and mortar rounds, including the lead projectile of a rocket or naval salvo. Toggle with the Shell camera binding in solo battles.");
            // Preserve the existing preference when upgrading from spatial audio alone.
            spatialAudio = Config.Bind("Camera", "SpatialAudio", true,
                "Shell camera audio. Hear the battlefield and impacts from the camera, plus air rush and a descent whistle. Turn off to keep the gunner's audio.");
            postImpactZoom = Config.Bind("Camera", "PostImpactZoom", true,
                "Pull back after impact, then descend for a single shot or follow the spread of a salvo. Turn off to keep the close view.");
            int request = Config.Bind("Camera", "RenderLimit", 0,
                "Maximum flight view pixel count in 16:9 equivalents. 0 = automatic, 720, 1080 or 1440. Restart after editing. The main view is unchanged.").Value;
            int memory = 0;
            try { memory = SystemInfo.graphicsMemorySize; }
            catch (Exception e) { Report("Graphics memory query", e); }
            int height = RenderHeight(request, memory);
            FlightPixelBudget = height * (height * 16 / 9);
            Info($"Flight render limit: {height}p equivalent. Unity {Application.unityVersion}, player {Application.version}. Reference game build: ER2 2.1.2.");
            keyboardAim = Config.Bind("Controls", "KeyboardAim", false,
                "Use the artillery controls configured in Settings > Controls for mounted guns and mortars.");
            crew = Config.Bind("Gameplay", "CrewDeployment", true,
                "Offer friendly artillery crews, replace lost crews on intact guns and add Redeploy to the pause menu.");
            recoil = Config.Bind("Gameplay", "RecoilAffectsAim", false,
                "Let the game change the gun's bearing and elevation when firing. Visual recoil is independent.");
            mapMarker = Config.Bind("Gameplay", "ArtilleryMap", true,
                "Enable the private target, map zoom and drag, gun input lock and aim-on-map controls.");
            terrainRange = Config.Bind("Gameplay", "TerrainAdjustedRange", false,
                "Estimate the shell's first terrain contact. Gun and target distances use horizontal metres from the muzzle. Off keeps the game's range estimate and the original marker distance.");
            impactMarkers = Config.Bind("Gameplay", "ImpactMarkers", true,
                "Show small translucent red dots on the artillery map for your last round or salvo.");
            cursorCorrection = Config.Bind("Gameplay", "CursorCorrection", true,
                "Show the horizontal distance in metres from your last hit or salvo centre to the map cursor.");
            directionalCorrection = Config.Bind("Gameplay", "DirectionalCorrection", false,
                "Show the map cursor's range and sideways offsets relative to the firing direction.");
            // Keep the original key for existing users, including a saved 0%.
            single = new DispersionSetting(Config.Bind("Gameplay", "DispersionPercent", 10,
                "Single-barrel artillery and mounted mortars. 0 = no random spread, 100 = game default, 200 = double."), "Single-shot");
            salvo = new DispersionSetting(Config.Bind("Gameplay", "SalvoDispersionPercent", 100,
                "Rocket launchers and multi-barrel artillery. 0 = no random spread, 100 = game default, 200 = double."), "Salvo");
            Bindings.Bind(Config);
            var hooks = new Harmony(Id);
            // Missing input locks can leave a weapon live while the map or
            // camera covers the sight. Never start a partially patched driver.
            try
            {
                if (!Camera.Install(hooks) || !MapControls.Install(hooks) || !FireGuard.Install(hooks))
                    throw new InvalidOperationException("One or more required game hooks are missing.");
                AddComponent<ArtilleryDriver>();
            }
            catch (Exception e)
            {
                Warn("Artillery Crew disabled for this session. Check the ER2 and BepInEx versions. " + e);
                try { hooks.UnpatchSelf(); }
                catch (Exception cleanup) { Report("Artillery hook cleanup", cleanup); }
                return;
            }
            try
            {
                Dispersion.Install(hooks);
                DispersionAvailable = true;
            }
            catch (Exception e) { Report("Artillery dispersion", e); }
            Info($"Artillery Crew 0.9.6 Public Beta 4 ready. Shell camera audio = {SpatialAudio}. Single player only. Bindings in Settings > Controls.");
        }
        internal static void Leave(bool sameBattle = false)
        {
            InBattle = Paused = false;
            battleId = 0; side = null;
            Camera.Reset();
            FireGuard.Reset(); AimControls.Reset(); MapControls.Reset(); Marker.Reset(); Deployment.Reset(sameBattle); GunnerHints.Reset();
        }
        internal static void Tick()
        {
            SaveDispersion(force: false);
            var battle = BattleManager.instance;
            // A Steam connection is normal in solo play. Exclude actual online rounds.
            var match = battle ? MatchData.data : null;
            if ((PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode) || (match != null && match.isMultiplayer))
            {
                if (InBattle) Leave();
                ArtillerySettings.Reset();
                GameplayOptions.Reset();
                return;
            }
            try { GameplayOptions.Tick(); }
            catch (Exception e) { Report("Gameplay options", e); GameplayOptions.Reset(); }
            try { ArtillerySettings.Tick(); }
            catch (Exception e) { Report("Artillery settings", e); ArtillerySettings.Reset(); }
            if (!battle || !MatchReady(match) || battle.isPreview || BattleManager.isBattleEnded ||
                ResourcesManager.isLoadingScene)
            {
                if (InBattle) Leave();
                return;
            }
            int id = battle.GetInstanceID();
            string faction = BattleManager.PlayerFaction ?? "";
            if (battleId != id || side != faction)
            {
                Leave(InBattle && battleId == id);
                battleId = id; side = faction;
                Info($"Solo battle {id}, faction '{side}'.");
            }
            InBattle = true;
            Paused = Pause.IsPaused();
            MapControls.Tick();
            FireGuard.Tick();
            Camera.Tick();
            if (!Paused && !ArtillerySettings.Capturing)
            {
                bool canUseCamera = Application.isFocused && !MiniMapGUI.MiniMapOpened &&
                    !PlayerGUI.IsChatOpen && !ResourcesManager.UsingTextBoxGUI();
                if (canUseCamera && Bindings.Down(BindAction.Camera))
                {
                    FollowEnabled = !FollowEnabled;
                    Notify(FollowEnabled ? "Round camera ON" : "Round camera OFF");
                    Info("Follow rounds = " + FollowEnabled);
                }
                else if (canUseCamera && RoundCamera.Active && Bindings.Down(BindAction.ExitCamera))
                    MapControls.ExitFlight();
                if (MapMarkerEnabled)
                    try { Marker.Tick(); } catch (Exception e) { Report("Marker update", e); }
            }
            else if (MapMarkerEnabled) Marker.Suspend();
            UpdateControls();
            if (CrewEnabled)
                try { Deployment.Tick(battle, faction); } catch (Exception e) { Report("Deployment update", e); }
        }
        internal static void UpdateControls()
        {
            try { AimControls.Tick(); }
            catch (Exception e) { AimControls.Reset(); Report("Gunner controls", e); }
        }
        private static bool MatchReady(MatchData match) =>
            match != null && !match.isMultiplayer &&
            (match.editorAction == MatchData.EditorAction.None || match.editorAction == MatchData.EditorAction.TestingMission);
        internal static void Draw()
        {
            if (!InBattle) return;
            int old = GUI.depth;
            try
            {
                GUI.depth = -900;
                if (!Paused)
                {
                    if (RoundCamera.Active) Camera.Draw();
                    else
                    {
                        if (MapMarkerEnabled)
                            try { Marker.Draw(); } catch (Exception e) { Report("Marker display", e); }
                        try { if (AimControls.Scoped) Marker.DrawScopeRange(AimControls.ScopeRange); }
                        catch (Exception e) { Report("Scope display", e); }
                    }
                    try { GunnerHints.Draw(); } catch (Exception e) { Report("Gunner HUD", e); }
                }
            }
            finally { GUI.depth = old; }
        }
    }

    public sealed class ArtilleryDriver : MonoBehaviour
    {
        public ArtilleryDriver(IntPtr ptr) : base(ptr) { }
        public void Update()
        {
            try { Plugin.Tick(); }
            catch (Exception ex) { Plugin.Report("Frame", ex); if (Plugin.InBattle) Plugin.Leave(); }
        }
        public void LateUpdate()
        {
            if (!Plugin.InBattle) return;
            Plugin.Camera.LateTick();
            if (Plugin.MapMarkerEnabled)
                try { Plugin.Marker.LateTick(); }
                catch (Exception e) { Plugin.Marker.Suspend(); Plugin.Report("Map layout", e); }
            // Launch callbacks can run after this frame's Update. Lock before
            // the first flight render even in that execution order.
            if (RoundCamera.Active && !AimControls.InFlight) Plugin.UpdateControls();
            // Bind to this frame's camera and canvas, including a launch,
            // resolution change or return to the sight after Update.
            try { GunnerHints.Tick(); }
            catch (Exception e) { GunnerHints.Reset(); Plugin.Report("Control hints", e); }
        }
        public void OnGUI() { try { Plugin.Draw(); } catch (Exception e) { Plugin.Report("GUI", e); } }
        public void OnDisable()
        {
            if (Plugin.InBattle) Plugin.Leave();
            GameplayOptions.Reset();
            ArtillerySettings.Reset();
            Plugin.SaveDispersion();
        }
    }
}
