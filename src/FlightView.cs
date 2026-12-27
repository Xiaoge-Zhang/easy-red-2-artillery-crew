using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // A separate, untagged world camera. The player's camera remains exclusively
    // under ER2 control, including when the scope has its own render target.
    internal sealed class FlightView
    {
        private readonly FlightAudio audio = new();
        private readonly FlightSounds sounds = new();
        private GameObject root;
        private Camera follow;
        private RenderTexture surface;
        private GameObject overlayRoot;
        private Canvas overlay, hudHost;
        private bool needsHost;
        private int retryHostAt;
        private RawImage image;
        private GameObject shellPanel;
        private Texture2D shellImage;
        private float shownCaliber;
        internal Camera RenderLens => follow;
        internal Camera ListeningLens => audio.Active ? follow : null;
        internal void PlayFlight(Vector3 velocity, float dt, bool launch, bool navalSalvo)
        {
            // A disabled or unavailable camera listener leaves the whole
            // soundscape at the gun, including normal explosion timing.
            if (!audio.Active) { StopFlight(); return; }
            sounds.Tick(root, MathF.Sqrt(velocity.sqrMagnitude), velocity.y, dt, launch, navalSalvo);
        }
        internal void StopFlight() => sounds.Reset();
        internal Canvas Overlay => (!needsHost || (hudHost && hudHost.isActiveAndEnabled)) &&
            overlay && overlay.isActiveAndEnabled && image && image.isActiveAndEnabled
            ? overlay : null;
        private int width, height, started, presented;
        private bool showingImpact;

        internal void Present(Camera source, Vector3 position, Quaternion rotation, bool impacted)
        {
            int w = Screen.width, h = Screen.height;
            if (w < 1 || h < 1) { Reset(); return; }
            if (!follow || !surface || width != w || height != h)
            {
                Reset();
                width = w;
                height = h;
                // UI stays in display pixels independently of the world-render budget.
                double scale = Math.Min(1d, Math.Sqrt(Plugin.FlightPixelBudget / ((double)w * h)));
                int rw = Math.Max(1, (int)Math.Round(w * scale));
                int rh = Math.Max(1, (int)Math.Round(h * scale));
                // The UI shader blends by alpha. Use a target with no alpha
                // channel so the underlying sight can never bleed through.
                bool opaque = false;
                try
                {
                    opaque = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
                        && CreateSurface(rw, rh, RenderTextureFormat.RGB111110Float);
                }
                catch (Exception e)
                {
                    if (surface) { surface.Release(); Object.Destroy(surface); }
                    surface = null;
                    Plugin.Warn("Using default flight render target: " + e.Message);
                }
                if (!opaque && !CreateSurface(rw, rh, RenderTextureFormat.Default))
                    throw new InvalidOperationException("Could not create flight render target.");
                root = new GameObject("Artillery flight view");
                root.SetActive(false);
                follow = root.AddComponent<Camera>();
                follow.targetTexture = surface;
                follow.nearClipPlane = .2f;
                follow.farClipPlane = Math.Max(3000f, source.farClipPlane);
                follow.fieldOfView = 62f;
                audio.Prepare(root);
                try { MatchSmoothing(source); }
                catch (Exception e) { Plugin.Warn("Flight antialiasing unavailable: " + e.Message); }
                if (opaque) TryOverlay();
                started = Time.frameCount;
                Plugin.Info($"Flight view created at {rw}x{rh} for {w}x{h}, canvas={Overlay != null}.");
            }
            // F1, scene loading and HUD replacement can temporarily remove the
            // screen canvas. Keep following the shot while the GUI recovers.
            else if (needsHost && !Overlay && Time.frameCount >= retryHostAt)
                TryOverlay();
            follow.transform.SetPositionAndRotation(position, rotation);
            if (!root.activeSelf) root.SetActive(true);
            audio.Tick();
            showingImpact = impacted;
        }

        private bool CreateSurface(int w, int h, RenderTextureFormat format)
        {
            surface = new RenderTexture(w, h, 24, format)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            if (surface.Create()) return true;
            surface.Release();
            Object.Destroy(surface);
            surface = null;
            return false;
        }

        private void MatchSmoothing(Camera source)
        {
            // ER2 applies SMAA on its own URP camera. Avoid copying the
            // scope's camera stack, depth of field and other scene volumes.
            var original = source.GetComponent<UniversalAdditionalCameraData>();
            if (!original || original.antialiasing == AntialiasingMode.None) return;
            var data = CameraExtensions.GetUniversalAdditionalCameraData(follow);
            if (!data) return;
            data.volumeLayerMask = default;
            data.antialiasing = original.antialiasing == AntialiasingMode.TemporalAntiAliasing
                ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : original.antialiasing;
            data.antialiasingQuality = original.antialiasingQuality;
            data.renderPostProcessing = true;
            Plugin.Info($"Flight edge smoothing: {data.antialiasing} ({data.antialiasingQuality}).");
        }

        private static Canvas ScreenHost(Transform child)
        {
            var parent = child ? child.GetComponentInParent<Canvas>() : null;
            var host = parent ? parent.rootCanvas : null;
            return host && host.isActiveAndEnabled && host.renderMode != RenderMode.WorldSpace ? host : null;
        }

        private void TryOverlay()
        {
            retryHostAt = Time.frameCount + 15;
            try
            {
                if (!overlayRoot)
                {
                    overlayRoot = new GameObject("Artillery flight HUD");
                    overlay = overlayRoot.AddComponent<Canvas>();
                    needsHost = overlay.renderMode != RenderMode.ScreenSpaceOverlay;
                }
                overlayRoot.SetActive(false);
                if (needsHost)
                {
                    // Some builds create world-space canvases and expose no
                    // renderMode setter. Inherit the game's screen canvas, but
                    // only own, sort, resize or destroy this full-screen child.
                    var host = ScreenHost(PlayerGUI.canvasRect);
                    if (!host && UIBindingHelper.instance)
                        host = ScreenHost(UIBindingHelper.instance.transform);
                    if (!host) return;
                    hudHost = host;
                    overlayRoot.layer = host.gameObject.layer;
                    overlayRoot.transform.SetParent(host.transform, false);
                    var rect = overlayRoot.GetComponent<RectTransform>();
                    rect.localScale = new Vector3(1f, 1f, 1f);
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = new Vector2(1f, 1f);
                    rect.anchoredPosition = rect.sizeDelta = Vector2.zero;
                    overlay.overrideSorting = true;
                }
                overlay.sortingOrder = 32000;
                if (!image) CreateImage();
                image.gameObject.layer = overlayRoot.layer;
                if (shellPanel) shellPanel.layer = overlayRoot.layer;
                overlayRoot.SetActive(true);
            }
            catch (Exception e)
            {
                ClearOverlay();
                Plugin.Warn("Using flight overlay fallback: " + e.Message);
            }
        }

        private void CreateImage()
        {
            var panel = new GameObject("Flight image");
            panel.transform.SetParent(overlayRoot.transform, false);
            image = panel.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = surface;
            var rect = image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(1f, 1f);
            rect.anchoredPosition = rect.sizeDelta = Vector2.zero;
        }

        // ER2 can skip creating a tracer outside the gunner camera's view.
        // In that gap, show a small rear profile at the actual focus of this
        // camera. It is part of the flight display only, never a world object.
        internal void ShowMissingShell(float caliber)
        {
            if (caliber == shownCaliber && (caliber == 0f || (shellPanel && shellPanel.activeSelf) || !Overlay)) return;
            if (caliber <= 0f || !float.IsFinite(caliber))
            {
                if (shellPanel) shellPanel.SetActive(false);
                shownCaliber = 0f;
                return;
            }
            if (!shellImage) shellImage = ShellProfile();
            shownCaliber = caliber;
            if (!Overlay)
            {
                if (shellPanel) shellPanel.SetActive(false);
                return;
            }
            if (!shellPanel)
            {
                shellPanel = new GameObject("Flight shell profile");
                shellPanel.SetActive(false);
                shellPanel.layer = overlayRoot.layer;
                shellPanel.transform.SetParent(overlayRoot.transform, false);
                var profile = shellPanel.AddComponent<RawImage>();
                profile.raycastTarget = false;
                profile.texture = shellImage;
            }
            // At 62 degrees vertical FOV, 5.6 m spans about 6.73 m.
            // Anchor the centre of the casing, leaving room for a soft wake.
            float h = Math.Clamp(caliber / 6730f, .008f, .023f) * 1.5f;
            float halfWidth = .5f * h * height / width;
            var rect = shellPanel.GetComponent<RawImage>().rectTransform;
            rect.anchorMin = new Vector2(.5f - halfWidth, .5f - 1.5f * h);
            rect.anchorMax = new Vector2(.5f + halfWidth, .5f + .5f * h);
            rect.anchoredPosition = rect.sizeDelta = Vector2.zero;
            shellPanel.SetActive(true);
        }

        private static Texture2D ShellProfile()
        {
            const int n = 48;
            var pixels = new Color32[n * n * 2];
            for (int y = 0; y < n * 2; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + .5f - n * .5f) / 16f, v = (y + .5f - n * 1.5f) / 16f;
                float r = MathF.Sqrt(u * u + v * v);
                float smoke = v < 0f ? MathF.Exp(-3f * u * u) * Math.Max(0f, 1f + v / 4f) : 0f;
                pixels[y * n + x] = r > 1f ? new Color32(219, 210, 186, (byte)(90f * smoke)) :
                    r > .87f ? new Color32(52, 48, 39, 255) :
                    r > .75f ? new Color32(169, 149, 107, 255) : new Color32(76, 72, 60, 255);
            }
            var texture = new Texture2D(n, n * 2, TextureFormat.RGBA32, true)
                { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private void ClearOverlay()
        {
            if (overlayRoot)
            {
                overlayRoot.SetActive(false);
                if (image) image.texture = null;
                Object.Destroy(overlayRoot);
            }
            image = null;
            if (shellImage) Object.Destroy(shellImage);
            shellImage = null;
            shellPanel = null;
            shownCaliber = 0f;
            overlayRoot = null;
            overlay = null;
            hudHost = null;
            needsHost = false;
        }

        internal void Draw()
        {
            // Repaint over the completed scope/HUD. Do not blend with the scope
            // even on pipelines that write zero alpha into opaque world pixels.
            if (!surface || Time.frameCount == started || Event.current.type != EventType.Repaint) return;
            if (Overlay) { ++presented; return; }
            Color color = GUI.color;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -32000;
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(0, 0, width, height), surface, ScaleMode.StretchToFill, false);
                if (shownCaliber > 0f && shellImage)
                {
                    float size = Math.Clamp(shownCaliber / 6730f, .008f, .023f) * 1.5f * height;
                    GUI.DrawTexture(new Rect((width - size) * .5f, (height - size) * .5f, size, 2f * size), shellImage);
                }
                ++presented;
            }
            finally { GUI.depth = depth; GUI.color = color; }
        }

        internal void Reset()
        {
            StopFlight();
            audio.Reset();
            ClearOverlay();
            var oldRoot = root;
            var oldSurface = surface;
            var oldCamera = follow;
            root = null;
            surface = null;
            follow = null;
            if (oldRoot)
            {
                oldRoot.SetActive(false);
                if (oldCamera) oldCamera.targetTexture = null;
                Object.Destroy(oldRoot);
                Plugin.Info($"Flight view closed after {presented} repaints, impact={showingImpact}.");
            }
            if (oldSurface)
            {
                oldSurface.Release();
                Object.Destroy(oldSurface);
            }
            presented = 0;
            showingImpact = false;
        }
    }
}
