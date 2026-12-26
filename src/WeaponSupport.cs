using System;
using System.Collections.Generic;

namespace ER2Artillery
{
    // Vehicle keys and weapon slots from the 2.1.2 database. A Calliope has
    // both conventional weapons and a rocket rack on the same gunner seat.
    internal static class WeaponSupport
    {
        private static readonly HashSet<string> Rockets = new(StringComparer.OrdinalIgnoreCase)
        {
            "Nebelwerfer", "M-13_Launcher", "BM-13", "BM-13N",
            "WC 51 Dodge Cargo Rockets", "M4 Sherman Calliope"
        };
        private static readonly HashSet<string> Naval = new(StringComparer.OrdinalIgnoreCase)
        {
            "Battleship USA 1", "Battleship Gun Variant", "TbtsK 150mm"
        };
        internal static bool IsRocket(string id) => id != null && Rockets.Contains(id.Trim());
        internal static bool IsKatyushaTruck(string id) =>
            string.Equals(id?.Trim(), "BM-13", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(id?.Trim(), "BM-13N", StringComparison.OrdinalIgnoreCase);
        internal static bool IsNaval(string id) => id != null && Naval.Contains(id.Trim());
        private static bool Coastal(string id) =>
            string.Equals(id?.Trim(), "TbtsK 150mm", StringComparison.OrdinalIgnoreCase);
        internal static bool IsSalvo(string id) => IsRocket(id) || (IsNaval(id) && !Coastal(id));
        internal static bool IsSupported(string id) =>
            RoundCamera.IsArtilleryId(id) || RoundCamera.IsMortarId(id) || IsRocket(id) || IsNaval(id);

        private static bool Matches(string id, string ammo)
        {
            if (IsRocket(id)) return ammo is "114mm_rocket" or "150mm_rocket";
            if (Coastal(id)) return ammo == "150mm_sfh13_he";
            return IsNaval(id) && ammo is ("naval_203mm_he" or "naval_203mm_aphe" or "naval_203mm_smoke");
        }

        // Deployment may offer the rack even while the AI has its 75 mm
        // selected. Never force a change of weapon, reload or fire mode.
        internal static bool IsStation(string id, TurretGun turret)
        {
            if (!turret || turret.isAA || !IsSupported(id)) return false;
            if (IsActive(id, turret)) return true;
            if (!IsRocket(id) && !IsNaval(id)) return false;
            var slots = turret.weapons;
            for (int i = 0; slots != null && i < slots.Length; ++i)
            {
                var rounds = slots[i]?.ammos;
                for (int j = 0; rounds != null && j < rounds.Length; ++j)
                    if (Matches(id, rounds[j].bullet_id)) return true;
            }
            return false;
        }

        internal static bool IsActive(string id, TurretGun turret)
        {
            if (!turret || turret.isAA || !IsSupported(id)) return false;
            if (!IsRocket(id) && !IsNaval(id))
            {
                var standard = turret.BulletData;
                return standard != null ? IsShell(standard) : turret.GetCaliber() >= 30f;
            }
            var slot = turret.selectedWeapon;
            if (slot == null) return false;
            var round = slot.BulletData;
            if (round == null)
            {
                // An empty slot can lose its loaded round during reload. Keep
                // the sight steady only if every option belongs to this mount.
                var options = slot.ammos;
                if (options == null || options.Length == 0) return false;
                for (int i = 0; i < options.Length; ++i)
                    if (!Matches(id, options[i].bullet_id)) return false;
                return true;
            }
            // Match the actual 2.1.2 ammunition without walking IL2CPP arrays
            // and allocating managed strings on every input and HUD update.
            if (!IsShell(round)) return false;
            if (IsRocket(id)) return round.shellType == ShellType.Rocket && round.caliber is 114f or 150f;
            if (Coastal(id)) return round.caliber == 150f && round.shellType == ShellType.HE;
            return round.caliber == 203f && round.shellType is ShellType.HE or ShellType.APHE or ShellType.Smoke;
        }

        internal static bool IsShell(BulletData round) =>
            round != null && round.caliber >= 30f && !round.IsFlak() && !round.IsTimeFuseFlak();

        internal static bool IsLocalRound(string id, TurretGun turret, BulletData shot)
        {
            if (!IsShell(shot) || !IsActive(id, turret)) return false;
            if (!IsRocket(id) && !IsNaval(id)) return true;
            // A combined-fire event may also produce another weapon's bullet.
            var selected = turret.selectedWeapon?.BulletData;
            return selected != null && selected.caliber == shot.caliber && selected.shellType == shot.shellType;
        }
    }
}
