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

[assembly: AssemblyVersion("0.7.5.0")]
[assembly: AssemblyInformationalVersion("0.7.5-rc.1")]
namespace ER2Artillery
{
    [BepInPlugin(Id, "Artillery Crew", "0.7.5")]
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
        private static ConfigEntry<bool> follow, keyboardAim, crew, recoil, mapMarker;
        private static ConfigEntry<int> dispersion;
        private static int pendingDispersion = -1;
        private static float saveDispersionAt;
        internal static bool DispersionAvailable { get; private set; }
        internal static int DispersionPercent
        {
            get => pendingDispersion >= 0 ? pendingDispersion : Math.Clamp(dispersion?.Value ?? 100, 0, 200);
            set
            {
                int percent = Math.Clamp(value, 0, 200);
                if (DispersionPercent == percent) return;
                // Apply changes immediately, but avoid a config rewrite for
                // every intermediate position of a moving slider.
                pendingDispersion = percent;
                saveDispersionAt = Time.realtimeSinceStartup + .25f;
            }
        }
        internal static void SaveDispersion()
        {
            if (pendingDispersion < 0 || dispersion == null) return;
            int percent = pendingDispersion;
            pendingDispersion = -1;
            dispersion.Value = percent;
            Info($"Artillery dispersion = {percent}%");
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
                "Follow your own artillery and mortar rounds through impact. Toggle with the Shell camera binding in solo battles.");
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
            dispersion = Config.Bind("Gameplay", "DispersionPercent", 10,
                "Random spread of your mounted artillery and mortar shots. 0 = none, 10 = precise, 100 = game default, 200 = double.");
            dispersion.Value = Math.Clamp(dispersion.Value, 0, 200);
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
            Info("Artillery Crew 0.7.5 RC1 ready. Single player only. Bindings in Settings > Controls.");
        }
        internal static void Leave(bool sameBattle = false)
        {
            InBattle = Paused = false;
            battleId = 0; side = null;
            FireGuard.Reset(); AimControls.Reset(); MapControls.Reset(); Camera.Reset(); Marker.Reset(); Deployment.Reset(sameBattle); GunnerHints.Reset();
        }
        internal static void Tick()
        {
            if (pendingDispersion >= 0 && Time.realtimeSinceStartup >= saveDispersionAt) SaveDispersion();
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
            GameplayOptions.Reset();
            ArtillerySettings.Reset();
            if (Plugin.InBattle) Plugin.Leave();
            Plugin.SaveDispersion();
        }
    }
}
