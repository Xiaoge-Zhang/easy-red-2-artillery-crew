using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // Borrow clips from the existing game's bundles. No prefab is instantiated
    // or pooled, and only ER2 may unload or destroy these assets.
    internal static class FlightClips
    {
        private const string Vehicles = "er2vehicles", Sounds = "er2sounds";
        private static readonly AudioClip[] passes = new AudioClip[3];
        private static AudioClip wind;
        private static int generation, cursor;
        private static bool passesRequested, windRequested;
        private static float retryAt;

        internal static AudioClip Wind => Ready(wind) ? wind : null;
        private static bool Ready(AudioClip clip) => clip && clip.loadState == AudioDataLoadState.Loaded;
        private static bool Accept(AudioClip clip, string expected)
        {
            if (!clip || !string.Equals(clip.name, expected, StringComparison.OrdinalIgnoreCase))
                return false;
            if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
            return clip.loadState is AudioDataLoadState.Loading or AudioDataLoadState.Loaded;
        }

        internal static AudioClip NextFlyby()
        {
            for (int i = 0; i < passes.Length; i++)
            {
                var clip = passes[cursor];
                cursor = (cursor + 1) % passes.Length;
                if (Ready(clip))
                {
                    Plugin.Info($"Shell camera launch: {clip.name}, airflow ready={Ready(wind)}.");
                    return clip;
                }
            }
            return null;
        }

        internal static void Prepare()
        {
            if (passesRequested && windRequested) return;
            try
            {
                if (Time.realtimeSinceStartup < retryAt) return;
                retryAt = Time.realtimeSinceStartup + 1f;
                var battle = BattleManager.instance;
                if (!battle) return;
                if (!passesRequested)
                {
                    passesRequested = true;
                    for (int i = 0; i < passes.Length; i++)
                    {
                        int slot = i;
                        string name = $"Flyby_Shell_{slot + 1}";
                        Request(battle, name, Sounds, obj =>
                        {
                            var clip = obj ? obj.TryCast<AudioClip>() : null;
                            if (Accept(clip, name))
                                passes[slot] = clip;
                            else Plugin.Warn($"Shell flyby unavailable: {name}.");
                        });
                    }
                }
                // Do not load the entire vehicle bundle just to obtain an
                // effect. Wait for ER2's normal vehicle setup in this battle.
                if (!windRequested && ItemsDatabase.IsAssetBundleLoaded(Vehicles))
                {
                    windRequested = true;
                    RequestGlider(battle, "Horsa");
                }
            }
            catch (Exception e) { Plugin.Report("Shell audio preload", e); }
        }

        private static void RequestGlider(BattleManager battle, string name)
        {
            string key = "assets/er2 assets/prefabs/vehicles/planes/" + name.ToLowerInvariant() + ".prefab";
            Request(battle, key, Vehicles, obj =>
            {
                var prefab = obj ? obj.TryCast<GameObject>() : null;
                var glider = prefab ? prefab.GetComponent<Glider>() : null;
                var clip = glider ? glider.engine_move : null;
                if (Accept(clip, "dsf_wind_sound"))
                {
                    wind = clip;
                    Plugin.Info($"Shell camera airflow: {clip.name} ({name}).");
                }
                else if (name == "Horsa") RequestGlider(battle, "DFS 230");
                else Plugin.Warn("Glider airflow unavailable. Keeping battlefield audio and shell whistle.");
            });
        }

        private static void Request(BattleManager battle, string name, string bundle, Action<Object> receive)
        {
            int token = generation;
            try
            {
                Il2CppSystem.Action<Object> complete = (Action<Object>)(obj =>
                {
                    try
                    {
                        if (token == generation && battle && Plugin.InBattle && battle == BattleManager.instance)
                            receive(obj);
                    }
                    catch (Exception e) { Plugin.Report("Shell asset " + name, e); }
                });
                battle.StartCoroutine(ItemsDatabase.LoadAsync(name, bundle, false, complete, null));
            }
            catch (Exception e) { Plugin.Report("Shell asset request " + name, e); }
        }

        internal static void Reset()
        {
            ++generation;
            wind = null;
            Array.Clear(passes, 0, passes.Length);
            passesRequested = windRequested = false;
            retryAt = 0;
            cursor = 0;
        }
    }
}
