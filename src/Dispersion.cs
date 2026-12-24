using System;
using Corvostudio.Weapons;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace ER2Artillery
{
    internal static class Dispersion
    {
        internal static void Install(Harmony hooks)
        {
            var method = AccessTools.Method(typeof(Projectile), nameof(Projectile.Shoot),
                new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(float),
                        typeof(BulletData), typeof(bool), typeof(Soldier) });
            if (method == null) throw new MissingMethodException("Projectile.Shoot with accuracyAngle");
            hooks.Patch(method, prefix: new HarmonyMethod(AccessTools.Method(typeof(Dispersion), nameof(BeforeShot))));
        }

        // ER2 applies the random angle inside Projectile.Shoot. Change just
        // this call's argument, never a shared weapon, ammo or live projectile.
        internal static void BeforeShot(ref float __3, BulletData __4, Soldier __6)
        {
            try
            {
                if (!Plugin.InBattle || Plugin.Paused || !float.IsFinite(__3) || __3 <= 0f) return;
                int percent = Plugin.DispersionPercent;
                if (percent == 100 || __4 == null || !(__4.caliber >= 30f)) return;
                if (!__6 || __6 != Soldier.CurrentControlledSoldierOrNull() ||
                    !__6.IsAlive || __6.HasSurrended()) return;
                var seat = __6.GetCurrentVehicleSeat();
                if (seat == null || seat.unitSet != __6 || !seat.connectedTurret) return;
                var gun = seat.connectedTurret.TryCast<TurretGun>();
                if (!gun || gun.selectedWeapon?.BulletData?.Pointer != __4.Pointer ||
                    !AimControls.Eligible(gun, seat.GetSeatVehicle()) || __4.IsFlak() || __4.IsTimeFuseFlak()) return;
                // A network transition can precede the driver's next Update.
                if (MatchData.data?.isMultiplayer != false ||
                    (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)) return;
                float adjusted = __3 * (percent / 100f);
                if (float.IsFinite(adjusted)) __3 = adjusted;
            }
            catch (Exception e) { Plugin.Report("Artillery shot dispersion", e); }
        }
    }
}
