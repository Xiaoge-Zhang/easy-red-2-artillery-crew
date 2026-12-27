using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ER2Artillery
{
    // ER2 recomputes the zoom scale, icon sizes and player-centred position each
    // Update. Keep its scale and choose the visible centre after that layout pass.
    internal sealed class MapNavigation
    {
        private RectTransform rect;
        private Vector2 position, previousPointer, requestedFocus, nativePosition;
        private float previousScale, previousZoom;
        private int width, height;
        private bool pinned, dragging, pendingZoom;
        private bool previousInside;
        private Vector2 lastScreenPoint;
        private bool reportedDrag, reportedKeyPan;
        private int loggedEdges;
        // Keep only numbers between openings. Respawning can destroy the entire
        // canvas, and the small HUD map must never inherit our pinned position.
        private bool remembered, haveCursor, open;
        private Vector2 savedPan, savedCursor;
        private float savedZoom, savedScale, nativeZoom;
        private int restoring;

        internal void Begin()
        {
            nativeZoom = MiniMapGUI.zoomValue;
            open = true;
            if (!remembered) return;
            // ER2 derives the scale, icon sizes and aim circle from this value.
            // Restore it before its layout pass instead of scaling the UI by hand.
            MiniMapGUI.zoomValue = savedZoom;
            restoring = 3;
        }

        internal bool TryRestoreCursor(RectTransform panel, out Vector2 pointer)
        {
            pointer = default;
            if (!remembered || !haveCursor) return false;
            var viewport = panel.parent?.TryCast<RectTransform>();
            if (!viewport) return false;
            var area = viewport.rect;
            if (area.width <= 0 || area.height <= 0) return false;
            pointer = RectTransformUtility.WorldToScreenPoint(CanvasCamera(panel),
                viewport.TransformPoint(new Vector3(area.xMin + area.width * savedCursor.x,
                    area.yMin + area.height * savedCursor.y, 0)));
            return pointer.x >= 0 && pointer.y >= 0 && pointer.x < Screen.width && pointer.y < Screen.height;
        }

        internal void Reset()
        {
            Suspend();
            remembered = haveCursor = false;
        }

        internal void Suspend()
        {
            if (open && remembered && MiniMapGUI.zoomValue == savedZoom)
                MiniMapGUI.zoomValue = nativeZoom;
            open = false;
            restoring = 0;
            ReleasePanel();
        }

        private void ReleasePanel()
        {
            if (pinned && TargetMarker.Live(rect) && rect.anchoredPosition.x == position.x && rect.anchoredPosition.y == position.y)
                rect.anchoredPosition = nativePosition;
            rect = null;
            pinned = dragging = pendingZoom = previousInside = false;
            previousScale = 0f;
        }

        internal static Camera CanvasCamera(RectTransform map)
        {
            var canvas = map.GetComponentInParent<Canvas>();
            return canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        }

        private static bool Local(RectTransform map, Vector2 pointer, Camera camera, out Vector2 cursor)
        {
            cursor = default;
            var parent = map.parent?.TryCast<RectTransform>();
            if (!parent || !RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, pointer, camera, out var p))
                return false;
            // The pivot in parent coordinates may differ from the anchor.
            var pivot = map.localPosition;
            var offset = map.anchoredPosition;
            cursor = new Vector2(p.x - pivot.x + offset.x, p.y - pivot.y + offset.y);
            return float.IsFinite(cursor.x) && float.IsFinite(cursor.y);
        }

        internal static bool InViewport(RectTransform map, Vector2 pointer, Camera camera)
        {
            if (!RectTransformUtility.RectangleContainsScreenPoint(map, pointer, camera)) return false;
            var viewport = map.parent?.TryCast<RectTransform>();
            return !viewport || RectTransformUtility.RectangleContainsScreenPoint(viewport, pointer, camera);
        }

        internal void LateTick(MiniMapGUI map, Vector2 pointer, bool aiming = false, Vector2 keyPan = default)
        {
            var panel = map.miniMap;
            var camera = CanvasCamera(panel);
            float scale = panel.localScale.x;
            // sizeDelta excludes the part supplied by stretched anchors.
            // Clamp against the full map image, including that part.
            var size = panel.rect;
            if (size.width <= 0 || size.height <= 0 || !float.IsFinite(scale) || scale <= 0 ||
                !Local(panel, pointer, camera, out var cursor))
            { ReleasePanel(); return; }

            bool fresh = panel != rect || Screen.width != width || Screen.height != height || previousScale <= 0;
            if (fresh)
            {
                ReleasePanel();
                rect = panel;
                width = Screen.width;
                height = Screen.height;
                previousScale = scale;
                position = rect.anchoredPosition;
                previousZoom = MiniMapGUI.zoomValue;
                if (remembered) restoring = 3;
            }

            // Keep the existing pan and zoom pinned while the mouse steers.
            // Cancel any current drag so releasing aim cannot resume it.
            var mouse = aiming ? null : Mouse.current;
            var viewport = panel.parent.TryCast<RectTransform>();
            float viewWidth = viewport.rect.width, viewHeight = viewport.rect.height;
            if (viewWidth <= 0 || viewHeight <= 0) { ReleasePanel(); return; }
            bool inside = RectTransformUtility.RectangleContainsScreenPoint(viewport, pointer, camera);
            var native = panel.anchoredPosition;
            if (!pinned || (native - position).sqrMagnitude > .000001f) nativePosition = native;
            bool press = mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame ||
                Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(2));
            bool held = mouse != null && (mouse.leftButton.isPressed || mouse.middleButton.isPressed ||
                Input.GetMouseButton(0) || Input.GetMouseButton(2));
            bool release = mouse != null && (mouse.leftButton.wasReleasedThisFrame || mouse.middleButton.wasReleasedThisFrame ||
                Input.GetMouseButtonUp(0) || Input.GetMouseButtonUp(2));
            if (loggedEdges < 6 && (press || release))
            {
                ++loggedEdges;
                Plugin.Info($"Map drag {Time.frameCount}: down={press} held={held} up={release} inside={inside} at {pointer.x:F0},{pointer.y:F0} scale={scale:F2}.");
            }
            // A quick drag may deliver the last movement and button release
            // together. Consume the last sample before ending the gesture.
            if (!held && !release) dragging = false;
            if (press && inside && (held || release) && !dragging)
            {
                dragging = true;
                previousPointer = cursor;
                // Unity can deliver the entire movement with button-down.
                // Count it only if it matches the last observed map point.
                // Ignore button jitter, cursor warps and the first frame
                // after opening the map or releasing the aim modifier.
                var delta = mouse.delta.ReadValue();
                if (previousInside && delta.sqrMagnitude >= 16f &&
                    (pointer - lastScreenPoint - delta).sqrMagnitude < 4f &&
                    Local(panel, lastScreenPoint, camera, out var start))
                    previousPointer = start;
            }
            previousInside = inside && mouse != null && !release;
            lastScreenPoint = pointer;

            float wheel = inside && mouse != null ? mouse.scroll.ReadValue().y : 0;
            bool scaled = Math.Abs(scale - previousScale) > .00001f;
            // A rebuilt map can still be showing its default scale on the first
            // frame. Avoid committing its smaller clamped pan as the saved view.
            if (restoring > 0)
            {
                position = new Vector2(savedPan.x * size.width, savedPan.y * size.height);
                pinned = true;
                scaled = false;
                --restoring;
                if (wheel != 0 || dragging || keyPan.sqrMagnitude > 0) restoring = 0;
                else if (MiniMapGUI.zoomValue != savedZoom) MiniMapGUI.zoomValue = savedZoom;
                else if (Math.Abs(scale - savedScale) < .0001f) restoring = 0;
            }
            if (scaled)
            {
                // The point below the cursor at the old scale remains at the
                // same screen position. ER2 can apply the slider one frame late.
                var focus = pendingZoom ? requestedFocus : (inside ? cursor : Vector2.zero);
                position = focus + (position - focus) * (scale / previousScale);
                pendingZoom = false;
                pinned = true;
            }
            if (wheel != 0f && float.IsFinite(wheel))
            {
                // Preserve native input when present. A mounted gun or input
                // setting can consume the wheel before the map sees it.
                if (!fresh && Math.Abs(MiniMapGUI.zoomValue - previousZoom) < .00001f)
                {
                    float notches = Math.Abs(wheel) > 10f ? wheel / 120f : wheel;
                    MiniMapGUI.ZoomMinimap(.05f * Math.Clamp(notches, -4f, 4f));
                }
                requestedFocus = cursor;
                pendingZoom = Math.Abs(1f + 30f * MiniMapGUI.zoomValue * MiniMapGUI.zoomValue - scale) > .0001f;
            }
            Vector2 beforeDrag = position;
            bool keyMove = false;
            if (dragging)
            {
                position += cursor - previousPointer;
                previousPointer = cursor;
                pinned = true;
                dragging = held;
            }
            else if (!aiming && keyPan.sqrMagnitude > 0f && Local(panel, pointer + keyPan, camera, out var offset))
            {
                position += offset - cursor;
                keyMove = pinned = true;
            }
            if (pinned)
            {
                float maxX = Math.Max(0f, (size.width * scale - viewWidth) * .5f);
                float maxY = Math.Max(0f, (size.height * scale - viewHeight) * .5f);
                bool moved = !(keyMove ? reportedKeyPan : reportedDrag) && (position - beforeDrag).sqrMagnitude > 1f;
                position.x = Math.Clamp(position.x, -maxX, maxX);
                position.y = Math.Clamp(position.y, -maxY, maxY);
                rect.anchoredPosition = position;
                if (moved && (position - beforeDrag).sqrMagnitude > 1f)
                {
                    if (keyMove) reportedKeyPan = true;
                    else reportedDrag = true;
                    Plugin.Info($"Map pan: {(keyMove ? "keys" : "drag")} {beforeDrag.x:F1},{beforeDrag.y:F1} to {position.x:F1},{position.y:F1} at {scale:F2}x.");
                }
            }
            else position = rect.anchoredPosition;
            previousScale = scale;
            previousZoom = MiniMapGUI.zoomValue;
            if (restoring == 0 && float.IsFinite(previousZoom))
            {
                // A wheel notch can change zoomValue one frame before localScale.
                // Keep the intended focus even if M is closed on that same frame.
                savedScale = pendingZoom ? 1f + 30f * previousZoom * previousZoom : scale;
                var pan = pendingZoom ? requestedFocus + (position - requestedFocus) * (savedScale / scale) : position;
                savedPan = new Vector2(pan.x / size.width, pan.y / size.height);
                savedZoom = previousZoom;
                remembered = true;
            }
            if (!aiming && inside && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                viewport, pointer, camera, out var local))
            {
                savedCursor = new Vector2((local.x - viewport.rect.xMin) / viewWidth,
                    (local.y - viewport.rect.yMin) / viewHeight);
                haveCursor = true;
            }
        }
    }
}
