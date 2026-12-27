using System;
using Corvostudio.SettingsData;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // Append to the same scroll view as camera shake, after ER2 has finished
    // its asynchronous layout. Page identity is independent of the language.
    internal static class GameplayOptions
    {
        private sealed class Option
        {
            internal readonly string Label;
            internal readonly Func<bool> Read;
            internal readonly Action<bool> Write;
            internal GameObject Root;
            internal Toggle Control;
            internal UnityAction<bool> Changed;

            internal Option(string label, Func<bool> read, Action<bool> write)
            { Label = label; Read = read; Write = write; }

            internal float Create(float y)
            {
                int token = generation;
                Il2CppSystem.Action<Text> caption = (Action<Text>)(text =>
                {
                    text.text = Label;
                    // Keep the native text size unless a narrow page needs a smaller caption.
                    if (!text.resizeTextForBestFit && text.fontSize > 10)
                    {
                        text.resizeTextMaxSize = text.fontSize;
                        text.resizeTextMinSize = 10;
                        text.resizeTextForBestFit = true;
                    }
                });
                Changed = (Action<bool>)(_ =>
                {
                    try
                    {
                        if (!CanEdit(token, Root) || !Control) return;
                        // ER2's IL2CPP listener can report true for both transitions.
                        // The live Toggle already contains the user's new selection.
                        bool selected = Control.isOn;
                        if (selected != Read())
                        {
                            Write(selected);
                            Plugin.Info($"{Label} = {Read()}");
                        }
                    }
                    catch (Exception e) { Plugin.Report(Label, e); }
                });
                var row = new SettingToggle(caption, Read(), Changed, false);
                int before = content.childCount;
                float next;
                try { next = row.Create(content, y); }
                finally
                {
                    if (content.childCount == before + 1) Root = content.GetChild(before).gameObject;
                }
                if (!Root || !float.IsFinite(next) || next >= y)
                    throw new InvalidOperationException("Unexpected Gameplay toggle layout.");
                Control = Root.GetComponentInChildren<Toggle>(true);
                if (!Control) throw new InvalidOperationException("Gameplay toggle is missing.");
                // Keep ER2's graphics and navigation, but route changes solely
                // to our config, without invoking its save or refresh actions.
                Control.onValueChanged = new Toggle.ToggleEvent();
                Control.SetIsOnWithoutNotify(Read());
                Control.onValueChanged.AddListener(Changed);
                return next;
            }

            internal void Remove()
            {
                if (Control && Changed != null) Control.onValueChanged.RemoveListener(Changed);
                RemoveRow(Root);
                Root = null;
                Control = null;
                Changed = null;
            }
        }

        private sealed class DispersionSlider
        {
            internal readonly string Label;
            private readonly Func<int> read;
            private readonly Action<int> write;
            private GameObject root;
            private Slider control;
            private Text valueText;
            private UnityAction<float> changed;
            private int displayed = -1;

            internal DispersionSlider(string label, Func<int> read, Action<int> write)
            { Label = label; this.read = read; this.write = write; }

            internal bool Created => root is not null;
            internal bool Attached => root && root.transform.parent == content && control && valueText;

            internal float Create(float y)
            {
                int token = generation;
                Text title = null;
                Il2CppSystem.Action<Text> caption = (Action<Text>)(text =>
                {
                    title = text;
                    text.text = Label;
                });
                changed = (Action<float>)(_ =>
                {
                    try
                    {
                        if (!CanEdit(token, root) || !control || !Plugin.DispersionAvailable) return;
                        float current = control.value;
                        if (float.IsFinite(current))
                        {
                            int selected = Math.Clamp((int)Math.Round(current), 0, 200);
                            if (selected != read()) write(selected);
                        }
                        Refresh();
                    }
                    catch (Exception e) { Plugin.Report(Label, e); }
                });
                var row = new SettingSlider(caption, read(), changed, 0f, 200f, null, 1f, true);
                int before = content.childCount;
                float next;
                try { next = row.Create(content, y); }
                finally
                {
                    if (content.childCount == before + 1) root = content.GetChild(before).gameObject;
                }
                if (!root || !float.IsFinite(next) || next >= y)
                    throw new InvalidOperationException("Unexpected Gameplay slider layout.");
                control = root.GetComponentInChildren<Slider>(true);
                valueText = row.label && row.label != title ? row.label : row.text;
                if (!control || !title || !valueText || valueText == title)
                    throw new InvalidOperationException("Gameplay slider or value text is missing.");

                // Keep ER2's own slider, number entry and navigation. Route edits
                // only to the mod, including when the native event argument is stale.
                control.onValueChanged = new Slider.SliderEvent();
                control.minValue = 0f;
                control.maxValue = 200f;
                control.wholeNumbers = true;
                Refresh();
                control.onValueChanged.AddListener(changed);
                float stride = y - next;
                AddReferenceMark(title, stride);
                return next - stride;
            }

            private void AddReferenceMark(Text title, float stride)
            {
                // Anchor to the handle's travel area so padding, scaling and
                // window resizing cannot move the tick away from 100%.
                var track = control.handleRect && control.handleRect.parent
                    ? control.handleRect.parent : control.transform;
                var tick = new GameObject("Game dispersion mark").AddComponent<RectTransform>();
                tick.gameObject.layer = track.gameObject.layer;
                tick.SetParent(track, false);
                tick.anchorMin = tick.anchorMax = new Vector2(.5f, 0f);
                tick.pivot = new Vector2(.5f, 1f);
                tick.anchoredPosition = Vector2.zero;
                tick.sizeDelta = new Vector2(2f, stride * .22f);
                var line = tick.gameObject.AddComponent<Image>();
                line.color = Color.white;
                line.raycastTarget = false;

                var label = new GameObject("Game dispersion label").AddComponent<RectTransform>();
                label.gameObject.layer = track.gameObject.layer;
                label.SetParent(track, false);
                label.anchorMin = Vector2.zero;
                label.anchorMax = new Vector2(1f, 0f);
                label.pivot = new Vector2(.5f, 1f);
                label.anchoredPosition = new Vector2(0f, -tick.sizeDelta.y);
                label.sizeDelta = new Vector2(0f, stride * .78f);
                var note = label.gameObject.AddComponent<Text>();
                note.font = title.font;
                note.fontSize = note.resizeTextMaxSize = Math.Max(10, Math.Min(title.fontSize, (int)(stride * .65f)));
                note.resizeTextMinSize = 8;
                note.resizeTextForBestFit = true;
                note.color = Color.white;
                note.raycastTarget = false;
                note.alignment = TextAnchor.UpperCenter;
                note.text = "100% game default";
            }

            internal void Refresh()
            {
                int percent = read();
                if (control.value != percent) control.SetValueWithoutNotify(percent);
                if (displayed == percent) return;
                // Leave the editable number free of units for SliderValueTyping.
                valueText.text = percent.ToString();
                displayed = percent;
            }

            internal void Remove()
            {
                if (control && changed != null) control.onValueChanged.RemoveListener(changed);
                RemoveRow(root);
                root = null;
                control = null;
                changed = null;
                valueText = null;
                displayed = -1;
            }
        }

        private static readonly Option[] options =
        {
            new("Artillery   Shell camera", () => Plugin.FollowEnabled, v => Plugin.FollowEnabled = v),
            new("Artillery   Crew deployment", () => Plugin.CrewEnabled, v => Plugin.CrewEnabled = v),
            new("Artillery   Keyboard aim", () => Plugin.KeyboardAim, v => Plugin.KeyboardAim = v),
            new("Artillery   Recoil affects aim", () => Plugin.RecoilAffectsAim, v => Plugin.RecoilAffectsAim = v),
            new("Artillery   Map marker and controls", () => Plugin.MapMarkerEnabled, v => Plugin.MapMarkerEnabled = v),
            new("Artillery   Terrain-adjusted range", () => Plugin.TerrainRange, v => Plugin.TerrainRange = v),
            new("Artillery   Last impact markers", () => Plugin.ImpactMarkers, v => Plugin.ImpactMarkers = v),
            new("Artillery   Cursor correction (m)", () => Plugin.CursorCorrection, v => Plugin.CursorCorrection = v),
            new("Artillery   Directional correction", () => Plugin.DirectionalCorrection, v => Plugin.DirectionalCorrection = v),
            new("Artillery   Post-impact camera zoom", () => Plugin.PostImpactZoom, v => Plugin.PostImpactZoom = v)
        };
        private static readonly DispersionSlider[] sliders =
        {
            new("Artillery   Single-shot dispersion (%)", () => Plugin.DispersionPercent, v => Plugin.DispersionPercent = v),
            new("Artillery   Salvo dispersion (%)", () => Plugin.SalvoDispersionPercent, v => Plugin.SalvoDispersionPercent = v)
        };
        private static RectTransform content;
        private static int nativeCount, sliderCount, settleUntil, generation, retryAt;
        private static float originalHeight, expandedHeight;
        private static bool ready;

        private static bool PageOpen(SettingsGUI_V2 gui) =>
            gui && gui.isActiveAndEnabled && SettingsGUI_V2.currentOpenedMenu == (int)SettingsPage.gameplay &&
            gui.contentPage && gui.contentPage.gameObject.activeInHierarchy && gui.fillingRoutine == null;

        private static bool CanEdit(int token, GameObject root)
        {
            var gui = SettingsGUI_V2.instance;
            return token == generation && ready && PageOpen(gui) && gui.contentPage == content &&
                root && root.activeInHierarchy && root.transform.parent == content;
        }

        private static void RemoveRow(GameObject root)
        {
            if (!root || root.transform.parent != content) return;
            root.SetActive(false);
            root.transform.SetParent(null, false);
            Object.Destroy(root);
        }

        internal static void Tick()
        {
            var gui = SettingsGUI_V2.instance;
            if (!PageOpen(gui)) { Reset(); retryAt = 0; return; }
            if (Time.frameCount < retryAt) return;
            if (!content || content != gui.contentPage)
            {
                Reset();
                content = gui.contentPage.GetComponent<RectTransform>();
                if (!content) return;
            }
            if (ready)
            {
                if (content.childCount != nativeCount + options.Length + sliderCount ||
                    (sliderCount != 0 && !Plugin.DispersionAvailable) ||
                    !Mathf.Approximately(content.sizeDelta.y, expandedHeight))
                { Reset(); return; }
                foreach (var option in options)
                {
                    if (!option.Control || !option.Root || option.Root.transform.parent != content)
                    { Reset(); return; }
                    bool enabled = option.Read();
                    if (option.Control.isOn != enabled) option.Control.SetIsOnWithoutNotify(enabled);
                }
                foreach (var slider in sliders)
                {
                    if (!slider.Created) continue;
                    if (!slider.Attached) { Reset(); return; }
                    slider.Refresh();
                }
                return;
            }
            if (nativeCount != content.childCount || !Mathf.Approximately(content.sizeDelta.y, originalHeight))
            {
                nativeCount = content.childCount;
                originalHeight = content.sizeDelta.y;
                settleUntil = Time.frameCount + 2;
                return;
            }
            if (nativeCount == 0 || originalHeight <= 0 || Time.frameCount < settleUntil) return;
            try
            {
                float y = -originalHeight;
                foreach (var option in options) y = option.Create(y);
                if (Plugin.DispersionAvailable)
                {
                    // Keep the switches and the other slider usable if one
                    // native row cannot be constructed on the current page.
                    foreach (var slider in sliders)
                    {
                        try { y = slider.Create(y); ++sliderCount; }
                        catch (Exception e)
                        {
                            slider.Remove();
                            Plugin.Report(slider.Label + " layout", e);
                        }
                    }
                }
                expandedHeight = -y;
                content.sizeDelta = new Vector2(content.sizeDelta.x, expandedHeight);
                ready = true;
                Plugin.Info($"Added {options.Length} artillery switches and {sliderCount} dispersion sliders to Gameplay.");
            }
            catch (Exception e)
            {
                Reset();
                retryAt = Time.frameCount + 180;
                Plugin.Report("Gameplay option layout", e);
            }
        }

        internal static void Reset()
        {
            if (content is null) return;
            generation++;
            bool restore = ready && content && Mathf.Approximately(content.sizeDelta.y, expandedHeight);
            ready = false;
            foreach (var option in options) option.Remove();
            foreach (var slider in sliders) slider.Remove();
            if (restore) content.sizeDelta = new Vector2(content.sizeDelta.x, originalHeight);
            content = null;
            nativeCount = sliderCount = settleUntil = 0;
            originalHeight = expandedHeight = 0;
        }
    }
}
