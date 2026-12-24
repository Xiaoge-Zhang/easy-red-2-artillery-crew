using System;
using BepInEx.Configuration;
using UnityEngine;

namespace ER2Artillery
{
    internal enum BindAction { Mode, Up, Down, Left, Right, Fine, Sight, Fire, AlternateFire, Camera, Mark, MapAim, ExitCamera }

    // None is a live reference to the game's binding (or our factory default).
    // Overrides never change the game's KeyboardBinding or invent GameInput IDs.
    internal static class Bindings
    {
        private static readonly string[] Labels =
        {
            "Keyboard aiming", "Raise barrel", "Lower barrel", "Traverse left", "Traverse right",
            "Fine aim (hold)", "Toggle sights", "Fire", "Alternate fire", "Shell camera", "Mark / clear target",
            "Aim on map (hold)", "Exit shell camera"
        };
        private static readonly KeyCode[] Defaults =
        {
            KeyCode.F7, KeyCode.W, KeyCode.S, KeyCode.A, KeyCode.D, KeyCode.LeftControl,
            KeyCode.LeftShift, KeyCode.Mouse0, KeyCode.Space, KeyCode.F8, KeyCode.T, KeyCode.LeftAlt, KeyCode.B
        };
        private static readonly ConfigEntry<KeyCode>[] Overrides = new ConfigEntry<KeyCode>[Labels.Length];
        private static readonly KeyCode[] Keys = (KeyCode[])Enum.GetValues(typeof(KeyCode));
        internal static int Count => Labels.Length;
        internal static string Label(int i) => Labels[i];

        internal static void Bind(ConfigFile config)
        {
            for (int i = 0; i < Count; ++i)
            {
                Overrides[i] = config.Bind("Artillery bindings", ((BindAction)i).ToString(), KeyCode.None,
                    Labels[i] + ". None follows " + (Inherited((BindAction)i) ? "your ER2 binding." :
                    "the default (" + Defaults[i] + ")."));
            }
        }

        private static bool Inherited(BindAction action) =>
            action is BindAction.Up or BindAction.Down or BindAction.Left or BindAction.Right or BindAction.Fire;

        private static KeyboardBinding GameKeys => SavableData.Settings?.controls?.keyboardBinding;
        internal static bool Custom(BindAction action) => Overrides[(int)action].Value != KeyCode.None;

        private static KeyCode Resolve(BindAction action)
        {
            int i = (int)action;
            KeyCode key = Overrides[i].Value;
            if (key != KeyCode.None) return key;
            if (!Inherited(action)) return Defaults[i];
            var game = GameKeys;
            if (game == null) return Defaults[i];
            return action switch
            {
                BindAction.Up => game.forward, BindAction.Down => game.backward,
                BindAction.Left => game.left, BindAction.Right => game.right,
                BindAction.Fire => game.fire, _ => Defaults[i]
            };
        }

        // A game-side rebind or a single-row reset can create a collision
        // after validation. Resolve it consistently, without firing and aiming
        // on the same press. Inherited Fire wins, then inherited movement.
        private static int Priority(BindAction action)
        {
            if (Inherited(action) && !Custom(action)) return action == BindAction.Fire ? 0 : 1;
            return (Custom(action) ? 10 : 30) + (int)action;
        }

        private static bool Owns(BindAction action, KeyCode key)
        {
            var game = GameKeys;
            if (game != null && (key == game.openMap || key == game.pause || key == game.back ||
                                 key == game.chat || key == game.enable_hud || key == game.enable_on_screen_controls)) return false;
            if (action == BindAction.Mark) return key != KeyCode.Mouse0 && key != KeyCode.Mouse2;
            if (game != null && key == game.switchFPS_TPS) return false;
            if (action == BindAction.MapAim &&
                (key is KeyCode.Mouse0 or KeyCode.Mouse2 || key == Resolve(BindAction.Mark))) return false;
            int priority = Priority(action);
            if (priority == 0) return true;
            if (game != null && (key == game.interact || key == game.reload || key == game.inventory ||
                key == game.seatLeft || key == game.seatRight || key == game.weaponUp ||
                key == game.weaponDown || key == game.switchGun)) return false;
            for (int i = 0; i < Count; ++i)
            {
                var other = (BindAction)i;
                if (other == BindAction.Mark || other == action) continue;
                int rank = Priority(other);
                if ((rank < priority || (rank == priority && i < (int)action)) && Resolve(other) == key)
                    return false;
            }
            return true;
        }

        internal static bool Held(BindAction action)
        {
            var key = Resolve(action);
            return key != KeyCode.None && Input.GetKey(key) && Owns(action, key);
        }

        internal static bool Down(BindAction action)
        {
            var key = Resolve(action);
            return key != KeyCode.None && Input.GetKeyDown(key) && Owns(action, key);
        }

        internal static bool NativeFireHeld()
        {
            var key = GameKeys?.fire ?? KeyCode.Mouse0;
            return key != KeyCode.None && Input.GetKey(key);
        }

        internal static KeyCode ActiveKey(BindAction action)
        {
            var key = Resolve(action);
            return key != KeyCode.None && Owns(action, key) ? key : KeyCode.None;
        }

        internal static KeyCode MarkerViewKey()
        {
            var key = ActiveKey(BindAction.Mark);
            return GameKeys?.switchFPS_TPS == key ? key : KeyCode.None;
        }

        internal static bool SharesExitKey(GameInput action, KeyCode key)
        {
            var game = GameKeys;
            if (game == null || key == KeyCode.None) return false;
            return action switch
            {
                GameInput.UseBandages => key == game.useBandages,
                GameInput.PushToTalkVicinity => key == game.ptt_vicinity,
                GameInput.PushToTalkRadio => key == game.ptt_radio,
                _ => false
            };
        }

        internal static string KeyName(BindAction action)
        {
            var key = Resolve(action);
            return key switch
            {
                KeyCode.None => "Unbound",
                KeyCode.LeftShift => "L Shift", KeyCode.RightShift => "R Shift",
                KeyCode.LeftControl => "L Ctrl", KeyCode.RightControl => "R Ctrl",
                KeyCode.LeftAlt => "L Alt", KeyCode.RightAlt => "R Alt",
                KeyCode.Mouse0 => "LMB", KeyCode.Mouse1 => "RMB", KeyCode.Mouse2 => "MMB",
                >= KeyCode.Mouse3 and <= KeyCode.Mouse6 => "Mouse " + (1 + (int)key - (int)KeyCode.Mouse0),
                >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => ((int)key - (int)KeyCode.Alpha0).ToString(),
                >= KeyCode.Keypad0 and <= KeyCode.Keypad9 => "Num " + ((int)key - (int)KeyCode.Keypad0),
                _ => key.ToString()
            };
        }

        internal static string Display(int index)
        {
            var action = (BindAction)index;
            return KeyName(action) + (Inherited(action) && !Custom(action) ? " (game)" : "");
        }

        internal static KeyCode CaptureKey()
        {
            foreach (var key in Keys)
                if (key > KeyCode.None && key <= KeyCode.Mouse6 && Input.GetKeyDown(key)) return key;
            return KeyCode.None;
        }

        private static string Clash(int index, KeyCode key)
        {
            if (key == KeyCode.None) return "Unbound in game";
            var action = (BindAction)index;
            var game = GameKeys;
            if (game != null)
            {
                if (key == game.openMap) return "Used by map";
                if (key == game.pause || key == game.back) return "Used by menu";
                if (key == game.chat) return "Used by chat";
                if (key == game.enable_on_screen_controls || key == game.enable_hud) return "Used by HUD";
                if (action != BindAction.Mark && key == game.switchFPS_TPS) return "Used by camera view";
            }
            if (action is BindAction.Mark or BindAction.MapAim)
            {
                if (key is KeyCode.Mouse0 or KeyCode.Mouse2) return "Used by map drag";
                if (action == BindAction.Mark)
                    return key == Resolve(BindAction.MapAim) ? "Used by map aim" : null;
                if (key == Resolve(BindAction.Mark)) return "Used by marker";
            }
            for (int n = 0; n < Count; n++)
                if (n != index && (BindAction)n != BindAction.Mark && Resolve((BindAction)n) == key)
                    return "Also " + Labels[n];
            if (game == null) return null;
            if (key == game.reload) return "Used by reload";
            if (key == game.interact) return "Used by interact";
            if (key == game.seatLeft || key == game.seatRight) return "Used by seat switch";
            if (key == game.weaponUp || key == game.weaponDown || key == game.switchGun)
                return "Used by weapon switch";
            if (key == game.inventory) return "Used by inventory";
            return null;
        }

        internal static string Conflict(int index) => Clash(index, Resolve((BindAction)index));
        internal static bool TryAssign(int index, KeyCode key, out string error)
        {
            error = null;
            if (index < 0 || index >= Count || key <= KeyCode.None || key > KeyCode.Mouse6 ||
                key == KeyCode.Escape || key == KeyCode.Backspace)
                error = "Choose a different key";
            else error = Clash(index, key);
            if (error != null) return false;
            Overrides[index].Value = key;
            return true;
        }
        internal static void Restore(int index) => Overrides[index].Value = KeyCode.None;
        internal static void RestoreAll()
        {
            for (int i = 0; i < Count; ++i) Restore(i);
        }
    }
}
