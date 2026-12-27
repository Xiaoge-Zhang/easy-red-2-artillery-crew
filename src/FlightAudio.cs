using System;
using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // Own only the listening position. Leave the game's cameras, sources,
    // volume and pause state under ER2's control.
    internal sealed class FlightAudio
    {
        private AudioListener original, flight;
        private bool transferred;
        internal bool Active => transferred && flight && flight.isActiveAndEnabled &&
            original && !original.enabled && original.gameObject.activeInHierarchy;

        // Check only at view entry and release. The listener need not be on
        // the tagged camera (for example, when looking through a sight).
        private static int ActiveListeners(out AudioListener listener)
        {
            listener = null;
            int count = 0;
            var candidates = Object.FindObjectsOfType(Il2CppType.Of<AudioListener>(), false);
            foreach (var item in candidates)
            {
                var current = item.TryCast<AudioListener>();
                if (!current || !current.isActiveAndEnabled) continue;
                listener = current;
                ++count;
            }
            return count;
        }

        internal void Prepare(GameObject root)
        {
            if (!Plugin.SpatialAudio) return;
            try
            {
                int count = ActiveListeners(out var current);
                if (count != 1)
                {
                    Plugin.Warn($"Shell audio skipped. Found {count} active game listeners.");
                    return;
                }
                // FlightView creates the camera on an inactive object. A new
                // listener defaults to enabled, so disarm it before activation.
                flight = root.AddComponent<AudioListener>();
                flight.enabled = false;
                original = current;
            }
            catch (Exception e)
            {
                Reset();
                Plugin.Report("Shell audio setup", e);
            }
        }

        // Called after the camera has its real pose. The listener shares that
        // transform through round switches, trailing impacts and the pullback.
        internal void Tick()
        {
            if (flight is null) return;
            try
            {
                if (!Plugin.SpatialAudio || !flight || !original || !original.gameObject.activeInHierarchy)
                {
                    Reset();
                    return;
                }
                if (transferred)
                {
                    // Yield if ER2 takes the listener back. Never fight it on
                    // every frame or interrupt the remaining visual flight.
                    if (original.enabled || !flight.isActiveAndEnabled)
                    {
                        Reset();
                        Plugin.Warn("Shell audio released after a listener change.");
                    }
                    return;
                }
                if (!original.isActiveAndEnabled) { Reset(); return; }
                transferred = true;
                original.enabled = false;
                flight.enabled = true;
                if (!flight.isActiveAndEnabled)
                    throw new InvalidOperationException("Flight listener did not activate.");
                Plugin.Info($"Shell audio following flight view. Game listener #{original.GetInstanceID()}.");
            }
            catch (Exception e)
            {
                Reset();
                Plugin.Report("Shell audio transfer", e);
            }
        }

        internal void Reset()
        {
            if (flight is null && !transferred) return;
            try { if (flight) flight.enabled = false; }
            catch (Exception e) { Plugin.Report("Flight listener shutdown", e); }
            try
            {
                if (!transferred || !original || original.enabled) return;
                // A newly active camera may already have taken over. Do not
                // enable another live listener in that case. Restore inactive
                // objects' enabled flag so they still work when reactivated.
                if (original.gameObject.activeInHierarchy)
                {
                    try
                    {
                        if (ActiveListeners(out _) > 0)
                        {
                            Plugin.Info("Shell audio yielded to a replacement game listener.");
                            return;
                        }
                    }
                    catch (Exception e) { Plugin.Report("Game listener check", e); }
                }
                original.enabled = true;
                Plugin.Info("Shell audio returned to the game.");
            }
            catch (Exception e) { Plugin.Report("Game listener restore", e); }
            finally
            {
                transferred = false;
                original = flight = null;
            }
        }
    }
}
