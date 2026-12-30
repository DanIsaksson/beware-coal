using System;
using System.Collections.Generic;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Thematic pause menu replacing the game's built-in GamePause011.
    /// Opens with P key or controller Start button. Full controller
    /// navigation: D-pad/stick to move, left/right to adjust, A to confirm,
    /// B or Start to close. Mouse also works.
    ///
    /// Reads/writes the same PlayerPrefs keys as the original pause menu so
    /// settings persist and are applied by the game on next load.
    /// </summary>
    internal static class PauseMenu
    {
        private enum ItemType { Action, Toggle, Slider, Enum }

        private class MenuItem
        {
            public string Label;
            public ItemType Type;
            public Func<float> GetValue;
            public Action<float> SetValue;
            public Action OnActivate;
            public float Min, Max, Step;
            public string[] EnumLabels;
            public Func<float, string> ValueDisplay;  // Takes a value, returns formatted string

            // Section header support
            public bool IsSectionHeader;
            public string SectionKey;       // Unique key for expansion state
            public string ParentSection;    // Which section this item belongs to
            public string ActionId;         // For binding rows: the ControlBindings action ID

            public string GetDisplay()
            {
                float v = GetValue != null ? GetValue() : 0f;
                return GetDisplayForValue(v);
            }

            public string GetDisplayForValue(float value)
            {
                if (ValueDisplay != null) return ValueDisplay(value);
                if (Type == ItemType.Toggle)
                    return value > 0.5f ? "ON" : "OFF";
                if (Type == ItemType.Enum && EnumLabels != null)
                {
                    int idx = Mathf.RoundToInt(value);
                    if (idx >= 0 && idx < EnumLabels.Length)
                        return EnumLabels[idx];
                }
                if (Type == ItemType.Slider)
                    return value.ToString("0.##");
                return "";
            }
        }

        private static readonly List<MenuItem> _items = new List<MenuItem>();
        private static int _selected = 0;
        private static bool _isOpen;
        private static bool _initialized;
        private static Vector2 _scrollPos;
        private static int _lastAutoScrollSelected = -1;
        private static string _statusMessage = "";
        private static float _statusUntil;

        // Pending changes: settings are buffered here and only applied when
        // the user clicks Apply. Key = item index, Value = pending value.
        private static readonly Dictionary<int, float> _pendingValues = new Dictionary<int, float>();

        /// <summary>
        /// Gets the effective value for an item — pending value if one exists,
        /// otherwise the live value from the game/PlayerPrefs.
        /// </summary>
        private static float GetEffectiveValue(int itemIndex, MenuItem item)
        {
            if (_pendingValues.TryGetValue(itemIndex, out float pending))
                return pending;
            return item.GetValue != null ? item.GetValue() : 0f;
        }

        /// <summary>
        /// Sets a pending value for an item. Does NOT call the original SetValue
        /// — that only happens when Apply is clicked.
        /// </summary>
        private static void SetPendingValue(int itemIndex, MenuItem item, float value)
        {
            float clamped = Mathf.Clamp(value, item.Min, item.Max);
            // For enums/toggles, wrap around
            if (item.Type == ItemType.Enum || item.Type == ItemType.Toggle)
            {
                if (clamped > item.Max) clamped = item.Min;
                if (clamped < item.Min) clamped = item.Max;
            }

            // If the pending value matches the live value, remove the pending entry
            float liveValue = item.GetValue != null ? item.GetValue() : 0f;
            if (Mathf.Abs(clamped - liveValue) < 0.001f)
                _pendingValues.Remove(itemIndex);
            else
                _pendingValues[itemIndex] = clamped;
        }

        /// <summary>
        /// Applies all pending changes by calling each item's original SetValue.
        /// </summary>
        private static void ApplyPendingChanges()
        {
            if (_pendingValues.Count == 0)
            {
                SetStatus("No changes to apply");
                return;
            }

            int applied = 0;
            foreach (var kvp in _pendingValues)
            {
                if (kvp.Key >= 0 && kvp.Key < _items.Count)
                {
                    MenuItem item = _items[kvp.Key];
                    if (item.SetValue != null)
                    {
                        item.SetValue(kvp.Value);
                        applied++;
                    }
                }
            }
            _pendingValues.Clear();
            PlayerPrefs.Save();
            SetStatus("Applied " + applied + " change(s)");
            Plugin.Log.LogInfo("PauseMenu: applied " + applied + " pending changes");
        }
        private static bool _prevXClearPressed;

        // Section expansion state (keyed by section name)
        private static readonly Dictionary<string, bool> _sectionExpanded = new Dictionary<string, bool>();
        private static string _currentSection = "";

        // Cached game component references for live settings
        private static Component _vppControl;
        private static float _nextRefSearch;

        // GUI styles
        private static GUIStyle _titleStyle, _itemStyle, _selectedStyle,
            _valueStyle, _valueSelectedStyle, _hintStyle, _statusStyle,
            _sectionStyle;

        public static bool IsOpen => _isOpen;

        // --- Initialization ---

        private static void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;
            BuildMenu();
        }

        private static void BuildMenu()
        {
            _items.Clear();

            // --- Actions ---
            _items.Add(new MenuItem
            {
                Label = "RESUME",
                Type = ItemType.Action,
                OnActivate = () => Close()
            });

            _items.Add(new MenuItem
            {
                Label = "RESET CAR TO ROAD",
                Type = ItemType.Action,
                OnActivate = () =>
                {
                    CarReset.TryResetToNearestRoad();
                    SetStatus(CarReset.LastStatus);
                }
            });

            // --- Display ---
            AddSection("DISPLAY");

            _items.Add(new MenuItem
            {
                Label = "SCREEN MODE",
                Type = ItemType.Enum,
                EnumLabels = new[] { "WINDOWED", "FULLSCREEN" },
                GetValue = () => PlayerPrefs.GetInt("window_Mode", 0),
                SetValue = v =>
                {
                    PlayerPrefs.SetInt("window_Mode", Mathf.RoundToInt(v));
                    ApplyScreenMode(Mathf.RoundToInt(v));
                },
                Min = 0, Max = 1, Step = 1
            });

            _items.Add(new MenuItem
            {
                Label = "RESOLUTION SCALE",
                Type = ItemType.Enum,
                EnumLabels = new[] { "75%", "FULL" },
                // Inverted mapping: display index 0="75%" maps to lower_Res=1,
                // display index 1="FULL" maps to lower_Res=0. This way LEFT
                // decreases quality and RIGHT increases it (Western convention).
                GetValue = () => 1 - PlayerPrefs.GetInt("lower_Res", 0),
                SetValue = v => PlayerPrefs.SetInt("lower_Res", 1 - Mathf.RoundToInt(v)),
                Min = 0, Max = 1, Step = 1
            });

            _items.Add(new MenuItem
            {
                Label = "VSYNC",
                Type = ItemType.Toggle,
                GetValue = () => PlayerPrefs.GetInt("VSync", 1),
                SetValue = v =>
                {
                    PlayerPrefs.SetInt("VSync", Mathf.RoundToInt(v));
                    QualitySettings.vSyncCount = Mathf.RoundToInt(v);
                },
                Min = 0, Max = 1, Step = 1
            });

            // --- Graphics ---
            AddSection("GRAPHICS");

            _items.Add(new MenuItem
            {
                Label = "SHADOWS",
                Type = ItemType.Toggle,
                GetValue = () => PlayerPrefs.GetInt("Shadows", 0),
                SetValue = v =>
                {
                    PlayerPrefs.SetInt("Shadows", Mathf.RoundToInt(v));
                    QualitySettings.shadows = Mathf.RoundToInt(v) == 1
                        ? ShadowQuality.All : ShadowQuality.Disable;
                },
                Min = 0, Max = 1, Step = 1
            });

            _items.Add(new MenuItem
            {
                Label = "SHADOW DISTANCE",
                Type = ItemType.Slider,
                GetValue = () => PlayerPrefs.GetInt("ShadowsDistance", 0),
                SetValue = v =>
                {
                    PlayerPrefs.SetInt("ShadowsDistance", Mathf.RoundToInt(v));
                    QualitySettings.shadowDistance = v;
                },
                Min = 0, Max = 250, Step = 10,
                ValueDisplay = v => Mathf.RoundToInt(v).ToString()
            });

            _items.Add(new MenuItem
            {
                Label = "SHADOW RESOLUTION",
                Type = ItemType.Enum,
                EnumLabels = new[] { "LOW", "MEDIUM", "HIGH" },
                GetValue = () => PlayerPrefs.GetInt("ShadowsResolution", 0),
                SetValue = v =>
                {
                    int val = Mathf.RoundToInt(v);
                    PlayerPrefs.SetInt("ShadowsResolution", val);
                    QualitySettings.shadowResolution = (ShadowResolution)val;
                },
                Min = 0, Max = 2, Step = 1
            });

            _items.Add(new MenuItem
            {
                Label = "MOTION BLUR",
                Type = ItemType.Enum,
                EnumLabels = new[] { "OFF", "NORMAL", "MAX" },
                GetValue = () => PlayerPrefs.GetInt("mo_Blur", 0),
                SetValue = v => PlayerPrefs.SetInt("mo_Blur", Mathf.RoundToInt(v)),
                Min = 0, Max = 2, Step = 1
            });

            _items.Add(new MenuItem
            {
                Label = "HALF-RES TEXTURES",
                Type = ItemType.Toggle,
                GetValue = () => PlayerPrefs.GetInt("hal_fResTex", 0),
                SetValue = v =>
                {
                    PlayerPrefs.SetInt("hal_fResTex", Mathf.RoundToInt(v));
                    QualitySettings.masterTextureLimit = Mathf.RoundToInt(v);
                },
                Min = 0, Max = 1, Step = 1
            });

            // --- Audio ---
            AddSection("AUDIO");

            _items.Add(new MenuItem
            {
                Label = "MUSIC VOLUME",
                Type = ItemType.Slider,
                GetValue = () => PlayerPrefs.GetFloat("MusicVolume", 1f),
                SetValue = v => PlayerPrefs.SetFloat("MusicVolume", v),
                Min = 0f, Max = 1f, Step = 0.05f,
                ValueDisplay = v => (v * 100f).ToString("0") + "%"
            });

            // --- Controls ---
            AddSection("CONTROLS");

            _items.Add(new MenuItem
            {
                Label = "EDITING DEVICE",
                Type = ItemType.Action,
                OnActivate = () =>
                {
                    ControlBindings.CycleMenuSessionDevice();
                    SetStatus("Now editing: " + ControlBindings.MenuSessionDeviceDisplay + " bindings");
                },
                ValueDisplay = v => "< " + ControlBindings.MenuSessionDeviceDisplay + " >"
            });

            // Dynamically generated binding rows from ControlBindings.
            // Each row shows only the binding for the current session device.
            foreach (var binding in ControlBindings.GetAll())
            {
                string actionId = binding.ActionId;
                _items.Add(new MenuItem
                {
                    Label = binding.Label,
                    Type = ItemType.Action,
                    ActionId = actionId,
                    OnActivate = () =>
                    {
                        if (ControlBindings.IsListening)
                        {
                            ControlBindings.CancelListening();
                            SetStatus("Rebind cancelled");
                        }
                        else
                        {
                            ControlBindings.StartListening(actionId);
                            string cancelHint = actionId == "MenuCancel"
                                ? "A to cancel"
                                : "B/Esc to cancel";
                            SetStatus("Press a " + ControlBindings.MenuSessionDeviceDisplay +
                                " input for " + binding.Label + "... (" + cancelHint + ")");
                        }
                    },
                    ValueDisplay = v =>
                    {
                        if (ControlBindings.IsListening && ControlBindings.ListeningAction == actionId)
                            return ">> PRESS INPUT <<";
                        var b = ControlBindings.Get(actionId);
                        return b != null ? b.GetDisplayForDevice(ControlBindings.MenuSessionDevice) : "?";
                    }
                });
            }

            // --- Driving ---
            AddSection("DRIVING");

            _items.Add(new MenuItem
            {
                Label = "STEER ASSIST",
                Type = ItemType.Slider,
                GetValue = () => PlayerPrefs.GetFloat("Assist", 0.9f),
                SetValue = v =>
                {
                    PlayerPrefs.SetFloat("Assist", v);
                    ApplySteerAssist(v);
                },
                Min = 0f, Max = 1f, Step = 0.05f,
                ValueDisplay = v => (v * 100f).ToString("0") + "%"
            });

            _items.Add(new MenuItem
            {
                Label = "TRANSMISSION",
                Type = ItemType.Enum,
                EnumLabels = new[] { "AUTOMATIC", "MANUAL" },
                GetValue = () => PlayerPrefs.GetInt("GearShift", 0),
                SetValue = v =>
                {
                    PlayerPrefs.SetInt("GearShift", Mathf.RoundToInt(v));
                    ApplyTransmission(Mathf.RoundToInt(v));
                },
                Min = 0, Max = 1, Step = 1
            });

            _items.Add(new MenuItem
            {
                Label = "DAMAGE MULTIPLIER",
                Type = ItemType.Slider,
                GetValue = () => PlayerPrefs.GetFloat("SoftMult", 1f),
                SetValue = v => PlayerPrefs.SetFloat("SoftMult", v),
                Min = 0f, Max = 5f, Step = 0.25f,
                ValueDisplay = v => v.ToString("0.00") + "x"
            });

            // --- AI ---
            AddSection("AI TRAFFIC");

            _items.Add(new MenuItem
            {
                Label = "AI BRAKING MOOD",
                Type = ItemType.Enum,
                EnumLabels = new[] { "CAUTIOUS", "NORMAL", "LATE" },
                GetValue = () => PlayerPrefs.GetInt("AIdrivingMood", 2),
                SetValue = v => PlayerPrefs.SetInt("AIdrivingMood", Mathf.RoundToInt(v)),
                Min = 0, Max = 2, Step = 1
            });

            _items.Add(new MenuItem
            {
                Label = "AI DRIVING STYLE",
                Type = ItemType.Enum,
                EnumLabels = new[] { "SLOWER", "NORMAL", "FASTER" },
                GetValue = () => PlayerPrefs.GetInt("AIdrivingStyle", 2),
                SetValue = v => PlayerPrefs.SetInt("AIdrivingStyle", Mathf.RoundToInt(v)),
                Min = 0, Max = 2, Step = 1
            });

            _items.Add(new MenuItem
            {
                Label = "2ND AI CAR",
                Type = ItemType.Enum,
                EnumLabels = new[] { "ACTIVE", "REMOVED" },
                GetValue = () => PlayerPrefs.GetInt("deactivate_BCar", 0),
                SetValue = v => PlayerPrefs.SetInt("deactivate_BCar", Mathf.RoundToInt(v)),
                Min = 0, Max = 1, Step = 1
            });

            // --- World ---
            AddSection("WORLD");

            _items.Add(new MenuItem
            {
                Label = "DAY/NIGHT SPEED",
                Type = ItemType.Slider,
                GetValue = () => PlayerPrefs.GetFloat("DayNightSpeed", 1f),
                SetValue = v => PlayerPrefs.SetFloat("DayNightSpeed", v),
                Min = 0f, Max = 100f, Step = 1f,
                ValueDisplay = v => v.ToString("0")
            });

            // --- Game ---
            AddSection("GAME");

            _items.Add(new MenuItem
            {
                Label = "QUIT GAME",
                Type = ItemType.Action,
                OnActivate = () => Application.Quit()
            });

            // Assign parent sections to all items based on section headers
            AssignParentSections();
        }

        /// <summary>
        /// Walks the item list and assigns each item's ParentSection
        /// based on the most recent section header above it.
        /// </summary>
        private static void AssignParentSections()
        {
            string currentSection = "";
            foreach (var item in _items)
            {
                if (item.IsSectionHeader)
                {
                    currentSection = item.SectionKey;
                    item.ParentSection = currentSection;
                }
                else
                {
                    item.ParentSection = currentSection;
                }
            }
        }

        private static void AddSection(string title)
        {
            if (string.IsNullOrEmpty(title))
            {
                // Empty section = spacer
                _items.Add(new MenuItem
                {
                    Label = "",
                    Type = ItemType.Action,
                    OnActivate = null,
                    ParentSection = _currentSection
                });
                return;
            }

            _currentSection = title;

            // Default sections to collapsed, except the first few.
            // GAME is expanded by default so users can easily find Quit.
            if (!_sectionExpanded.ContainsKey(title))
            {
                _sectionExpanded[title] = title == "DISPLAY" || title == "GRAPHICS" || title == "GAME";
            }

            _items.Add(new MenuItem
            {
                Label = title,
                Type = ItemType.Action,
                IsSectionHeader = true,
                SectionKey = title,
                ParentSection = title,
                OnActivate = () => ToggleSection(title)
            });
        }

        private static void ToggleSection(string sectionKey)
        {
            if (_sectionExpanded.ContainsKey(sectionKey))
                _sectionExpanded[sectionKey] = !_sectionExpanded[sectionKey];
            else
                _sectionExpanded[sectionKey] = true;

            // Re-clamp selection after toggle
            ClampSelection();
        }

        private static bool IsSectionExpanded(string sectionKey)
        {
            return _sectionExpanded.TryGetValue(sectionKey, out bool expanded) && expanded;
        }

        /// <summary>
        /// Returns true if the item should be visible (its section is expanded,
        /// or it's a section header itself, or it has no parent section).
        /// </summary>
        private static bool IsItemVisible(MenuItem item)
        {
            if (item.IsSectionHeader)
                return true;
            if (string.IsNullOrEmpty(item.ParentSection))
                return true;
            return IsSectionExpanded(item.ParentSection);
        }

        private static bool IsSelectable(MenuItem item)
        {
            if (!IsItemVisible(item))
                return false;
            return item.OnActivate != null || item.SetValue != null;
        }

        private static void ClampSelection()
        {
            // Find the nearest visible selectable item
            if (_selected >= 0 && _selected < _items.Count && IsSelectable(_items[_selected]))
                return;

            // Search forward
            for (int i = _selected; i < _items.Count; i++)
            {
                if (IsSelectable(_items[i]))
                {
                    _selected = i;
                    return;
                }
            }
            // Search backward
            for (int i = _selected; i >= 0; i--)
            {
                if (IsSelectable(_items[i]))
                {
                    _selected = i;
                    return;
                }
            }
            _selected = 0;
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
            _pendingValues.Clear(); // Fresh session — discard any stale pending changes
            Time.timeScale = 0f;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            GamePauseManager.SetMouseLookEnabled(false);
            GamePauseManager.SetInputGuiActive(false);
            ControllerNav.ResetState();
            RefreshGameRefs();
            ControlBindings.SnapshotDeviceForMenu();
            Plugin.Log.LogInfo("PauseMenu: opened");
        }

        public static void Close()
        {
            _isOpen = false;
            Time.timeScale = 1f;
            int discarded = _pendingValues.Count;
            _pendingValues.Clear(); // Discard unapplied changes
            PlayerPrefs.Save();
            GamePauseManager.SetMouseLookEnabled(true);
            ControllerNav.ResetState();
            Plugin.Log.LogInfo("PauseMenu: closed" + (discarded > 0 ? ", discarded " + discarded + " unapplied change(s)" : ""));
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

        // --- Update (called from Plugin.Update) ---

        public static void Tick()
        {
            if (!_isOpen) return;

            // While rebinding, suspend all menu navigation — the listening
            // mode captures all input for the binding assignment.
            if (ControlBindings.IsListening)
            {
                // Escape is handled by ControlBindings.TickListening()
                return;
            }

            // Post-capture/cooldown: after a binding is assigned or listening
            // is canceled, suppress menu input briefly so the same key press
            // doesn't also trigger menu actions (e.g., Escape closing the menu
            // right after canceling a rebind).
            if (ControlBindings.IsPostCaptureCooldown || ControlBindings.IsPostCancelCooldown)
            {
                return;
            }

            // X button clears the selected binding (except MenuConfirm).
            // Only applies to binding rows (items with an ActionId).
            if (XInputGamepad.HasAnyDevice())
            {
                if (XInputGamepad.TryReadButton(0x4000, out bool xPressed) && xPressed && !_prevXClearPressed)
                {
                    _prevXClearPressed = true;
                    var selectedItem = _selected >= 0 && _selected < _items.Count ? _items[_selected] : null;
                    if (selectedItem != null && !string.IsNullOrEmpty(selectedItem.ActionId))
                    {
                        if (ControlBindings.ClearBinding(selectedItem.ActionId))
                        {
                            SetStatus("Cleared " + selectedItem.Label + " (" +
                                ControlBindings.MenuSessionDeviceDisplay + ")");
                        }
                        else
                        {
                            SetStatus("Cannot clear Menu Confirm (safeguard)");
                        }
                    }
                }
                else if (!xPressed)
                {
                    _prevXClearPressed = false;
                }
            }

            // B or Start closes
            if (ControllerNav.CancelPressed() || ControllerNav.StartPressed())
            {
                Close();
                return;
            }

            // Directional navigation
            int dir = ControllerNav.GetDirection();
            if (dir >= 0)
            {
                switch (dir)
                {
                    case 0: MoveSelection(-1); break; // Up
                    case 1: MoveSelection(1); break;  // Down
                    case 2: AdjustSelected(-1); break; // Left = decrease
                    case 3: AdjustSelected(1); break;  // Right = increase
                }
            }

            // Right analog stick free-scrolls without changing selection
            HandleRightStickScroll();

            // A confirms / activates — controller A or keyboard Return/Space/E
            if (ControllerNav.ConfirmPressed() ||
                Input.GetKeyDown(KeyCode.Return) ||
                Input.GetKeyDown(KeyCode.KeypadEnter) ||
                Input.GetKeyDown(KeyCode.Space) ||
                Input.GetKeyDown(KeyCode.E))
            {
                ActivateSelected();
            }

            // Keyboard: Escape or P also closes
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.P))
            {
                Close();
            }
        }

        /// <summary>
        /// Right analog stick free-scrolls the list without moving the selection.
        /// <summary>
        /// Right analog stick free-scrolls the list without moving the selection.
        /// Reads the stick directly from XInput — NOT Input.GetAxis("Mouse Y"),
        /// which Unity maps to BOTH the physical mouse Y delta AND the controller
        /// right stick. Using the Unity axis meant moving the physical mouse
        /// scrolled the menu.
        /// </summary>
        private static void HandleRightStickScroll()
        {
            if (!XInputGamepad.HasAnyDevice())
                return; // No XInput controller — skip (Unity axes are mouse-polluted)

            ushort buttons;
            float lt, rt, lx, ly, rx, ry;
            int slot;
            if (!XInputGamepad.TryReadFullState(out buttons, out lt, out rt,
                out lx, out ly, out rx, out ry, out slot))
                return;

            float stickY = ry; // XInput: stick up = positive

            const float deadzone = 0.15f;
            if (Mathf.Abs(stickY) < deadzone) return;

            // Content/view metrics (mirrors Draw layout)
            const float viewHeight = 397f; // box.height - 183f (matches listRect)
            float contentHeight = 20f;
            foreach (var item in _items)
            {
                bool selectable = IsSelectable(item);
                if (!selectable && !string.IsNullOrEmpty(item.Label))
                    contentHeight += 28f; // section header
                else if (!selectable)
                    contentHeight += 8f;
                else
                    contentHeight += 32f;
            }

            const float scrollSpeed = 500f;
            // XInput right stick Y: up = positive. Stick up → scroll up (decrease y).
            _scrollPos.y -= stickY * scrollSpeed * Time.unscaledDeltaTime;

            float maxScroll = Mathf.Max(0f, contentHeight - viewHeight);
            _scrollPos.y = Mathf.Clamp(_scrollPos.y, 0f, maxScroll);

            // Suppress auto-scroll during manual scroll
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

                    // Wrap past the last item → reset scroll to top
                    if (delta > 0 && idx < oldIdx)
                        _scrollPos.y = 0f;
                    return;
                }
            }
        }

        private static void AdjustSelected(int direction)
        {
            if (_selected < 0 || _selected >= _items.Count) return;
            MenuItem item = _items[_selected];
            if (item.SetValue == null) return;

            float current = GetEffectiveValue(_selected, item);
            float newValue = current + direction * item.Step;
            SetPendingValue(_selected, item, newValue);
        }

        private static void ActivateSelected()
        {
            if (_selected < 0 || _selected >= _items.Count) return;
            MenuItem item = _items[_selected];

            if (item.Type == ItemType.Action && item.OnActivate != null)
            {
                // Actions (like Apply, Quit, Reset) execute immediately —
                // they're not settings that need buffering.
                item.OnActivate();
            }
            else if (item.Type == ItemType.Toggle && item.SetValue != null)
            {
                float current = GetEffectiveValue(_selected, item);
                SetPendingValue(_selected, item, current > 0.5f ? 0f : 1f);
            }
            else if (item.Type == ItemType.Enum && item.SetValue != null)
            {
                // Confirm cycles to next enum value (buffered)
                AdjustSelected(1);
            }
        }

        // --- Live settings application ---

        private static void RefreshGameRefs()
        {
            if (Time.unscaledTime < _nextRefSearch) return;
            _nextRefSearch = Time.unscaledTime + 2f;

            if (_vppControl == null)
            {
                try
                {
                    Type t = CarReset.GetTypeByName("VehiclePhysics.VPVehicleController");
                    if (t != null)
                        _vppControl = UnityEngine.Object.FindObjectOfType(t) as Component;
                }
                catch { }
            }
        }

        private static void ApplyScreenMode(int mode)
        {
            try
            {
                if (mode == 0)
                {
                    Screen.SetResolution(Screen.width, Screen.height, FullScreenMode.Windowed);
                }
                else
                {
                    int w = Screen.currentResolution.width;
                    int h = Screen.currentResolution.height;
                    int lowerRes = PlayerPrefs.GetInt("lower_Res", 0);
                    if (lowerRes == 1)
                    {
                        w = Mathf.FloorToInt(w * 0.75f);
                        h = Mathf.FloorToInt(h * 0.75f);
                    }
                    Screen.SetResolution(w, h, FullScreenMode.ExclusiveFullScreen);
                }
                SetStatus(mode == 0 ? "Windowed mode" : "Fullscreen");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("PauseMenu: screen mode change failed: " + ex.Message);
            }
        }

        private static void ApplySteerAssist(float value)
        {
            try
            {
                if (_vppControl != null)
                {
                    var steeringAids = _vppControl.GetType().GetField("steeringAids")?.GetValue(_vppControl);
                    if (steeringAids != null)
                    {
                        var helpRatio = steeringAids.GetType().GetField("helpRatio");
                        helpRatio?.SetValue(steeringAids, value);
                    }
                }
            }
            catch { }
        }

        private static void ApplyTransmission(int manual)
        {
            try
            {
                if (_vppControl != null)
                {
                    var gearbox = _vppControl.GetType().GetField("gearbox")?.GetValue(_vppControl);
                    if (gearbox != null)
                    {
                        var autoShift = gearbox.GetType().GetField("autoShift");
                        autoShift?.SetValue(gearbox, manual == 0);
                    }
                }
            }
            catch { }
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

            const float w = 520f;
            const float h = 580f;
            Rect box = new Rect(
                (Screen.width - w) * 0.5f,
                (Screen.height - h) * 0.5f,
                w, h);

            // --- Apply button: handle clicks FIRST, before any other UI ---
            // This ensures the Apply button takes precedence over items
            // layered underneath it. The button is drawn later (on top),
            // but click handling happens here so no double-activation.
            Rect applyRect = new Rect(box.x + box.width * 0.5f - 100f, box.y + box.height - 130f, 200f, 36f);
            bool hasPending = _pendingValues.Count > 0;
            if (hasPending && Event.current.type == EventType.MouseDown &&
                Event.current.button == 0 && applyRect.Contains(Event.current.mousePosition))
            {
                ApplyPendingChanges();
                Event.current.Use();
            }

            // Dim the background
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            // Panel background with retro styling
            RetroFilter.DrawPanel(box, new Color(1f, 0.65f, 0.1f, 0.9f), 2f);

            // Title bar
            Rect titleRect = new Rect(box.x, box.y, box.width, 40f);
            GUI.color = new Color(0.15f, 0.12f, 0.08f, 1f);
            GUI.DrawTexture(titleRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 16f, box.y + 6f, box.width - 70f, 30f),
                "BEWARE // PAUSED", _titleStyle);

            // X close button — upper right corner of title bar
            Rect closeBtnRect = new Rect(box.x + box.width - 34f, box.y + 7f, 26f, 26f);
            bool closeHover = closeBtnRect.Contains(Event.current.mousePosition);
            Color closeBg = closeHover
                ? new Color(0.5f, 0.2f, 0.08f, 0.95f)
                : new Color(0.2f, 0.14f, 0.08f, 0.9f);
            Color closeBorder = closeHover
                ? new Color(1f, 0.9f, 0.5f, 1f)
                : new Color(1f, 0.65f, 0.1f, 0.9f);
            GUI.color = closeBg;
            GUI.DrawTexture(closeBtnRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            Plugin.DrawBorder(closeBtnRect, closeBorder, 1);

            // Draw X as a pre-rendered texture for pixel-perfect centering
            Color xColor = closeHover
                ? new Color(1f, 0.95f, 0.7f)
                : new Color(1f, 0.75f, 0.3f);
            DrawXIcon(closeBtnRect, xColor, 5f);

            if (Event.current.type == EventType.MouseDown &&
                Event.current.button == 0 && closeBtnRect.Contains(Event.current.mousePosition))
            {
                Close();
                Event.current.Use();
                return;
            }

            // Menu items in a scroll view — shrunk to make room for Apply button
            // List ends 5px above the Apply button (which sits at box.height - 130f)
            Rect listRect = new Rect(box.x + 10f, box.y + 48f, box.width - 20f, box.height - 183f);

            // Calculate content height (only visible items)
            float contentHeight = 0f;
            foreach (var item in _items)
            {
                if (!IsItemVisible(item)) continue;
                if (item.IsSectionHeader)
                    contentHeight += 28f;
                else if (!IsSelectable(item) && !string.IsNullOrEmpty(item.Label))
                    contentHeight += item.ValueDisplay != null ? 32f : 28f;
                else if (!IsSelectable(item))
                    contentHeight += 8f;
                else
                    contentHeight += 32f;
            }
            contentHeight += 20f;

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
                MenuItem item = _items[i];

                // Skip items in collapsed sections
                if (!IsItemVisible(item))
                    continue;

                bool selected = i == _selected;
                bool selectable = IsSelectable(item);

                // Section header (now selectable — click to expand/collapse)
                if (item.IsSectionHeader)
                {
                    bool expanded = IsSectionExpanded(item.SectionKey);
                    string arrow = expanded ? "\u25BC" : "\u25B6"; // ▼ or ►

                    Rect headerRect = new Rect(4f, y, listRect.width - 24f, 26f);

                    // Hover effect
                    bool headerHover = headerRect.Contains(Event.current.mousePosition);
                    if (headerHover && !selected)
                    {
                        GUI.color = new Color(0.2f, 0.15f, 0.08f, 0.6f);
                        GUI.DrawTexture(headerRect, Texture2D.whiteTexture);
                        GUI.color = Color.white;
                    }

                    // Selection highlight for section headers
                    if (selected)
                    {
                        GUI.color = new Color(0.35f, 0.25f, 0.1f, 0.9f);
                        GUI.DrawTexture(headerRect, Texture2D.whiteTexture);
                        GUI.color = Color.white;
                        Plugin.DrawBorder(headerRect, new Color(1f, 0.65f, 0.1f, 0.9f), 1);
                    }

                    GUIStyle headerStyle = selected ? _selectedStyle : _sectionStyle;
                    GUI.Label(new Rect(8f, y, listRect.width - 30f, 24f),
                        arrow + " " + item.Label, headerStyle);

                    // Mouse click — toggle expand/collapse
                    if (Event.current.type == EventType.MouseDown &&
                        Event.current.button == 0 && headerRect.Contains(Event.current.mousePosition))
                    {
                        _selected = i;
                        ToggleSection(item.SectionKey);
                        Event.current.Use();
                    }

                    y += 28f;
                    continue;
                }

                // Non-selectable label (subsection like "— Modded —" or info rows)
                if (!selectable && !string.IsNullOrEmpty(item.Label))
                {
                    // Check if this is an info row with a value display
                    bool hasValueDisplay = item.ValueDisplay != null;

                    if (hasValueDisplay)
                    {
                        // Info row: label on left, value on right
                        Rect infoRect = new Rect(4f, y, listRect.width - 24f, 30f);
                        GUI.Label(new Rect(infoRect.x + 10f, infoRect.y + 4f, infoRect.width * 0.55f, 24f),
                            item.Label, _itemStyle);
                        GUI.Label(new Rect(infoRect.x + infoRect.width * 0.55f, infoRect.y + 4f, infoRect.width * 0.42f, 24f),
                            item.GetDisplay(), _valueStyle);
                        y += 32f;
                    }
                    else
                    {
                        // Plain subsection header
                        GUI.Label(new Rect(8f, y, listRect.width - 30f, 24f), item.Label, _sectionStyle);
                        y += 28f;
                    }
                    continue;
                }
                if (!selectable)
                {
                    y += 8f;
                    continue;
                }

                Rect itemRect = new Rect(4f, y, listRect.width - 24f, 30f);

                // Selection highlight
                if (selected)
                {
                    GUI.color = new Color(0.35f, 0.25f, 0.1f, 0.9f);
                    GUI.DrawTexture(itemRect, Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    Plugin.DrawBorder(itemRect, new Color(1f, 0.65f, 0.1f, 0.9f), 1);
                }

                // Label
                GUIStyle labelStyle = selected ? _selectedStyle : _itemStyle;
                GUI.Label(new Rect(itemRect.x + 10f, itemRect.y + 4f, itemRect.width * 0.55f, 24f),
                    item.Label, labelStyle);

                // Value / control — shown for non-Action types OR Action items with a ValueDisplay
                if (item.Type != ItemType.Action || item.ValueDisplay != null)
                {
                    float effectiveValue = GetEffectiveValue(i, item);
                    string display = item.GetDisplayForValue(effectiveValue);
                    bool isAdjustable = item.Type != ItemType.Action && item.SetValue != null;
                    bool itemHasPending = _pendingValues.ContainsKey(i);

                    if (isAdjustable)
                    {
                        // --- Clickable arrow buttons with hover/pressed states ---
                        float arrowSize = 24f;
                        float arrowY = itemRect.y + 3f;
                        Rect leftArrowRect = new Rect(itemRect.x + itemRect.width * 0.50f, arrowY, arrowSize, arrowSize);
                        Rect rightArrowRect = new Rect(itemRect.x + itemRect.width - arrowSize - 4f, arrowY, arrowSize, arrowSize);
                        Rect valueRect = new Rect(leftArrowRect.x + arrowSize + 2f, itemRect.y + 4f,
                            rightArrowRect.x - leftArrowRect.x - arrowSize - 6f, 24f);

                        Vector2 mousePos = Event.current.mousePosition;
                        bool leftHover = leftArrowRect.Contains(mousePos);
                        bool rightHover = rightArrowRect.Contains(mousePos);

                        // Left arrow button
                        DrawArrowButton(leftArrowRect, "<", leftHover, selected);
                        // Value display (show pending in a different color)
                        GUIStyle valStyle = itemHasPending ? _valueSelectedStyle : (selected ? _valueSelectedStyle : _valueStyle);
                        if (itemHasPending && !selected)
                        {
                            // Pending indicator: amber tint
                            GUI.color = new Color(1f, 0.8f, 0.3f);
                            GUI.Label(valueRect, display, _valueStyle);
                            GUI.color = Color.white;
                        }
                        else
                        {
                            GUI.Label(valueRect, display, valStyle);
                        }
                        // Right arrow button
                        DrawArrowButton(rightArrowRect, ">", rightHover, selected);

                        // Arrow click handling
                        if (Event.current.type == EventType.MouseDown && Event.current.button == 0)
                        {
                            if (leftArrowRect.Contains(mousePos))
                            {
                                _selected = i;
                                AdjustSelected(-1);
                                Event.current.Use();
                            }
                            else if (rightArrowRect.Contains(mousePos))
                            {
                                _selected = i;
                                AdjustSelected(1);
                                Event.current.Use();
                            }
                        }
                    }
                    else
                    {
                        // Non-adjustable: just show the value
                        GUIStyle valueStyle = selected ? _valueSelectedStyle : _valueStyle;
                        GUI.Label(new Rect(itemRect.x + itemRect.width * 0.55f, itemRect.y + 4f, itemRect.width * 0.42f, 24f),
                            display, valueStyle);
                    }
                }

                // Mouse click on row body — select and activate (for Actions/Toggles)
                // Arrow clicks are handled above and consume the event first.
                if (Event.current.type == EventType.MouseDown)
                {
                    if (itemRect.Contains(Event.current.mousePosition))
                    {
                        _selected = i;
                        if (Event.current.button == 0 && item.Type == ItemType.Action)
                            ActivateSelected();
                        else if (Event.current.button == 0 && item.Type == ItemType.Toggle)
                            ActivateSelected();
                        Event.current.Use();
                    }
                }

                y += 32f;
            }

            GUI.EndGroup();

            // Draw manual scrollbar (draggable)
            DrawManualScrollbar(listRect, contentHeight, maxScroll);

            // Faded amber border around the scroll viewport
            DrawScrollViewportBorder(listRect);

            // Auto-scroll only when selection changed (so right-stick manual
            // scrolling isn't overridden)
            if (_selected != _lastAutoScrollSelected)
            {
                _lastAutoScrollSelected = _selected;

                // Calculate content height (only visible items)
                float contentH = 20f;
                foreach (var item in _items)
                {
                    if (!IsItemVisible(item)) continue;
                    if (item.IsSectionHeader)
                        contentH += 28f;
                    else if (!IsSelectable(item) && !string.IsNullOrEmpty(item.Label))
                        contentH += item.ValueDisplay != null ? 32f : 28f;
                    else if (!IsSelectable(item))
                        contentH += 8f;
                    else
                        contentH += 32f;
                }
                float autoMaxScroll = Mathf.Max(0f, contentH - listRect.height);

                // Calculate the Y position of the selected item
                float selectedY = 4f;
                for (int i = 0; i < _selected; i++)
                {
                    if (!IsItemVisible(_items[i])) continue;
                    if (_items[i].IsSectionHeader)
                        selectedY += 28f;
                    else if (!IsSelectable(_items[i]) && !string.IsNullOrEmpty(_items[i].Label))
                        selectedY += _items[i].ValueDisplay != null ? 32f : 28f;
                    else if (!IsSelectable(_items[i]))
                        selectedY += 8f;
                    else
                        selectedY += 32f;
                }

                // Check if the selected item is the last visible selectable one
                bool isLastSelectable = true;
                for (int i = _selected + 1; i < _items.Count; i++)
                {
                    if (IsSelectable(_items[i])) { isLastSelectable = false; break; }
                }

                if (isLastSelectable)
                {
                    // Last item → scroll all the way to the bottom
                    _scrollPos.y = autoMaxScroll;
                }
                else
                {
                    if (selectedY < _scrollPos.y)
                        _scrollPos.y = selectedY;
                    else if (selectedY + 32f > _scrollPos.y + listRect.height)
                        _scrollPos.y = selectedY + 32f - listRect.height;
                }

                _scrollPos.y = Mathf.Clamp(_scrollPos.y, 0f, autoMaxScroll);
            }

            // --- Apply button (always visible, below scroll area) ---
            // Click handling is done at the top of Draw() for proper layering.
            // Here we only draw the button visuals.
            bool applyHover = applyRect.Contains(Event.current.mousePosition);
            Color applyBg = hasPending
                ? new Color(0.4f, 0.25f, 0.05f, 1f)
                : new Color(0.15f, 0.12f, 0.08f, 1f);
            Color applyBorder = hasPending
                ? new Color(1f, 0.85f, 0.3f, 1f)
                : new Color(0.5f, 0.4f, 0.25f, 0.6f);

            if (applyHover && hasPending)
                applyBg = new Color(0.55f, 0.35f, 0.08f, 1f);

            GUI.color = applyBg;
            GUI.DrawTexture(applyRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            Plugin.DrawBorder(applyRect, applyBorder, hasPending ? 2 : 1);

            string applyText = hasPending
                ? "APPLY (" + _pendingValues.Count + ")"
                : "APPLY";
            // Dedicated center-aligned style — _valueSelectedStyle is MiddleRight
            // (for value labels) which would push the Apply text off-center.
            GUIStyle applyStyle = new GUIStyle(_hintStyle);
            applyStyle.alignment = TextAnchor.MiddleCenter;
            applyStyle.fontStyle = FontStyle.Bold;
            applyStyle.normal.textColor = hasPending
                ? new Color(1f, 0.85f, 0.4f)
                : new Color(0.55f, 0.5f, 0.45f);
            GUI.Label(applyRect, applyText, applyStyle);

            // Status message
            if (Time.unscaledTime < _statusUntil)
            {
                GUI.Label(new Rect(box.x + 16f, box.y + box.height - 88f, box.width - 32f, 22f),
                    _statusMessage, _statusStyle);
            }

            // Controller hints footer — inset so it doesn't cover the panel border
            Rect hintRect = new Rect(box.x + 2f, box.y + box.height - 26f, box.width - 4f, 22f);
            GUI.color = new Color(0.12f, 0.1f, 0.08f, 1f);
            GUI.DrawTexture(hintRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + 12f, box.y + box.height - 25f, box.width - 24f, 22f),
                "D-pad/stick: navigate  \u25C0\u25B6 adjust  [A] select  [X] clear binding  [B] back  [Start] resume",
                _hintStyle);

            // Redraw panel border on top of footer to keep edges cohesive
            GUI.color = new Color(1f, 0.65f, 0.1f, 0.9f);
            const float bt = 2f;
            GUI.DrawTexture(new Rect(box.x, box.y, box.width, bt), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x, box.y + box.height - bt, box.width, bt), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x, box.y, bt, box.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x + box.width - bt, box.y, bt, box.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            // Apply post-apocalyptic CRT filter over the entire menu
            RetroFilter.End(box);
        }

        /// <summary>
        /// Draws a faded amber border around the scroll viewport to make the
        /// top/bottom edges clearly visible against the dark panel background.
        /// </summary>
        private static void DrawScrollViewportBorder(Rect viewport)
        {
            Color edgeColor = new Color(1f, 0.75f, 0.3f, 0.35f);
            const int thickness = 2;

            GUI.color = edgeColor;
            GUI.DrawTexture(new Rect(viewport.x, viewport.y, viewport.width, thickness), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(viewport.x, viewport.y + viewport.height - thickness, viewport.width, thickness), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(viewport.x, viewport.y, thickness, viewport.height), Texture2D.whiteTexture);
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

                    // Diagonal 1: top-left to bottom-right
                    int x1 = i;
                    int y1 = i + offset;
                    if (x1 >= 0 && x1 < size && y1 >= 0 && y1 < size)
                        pixels[y1 * size + x1] = Color.white;

                    // Diagonal 2: top-right to bottom-left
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

        /// <summary>
        /// Draws a clickable arrow button with hover and visual feedback.
        /// </summary>
        private static void DrawArrowButton(Rect rect, string arrow, bool hover, bool selected)
        {
            Color bgColor;
            Color textColor;
            Color borderColor;

            if (hover)
            {
                bgColor = new Color(0.6f, 0.4f, 0.1f, 0.95f);
                textColor = new Color(1f, 0.95f, 0.7f);
                borderColor = new Color(1f, 0.9f, 0.5f, 1f);
            }
            else if (selected)
            {
                bgColor = new Color(0.3f, 0.2f, 0.08f, 0.9f);
                textColor = new Color(1f, 0.85f, 0.4f);
                borderColor = new Color(1f, 0.65f, 0.1f, 0.7f);
            }
            else
            {
                bgColor = new Color(0.15f, 0.12f, 0.08f, 0.7f);
                textColor = new Color(0.7f, 0.6f, 0.45f);
                borderColor = new Color(0.4f, 0.3f, 0.2f, 0.5f);
            }

            GUI.color = bgColor;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            Plugin.DrawBorder(rect, borderColor, 1);

            GUIStyle arrowStyle = new GUIStyle(_valueSelectedStyle);
            arrowStyle.alignment = TextAnchor.MiddleCenter;
            arrowStyle.normal.textColor = textColor;
            arrowStyle.fontSize = 16;
            arrowStyle.fontStyle = FontStyle.Bold;
            GUI.Label(rect, arrow, arrowStyle);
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
                        // Click on track — jump to position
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
            GUI.color = new Color(0.1f, 0.08f, 0.05f, 0.6f);
            GUI.DrawTexture(track, Texture2D.whiteTexture);

            // Thumb
            Color thumbColor = _scrollbarDragging
                ? new Color(1f, 0.8f, 0.4f, 0.9f)
                : new Color(1f, 0.65f, 0.2f, 0.7f);
            GUI.color = thumbColor;
            GUI.DrawTexture(thumb, Texture2D.whiteTexture);

            // Thumb border
            GUI.color = new Color(1f, 0.85f, 0.5f, 0.5f);
            GUI.DrawTexture(new Rect(thumb.x, thumb.y, thumb.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(thumb.x, thumb.y + thumb.height - 1f, thumb.width, 1f), Texture2D.whiteTexture);

            GUI.color = Color.white;
        }

        private static void EnsureStyles()
        {
            if (_titleStyle != null) return;

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20, fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _titleStyle.normal.textColor = new Color(1f, 0.75f, 0.3f);

            _itemStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15, alignment = TextAnchor.MiddleLeft,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _itemStyle.normal.textColor = new Color(0.8f, 0.75f, 0.7f);

            _selectedStyle = new GUIStyle(_itemStyle);
            _selectedStyle.normal.textColor = new Color(1f, 0.9f, 0.6f);
            _selectedStyle.fontStyle = FontStyle.Bold;

            _valueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14, alignment = TextAnchor.MiddleRight,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _valueStyle.normal.textColor = new Color(0.6f, 0.55f, 0.5f);

            _valueSelectedStyle = new GUIStyle(_valueStyle);
            _valueSelectedStyle.normal.textColor = new Color(1f, 0.85f, 0.4f);
            _valueSelectedStyle.alignment = TextAnchor.MiddleRight;

            _hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12, alignment = TextAnchor.MiddleCenter,
                wordWrap = false, clipping = TextClipping.Clip
            };
            _hintStyle.normal.textColor = new Color(0.55f, 0.5f, 0.45f);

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
            _sectionStyle.normal.textColor = new Color(0.5f, 0.4f, 0.3f);
        }
    }
}
