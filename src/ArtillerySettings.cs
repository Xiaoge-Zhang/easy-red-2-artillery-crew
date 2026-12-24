using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // ER2 2.1.2 recreates the Controls page asynchronously. Its InputAssigner
    // can only store GameInput values, so our rows keep the native appearance
    // while their callbacks and bindings belong exclusively to this plugin.
    internal static class ArtillerySettings
    {
        private sealed class Row
        {
            internal RectTransform Rect;
            internal Text Name, Value;
            internal Button Button;
            internal UnityAction Press;
        }

        private static readonly List<Row> rows = new();
        private static RectTransform content, template;
        private static GameObject prompt;
        private static Text promptText;
        private static int page, nativeCount, settleUntil, capture = -1, clickedFrame, consumedFrame = -1;
        private static float nativeHeight, appliedHeight, nextRefresh, resetUntil;
        private static bool armed;
        private static string error;

        internal static bool Capturing => capture >= 0 || consumedFrame == Time.frameCount;

        internal static void Tick()
        {
            try
            {
                var gui = SettingsGUI_V2.instance;
                if (!gui || !gui.isActiveAndEnabled || !gui.contentPage || !gui.contentPage.gameObject.activeInHierarchy)
                {
                    if (content is not null) Reset();
                    return;
                }
                int index = SettingsGUI_V2.currentOpenedMenu;
                if (!content || content != gui.contentPage || page != index)
                {
                    Reset();
                    page = index;
                    content = gui.contentPage.GetComponent<RectTransform>();
                    if (!content) return;
                }

                if (rows.Count != 0)
                {
                    if (!template || template.parent != content || content.childCount != nativeCount + rows.Count ||
                        !rows[0].Rect || !rows[rows.Count - 1].Rect ||
                        !Mathf.Approximately(content.sizeDelta.y, appliedHeight))
                    {
                        Reset();
                        return;
                    }
                    if (capture >= 0) Capture();
                    if (Time.realtimeSinceStartup >= nextRefresh) Refresh();
                    return;
                }

                // Let FillSettingPage finish adding its rows before measuring.
                // InputAssigner identifies Controls even in a translated menu.
                if (nativeCount != content.childCount || !Mathf.Approximately(nativeHeight, content.sizeDelta.y))
                {
                    nativeCount = content.childCount;
                    nativeHeight = content.sizeDelta.y;
                    settleUntil = Time.frameCount + 2;
                }
                if (nativeCount == 0 || Time.frameCount < settleUntil) return;
                settleUntil = Time.frameCount + 30;
                var assigner = content.GetComponentInChildren<InputAssigner>(false);
                if (!assigner || !assigner.button || !assigner.actionName || !assigner.bindedKeyName) return;
                template = assigner.GetComponent<RectTransform>();
                if (!template || template.parent != content || template.rect.height <= 0) return;
                Build();
            }
            catch (Exception e)
            {
                Reset();
                Plugin.Report("Artillery settings", e);
            }
        }

        private static void Build()
        {
            // Settings_InputRebind is a top-anchored, manually positioned row.
            // Start below the last visible native control, preserving its gap.
            float bottom = 0f, stride = template.rect.height;
            float previous = float.NaN;
            for (int i = 0; i < nativeCount; i++)
            {
                var child = content.GetChild(i);
                if (!child.gameObject.activeSelf) continue;
                var rect = child.GetComponent<RectTransform>();
                if (!rect) continue;
                bottom = Math.Max(bottom, -rect.anchoredPosition.y - rect.rect.yMin);
                if (!child.GetComponent<InputAssigner>()) continue;
                float step = previous - rect.anchoredPosition.y;
                if (step >= template.rect.height && step < template.rect.height * 1.5f) stride = step;
                previous = rect.anchoredPosition.y;
            }
            float top = bottom + 12f;
            for (int i = -1; i < Bindings.Count; i++)
            {
                rows.Add(Create(i, top));
                top += stride;
            }
            appliedHeight = Math.Max(nativeHeight, top + 8f);
            content.sizeDelta = new Vector2(content.sizeDelta.x, appliedHeight);
            Refresh();
            Plugin.Info($"Added {Bindings.Count} artillery bindings to Controls.");
        }

        private static Row Create(int index, float top)
        {
            var copy = Object.Instantiate(template.gameObject);
            try
            {
                copy.SetActive(false);
                copy.name = index < 0 ? "ArtilleryControls" : "ArtilleryAction_" + index;
                var source = copy.GetComponent<InputAssigner>();
                var row = new Row
                {
                    Rect = copy.GetComponent<RectTransform>(), Name = source.actionName,
                    Value = source.bindedKeyName, Button = source.button
                };
                // Replace persistent listeners as well as runtime ones before
                // this copy can receive clicks or run InputAssigner.Start.
                row.Button.onClick = new Button.ButtonClickedEvent();
                if (source.hold_btn_icon) source.hold_btn_icon.SetActive(false);
                Object.DestroyImmediate(source);
                Action press = () =>
                {
                    try
                    {
                        if (Capturing || !content || !row.Rect || row.Rect.parent != content ||
                            !row.Rect.gameObject.activeInHierarchy || NativeCapturing) return;
                        if (index < 0) ResetPressed();
                        else Begin(index);
                    }
                    catch (Exception e) { End(); Plugin.Report("Artillery binding selection", e); }
                };
                row.Press = press;
                row.Button.onClick.AddListener(row.Press);
                row.Button.interactable = true;
                row.Name.color = row.Value.color = Color.white;
                row.Rect.SetParent(content, false);
                row.Rect.anchoredPosition = new Vector2(template.anchoredPosition.x, -top - template.rect.yMax);
                copy.SetActive(true);
                return row;
            }
            catch { Object.Destroy(copy); throw; }
        }

        private static void TextIfChanged(Text label, string text)
        {
            if (label.text != text) label.text = text;
        }

        private static void Refresh()
        {
            nextRefresh = Time.realtimeSinceStartup + .45f;
            TextIfChanged(rows[0].Name, "Artillery controls");
            TextIfChanged(rows[0].Value, resetUntil > Time.realtimeSinceStartup ? "Confirm reset" : "Reset all");
            for (int i = 0; i < Bindings.Count; i++)
            {
                var row = rows[i + 1];
                string conflict = Bindings.Conflict(i);
                string name = Bindings.Label(i);
                if (capture == i && !prompt)
                    name += "    " + (error ?? "Esc   Cancel     Backspace   Default");
                else if (!string.IsNullOrEmpty(conflict)) name += "    " + conflict;
                TextIfChanged(row.Name, name);
                TextIfChanged(row.Value, capture == i ? "Press a key" : Bindings.Display(i));
            }
        }

        private static void ResetPressed()
        {
            float now = Time.realtimeSinceStartup;
            if (resetUntil > now)
            {
                Bindings.RestoreAll();
                resetUntil = 0;
            }
            else resetUntil = now + 4f;
            Refresh();
        }

        private static bool NativeCapturing => RebinderMenu.instance && RebinderMenu.IsAssigning;

        private static bool Held()
        {
            var mouse = Mouse.current;
            return Keyboard.current?.anyKey.isPressed == true || (mouse != null &&
                (mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed ||
                 mouse.backButton.isPressed || mouse.forwardButton.isPressed));
        }

        private static void Begin(int index)
        {
            capture = index;
            resetUntil = 0;
            clickedFrame = Time.frameCount;
            armed = !Held();
            error = null;
            // The native rebinding backdrop intercepts pointer clicks. A copy
            // keeps ER2's own rebinder dormant and its target action untouched.
            var menu = RebinderMenu.instance;
            var backdrop = menu ? menu.rebindingMenu : null;
            if (backdrop && backdrop.parent)
            {
                prompt = Object.Instantiate(backdrop.gameObject);
                prompt.name = "ArtilleryKeyPrompt";
                prompt.transform.SetParent(backdrop.parent, false);
                prompt.transform.SetAsLastSibling();
                promptText = prompt.GetComponentInChildren<Text>(true);
                if (promptText)
                {
                    promptText.rectTransform.sizeDelta = new Vector2(530f, 146f);
                    promptText.color = Color.white;
                    prompt.SetActive(true);
                }
                else { Object.Destroy(prompt); prompt = null; }
            }
            UpdatePrompt();
        }

        private static void UpdatePrompt()
        {
            if (promptText)
                promptText.text = Bindings.Label(capture) + "\n" + (error ?? "Press a key or mouse button") +
                    "\nEsc   Cancel      Backspace   Restore default";
            Refresh();
        }

        private static void Capture()
        {
            if (!Application.isFocused || NativeCapturing) { End(); return; }
            if (Time.frameCount == clickedFrame) return;
            var key = Bindings.CaptureKey();
            if (key == KeyCode.Escape) { End(); return; }
            if (!armed) { armed = !Held(); return; }
            if (key == KeyCode.None) return;
            if (key == KeyCode.Backspace) Bindings.Restore(capture);
            else if (!Bindings.TryAssign(capture, key, out error))
            {
                armed = false;
                UpdatePrompt();
                return;
            }
            End();
        }

        private static void End()
        {
            if (capture >= 0) consumedFrame = Time.frameCount;
            capture = -1;
            if (prompt) { prompt.SetActive(false); Object.Destroy(prompt); }
            prompt = null;
            promptText = null;
            nextRefresh = 0;
        }

        internal static void Reset()
        {
            End();
            foreach (var row in rows)
            {
                if (!row.Rect) continue;
                row.Rect.gameObject.SetActive(false);
                if (row.Button) row.Button.onClick.RemoveListener(row.Press);
                row.Rect.SetParent(null, false);
                Object.Destroy(row.Rect.gameObject);
            }
            if (content && rows.Count != 0 && Mathf.Approximately(content.sizeDelta.y, appliedHeight))
                content.sizeDelta = new Vector2(content.sizeDelta.x, nativeHeight);
            rows.Clear();
            template = content = null;
            nativeCount = settleUntil = 0;
            nativeHeight = appliedHeight = resetUntil = 0;
        }
    }
}
