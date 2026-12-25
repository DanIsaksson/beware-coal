using System;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Post-apocalyptic CRT/radio visual filter for custom UI.
    /// Draws scanlines, static noise, amber phosphor tint, vignette,
    /// and occasional signal-disruption glitches — fitting the game's
    /// dark, rustic, post-apocalyptic aesthetic.
    ///
    /// All effects are procedurally drawn (no external textures).
    /// Apply with Begin()/End() around menu drawing, or call individual
    /// methods like DrawScanlines(rect) directly.
    /// </summary>
    internal static class RetroFilter
    {
        // Effect intensity (0 = off, 1 = full)
        private static float _intensity = 0.6f;
        private static bool _enabled = true;

        // Cached noise texture for static effect
        private static Texture2D _noiseTex;
        private static float _nextNoiseUpdate;
        private static int _noiseFrame;

        // Glitch state
        private static float _nextGlitch;
        private static float _glitchUntil;
        private static float _glitchOffset;
        private static bool _glitchActive;

        // Amber phosphor color (warm, radioactive glow)
        internal static readonly Color Amber = new Color(1f, 0.75f, 0.3f);
        internal static readonly Color AmberDim = new Color(0.8f, 0.55f, 0.2f);
        internal static readonly Color RadioactiveGreen = new Color(0.4f, 1f, 0.3f);
        internal static readonly Color StaticGray = new Color(0.7f, 0.7f, 0.65f);

        internal static bool Enabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        internal static float Intensity
        {
            get => _intensity;
            set => _intensity = Mathf.Clamp01(value);
        }

        /// <summary>
        /// Call at the start of menu drawing. Updates glitch state.
        /// </summary>
        internal static void Begin()
        {
            if (!_enabled) return;
            UpdateGlitch();
        }

        /// <summary>
        /// Call at the end of menu drawing, passing the menu's screen rect.
        /// Draws all overlay effects.
        /// </summary>
        internal static void End(Rect screenRect)
        {
            if (!_enabled) return;
            DrawScanlines(screenRect);
            DrawStatic(screenRect);
            DrawVignette(screenRect);
            if (_glitchActive)
                DrawGlitchBars(screenRect);
        }

        /// <summary>
        /// Draws a themed panel background with amber border and subtle glow.
        /// Use instead of GUI.Box for custom menus.
        /// </summary>
        internal static void DrawPanel(Rect rect, Color borderColor, float borderThickness = 2f)
        {
            // Dark semi-transparent background with slight amber tint
            GUI.color = new Color(0.04f, 0.03f, 0.02f, 0.92f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);

            // Subtle inner amber glow at the top
            GUI.color = new Color(1f, 0.6f, 0.15f, 0.04f);
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 30f), Texture2D.whiteTexture);

            // Border
            GUI.color = borderColor;
            float t = borderThickness;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y + rect.height - t, rect.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, t, rect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x + rect.width - t, rect.y, t, rect.height), Texture2D.whiteTexture);

            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws horizontal CRT scanlines across the given rect.
        /// </summary>
        internal static void DrawScanlines(Rect rect)
        {
            if (!_enabled || _intensity <= 0f) return;

            float alpha = 0.06f * _intensity;
            GUI.color = new Color(0f, 0f, 0f, alpha);

            float lineHeight = 3f;
            for (float y = rect.y; y < rect.y + rect.height; y += lineHeight)
            {
                GUI.DrawTexture(new Rect(rect.x, y, rect.width, 1f), Texture2D.whiteTexture);
            }

            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws animated static/noise across the given rect.
        /// Updates the noise texture a few times per second for a flickering effect.
        /// </summary>
        internal static void DrawStatic(Rect rect)
        {
            if (!_enabled || _intensity <= 0f) return;

            // Update noise texture ~8 times per second
            if (Time.unscaledTime >= _nextNoiseUpdate)
            {
                _nextNoiseUpdate = Time.unscaledTime + 0.12f;
                UpdateNoiseTexture();
            }

            if (_noiseTex == null) return;

            // Draw noise tiled across the rect with low alpha
            float alpha = 0.04f * _intensity;
            GUI.color = new Color(1f, 1f, 1f, alpha);

            int tileSize = 128;
            for (int x = (int)rect.x; x < rect.x + rect.width; x += tileSize)
            {
                for (int y = (int)rect.y; y < rect.y + rect.height; y += tileSize)
                {
                    float w = Mathf.Min(tileSize, rect.x + rect.width - x);
                    float h = Mathf.Min(tileSize, rect.y + rect.height - y);
                    GUI.DrawTexture(new Rect(x, y, w, h), _noiseTex);
                }
            }

            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws a vignette (darkened edges) around the given rect.
        /// </summary>
        internal static void DrawVignette(Rect rect)
        {
            if (!_enabled || _intensity <= 0f) return;

            float vignetteSize = 40f;
            float alpha = 0.15f * _intensity;

            // Top edge
            for (int i = 0; i < vignetteSize; i += 4)
            {
                float a = alpha * (1f - (float)i / vignetteSize);
                GUI.color = new Color(0f, 0f, 0f, a);
                GUI.DrawTexture(new Rect(rect.x, rect.y + i, rect.width, 4f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(rect.x, rect.y + rect.height - i - 4f, rect.width, 4f), Texture2D.whiteTexture);
            }

            // Left/right edges
            for (int i = 0; i < vignetteSize; i += 4)
            {
                float a = alpha * (1f - (float)i / vignetteSize);
                GUI.color = new Color(0f, 0f, 0f, a);
                GUI.DrawTexture(new Rect(rect.x + i, rect.y, 4f, rect.height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(rect.x + rect.width - i - 4f, rect.y, 4f, rect.height), Texture2D.whiteTexture);
            }

            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws a subtle amber phosphor glow overlay on the given rect.
        /// Use sparingly — best for headers and highlights.
        /// </summary>
        internal static void DrawPhosphorGlow(Rect rect, float alpha = 0.03f)
        {
            if (!_enabled) return;
            GUI.color = new Color(1f, 0.7f, 0.25f, alpha * _intensity);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws the title bar of a menu with the retro styling.
        /// </summary>
        internal static void DrawTitleBar(Rect rect, string title, GUIStyle style)
        {
            // Dark background with amber underline
            GUI.color = new Color(0.08f, 0.05f, 0.02f, 0.95f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);

            // Amber underline
            GUI.color = new Color(1f, 0.65f, 0.15f, 0.8f);
            GUI.DrawTexture(new Rect(rect.x, rect.y + rect.height - 2f, rect.width, 2f), Texture2D.whiteTexture);

            // Title text with slight glow
            GUI.color = new Color(1f, 0.8f, 0.4f, 1f);
            GUI.Label(rect, title, style);
            GUI.color = Color.white;
        }

        // --- Private helpers ---

        private static void UpdateGlitch()
        {
            if (Time.unscaledTime >= _nextGlitch)
            {
                // Random interval between 3-8 seconds
                _nextGlitch = Time.unscaledTime + 3f + (float)NewRandom() * 5f;
                _glitchActive = true;
                _glitchUntil = Time.unscaledTime + 0.15f;
                _glitchOffset = ((float)NewRandom() - 0.5f) * 20f;
            }

            if (_glitchActive && Time.unscaledTime >= _glitchUntil)
            {
                _glitchActive = false;
            }
        }

        private static void DrawGlitchBars(Rect rect)
        {
            // Horizontal displacement bars during a glitch
            float alpha = 0.08f * _intensity;
            GUI.color = new Color(1f, 0.3f, 0.1f, alpha);

            int barCount = 3;
            for (int i = 0; i < barCount; i++)
            {
                float y = rect.y + (float)NewRandom() * rect.height;
                float h = 2f + (float)NewRandom() * 4f;
                float xOffset = _glitchOffset * ((float)NewRandom() - 0.5f);
                GUI.DrawTexture(new Rect(rect.x + xOffset, y, rect.width, h), Texture2D.whiteTexture);
            }

            GUI.color = Color.white;
        }

        private static void UpdateNoiseTexture()
        {
            if (_noiseTex == null)
            {
                _noiseTex = new Texture2D(128, 128, TextureFormat.RGBA32, false);
                _noiseTex.wrapMode = TextureWrapMode.Repeat;
                _noiseTex.filterMode = FilterMode.Point;
            }

            // Generate random grayscale noise
            Color[] pixels = new Color[128 * 128];
            _noiseFrame++;
            int seed = _noiseFrame * 7919;
            for (int i = 0; i < pixels.Length; i++)
            {
                seed = seed * 1103515245 + 12345;
                float val = ((seed >> 16) & 0xFF) / 255f;
                // Mostly dark with occasional bright spots (radio static)
                val = val > 0.85f ? 1f : val * 0.3f;
                pixels[i] = new Color(val, val, val, 1f);
            }
            _noiseTex.SetPixels(pixels);
            _noiseTex.Apply();
        }

        // Simple deterministic random for visual effects
        private static int _randomSeed = 12345;
        private static double NewRandom()
        {
            _randomSeed = _randomSeed * 1103515245 + 12345;
            return ((_randomSeed >> 16) & 0x7FFF) / 32767.0;
        }
    }
}
