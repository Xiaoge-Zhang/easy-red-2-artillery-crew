using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;
using static ER2Artillery.TargetMarker;

namespace ER2Artillery
{
    internal static partial class GunnerHints
    {
        // ER2 resets its main list whenever the player changes context. Use
        // the same prefab and canvas, and own only our extra buttons.
        private static class NativeHints
        {
            private sealed class Slot
            {
                internal GameObject Root;
                internal RectTransform Rect;
                internal UIBindingButton Button;
                internal float Left, Right;
                internal float Width => Right - Left;
            }

            private static readonly List<Slot> operatorSlots = new(), flightSlots = new();
            private static List<Slot> slots = operatorSlots;
            private static Canvas flightCanvas;
            private static RectTransform flightGroup;
            private static float flightScale;
            private static UIBindingHelper owner;
            private static GameObject prefab;
            private static int count;
            private static float reflow, retryAt;
            private static bool reported, reportedFlight;
            private static bool Flying => slots == flightSlots;
            internal static bool Showing => count != 0 && Live(owner) && owner.isActiveAndEnabled &&
                (Flying ? Live(flightCanvas) && flightCanvas == RoundCamera.FlightCanvas : !RoundCamera.Active);

            internal static void Hide()
            {
                if (count == 0) return;
                count = 0;
                foreach (var slot in slots)
                    if (Live(slot.Root)) slot.Root.SetActive(false);
            }

            internal static void Reset()
            {
                Hide();
                Clear(operatorSlots);
                ClearFlight();
                slots = operatorSlots;
                owner = null;
                prefab = null;
                retryAt = 0;
            }

            private static void Clear(List<Slot> pool)
            {
                foreach (var slot in pool)
                    if (Live(slot.Root)) Object.Destroy(slot.Root);
                pool.Clear();
            }

            private static void ClearFlight()
            {
                Clear(flightSlots);
                if (Live(flightGroup)) Object.Destroy(flightGroup.gameObject);
                flightGroup = null;
                flightCanvas = null;
            }

            internal static void Fallback()
            {
                Reset();
                retryAt = Time.unscaledTime + .5f;
            }

            internal static void Show(bool changed, bool flight)
            {
                if (!changed && Time.unscaledTime < retryAt) return;
                var helper = UIBindingHelper.instance;
                var canvas = flight ? RoundCamera.FlightCanvas : null;
                if ((flight && (!Live(canvas) || !canvas.isActiveAndEnabled)) ||
                    !Live(helper) || !helper.isActiveAndEnabled || !Live(helper.ui_button_prefab))
                { Hide(); return; }
                if (!Live(owner) || owner != helper || !Live(prefab) || prefab != helper.ui_button_prefab)
                {
                    Reset();
                    owner = helper;
                    prefab = helper.ui_button_prefab;
                }
                if (flight != Flying || (flight && (!Live(flightCanvas) || canvas != flightCanvas)))
                {
                    Hide();
                    ClearFlight();
                    slots = flight ? flightSlots : operatorSlots;
                    flightCanvas = canvas;
                    if (flight && canvas.transform.parent)
                    {
                        // A nested canvas inherits the stock HUD scale. Scale only
                        // the reminder group, leaving the game and video untouched.
                        var group = new GameObject("Flight controls");
                        group.layer = canvas.gameObject.layer;
                        group.transform.SetParent(canvas.transform, false);
                        flightGroup = group.AddComponent<RectTransform>();
                        flightGroup.anchorMin = flightGroup.anchorMax = new Vector2(.5f, 0f);
                        flightGroup.sizeDelta = flightGroup.anchoredPosition = Vector2.zero;
                    }
                    changed = true;
                }
                if (Showing && !changed && Time.unscaledTime < reflow) return;
                if (!Showing || changed)
                {
                    Hide();
                    foreach (var hint in hints)
                    {
                        if (!Add(hint.first, hint.label) ||
                            (hint.second != null && !Add(hint.second, hint.label)))
                        { Hide(); retryAt = Time.unscaledTime + .5f; return; }
                    }
                    // Recheck after the canvas has generated the first glyphs.
                    reflow = Time.unscaledTime;
                }
                else reflow = Time.unscaledTime + .5f;
                if (count == 0 || !Place()) { Fallback(); return; }
                if (Flying && !reportedFlight)
                {
                    Plugin.Info($"Showing {count} native flight controls at {flightScale:F2} pixels per UI unit.");
                    reportedFlight = true;
                }
                if (!Flying && !reported)
                {
                    Plugin.Info($"Showing {count} artillery controls on the game HUD.");
                    reported = true;
                }
            }

            private static bool Add(Key key, string label)
            {
                if (!Live(key.sprite)) return false;
                if (count == slots.Count) slots.Add(new Slot());
                var slot = slots[count++];
                if (!Live(slot.Root))
                {
                    var parent = Flying ? (Live(flightGroup) ? flightGroup : flightCanvas.transform) : owner.transform;
                    slot.Root = Object.Instantiate(prefab, parent);
                    slot.Root.name = "Artillery control";
                    slot.Rect = slot.Root.GetComponent<RectTransform>();
                    slot.Button = slot.Root.GetComponent<UIBindingButton>();
                    if (Flying && Live(slot.Rect))
                        slot.Rect.anchorMin = slot.Rect.anchorMax = new Vector2(.5f, 0f);
                }
                var b = slot.Button;
                if (!Live(slot.Rect) || !Live(b) || !Live(b.icon) || !Live(b.action_text) ||
                    !Live(b.icon_text)) return false;
                b.icon.sprite = key.sprite;
                b.icon.color = new Color(1, 1, 1, .8f);
                b.icon_text.text = key.keyText ?? "";
                b.icon_text.gameObject.SetActive(!string.IsNullOrEmpty(key.keyText));
                b.action_text.text = key.action switch
                {
                    BindAction.Up => "Raise", BindAction.Down => "Lower",
                    BindAction.Left => "Turn left", BindAction.Right => "Turn right",
                    _ => label
                };
                if (Live(b.hold_button_icon)) b.hold_button_icon.SetActive(key.action == BindAction.Fine);
                slot.Root.SetActive(true);
                return slot.Root.activeInHierarchy;
            }

            // Measure in ER2 canvas units, including the actual key glyphs.
            // Extend the native stack away from the closest screen edge.
            private static bool Place()
            {
                var parent = owner.transform;
                var reference = slots[0].Rect;
                if (!Live(reference)) return false;
                var source = Flying ? parent.TryCast<RectTransform>() : reference;
                if (!Live(source)) source = ButtonTemplate()?.action_text?.rectTransform;
                var cam = Live(source) ? MapNavigation.CanvasCamera(source) : null;
                Vector2 ScreenPoint(Vector3 p) => RectTransformUtility.WorldToScreenPoint(cam, p);
                Vector2 origin;
                float sx, sy;
                if (Flying)
                {
                    // Match the projected size of ER2's actual button parent.
                    // The world texture can be smaller than the screen.
                    var p = parent.position;
                    var q = p + parent.TransformVector(new Vector3(0, 100, 0));
                    sx = sy = Math.Abs(ScreenPoint(q).y - ScreenPoint(p).y) / 100f;
                    origin = new Vector2(width * .5f, 0f);
                }
                else
                {
                    var at = reference.anchoredPosition;
                    var zero = reference.position - parent.TransformVector(new Vector3(at.x, at.y, 0));
                    origin = ScreenPoint(zero);
                    sx = ScreenPoint(zero + parent.TransformVector(new Vector3(1, 0, 0))).x - origin.x;
                    sy = ScreenPoint(zero + parent.TransformVector(new Vector3(0, 1, 0))).y - origin.y;
                }
                if (!float.IsFinite(sx) || !float.IsFinite(sy) || sx <= 0 || sy <= 0) return false;
                if (Flying)
                {
                    flightScale = sy;
                    if (flightCanvas.transform.parent)
                    {
                        if (!Live(flightGroup)) return false;
                        var host = flightCanvas.rootCanvas;
                        if (!Live(host) || !float.IsFinite(host.scaleFactor) || host.scaleFactor <= 0f) return false;
                        float ratio = sy / host.scaleFactor;
                        flightGroup.localScale = new Vector3(ratio, ratio, 1f);
                    }
                    else flightCanvas.scaleFactor = sy;
                }
                float minX = (width * .02f - origin.x) / sx;
                float maxX = (width * .98f - origin.x) / sx;
                float minY = (height * (Flying ? .10f : .02f) - origin.y) / sy;
                float maxY = (height * .98f - origin.y) / sy;
                const float gap = 4f;
                float low = float.MaxValue, high = float.MinValue, start = float.MaxValue;
                var stock = owner.btnList;
                if (!Flying && stock is not null && !stock.WasCollected)
                {
                    for (int i = 0; i < stock.Count; ++i)
                    {
                        var item = stock[i];
                        if (!Live(item) || !item.gameObject.activeInHierarchy) continue;
                        var rect = item.transform.TryCast<RectTransform>();
                        if (!Live(rect)) continue;
                        var pos = rect.anchoredPosition;
                        low = Math.Min(low, pos.y + rect.rect.yMin);
                        high = Math.Max(high, pos.y + rect.rect.yMax);
                        start = Math.Min(start, pos.x + rect.rect.xMin);
                    }
                }
                bool any = low <= high;
                bool above = (any ? (low + high) * .5f : 0) < (minY + maxY) * .5f;
                float y = any ? (above ? high + gap : low - gap) :
                    (above ? minY : maxY);
                for (int i = 0; i < count; ++i)
                {
                    var s = slots[i];
                    if (!Live(s.Rect) || !Live(s.Button) || !s.Root.activeInHierarchy ||
                        !Live(s.Button.icon.sprite)) return false;
                    if (!UIBindingHelper.GetRenderedExtents(s.Button, out s.Left, out s.Right))
                    { s.Left = s.Rect.rect.xMin; s.Right = s.Rect.rect.xMax; }
                    if (!float.IsFinite(s.Width) || s.Width <= 0 || s.Width > maxX - minX) return false;
                }
                for (int i = 0; i < count;)
                {
                    int end = i + 1;
                    float row = slots[i].Width;
                    while (end < count && row + gap + slots[end].Width <= maxX - minX)
                        row += gap + slots[end++].Width;
                    float x = any ? Math.Clamp(start, minX, maxX - row) : (minX + maxX - row) * .5f;
                    float rowHeight = 0;
                    for (; i < end; ++i)
                    {
                        var s = slots[i];
                        var rect = s.Rect.rect;
                        float line = y - (above ? rect.yMin : rect.yMax);
                        if (line + rect.yMin < minY - 1 || line + rect.yMax > maxY + 1) return false;
                        s.Rect.anchoredPosition = new Vector2(x - s.Left, line);
                        x += s.Width + gap;
                        rowHeight = Math.Max(rowHeight, rect.height);
                    }
                    y += (above ? 1 : -1) * (rowHeight + gap);
                }
                return true;
            }
        }
    }
}
