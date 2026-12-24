using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ER2Artillery
{
    // A crew takeover reuses the AI's soldier and the turret's current reload.
    // Never stop an AI before the local player actually owns this exact seat.
    internal static class FireGuard
    {
        private static Soldier member;
        private static Vehicle mount;
        private static TurretGun gun;
        private static float handoffDeadline;
        private static bool ready, held;
        private static int sampleFrame, reports;
        private static IntPtr selectedSlot, request;
        private static float expires;

        internal static bool Install(Harmony hooks)
        {
            var shoot = AccessTools.Method(typeof(TurretGun), "Shoot");
            if (shoot == null) return false;
            hooks.Patch(shoot, prefix: new HarmonyMethod(AccessTools.Method(typeof(FireGuard), nameof(BeforeShot))));
            return true;
        }

        internal static void Reset()
        {
            member = null;
            mount = null;
            gun = null;
            ready = held = false;
            sampleFrame = -1;
            selectedSlot = request = IntPtr.Zero;
            reports = 0;
        }

        internal static void Watch(Soldier soldier, Vehicle vehicle)
        {
            Reset();
            member = soldier;
            mount = vehicle;
            handoffDeadline = Time.realtimeSinceStartup + 8f;
        }

        private static bool LocalSeat(out TurretGun station)
        {
            station = null;
            if (!Plugin.InBattle || !member || !mount || member != Soldier.CurrentControlledSoldierOrNull() ||
                !member.IsAlive || member.HasSurrended()) return false;
            var seat = member.GetCurrentVehicleSeat();
            if (seat == null || seat.unitSet != member || seat.GetSeatVehicle() != mount ||
                !seat.connectedTurret) return false;
            station = seat.connectedTurret.TryCast<TurretGun>();
            return station && (gun is null || gun == station);
        }

        internal static void Tick()
        {
            if (member is null) return;
            try
            {
                if (!LocalSeat(out var station))
                {
                    if (gun is not null || !member || !mount || Time.realtimeSinceStartup >= handoffDeadline) Reset();
                    return;
                }
                if (gun is null)
                {
                    if (!AimControls.Eligible(station, mount)) { Reset(); return; }
                    gun = station;
                    bool pending = gun.triggerPressed || gun.pressTriggerRequest;
                    if (member.IsPressingTrigger || member.pressTriggerRequest) member.SetGunTriggerPressed(false);
                    if (pending) gun.SetGunTriggerPressed(false, member);
                    Plugin.Info($"Crew handoff on {mount.name_id}: trigger was held={pending}, reloading={gun.IsReloading()}.");
                }
                Sample(gun.selectedWeapon);
            }
            catch (Exception e) { Reset(); Plugin.Report("Crew trigger handoff", e); }
        }

        private static bool FireInput()
        {
            if (Plugin.KeyboardAim)
            {
                if (Bindings.Held(BindAction.Fire) || Bindings.Down(BindAction.Fire) ||
                    Bindings.Held(BindAction.AlternateFire) || Bindings.Down(BindAction.AlternateFire)) return true;
            }
            else
            {
                var key = SavableData.Settings?.controls?.keyboardBinding?.fire ?? KeyCode.Mouse0;
                if (key != KeyCode.None && (Input.GetKey(key) || Input.GetKeyDown(key))) return true;
            }
            var pad = Gamepad.current;
            return pad != null && (VirtualGamepad.GetButton(pad, GameInput.Fire) ||
                                   VirtualGamepad.GetButtonDown(pad, GameInput.Fire));
        }

        private static void Sample(TurretWeapon weapon)
        {
            // A held trigger and a pending reload belong to only one slot.
            // Check before the frame cache because the player can switch
            // weapons between Update and a queued launch in the same frame.
            var slot = weapon?.Pointer ?? IntPtr.Zero;
            if (selectedSlot != slot)
            {
                selectedSlot = slot;
                ready = held = false;
                request = IntPtr.Zero;
            }
            if (Plugin.Paused || Pause.IsPaused() || !Application.isFocused || MiniMapGUI.MiniMapOpened ||
                ArtillerySettings.Capturing || PlayerGUI.IsChatOpen || ResourcesManager.UsingTextBoxGUI())
            {
                ready = held = false;
                request = IntPtr.Zero;
                return;
            }
            if (sampleFrame == Time.frameCount) return;
            sampleFrame = Time.frameCount;
            bool pressed = FireInput();
            if (!pressed) ready = true; // Require release of any inherited deployment click.
            bool newPress = ready && pressed && !held;
            held = ready && pressed;
            if (!newPress) return;
            if (weapon == null || !AimControls.Eligible(gun, mount)) return;
            // A mortar can launch via FireOnReloadDone after the player lets
            // go. Keep one request for that weapon, never one per reload.
            request = weapon.Pointer;
            expires = Time.time + (weapon.reloadWhenFiring ? Math.Max(0f, weapon.reloadTime) + .5f : .15f);
        }

        private static bool Allowed(TurretGun station, Creature user, TurretWeapon shot)
        {
            if (member is null || (gun is not null && station != gun) || (user && user != member) ||
                !LocalSeat(out var actual) || station != actual || !AimControls.Eligible(actual, mount)) return true;
            var weapon = station.selectedWeapon;
            if (weapon == null || (shot != null && shot.Pointer != weapon.Pointer)) return true;
            if (gun is null) return false; // Ownership changed before the first Tick.
            Sample(weapon);
            return held || (request == weapon.Pointer && Time.time <= expires);
        }

        internal static bool AllowTrigger(TurretGun station, Soldier user)
        {
            try { return Allowed(station, user, null); }
            catch (Exception e) { Plugin.Report("Crew trigger", e); return true; }
        }

        // This is the last common path for a direct trigger and a previously
        // queued launch. Do not merely hide an unwanted shot from the camera.
        private static bool BeforeShot(TurretGun __instance, Creature __0, TurretWeapon __3)
        {
            if (member is null || (gun is not null && gun != __instance)) return true;
            try
            {
                bool allowed = Allowed(__instance, __0, __3);
                if (!allowed && reports++ < 4) Plugin.Info($"Blocked unrequested shot on {mount.name_id}.");
                if (gun == __instance && (!__0 || __0 == member) && (__3 == null || __3.Pointer == request))
                    request = IntPtr.Zero;
                return allowed;
            }
            catch (Exception e) { Plugin.Report("Crew shot", e); return true; }
        }
    }
}
