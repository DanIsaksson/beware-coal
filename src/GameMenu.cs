using System;
using System.Collections.Generic;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// In-game menu styled to match BEWARE's gritty aesthetic.
    /// Sections: Teleport, PlayerPrefs Editor, Free Camera, Car Reset.
    /// Toggle with the configured hotkey (default F2).
    /// </summary>
    internal static class GameMenu
    {
        private enum Tab { Teleport, Prefs, Camera, Car }
        private static Tab _currentTab = Tab.Teleport;
        private static Vector2 _scrollPos;
        private static Vector2 _tabScrollPos;
        private static string _statusMessage = string.Empty;
        private static float _statusUntil;

        // Teleport locations (name, position, heading)
        private static readonly List<TeleportSpot> _teleportSpots = new List<TeleportSpot>
        {
            new TeleportSpot("Reset to nearest road", Vector3.zero, -1f, true),
        };

        // Custom teleport coordinates
        private static string _customX = "0";
        private static string _customY = "5";
        private static string _customZ = "0";

        // PlayerPrefs editing
        private static string _prefsNewKey = "";
        private static string _prefsNewValue = "";
        private static List<string> _prefsKeys = new List<string>();
        private static float _nextPrefsRefresh;

        private static GUIStyle _titleStyle;
        private static GUIStyle _tabStyle;
        private static GUIStyle _tabActiveStyle;
        private static GUIStyle _labelStyle;
        private static GUIStyle _buttonStyle;
        private static GUIStyle _textFieldStyle;
        private static GUIStyle _statusStyle;

        private class TeleportSpot
        {
            public string Name;
            public Vector3 Position;
            public float Heading;
            public bool IsSpecial;

            public TeleportSpot(string name, Vector3 pos, float heading, bool special = false)
            {
                Name = name;
                Position = pos;
                Heading = heading;
                IsSpecial = special;
            }
        }

        public static void Draw()
        {
            EnsureStyles();
            RetroFilter.Begin();

            const float w = 480f;
            const float h = 520f;
            Rect box = new Rect(
                (Screen.width - w) * 0.5f,
                (Screen.height - h) * 0.5f,
                w, h);

            // Dark panel background with retro styling
            RetroFilter.DrawPanel(box, new Color(1f, 0.65f, 0.1f, 0.9f), 2f);

            // Title bar
            Rect titleRect = new Rect(box.x, box.y, box.width, 36f);
            GUI.color = new Color(0.15f, 0.12f, 0.08f, 1f);
            GUI.DrawTexture(titleRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 14f, box.y + 6f, box.width - 80f, 28f),
                "BEWARE // FIELD KIT", _titleStyle);

            // Close button
            if (GUI.Button(new Rect(box.x + box.width - 36f, box.y + 6f, 28f, 24f), "X", _buttonStyle))
            {
                Plugin.GameMenuVisible = false;
            }

            // Tab bar
            float tabY = box.y + 42f;
            float tabW = (box.width - 20f) / 4f;
            DrawTab(box, ref tabY, tabW, 0, Tab.Teleport, "TELEPORT");
            DrawTab(box, ref tabY, tabW, 1, Tab.Prefs, "SAVES");
            DrawTab(box, ref tabY, tabW, 2, Tab.Camera, "CAMERA");
            DrawTab(box, ref tabY, tabW, 3, Tab.Car, "CAR");

            // Content area
            Rect contentRect = new Rect(box.x + 10f, tabY + 36f, box.width - 20f, box.height - (tabY - box.y) - 80f);

            // Consume mouse wheel — scroll is controller/keyboard only
            if (Event.current.type == EventType.ScrollWheel)
            {
                Event.current.Use();
            }

            if (_currentTab == Tab.Teleport)
            {
                // Teleport tab has its own inner scroll view
                GUI.BeginGroup(contentRect);
                DrawTeleportTab(contentRect);
                GUI.EndGroup();
            }
            else
            {
                // Other tabs get an outer scroll view
                // Virtual content height: generous estimate for overflowing content
                float virtualHeight = 1200f;
                _tabScrollPos = GUI.BeginScrollView(
                    contentRect,
                    _tabScrollPos,
                    new Rect(0, 0, contentRect.width - 20f, virtualHeight),
                    false, false);

                Rect tabContentRect = new Rect(0, 0, contentRect.width - 20f, virtualHeight);
                switch (_currentTab)
                {
                    case Tab.Prefs: DrawPrefsTab(tabContentRect); break;
                    case Tab.Camera: DrawCameraTab(tabContentRect); break;
                    case Tab.Car: DrawCarTab(tabContentRect); break;
                }
                GUI.EndScrollView();
            }

            // Status bar
            if (Time.unscaledTime < _statusUntil)
            {
                GUI.Label(new Rect(box.x + 14f, box.y + box.height - 30f, box.width - 28f, 24f),
                    _statusMessage, _statusStyle);
            }
            else
            {
                GUI.Label(new Rect(box.x + 14f, box.y + box.height - 30f, box.width - 28f, 24f),
                    "F2 close  |  D-pad Up: quick reset", _labelStyle);
            }

            RetroFilter.End(box);
        }

        private static void DrawTab(Rect box, ref float tabY, float tabW, int index, Tab tab, string label)
        {
            Rect tabRect = new Rect(box.x + 10f + index * tabW, tabY, tabW - 4f, 30f);
            bool active = _currentTab == tab;

            GUI.color = active ? new Color(0.35f, 0.25f, 0.1f, 1f) : new Color(0.12f, 0.1f, 0.08f, 1f);
            GUI.DrawTexture(tabRect, Texture2D.whiteTexture);
            GUI.color = Color.white;

            if (active)
                Plugin.DrawBorder(tabRect, new Color(1f, 0.65f, 0.1f, 0.9f), 1);

            if (GUI.Button(tabRect, label, active ? _tabActiveStyle : _tabStyle))
            {
                _currentTab = tab;
            }
        }

        // --- Teleport Tab ---

        private static void DrawTeleportTab(Rect content)
        {
            float y = 0f;
            float lh = 30f;

            GUI.Label(new Rect(0, y, content.width, lh), "QUICK TELEPORT", _labelStyle);
            y += lh + 4f;

            _scrollPos = GUI.BeginScrollView(
                new Rect(0, y, content.width, content.height - y - 80f),
                _scrollPos,
                new Rect(0, 0, content.width - 20f, _teleportSpots.Count * (lh + 4f) + 200f));

            float sy = 0f;
            foreach (var spot in _teleportSpots)
            {
                if (GUI.Button(new Rect(0, sy, content.width - 24f, lh), spot.Name, _buttonStyle))
                {
                    if (spot.IsSpecial)
                    {
                        CarReset.TryResetToNearestRoad();
                        SetStatus("Resetting to nearest road...");
                    }
                    else
                    {
                        CarReset.TeleportCar(spot.Position, spot.Heading);
                        SetStatus("Teleported to " + spot.Name);
                    }
                }
                sy += lh + 4f;
            }

            // Custom coordinates
            sy += 10f;
            GUI.Label(new Rect(0, sy, content.width - 24f, lh), "CUSTOM COORDINATES", _labelStyle);
            sy += lh + 4f;

            GUI.Label(new Rect(0, sy, 60f, lh), "X:", _labelStyle);
            _customX = GUI.TextField(new Rect(30f, sy, 100f, lh - 4f), _customX, _textFieldStyle);
            GUI.Label(new Rect(140f, sy, 60f, lh), "Y:", _labelStyle);
            _customY = GUI.TextField(new Rect(170f, sy, 100f, lh - 4f), _customY, _textFieldStyle);
            GUI.Label(new Rect(280f, sy, 60f, lh), "Z:", _labelStyle);
            _customZ = GUI.TextField(new Rect(310f, sy, 100f, lh - 4f), _customZ, _textFieldStyle);
            sy += lh + 4f;

            if (GUI.Button(new Rect(0, sy, content.width - 24f, lh), "Teleport to X/Y/Z", _buttonStyle))
            {
                try
                {
                    float x = float.Parse(_customX);
                    float yPos = float.Parse(_customY);
                    float z = float.Parse(_customZ);
                    CarReset.TeleportCar(new Vector3(x, yPos, z));
                    SetStatus("Teleported to " + x + ", " + yPos + ", " + z);
                }
                catch
                {
                    SetStatus("Invalid coordinates");
                }
            }
            sy += lh + 4f;

            // Copy current position
            if (GUI.Button(new Rect(0, sy, content.width - 24f, lh), "Copy current position to X/Y/Z", _buttonStyle))
            {
                Rigidbody rb = CarReset.CarRigidbody;
                if (rb != null)
                {
                    Vector3 pos = rb.position;
                    _customX = pos.x.ToString("0.0");
                    _customY = pos.y.ToString("0.0");
                    _customZ = pos.z.ToString("0.0");
                    SetStatus("Copied current position");
                }
                else
                {
                    SetStatus("Car not found");
                }
            }

            GUI.EndScrollView();
        }

        // --- PlayerPrefs Tab ---

        private static void DrawPrefsTab(Rect content)
        {
            float y = 0f;
            float lh = 28f;

            GUI.Label(new Rect(0, y, content.width, lh), "PLAYERPREFS EDITOR", _labelStyle);
            y += lh + 4f;

            // Refresh + known keys
            if (GUI.Button(new Rect(0, y, 120f, lh), "Refresh Keys", _buttonStyle))
            {
                RefreshPrefsKeys();
            }
            if (GUI.Button(new Rect(130f, y, 160f, lh), "Unlock Everything", _buttonStyle))
            {
                PlayerPrefs.SetInt("PowerOn", 1);
                PlayerPrefs.SetInt("PowerOnB", 1);
                PlayerPrefs.SetInt("BabkaPhase", 3);
                PlayerPrefs.SetInt("UpgradeUnlocked", 1);
                PlayerPrefs.SetInt("EngineUpgraded", 1);
                PlayerPrefs.Save();
                SetStatus("All progress flags unlocked");
                RefreshPrefsKeys();
            }
            if (GUI.Button(new Rect(300f, y, 130f, lh), "Wipe Save", _buttonStyle))
            {
                PlayerPrefs.DeleteKey("PowerOn");
                PlayerPrefs.DeleteKey("PowerOnB");
                PlayerPrefs.DeleteKey("BabkaPhase");
                PlayerPrefs.DeleteKey("GameTime");
                PlayerPrefs.DeleteKey("UpgradeUnlocked");
                PlayerPrefs.DeleteKey("EngineUpgraded");
                PlayerPrefs.Save();
                SetStatus("Save data wiped");
                RefreshPrefsKeys();
            }
            y += lh + 8f;

            // Known game keys quick-edit
            GUI.Label(new Rect(0, y, content.width, lh), "KNOWN SAVE FLAGS", _labelStyle);
            y += lh + 4f;

            DrawPrefRow(ref y, lh, "PowerOn", "int");
            DrawPrefRow(ref y, lh, "PowerOnB", "int");
            DrawPrefRow(ref y, lh, "BabkaPhase", "int");
            DrawPrefRow(ref y, lh, "GameTime", "float");
            DrawPrefRow(ref y, lh, "UpgradeUnlocked", "int");
            DrawPrefRow(ref y, lh, "EngineUpgraded", "int");

            y += 8f;
            GUI.Label(new Rect(0, y, content.width, lh), "ADD / SET CUSTOM KEY", _labelStyle);
            y += lh + 4f;

            GUI.Label(new Rect(0, y, 80f, lh), "Key:", _labelStyle);
            _prefsNewKey = GUI.TextField(new Rect(40f, y, 180f, lh - 4f), _prefsNewKey, _textFieldStyle);
            GUI.Label(new Rect(230f, y, 60f, lh), "Value:", _labelStyle);
            _prefsNewValue = GUI.TextField(new Rect(280f, y, 140f, lh - 4f), _prefsNewValue, _textFieldStyle);
            y += lh + 4f;

            if (GUI.Button(new Rect(0, y, 140f, lh), "Set as Int", _buttonStyle))
            {
                try
                {
                    PlayerPrefs.SetInt(_prefsNewKey, int.Parse(_prefsNewValue));
                    PlayerPrefs.Save();
                    SetStatus("Set " + _prefsNewKey + " = " + _prefsNewValue + " (int)");
                    RefreshPrefsKeys();
                }
                catch { SetStatus("Invalid int value"); }
            }
            if (GUI.Button(new Rect(150f, y, 140f, lh), "Set as Float", _buttonStyle))
            {
                try
                {
                    PlayerPrefs.SetFloat(_prefsNewKey, float.Parse(_prefsNewValue));
                    PlayerPrefs.Save();
                    SetStatus("Set " + _prefsNewKey + " = " + _prefsNewValue + " (float)");
                    RefreshPrefsKeys();
                }
                catch { SetStatus("Invalid float value"); }
            }
            if (GUI.Button(new Rect(300f, y, 140f, lh), "Set as String", _buttonStyle))
            {
                PlayerPrefs.SetString(_prefsNewKey, _prefsNewValue);
                PlayerPrefs.Save();
                SetStatus("Set " + _prefsNewKey + " = \"" + _prefsNewValue + "\" (string)");
                RefreshPrefsKeys();
            }
            y += lh + 4f;

            if (GUI.Button(new Rect(0, y, 140f, lh), "Delete Key", _buttonStyle))
            {
                PlayerPrefs.DeleteKey(_prefsNewKey);
                PlayerPrefs.Save();
                SetStatus("Deleted key: " + _prefsNewKey);
                RefreshPrefsKeys();
            }
        }

        private static void DrawPrefRow(ref float y, float lh, string key, string type)
        {
            string currentValue = "";
            if (type == "int")
                currentValue = PlayerPrefs.GetInt(key, 0).ToString();
            else if (type == "float")
                currentValue = PlayerPrefs.GetFloat(key, 0f).ToString("0.0");
            else
                currentValue = PlayerPrefs.GetString(key, "");

            GUI.Label(new Rect(0, y, 160f, lh), key, _labelStyle);
            GUI.Label(new Rect(170f, y, 80f, lh), currentValue, _labelStyle);

            if (GUI.Button(new Rect(260f, y, 50f, lh - 4f), "0", _buttonStyle))
            {
                if (type == "int") PlayerPrefs.SetInt(key, 0);
                else if (type == "float") PlayerPrefs.SetFloat(key, 0f);
                PlayerPrefs.Save();
                SetStatus(key + " = 0");
            }
            if (GUI.Button(new Rect(315f, y, 50f, lh - 4f), "1", _buttonStyle))
            {
                if (type == "int") PlayerPrefs.SetInt(key, 1);
                else if (type == "float") PlayerPrefs.SetFloat(key, 1f);
                PlayerPrefs.Save();
                SetStatus(key + " = 1");
            }
            if (GUI.Button(new Rect(370f, y, 50f, lh - 4f), "3", _buttonStyle))
            {
                if (type == "int") PlayerPrefs.SetInt(key, 3);
                else if (type == "float") PlayerPrefs.SetFloat(key, 3f);
                PlayerPrefs.Save();
                SetStatus(key + " = 3");
            }

            y += lh + 2f;
        }

        private static void RefreshPrefsKeys()
        {
            _prefsKeys.Clear();
            string[] known = { "PowerOn", "PowerOnB", "BabkaPhase", "GameTime", "UpgradeUnlocked", "EngineUpgraded" };
            foreach (string k in known)
            {
                if (PlayerPrefs.HasKey(k))
                    _prefsKeys.Add(k);
            }
            _nextPrefsRefresh = Time.unscaledTime + 2f;
        }

        // --- Camera Tab ---

        private static void DrawCameraTab(Rect content)
        {
            float y = 0f;
            float lh = 32f;

            GUI.Label(new Rect(0, y, content.width, lh), "FREE CAMERA / NOCLIP", _labelStyle);
            y += lh + 8f;

            string camStatus = FreeCamera.Active ? "ON" : "OFF";
            Color camColor = FreeCamera.Active ? new Color(0.3f, 1f, 0.3f) : new Color(1f, 0.4f, 0.4f);

            GUIStyle statusStyle = new GUIStyle(_labelStyle);
            statusStyle.normal.textColor = camColor;
            GUI.Label(new Rect(0, y, content.width, lh), "Status: " + camStatus, statusStyle);
            y += lh + 4f;

            if (GUI.Button(new Rect(0, y, content.width, lh + 8f),
                FreeCamera.Active ? "Disable Free Camera" : "Enable Free Camera", _buttonStyle))
            {
                FreeCamera.Toggle();
                SetStatus(FreeCamera.Active ? "Free camera ON - WASD+QE, RMB look, scroll=speed" : "Free camera OFF");
            }
            y += lh + 16f;

            if (FreeCamera.Active)
            {
                GUI.Label(new Rect(0, y, content.width, lh), "Controller:", _labelStyle);
                y += lh;
                GUI.Label(new Rect(10f, y, content.width, lh), "L-stick = move/strafe   R-stick = look", _labelStyle);
                y += lh;
                GUI.Label(new Rect(10f, y, content.width, lh), "L1/R1 = down/up   L2/R2 = slower/faster", _labelStyle);
                y += lh + 4f;
                GUI.Label(new Rect(0, y, content.width, lh), "Keyboard:", _labelStyle);
                y += lh;
                GUI.Label(new Rect(10f, y, content.width, lh), "WASD = move   Q/E = down/up   RMB = look", _labelStyle);
                y += lh;
                GUI.Label(new Rect(10f, y, content.width, lh), "Scroll = speed   Shift/Ctrl = fast/slow", _labelStyle);
                y += lh + 8f;
                GUI.Label(new Rect(0, y, content.width, lh), "Speed: " + FreeCamera.Speed.ToString("0.0") + " m/s", _labelStyle);
                y += lh;
                GUI.Label(new Rect(0, y, content.width, lh), "Car controls are DISCONNECTED while active", _labelStyle);
            }
        }

        // --- Car Tab ---

        private static void DrawCarTab(Rect content)
        {
            float y = 0f;
            float lh = 32f;

            GUI.Label(new Rect(0, y, content.width, lh), "CAR RECOVERY", _labelStyle);
            y += lh + 8f;

            GUI.Label(new Rect(0, y, content.width, lh),
                "Road markers cached: " + RoadNetwork.PointCount, _labelStyle);
            y += lh + 4f;

            if (GUI.Button(new Rect(0, y, content.width, lh + 8f), "Reset to Nearest Road", _buttonStyle))
            {
                CarReset.TryResetToNearestRoad();
                SetStatus(CarReset.LastStatus);
            }
            y += lh + 16f;

            if (GUI.Button(new Rect(0, y, content.width, lh + 8f), "Unstuck (10m Ahead Along Road)", _buttonStyle))
            {
                CarReset.TryUnstuck();
                SetStatus(CarReset.LastStatus);
            }
            y += lh + 16f;

            if (GUI.Button(new Rect(0, y, content.width, lh), "Rescan Road Network", _buttonStyle))
            {
                RoadNetwork.Rescan();
                SetStatus("Road network rescanned: " + RoadNetwork.PointCount + " points");
            }
            y += lh + 12f;

            if (GUI.Button(new Rect(0, y, content.width, lh), "Flip Car Upright (no move)", _buttonStyle))
            {
                if (CarReset.FlipUpright())
                    SetStatus(CarReset.LastStatus);
                else
                    SetStatus("Car not found");
            }
            y += lh + 12f;

            GUI.Label(new Rect(0, y, content.width, lh), "Controller: D-pad Up = reset road, D-pad Down = unstuck", _labelStyle);
        }

        // --- Helpers ---

        private static void SetStatus(string message)
        {
            _statusMessage = message;
            _statusUntil = Time.unscaledTime + 4f;
        }

        private static void EnsureStyles()
        {
            if (_titleStyle == null)
            {
                _titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft
                };
                _titleStyle.normal.textColor = new Color(1f, 0.75f, 0.3f);
            }
            if (_tabStyle == null)
            {
                _tabStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
                _tabStyle.normal.textColor = new Color(0.6f, 0.55f, 0.5f);
            }
            if (_tabActiveStyle == null)
            {
                _tabActiveStyle = new GUIStyle(_tabStyle);
                _tabActiveStyle.normal.textColor = new Color(1f, 0.85f, 0.4f);
            }
            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };
                _labelStyle.normal.textColor = new Color(0.85f, 0.8f, 0.75f);
            }
            if (_buttonStyle == null)
            {
                _buttonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 13,
                    alignment = TextAnchor.MiddleCenter
                };
                _buttonStyle.normal.textColor = new Color(1f, 0.85f, 0.5f);
                _buttonStyle.normal.background = MakeTex(new Color(0.2f, 0.15f, 0.08f, 1f));
                _buttonStyle.hover.background = MakeTex(new Color(0.35f, 0.25f, 0.1f, 1f));
                _buttonStyle.active.background = MakeTex(new Color(0.45f, 0.3f, 0.1f, 1f));
            }
            if (_textFieldStyle == null)
            {
                _textFieldStyle = new GUIStyle(GUI.skin.textField)
                {
                    fontSize = 13,
                    alignment = TextAnchor.MiddleLeft
                };
                _textFieldStyle.normal.textColor = Color.white;
                _textFieldStyle.normal.background = MakeTex(new Color(0.05f, 0.05f, 0.05f, 1f));
            }
            if (_statusStyle == null)
            {
                _statusStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };
                _statusStyle.normal.textColor = new Color(0.3f, 1f, 1f);
            }
        }

        private static Texture2D MakeTex(Color color)
        {
            Texture2D tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }
    }
}
