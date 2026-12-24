using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static ER2Artillery.TargetMarker;

namespace ER2Artillery
{
    // Use ER2's own control widgets on both the gun and the flight canvas.
    // Keep the text overlay as a fallback while UI resources are loading.
    internal static partial class GunnerHints
    {
        private enum View { None, Carried, Mounted, Keyboard, Flight }
        private static readonly List<Hint> hints = new();
        private static readonly KeyCode[] keys = new KeyCode[Bindings.Count];
        private static View current;
        private static bool mounted, carried, mortar, follow, layoutDirty;
        private static int width, height;
        private static float refresh;

        internal static bool Visible
        {
            get
            {
                var system = SavableData.Settings?.system;
                return system != null && system.enableGUI && system.OnScreenControlsEnabled;
            }
        }

        internal static void Reset()
        {
            mounted = carried = mortar = false;
            current = View.None;
            hints.Clear();
            NativeHints.Reset();
        }

        private static bool Unobstructed => Plugin.InBattle && !Plugin.Paused &&
            !MiniMapGUI.MiniMapOpened && Application.isFocused && !ArtillerySettings.Capturing &&
            !PlayerGUI.IsChatOpen && !ResourcesManager.UsingTextBoxGUI();

        internal static void Tick()
        {
            if (!AimControls.Scoped) Plugin.Marker.RestoreScopeStyle();
            FindOperator();
            bool flight = RoundCamera.Active;
            if (!(flight ? Unobstructed : mounted || carried) || !Visible)
            {
                NativeHints.Hide();
                return;
            }
            bool changed = Refresh(flight ? View.Flight : OperatorView);
            try { NativeHints.Show(changed, flight); }
            catch (Exception e)
            {
                NativeHints.Fallback();
                Plugin.Report("Native control reminders", e);
            }
        }

        private static View OperatorView => carried ? View.Carried :
            Plugin.KeyboardAim ? View.Keyboard : View.Mounted;

        private static void FindOperator()
        {
            mounted = carried = mortar = false;
            if (!Unobstructed) { current = View.None; return; }
            var player = Soldier.CurrentControlledSoldierOrNull();
            if (!player || !player.IsAlive || player.HasSurrended()) return;
            var seat = player.GetCurrentVehicleSeat();
            if (seat == null)
            {
                carried = player.GetHeldGun(0)?.TryCast<KneeMortar>();
                return;
            }
            if (seat.unitSet != player) return;
            var mount = seat.GetSeatVehicle();
            mounted = AimControls.Eligible(seat.connectedTurret?.TryCast<TurretGun>(), mount);
            mortar = mounted && RoundCamera.IsMortarId(mount.name_id);
        }

        private static bool Refresh(View mode)
        {
            bool changed = mode != current || follow != Plugin.FollowEnabled ||
                width != Screen.width || height != Screen.height;
            if (!changed && Time.unscaledTime < refresh) return false;
            refresh = Time.unscaledTime + .5f;
            // The seat can become available before the game's keyboard icons.
            // Retry on the normal refresh, without requiring a toggle or remount.
            if (!changed && !NativeHints.Showing)
            {
                foreach (var hint in hints)
                {
                    if (Live(hint.first.sprite) && (hint.second == null || Live(hint.second.sprite))) continue;
                    changed = true;
                    break;
                }
            }
            // Inherited movement keys may change outside our settings page.
            for (int i = 0; i < keys.Length; ++i)
            {
                var key = Bindings.ActiveKey((BindAction)i);
                if (keys[i] == key) continue;
                keys[i] = key;
                changed = true;
            }
            if (changed) Build(mode);
            layoutDirty = true;
            return changed;
        }

        internal static void Draw()
        {
            if (Event.current.type != EventType.Repaint || !Unobstructed) return;
            bool flight = RoundCamera.Active;
            if (!flight && !mounted && !carried) return;
            var system = SavableData.Settings?.system;
            if (system == null) return;
            int depth = GUI.depth;
            Color old = GUI.color, content = GUI.contentColor;
            try
            {
                if (flight) GUI.depth = -32000;
                float scale = Math.Clamp(Screen.height / 1080f, .75f, 3f);
                // A reticle is a sight element, independent of the F2 prompts.
                if (!flight && mortar && (system.enableGUI || system.enableCrossHairWithDisabledGUI) &&
                    PlayerController.currentController && PlayerController.currentController.IsAiming)
                    Crosshair(scale);
                if (!Visible) { current = View.None; return; }
                if (NativeHints.Showing) return;
                Refresh(flight ? View.Flight : OperatorView);
                if (layoutDirty) { Layout(scale); layoutDirty = false; }
                foreach (var hint in hints) hint.Draw();
            }
            finally { GUI.depth = depth; GUI.color = old; GUI.contentColor = content; }
        }

        private static void Crosshair(float scale)
        {
            float x = Screen.width * .5f, y = Screen.height * .5f;
            float gap = MathF.Round(2 * scale), end = MathF.Round(7 * scale);
            float half = Math.Max(1f, MathF.Round(scale)) * .5f;
            var white = Texture2D.whiteTexture;
            // Short arms with a clear centre. The dark edge stays legible in sky.
            for (int edge = 1; edge >= 0; --edge)
            {
                GUI.color = edge == 1 ? new Color(0, 0, 0, .7f) : Color.white;
                float h = half + edge, length = end - gap + 2 * edge;
                GUI.DrawTexture(new Rect(x - h, y - end - edge, 2 * h, length), white);
                GUI.DrawTexture(new Rect(x - h, y + gap - edge, 2 * h, length), white);
                GUI.DrawTexture(new Rect(x - end - edge, y - h, length, 2 * h), white);
                GUI.DrawTexture(new Rect(x + gap - edge, y - h, length, 2 * h), white);
            }
        }

        private static void Build(View mode)
        {
            hints.Clear();
            current = mode;
            width = Screen.width;
            height = Screen.height;
            follow = Plugin.FollowEnabled;
            KeyboardIconMap icons = null;
            try { icons = GamepadsAPI.GetGamepad(0)?.TryGetInputIconMap()?.TryCast<KeyboardIconMap>(); }
            catch (Exception e) { Plugin.Report("Key icons", e); }
            void Add(string label, BindAction key, BindAction? second = null)
            {
                var first = Key.Create(icons, key);
                var other = second.HasValue ? Key.Create(icons, second.Value) : null;
                if (first != null || other != null)
                    hints.Add(new Hint(label, first ?? other, first == null ? null : other));
            }
            if (mode == View.Flight) Add("Exit shell camera", BindAction.ExitCamera);
            if (mode == View.Keyboard)
            {
                Add("Elevation", BindAction.Up, BindAction.Down);
                Add("Traverse", BindAction.Left, BindAction.Right);
                Add("Fine aim", BindAction.Fine);
                Add("Sights", BindAction.Sight);
                Add("Fire", BindAction.Fire, BindAction.AlternateFire);
            }
            if (mode is View.Keyboard or View.Mounted)
                Add(mode == View.Keyboard ? "Mouse aim" : "Keyboard aim", BindAction.Mode);
            Add(follow ? "Disable shell camera" : "Enable shell camera", BindAction.Camera);
        }

        private static void Layout(float scale)
        {
            var template = ButtonTemplate();
            var action = template?.action_text;
            var key = template?.icon_text;
            if (!Live(action)) action = null;
            if (!Live(key)) key = null;
            float gap = 20f * scale, step = 32f * scale;
            float available = width * .84f;
            float baseline = height * .88f;
            if (action && action.isActiveAndEnabled && current != View.Flight && Live(action.rectTransform))
            {
                var rect = action.rectTransform;
                var screen = RectTransformUtility.WorldToScreenPoint(MapNavigation.CanvasCamera(rect), rect.position);
                if (screen.y >= 0 && screen.y < height * .25f)
                    baseline = Math.Min(baseline, height - screen.y - 38f * scale);
            }
            foreach (var h in hints)
                step = Math.Max(step, h.Measure(action, key, scale) + 8f * scale);
            // Wrap whole commands on narrower displays. Keep the bottom row
            // above the stock prompts and leave the centre of the sight clear.
            for (int end = hints.Count; end > 0; baseline -= step)
            {
                int start = end - 1;
                float row = hints[start].Width;
                while (start > 0 && row + gap + hints[start - 1].Width <= available)
                    row += gap + hints[--start].Width;
                float left = (width - row) * .5f;
                for (int i = start; i < end; ++i)
                {
                    hints[i].Centre = new Vector2(left, baseline);
                    left += hints[i].Width + gap;
                }
                end = start;
            }
        }

        private sealed class Hint
        {
            private readonly Caption caption = new();
            internal readonly Key first, second;
            internal readonly string label;
            private float labelWidth, gap;
            internal Vector2 Centre;
            internal float Width;
            internal Hint(string text, Key a, Key b) { label = text; first = a; second = b; }
            internal float Measure(Text action, Text key, float scale)
            {
                Vector2 size = caption.Measure(label, action, scale);
                labelWidth = size.x;
                gap = 5f * scale;
                float h = Math.Max(size.y * 1.15f, 21f * scale);
                Width = first.Measure(key, action, scale, h) + gap + labelWidth;
                if (second != null) Width += second.Measure(key, action, scale, h) + gap * .5f;
                return h;
            }
            internal void Draw()
            {
                first.Draw(Centre.x, Centre.y);
                second?.Draw(Centre.x + first.Width + gap * .5f, Centre.y);
                GUI.contentColor = Color.white;
                caption.Paint(Centre.x + Width - labelWidth * .5f, Centre.y);
            }
        }

        private sealed class Key
        {
            private readonly Caption caption = new();
            internal BindAction action;
            internal Sprite sprite;
            internal string keyText;
            private Texture2D texture;
            private Rect uv;
            private string name, fallback;
            private Color ink;
            private float aspect, height;
            internal float Width;
            internal static Key Create(KeyboardIconMap map, BindAction action)
            {
                var code = keys[(int)action];
                if (code == KeyCode.None) return null;
                string fallback = "[" + Bindings.KeyName(action) + "]";
                var result = new Key { action = action, name = fallback, fallback = fallback };
                if (!Live(map)) return result;
                try
                {
                    var sprite = KeyboardButtonManager.GetKeyboardButonIcon(map, code, out string keyName);
                    if (!Live(sprite)) return result;
                    result.sprite = sprite;
                    result.keyText = keyName;
                    var sheet = sprite.texture;
                    if (!Live(sheet) || sheet.width <= 0 || sheet.height <= 0) return result;
                    Rect r = sprite.textureRect;
                    if (r.width <= 0 || r.height <= 0) return result;
                    result.uv = new Rect(r.x / sheet.width, r.y / sheet.height, r.width / sheet.width, r.height / sheet.height);
                    result.aspect = r.width / r.height;
                    result.texture = sheet;
                    result.name = keyName;
                }
                catch (Exception e) { Plugin.Report("Keyboard button", e); }
                return result;
            }
            internal float Measure(Text source, Text action, float scale, float h)
            {
                height = h;
                if (texture is not null && !Live(texture)) UseText();
                var style = texture && source ? source : action;
                ink = texture && source ? source.color : Color.white;
                float size = string.IsNullOrEmpty(name) ? 0 : caption.Measure(name, style, scale).x;
                Width = texture ? Math.Max(h * aspect, size + 6f * scale) : size;
                return Width;
            }
            private void UseText()
            {
                texture = null;
                name = fallback;
                ink = Color.white;
            }

            private void DrawIcon(Rect area)
            {
                // The installed IL2CPP wrapper for DrawTextureWithTexCoords fails
                // building Internal_DrawTextureArguments. Use Unity's native
                // DrawTexture and clip packed sheets to just this key's sprite.
                if (uv.width == 1f && uv.height == 1f)
                {
                    GUI.DrawTexture(area, texture);
                    return;
                }
                float w = area.width / uv.width, h = area.height / uv.height;
                GUI.BeginClip(area);
                try
                {
                    // Sprite UVs start at bottom left. IMGUI starts at top left.
                    GUI.DrawTexture(new Rect(-uv.x * w, (uv.yMax - 1f) * h, w, h), texture);
                }
                finally { GUI.EndClip(); }
            }

            internal void Draw(float x, float y)
            {
                if (texture is not null)
                {
                    bool drawn = false;
                    try
                    {
                        if (Live(texture))
                        {
                            GUI.color = new Color(1, 1, 1, .85f);
                            DrawIcon(new Rect(x, y - height * .5f, Width, height));
                            drawn = true;
                        }
                    }
                    catch (Il2CppInterop.Runtime.ObjectCollectedException) { }
                    if (!drawn)
                    {
                        UseText();
                        caption.Measure(name, KeyPrompt(), Math.Clamp(Screen.height / 1080f, .75f, 3f));
                        refresh = 0f;
                    }
                }
                GUI.contentColor = ink;
                if (!string.IsNullOrEmpty(name)) caption.Paint(x + Width * .5f, y);
            }
        }
    }
}
