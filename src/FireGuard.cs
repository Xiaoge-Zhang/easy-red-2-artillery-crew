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

        // Shoot starts at firePosMulti.Length. ShootCycled passes the original
        // slot and counts down to one, independently of the player's trigger.
        private static TurretGun salvoGun;
        private static Soldier salvoOwner;
        private static IntPtr salvoSlot;
        private static int nextCycle, volleyReports;
        // One ticket per tube. The last launch happens just after ClearSalvo,
        // and several tubes can fire in the very same frame.
        private static int tubeFrame = -1;
        private static bool leadTube;
        private static IntPtr tubeGun, tubeOwner, tubeSlot;
        internal static int SalvoSequence { get; private set; }

        private static void ClearSalvo()
        {
            salvoGun = null;
            salvoOwner = null;
            salvoSlot = IntPtr.Zero;
            nextCycle = 0;
        }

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
            reports = volleyReports = 0;
            tubeFrame = -1;
            ClearSalvo();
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
                    if (!WeaponSupport.IsStation(mount.name_id, station)) { Reset(); return; }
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

        private static void IssueTube(bool lead)
        {
            tubeFrame = Time.frameCount;
            leadTube = lead;
            tubeGun = salvoGun.Pointer;
            tubeOwner = salvoOwner.Pointer;
            tubeSlot = salvoSlot;
        }

        // The camera and impact recorder share this single launch decision.
        // Turning the camera on mid-volley can't make a later tube a lead.
        internal static bool TakeTube(TurretGun station, Soldier shooter, out bool lead)
        {
            lead = leadTube;
            if (tubeFrame != Time.frameCount || station.Pointer != tubeGun ||
                shooter.Pointer != tubeOwner || station.selectedWeapon?.Pointer != tubeSlot) return false;
            tubeFrame = -1;
            return true;
        }

        // A player can also enter a gun without a deployment handoff.
        private static void BeginSalvo(TurretGun station, Creature user, int cycles, TurretWeapon shot)
        {
            var shooter = Soldier.CurrentControlledSoldierOrNull();
            if (!shooter || user != shooter) return;
            var seat = shooter.GetCurrentVehicleSeat();
            if (seat == null || seat.unitSet != shooter || seat.connectedTurret != station) return;
            var vehicle = seat.GetSeatVehicle();
            if (!vehicle || !WeaponSupport.IsSalvo(vehicle.name_id) ||
                !WeaponSupport.IsActive(vehicle.name_id, station)) return;
            var weapon = station.selectedWeapon;
            if (weapon == null || (shot != null && shot.Pointer != weapon.Pointer) ||
                cycles != weapon.firePosMulti?.Length) return;
            salvoGun = station;
            salvoOwner = shooter;
            salvoSlot = weapon.Pointer;
            ++SalvoSequence;
            nextCycle = cycles - 1;
            IssueTube(true);
            if (volleyReports++ < 3)
                Plugin.Info($"Player salvo on {vehicle.name_id}: {cycles} tubes, camera enabled={Plugin.FollowEnabled}.");
        }

        // This is the last common path for a direct trigger and a previously
        // queued launch. Do not merely hide an unwanted shot from the camera.
        private static bool BeforeShot(TurretGun __instance, Creature __0, int __1, bool __2, TurretWeapon __3)
        {
            if (__2 || !Plugin.InBattle || (member is null && __1 <= 1 && nextCycle == 0)) return true;
            try
            {
                // Finish only the chain the local player already started.
                // Do not spend a new trigger request on a later tube.
                if (__1 > 0 && __1 == nextCycle && __instance == salvoGun &&
                    __0 == salvoOwner && __3?.Pointer == salvoSlot)
                {
                    IssueTube(false);
                    if (--nextCycle == 0) ClearSalvo();
                    return true;
                }
                bool allowed = Allowed(__instance, __0, __3);
                if (!allowed && reports++ < 4) Plugin.Info($"Blocked unrequested shot on {mount.name_id}.");
                if (gun == __instance && (!__0 || __0 == member) && (__3 == null || __3.Pointer == request))
                    request = IntPtr.Zero;
                if (allowed && __1 > 1) BeginSalvo(__instance, __0, __1, __3);
                return allowed;
            }
            catch (Exception e) { Plugin.Report("Crew shot", e); return true; }
        }
    }
}
