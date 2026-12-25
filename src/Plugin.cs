using System;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BewareQoL
{
    [BepInPlugin(Guid, "BEWARE QoL Suite", Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "local.beware.qol";
        public const string Version = "2.8.6";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        // --- Config: Camera ---
        internal static ConfigEntry<bool> DisableAutoRecenter;

        // --- Config: Throttle ---
        internal static ConfigEntry<bool> UseTriggerThrottle;
        internal static ConfigEntry<bool> KeyboardOverride;
        internal static ConfigEntry<float> TriggerDeadzone;

        // --- Config: Hotkeys ---
        internal static ConfigEntry<string> KeyDebugOverlay;
        internal static ConfigEntry<string> KeyGameMenu;
        internal static ConfigEntry<string> KeyConsole;
        internal static ConfigEntry<bool> ShowStartMenuHints;

        // --- Config: Car Reset ---
        internal static ConfigEntry<bool> EnableDpadReset;
        internal static ConfigEntry<float> ResetHeightOffset;
        internal static ConfigEntry<float> MaxResetDistance;

        // --- Config: Unstuck ---
        internal static ConfigEntry<bool> EnableUnstuck;
        internal static ConfigEntry<float> UnstuckDistance;
        internal static ConfigEntry<string> KeyUnstuck;

        // --- Module state ---
        internal static bool DebugOverlayVisible;
        internal static bool GameMenuVisible;
        internal static bool ConsoleVisible;

        private float _nextPadLog;
        private float _nextJoystickCheck;
        private float _nextDeviceCheck;
        private string _joysticks = string.Empty;
        private bool _hasXInput;
        private GUIStyle _overlayStyle;
        private GUIStyle _hintStyle;
        private string _currentScene = string.Empty;

        // D-pad reset state
        private bool _dpadUpWasPressed;
        private float _dpadResetCooldown;

        // Unstuck state
        private bool _dpadDownWasPressed;
        private float _unstuckCooldown;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            // --- Camera ---
            DisableAutoRecenter = Config.Bind(
                "Camera",
                "DisableAutoRecenter",
                true,
                "The vanilla camera recenters after ~2 seconds without look input. " +
                "true keeps the view where you put it.");

            // --- Throttle ---
            UseTriggerThrottle = Config.Bind(
                "Throttle",
                "UseTriggerThrottle",
                true,
                "Read L2/R2 for throttle and brake instead of the left stick's vertical axis.");

            KeyboardOverride = Config.Bind(
                "Throttle",
                "KeyboardOverride",
                true,
                "While W/S or arrow keys are held, use keyboard throttle instead of triggers.");

            TriggerDeadzone = Config.Bind(
                "Throttle",
                "TriggerDeadzone",
                0.08f,
                "Trigger values at or below this are treated as released (0.0 - 0.5).");

            TriggerInput.Bind(Config);
            SteeringInput.Bind(Config);
            DpadInput.Bind(Config);
            ControllerNav.Bind(Config);
            WiperControl.Bind(Config);
            ControlBindings.Bind(Config);

            // --- Hotkeys ---
            KeyDebugOverlay = Config.Bind(
                "Hotkeys",
                "DebugOverlay",
                "F1",
                "Key to toggle the debug overlay (FPS, speed, RPM, position, inputs).");

            KeyGameMenu = Config.Bind(
                "Hotkeys",
                "GameMenu",
                "F2",
                "Key to toggle the in-game menu (teleport, PlayerPrefs, freecam).");

            KeyConsole = Config.Bind(
                "Hotkeys",
                "Console",
                "F3",
                "Key to toggle the developer console.");

            ShowStartMenuHints = Config.Bind(
                "Hotkeys",
                "ShowStartMenuHints",
                true,
                "Show a hotkey reference panel on the start menu screen.");

            // --- Car Reset ---
            EnableDpadReset = Config.Bind(
                "CarReset",
                "EnableDpadUpReset",
                true,
                "Press D-pad Up on a controller to reset the car onto the nearest road.");

            ResetHeightOffset = Config.Bind(
                "CarReset",
                "HeightOffset",
                0.5f,
                "How far above the road surface to place the car when resetting. " +
                "Keep low (0.3-1.0) to avoid dropping from height.");

            MaxResetDistance = Config.Bind(
                "CarReset",
                "MaxResetDistance",
                500f,
                "Maximum distance (meters) to teleport when resetting to nearest road. " +
                "If the nearest cached road is farther than this, the car is reset " +
                "on the spot instead. Increase if resets stop working in open areas.");

            // --- Unstuck ---
            EnableUnstuck = Config.Bind(
                "Unstuck",
                "Enabled",
                true,
                "Enable the unstuck escape (D-pad Down or keyboard key). Moves the car " +
                "~10m ahead along the nearest road — useful when pinned by the enemy car.");

            UnstuckDistance = Config.Bind(
                "Unstuck",
                "Distance",
                10f,
                "How many meters ahead to move when unstucking (along the nearest road).");

            KeyUnstuck = Config.Bind(
                "Unstuck",
                "KeyboardKey",
                "G",
                "Keyboard key for unstuck. Controller: D-pad Down (uses calibrated D-pad).");

            Log.LogInfo("BEWARE QoL Suite " + Version + " loading");
            Patches.Apply();
            RoadNetwork.Init();

            _hasXInput = XInputGamepad.HasAnyDevice();
            Log.LogInfo("XInput controller visible at startup: " + _hasXInput);
            LogTriggerAxes();
            DetectAndLogController();

            if (!_hasXInput && !TriggerInput.IsCalibrated)
            {
                Log.LogWarning("No XInput pad and no trigger calibration yet: press F10 in game.");
            }

            LogJoysticks(force: true);
            SceneManager.sceneLoaded += OnSceneLoaded;
            _currentScene = SceneManager.GetActiveScene().name;
            Log.LogInfo("Active scene: " + _currentScene);
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _currentScene = scene.name;
            Log.LogInfo("Scene loaded: " + _currentScene);
            // Re-scan road network after scene load
            RoadNetwork.OnSceneLoaded();
            // Re-find and disable the original pause menu in the new scene
            GamePauseManager.OnSceneLoaded();
            // Clear cached wiper component
            WiperControl.OnSceneLoaded();
            // Close all windows on scene change
            DebugOverlayVisible = false;
            GameMenuVisible = false;
            ConsoleVisible = false;
            if (PauseMenu.IsOpen) PauseMenu.Close();
            if (DebugMenu.IsOpen) DebugMenu.Close();
            FreeCamera.Disable();
        }

        private void Update()
        {
            Calibration.Tick();
            DpadCalibration.Tick();
            ControllerNav.Tick();
            ControlBindings.Tick();
            WiperControl.Tick();
            RoadNetwork.Tick();
            FreeCamera.Tick();
            CarReset.Tick();
            GamePauseManager.Tick();
            PauseMenu.Tick();
            DebugMenu.Tick();
            StartMenuNavigator.Tick(IsStartMenuScene());

            // Diagnostic: log joystick button presses to identify mapping
            ControllerNav.LogButtonPresses();

            // --- Pause menu: bound key or controller Start ---
            if (!PauseMenu.IsOpen && !DebugMenu.IsOpen)
            {
                if (ControlBindings.WasPressed("PauseMenu"))
                {
                    // Don't open pause during calibration or other modals
                    if (!Calibration.Active && !DpadCalibration.Active &&
                        !GameMenuVisible && !ConsoleVisible && !ControlBindings.IsListening)
                    {
                        PauseMenu.Open();
                    }
                }
            }

            // --- Debug menu: bound key or controller Select ---
            if (!DebugMenu.IsOpen && !PauseMenu.IsOpen)
            {
                if (ControlBindings.WasPressed("DebugMenu"))
                {
                    if (!Calibration.Active && !DpadCalibration.Active &&
                        !GameMenuVisible && !ConsoleVisible && !ControlBindings.IsListening)
                    {
                        DebugMenu.Open();
                    }
                }
            }

            // --- Global Escape: close any open QoL window ---
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (ConsoleVisible)
                {
                    ConsoleVisible = false;
                    ConsoleWindow.OnClose();
                    Log.LogInfo("Console: OFF (Escape)");
                }
                else if (GameMenuVisible)
                {
                    GameMenuVisible = false;
                    Log.LogInfo("Game menu: OFF (Escape)");
                }
            }

            // --- Hotkey: Debug Overlay ---
            if (!PauseMenu.IsOpen && !DebugMenu.IsOpen &&
                ControlBindings.WasPressed("DebugOverlay"))
            {
                DebugOverlayVisible = !DebugOverlayVisible;
                Log.LogInfo("Debug overlay: " + (DebugOverlayVisible ? "ON" : "OFF"));
            }

            // --- Hotkey: Game Menu ---
            if (!PauseMenu.IsOpen && !DebugMenu.IsOpen &&
                ControlBindings.WasPressed("GameMenu"))
            {
                GameMenuVisible = !GameMenuVisible;
                ConsoleVisible = false;
                if (GameMenuVisible)
                {
                    Cursor.visible = true;
                    Cursor.lockState = CursorLockMode.None;
                }
                Log.LogInfo("Game menu: " + (GameMenuVisible ? "ON" : "OFF"));
            }

            // --- Hotkey: Console ---
            if (!PauseMenu.IsOpen && !DebugMenu.IsOpen &&
                ControlBindings.WasPressed("Console"))
            {
                ConsoleVisible = !ConsoleVisible;
                GameMenuVisible = false;
                if (ConsoleVisible)
                {
                    Cursor.visible = true;
                    Cursor.lockState = CursorLockMode.None;
                    ConsoleWindow.OnOpen();
                }
                else
                {
                    ConsoleWindow.OnClose();
                }
                Log.LogInfo("Console: " + (ConsoleVisible ? "ON" : "OFF"));
            }

            // --- Existing diagnostics ---
            if (Input.GetKeyDown(KeyCode.F9))
            {
                TriggerInput.Dump("F9");
            }

            if (Input.GetKeyDown(KeyCode.F8) && Patches.ThrottleGetAxis != null)
            {
                try
                {
                    object value = Patches.ThrottleGetAxis.Invoke(null, new object[] { "Vertical" });
                    Log.LogInfo("VPStandardInput.GetAxis(\"Vertical\") => " + value);
                }
                catch (Exception exception)
                {
                    Log.LogError("GetAxis check failed: " + exception);
                }
            }

            // --- D-pad Up: reset car to nearest road ---
            if (EnableDpadReset.Value && Time.unscaledTime >= _dpadResetCooldown &&
                !PauseMenu.IsOpen && !DebugMenu.IsOpen &&
                !GameMenuVisible && !ConsoleVisible)
            {
                bool dpadUp = ReadDpadUp();
                bool boundReset = ControlBindings.WasPressed("ResetToRoad");
                if ((dpadUp && !_dpadUpWasPressed) || boundReset)
                {
                    _dpadUpWasPressed = dpadUp;
                    _dpadResetCooldown = Time.unscaledTime + 1.5f;
                    CarReset.TryResetToNearestRoad();
                }
                else if (!dpadUp)
                {
                    _dpadUpWasPressed = false;
                }
            }

            // --- Unstuck: keyboard key or D-pad Down ---
            if (EnableUnstuck.Value && Time.unscaledTime >= _unstuckCooldown &&
                !PauseMenu.IsOpen && !DebugMenu.IsOpen &&
                !GameMenuVisible && !ConsoleVisible)
            {
                bool keyboardUnstuck = Input.GetKeyDown(ParseKey(KeyUnstuck.Value, KeyCode.G));
                bool dpadDown = ReadDpadDown();
                bool boundUnstuck = ControlBindings.WasPressed("Unstuck");
                bool triggerUnstuck = keyboardUnstuck || boundUnstuck || (dpadDown && !_dpadDownWasPressed);

                if (triggerUnstuck)
                {
                    _dpadDownWasPressed = dpadDown;
                    _unstuckCooldown = Time.unscaledTime + 2f;
                    CarReset.TryUnstuck();
                }
                else if (!dpadDown)
                {
                    _dpadDownWasPressed = false;
                }
            }

            // --- Periodic device checks ---
            if (Time.unscaledTime >= _nextDeviceCheck)
            {
                _nextDeviceCheck = Time.unscaledTime + 5f;
                _hasXInput = XInputGamepad.HasAnyDevice();
            }

            if (Time.unscaledTime >= _nextJoystickCheck)
            {
                _nextJoystickCheck = Time.unscaledTime + 2f;
                LogJoysticks(force: false);
            }

            if (Time.unscaledTime >= _nextPadLog)
            {
                _nextPadLog = Time.unscaledTime + 10f;
                XInputGamepad.LogStatus();
            }

            // Keep cursor visible when any window is open
            if (GameMenuVisible || ConsoleVisible || PauseMenu.IsOpen || DebugMenu.IsOpen)
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        private void OnGUI()
        {
            // Rebinding listening overlay takes top priority
            if (ControlBindings.IsListening)
            {
                DrawListeningOverlay();
                return;
            }

            // Calibration overlays take priority
            if (Calibration.Active)
            {
                DrawOverlay(Calibration.Message);
                return;
            }

            if (DpadCalibration.Active)
            {
                DrawOverlay(DpadCalibration.Message);
                return;
            }

            // Pause menu takes top priority (game is frozen)
            if (PauseMenu.IsOpen)
            {
                PauseMenu.Draw();
                return;
            }

            // Debug menu next
            if (DebugMenu.IsOpen)
            {
                DebugMenu.Draw();
                return;
            }

            // Start menu hotkey hints
            if (ShowStartMenuHints.Value && IsStartMenuScene())
            {
                DrawStartMenuHints();
            }

            // Start menu controller navigation highlight
            StartMenuNavigator.Draw();

            // Free camera HUD
            FreeCamera.DrawHud();

            // Debug overlay
            if (DebugOverlayVisible)
            {
                DebugOverlay.Draw();
            }

            // Game menu
            if (GameMenuVisible)
            {
                GameMenu.Draw();
            }

            // Console
            if (ConsoleVisible)
            {
                ConsoleWindow.Draw();
            }

            // Trigger calibration hint (first 60 seconds, only if needed)
            if (!_hasXInput && !TriggerInput.IsCalibrated && UseTriggerThrottle.Value && Time.unscaledTime < 60f)
            {
                DrawOverlay("Controller triggers not mapped. Press F10, then follow the prompts.");
            }
            else if (!DpadInput.IsCalibrated && EnableDpadReset.Value && Time.unscaledTime < 60f && Time.unscaledTime >= 5f)
            {
                // Show D-pad hint after trigger hint expires or if triggers are fine
                if (_hasXInput || TriggerInput.IsCalibrated || !UseTriggerThrottle.Value)
                {
                    DrawOverlay("D-pad not calibrated. Press F11 to map D-pad directions for car reset.");
                }
            }
        }

        // --- Helpers ---

        internal bool IsStartMenuScene()
        {
            string scene = _currentScene.ToLowerInvariant();
            return scene.Contains("start") || scene.Contains("menu") || scene.Contains("level0") ||
                   scene == "loader" || scene == "init" || scene == "bootstrap";
        }

        internal static KeyCode ParseKey(string name, KeyCode fallback)
        {
            if (string.IsNullOrEmpty(name)) return fallback;
            try
            {
                return (KeyCode)Enum.Parse(typeof(KeyCode), name, true);
            }
            catch
            {
                return fallback;
            }
        }

        private bool ReadDpadUp()
        {
            // When XInput is active, use direct XInput reads only.
            // Skip calibrated DirectInput mappings (may be stale).
            if (XInputGamepad.HasAnyDevice())
            {
                return XInputGamepad.TryReadButton(0x0001, out bool xiUp) && xiUp;
            }

            // Priority 1: calibrated D-pad mapping (from F11 wizard, DirectInput only)
            if (DpadInput.IsCalibrated && DpadInput.ReadUp())
            {
                return true;
            }

            // Priority 2: fallback — common DirectInput D-pad button mappings.
            try
            {
                for (int j = 1; j <= 4; j++)
                {
                    if (Input.GetKey((KeyCode)((int)KeyCode.JoystickButton0 + (j - 1) * 20 + 11)))
                    {
                        return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private bool ReadDpadDown()
        {
            if (XInputGamepad.HasAnyDevice())
            {
                return XInputGamepad.TryReadButton(0x0002, out bool xiDown) && xiDown;
            }

            if (DpadInput.IsCalibrated && DpadInput.ReadDown())
            {
                return true;
            }

            try
            {
                for (int j = 1; j <= 4; j++)
                {
                    if (Input.GetKey((KeyCode)((int)KeyCode.JoystickButton0 + (j - 1) * 20 + 13)))
                    {
                        return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private void DrawListeningOverlay()
        {
            var binding = ControlBindings.Get(ControlBindings.ListeningAction);
            string actionLabel = binding != null ? binding.Label : ControlBindings.ListeningAction;

            // Dim background
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            // Center box
            float w = 480f;
            float h = 140f;
            Rect box = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            RetroFilter.DrawPanel(box, new Color(1f, 0.65f, 0.1f, 0.9f), 2f);

            // Pulsing border to indicate listening
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8f);
            DrawBorder(box, new Color(1f, 0.8f, 0.3f, pulse), 3);

            if (_overlayStyle == null)
            {
                _overlayStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 16,
                    wordWrap = true,
                    alignment = TextAnchor.MiddleCenter
                };
                _overlayStyle.normal.textColor = Color.white;
            }

            GUI.Label(new Rect(box.x + 20f, box.y + 20f, box.width - 40f, 30f),
                "REBIND: " + actionLabel.ToUpper(), _overlayStyle);

            var listenStyle = new GUIStyle(_overlayStyle);
            listenStyle.fontSize = 14;
            listenStyle.normal.textColor = new Color(1f, 0.85f, 0.4f);
            GUI.Label(new Rect(box.x + 20f, box.y + 55f, box.width - 40f, 30f),
                "Press a " + ControlBindings.MenuSessionDeviceDisplay + " input...", listenStyle);

            var hintStyle = new GUIStyle(_overlayStyle);
            hintStyle.fontSize = 12;
            hintStyle.normal.textColor = new Color(0.7f, 0.65f, 0.55f);
            GUI.Label(new Rect(box.x + 20f, box.y + 95f, box.width - 40f, 25f),
                "Esc to cancel", hintStyle);

            RetroFilter.End(box);
        }

        private void DrawOverlay(string text)
        {
            if (_overlayStyle == null)
            {
                _overlayStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 16,
                    wordWrap = true,
                    alignment = TextAnchor.MiddleLeft
                };
                _overlayStyle.normal.textColor = Color.white;
            }

            Rect box = new Rect(24f, 24f, Math.Min(760f, Screen.width - 48f), 86f);
            GUI.Box(box, GUIContent.none);
            GUI.Label(new Rect(box.x + 12f, box.y + 10f, box.width - 24f, box.height - 20f), text, _overlayStyle);
        }

        private void DrawStartMenuHints()
        {
            bool hasXInput = XInputGamepad.HasAnyDevice();
            RetroFilter.Begin();

            float boxWidth = 380f;
            float rowHeight = 30f;
            float padding = 12f;
            float iconSize = 22f;
            float iconTextGap = 8f;

            // Build rows: each row has an icon type, icon label, and description
            var rows = new System.Collections.Generic.List<HintRow>();

            if (hasXInput)
            {
                rows.Add(HintRow.Dpad("Navigate menus"));
                rows.Add(HintRow.Face("A", "Select / Confirm"));
                rows.Add(HintRow.Pill("START", "Pause menu"));
                rows.Add(HintRow.Pill("BACK", "Debug menu"));
                rows.Add(HintRow.DpadUp("Reset car to road"));
                rows.Add(HintRow.DpadDown("Unstuck"));
                rows.Add(HintRow.Key("F1", "Debug overlay"));
                rows.Add(HintRow.Key("F2", "Game menu"));
                rows.Add(HintRow.Key("F3", "Console"));
            }
            else
            {
                rows.Add(HintRow.Key("Arrows", "Navigate menus"));
                rows.Add(HintRow.Key("Enter", "Select"));
                rows.Add(HintRow.Key("P", "Pause menu"));
                rows.Add(HintRow.Key("F1", "Debug overlay"));
                rows.Add(HintRow.Key("F2", "Game menu"));
                rows.Add(HintRow.Key("F3", "Console"));
                rows.Add(HintRow.Key("F10", "Calibrate controller"));
                rows.Add(HintRow.Key("F11", "Calibrate D-pad"));
                rows.Add(HintRow.Key("G", "Unstuck"));
            }

            float boxHeight = padding * 2f + 24f + rows.Count * rowHeight + 8f;
            Rect box = new Rect(Screen.width - boxWidth - 20f, 20f, boxWidth, boxHeight);

            // Panel background with retro styling
            RetroFilter.DrawPanel(box, new Color(1f, 0.65f, 0.1f, 0.9f), 2f);

            // Title bar
            Rect titleRect = new Rect(box.x + padding, box.y + 6f, box.width - padding * 2f, 20f);
            if (_hintStyle == null)
            {
                _hintStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft
                };
                _hintStyle.normal.textColor = new Color(1f, 0.8f, 0.4f);
            }
            RetroFilter.DrawTitleBar(titleRect, "BEWARE QoL Suite v" + Version, _hintStyle);

            // Draw rows
            float y = box.y + padding + 24f;
            foreach (var row in rows)
            {
                DrawHintRow(new Rect(box.x + padding, y, box.width - padding * 2f, rowHeight), row, iconSize, iconTextGap);
                y += rowHeight;
            }

            // Apply retro filter effects over the box
            RetroFilter.End(box);
        }

        // --- Hint row helper types ---

        private enum HintIconType { Dpad, DpadUp, DpadDown, Face, Bumper, Pill, Key, Trigger, Stick }

        private class HintRow
        {
            public HintIconType IconType;
            public string IconLabel;
            public string Description;

            public static HintRow Dpad(string desc) => new HintRow { IconType = HintIconType.Dpad, Description = desc };
            public static HintRow DpadUp(string desc) => new HintRow { IconType = HintIconType.DpadUp, Description = desc };
            public static HintRow DpadDown(string desc) => new HintRow { IconType = HintIconType.DpadDown, Description = desc };
            public static HintRow Face(string label, string desc) => new HintRow { IconType = HintIconType.Face, IconLabel = label, Description = desc };
            public static HintRow Bumper(string label, string desc) => new HintRow { IconType = HintIconType.Bumper, IconLabel = label, Description = desc };
            public static HintRow Pill(string label, string desc) => new HintRow { IconType = HintIconType.Pill, IconLabel = label, Description = desc };
            public static HintRow Key(string label, string desc) => new HintRow { IconType = HintIconType.Key, IconLabel = label, Description = desc };
            public static HintRow Trigger(string label, string desc) => new HintRow { IconType = HintIconType.Trigger, IconLabel = label, Description = desc };
            public static HintRow Stick(string label, string desc) => new HintRow { IconType = HintIconType.Stick, IconLabel = label, Description = desc };
        }

        private void DrawHintRow(Rect rowRect, HintRow row, float iconSize, float gap)
        {
            float iconX = rowRect.x;
            float iconY = rowRect.y + (rowRect.height - iconSize) / 2f;
            Rect iconRect = new Rect(iconX, iconY, iconSize, iconSize);
            float actualIconWidth = iconSize;

            // Draw the icon and track its actual rendered width
            switch (row.IconType)
            {
                case HintIconType.Dpad:
                    ButtonIcons.DrawDpad(iconRect);
                    break;
                case HintIconType.DpadUp:
                    ButtonIcons.DrawDpad(iconRect);
                    GUI.color = new Color(1f, 0.9f, 0.4f, 0.9f);
                    GUI.DrawTexture(new Rect(iconRect.x + iconRect.width * 0.35f, iconRect.y - 2f, iconRect.width * 0.3f, 4f), Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    break;
                case HintIconType.DpadDown:
                    ButtonIcons.DrawDpad(iconRect);
                    GUI.color = new Color(1f, 0.9f, 0.4f, 0.9f);
                    GUI.DrawTexture(new Rect(iconRect.x + iconRect.width * 0.35f, iconRect.y + iconRect.height - 2f, iconRect.width * 0.3f, 4f), Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    break;
                case HintIconType.Face:
                    ButtonIcons.DrawFaceButton(iconRect, row.IconLabel, ButtonIcons.GetFaceColor(row.IconLabel));
                    break;
                case HintIconType.Bumper:
                    Rect bumperRect = new Rect(iconRect.x - 4f, iconRect.y + 4f, iconRect.width + 8f, iconRect.height - 8f);
                    ButtonIcons.DrawBumper(bumperRect, row.IconLabel);
                    actualIconWidth = iconSize + 8f;
                    break;
                case HintIconType.Pill:
                    float pillWidth = Mathf.Max(iconSize + 12f, row.IconLabel.Length * 7f + 16f);
                    Rect pillRect = new Rect(iconRect.x - 6f, iconRect.y + 5f, pillWidth, iconRect.height - 10f);
                    ButtonIcons.DrawPillButton(pillRect, row.IconLabel);
                    actualIconWidth = pillWidth;
                    break;
                case HintIconType.Key:
                    float keyWidth = Mathf.Max(iconSize, row.IconLabel.Length * 8f + 8f);
                    Rect keyRect = new Rect(iconRect.x, iconRect.y + 2f, keyWidth, iconRect.height - 4f);
                    ButtonIcons.DrawKeyCap(keyRect, row.IconLabel);
                    actualIconWidth = keyWidth;
                    break;
                case HintIconType.Trigger:
                    ButtonIcons.DrawTrigger(iconRect, row.IconLabel);
                    break;
                case HintIconType.Stick:
                    ButtonIcons.DrawAnalogStick(iconRect);
                    break;
            }

            // Draw description text — positioned after the ACTUAL icon width
            float textX = rowRect.x + actualIconWidth + gap + 8f;
            Rect textRect = new Rect(textX, rowRect.y, rowRect.width - (textX - rowRect.x), rowRect.height);

            if (_hintRowStyle == null)
            {
                _hintRowStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleLeft
                };
                _hintRowStyle.normal.textColor = new Color(0.9f, 0.85f, 0.7f);
            }
            GUI.Label(textRect, row.Description, _hintRowStyle);
        }

        private GUIStyle _hintRowStyle;

        internal static void DrawBorder(Rect rect, Color color, int thickness)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, thickness), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y + rect.height - thickness, rect.width, thickness), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, thickness, rect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x + rect.width - thickness, rect.y, thickness, rect.height), Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void LogTriggerAxes()
        {
            StringBuilder builder = new StringBuilder();
            for (int index = 0; index < 10; index++)
            {
                if (index > 0) builder.Append(' ');
                builder.Append(index).Append('=')
                    .Append(Input.GetAxisRaw("BEWARE_AXIS" + index).ToString("0.00"));
            }
            Log.LogInfo("Trigger axes: " + builder);
        }

        private void LogJoysticks(bool force)
        {
            string current;
            try
            {
                string[] names = Input.GetJoystickNames();
                current = names == null ? string.Empty : string.Join(" | ", names);
            }
            catch (Exception)
            {
                current = string.Empty;
            }

            if (!force && current == _joysticks) return;

            _joysticks = current;
            Log.LogInfo(current.Length == 0 ? "Unity joysticks: none" : "Unity joysticks: " + current);
        }

        internal static void ThrottleLog(string message)
        {
            Log.LogInfo(message);
        }

        /// <summary>
        /// Detects the connected controller type and logs recommendations.
        /// Helps users understand which input path their controller uses.
        /// </summary>
        private void DetectAndLogController()
        {
            string[] joysticks = null;
            try { joysticks = Input.GetJoystickNames(); } catch { }

            bool hasXInput = XInputGamepad.HasAnyDevice();
            bool hasDirectInput = joysticks != null && joysticks.Length > 0 &&
                !string.IsNullOrEmpty(string.Join("", joysticks).Trim());

            Log.LogInfo("=== Controller Detection ===");
            Log.LogInfo("XInput device: " + (hasXInput ? "YES" : "no"));
            Log.LogInfo("Unity joysticks: " + (joysticks == null ? "none" : string.Join(" | ", joysticks)));

            if (hasXInput)
            {
                Log.LogInfo("Controller type: XInput (Xbox 360/One/Series, 8BitDo X-mode, PS4/PS5 via DS4Windows)");
                Log.LogInfo("  -> Steering, throttle, and buttons work natively. No calibration needed.");
                Log.LogInfo("  -> RB toggles wipers. D-pad Up = reset, D-pad Down = unstuck.");
                Log.LogInfo("  -> L3 (left stick click) = headlights (game default). R3 is unused.");
            }
            else if (hasDirectInput)
            {
                Log.LogInfo("Controller type: DirectInput (8BitDo D-mode, PS4/PS5 native, generic pads)");
                Log.LogInfo("  -> Press F10 to calibrate triggers AND steering.");
                Log.LogInfo("  -> Press F11 to calibrate D-pad.");
                Log.LogInfo("  -> Button indices can be set in BepInEx/config/local.beware.qol.cfg");
                Log.LogInfo("  -> Tip: PS4/PS5 users get the best experience with DS4Windows (XInput emulation).");
            }
            else
            {
                Log.LogInfo("Controller type: none detected (keyboard/mouse only)");
            }
            Log.LogInfo("=== End Controller Detection ===");
        }
    }
}
