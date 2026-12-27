using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ExplosionRoutine = ExplosionManager._OnEnableDelayed_d__1;

namespace ER2Artillery
{
    // The impact prefab is loaded asynchronously and has no projectile ID.
    // Keep a short-lived, single-use location for each confirmed local hit.
    internal static class ImpactAudio
    {
        private static readonly List<(Vector3 point, float time)> pending = new(16);
        private const float MatchRadius = 2f, Lifetime = .75f;
        private static bool installed;
        private static int confirmed, adjusted;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var target = AccessTools.Method(typeof(ExplosionRoutine), "MoveNext");
                if (target == null || target.ReturnType != typeof(bool))
                    throw new MissingMethodException("ExplosionManager.OnEnableDelayed.MoveNext");
                harmony.Patch(target, prefix: new HarmonyMethod(AccessTools.Method(typeof(ImpactAudio), nameof(BeforeSound))));
                installed = true;
                Plugin.Info("Shell camera explosion timing hook ready.");
            }
            catch (Exception e) { Plugin.Report("Shell explosion timing unavailable", e); }
        }

        internal static void Confirm(Vector3 point)
        {
            if (!installed || !Plugin.SpatialAudio) return;
            ++confirmed;
            if (pending.Count == 64) pending.RemoveAt(0);
            pending.Add((point, Time.time));
        }

        internal static void Reset()
        {
            pending.Clear();
            if (confirmed != 0)
                Plugin.Info($"Shell camera timed {adjusted} explosion effects for {confirmed} observed impacts.");
            adjusted = confirmed = 0;
        }

        private static int Find(Vector3 position)
        {
            float now = Time.time, best = MatchRadius * MatchRadius;
            int match = -1;
            // Records are in time order. Drop expired hits before comparing
            // distances so simultaneous impacts can each claim one effect.
            while (pending.Count > 0 && now - pending[0].time > Lifetime)
                pending.RemoveAt(0);
            for (int i = 0; i < pending.Count; ++i)
            {
                float d2 = (pending[i].point - position).sqrMagnitude;
                if (d2 <= best) { best = d2; match = i; }
            }
            return match;
        }

        // ER2 2.1.2 yields once for prefab placement (state 0). State 1
        // computes delay from mainCamera even with a different AudioListener.
        // State 2 resumes at native clip selection, including async loading.
        private static bool BeforeSound(ExplosionRoutine __instance, ref bool __result)
        {
            if (pending.Count == 0 || !Plugin.InBattle || Plugin.Paused) return true;
            try
            {
                if (__instance.__1__state != 1 || !Plugin.FollowEnabled || !Plugin.SpatialAudio) return true;
                var lens = RoundCamera.ListeningLens;
                var effect = __instance.__4__this;
                if (!lens || !effect) return true;
                var position = effect.transform.position;
                int match = Find(position);
                if (match < 0) return true;
                float distance = MathF.Sqrt((lens.transform.position - position).sqrMagnitude);
                if (!float.IsFinite(distance)) return true;
                bool near = distance < effect.near_sound_distance;
                float wait = near ? 0f : distance / 343f;
                var delay = near ? null : new WaitForSeconds(wait);
                pending.RemoveAt(match);
                if (adjusted++ == 0)
                    Plugin.Info($"Shell explosion at {distance:F1} m from flight camera. Native delay {wait:F3} s, near={near}.");
                __instance._distance_5__2 = distance;
                __instance._near_5__3 = near;
                if (!near) __instance.__2__current = delay;
                __instance.__1__state = 2;
                if (near) return true;
                // The engine will resume this same coroutine after the wait.
                __result = true;
                return false;
            }
            catch (Exception e)
            {
                Plugin.Report("Shell explosion timing", e);
                return true;
            }
        }
    }
}
