using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ER2Artillery
{
    // A private observation point. Never requests fire or changes objectives.
    internal sealed class TargetMarker
    {
        private Vector3? target;
        private Vector2 pointer, lastMouse, lastLegacy, keyPan;
        private bool onMap, locked, markPressed, mouseAbsolute, resumeCursor;
        private bool ownsCursor, loggedCursor, loggedRelock;
        private int loggedMotion;
        private readonly MapNavigation navigation = new();
        private int lastReading = -1;
        private bool adjustedReading;
        private string range = "";
        private readonly Caption prompt = new Caption();
        private readonly Caption distance = new Caption();
        private readonly Caption scopeDistance = new Caption();
        private readonly Caption correction = new Caption();
        private (bool salvo, int tenths, int along, int across) correctionKey;
        private string correctionText;
        private int nativeScopeFrame = -1;
        private Text styledScope;
        private Color savedScopeColor;
        private Outline scopeOutline;
        private string scopeAmmo, scopeReading, scopeText;
        private Texture2D shell, impactDot;
        private const float IconSize = 44f;
        private static readonly Color Ink = new Color(.04f, .06f, .065f, .9f);

        internal void Reset()
        {
            target = null;
            Suspend();
            navigation.Reset();
            lastReading = -1;
            prompt.Reset();
            distance.Reset();
            scopeDistance.Reset();
            correction.Reset();
            correctionText = null;
            RestoreScopeStyle();
            nativeScopeFrame = -1;
            scopeAmmo = scopeReading = scopeText = null;
            if (Live(shell)) UnityEngine.Object.Destroy(shell);
            if (Live(impactDot)) UnityEngine.Object.Destroy(impactDot);
            shell = null;
            impactDot = null;
        }

        internal void Suspend()
        {
            onMap = locked = markPressed = mouseAbsolute = resumeCursor = false;
            ReleaseCursor();
            navigation.Suspend();
        }

        private void ReleaseCursor()
        {
            // Only claim a previously locked cursor. If ER2 has switched
            // to its own menu cursor in the meantime, leave it alone.
            if (ownsCursor && Cursor.lockState == CursorLockMode.Confined)
                Cursor.lockState = CursorLockMode.Locked;
            ownsCursor = false;
        }

        private void FreeMapCursor()
        {
            // The player controller may relock the mouse in its own Update,
            // after our input pass. Recheck on the ordinary M map only.
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                if (Cursor.lockState != CursorLockMode.Confined) ownsCursor = false;
                return;
            }
            if (ownsCursor && !loggedRelock)
            {
                loggedRelock = true;
                Plugin.Info("Map cursor: restored free movement after game recapture.");
            }
            ownsCursor = true;
            Cursor.lockState = CursorLockMode.Confined;
            if (!loggedCursor)
            {
                loggedCursor = true;
                Plugin.Info($"Map cursor: {Cursor.lockState}, visible={Cursor.visible}.");
            }
        }

        private static bool CanUseMap(MiniMapGUI map)
        {
            return map && map.miniMap && map.miniMap.gameObject.activeInHierarchy
                && map.mode == MiniMapGUI.MiniMapMode.Normal
                && !map.overrideViewRect && !MiniMapGUI.MiniMapOpenWithServerList
                && !PlayerGUI.IsChatOpen && !ResourcesManager.UsingTextBoxGUI();
        }

        internal void Tick()
        {
            try { UpdatePointer(); }
            catch { Suspend(); throw; }
        }

        private void UpdatePointer()
        {
            bool opening = !onMap;
            bool wasLocked = onMap && locked;
            onMap = false;
            if (!Application.isFocused || RoundCamera.Active || !MiniMapGUI.MiniMapOpened) { Suspend(); return; }
            var map = MiniMapGUI.Instance;
            var soldier = Soldier.CurrentControlledSoldierOrNull();
            var keyboard = Keyboard.current;
            if (!soldier || soldier.IsDead || keyboard == null || !CanUseMap(map)) { Suspend(); return; }

            onMap = true;
            if (opening)
            {
                navigation.Begin();
                resumeCursor = true;
            }
            var mouse = Mouse.current;
            keyPan = Vector2.zero;
            if (MapControls.AimingOnMap)
            {
                ReleaseCursor();
                locked = markPressed = false;
                resumeCursor = true;
                return;
            }
            if (mouse == null) ReleaseCursor();
            else FreeMapCursor();
            locked = ownsCursor || Cursor.lockState == CursorLockMode.Locked || mouse == null;
            // Restore only on entry to the ordinary map. Never move the
            // desktop cursor during gun adjustment, in menus or on M close.
            if (resumeCursor)
            {
                resumeCursor = false;
                if (navigation.TryRestoreCursor(map.miniMap, out var saved))
                {
                    pointer = saved;
                    lastMouse = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
                    lastLegacy = mouse != null ? (Vector2)Input.mousePosition : Vector2.zero;
                    mouseAbsolute = mouse != null && Cursor.lockState != CursorLockMode.Locked;
                    if (mouseAbsolute && (lastMouse - saved).sqrMagnitude > .25f)
                    {
                        try { mouse.WarpCursorPosition(saved); }
                        catch (Exception e) { mouseAbsolute = false; Plugin.Report("Map cursor restore", e); }
                    }
                    markPressed = Bindings.Down(BindAction.Mark);
                    return;
                }
            }
            static bool Active(bool pressed, KeyCode key) =>
                pressed || Input.GetKey(key) || Input.GetKeyDown(key);
            var arrows = new Vector2(
                (Active(keyboard.rightArrowKey.isPressed, KeyCode.RightArrow) ? 1 : 0) -
                (Active(keyboard.leftArrowKey.isPressed, KeyCode.LeftArrow) ? 1 : 0),
                (Active(keyboard.upArrowKey.isPressed, KeyCode.UpArrow) ? 1 : 0) -
                (Active(keyboard.downArrowKey.isPressed, KeyCode.DownArrow) ? 1 : 0));
            float dt = Math.Min(Time.unscaledDeltaTime, .05f);
            if (arrows.sqrMagnitude > 0f && (Active(keyboard.shiftKey.isPressed, KeyCode.LeftShift) ||
                Active(false, KeyCode.RightShift)))
            {
                keyPan = arrows * (-Screen.height * .85f * dt);
                arrows = Vector2.zero;
            }
            if (locked)
            {
                // Some devices still provide absolute screen positions while
                // the game owns the cursor. Prefer those to integrating raw
                // counts, which can drift far away under Windows scaling.
                var pos = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
                Vector2 legacy = mouse != null ? (Vector2)Input.mousePosition : Vector2.zero;
                var centre = new Vector2(Screen.width * .5f, Screen.height * .5f);
                bool Usable(Vector2 p) => p.x >= 0 && p.x <= Screen.width && p.y >= 0 &&
                    p.y <= Screen.height && (p - centre).sqrMagnitude > 1f && p.sqrMagnitude > 0;
                if (!wasLocked)
                {
                    var viewport = map.miniMap.parent?.TryCast<RectTransform>();
                    var cam = MapNavigation.CanvasCamera(map.miniMap);
                    pointer = viewport ? RectTransformUtility.WorldToScreenPoint(cam, viewport.position) : centre;
                    if (Usable(legacy) && MapNavigation.InViewport(map.miniMap, legacy, cam))
                    { mouseAbsolute = true; pointer = legacy; }
                    else if (Usable(pos) && MapNavigation.InViewport(map.miniMap, pos, cam))
                    { mouseAbsolute = true; pointer = pos; }
                    else mouseAbsolute = false;
                }
                else if (mouse != null)
                {
                    var delta = mouse.delta.ReadValue();
                    bool changed = (pos - lastMouse).sqrMagnitude > .01f;
                    bool legacyChanged = (legacy - lastLegacy).sqrMagnitude > .01f;
                    // Some backends continue reporting window coordinates in
                    // the legacy API when the Input System reports a warp.
                    if (legacyChanged && Usable(legacy))
                    { mouseAbsolute = true; pointer = legacy; }
                    else if (changed && Usable(pos))
                    { mouseAbsolute = true; pointer = pos; }
                    else if (!changed && !legacyChanged && delta.sqrMagnitude > 0f)
                    {
                        // Ignore the automatic return to the window centre.
                        // A real user can still move through the centre.
                        var proposed = pointer + delta;
                        if ((proposed - centre).sqrMagnitude > 1f)
                        { pointer = proposed; mouseAbsolute = false; }
                    }
                    if (loggedMotion < 4 && (changed || legacyChanged || delta.sqrMagnitude > 0f))
                    {
                        ++loggedMotion;
                        Plugin.Info($"Map motion {Time.frameCount}: legacy {legacy.x:F0},{legacy.y:F0}, input {pos.x:F0},{pos.y:F0}, delta {delta.x:F0},{delta.y:F0}, marker {pointer.x:F0},{pointer.y:F0}.");
                    }
                }
                lastMouse = pos;
                lastLegacy = legacy;
                float speed = Active(keyboard.ctrlKey.isPressed, KeyCode.LeftControl) ||
                    Active(false, KeyCode.RightControl) ? 85f : 480f;
                if (arrows.sqrMagnitude > 0f) mouseAbsolute = false;
                pointer += arrows * (speed * dt);
                pointer.x = Math.Clamp(pointer.x, 0, Screen.width);
                pointer.y = Math.Clamp(pointer.y, 0, Screen.height);
            }
            else { pointer = mouse.position.ReadValue(); mouseAbsolute = true; }

            markPressed = !MapControls.AimingOnMap && Bindings.Down(BindAction.Mark);
        }

        private bool OverTarget(MapProjection projection)
        {
            if (!target.HasValue) return false;
            var icon = projection.Project(target.Value);
            float radius = IconSize * Math.Clamp(Screen.height / 1080f, .85f, 2.5f) * .5f;
            float dx = icon.x - pointer.x, dy = icon.y - pointer.y;
            return dx * dx + dy * dy <= radius * radius && projection.Contains(icon);
        }

        internal void LateTick()
        {
            if (!onMap) return;
            var map = MiniMapGUI.Instance;
            if (!MiniMapGUI.MiniMapOpened || !CanUseMap(map) || RoundCamera.Active ||
                !Application.isFocused || Plugin.Paused) { Suspend(); return; }
            bool aiming = MapControls.AimingOnMap;
            if (!aiming && Mouse.current != null) FreeMapCursor();
            navigation.LateTick(map, pointer, aiming, keyPan);
            // ER2 refreshes this circle from the flat estimate each Update.
            // Move its UI centre in LateUpdate. If the arc leaves the terrain,
            // suppress that frame's flat circle instead of showing a false hit.
            // ER2 sets size and position again on the next stock update.
            if (Plugin.TerrainRange && MapControls.CanAimOnMap && map.aimArea &&
                map.aimArea.gameObject.activeInHierarchy)
            {
                if (AimControls.TryMapImpact(out var centre))
                    map.aimArea.anchoredPosition = map.GetPositionInContainer(centre, false);
                else if (AimControls.MapRange != null) map.aimArea.sizeDelta = Vector2.zero;
            }
            if (aiming || !markPressed) { markPressed = false; return; }
            markPressed = false;
            if (!MapProjection.TryCreate(map, out var projection) ||
                !projection.TryPoint(pointer, out var point))
            {
                Plugin.Notify("Place the pointer on the battlefield map");
                return;
            }
            if (OverTarget(projection))
            {
                target = null;
                Plugin.Notify("Artillery target cleared");
                return;
            }
            point.y = TerrainPrediction.SurfaceHeight(point);
            if (!float.IsFinite(point.y)) { Plugin.Notify("Terrain height unavailable"); return; }
            target = point;
            Plugin.Info($"Private target {point.x:F1}, {point.y:F1}, {point.z:F1}");
        }

        // Sample ER2's own local X/Z basis, then transform through the player icon's
        // actual parent and canvas. This includes north rotation, pan, zoom, canvas
        // scale and aspect ratio. Never assume a centred square terrain or fixed origin.
        private readonly struct MapProjection
        {
            private readonly RectTransform mapRect;
            private readonly Camera uiCamera;
            private readonly Vector3 origin;
            private readonly Vector2 anchor, east, north;
            private const float Step = 128f;

            private MapProjection(MiniMapGUI map, Transform frame, Vector3 player, Vector3 arrow)
            {
                mapRect = map.miniMap;
                uiCamera = MapNavigation.CanvasCamera(mapRect);
                origin = player;
                var local = map.GetPositionInContainer(player, false);
                // If ER2 clamps the player at a map edge, undo the clamp for the basis.
                var shift = local - map.GetPositionInContainer(player, true);
                arrow += frame.TransformVector(new Vector3(shift.x, shift.y, 0f));
                anchor = RectTransformUtility.WorldToScreenPoint(uiCamera, arrow);
                var dx = map.GetPositionInContainer(player + new Vector3(Step, 0f, 0f), false) - local;
                var dz = map.GetPositionInContainer(player + new Vector3(0f, 0f, Step), false) - local;
                east = RectTransformUtility.WorldToScreenPoint(uiCamera,
                    arrow + frame.TransformVector(new Vector3(dx.x, dx.y, 0f))) - anchor;
                north = RectTransformUtility.WorldToScreenPoint(uiCamera,
                    arrow + frame.TransformVector(new Vector3(dz.x, dz.y, 0f))) - anchor;
            }

            private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
            internal static bool TryCreate(MiniMapGUI map, out MapProjection result)
            {
                result = default;
                if (!map || !map.miniMap || !map.playerArrow || !map.playerArrow.parent) return false;
                result = new MapProjection(map, map.playerArrow.parent, map.GetPlayerPosition(),
                    map.playerArrow.position);
                float det = Cross(result.east, result.north);
                return float.IsFinite(det) && Math.Abs(det) > .0001f;
            }

            internal bool Contains(Vector2 screen) =>
                MapNavigation.InViewport(mapRect, screen, uiCamera);

            internal bool TryPoint(Vector2 screen, out Vector3 point)
            {
                point = origin;
                if (!Contains(screen)) return false;
                var d = screen - anchor;
                float units = Step / Cross(east, north);
                point.x += Cross(d, north) * units;
                point.z += Cross(east, d) * units;
                return float.IsFinite(point.x) && float.IsFinite(point.z);
            }

            internal Vector2 Project(Vector3 world) =>
                anchor + (east * (world.x - origin.x) + north * (world.z - origin.z)) / Step;
        }

        // The stock black lettering disappears against earth or shade. Keep
        // ER2's label and remove only our own effect on leaving this sight.
        internal void RestoreScopeStyle()
        {
            if (Live(styledScope) && styledScope.color == Color.white) styledScope.color = savedScopeColor;
            if (Live(scopeOutline)) UnityEngine.Object.Destroy(scopeOutline);
            styledScope = null;
            scopeOutline = null;
        }

        // Retain the game's ammo line, font and placement. The stock distance
        // can be a zeroing setting and is normally capped at 3500 m.
        internal bool SetScopeRange(string ammo, string label)
        {
            var scope = ScopeGUI.instance;
            var text = scope ? scope.scopeDistanceText : null;
            if (!text || !text.isActiveAndEnabled) return false;
            if (styledScope != text)
            {
                RestoreScopeStyle();
                styledScope = text;
                savedScopeColor = text.color;
                if (!text.GetComponent<Shadow>())
                {
                    scopeOutline = text.gameObject.AddComponent<Outline>();
                    if (scopeOutline)
                    {
                        scopeOutline.effectColor = Ink;
                        scopeOutline.effectDistance = new Vector2(1f, -1f);
                    }
                }
            }
            text.color = Color.white;
            if (scopeAmmo != ammo || scopeReading != label)
            {
                scopeAmmo = ammo;
                scopeReading = label;
                scopeText = string.IsNullOrEmpty(ammo) ? label : ammo + "\n" + label;
            }
            text.text = scopeText;
            nativeScopeFrame = Time.frameCount;
            return true;
        }

        // Some sights have no active distance label. This fallback must also
        // work without a map marker, and with the 3D marker preference off.
        internal void DrawScopeRange(string label)
        {
            if (label == null || nativeScopeFrame == Time.frameCount || Event.current.type != EventType.Repaint ||
                MiniMapGUI.MiniMapOpened || RoundCamera.Active || SavableData.Settings?.system?.enableGUI == false) return;
            var hud = PlayerGUI.instance;
            if (!hud) return;
            var style = hud.zeroingText ? hud.zeroingText : hud.weapon_name;
            Color old = GUI.color, oldContent = GUI.contentColor;
            try
            {
                GUI.contentColor = Color.white;
                scopeDistance.Draw(Screen.width * .5f, Screen.height * .77f, label, style,
                    Math.Clamp(Screen.height / 1080f, .85f, 2.5f));
            }
            finally { GUI.color = old; GUI.contentColor = oldContent; }
        }

        internal void Draw()
        {
            if (Event.current.type != EventType.Repaint || RoundCamera.Active) return;
            bool open = MiniMapGUI.MiniMapOpened;
            if (open ? !onMap : !target.HasValue) return;
            var player = Soldier.CurrentControlledSoldierOrNull();
            if (!player || player.IsDead) return;
            var settings = SavableData.Settings?.system;
            if (settings != null && (!settings.enableGUI || (!open && settings.disable3DMarkers))) return;

            float width = Screen.width, height = Screen.height;
            float scale = Math.Clamp(height / 1080f, .85f, 2.5f);
            Color old = GUI.color;
            Color oldContent = GUI.contentColor;
            try
            {
                GUI.contentColor = Color.white;
                var hud = PlayerGUI.instance;
                var zeroing = hud ? hud.zeroingText : null;
                if (!zeroing && hud) zeroing = hud.weapon_name;
                bool aiming = open && MapControls.AimingOnMap;
                bool drawPointer = open && !aiming && (!mouseAbsolute || !Cursor.visible);
                MapProjection projection = default;
                bool showHits = open && ImpactHistory.Count > 0;
                bool projected = open && (aiming || target.HasValue || showHits) &&
                    MapProjection.TryCreate(MiniMapGUI.Instance, out projection);
                if (aiming)
                {
                    var map = MiniMapGUI.Instance;
                    // In terrain mode draw the precise centre at every angle,
                    // including where the game normally hides the circle.
                    bool showCentre = map && (Plugin.TerrainRange || !map.aimArea || !map.aimArea.gameObject.activeInHierarchy);
                    Vector3 impact = default;
                    bool predicted = showCentre && AimControls.TryMapImpact(out impact);
                    if (predicted && projected)
                    {
                        var centre = projection.Project(impact);
                        if (projection.Contains(centre)) MapCursor(centre.x, height - centre.y, scale);
                    }
                    var hint = KeyPrompt();
                    string help = GunnerHints.Visible ? "Aiming    " + AimControls.MapRange + "     " +
                        Bindings.KeyName(BindAction.Fine) + "   Fine     Release " +
                        Bindings.KeyName(BindAction.MapAim) + " to mark" : AimControls.MapRange;
                    if (predicted && Plugin.TerrainRange && target.HasValue)
                    {
                        // Matching ranges alone can leave a shot wide of the pin.
                        var delta = impact - target.Value;
                        float offset = MathF.Sqrt(delta.x * delta.x + delta.z * delta.z);
                        help += $"     Off target   {offset:0.0} m";
                    }
                    if (!string.IsNullOrEmpty(help))
                        prompt.DrawPrompt(help, hint ? hint : zeroing, scale);
                }
                else if (open && GunnerHints.Visible)
                {
                    string action = !target.HasValue ? "Mark" :
                        projected && OverTarget(projection) ? "Clear" : "Move marker";
                    string help = "Wheel   Zoom    Drag / Shift + arrows   Pan    " + Bindings.KeyName(BindAction.Mark) + "   " + action;
                    if (MapControls.CanAimOnMap)
                        help += "    Hold " + Bindings.KeyName(BindAction.MapAim) + "   Aim";
                    var hint = KeyPrompt();
                    prompt.DrawPrompt(help, hint ? hint : zeroing, scale);
                }
                if (drawPointer && !target.HasValue)
                    MapCursor(pointer.x, height - pointer.y, scale * .8f);
                if (target.HasValue)
                    DrawTarget(player, zeroing, scale, open, projection, projected, drawPointer);
                // A direct hit should stay visible even at the centre of the white shell icon.
                if (showHits && projected) DrawImpacts(projection, zeroing, scale, aiming);
            }
            finally { GUI.color = old; GUI.contentColor = oldContent; }
        }

        private void DrawTarget(Soldier player, Text zeroing, float scale, bool open,
            MapProjection projection, bool projected, bool drawPointer)
        {
            float width = Screen.width, height = Screen.height;
            Vector3 point = target.Value;
            float metres = AimControls.MarkerMetres(player, point, out bool adjusted);
            if (!float.IsFinite(metres)) return;
            int reading = (int)Math.Round(adjusted ? metres * 10f : metres);
            if (reading != lastReading || adjusted != adjustedReading)
            {
                range = adjusted ? $"{reading / 10f:0.0} m" : $"{reading} m";
                lastReading = reading;
                adjustedReading = adjusted;
            }

            Vector2 screen;
            string side = "";
            if (open)
            {
                screen = projected ? projection.Project(point) : default;
                bool visible = projected && projection.Contains(screen) && screen.x >= 0f &&
                    screen.y >= 0f && screen.x <= width && screen.y <= height;
                // Avoid painting a second reticle over a newly marked target.
                if (drawPointer && (!visible || Math.Abs(pointer.x - screen.x) > 6 * scale ||
                    Math.Abs(pointer.y - screen.y) > 6 * scale))
                    MapCursor(pointer.x, height - pointer.y, scale * .8f);
                if (!visible) return;
            }
            else
            {
                var cam = ResourcesManager.mainCamera;
                if (!cam) return;
                var p = cam.WorldToScreenPoint(point);
                // A high-elevation gun can put the pin far below the scope.
                // Preserve the horizontal bearing even then. Never mirror a
                // target behind the player onto the centre of the view.
                // Reserve the bottom HUD band for seats, ammunition and
                // both rows of key prompts. Only edge cues can move.
                float mx = 78f * scale, bottom = 215f * scale, top = 155f * scale;
                if (width <= mx * 2 || height <= bottom + top) return;
                if (p.z <= .001f)
                {
                    bool left = cam.transform.InverseTransformPoint(point).x < 0f;
                    p.x = left ? -1f : width + 1f;
                    p.y = height / 2f;
                }
                if (p.x < 0) side = "<  ";
                else if (p.x > width) side = ">  ";
                else if (p.y < 0) side = "v  ";
                else if (p.y > height) side = "^  ";
                if (side.Length != 0)
                {
                    // A clamped edge cue is a direction only, never an aim point.
                    distance.Draw(Math.Clamp(p.x, mx, width - mx),
                        height - Math.Clamp(p.y, bottom, height - top), side + range, zeroing, scale);
                    return;
                }
                screen = new Vector2(p.x, p.y);
            }

            float y = height - screen.y;
            if (!Live(shell)) shell = MakeShell();
            float size = IconSize * scale;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(screen.x - size / 2, y - size / 2, size, size), shell);
            distance.Draw(screen.x, y, range, zeroing, scale, size / 2);
        }

        // Actual hits live in world coordinates. Both the dots and the pointer
        // measurement use the same projection as T, including its map clipping.
        private void DrawImpacts(MapProjection projection, Text style, float scale, bool aiming)
        {
            if (Plugin.ImpactMarkers)
            {
                float radius = 4f * scale;
                GUI.color = new Color(1f, .14f, .10f, .60f);
                for (int i = 0; i < ImpactHistory.Count; ++i)
                {
                    var p = projection.Project(ImpactHistory.Point(i));
                    if (!projection.Contains(p)) continue;
                    if (!Live(impactDot)) impactDot = MakeImpactDot();
                    GUI.DrawTexture(new Rect(p.x - radius, Screen.height - p.y - radius,
                        radius * 2, radius * 2), impactDot);
                }
            }

            bool measure = Plugin.CursorCorrection, directions = Plugin.DirectionalCorrection;
            if (aiming || (!measure && !directions) || keyPan.sqrMagnitude > 0 ||
                !projection.TryPoint(pointer, out var cursor)) return;
            var mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.isPressed || mouse.middleButton.isPressed ||
                Input.GetMouseButton(0) || Input.GetMouseButton(2))) return;

            var centre = ImpactHistory.Center;
            var delta = cursor - centre;
            float metres = MathF.Sqrt(delta.x * delta.x + delta.z * delta.z);
            if (!float.IsFinite(metres)) return;
            int tenths = measure ? (int)Math.Round(metres * 10f) : -1;
            int along = 0, across = 0;
            if (directions)
            {
                // Positive X is right when looking along positive Z. Resolve
                // the requested move relative to the shot rather than map north.
                var axis = centre - ImpactHistory.Origin;
                float length = MathF.Sqrt(axis.x * axis.x + axis.z * axis.z);
                if (float.IsFinite(length) && length > .01f)
                {
                    along = (int)Math.Round((delta.x * axis.x + delta.z * axis.z) / length);
                    across = (int)Math.Round((delta.x * axis.z - delta.z * axis.x) / length);
                }
            }
            if (!measure && along == 0 && across == 0) return;
            var key = (ImpactHistory.IsSalvo, tenths, along, across);
            if (correctionText == null || key != correctionKey)
            {
                correctionKey = key;
                string reference = ImpactHistory.IsSalvo ? "Salvo center" : "Last hit";
                correctionText = measure ? $"{reference}   {tenths / 10f:0.0} m" : "";
                if (measure && (along != 0 || across != 0)) correctionText += "\n";
                if (along != 0) correctionText += $"{Math.Abs(along)} m {(along > 0 ? "farther" : "nearer")}";
                if (along != 0 && across != 0) correctionText += "   ";
                if (across != 0) correctionText += $"{Math.Abs(across)} m {(across > 0 ? "right" : "left")}";
            }

            var start = projection.Project(centre);
            if (measure && projection.Contains(start))
            {
                // Both endpoints are inside the map. Leave the centre and the
                // cursor clear, and bound the cost even on an ultrawide screen.
                var line = pointer - start;
                float length = MathF.Sqrt(line.sqrMagnitude);
                float spacing = Math.Max(9f * scale, length / 64f);
                GUI.color = new Color(1f, 1f, 1f, .56f);
                var white = Texture2D.whiteTexture;
                for (float d = spacing; d < length - 14f * scale; d += spacing)
                {
                    var p = start + line * (d / length);
                    GUI.DrawTexture(new Rect(p.x - scale, Screen.height - p.y - scale,
                        2 * scale, 2 * scale), white);
                }
            }

            var size = correction.Measure(correctionText, style, scale, (int)Math.Round(16f * scale));
            if (size.y <= 0) return;
            float y = Screen.height - pointer.y;
            float gap = 18f * scale;
            bool below = y < gap + size.y;
            // The target already has a range label above it. Move the cursor
            // readout below the shell when checking a point near that label.
            if (target.HasValue)
            {
                var pin = projection.Project(target.Value);
                if (Math.Abs(pin.x - pointer.x) < size.x * .5f + 48f * scale &&
                    Math.Abs(pin.y - pointer.y) < size.y + 58f * scale && projection.Contains(pin))
                {
                    below = true;
                    gap = Math.Max(gap, pointer.y - pin.y + 27f * scale);
                }
            }
            if (below && y + gap + size.y > Screen.height)
                correction.Paint(pointer.x + (pointer.x < Screen.width * .5f ? 1 : -1) *
                    (size.x * .5f + 38f * scale), y);
            else
                correction.Paint(pointer.x, y + (below ? 1 : -1) * (gap + size.y * .5f));
        }

        private static Texture2D MakeImpactDot()
        {
            const int n = 32;
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; ++y)
            for (int x = 0; x < n; ++x)
            {
                float dx = x + .5f - n / 2, dy = y + .5f - n / 2;
                float opacity = Math.Clamp(n / 2 - MathF.Sqrt(dx * dx + dy * dy), 0f, 1f);
                pixels[y * n + x] = new Color32(255, 255, 255, (byte)(255 * opacity));
            }
            var dot = new Texture2D(n, n, TextureFormat.RGBA32, true)
            {
                name = "Artillery impact", hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp
            };
            dot.SetPixels32(pixels);
            dot.Apply(true, true);
            return dot;
        }

        // A surviving managed wrapper may no longer have an IL2CPP target.
        // Check the handle before Unity's implicit bool or a component property.
        internal static bool Live(UnityEngine.Object obj) =>
            obj is not null && !obj.WasCollected && obj;

        internal static Text KeyPrompt() => ButtonTemplate()?.action_text;

        internal static UIBindingButton ButtonTemplate()
        {
            var helper = UIBindingHelper.instance;
            if (!Live(helper)) return null;
            var buttons = helper.btnList;
            if (buttons is not null && !buttons.WasCollected)
            {
                int count = buttons.Count;
                for (int i = 0; i < count; ++i)
                {
                    var button = buttons[i];
                    if (Live(button) && Live(button.action_text)) return button;
                }
            }
            var prefab = helper.ui_button_prefab;
            var fallback = Live(prefab) ? prefab.GetComponent<UIBindingButton>() : null;
            return Live(fallback) && Live(fallback.action_text) ? fallback : null;
        }

        // Read ER2's live text styles without editing or duplicating its HUD objects.
        // IMGUI draws in screen pixels, while UI.Text font sizes are in canvas units.
        internal sealed class Caption
        {
            private GUIStyle style;
            private GUIContent content;
            private FontStyle weight;
            private string previous;
            private Vector2 extent;

            internal void Reset()
            {
                style = null;
                content = null;
                previous = null;
            }

            internal Vector2 Measure(string text, Text source, float scale, int minimum = 1)
            {
                if (style?.WasCollected == true || content?.WasCollected == true) Reset();
                if (!Live(source)) source = null;
                Font font = source ? source.font : null;
                if (!Live(font) && ResourcesManager.instance) font = ResourcesManager.instance.fonts?.font_default;
                if (!Live(font)) return Vector2.zero;
                FontStyle nativeStyle = source ? source.fontStyle : FontStyle.Normal;
                int size = source ? source.fontSize : font.fontSize;
                if (source && source.resizeTextForBestFit && source.resizeTextMaxSize > 0)
                    size = Math.Min(size, source.resizeTextMaxSize);
                var canvas = source ? source.canvas : null;
                if (Live(canvas))
                {
                    float root = Math.Abs(canvas.transform.lossyScale.y);
                    float local = Math.Abs(source.transform.lossyScale.y);
                    if (root > 0f && local > 0f)
                        scale = canvas.scaleFactor * local / root;
                }
                int pixels = Math.Max(minimum, (int)Math.Round((size > 0 ? size : 16) * scale));
                if (style == null || style.font != font || style.fontSize != pixels || weight != nativeStyle)
                {
                    weight = nativeStyle;
                    style = new GUIStyle
                    {
                        font = font, fontSize = pixels, fontStyle = weight,
                        alignment = TextAnchor.MiddleCenter, wordWrap = false, richText = false
                    };
                    style.normal.textColor = Color.white;
                    previous = null;
                }
                if (previous != text)
                {
                    content ??= new GUIContent(text);
                    content.text = text;
                    extent = style.CalcSize(content);
                    previous = text;
                }
                return extent;
            }

            internal void Draw(float x, float y, string text, Text source, float scale, float aboveIcon = 0)
            {
                if (Measure(text, source, scale).y > 0) Paint(x, y, aboveIcon);
            }

            internal void DrawPrompt(string text, Text source, float scale)
            {
                // The binding helper can be hidden on M. Its inactive prefab
                // lacks the live HUD scale, so use a screen-relative minimum.
                int floor = (int)Math.Round(21f * scale);
                if (Measure(text, source, scale, floor).y <= 0) return;
                float x = Screen.width * .5f, y = Screen.height - 122f * scale;
                var map = MiniMapGUI.Instance;
                var panel = Live(map) ? map.miniMap : null;
                var viewport = Live(panel) ? panel.parent?.TryCast<RectTransform>() : null;
                if (Live(viewport))
                {
                    // The paper can be rotated a quarter turn. Its local bottom
                    // midpoint then projects halfway up the screen. Use the
                    // fixed viewport corners, never the zoomed or dragged image.
                    var cam = MapNavigation.CanvasCamera(panel);
                    var area = viewport.rect;
                    Vector2 Corner(float u, float v) => RectTransformUtility.WorldToScreenPoint(
                        cam, viewport.TransformPoint(new Vector3(u, v, 0)));
                    var a = Corner(area.xMin, area.yMin);
                    var b = Corner(area.xMin, area.yMax);
                    var c = Corner(area.xMax, area.yMax);
                    var d = Corner(area.xMax, area.yMin);
                    float left = Math.Max(0f, Math.Min(Math.Min(a.x, b.x), Math.Min(c.x, d.x)));
                    float right = Math.Min(Screen.width, Math.Max(Math.Max(a.x, b.x), Math.Max(c.x, d.x)));
                    float bottom = Math.Min(Math.Min(a.y, b.y), Math.Min(c.y, d.y));
                    if (right > left) x = (left + right) * .5f;
                    // During opening or a canvas rebuild the parent may still
                    // have minimap dimensions. Keep the screen footer then.
                    float inset = bottom + 44f * scale;
                    if (inset < Screen.height * .2f) y = Math.Min(y, Screen.height - inset);
                }
                float w = Math.Min(Screen.width, extent.x + 32f * scale);
                float h = Math.Min(Screen.height, extent.y + 12f * scale);
                x = Math.Clamp(x, w * .5f, Screen.width - w * .5f);
                y = Math.Clamp(y, h * .5f, Screen.height - h * .5f);
                GUI.color = new Color(0, 0, 0, .54f);
                GUI.DrawTexture(new Rect(x - w * .5f, y - h * .5f, w, h), Texture2D.whiteTexture);
                Paint(x, y);
            }

            internal void Paint(float x, float y, float aboveIcon = 0)
            {
                if (style is null || content is null || style.WasCollected || content.WasCollected) return;
                float w = Math.Min(Screen.width, (float)Math.Ceiling(extent.x) + 4);
                float h = Math.Min(Screen.height, (float)Math.Ceiling(extent.y) + 4);
                float top = aboveIcon > 0 ? y - aboveIcon - h : y - h / 2;
                // At the very top edge keep the text clear of the crosshair. The
                // shell itself always stays fixed on the projected world position.
                if (aboveIcon > 0 && top < 0)
                    x += (x < Screen.width * .5f ? 1 : -1) * (aboveIcon + w / 2);
                float left = Math.Clamp(x - w / 2, 0, Screen.width - w);
                top = Math.Clamp(top, 0, Screen.height - h);
                GUI.color = Color.white;
                GUI.Label(new Rect(left, top, w, h), content, style);
            }
        }

        // Original white HE shell with a curved nose, fuze, driving band and rim.
        // The sight is in texture axes, independent of the shell's diagonal axis.
        // Build once per battle, then draw one quad in either view.
        private static Texture2D MakeShell()
        {
            const int n = 128;
            var pixels = new Color32[n * n];
            var white = new Color32(255, 255, 255, 255);
            var dark = new Color32(19, 24, 23, 255);
            for (int row = 0; row < n; row++)
            for (int col = 0; col < n; col++)
            {
                float x = (col + .5f - n / 2) * (IconSize / n);
                float y = (row + .5f - n / 2) * (IconSize / n);
                float v = .5f * x + .8660254f * y;
                float u = Math.Abs(.8660254f * x - .5f * y);
                if (v < -20f || v > 19f) continue;
                float t = Math.Clamp((-v - 5f) / 12f, 0f, 1f);
                float radius = v < -17f ? 1.9f : v < 9f ? 7f - 4.7f * t * t
                    : v < 13f ? 7.6f : v < 16.5f ? 6f : 6.8f;
                if (u > radius + 1.1f) continue;
                bool border = u > radius || v < -19f || v > 18f ||
                    Math.Abs(v + 16f) < .6f || Math.Abs(v - 9f) < .75f ||
                    Math.Abs(v - 13f) < .75f || Math.Abs(v - 16f) < .6f;
                bool sight = (Math.Abs(x) <= 1f && Math.Abs(y) <= 4.9f) ||
                             (Math.Abs(y) <= 1f && Math.Abs(x) <= 4.9f);
                pixels[row * n + col] = border || sight ? dark : white;
            }
            var icon = new Texture2D(n, n, TextureFormat.RGBA32, true)
            {
                name = "Artillery target", hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp
            };
            icon.SetPixels32(pixels);
            icon.Apply(true, true);
            return icon;
        }

        private static void MapCursor(float x, float y, float scale)
        {
            var white = Texture2D.whiteTexture;
            for (int layer = 1; layer >= 0; --layer)
            {
                GUI.color = layer == 1 ? Ink : Color.white;
                float half = (1 + layer) * scale, length = (8 + layer * 2) * scale;
                float start = (4 - layer) * scale;
                GUI.DrawTexture(new Rect(x - half, y + start, 2 * half, length), white);
                GUI.DrawTexture(new Rect(x - half, y - start - length, 2 * half, length), white);
                GUI.DrawTexture(new Rect(x + start, y - half, length, 2 * half), white);
                GUI.DrawTexture(new Rect(x - start - length, y - half, length, 2 * half), white);
            }
        }
    }
}
