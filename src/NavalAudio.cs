using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // The two original effects are embedded in the plugin. Impact sounds
    // belong to the game and never pass through this loader.
    internal static class NavalAudio
    {
        private const int Rate = 24000, Channels = 2;
        private static AudioClip broadside, flight;
        private static bool failed;

        internal static bool TryGet(out AudioClip launch, out AudioClip loop)
        {
            if (!failed && (!broadside || !flight))
            {
                Reset();
                try
                {
                    broadside = Load("NavalLaunch", "Naval broadside", 79200);
                    flight = Load("NavalFlight", "Naval shell flight", 219120);
                    Plugin.Info("Naval shell audio ready. Using game explosions.");
                }
                catch (Exception e)
                {
                    Reset();
                    failed = true;
                    Plugin.Report("Naval audio unavailable, using ordinary shell audio", e);
                }
            }
            launch = broadside;
            loop = flight;
            return !failed && launch && loop;
        }

        private static AudioClip Load(string key, string name, int frames)
        {
            // Stereo little-endian 16-bit PCM, interleaved. Unity's length
            // argument counts frames per channel, SetData takes both channels.
            using var source = typeof(NavalAudio).Assembly.GetManifestResourceStream("ER2Artillery." + key + ".pcm");
            if (source == null || source.Length != frames * Channels * 2L)
                throw new InvalidOperationException("Missing or incomplete naval audio: " + key);
            var pcm = new byte[frames * Channels * 2];
            for (int pos = 0; pos < pcm.Length;)
            {
                int read = source.Read(pcm, pos, pcm.Length - pos);
                if (read == 0) throw new InvalidOperationException("Short audio read: " + key);
                pos += read;
            }
            var samples = new float[frames * Channels];
            for (int i = 0, j = 0; i < samples.Length; i++, j += 2)
                samples[i] = (short)(pcm[j] | pcm[j + 1] << 8) / 32768f;
            var clip = AudioClip.Create(name, frames, Channels, Rate, false);
            try
            {
                if (!clip || !clip.SetData(samples, 0))
                    throw new InvalidOperationException("Could not load " + name);
                return clip;
            }
            catch
            {
                if (clip) Object.Destroy(clip);
                throw;
            }
        }

        internal static void Reset()
        {
            Release(ref broadside);
            Release(ref flight);
            failed = false;
        }

        private static void Release(ref AudioClip owned)
        {
            try { if (owned) Object.Destroy(owned); }
            catch (Exception e) { Plugin.Report("Naval audio cleanup", e); }
            owned = null;
        }
    }
}
