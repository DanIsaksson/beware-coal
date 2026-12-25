using System;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Procedurally draws controller button icons for UI hints.
    /// No external textures — all shapes drawn with GUI.DrawTexture.
    ///
    /// Supports XInput layout (Xbox/8BitDo X-mode) and DirectInput layout.
    /// Detects controller type automatically via XInputGamepad.HasAnyDevice().
    /// </summary>
    internal static class ButtonIcons
    {
        // Button visual size
        private const float ButtonSize = 22f;
        private const float SmallButtonSize = 18f;

        // Colors
        private static readonly Color FaceButtonBg = new Color(0.15f, 0.12f, 0.08f, 0.95f);
        private static readonly Color FaceButtonBorder = new Color(1f, 0.7f, 0.25f, 0.9f);
        private static readonly Color FaceButtonText = new Color(1f, 0.85f, 0.5f, 1f);
        private static readonly Color BumperBg = new Color(0.12f, 0.1f, 0.07f, 0.95f);
        private static readonly Color DpadColor = new Color(0.8f, 0.6f, 0.25f, 0.9f);

        // Xbox face button colors (subtle, thematic)
        private static readonly Color XboxA = new Color(0.4f, 0.8f, 0.3f, 1f);   // green
        private static readonly Color XboxB = new Color(0.9f, 0.3f, 0.2f, 1f);   // red
        private static readonly Color XboxX = new Color(0.3f, 0.5f, 0.9f, 1f);   // blue
        private static readonly Color XboxY = new Color(0.95f, 0.8f, 0.2f, 1f);  // yellow

        private static GUIStyle _labelStyle;

        /// <summary>
        /// Draws a face button icon (A, B, X, Y) as a circle with a letter.
        /// </summary>
        internal static void DrawFaceButton(Rect position, string label, Color? tint = null)
        {
            EnsureStyle();
            float size = Mathf.Min(position.width, position.height);
            Vector2 center = new Vector2(position.x + position.width / 2f, position.y + position.height / 2f);
            float radius = size / 2f;

            Color bg = tint ?? FaceButtonBg;
            Color border = tint ?? FaceButtonBorder;

            // Draw circle (approximated with overlapping rectangles)
            DrawCircle(center, radius, bg);
            DrawCircleOutline(center, radius, border, 1.5f);

            // Draw letter
            Color textColor = tint ?? FaceButtonText;
            var style = new GUIStyle(_labelStyle);
            style.normal.textColor = textColor;
            style.fontSize = 12;
            style.alignment = TextAnchor.MiddleCenter;
            GUI.Label(new Rect(position.x, position.y, position.width, position.height), label, style);
        }

        /// <summary>
        /// Draws a bumper icon (LB/RB) as a rounded horizontal bar.
        /// </summary>
        internal static void DrawBumper(Rect position, string label)
        {
            EnsureStyle();

            // Rounded bar shape
            GUI.color = BumperBg;
            GUI.DrawTexture(position, Texture2D.whiteTexture);

            // Border
            GUI.color = FaceButtonBorder;
            float t = 1.5f;
            GUI.DrawTexture(new Rect(position.x, position.y, position.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x, position.y + position.height - t, position.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x, position.y, t, position.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x + position.width - t, position.y, t, position.height), Texture2D.whiteTexture);

            // Label
            var style = new GUIStyle(_labelStyle);
            style.normal.textColor = FaceButtonText;
            style.fontSize = 10;
            style.alignment = TextAnchor.MiddleCenter;
            GUI.Label(position, label, style);
            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws a small pill-shaped button (Start/Select/Back).
        /// </summary>
        internal static void DrawPillButton(Rect position, string label)
        {
            EnsureStyle();

            GUI.color = BumperBg;
            GUI.DrawTexture(position, Texture2D.whiteTexture);

            GUI.color = FaceButtonBorder;
            float t = 1f;
            GUI.DrawTexture(new Rect(position.x, position.y, position.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x, position.y + position.height - t, position.width, t), Texture2D.whiteTexture);

            var style = new GUIStyle(_labelStyle);
            style.normal.textColor = FaceButtonText;
            style.fontSize = 9;
            style.alignment = TextAnchor.MiddleCenter;
            GUI.Label(position, label, style);
            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws a D-pad cross icon.
        /// </summary>
        internal static void DrawDpad(Rect position)
        {
            float size = Mathf.Min(position.width, position.height);
            float armThickness = size * 0.35f;
            float centerX = position.x + position.width / 2f;
            float centerY = position.y + position.height / 2f;

            GUI.color = DpadColor;

            // Horizontal arm
            GUI.DrawTexture(new Rect(centerX - size / 2f, centerY - armThickness / 2f, size, armThickness), Texture2D.whiteTexture);
            // Vertical arm
            GUI.DrawTexture(new Rect(centerX - armThickness / 2f, centerY - size / 2f, armThickness, size), Texture2D.whiteTexture);

            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws an analog stick icon (circle with inner dot).
        /// </summary>
        internal static void DrawAnalogStick(Rect position, string label = "")
        {
            EnsureStyle();
            float size = Mathf.Min(position.width, position.height);
            Vector2 center = new Vector2(position.x + position.width / 2f, position.y + position.height / 2f);
            float radius = size / 2f;

            // Outer ring
            DrawCircleOutline(center, radius, FaceButtonBorder, 1.5f);
            // Inner dot
            DrawCircle(center, radius * 0.4f, FaceButtonBorder);

            if (!string.IsNullOrEmpty(label))
            {
                var style = new GUIStyle(_labelStyle);
                style.normal.textColor = FaceButtonText;
                style.fontSize = 8;
                style.alignment = TextAnchor.MiddleCenter;
                GUI.Label(new Rect(position.x, position.y + position.height + 1f, position.width, 12f), label, style);
            }
        }

        /// <summary>
        /// Draws a trigger icon (LT/RT) as a curved shape.
        /// </summary>
        internal static void DrawTrigger(Rect position, string label)
        {
            EnsureStyle();

            GUI.color = BumperBg;
            GUI.DrawTexture(position, Texture2D.whiteTexture);

            GUI.color = FaceButtonBorder;
            float t = 1.5f;
            GUI.DrawTexture(new Rect(position.x, position.y, position.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x, position.y, t, position.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x + position.width - t, position.y, t, position.height), Texture2D.whiteTexture);

            var style = new GUIStyle(_labelStyle);
            style.normal.textColor = FaceButtonText;
            style.fontSize = 10;
            style.alignment = TextAnchor.MiddleCenter;
            GUI.Label(position, label, style);
            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws a keyboard key icon.
        /// </summary>
        internal static void DrawKeyCap(Rect position, string label)
        {
            EnsureStyle();

            GUI.color = new Color(0.2f, 0.18f, 0.14f, 0.95f);
            GUI.DrawTexture(position, Texture2D.whiteTexture);

            GUI.color = new Color(0.6f, 0.5f, 0.35f, 0.8f);
            float t = 1f;
            GUI.DrawTexture(new Rect(position.x, position.y, position.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x, position.y + position.height - t, position.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x, position.y, t, position.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(position.x + position.width - t, position.y, t, position.height), Texture2D.whiteTexture);

            var style = new GUIStyle(_labelStyle);
            style.normal.textColor = new Color(0.9f, 0.85f, 0.7f, 1f);
            style.fontSize = 10;
            style.alignment = TextAnchor.MiddleCenter;
            GUI.Label(position, label, style);
            GUI.color = Color.white;
        }

        /// <summary>
        /// Gets the display label for a face button based on controller type.
        /// XInput: A/B/X/Y. The user's 8BitDo has different physical labels.
        /// </summary>
        internal static string GetFaceLabel(int xinputButton)
        {
            // xinputButton: 0=A, 1=B, 2=X, 3=Y
            switch (xinputButton)
            {
                case 0: return "A";
                case 1: return "B";
                case 2: return "X";
                case 3: return "Y";
                default: return "?";
            }
        }

        /// <summary>
        /// Gets the color for an Xbox face button.
        /// </summary>
        internal static Color GetFaceColor(string label)
        {
            switch (label)
            {
                case "A": return XboxA;
                case "B": return XboxB;
                case "X": return XboxX;
                case "Y": return XboxY;
                default: return FaceButtonText;
            }
        }

        // --- Private drawing helpers ---

        private static void EnsureStyle()
        {
            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold
                };
            }
        }

        /// <summary>
        /// Draws a filled circle using horizontal scanline rectangles.
        /// </summary>
        private static void DrawCircle(Vector2 center, float radius, Color color)
        {
            GUI.color = color;
            int steps = Mathf.CeilToInt(radius * 2f);
            for (int i = 0; i < steps; i++)
            {
                float y = center.y - radius + (float)i;
                float dy = y - center.y;
                float halfWidth = Mathf.Sqrt(Mathf.Max(0f, radius * radius - dy * dy));
                GUI.DrawTexture(new Rect(center.x - halfWidth, y, halfWidth * 2f, 1f), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
        }

        /// <summary>
        /// Draws a circle outline using small rectangles around the perimeter.
        /// </summary>
        private static void DrawCircleOutline(Vector2 center, float radius, Color color, float thickness)
        {
            GUI.color = color;
            int segments = Mathf.Max(16, Mathf.CeilToInt(radius * 3f));
            for (int i = 0; i < segments; i++)
            {
                float angle = (float)i / segments * Mathf.PI * 2f;
                float x = center.x + Mathf.Cos(angle) * radius;
                float y = center.y + Mathf.Sin(angle) * radius;
                GUI.DrawTexture(new Rect(x - thickness / 2f, y - thickness / 2f, thickness, thickness), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
        }
    }
}
