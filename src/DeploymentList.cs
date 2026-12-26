using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // Append to the game's own ScrollRect. The native squad and expanded loadout
    // rows retain their indices, button handlers, selection state and positions.
    internal sealed class DeploymentList
    {
        internal sealed class Entry
        {
            public int Id;
            public int Seat;
            public string Label;
            public Vehicle Gun;
            public bool Ready;
            public Action Click;
        }

        private sealed class Row
        {
            internal Entry Entry;
            internal RectTransform Rect;
            internal Button Button;
            internal Text Text;
            internal UnityAction Press;
        }

        private readonly List<Row> rows = new();
        private RectTransform content;
        private int generation;
        private float originalHeight, appliedHeight;
        private Texture2D dotTexture;
        private Sprite dot;

        private static bool Open(RespawnPanel panel) =>
            panel && RespawnPanel.GUIenabled && !RespawnPanel.IsFactionSelectionOpen &&
            !RespawnPanel.InRespawningView && panel.contentPanel &&
            panel.contentPanel.gameObject.activeInHierarchy;

        internal void Update(List<Entry> entries, bool busy)
        {
            var panel = RespawnPanel.instance;
            if (entries == null || entries.Count == 0 || !Open(panel) || !panel.respawnButtonPrefab)
            {
                Reset();
                return;
            }

            var target = panel.contentPanel.GetComponent<RectTransform>();
            if (!target) { Reset(); return; }
            if (content != target || generation != RespawnPanel.build_generation)
            {
                Reset();
                content = target;
                generation = RespawnPanel.build_generation;
                originalHeight = appliedHeight = target.sizeDelta.y;
            }

            // RefreshCR can clear/recreate rows or resize the scroll area, even
            // when the available batteries haven't changed. Never accumulate
            // our own height or reset the user's current scroll position.
            float currentHeight = content.sizeDelta.y;
            if (!Mathf.Approximately(currentHeight, appliedHeight)) originalHeight = currentHeight;
            int used = 0;
            foreach (var entry in entries)
            {
                if (entry == null || !entry.Gun) continue;
                if (used < rows.Count)
                {
                    var old = rows[used];
                    if (!old.Rect || old.Rect.parent != content || old.Entry.Id != entry.Id ||
                        old.Entry.Gun != entry.Gun || old.Entry.Seat != entry.Seat)
                        Trim(used);
                }
                if (used == rows.Count) rows.Add(Create(panel.respawnButtonPrefab, entry));
                var row = rows[used++];
                row.Entry = entry;
                if (row.Text.text != entry.Label) row.Text.text = entry.Label;
                bool enabled = !busy && entry.Ready && entry.Click != null;
                if (row.Button.interactable != enabled) row.Button.interactable = enabled;
            }
            Trim(used);
            if (used == 0) { Reset(); return; }
            Layout();
        }

        private void Layout()
        {
            // ER2 2.1.2 uses manual placement. Read the bottom of every live
            // native row, including expanded loadouts during their animation.
            float bottom = 0;
            int children = content.childCount;
            for (int i = 0; i < children; i++)
            {
                var child = content.GetChild(i);
                if (!child.gameObject.activeSelf || !child.GetComponent<RespawnButton>()) continue;
                var rect = child.GetComponent<RectTransform>();
                if (rect) bottom = Mathf.Max(bottom, -rect.anchoredPosition.y - rect.rect.yMin);
            }
            var first = rows[0].Rect;
            float firstY = RespawnPanel.GetSquadButtonY(0, -1, 0);
            float stride = firstY - RespawnPanel.GetSquadButtonY(1, -1, 0);
            float gap = Mathf.Max(0, stride - first.rect.height);
            float y = bottom > 0 ? -bottom - gap - first.rect.yMax : firstY;
            // A native refresh can append rows after ours. Move only our own
            // clones to the end so native sibling indices remain meaningful.
            if (first.GetSiblingIndex() != children - rows.Count)
                foreach (var row in rows) row.Rect.SetAsLastSibling();
            foreach (var row in rows)
            {
                var rt = row.Rect;
                if (!Mathf.Approximately(rt.anchoredPosition.y, y))
                    rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, y);
                bottom = -y - rt.rect.yMin;
                y -= rt.rect.height + gap;
            }
            SetHeight(Mathf.Max(originalHeight, bottom + gap));
        }

        private Row Create(GameObject prefab, Entry entry)
        {
            // The stock spawn_title prefab serializes a persistent Press event.
            // RemoveAllListeners alone would still run it. Strip the controller
            // and replace the entire event while the copy is outside the list.
            var clone = Object.Instantiate(prefab);
            try
            {
                clone.SetActive(false);
                clone.name = "ArtilleryCrew_" + entry.Id;
                if (entry.Seat >= 0) clone.name += "_Seat" + entry.Seat;
                var button = clone.GetComponent<Button>();
                var native = clone.GetComponent<RespawnButton>();
                var text = clone.GetComponentInChildren<Text>(true);
                var rect = clone.GetComponent<RectTransform>();
                var image = clone.transform.Find("Image")?.GetComponent<Image>();
                if (!button || !rect || !text || !image) throw new InvalidOperationException("Unsupported spawn_title prefab.");
                button.onClick = new Button.ButtonClickedEvent();
                if (native) Object.DestroyImmediate(native);
                var row = new Row { Entry = entry, Button = button, Rect = rect, Text = text };
                Action click = () =>
                {
                    var e = row.Entry;
                    if (e == null || !e.Ready || !e.Gun || !row.Button || !row.Button.interactable ||
                        !Open(RespawnPanel.instance) || generation != RespawnPanel.build_generation ||
                        !Plugin.InBattle || Plugin.Paused || !row.Rect || row.Rect.parent != content) return;
                    try { e.Click?.Invoke(); }
                    catch (Exception ex) { Plugin.Report("Artillery selection", ex); }
                };
                row.Press = click;
                button.onClick.AddListener(row.Press);
                text.text = entry.Label;
                text.color = Color.white;
                SetIcon(image, entry.Gun);
                rect.SetParent(content, false);
                clone.SetActive(true);
                return row;
            }
            catch
            {
                Object.Destroy(clone);
                throw;
            }
        }

        private void SetIcon(Image image, Vehicle gun)
        {
            bool spg = RoundCamera.IsSpgId(gun.name_id);
            // The stock GUI includes coastal artillery. Rocket batteries use
            // the stock artillery marker and a launcher-specific row label.
            string key = WeaponSupport.IsNaval(gun.name_id) ? "mkr_coastal_artillery_blue" :
                spg ? "mkr_tank_blue" : RoundCamera.IsMortarId(gun.name_id)
                ? "mkr_mortar_blue" : "mkr_artillery_blue";
            Sprite sprite = null;
            try { sprite = ItemsDatabase.LoadAndCacheSprite(key, "er2gui", null); }
            catch (Exception ex) { Plugin.Report("Crew marker " + key, ex); }
            // Other GUI packs may have already loaded the sprites without
            // exposing them through the standard er2gui bundle cache.
            if (!sprite)
            {
                foreach (var loaded in Resources.FindObjectsOfTypeAll<Sprite>())
                {
                    if (loaded && loaded.name == key) { sprite = loaded; break; }
                }
            }
            image.sprite = sprite ? sprite : gun.GetSpawnIcon();
            image.preserveAspect = true;
            if (!spg || !sprite) return;

            // APP-6 armoured artillery = armour capsule + artillery dot. ER2
            // supplies the capsule. Generate only the centre dot at runtime.
            if (!dot)
            {
                const int size = 32;
                dotTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pixels = new Color32[size * size];
                for (int i = 0; i < pixels.Length; i++)
                {
                    float x = i % size - 15.5f, y = i / size - 15.5f;
                    float alpha = Mathf.Clamp01(15.5f - Mathf.Sqrt(x*x + y*y));
                    // The stock blue NATO frame uses white linework on navy.
                    pixels[i] = new Color32(255, 255, 255, (byte)(alpha * 255));
                }
                dotTexture.SetPixels32(pixels);
                dotTexture.Apply(false, true);
                dot = Sprite.Create(dotTexture, new Rect(0, 0, size, size), new Vector2(.5f, .5f));
            }
            var mark = new GameObject("Artillery dot");
            var rt = mark.AddComponent<RectTransform>();
            rt.SetParent(image.transform, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.one * (image.rectTransform.rect.width * .16f);
            var overlay = mark.AddComponent<Image>();
            overlay.sprite = dot;
            overlay.raycastTarget = false;
        }

        private void Trim(int keep)
        {
            for (int i = rows.Count - 1; i >= keep; i--)
            {
                var row = rows[i];
                rows.RemoveAt(i);
                row.Entry = null;
                if (!row.Rect) continue;
                row.Rect.gameObject.SetActive(false);
                if (row.Button) row.Button.onClick.RemoveListener(row.Press);
                row.Rect.SetParent(null, false);
                Object.Destroy(row.Rect.gameObject);
            }
        }

        private void SetHeight(float h)
        {
            var size = content.sizeDelta;
            if (!Mathf.Approximately(size.y, h)) content.sizeDelta = new Vector2(size.x, h);
            appliedHeight = h;
        }

        internal void Reset()
        {
            Trim(0);
            if (content && Mathf.Approximately(content.sizeDelta.y, appliedHeight)) SetHeight(originalHeight);
            content = null;
            if (dot) Object.Destroy(dot);
            if (dotTexture) Object.Destroy(dotTexture);
            dot = null;
            dotTexture = null;
        }
    }
}
