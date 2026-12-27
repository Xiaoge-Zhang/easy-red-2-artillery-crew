using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // Listener-relative sound for the round in view. Never attach anything to
    // pooled projectiles or play another copy for the rest of a salvo.
    internal sealed class FlightSounds
    {
        private const int SampleRate = 22050;
        private readonly Voice wind = new(), flyby = new(), dive = new();
        private AudioClip whistle;
        private float[] samples;
        private GameObject owner;
        private bool failed, whistleFailed;
        private float airspeed, descent, effectsVolume, launchWindow;

        internal void Tick(GameObject root, float speed, float verticalSpeed, float dt, bool launch,
            bool navalSalvo = false)
        {
            try
            {
                if (!root) { Reset(); return; }
                if (owner != root)
                {
                    Reset();
                    owner = root;
                    // ER2 applies FX gain per source. The listener already
                    // applies master volume. Entering settings ends the view.
                    float gain = SavableData.Settings?.system?.fxsVolume ?? 1f;
                    effectsVolume = float.IsFinite(gain) ? Math.Clamp(gain, 0, 1) : 0f;
                }
                if (failed || effectsVolume <= 0f) return;

                AudioClip broadside = null, navalLoop = null;
                bool naval = navalSalvo && NavalAudio.TryGet(out broadside, out navalLoop);
                // Tolerate a few frames of async loading on the first shot.
                // Never introduce a late flyby during the middle of a flight.
                if (launch)
                {
                    launchWindow = naval ? 0f : .18f;
                    // One report for the lead shell, including both passing
                    // rounds. Neither the loop nor a resized view replays it.
                    if (naval) flyby.Play(root, broadside, effectsVolume * .388f, 1f, 1f, false);
                }
                if (launchWindow > 0)
                {
                    var pass = FlightClips.NextFlyby();
                    if (pass)
                    {
                        launchWindow = 0;
                        flyby.Play(root, pass, effectsVolume * .36f, 1f, 1f, false);
                    }
                    else
                    {
                        launchWindow -= Math.Max(dt, 0);
                        if (launchWindow <= 0)
                            Plugin.Info("Skipped shell flyby. No clip ready at launch.");
                    }
                }
                // Smooth small variations in the measured velocity. Even a
                // shallow naval shot should whistle once it starts descending.
                if (!float.IsFinite(speed) || !float.IsFinite(verticalSpeed)) speed = verticalSpeed = 0;
                float blend = 1 - MathF.Exp(-7 * Math.Clamp(dt, 0, 0.05f));
                float moving = effectsVolume * Math.Clamp(speed / 45f, 0, 1);
                airspeed += (Math.Clamp(speed / 600f, 0, 1) - airspeed) * blend;
                descent += (Math.Clamp((-verticalSpeed - 1) / 18f, 0, 1) - descent) * blend;
                // Make space for the whistle during the dive. Missing native
                // assets leave the battlefield audible, without a noise loop.
                if (naval)
                {
                    // The mixer flight fader moved from 64 to 102 (+4.05 dB).
                    // Keep the whistle independent and follow the actual arc.
                    const float flightGain = .154f * (102f / 64f);
                    float levelInAir = flightGain * (.72f + .20f * airspeed) * (1f - .24f * descent);
                    wind.Play(root, navalLoop, moving * levelInAir, .985f + .025f * airspeed, blend, true);
                }
                else
                    wind.Play(root, FlightClips.Wind, moving * (.18f + .16f * airspeed) * (1f - .40f * descent),
                        .87f + .37f * airspeed, blend, true);
                float level = moving * .115f * descent;
                if (!whistle && !whistleFailed && level >= .0001f)
                {
                    try
                    {
                        samples ??= SynthesizeWhistle();
                        whistle = AudioClip.Create("Shell whistle", samples.Length, 1, SampleRate, false);
                        if (!whistle || !whistle.SetData(samples, 0))
                            throw new InvalidOperationException("Could not load shell whistle samples.");
                    }
                    catch (Exception e)
                    {
                        whistleFailed = true;
                        ReleaseWhistle();
                        Plugin.Report("Shell whistle creation", e);
                    }
                }
                dive.Play(root, whistle, level, 1.18f - .40f * descent, blend, true);
            }
            catch (Exception e)
            {
                // A failed audio backend must not interrupt the camera.
                failed = true;
                Plugin.Report("Shell flight sound", e);
            }
        }

        internal void Reset()
        {
            if (owner is null) return;
            flyby.Clear();
            wind.Clear();
            dive.Clear();
            ReleaseWhistle();
            owner = null;
            failed = whistleFailed = false;
            airspeed = descent = launchWindow = 0;
        }

        private void ReleaseWhistle()
        {
            // Only the procedural whistle belongs to us.
            try { if (whistle) Object.Destroy(whistle); }
            catch (Exception e) { Plugin.Report("Shell whistle cleanup", e); }
            whistle = null;
        }

        private sealed class Voice
        {
            private AudioSource source;
            private float volume;
            private bool unavailable;

            internal void Play(GameObject root, AudioClip clip, float target, float pitch, float blend, bool loop)
            {
                if (unavailable || !clip || (target < .0001f && source is null)) return;
                try
                {
                    bool start = source is null;
                    if (start)
                    {
                        source = root.AddComponent<AudioSource>();
                        source.playOnAwake = false;
                        source.loop = loop;
                        source.spatialBlend = 0;
                        source.dopplerLevel = 0;
                        source.clip = clip;
                    }
                    volume += (target - volume) * blend;
                    source.pitch = pitch;
                    source.volume = volume;
                    if (start) source.Play();
                }
                catch (Exception e)
                {
                    Clear();
                    unavailable = true;
                    Plugin.Report("Shell voice playback", e);
                }
            }

            internal void Clear()
            {
                try { if (source) { source.Stop(); Object.Destroy(source); } }
                catch (Exception e) { Plugin.Report("Shell source cleanup", e); }
                source = null;
                unavailable = false;
                volume = 0;
            }
        }

        // Preserve the original descent whistle and its loop seam.
        private static float[] SynthesizeWhistle()
        {
            const int overlap = 1024;
            var samples = new float[SampleRate * 2];
            var random = new System.Random(371);
            float low = 0, mid = 0, high = 0, drift = 0, phase = 0;
            for (int i = 0; i < samples.Length + overlap; ++i)
            {
                float noise = (float)random.NextDouble() * 2 - 1;
                low += 0.021f * (noise - low);
                mid += 0.12f * (noise - mid);
                high += 0.56f * (noise - high);
                float value = mid - low + 0.18f * (high - mid);
                drift += 0.003f * (noise - drift);
                phase += 2 * MathF.PI * (1020 + 800 * drift) / SampleRate;
                if (phase >= 2 * MathF.PI) phase -= 2 * MathF.PI;
                value += 0.61f * MathF.Sin(phase) + 0.12f * MathF.Sin(2 * phase);
                if (i < samples.Length) samples[i] = value;
                else
                {
                    int j = i - samples.Length;
                    samples[j] = value + (samples[j] - value) * (j / (float)overlap);
                }
            }
            float peak = 0;
            foreach (float value in samples) peak = Math.Max(peak, Math.Abs(value));
            for (int i = 0; i < samples.Length; ++i) samples[i] *= 0.9f / peak;
            return samples;
        }
    }
}
