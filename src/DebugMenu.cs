using System;
using System.Collections.Generic;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Controller-navigable debug menu. Opens with the Select/Back button
    /// (or F1). Shows live telemetry and provides toggleable debug options.
    /// Same navigation scheme as PauseMenu: D-pad/stick to move, A to toggle,
    /// B or Select to close.
    /// </summary>
    internal static class DebugMenu
    {
        private enum ItemType { Info, Toggle, Action, Slider }

        private class DebugItem
        {
            public string Label;
            public ItemType Type;
            public Func<string> GetInfo;
            public Func<bool> GetToggle;
            public Action<bool> SetToggle;
            public Action OnActivate;
            // Slider support
            public Func<float> GetValue;
            public Action<float> SetValue;
            public float Min, Max, Step;
            public Func<string> ValueDisplay;
        }

        private static readonly List<DebugItem> _items = new List<DebugItem>();
        private static int _selected = 0;
        private static bool _isOpen;
        private static bool _initialized;
        private static string _statusMessage = "";
        private static float _statusUntil;
        private static Vector2 _scrollPos;
        private static int _lastAutoScrollSelected = -1;

        // Live data refs
        private static Component _carData;
        private static float _nextDataSearch;
        private static float _fps;
        private static int _frameCount;
        private static float _frameAccum;
        private static float _nextFpsUpdate;

        private static GUIStyle _titleStyle, _itemStyle, _selectedStyle,
            _valueStyle, _valueSelectedStyle, _hintStyle, _statusStyle,
            _sectionStyle;

        public static bool IsOpen => _isOpen;

        private static void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;
            BuildMenu();
        }

        private static void BuildMenu()
        {
            _items.Clear();

            AddSection("TELEMETRY");

            _items.Add(new DebugItem
            {
                Label = "FPS",
                Type = ItemType.Info,
                GetInfo = () => _fps.ToString("0")
            });

            _items.Add(new DebugItem
            {
                Label = "SPEED",
                Type = ItemType.Info,
                GetInfo = () => GetCarField("car_speed_kmh") + " km/h"
            });

            _items.Add(new DebugItem
            {
                Label = "RPM",
                Type = ItemType.Info,
                GetInfo = () => GetCarField("car_rpm")
            });

            _items.Add(new DebugItem
            {
                Label = "GEAR",
                Type = ItemType.Info,
                GetInfo = () => GetCarFieldInt("car_gear")
            });

            _items.Add(new DebugItem
            {
                Label = "POSITION",
                Type = ItemType.Info,
                GetInfo = () =>
                {
                    Rigidbody rb = CarReset.CarRigidbody;
                    if (rb == null) return "N/A";
                    Vector3 p = rb.position;
                    return p.x.ToString("0") + ", " + p.y.ToString("0") + ", " + p.z.ToString("0");
                }
            });

            _items.Add(new DebugItem
            {
                Label = "VELOCITY",
                Type = ItemType.Info,
                GetInfo = () =>
                {
                    Rigidbody rb = CarReset.CarRigidbody;
                    return rb != null ? rb.velocity.magnitude.ToString("0.0") + " m/s" : "N/A";
                }
            });

            _items.Add(new DebugItem
            {
                Label = "ROAD POINTS",
                Type = ItemType.Info,
                GetInfo = () => RoadNetwork.PointCount.ToString()
            });

            _items.Add(new DebugItem
            {
                Label = "SCENE",
                Type = ItemType.Info,
                GetInfo = () => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name
            });

            AddSection("DEBUG TOOLS");

            _items.Add(new DebugItem
            {
                Label = "DEBUG OVERLAY (F1)",
                Type = ItemType.Toggle,
                GetToggle = () => Plugin.DebugOverlayVisible,
                SetToggle = v => Plugin.DebugOverlayVisible = v
            });

            _items.Add(new DebugItem
            {
                Label = "FREE CAMERA",
                Type = ItemType.Toggle,
                GetToggle = () => FreeCamera.Active,
                SetToggle = v => { if (v) FreeCamera.Enable(); else FreeCamera.Disable(); }
            });

            _items.Add(new DebugItem
            {
                Label = "RESET CAR TO ROAD",
                Type = ItemType.Action,
                OnActivate = () =>
                {
                    CarReset.TryResetToNearestRoad();
                    SetStatus(CarReset.LastStatus);
                }
            });

            _items.Add(new DebugItem
            {
                Label = "UNSTUCK (10m AHEAD)",
                Type = ItemType.Action,
                OnActivate = () =>
                {
                    CarReset.TryUnstuck();
                    SetStatus(CarReset.LastStatus);
                }
            });

            _items.Add(new DebugItem
            {
                Label = "FLIP CAR UPRIGHT",
                Type = ItemType.Action,
                OnActivate = () =>
                {
                    CarReset.FlipUpright();
                    SetStatus(CarReset.LastStatus);
                }
            });

            _items.Add(new DebugItem
            {
                Label = "RESCAN ROAD NETWORK",
                Type = ItemType.Action,
                OnActivate = () =>
                {
                    RoadNetwork.Rescan();
                    SetStatus("Found " + RoadNetwork.PointCount + " road points");
                }
            });

            _items.Add(new DebugItem
            {
                Label = "REPAIR CAR DAMAGE",
                Type = ItemType.Action,
                OnActivate = () =>
                {
                    int count = RepairCar();
                    SetStatus("Repaired " + count + " components");
                }
            });

            AddSection("GAME STATE");

            _items.Add(new DebugItem
            {
                Label = "UNLOCK ALL PROGRESS",
                Type = ItemType.Action,
                OnActivate = () =>
                {
                    PlayerPrefs.SetInt("PowerOn", 1);
                    PlayerPrefs.SetInt("PowerOnB", 1);
                    PlayerPrefs.SetInt("BabkaPhase", 3);
                    PlayerPrefs.SetInt("UpgradeUnlocked", 1);
                    PlayerPrefs.SetInt("EngineUpgraded", 1);
                    PlayerPrefs.Save();
                    SetStatus("Progress flags unlocked");
                }
            });

            _items.Add(new DebugItem
            {
                Label = "TIME SCALE",
                Type = ItemType.Slider,
                GetValue = () => Time.timeScale,
                SetValue = v => Time.timeScale = v,
                Min = 0.1f, Max = 4f, Step = 0.25f,
                ValueDisplay = () => Time.timeScale.ToString("0.00") + "x"
            });

            _items.Add(new DebugItem
            {
                Label = "GAME TIME (hrs)",
                Type = ItemType.Slider,
                GetValue = () => PlayerPrefs.GetFloat("GameTime", 0f),
                SetValue = v => { PlayerPrefs.SetFloat("GameTime", v); PlayerPrefs.Save(); },
                Min = 0f, Max = 200f, Step = 1f,
                ValueDisplay = () => PlayerPrefs.GetFloat("GameTime", 0f).ToString("0") + "h"
            });
        }

        private static void AddSection(string title)
        {
            _items.Add(new DebugItem { Label = title, Type = ItemType.Info, GetInfo = null });
        }

        private static bool IsSelectable(DebugItem item)
        {
            return item.Type == ItemType.Toggle || item.Type == ItemType.Action || item.Type == ItemType.Slider;
        }

        // --- Open / Close ---

        public static void Toggle()
        {
            if (_isOpen) Close();
            else Open();
        }

        public static void Open()
        {
            EnsureInitialized();
            _isOpen = true;
            _selected = FindFirstSelectable();
            _scrollPos = Vector2.zero;
            _lastAutoScrollSelected = -1; // Force initial auto-scroll
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            ControllerNav.ResetState();
            Plugin.Log.LogInfo("DebugMenu: opened");
        }

        public static void Close()
        {
            _isOpen = false;
            ControllerNav.ResetState();
            Plugin.Log.LogInfo("DebugMenu: closed");
        }

        private static int FindFirstSelectable()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (IsSelectable(_items[i]))
                    return i;
            }
            return 0;
        }

        // --- Update ---

        public static void Tick()
        {
            UpdateFps();
            RefreshCarData();

            if (!_isOpen) return;

            // Close: controller B/Select, or keyboard F4/Escape
            if (ControllerNav.CancelPressed() || ControllerNav.SelectPressed() ||
                Input.GetKeyDown(KeyCode.F4) || Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
                return;
            }

            int dir = ControllerNav.GetDirection();
            if (dir == 0) MoveSelection(-1);
            else if (dir == 1) MoveSelection(1);
            else if (dir == 2) AdjustSelectedSlider(-1); // Left = decrease
            else if (dir == 3) AdjustSelectedSlider(1);  // Right = increase

            // Right analog stick scrolls the view without changing selection.
            // "Mouse Y" axis is inverted in this game: stick up = negative.
            HandleRightStickScroll();

            // Confirm: controller A or keyboard Return/Space/E
            if (ControllerNav.ConfirmPressed() ||
                Input.GetKeyDown(KeyCode.Return) ||
                Input.GetKeyDown(KeyCode.KeypadEnter) ||
                Input.GetKeyDown(KeyCode.Space) ||
                Input.GetKeyDown(KeyCode.E))
            {
                ActivateSelected();
            }
        }

        /// <summary>
        /// Right analog stick free-scrolls the list without moving the selection.
        /// Reads the stick directly from XInput — NOT Input.GetAxis("Mouse Y"),
        /// which Unity maps to BOTH the physical mouse Y delta AND the controller
        /// right stick. Using the Unity axis meant moving the physical mouse
        /// scrolled the menu.
        /// </summary>
        private static void HandleRightStickScroll()
        {
            float stickY;
            if (!XInputGamepad.HasAnyDevice())
                return; // No XInput controller — skip (Unity axes are mouse-polluted)

            ushort buttons;
            float lt, rt, lx, ly, rx, ry;
            int slot;
            if (!XInputGamepad.TryReadFullState(out buttons, out lt, out rt,
                out lx, out ly, out rx, out ry, out slot))
                return;

            stickY = ry; // XInput: stick up = positive

            const float deadzone = 0.15f;
            if (Mathf.Abs(stickY) < deadzone) return;

            // Content/view metrics (mirrors Draw layout)
            const float viewHeight = 450f; // box.height - 90f
            float contentHeight = 8f;
            foreach (var item in _items)
            {
                if (item.Type == ItemType.Info && item.GetInfo == null)
                    contentHeight += 26f;
                else
                    contentHeight += 30f;
            }

            const float scrollSpeed = 500f; // px/sec at full deflection
            // XInput right stick Y: up = positive. Stick up → scroll up (decrease y).
            _scrollPos.y -= stickY * scrollSpeed * Time.unscaledDeltaTime;

            float maxScroll = Mathf.Max(0f, contentHeight - viewHeight);
            _scrollPos.y = Mathf.Clamp(_scrollPos.y, 0f, maxScroll);

            // Suppress auto-scroll so manual scrolling isn't fought
            _lastAutoScrollSelected = _selected;
        }

        private static void MoveSelection(int delta)
        {
            int count = _items.Count;
            int oldIdx = _selected;
            int idx = _selected;
            for (int i = 0; i < count; i++)
            {
                idx = (idx + delta + count) % count;
                if (IsSelectable(_items[idx]))
                {
                    _selected = idx;

                    // Wrap-around detection: reset scroll so the top stat rows
                    // become visible again when wrapping from bottom to top.
                    if (delta > 0 && idx < oldIdx)
                    {
                        // Wrapped past the last item → back to first selectable.
                        // Reset scroll to top to reveal the info rows above.
                        _scrollPos.y = 0f;
                    }
                    return;
                }
            }
        }

        private static void AdjustSelectedSlider(int direction)
        {
            if (_selected < 0 || _selected >= _items.Count) return;
            DebugItem item = _items[_selected];
            if (item.Type != ItemType.Slider || item.SetValue == null || item.GetValue == null)
                return;

            float current = item.GetValue();
            float newValue = current + direction * item.Step;
            newValue = Mathf.Clamp(newValue, item.Min, item.Max);
            item.SetValue(newValue);
        }

        private static void ActivateSelected()
        {
            if (_selected < 0 || _selected >= _items.Count) return;
            DebugItem item = _items[_selected];

            if (item.Type == ItemType.Action && item.OnActivate != null)
            {
                item.OnActivate();
            }
            else if (item.Type == ItemType.Toggle && item.SetToggle != null)
            {
                bool current = item.GetToggle != null ? item.GetToggle() : false;
                item.SetToggle(!current);
            }
            else if (item.Type == ItemType.Slider && item.SetValue != null && item.GetValue != null)
            {
                // A increments the slider; wraps to min at max
                float current = item.GetValue();
                float next = current + item.Step;
                if (next > item.Max) next = item.Min;
                item.SetValue(next);
            }
        }

        // --- Data helpers ---

        private static void UpdateFps()
        {
            _frameCount++;
            _frameAccum += Time.unscaledDeltaTime;
            if (Time.unscaledTime >= _nextFpsUpdate)
            {
                _fps = _frameCount / Math.Max(_frameAccum, 0.001f);
                _frameCount = 0;
                _frameAccum = 0f;
                _nextFpsUpdate = Time.unscaledTime + 0.5f;
            }
        }

        private static void RefreshCarData()
        {
            if (_carData != null) return;
            if (Time.unscaledTime < _nextDataSearch) return;
            _nextDataSearch = Time.unscaledTime + 2f;
            try
            {
                Type t = CarReset.GetTypeByName("GetCarData");
                if (t != null)
                    _carData = UnityEngine.Object.FindObjectOfType(t) as Component;
            }
            catch { }
        }

        private static string GetCarField(string fieldName)
        {
            if (_carData == null) return "N/A";
            try
            {
                var f = _carData.GetType().GetField(fieldName);
                if (f == null) return "N/A";
                object val = f.GetValue(_carData);
                if (val is float fv) return fv.ToString("0");
                return val != null ? val.ToString() : "N/A";
            }
            catch { return "N/A"; }
        }

        private static string GetCarFieldInt(string fieldName)
        {
            if (_carData == null) return "N/A";
            try
            {
                var f = _carData.GetType().GetField(fieldName);
                if (f == null) return "N/A";
                object val = f.GetValue(_carData);
                return val != null ? val.ToString() : "N/A";
            }
            catch { return "N/A"; }
        }

        private static int RepairCar()
        {
            try
            {
                Type t = CarReset.GetTypeByName("ImpactDeformable");
                if (t == null) return 0;
                UnityEngine.Object[] deformables = UnityEngine.Object.FindObjectsOfType(t);
                int repaired = 0;
                var repairMethod = t.GetMethod("Repair");
                if (repairMethod == null) return 0;
                foreach (UnityEngine.Object obj in deformables)
                {
                    try
                    {
                        repairMethod.Invoke(obj, new object[] { 1f });
                        repaired++;
                    }
                    catch { }
                }
                return repaired;
            }
            catch { return 0; }
        }

        private static void SetStatus(string msg)
        {
            _statusMessage = msg;
            _statusUntil = Time.unscaledTime + 3f;
        }

        // --- GUI ---

        public static void Draw()
        {
            if (!_isOpen) return;
            EnsureInitialized();
            EnsureStyles();
            RetroFilter.Begin();

            const float w = 480f;
            const float h = 540f;
            Rect box = new Rect(
                (Screen.width - w) * 0.5f,
                (Screen.height - h) * 0.5f,
                w, h);

            // Dim background (lighter than pause menu - debug menu doesn't pause)
            GUI.color = new Color(0f, 0f, 0f, 0.4f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            // Panel - dark teal theme to distinguish from pause menu, with retro filter
            RetroFilter.DrawPanel(box, new Color(0.3f, 0.8f, 0.8f, 0.9f), 2f);

            // Title
            Rect titleRect = new Rect(box.x, box.y, box.width, 36f);
            GUI.color = new Color(0.06f, 0.12f, 0.14f, 1f);
            GUI.DrawTexture(titleRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 14f, box.y + 4f, box.width - 60f, 28f),
                "BEWARE // DEBUG", _titleStyle);

            // X close button — upper right corner of title bar
            Rect closeBtnRect = new Rect(box.x + box.width - 32f, box.y + 5f, 24f, 24f);
            bool closeHover = closeBtnRect.Contains(Event.current.mousePosition);
            Color closeBg = closeHover
                ? new Color(0.08f, 0.35f, 0.38f, 0.95f)
                : new Color(0.06f, 0.16f, 0.18f, 0.9f);
            Color closeBorder = closeHover
                ? new Color(0.5f, 1f, 1f, 1f)
                : new Color(0.3f, 0.8f, 0.8f, 0.9f);
            GUI.color = closeBg;
            GUI.DrawTexture(closeBtnRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            Plugin.DrawBorder(closeBtnRect, closeBorder, 1);

            // Draw X as a pre-rendered texture for pixel-perfect centering
            Color xColor = closeHover
                ? new Color(0.7f, 1f, 1f)
                : new Color(0.4f, 0.9f, 0.9f);
            DrawXIcon(closeBtnRect, xColor, 4f);

            if (Event.current.type == EventType.MouseDown &&
                Event.current.button == 0 && closeBtnRect.Contains(Event.current.mousePosition))
            {
                Close();
                Event.current.Use();
                return;
            }

            // Items — scrollable list
            Rect listRect = new Rect(box.x + 10f, box.y + 44f, box.width - 20f, box.height - 90f);

            // Calculate total content height
            float contentHeight = 0f;
            foreach (var item in _items)
            {
                if (item.Type == ItemType.Info && item.GetInfo == null)
                    contentHeight += 26f; // section header
                else
                    contentHeight += 30f; // normal item
            }
            contentHeight += 8f;

            // Manual scroll handling — replaces GUI.BeginScrollView which had
            // unwanted mouse-move grab-drag scrolling. Now: scroll wheel and
            // scrollbar drag only. Mouse movement never scrolls.
            float maxScroll = Mathf.Max(0f, contentHeight - listRect.height);

            // Scroll wheel (only when hovering the list)
            if (Event.current.type == EventType.ScrollWheel && listRect.Contains(Event.current.mousePosition))
            {
                _scrollPos.y += Event.current.delta.y * 30f;
                _scrollPos.y = Mathf.Clamp(_scrollPos.y, 0f, maxScroll);
                Event.current.Use();
            }
            _scrollPos.y = Mathf.Clamp(_scrollPos.y, 0f, maxScroll);

            // Scrollbar drag handling
            HandleScrollbarDrag(listRect, contentHeight, maxScroll);

            // Clip content to list rect; scroll offset applied manually via y
            GUI.BeginGroup(listRect);

            float y = 4f - _scrollPos.y;
            for (int i = 0; i < _items.Count; i++)
            {
                DebugItem item = _items[i];
                bool selected = i == _selected;
                bool selectable = IsSelectable(item);

                // Section header (Info with null GetInfo = section)
                if (item.Type == ItemType.Info && item.GetInfo == null)
                {
                    GUI.Label(new Rect(8f, y, listRect.width - 40f, 22f), "— " + item.Label + " —", _sectionStyle);
                    y += 26f;
                    continue;
                }

                Rect itemRect = new Rect(4f, y, listRect.width - 36f, 28f);

                if (selected && selectable)
                {
                    GUI.color = new Color(0.1f, 0.3f, 0.32f, 0.9f);
                    GUI.DrawTexture(itemRect, Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    Plugin.DrawBorder(itemRect, new Color(0.3f, 0.8f, 0.8f, 0.9f), 1);
                }

                GUIStyle labelStyle = (selected && selectable) ? _selectedStyle : _itemStyle;
                GUI.Label(new Rect(itemRect.x + 10f, itemRect.y + 3f, itemRect.width * 0.55f, 22f),
                    item.Label, labelStyle);

                // Value display
                string valueText = "";
                if (item.Type == ItemType.Info && item.GetInfo != null)
                    valueText = item.GetInfo();
                else if (item.Type == ItemType.Toggle && item.GetToggle != null)
                    valueText = item.GetToggle() ? "ON" : "OFF";
                else if (item.Type == ItemType.Slider && item.GetValue != null)
                    valueText = item.ValueDisplay != null ? item.ValueDisplay() : item.GetValue().ToString("0.##");

                if (!string.IsNullOrEmpty(valueText))
                {
                    GUIStyle vs = (selected && selectable) ? _valueSelectedStyle : _valueStyle;

                    // Show < > arrows for selected sliders
                    if (selected && item.Type == ItemType.Slider)
                    {
                        GUI.Label(new Rect(itemRect.x + itemRect.width * 0.50f, itemRect.y + 3f, 20f, 22f),
                            "<", _valueSelectedStyle);
                        GUI.Label(new Rect(itemRect.x + itemRect.width * 0.55f, itemRect.y + 3f, itemRect.width * 0.35f, 22f),
                            valueText, _valueSelectedStyle);
                        GUI.Label(new Rect(itemRect.x + itemRect.width - 24f, itemRect.y + 3f, 20f, 22f),
                            ">", _valueSelectedStyle);
                    }
                    else
                    {
                        GUI.Label(new Rect(itemRect.x + itemRect.width * 0.55f, itemRect.y + 3f, itemRect.width * 0.42f, 22f),
                            valueText, vs);
                    }
                }

                // Mouse support — inside GUI.BeginGroup, Event.current.mousePosition
                // is already group-relative. itemRect is also in group space (y has
                // scroll offset applied). No coordinate conversion needed.
                if (selectable && Event.current.type == EventType.MouseDown)
                {
                    if (itemRect.Contains(Event.current.mousePosition))
                    {
                        _selected = i;
                        ActivateSelected();
                        Event.current.Use();
                    }
                }

                y += 30f;
            }
            GUI.EndGroup();

            // Draw manual scrollbar (draggable)
            DrawManualScrollbar(listRect, contentHeight, maxScroll);

            // Faded amber border around the scroll viewport so the top and
            // bottom edges are clearly visible against the dark panel.
            DrawScrollViewportBorder(listRect);

            // Auto-scroll to keep the selected item visible — only when the
            // selection actually changed (not every frame, so right-stick
            // manual scrolling isn't overridden).
            if (_selected != _lastAutoScrollSelected)
            {
                _lastAutoScrollSelected = _selected;

                float selectedY = 4f;
                for (int i = 0; i < _selected && i < _items.Count; i++)
                {
                    if (_items[i].Type == ItemType.Info && _items[i].GetInfo == null)
                        selectedY += 26f;
                    else
                        selectedY += 30f;
                }

                // Calculate max scroll so we can land at the very bottom
                float contentH = 8f;
                foreach (var item in _items)
                {
                    if (item.Type == ItemType.Info && item.GetInfo == null)
                        contentH += 26f;
                    else
                        contentH += 30f;
                }
                float autoMaxScroll = Mathf.Max(0f, contentH - listRect.height);

                // Check if the selected item is the last selectable one
                bool isLastSelectable = true;
                for (int i = _selected + 1; i < _items.Count; i++)
                {
                    if (IsSelectable(_items[i])) { isLastSelectable = false; break; }
                }

                if (isLastSelectable)
                {
                    // Last item selected → scroll all the way to the bottom
                    _scrollPos.y = autoMaxScroll;
                }
                else if (selectedY < _scrollPos.y)
                {
                    _scrollPos.y = selectedY;
                }
                else if (selectedY + 30f > _scrollPos.y + listRect.height)
                {
                    _scrollPos.y = selectedY + 30f - listRect.height;
                }

                _scrollPos.y = Mathf.Clamp(_scrollPos.y, 0f, autoMaxScroll);
            }

            // Status
            if (Time.unscaledTime < _statusUntil)
            {
                GUI.Label(new Rect(box.x + 14f, box.y + box.height - 46f, box.width - 28f, 20f),
                    _statusMessage, _statusStyle);
            }

            // Footer hints — inset so it doesn't cover the panel border
            Rect hintRect = new Rect(box.x + 2f, box.y + box.height - 24f, box.width - 4f, 20f);
            GUI.color = new Color(0.06f, 0.1f, 0.12f, 1f);
            GUI.DrawTexture(hintRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 10f, box.y + box.height - 23f, box.width - 20f, 20f),
                "D-pad/stick: navigate  \u25C0\u25B6 adjust  [A] toggle/+  [R-stick] scroll  [B/Select] close",
                _hintStyle);

            // Redraw panel border on top of footer to keep edges cohesive
            GUI.color = new Color(0.3f, 0.8f, 0.8f, 0.9f);
            const float bt = 2f;
            GUI.DrawTexture(new Rect(box.x, box.y, box.width, bt), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x, box.y + box.height - bt, box.width, bt), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x, box.y, bt, box.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x + box.width - bt, box.y, bt, box.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            RetroFilter.End(box);
        }

        /// <summary>
        /// Draws a faded amber border around the scroll viewport to make the
        /// top/bottom edges clearly visible against the dark panel background.
        /// </summary>
        private static void DrawScrollViewportBorder(Rect viewport)
        {
            Color edgeColor = new Color(1f, 0.75f, 0.3f, 0.35f); // faded amber
            const int thickness = 2;

            GUI.color = edgeColor;
            // Top edge
            GUI.DrawTexture(new Rect(viewport.x, viewport.y, viewport.width, thickness), Texture2D.whiteTexture);
            // Bottom edge
            GUI.DrawTexture(new Rect(viewport.x, viewport.y + viewport.height - thickness, viewport.width, thickness), Texture2D.whiteTexture);
            // Left edge
            GUI.DrawTexture(new Rect(viewport.x, viewport.y, thickness, viewport.height), Texture2D.whiteTexture);
            // Right edge
            GUI.DrawTexture(new Rect(viewport.x + viewport.width - thickness, viewport.y, thickness, viewport.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        // --- Manual scrollbar (replaces IMGUI BeginScrollView) ---

        private static Texture2D _xIconTex;

        /// <summary>
        /// Generates a white X icon texture with the X perfectly centered.
        /// Cached and tinted via GUI.color at draw time.
        /// </summary>
        private static Texture2D GetXIconTexture()
        {
            if (_xIconTex != null) return _xIconTex;

            const int size = 32;
            const int thickness = 3;
            const int margin = 7;

            _xIconTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = Color.clear;

            for (int i = margin; i < size - margin; i++)
            {
                for (int t = 0; t < thickness; t++)
                {
                    int offset = t - thickness / 2;

                    int x1 = i;
                    int y1 = i + offset;
                    if (x1 >= 0 && x1 < size && y1 >= 0 && y1 < size)
                        pixels[y1 * size + x1] = Color.white;

                    int x2 = size - 1 - i;
                    int y2 = i + offset;
                    if (x2 >= 0 && x2 < size && y2 >= 0 && y2 < size)
                        pixels[y2 * size + x2] = Color.white;
                }
            }

            _xIconTex.SetPixels(pixels);
            _xIconTex.Apply();
            return _xIconTex;
        }

        /// <summary>
        /// Draws a pixel-perfect centered X icon using a pre-rendered texture.
        /// </summary>
        private static void DrawXIcon(Rect rect, Color color, float inset)
        {
            Texture2D tex = GetXIconTexture();
            float iconSize = rect.width - inset * 2f;
            Rect iconRect = new Rect(
                rect.x + (rect.width - iconSize) * 0.5f,
                rect.y + (rect.height - iconSize) * 0.5f,
                iconSize, iconSize);
            GUI.color = color;
            GUI.DrawTexture(iconRect, tex);
            GUI.color = Color.white;
        }

        private const float ScrollbarWidth = 12f;
        private static bool _scrollbarDragging;
        private static float _scrollbarDragOffset;

        private static Rect GetScrollbarTrackRect(Rect listRect)
        {
            return new Rect(listRect.x + listRect.width - ScrollbarWidth - 2f,
                listRect.y + 2f, ScrollbarWidth, listRect.height - 4f);
        }

        private static Rect GetScrollbarThumbRect(Rect listRect, float contentHeight, float maxScroll)
        {
            Rect track = GetScrollbarTrackRect(listRect);
            if (maxScroll <= 0f)
                return new Rect(track.x, track.y, track.width, track.height);

            float thumbHeight = Mathf.Max(30f, track.height * (listRect.height / contentHeight));
            float thumbY = track.y + (track.height - thumbHeight) * (_scrollPos.y / maxScroll);
            return new Rect(track.x, thumbY, track.width, thumbHeight);
        }

        private static void HandleScrollbarDrag(Rect listRect, float contentHeight, float maxScroll)
        {
            if (maxScroll <= 0f) return;

            Rect track = GetScrollbarTrackRect(listRect);
            Rect thumb = GetScrollbarThumbRect(listRect, contentHeight, maxScroll);
            Vector2 mousePos = Event.current.mousePosition;

            switch (Event.current.type)
            {
                case EventType.MouseDown:
                    if (Event.current.button == 0 && thumb.Contains(mousePos))
                    {
                        _scrollbarDragging = true;
                        _scrollbarDragOffset = mousePos.y - thumb.y;
                        Event.current.Use();
                    }
                    else if (Event.current.button == 0 && track.Contains(mousePos))
                    {
                        float targetY = mousePos.y - track.y - thumb.height * 0.5f;
                        _scrollPos.y = Mathf.Clamp(
                            targetY / (track.height - thumb.height) * maxScroll,
                            0f, maxScroll);
                        Event.current.Use();
                    }
                    break;

                case EventType.MouseDrag:
                    if (_scrollbarDragging)
                    {
                        float targetY = mousePos.y - track.y - _scrollbarDragOffset;
                        _scrollPos.y = Mathf.Clamp(
                            targetY / (track.height - thumb.height) * maxScroll,
                            0f, maxScroll);
                        Event.current.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (_scrollbarDragging && Event.current.button == 0)
                    {
                        _scrollbarDragging = false;
                        Event.current.Use();
                    }
                    break;
            }
        }

        private static void DrawManualScrollbar(Rect listRect, float contentHeight, float maxScroll)
        {
            if (maxScroll <= 0f) return;

            Rect track = GetScrollbarTrackRect(listRect);
            Rect thumb = GetScrollbarThumbRect(listRect, contentHeight, maxScroll);

            // Track background
            GUI.color = new Color(0.05f, 0.1f, 0.1f, 0.6f);
            GUI.DrawTexture(track, Texture2D.whiteTexture);

            // Thumb — cyan tinted to match DebugMenu theme
            Color thumbColor = _scrollbarDragging
                ? new Color(0.4f, 0.95f, 0.95f, 0.9f)
                : new Color(0.3f, 0.8f, 0.8f, 0.7f);
            GUI.color = thumbColor;
            GUI.DrawTexture(thumb, Texture2D.whiteTexture);

            // Thumb border
            GUI.color = new Color(0.5f, 0.95f, 0.95f, 0.5f);
            GUI.DrawTexture(new Rect(thumb.x, thumb.y, thumb.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(thumb.x, thumb.y + thumb.height - 1f, thumb.width, 1f), Texture2D.whiteTexture);

            GUI.color = Color.white;
        }

        private static void EnsureStyles()
        {
            if (_titleStyle != null) return;

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _titleStyle.normal.textColor = new Color(0.4f, 0.9f, 0.9f);

            _itemStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14, alignment = TextAnchor.MiddleLeft,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _itemStyle.normal.textColor = new Color(0.7f, 0.85f, 0.85f);

            _selectedStyle = new GUIStyle(_itemStyle);
            _selectedStyle.normal.textColor = new Color(0.6f, 1f, 1f);
            _selectedStyle.fontStyle = FontStyle.Bold;

            _valueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13, alignment = TextAnchor.MiddleRight,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _valueStyle.normal.textColor = new Color(0.5f, 0.7f, 0.7f);

            _valueSelectedStyle = new GUIStyle(_valueStyle);
            _valueSelectedStyle.normal.textColor = new Color(0.4f, 1f, 1f);

            _hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12, alignment = TextAnchor.MiddleCenter,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _hintStyle.normal.textColor = new Color(0.4f, 0.6f, 0.6f);

            _statusStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13, alignment = TextAnchor.MiddleLeft,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _statusStyle.normal.textColor = new Color(0.3f, 1f, 1f);

            _sectionStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _sectionStyle.normal.textColor = new Color(0.3f, 0.55f, 0.55f);
        }
    }
}
