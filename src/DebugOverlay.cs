using System;
using System.Text;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Debug overlay showing FPS, car telemetry, position, and input values.
    /// Toggle with the configured hotkey (default F1).
    /// </summary>
    internal static class DebugOverlay
    {
        private static GUIStyle _labelStyle;
        private static GUIStyle _valueStyle;
        private static float _fps;
        private static float _nextFpsUpdate;
        private static int _frameCount;
        private static float _frameTimeAccum;

        // Cached references
        private static Component _carData;
        private static float _nextCarDataSearch;

        public static void Draw()
        {
            EnsureStyles();
            UpdateFps();
            RefreshCarReferences();

            const float w = 320f;
            const float lh = 20f;
            const float padTop = 8f;
            const float padBottom = 8f;
            const float gap = 4f;

            // --- Measure pass: calculate total content height ---
            Rigidbody carRb = CarReset.CarRigidbody;
            float contentH = padTop;
            contentH += lh; // === DEBUG ===
            contentH += lh; // FPS
            contentH += lh; // Scene
            contentH += gap;
            contentH += lh; // --- Vehicle ---
            contentH += _carData != null ? 8 * lh : lh; // 8 vehicle rows or "not found"
            if (carRb != null)
            {
                contentH += gap;
                contentH += lh; // --- Position ---
                contentH += 5 * lh; // X, Y, Z, Heading, Velocity
            }
            contentH += gap;
            contentH += lh; // --- Road Network ---
            contentH += lh; // Road points
            contentH += gap;
            contentH += lh; // --- Input ---
            contentH += 4 * lh; // Horizontal, Vertical, Mouse X, Mouse Y
            if (CarReset.HasRecentStatus)
            {
                contentH += gap;
                contentH += lh; // Reset status
            }
            contentH += padBottom;

            float h = contentH;
            Rect box = new Rect(10f, 10f, w, h);

            // Background
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = Color.white;
            Plugin.DrawBorder(box, new Color(0.3f, 1f, 0.3f, 0.8f), 1);

            // --- Draw pass ---
            float y = box.y + padTop;

            DrawSection(box, ref y, lh, "=== DEBUG ===", new Color(0.3f, 1f, 0.3f));

            // FPS
            DrawRow(box, ref y, lh, "FPS", _fps.ToString("0"));
            DrawRow(box, ref y, lh, "Scene", UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);

            y += gap;
            DrawSection(box, ref y, lh, "--- Vehicle ---", new Color(1f, 0.85f, 0.4f));

            if (_carData != null)
            {
                try
                {
                    var t = _carData.GetType();
                    DrawRow(box, ref y, lh, "Speed", GetFloat(t, "car_speed_kmh").ToString("0") + " km/h");
                    DrawRow(box, ref y, lh, "RPM", GetFloat(t, "car_rpm").ToString("0"));
                    DrawRow(box, ref y, lh, "Gear", GetInt(t, "car_gear").ToString());
                    DrawRow(box, ref y, lh, "Steer", GetFloat(t, "car_steer").ToString("0.00"));
                    DrawRow(box, ref y, lh, "Throttle", GetFloat(t, "car_accel").ToString("0.00"));
                    DrawRow(box, ref y, lh, "Brake", GetFloat(t, "car_brake").ToString("0.00"));
                    DrawRow(box, ref y, lh, "RL Slip", GetFloat(t, "RLwheelSlip").ToString("0.00"));
                    DrawRow(box, ref y, lh, "RR Slip", GetFloat(t, "RRwheelSlip").ToString("0.00"));
                }
                catch (Exception ex)
                {
                    DrawRow(box, ref y, lh, "Error", ex.Message);
                }
            }
            else
            {
                DrawRow(box, ref y, lh, "Vehicle", "not found");
            }

            // Position
            if (carRb != null)
            {
                Vector3 pos = carRb.position;
                y += gap;
                DrawSection(box, ref y, lh, "--- Position ---", new Color(1f, 0.85f, 0.4f));
                DrawRow(box, ref y, lh, "X", pos.x.ToString("0.0"));
                DrawRow(box, ref y, lh, "Y", pos.y.ToString("0.0"));
                DrawRow(box, ref y, lh, "Z", pos.z.ToString("0.0"));
                DrawRow(box, ref y, lh, "Heading", carRb.transform.eulerAngles.y.ToString("0"));
                DrawRow(box, ref y, lh, "Velocity", carRb.velocity.magnitude.ToString("0.0") + " m/s");
            }

            // Road network info
            y += gap;
            DrawSection(box, ref y, lh, "--- Road Network ---", new Color(1f, 0.85f, 0.4f));
            DrawRow(box, ref y, lh, "Road points", RoadNetwork.PointCount.ToString());

            // Input axes
            y += gap;
            DrawSection(box, ref y, lh, "--- Input ---", new Color(1f, 0.85f, 0.4f));
            try
            {
                DrawRow(box, ref y, lh, "Horizontal", Input.GetAxis("Horizontal").ToString("0.00"));
                DrawRow(box, ref y, lh, "Vertical", Input.GetAxis("Vertical").ToString("0.00"));
                DrawRow(box, ref y, lh, "Mouse X", Input.GetAxis("Mouse X").ToString("0.00"));
                DrawRow(box, ref y, lh, "Mouse Y", Input.GetAxis("Mouse Y").ToString("0.00"));
            }
            catch { }

            // Car reset status
            if (CarReset.HasRecentStatus)
            {
                y += gap;
                DrawRow(box, ref y, lh, "Reset", CarReset.LastStatus, new Color(0.3f, 1f, 1f));
            }
        }

        private static void EnsureStyles()
        {
            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };
                _labelStyle.normal.textColor = new Color(0.7f, 0.7f, 0.7f);
            }
            if (_valueStyle == null)
            {
                _valueStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.UpperRight };
                _valueStyle.normal.textColor = Color.white;
            }
        }

        private static void UpdateFps()
        {
            _frameCount++;
            _frameTimeAccum += Time.unscaledDeltaTime;
            if (Time.unscaledTime >= _nextFpsUpdate)
            {
                _fps = _frameCount / Math.Max(_frameTimeAccum, 0.001f);
                _frameCount = 0;
                _frameTimeAccum = 0f;
                _nextFpsUpdate = Time.unscaledTime + 0.5f;
            }
        }

        private static void RefreshCarReferences()
        {
            if (Time.unscaledTime < _nextCarDataSearch)
                return;
            _nextCarDataSearch = Time.unscaledTime + 2f;

            if (_carData == null)
            {
                try
                {
                    _carData = UnityEngine.Object.FindObjectOfType(GetTypeByName("GetCarData")) as Component;
                }
                catch { }
            }
        }

        private static Type GetTypeByName(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type t = assembly.GetType(name);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        private static float GetFloat(Type t, string field)
        {
            var f = t.GetField(field);
            return f != null ? (float)f.GetValue(_carData) : 0f;
        }

        private static int GetInt(Type t, string field)
        {
            var f = t.GetField(field);
            return f != null ? (int)f.GetValue(_carData) : 0;
        }

        private static void DrawSection(Rect box, ref float y, float lh, string text, Color color)
        {
            GUIStyle style = new GUIStyle(_labelStyle);
            style.normal.textColor = color;
            style.fontStyle = FontStyle.Bold;
            GUI.Label(new Rect(box.x + 10f, y, box.width - 20f, lh), text, style);
            y += lh;
        }

        private static void DrawRow(Rect box, ref float y, float lh, string label, string value)
        {
            DrawRow(box, ref y, lh, label, value, Color.white);
        }

        private static void DrawRow(Rect box, ref float y, float lh, string label, string value, Color valueColor)
        {
            GUI.Label(new Rect(box.x + 10f, y, box.width * 0.5f, lh), label, _labelStyle);
            GUIStyle vs = new GUIStyle(_valueStyle);
            vs.normal.textColor = valueColor;
            GUI.Label(new Rect(box.x + box.width * 0.5f, y, box.width * 0.5f - 10f, lh), value, vs);
            y += lh;
        }
    }
}
