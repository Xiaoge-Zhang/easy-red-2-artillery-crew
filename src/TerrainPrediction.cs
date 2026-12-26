using System;
using UnityEngine;

namespace ER2Artillery
{
    // One local gunner. Only sample the map while a range display is in use.
    // This predicts the centre of the shot group, without rolling dispersion,
    // spawning a projectile or changing the turret or any ammunition.
    internal static class TerrainPrediction
    {
        private static bool cached, found, naval;
        private static Vector3 start, velocity, contact;
        private static float gravity, expires, water;

        internal static void Reset() => cached = false;

        internal static Transform Muzzle(TurretGun gun, string vehicleId = null)
        {
            var tips = gun.selectedWeapon?.firePosMulti;
            if (tips == null || tips.Length == 0) return null;
            // ER2 fires in descending order. Keep the lead tube as the reference
            // for a salvo, so the pin and range don't jump with each sub-shot.
            if (tips.Length > 1 && gun.IsFiringCycled && !WeaponSupport.IsSalvo(vehicleId)) return null;
            return tips[tips.Length - 1];
        }

        private static float WaterLevel()
        {
            var controller = FollowingWater.instance;
            if (!controller || !controller.isActiveAndEnabled) return float.NegativeInfinity;
            float level = FollowingWater.WaterLevel;
            return float.IsFinite(level) ? level : float.NaN;
        }

        // Use the same surface for M-map pins and predicted splash points.
        // A map without a water controller may have dry ground below zero.
        internal static float SurfaceHeight(Vector3 point) =>
            MathF.Max(ResourcesManager.GetTerrainHeight(point, true), WaterLevel());

        internal static float Horizontal(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x, z = a.z - b.z;
            return MathF.Sqrt(x * x + z * z);
        }

        private static bool Finite(Vector3 v) =>
            float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        internal static bool TryRead(TurretGun gun, out Vector3 origin, out Vector3 impact, string vehicleId = null)
        {
            origin = impact = default;
            var tip = Muzzle(gun, vehicleId);
            var round = gun.selectedWeapon?.BulletData;
            if (!tip || round == null || round.IsFire()) return false;
            origin = tip.position;
            float speed = round.ActualSpeed;
            var launch = tip.forward * speed;
            float g = gun.GetBulletGravity();
            if (!Finite(origin) || !Finite(launch) || !(speed > 0f) || !float.IsFinite(g) || g >= 0f)
                return false;

            // Recompute immediately on a click, slew, hull movement or ammo
            // change. Expire even a stationary result for terrain changes.
            float now = Time.unscaledTime;
            float level = WaterLevel();
            if (float.IsNaN(level)) return false;
            bool atSea = WeaponSupport.IsNaval(vehicleId);
            if (!cached || now >= expires || !origin.Equals(start) || !launch.Equals(velocity) ||
                g != gravity || water != level || naval != atSea)
            {
                cached = false;
                start = origin;
                velocity = launch;
                gravity = g;
                naval = atSea;
                water = level;
                found = Trace(origin, launch, g, level, atSea, out contact);
                expires = now + .35f;
                cached = true;
            }
            impact = contact;
            return found;
        }

        // Sample ER2's BulletInstance.ProcessPosition arc in firing order, so a
        // crest can intercept a round before the intended valley. Only X/Z
        // constrain the trace: the arc may rise above the map's vertical bounds.
        private static bool Trace(Vector3 origin, Vector3 v, float g, float level, bool atSea, out Vector3 hit)
        {
            hit = default;
            var bounds = ResourcesManager.GetTerrainBounds();
            var min = bounds.min;
            var max = bounds.max;
            if (!Finite(min) || !Finite(max) || max.x <= min.x || max.z <= min.z || origin.y <= level)
                return false;
            float planarSpeed = MathF.Sqrt(v.x * v.x + v.z * v.z);
            if (!float.IsFinite(planarSpeed) || planarSpeed < .001f) return false;

            // Ships may sit outside the sampled terrain. Keep the actual
            // muzzle and flight time, clipping only the terrain queries.
            float low = 0f, end = float.PositiveInfinity;
            bool Clip(float p, float speed, float lo, float hi)
            {
                if (speed == 0f) return p >= lo && p <= hi;
                float a = (lo - p) / speed, b = (hi - p) / speed;
                low = Math.Max(low, Math.Min(a, b));
                end = Math.Min(end, Math.Max(a, b));
                return low < end;
            }
            if (!Clip(origin.x, v.x, min.x, max.x) || !Clip(origin.z, v.z, min.z, max.z) ||
                !float.IsFinite(end) || (low > 0f && (!atSea || !float.IsFinite(level)))) return false;
            float Sample(float t, out Vector3 p)
            {
                p = origin + v * t;
                p.y += .5f * g * t * t;
                if (!Finite(p)) return float.NaN;
                p.x = Math.Clamp(p.x, min.x, max.x);
                p.z = Math.Clamp(p.z, min.z, max.z);
                float ground = ResourcesManager.GetTerrainHeight(p, true);
                return float.IsFinite(ground) ? p.y - MathF.Max(ground, level) : float.NaN;
            }

            // A descending round already below water at entry splashed off
            // the map. Never fabricate a terrain contact at the border.
            float clearance = Sample(low, out _);
            if (!float.IsFinite(clearance) || clearance <= 0f) return false;
            // Short steps close to the ground, longer across the high arc.
            // Bound the work even on malformed or very large custom maps.
            for (int i = 0; i < 1536 && low < end; i++)
            {
                float step = Math.Clamp(.12f * clearance, 2f, 16f);
                float high = Math.Min(end, low + step / planarSpeed);
                if (high <= low) return false;
                clearance = Sample(high, out var point);
                if (!float.IsFinite(clearance)) return false;
                if (clearance <= 0f)
                {
                    // Keep the actual world point. Rounding a range and then
                    // projecting it back from the muzzle shifts the map cue.
                    while ((high - low) * planarSpeed > .005f)
                    {
                        float mid = (low + high) * .5f;
                        if (mid <= low || mid >= high) break;
                        float gap = Sample(mid, out var probe);
                        if (!float.IsFinite(gap)) return false;
                        if (gap > 0f) low = mid;
                        else { high = mid; point = probe; }
                    }
                    hit = point;
                    return true;
                }
                low = high;
            }
            return false;
        }
    }
}
