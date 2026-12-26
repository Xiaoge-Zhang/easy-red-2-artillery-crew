using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using Corvostudio.Weapons;

namespace ER2Artillery
{
    // One route for map, flight, keyboard and native input, in that order.
    // While the map is open even manual aiming leaves the trigger locked.
    internal static class MapControls
    {
        private static Soldier owner;
        private static Turret turret;
        private static Vehicle vehicle;
        private static KneeMortar carried, releasedMortar;
        private static bool active;
        private static Soldier waitForRelease;
        private static KeyCode markerPress, exitPress;
        private static int exitFrame, markerFrame;
        private static int loggedShots;
        internal static bool CanAimOnMap { get; private set; }
        internal static bool AimingOnMap { get; private set; }

        // The map locks camera rotation, but ER2 keeps interpolating the
        // third-person offset. Losing ADS here applies only the return half
        // of that transition to the scope when the map closes.
        private sealed class MapSight
        {
            internal Soldier Player;
            internal PlayerController Controller;
            internal TurretGun Gun;
            internal Vehicle Mount;
            internal float Pitch;

            internal bool Valid()
            {
                // The pause setter can run between the mod's Update and the
                // camera callback. Check ER2's live state on that boundary.
                if (!Plugin.InBattle || Plugin.Paused || Pause.IsPaused() || RoundCamera.Active ||
                    !Controller || Controller != PlayerController.currentController ||
                    !Player || !Player.IsAlive || Player.HasSurrended() ||
                    Player != Soldier.CurrentControlledSoldierOrNull() || !Gun || !Mount) return false;
                var seat = Player.GetCurrentVehicleSeat();
                return seat != null && seat.unitSet == Player && seat.connectedTurret == Gun &&
                    seat.GetSeatVehicle() == Mount;
            }

            internal void Apply()
            {
                Controller.vehTpsCameraAngleValue = 0f;
                Controller.vehTpsCameraAngleDelta = 0f;
                var look = PlayerController.camLookRotation;
                if (look != null) look.upDown = Pitch;
            }

            internal void Restore()
            {
                if (!Controller.IsAiming)
                {
                    // A final native update can drop ADS between the map
                    // closing and the first view. Honor an intentional exit.
                    if (Plugin.KeyboardAim)
                    {
                        if (!AimControls.SightLatched(Controller, Gun)) return;
                    }
                    else
                    {
                        var controls = SavableData.Settings?.controls;
                        var key = controls?.keyboardBinding?.aim ?? KeyCode.Mouse1;
                        var trigger = Gamepad.current?.leftTrigger;
                        bool held = (key != KeyCode.None && Input.GetKey(key)) || trigger?.isPressed == true;
                        bool pressed = (key != KeyCode.None && Input.GetKeyDown(key)) || trigger?.wasPressedThisFrame == true;
                        if (controls?.holdToAim == true ? !held : pressed) return;
                    }
                    Controller.SetAiming(true, true);
                }
                Apply();
            }
        }

        private static MapSight mapSight, returningSight;
        private static int returnFrame;

        internal static bool Install(Harmony harmony)
        {
            int installed = 0;
            void Hook(Type type, string name, string callback, bool after = false, Type[] parameters = null)
            {
                try
                {
                    var method = AccessTools.Method(type, name, parameters);
                    if (method == null) throw new MissingMethodException(type.Name, name);
                    var patch = new HarmonyMethod(AccessTools.Method(typeof(MapControls), callback));
                    harmony.Patch(method, prefix: after ? null : patch, postfix: after ? patch : null);
                    installed++;
                }
                catch (Exception e) { Plugin.Report("Map controls " + type.Name + "." + name, e); }
            }
            Hook(typeof(MiniMapGUI), "set_MiniMapOpened", nameof(MapChanged), true);
            Hook(typeof(MiniMapGUI), "ZoomMinimap", nameof(AllowMapZoom));
            Hook(typeof(PlayerController), "get_lockRotationAndFiring", nameof(LockAim), true);
            Hook(typeof(PlayerController), "GetRotationInput", nameof(Rotation), true);
            Hook(typeof(PlayerController), "GetCameraRotationsVehicle", nameof(BeforeVehicleView));
            Hook(typeof(PlayerController), "GetCameraRotationInput", nameof(HandRotation));
            Hook(typeof(PlayerController), "ZeroingUp", nameof(AllowAdjustment));
            Hook(typeof(PlayerController), "ZeroingDown", nameof(AllowAdjustment));
            Hook(typeof(Turret), "ManualRotate", nameof(Traverse));
            Hook(typeof(Turret), "RotateToward", nameof(Traverse));
            Hook(typeof(TurretGun), "GiveRecoilMisalignAxis", nameof(AllowAxisRecoil));
            Hook(typeof(Turret), "ApplyCameraRecoil", nameof(ScopePosition));
            Hook(typeof(ScopeGUI), "SetScopePosition", nameof(ScopeReticle));
            Hook(typeof(ScopeGUI), "SetScopeDistance", nameof(ScopeDistance));
            Hook(typeof(TurretGun), "SetGunTriggerPressed", nameof(Trigger));
            Hook(typeof(KneeMortar), "HandlePlayerInput", nameof(KneeInput));
            Hook(typeof(Soldier), "SetGunTriggerPressed", nameof(HandTrigger));
            Hook(typeof(Vehicle), "Move", nameof(Drive));
            Hook(typeof(VehicleWithWheels), "Move", nameof(Drive));
            Hook(typeof(Vehicle), "SetMoveDir", nameof(Drive));
            Hook(typeof(VehicleWithWheels), "SetMoveDir", nameof(Drive));
            // Preserve the controller's UI actions, wheel zoom, cursor and map
            // toggles. Only intercept the gameplay versions of these actions.
            bool completeInputs = true;
            foreach (string name in new[] { "GetButton", "GetButtonDown", "GetButtonUpNotHeld" })
            {
                int previous = installed;
                foreach (var method in typeof(VirtualGamepad).GetMethods(BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (method.Name != name || method.ReturnType != typeof(bool)) continue;
                    var p = method.GetParameters();
                    if (p.Length == 2 && p[0].ParameterType == typeof(GameInput))
                        Hook(typeof(VirtualGamepad), name, name == "GetButton" ? nameof(Held) :
                            name == "GetButtonDown" ? nameof(Pressed) : nameof(Released), name == "GetButtonUpNotHeld",
                            new[] { typeof(GameInput), p[1].ParameterType });
                }
                completeInputs &= installed == previous + 1;
            }
            Plugin.Info($"Gunner controls: {installed}/24 hooks installed.");
            return installed == 24 && completeInputs;
        }

        internal static void Reset()
        {
            exitPress = KeyCode.None;
            loggedShots = 0;
            DisableMap();
        }

        internal static void DisableMap()
        {
            markerPress = KeyCode.None;
            returningSight = null;
            ClearMap();
        }

        private static void ClearMap()
        {
            active = CanAimOnMap = AimingOnMap = false;
            mapSight = null;
            owner = waitForRelease = null;
            turret = null;
            vehicle = null;
            carried = releasedMortar = null;
        }

        // The setter covers the first input frame. Tick also observes changes
        // of seat/weapon while open and builds in which the setter was inlined.
        private static bool DragHeld => Mouse.current?.leftButton.isPressed == true ||
                                        Mouse.current?.middleButton.isPressed == true;

        private static void MapChanged() { if (Plugin.InBattle) Tick(); }
        private static bool AllowMapZoom() => !AimingOnMap;

        private static void CaptureSight(TurretGun weapon)
        {
            mapSight = returningSight = null;
            var pc = PlayerController.currentController;
            var look = PlayerController.camLookRotation;
            if (!CanAimOnMap || !pc || !pc.IsAiming || look == null || !float.IsFinite(look.upDown)) return;
            mapSight = new MapSight { Player = owner, Controller = pc, Gun = weapon,
                Mount = vehicle, Pitch = look.upDown };
            mapSight.Apply();
        }

        // In ordinary mouse-aimed direct fire the gun follows the view.
        // Carry deliberate map elevation into that view without carrying
        // along any third-person transition or map cursor movement.
        internal static float AdjustMapPitch(TurretGun weapon, float current, float delta)
        {
            if (mapSight == null || mapSight.Gun != weapon) return Math.Clamp(current + delta, -85f, 60f);
            return mapSight.Pitch = Math.Clamp(mapSight.Pitch + delta, -85f, 60f);
        }

        private static void BeforeVehicleView(PlayerController __instance)
        {
            try
            {
                if (mapSight != null && mapSight.Controller == __instance)
                {
                    if (mapSight.Valid()) mapSight.Apply();
                    else mapSight = null;
                }
                // The game's Update may have run after the map setter. Clear
                // its last offset once, before the first unlocked camera pose.
                var saved = returningSight;
                if (saved == null || saved.Controller != __instance) return;
                returningSight = null;
                if (Time.frameCount - returnFrame <= 1 && !MiniMapGUI.MiniMapOpened && saved.Valid())
                    saved.Restore();
            }
            catch (Exception e)
            {
                mapSight = returningSight = null;
                Plugin.Report("Map sight restoration", e);
            }
        }

        // Hold ownership through key-up, even if M closes or the camera
        // returns to the player before the game processes the release.
        private static bool Busy(KeyCode key) => key != KeyCode.None &&
            (Input.GetKey(key) || Input.GetKeyDown(key) || Input.GetKeyUp(key));

        private static bool Marking()
        {
            if (!Plugin.InBattle || !Plugin.MapMarkerEnabled) return false;
            if (!Plugin.Paused && MiniMapGUI.MiniMapOpened && !MiniMapGUI.MiniMapOpenWithServerList)
            {
                var map = MiniMapGUI.Instance;
                if (map && map.mode == MiniMapGUI.MiniMapMode.Normal && !map.overrideViewRect)
                {
                    var key = Bindings.MarkerViewKey();
                    if (Busy(key))
                    {
                        markerPress = key;
                        markerFrame = Time.frameCount;
                    }
                }
            }
            else if (markerPress != KeyCode.None && markerFrame != Time.frameCount && Input.GetKeyDown(markerPress))
                markerPress = KeyCode.None;
            return markerPress != KeyCode.None;
        }

        internal static void ExitFlight()
        {
            exitPress = Bindings.ActiveKey(BindAction.ExitCamera);
            exitFrame = Time.frameCount;
            Plugin.Camera.Reset();
        }

        private static bool Exiting(GameInput action)
        {
            if (!Plugin.InBattle) return false;
            if (exitPress != KeyCode.None && exitFrame != Time.frameCount && Input.GetKeyDown(exitPress))
                exitPress = KeyCode.None;
            if (Busy(exitPress)) return Bindings.SharesExitKey(action, exitPress);
            // The native controller can poll the shared key before our Update.
            return RoundCamera.Active && !Plugin.Paused && !ArtillerySettings.Capturing &&
                Application.isFocused && !MiniMapGUI.MiniMapOpened && !PlayerGUI.IsChatOpen &&
                !ResourcesManager.UsingTextBoxGUI() && Bindings.Down(BindAction.ExitCamera) &&
                Bindings.SharesExitKey(action, Bindings.ActiveKey(BindAction.ExitCamera));
        }

        private static void Released(GameInput __0, ref bool __result)
        {
            if (!__result) return;
            // ER2 switches first/third person on a short release, after its
            // button state has been updated. Suppress only the consumed action.
            if (__0 == GameInput.ChangeCameraView && Marking()) __result = false;
        }

        internal static void Tick()
        {
            try
            {
                if (!Plugin.InBattle) { Reset(); return; }
                if (returningSight != null && (Plugin.Paused || RoundCamera.Active ||
                    Time.frameCount - returnFrame > 1)) returningSight = null;
                if (!Busy(exitPress) || (exitFrame != Time.frameCount && Input.GetKeyDown(exitPress)))
                    exitPress = KeyCode.None;
                // The native map also takes ownership of the screen when
                // the player has disabled all custom map controls.
                if (RoundCamera.Active && MiniMapGUI.MiniMapOpened) Plugin.Camera.Reset();
                if (!Plugin.MapMarkerEnabled)
                {
                    if (active || waitForRelease is not null || markerPress != KeyCode.None || returningSight != null)
                        DisableMap();
                    return;
                }
                if (!Busy(markerPress)) markerPress = KeyCode.None;
                Marking();
                bool opened = !Plugin.Paused && MiniMapGUI.MiniMapOpened;
                if (opened)
                {
                    var map = MiniMapGUI.Instance;
                    opened = map && map.mode == MiniMapGUI.MiniMapMode.Normal && !MiniMapGUI.MiniMapOpenWithServerList;
                }
                if (!opened && !active && waitForRelease is null) return;
                var player = Soldier.CurrentControlledSoldierOrNull();
                if (!player || !player.IsAlive || player.HasSurrended()) { ClearMap(); return; }
                if (!opened)
                {
                    // A mouse drag or held controller trigger used on the map
                    // must not discharge the gun when M closes the map.
                    bool held = DragHeld ||
                                Gamepad.current?.rightTrigger.isPressed == true ||
                                Bindings.NativeFireHeld() || (Plugin.KeyboardAim &&
                                (Bindings.Held(BindAction.Fire) || Bindings.Held(BindAction.AlternateFire)));
                    bool latch = held && (owner == player || waitForRelease == player);
                    var previous = active ? carried : releasedMortar;
                    var saved = mapSight;
                    if (active) Plugin.Info("Map closed. Operator controls restored.");
                    ClearMap();
                    if (latch) { waitForRelease = player; releasedMortar = previous; }
                    if (saved != null && !MiniMapGUI.MiniMapOpened && saved.Valid())
                    {
                        saved.Restore();
                        returningSight = saved;
                        returnFrame = Time.frameCount;
                    }
                    return;
                }
                var seat = player.GetCurrentVehicleSeat();
                var gun = seat?.GetSeatVehicle();
                var station = seat?.connectedTurret;
                var weapon = station ? station.TryCast<TurretGun>() : null;
                var knee = seat == null ? player.GetHeldGun(0)?.TryCast<KneeMortar>() : null;
                if (!knee && (!gun || seat.unitSet != player || (station && station.isAA) ||
                    (!station && !seat.isDriver) ||
                    !WeaponSupport.IsSupported(gun.name_id) ||
                    ((WeaponSupport.IsRocket(gun.name_id) || WeaponSupport.IsNaval(gun.name_id)) &&
                        !AimControls.Eligible(weapon, gun))))
                {
                    // A soldier can also drag the M map on foot. Keep a held
                    // mouse button from becoming a shot on the next frame.
                    ClearMap();
                    if (DragHeld) waitForRelease = player;
                    return;
                }
                CanAimOnMap = weapon && !MiniMapGUI.Instance.overrideViewRect &&
                    !ArtillerySettings.Capturing && Application.isFocused && PlayerController.currentController &&
                    !PlayerGUI.IsChatOpen && !ResourcesManager.UsingTextBoxGUI() &&
                    AimControls.Eligible(weapon, gun);
                AimingOnMap = CanAimOnMap && Bindings.Held(BindAction.MapAim);
                if (active && owner == player && gun == vehicle && station == turret && knee == carried)
                {
                    if (mapSight != null && mapSight.Valid()) mapSight.Apply();
                    else mapSight = null;
                    return;
                }
                owner = player;
                turret = station;
                vehicle = gun;
                carried = knee;
                active = true;
                waitForRelease = null;
                releasedMortar = null;
                CaptureSight(weapon);
                Plugin.Info("Map open. Operator controls suspended for " + (gun ? gun.name_id : "knee mortar"));
                if (weapon && (weapon.triggerPressed || weapon.pressTriggerRequest))
                    weapon.SetGunTriggerPressed(false, player);
                if (knee && (player.IsPressingTrigger || player.pressTriggerRequest))
                    player.SetGunTriggerPressed(false);
                if (gun && gun.IsLocalPlayerDriving()) gun.SetMoveDir(Vector2.zero);
            }
            catch (Exception e) { Reset(); Plugin.Report("Map operator state", e); }
        }

        private static bool Local(PlayerController controller) =>
            active && controller == PlayerController.currentController;
        private static void LockAim(PlayerController __instance, ref bool __result)
        {
            if (Local(__instance)) __result = true;
        }
        private static void Rotation(PlayerController __instance, ref Vector2 __result)
        {
            if (Local(__instance)) { __result = Vector2.zero; return; }
            AimControls.Rotation(__instance, ref __result);
        }
        // Both arguments are the game's world-space view pose before recoil.
        private static void ScopePosition(Turret __instance, ref Vector3 __0, ref Quaternion __1)
        {
            try { AimControls.AnchorSight(__instance, ref __0, ref __1); }
            catch (Exception e) { Plugin.Report("Scope alignment", e); }
        }
        private static void ScopeReticle(ref Vector2 __0, ref float __1)
        {
            if (!Plugin.KeyboardAim || !AimControls.Scoped) return;
            // Suppress the native barrel parallax and zeroing displacement.
            __0 = Vector2.zero;
            __1 = 0f;
        }
        private static bool ScopeDistance(string __2)
        {
            try
            {
                if (AimControls.Scoped && AimControls.ScopeRange != null)
                    return !Plugin.Marker.SetScopeRange(__2, AimControls.ScopeRange);
            }
            catch (Exception e) { Plugin.Report("Scope distance", e); }
            return true;
        }
        private static bool HandRotation(ref Vector2 __result)
        {
            if (!(active && carried) && !AimControls.HoldsHandMortar) return true;
            __result = Vector2.zero;
            return false;
        }
        private static bool AllowAdjustment(PlayerController __instance) =>
            !Local(__instance) && !AimControls.HoldsSight(__instance);
        private static bool Traverse(Turret __instance, ref bool __result)
        {
            if (AimingOnMap && turret == __instance && AimControls.TurningOnMap(__instance)) return true;
            if ((!active || turret != __instance) && !AimControls.HoldsTurret(__instance)) return true;
            __result = false;
            return false;
        }
        // ER2 adds a random kick to both currentRotation and targetRotation
        // after launching the shell. Skip only that write. The gun keeps its
        // commanded slew, visual recoil and normal mount physics.
        private static bool AllowAxisRecoil(TurretGun __instance, TurretWeapon __0)
        {
            try
            {
                if (!Plugin.InBattle || !__instance || __instance.isAA || __0 == null) return true;
                if (Plugin.RecoilAffectsAim)
                {
                    AimControls.BeforeNativeRecoil(__instance);
                    return true;
                }
                var player = Soldier.CurrentControlledSoldierOrNull();
                if (!player || !player.IsAlive || player.HasSurrended()) return true;
                var seat = player.GetCurrentVehicleSeat();
                if (seat == null || seat.unitSet != player || seat.connectedTurret != __instance) return true;
                var selected = __instance.selectedWeapon;
                var mount = seat.GetSeatVehicle();
                if (selected == null || selected.Pointer != __0.Pointer ||
                    !AimControls.Eligible(__instance, mount)) return true;
                // Keep a short record for comparing consecutive shots in a battle.
                if (loggedShots < 5)
                {
                    var angles = __instance.GetLookRotation();
                    if (angles != null)
                    {
                        ++loggedShots;
                        Plugin.Info($"Axis recoil suppressed on {mount.name_id}: traverse {angles.leftRight:F3}, elevation {-angles.upDown:F3} deg.");
                    }
                }
                return false;
            }
            catch (Exception e) { Plugin.Report("Gun recoil", e); return true; }
        }
        private static bool Trigger(TurretGun __instance, bool __0, Soldier __1) =>
            !__0 || (!(active && __instance == turret && (__1 == owner || !__1)) &&
                     (waitForRelease is null || __1 != waitForRelease) && FireGuard.AllowTrigger(__instance, __1));
        private static bool HandTrigger(Soldier __instance, bool __0) =>
            !__0 || (!(active && __instance == owner) && (waitForRelease is null || __instance != waitForRelease));
        private static bool KneeInput(KneeMortar __instance) =>
            !(active && __instance == carried) && (releasedMortar is null || __instance != releasedMortar)
            && !AimControls.HoldsDial(__instance);
        private static void Drive(Vehicle __instance, ref Vector2 __0)
        {
            if (((active && __instance == vehicle) || AimControls.HoldsVehicle(__instance)) &&
                __instance.IsLocalPlayerDriving()) __0 = Vector2.zero;
        }
        private static bool Held(GameInput __0, ref bool __result) => ActionAllowed(__0, false, ref __result);
        private static bool Pressed(GameInput __0, ref bool __result) => ActionAllowed(__0, true, ref __result);
        private static bool ActionAllowed(GameInput __0, bool down, ref bool __result)
        {
            if (__0 == GameInput.ChangeCameraView && Marking())
            { __result = false; return false; }
            if ((__0 is GameInput.UseBandages or GameInput.PushToTalkVicinity or GameInput.PushToTalkRadio) && Exiting(__0))
            { __result = false; return false; }
            if ((__0 is GameInput.Cancel or GameInput.Start or GameInput.Accept) && ArtillerySettings.Capturing)
            { __result = false; return false; }
            if (__0 == GameInput.Fire && !active && Plugin.InBattle && Plugin.MapMarkerEnabled &&
                MiniMapGUI.MiniMapOpened && DragHeld)
            {
                var map = MiniMapGUI.Instance;
                if (map && map.mode == MiniMapGUI.MiniMapMode.Normal && !MiniMapGUI.MiniMapOpenWithServerList)
                { __result = false; return false; }
            }
            if (!active && (waitForRelease is null || __0 != GameInput.Fire))
                return AimControls.Action(__0, down, ref __result);
            if (__0 == GameInput.Aim)
            {
                // Keep a pre-existing held sight, never create a toggle press.
                __result = !down && mapSight != null && mapSight.Valid();
                return false;
            }
            switch (__0)
            {
                case GameInput.MoveForward: case GameInput.MoveBack:
                case GameInput.MoveLeft: case GameInput.MoveRight:
                case GameInput.Fire: case GameInput.Reload:
                case GameInput.ChangeWeaponDown: case GameInput.ChangeWeaponUp:
                case GameInput.SwitchWeapon: case GameInput.SwitchFireMode: case GameInput.SwitchMeleeWeapon:
                case GameInput.ZeroingUp: case GameInput.ZeroingDown:
                case GameInput.ControlVehicleFromAnySeat: case GameInput.LookAroundInVehicle:
                case GameInput.ChangeSeatLeft: case GameInput.ChangeSeatRight:
                    __result = false;
                    return false;
                default: return true;
            }
        }
    }
}
