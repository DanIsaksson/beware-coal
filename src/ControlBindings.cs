using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Configurable input binding system for all QoL actions.
    ///
    /// Each action can be bound to:
    ///   - A keyboard key (KeyCode)
    ///   - An XInput controller button (bitmask)
    ///   - A DirectInput joystick button (index) or axis (index + direction)
    ///
    /// Bindings are stored in the BepInEx config and persist across sessions.
    /// The Pause Menu > CONTROLS section allows rebinding via a listening mode:
    /// select an action, then press the desired key/button.
    ///
    /// Device detection: KEYBOARD (no controller), CONTROLLER (XInput pad),
    /// WHEEL (DirectInput device with "wheel"/"racing"/"g29"/"g920" etc. in name).
    /// </summary>
    internal static class ControlBindings
    {
        // --- Binding data ---

        public class Binding
        {
            public string ActionId;       // e.g. "Wipers", "PauseMenu"
            public string Label;          // Display name
            public KeyCode KeyboardKey;   // Keyboard binding
            public ushort XInputMask;     // XInput button mask (0 = none)
            public int DirectInputButton; // DirectInput button index (-1 = none)
            public int DirectInputAxis;   // DirectInput axis index (-1 = none)
            public bool AxisPositive = true; // For axis bindings: which direction

            public string DisplayString
            {
                get
                {
                    var parts = new List<string>();
                    if (KeyboardKey != KeyCode.None)
                        parts.Add(KeyboardKey.ToString());
                    if (XInputMask != 0)
                        parts.Add(XInputMaskToString(XInputMask));
                    if (DirectInputButton >= 0)
                        parts.Add("JoyBtn" + DirectInputButton);
                    if (DirectInputAxis >= 0)
                        parts.Add("Axis" + DirectInputAxis + (AxisPositive ? "+" : "-"));
                    return parts.Count > 0 ? string.Join(" / ", parts.ToArray()) : "Unbound";
                }
            }

            /// <summary>
            /// Gets the display string for a specific device type only.
            /// </summary>
            public string GetDisplayForDevice(DeviceType device)
            {
                switch (device)
                {
                    case DeviceType.Keyboard:
                        return KeyboardKey != KeyCode.None ? KeyboardKey.ToString() : "—";
                    case DeviceType.Controller:
                        if (XInputMask != 0)
                            return XInputMaskToString(XInputMask);
                        if (DirectInputButton >= 0)
                            return "Btn" + DirectInputButton;
                        return "—";
                    case DeviceType.Wheel:
                        if (DirectInputAxis >= 0)
                            return "Axis" + DirectInputAxis + (AxisPositive ? "+" : "-");
                        if (DirectInputButton >= 0)
                            return "Btn" + DirectInputButton;
                        return "—";
                    default:
                        return "—";
                }
            }

            public static string XInputMaskToString(ushort mask)
            {
                switch (mask)
                {
                    case 0x0001: return "D-Up";
                    case 0x0002: return "D-Down";
                    case 0x0004: return "D-Left";
                    case 0x0008: return "D-Right";
                    case 0x0010: return "Start";
                    case 0x0020: return "Back";
                    case 0x0040: return "L3";
                    case 0x0080: return "R3";
                    case 0x0100: return "LB";
                    case 0x0200: return "RB";
                    case 0x1000: return "A";
                    case 0x2000: return "B";
                    case 0x4000: return "X";
                    case 0x8000: return "Y";
                    default: return "0x" + mask.ToString("X4");
                }
            }
        }

        // --- All bindable actions ---

        private static readonly Dictionary<string, Binding> _bindings = new Dictionary<string, Binding>();
        private static readonly List<string> _actionOrder = new List<string>();

        // --- Listening mode ---
        private static bool _listening;
        private static string _listeningActionId;
        private static float _listenStartTime;
        private static float _listenSettleUntil;  // Ignore inputs until this time
        private static float _lastCaptureTime = -10f;  // When a binding was last captured
        private static float _lastCancelTime = -10f;   // When listening was last canceled
        private const float ListenTimeout = 5f;
        private const float SettleDelay = 0.4f;   // Let the activating press release
        private const float PostCaptureCooldown = 0.5f; // Suppress menu input after capture
        private const float PostCancelCooldown = 0.3f;  // Suppress menu input after cancel

        /// <summary>
        /// Returns true if a binding was captured recently and menu input
        /// should be suppressed to prevent the captured button from also
        /// triggering menu actions (like closing the pause menu).
        /// </summary>
        public static bool IsPostCaptureCooldown
        {
            get { return Time.unscaledTime - _lastCaptureTime < PostCaptureCooldown; }
        }

        /// <summary>
        /// Returns true if listening was canceled recently (e.g., via Escape).
        /// Prevents the same key press from also closing the pause menu.
        /// </summary>
        public static bool IsPostCancelCooldown
        {
            get { return Time.unscaledTime - _lastCancelTime < PostCancelCooldown; }
        }

        // Edge detection state for listening
        private static readonly Dictionary<ushort, bool> _prevXInputState = new Dictionary<ushort, bool>();
        private static readonly Dictionary<int, bool> _prevDirectInputState = new Dictionary<int, bool>();

        // --- Device detection ---
        public enum DeviceType { Keyboard, Controller, Wheel }
        private static DeviceType _detectedDevice = DeviceType.Keyboard;
        private static DeviceType? _manualOverride = null;  // null = auto-detect
        private static float _nextDeviceCheck;
        private static string _wheelName = "";

        // --- Menu session device (snapshot at menu open) ---
        /// <summary>
        /// The device type locked when the pause menu was opened.
        /// Bindings are displayed and edited for this device only.
        /// </summary>
        private static DeviceType _menuSessionDevice = DeviceType.Keyboard;

        /// <summary>
        /// Called when the pause menu opens. Snapshots the current device
        /// so the CONTROLS section shows consistent bindings for the session.
        /// </summary>
        public static void SnapshotDeviceForMenu()
        {
            // Use manual override if set, otherwise auto-detect
            _menuSessionDevice = _manualOverride ?? _detectedDevice;
            Plugin.Log.LogInfo("ControlBindings: menu session device = " + _menuSessionDevice);
        }

        /// <summary>
        /// The device whose bindings are currently shown/edited in the menu.
        /// </summary>
        public static DeviceType MenuSessionDevice => _menuSessionDevice;

        /// <summary>
        /// Cycles the menu session device: Keyboard → Controller → Wheel → Keyboard.
        /// This changes which device's bindings are displayed and edited.
        /// </summary>
        public static void CycleMenuSessionDevice()
        {
            switch (_menuSessionDevice)
            {
                case DeviceType.Keyboard:
                    _menuSessionDevice = DeviceType.Controller;
                    break;
                case DeviceType.Controller:
                    _menuSessionDevice = DeviceType.Wheel;
                    break;
                case DeviceType.Wheel:
                    _menuSessionDevice = DeviceType.Keyboard;
                    break;
            }
            Plugin.Log.LogInfo("ControlBindings: menu session device -> " + _menuSessionDevice);
        }

        /// <summary>
        /// Gets the display name for the menu session device.
        /// </summary>
        public static string MenuSessionDeviceDisplay
        {
            get
            {
                switch (_menuSessionDevice)
                {
                    case DeviceType.Keyboard: return "KEYBOARD";
                    case DeviceType.Controller: return "CONTROLLER";
                    case DeviceType.Wheel: return "WHEEL";
                    default: return "?";
                }
            }
        }

        // --- Config ---
        private static ConfigFile _config;

        public static bool IsListening => _listening;
        public static string ListeningAction => _listeningActionId;

        /// <summary>
        /// The effective device type (manual override if set, otherwise auto-detected).
        /// </summary>
        public static DeviceType DetectedDevice => _manualOverride ?? _detectedDevice;

        /// <summary>
        /// Whether the device is manually overridden (not auto-detected).
        /// </summary>
        public static bool HasManualOverride => _manualOverride.HasValue;

        public static string WheelName => _wheelName;

        /// <summary>
        /// Cycles the device override: Auto → Keyboard → Controller → Wheel → Auto.
        /// </summary>
        public static void CycleDeviceOverride()
        {
            if (!_manualOverride.HasValue)
                _manualOverride = DeviceType.Keyboard;
            else if (_manualOverride == DeviceType.Keyboard)
                _manualOverride = DeviceType.Controller;
            else if (_manualOverride == DeviceType.Controller)
                _manualOverride = DeviceType.Wheel;
            else
                _manualOverride = null; // Back to auto

            SaveToConfig();
            Plugin.Log.LogInfo("ControlBindings: device override -> " +
                (_manualOverride.HasValue ? _manualOverride.Value.ToString() : "Auto"));
        }

        /// <summary>
        /// Gets the display string for the device override state.
        /// </summary>
        public static string DeviceOverrideDisplay
        {
            get
            {
                if (!_manualOverride.HasValue)
                    return "AUTO (" + DeviceDisplayString + ")";
                switch (_manualOverride.Value)
                {
                    case DeviceType.Keyboard: return "KEYBOARD (manual)";
                    case DeviceType.Controller: return "CONTROLLER (manual)";
                    case DeviceType.Wheel: return "WHEEL (manual)";
                    default: return "AUTO";
                }
            }
        }

        public static event Action<string> OnBindingChanged;

        // --- Initialization ---

        public static void Bind(ConfigFile config)
        {
            _config = config;
            RegisterDefaults();
            LoadFromConfig();
        }

        private static void RegisterDefaults()
        {
            Register("PauseMenu", "Pause Menu", KeyCode.P, 0x0010, 9);
            Register("DebugMenu", "Debug Menu", KeyCode.F4, 0x0020, 8);
            Register("DebugOverlay", "Debug Overlay", KeyCode.F1, 0, -1);
            Register("GameMenu", "Field Kit", KeyCode.F2, 0, -1);
            Register("Console", "Console", KeyCode.F3, 0, -1);
            Register("Wipers", "Wipers", KeyCode.E, 0x0200, 5);
            Register("Headlights", "Headlights", KeyCode.Q, 0x0040, 8);
            Register("ResetToRoad", "Reset to Road", KeyCode.R, 0x0001, 11);
            Register("Unstuck", "Unstuck", KeyCode.G, 0x0002, 13);
            Register("FreeCamera", "Free Camera", KeyCode.F, 0, -1);
            Register("MenuConfirm", "Menu Confirm", KeyCode.Return, 0x1000, 0);
            Register("MenuCancel", "Menu Cancel", KeyCode.Escape, 0x2000, 1);
            Register("Handbrake", "Handbrake", KeyCode.Space, 0x1000, 0);
        }

        private static void Register(string actionId, string label, KeyCode keyboard, ushort xinput, int directInput)
        {
            _bindings[actionId] = new Binding
            {
                ActionId = actionId,
                Label = label,
                KeyboardKey = keyboard,
                XInputMask = xinput,
                DirectInputButton = directInput,
                DirectInputAxis = -1
            };
            _actionOrder.Add(actionId);
        }

        // --- Config persistence ---

        private static void LoadFromConfig()
        {
            if (_config == null) return;

            // Load device override
            try
            {
                string overrideStr = _config.Bind("Bindings", "DeviceOverride", "Auto",
                    "Manual device override: Auto, Keyboard, Controller, Wheel").Value;
                if (overrideStr == "Keyboard") _manualOverride = DeviceType.Keyboard;
                else if (overrideStr == "Controller") _manualOverride = DeviceType.Controller;
                else if (overrideStr == "Wheel") _manualOverride = DeviceType.Wheel;
                else _manualOverride = null;
            }
            catch { }

            foreach (var actionId in _actionOrder)
            {
                var binding = _bindings[actionId];
                string prefix = "Bindings." + actionId;

                try
                {
                    string keyboardStr = _config.Bind("Bindings", actionId + "_Keyboard",
                        binding.KeyboardKey.ToString(), "Keyboard key for " + binding.Label).Value;
                    if (Enum.TryParse(keyboardStr, out KeyCode key))
                    {
                        // Validate: reject joystick/mouse keycodes that were corrupted
                        // into keyboard bindings (e.g., from the listening mode bug).
                        if (key >= KeyCode.JoystickButton0 && key <= KeyCode.Joystick8Button19)
                        {
                            Plugin.Log.LogWarning("ControlBindings: " + actionId + " had corrupted keyboard binding '" + keyboardStr + "', resetting to default '" + binding.KeyboardKey + "'");
                        }
                        else if (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6)
                        {
                            Plugin.Log.LogWarning("ControlBindings: " + actionId + " had corrupted keyboard binding '" + keyboardStr + "', resetting to default '" + binding.KeyboardKey + "'");
                        }
                        else
                        {
                            binding.KeyboardKey = key;
                        }
                    }

                    binding.XInputMask = _config.Bind("Bindings", actionId + "_XInput",
                        binding.XInputMask, "XInput button mask for " + binding.Label).Value;

                    binding.DirectInputButton = _config.Bind("Bindings", actionId + "_DirectInput",
                        binding.DirectInputButton, "DirectInput button index for " + binding.Label).Value;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("ControlBindings: failed to load " + actionId + ": " + ex.Message);
                }
            }
        }

        public static void SaveToConfig()
        {
            if (_config == null) return;

            // Save device override
            string overrideStr = "Auto";
            if (_manualOverride.HasValue)
                overrideStr = _manualOverride.Value.ToString();
            _config.Bind("Bindings", "DeviceOverride", "Auto").Value = overrideStr;

            foreach (var actionId in _actionOrder)
            {
                var binding = _bindings[actionId];
                _config.Bind("Bindings", actionId + "_Keyboard", binding.KeyboardKey.ToString()).Value = binding.KeyboardKey.ToString();
                _config.Bind("Bindings", actionId + "_XInput", binding.XInputMask).Value = binding.XInputMask;
                _config.Bind("Bindings", actionId + "_DirectInput", binding.DirectInputButton).Value = binding.DirectInputButton;
            }
            _config.Save();
        }

        // --- Public API ---

        public static Binding Get(string actionId)
        {
            return _bindings.TryGetValue(actionId, out Binding b) ? b : null;
        }

        public static List<Binding> GetAll()
        {
            var result = new List<Binding>();
            foreach (var id in _actionOrder)
                result.Add(_bindings[id]);
            return result;
        }

        /// <summary>
        /// Checks if an action's bound input is currently pressed.
        /// </summary>
        public static bool IsPressed(string actionId)
        {
            var binding = Get(actionId);
            if (binding == null) return false;

            // Keyboard
            if (binding.KeyboardKey != KeyCode.None && Input.GetKey(binding.KeyboardKey))
                return true;

            // XInput takes priority. When an XInput device is present, do NOT
            // fall through to DirectInput — Unity maps XInput buttons to
            // JoystickButtonN keycodes (L3→button 8, R3→button 9), which would
            // false-trigger DirectInput bindings 8/9 (DebugMenu/PauseMenu).
            if (XInputGamepad.HasAnyDevice())
            {
                if (binding.XInputMask != 0)
                {
                    if (XInputGamepad.TryReadButton(binding.XInputMask, out bool pressed) && pressed)
                        return true;
                }
                return false;
            }

            // DirectInput button (only when no XInput device is present)
            if (binding.DirectInputButton >= 0)
            {
                try
                {
                    for (int joy = 1; joy <= 4; joy++)
                    {
                        KeyCode key = (KeyCode)((int)KeyCode.JoystickButton0 + (joy - 1) * 20 + binding.DirectInputButton);
                        if (Input.GetKey(key))
                            return true;
                    }
                }
                catch { }
            }

            return false;
        }

        /// <summary>
        /// Edge-detected press (true only on the frame the button goes down).
        /// </summary>
        private static readonly Dictionary<string, bool> _prevState = new Dictionary<string, bool>();

        public static bool WasPressed(string actionId)
        {
            bool current = IsPressed(actionId);
            bool prev = _prevState.TryGetValue(actionId, out bool p) && p;
            _prevState[actionId] = current;
            return current && !prev;
        }

        // --- Listening mode for rebinding ---

        public static void StartListening(string actionId)
        {
            _listening = true;
            _listeningActionId = actionId;
            _listenStartTime = Time.unscaledTime;
            _listenSettleUntil = Time.unscaledTime + SettleDelay;
            _prevXInputState.Clear();
            _prevDirectInputState.Clear();
            Plugin.Log.LogInfo("ControlBindings: listening for " + actionId);
        }

        public static void CancelListening()
        {
            if (_listening)
                _lastCancelTime = Time.unscaledTime;
            _listening = false;
            _listeningActionId = null;
        }

        /// <summary>
        /// Called every frame. When listening, captures the next input.
        /// Returns true if a binding was just captured.
        /// </summary>
        public static bool TickListening()
        {
            if (!_listening) return false;

            // Timeout
            if (Time.unscaledTime - _listenStartTime > ListenTimeout)
            {
                CancelListening();
                return false;
            }

            // Settle delay: ignore all inputs while the activating press releases.
            // This prevents the A button (used to start listening) from being
            // captured as the new binding.
            if (Time.unscaledTime < _listenSettleUntil)
            {
                // Still track state during settle so we detect fresh presses after
                TrackListeningState();
                return false;
            }

            // Escape always cancels (keyboard users)
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CancelListening();
                return false;
            }

            // Controller cancel button during listening.
            // Default: B cancels. But when remapping MenuCancel itself, B must
            // be capturable — so A becomes the cancel button instead.
            // This avoids the chicken-and-egg problem of not being able to
            // rebind the cancel button.
            if (_menuSessionDevice == DeviceType.Controller && XInputGamepad.HasAnyDevice())
            {
                bool remappingCancel = _listeningActionId == "MenuCancel";
                ushort cancelMask = remappingCancel ? (ushort)0x1000 : (ushort)0x2000; // A : B
                bool cancelCurrent = XInputGamepad.TryReadButton(cancelMask, out bool cPressed) && cPressed;
                bool cancelPrev = _prevXInputState.TryGetValue(cancelMask, out bool cp) && cp;
                _prevXInputState[cancelMask] = cancelCurrent;
                if (cancelCurrent && !cancelPrev)
                {
                    CancelListening();
                    return false;
                }
            }

            // Only capture inputs matching the menu session device.
            // This prevents cross-device contamination (e.g., capturing a
            // controller button while configuring keyboard bindings).

            // Keyboard device: only capture keyboard keys
            if (_menuSessionDevice == DeviceType.Keyboard)
            {
                foreach (KeyCode key in Enum.GetValues(typeof(KeyCode)))
                {
                    if (key == KeyCode.None || key == KeyCode.Escape) continue;
                    if (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6) continue;
                    // Skip ALL joystick button ranges: JoystickButton0-19 (330-349),
                    // Joystick1Button0-19 (350-369) through Joystick8Button0-19 (490-509).
                    // The old filter only skipped 330-349, allowing Joystick1ButtonN
                    // etc. to be captured as keyboard bindings.
                    if (key >= KeyCode.JoystickButton0 && key <= KeyCode.Joystick8Button19) continue;

                    if (Input.GetKeyDown(key))
                    {
                        AssignKeyboard(_listeningActionId, key);
                        CancelListening();
                        return true;
                    }
                }
                return false;
            }

            // Controller device: capture XInput buttons and DirectInput buttons
            if (_menuSessionDevice == DeviceType.Controller)
            {
                // XInput buttons (edge-detected)
                // B (0x2000) is excluded from capture normally (it cancels),
                // but included when remapping MenuCancel itself.
                if (XInputGamepad.HasAnyDevice())
                {
                    var maskList = new System.Collections.Generic.List<ushort>
                    {
                        0x0001, 0x0002, 0x0004, 0x0008, 0x0010, 0x0020,
                        0x0040, 0x0080, 0x0100, 0x0200, 0x1000, 0x4000, 0x8000
                    };
                    // When remapping MenuCancel, B is capturable (A cancels instead)
                    if (_listeningActionId == "MenuCancel")
                        maskList.Add(0x2000);
                    // When remapping MenuConfirm, A is capturable (B cancels)
                    // A is already in the list above.
                    ushort[] masks = maskList.ToArray();
                    foreach (ushort mask in masks)
                    {
                        bool current = XInputGamepad.TryReadButton(mask, out bool pressed) && pressed;
                        bool prev = _prevXInputState.TryGetValue(mask, out bool p) && p;
                        _prevXInputState[mask] = current;

                        if (current && !prev)
                        {
                            AssignXInput(_listeningActionId, mask);
                            CancelListening();
                            return true;
                        }
                    }
                }

                // DirectInput buttons (edge-detected) — for non-XInput controllers
                try
                {
                    for (int joy = 1; joy <= 4; joy++)
                    {
                        for (int btn = 0; btn < 20; btn++)
                        {
                            KeyCode key = (KeyCode)((int)KeyCode.JoystickButton0 + (joy - 1) * 20 + btn);
                            bool current = Input.GetKey(key);
                            int stateKey = joy * 100 + btn;
                            bool prev = _prevDirectInputState.TryGetValue(stateKey, out bool p) && p;
                            _prevDirectInputState[stateKey] = current;

                            if (current && !prev)
                            {
                                AssignDirectInput(_listeningActionId, btn);
                                CancelListening();
                                return true;
                            }
                        }
                    }
                }
                catch { }
                return false;
            }

            // Wheel device: capture DirectInput buttons and axes
            if (_menuSessionDevice == DeviceType.Wheel)
            {
                try
                {
                    for (int joy = 1; joy <= 4; joy++)
                    {
                        for (int btn = 0; btn < 20; btn++)
                        {
                            KeyCode key = (KeyCode)((int)KeyCode.JoystickButton0 + (joy - 1) * 20 + btn);
                            bool current = Input.GetKey(key);
                            int stateKey = joy * 100 + btn;
                            bool prev = _prevDirectInputState.TryGetValue(stateKey, out bool p) && p;
                            _prevDirectInputState[stateKey] = current;

                            if (current && !prev)
                            {
                                AssignDirectInput(_listeningActionId, btn);
                                CancelListening();
                                return true;
                            }
                        }
                    }
                }
                catch { }
                return false;
            }

            return false;
        }

        /// <summary>
        /// Tracks button states during the settle delay so that after the delay,
        /// only fresh presses (rising edges) are captured — not held buttons.
        /// </summary>
        private static void TrackListeningState()
        {
            if (XInputGamepad.HasAnyDevice())
            {
                ushort[] masks = { 0x0001, 0x0002, 0x0004, 0x0008, 0x0010, 0x0020,
                    0x0040, 0x0080, 0x0100, 0x0200, 0x1000, 0x2000, 0x4000, 0x8000 };
                foreach (ushort mask in masks)
                {
                    bool current = XInputGamepad.TryReadButton(mask, out bool pressed) && pressed;
                    _prevXInputState[mask] = current;
                }
            }

            try
            {
                for (int joy = 1; joy <= 4; joy++)
                {
                    for (int btn = 0; btn < 20; btn++)
                    {
                        KeyCode key = (KeyCode)((int)KeyCode.JoystickButton0 + (joy - 1) * 20 + btn);
                        _prevDirectInputState[joy * 100 + btn] = Input.GetKey(key);
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Clears the binding for the current menu session device.
        /// MenuConfirm cannot be cleared (prevents locking yourself out).
        /// </summary>
        public static bool ClearBinding(string actionId)
        {
            // Safeguard: never allow clearing MenuConfirm — this would lock
            // the user out of confirming menu selections entirely.
            if (actionId == "MenuConfirm")
            {
                Plugin.Log.LogWarning("ControlBindings: cannot clear MenuConfirm (safeguard)");
                return false;
            }

            var binding = Get(actionId);
            if (binding == null) return false;

            switch (_menuSessionDevice)
            {
                case DeviceType.Keyboard:
                    binding.KeyboardKey = KeyCode.None;
                    break;
                case DeviceType.Controller:
                    binding.XInputMask = 0;
                    binding.DirectInputButton = -1;
                    break;
                case DeviceType.Wheel:
                    binding.DirectInputButton = -1;
                    binding.DirectInputAxis = -1;
                    break;
            }

            _lastCaptureTime = Time.unscaledTime;
            SaveToConfig();
            Plugin.Log.LogInfo("ControlBindings: cleared " + actionId + " for " + _menuSessionDevice);
            OnBindingChanged?.Invoke(actionId);
            return true;
        }

        private static void AssignKeyboard(string actionId, KeyCode key)
        {
            // Guard: never allow joystick/mouse keycodes to be saved as keyboard bindings.
            // This prevents config corruption if the listening filter is ever bypassed.
            if (key >= KeyCode.JoystickButton0 && key <= KeyCode.Joystick8Button19)
            {
                Plugin.Log.LogWarning("ControlBindings: rejected joystick keycode " + key + " as keyboard binding for " + actionId);
                return;
            }
            if (key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6)
            {
                Plugin.Log.LogWarning("ControlBindings: rejected mouse keycode " + key + " as keyboard binding for " + actionId);
                return;
            }

            var binding = Get(actionId);
            if (binding == null) return;
            binding.KeyboardKey = key;
            _lastCaptureTime = Time.unscaledTime;
            SaveToConfig();
            Plugin.Log.LogInfo("ControlBindings: " + actionId + " keyboard -> " + key);
            OnBindingChanged?.Invoke(actionId);
        }

        private static void AssignXInput(string actionId, ushort mask)
        {
            var binding = Get(actionId);
            if (binding == null) return;
            binding.XInputMask = mask;
            _lastCaptureTime = Time.unscaledTime;
            SaveToConfig();
            Plugin.Log.LogInfo("ControlBindings: " + actionId + " XInput -> 0x" + mask.ToString("X4"));
            OnBindingChanged?.Invoke(actionId);
        }

        private static void AssignDirectInput(string actionId, int button)
        {
            var binding = Get(actionId);
            if (binding == null) return;
            binding.DirectInputButton = button;
            _lastCaptureTime = Time.unscaledTime;
            SaveToConfig();
            Plugin.Log.LogInfo("ControlBindings: " + actionId + " DirectInput -> button " + button);
            OnBindingChanged?.Invoke(actionId);
        }

        // --- Device detection ---

        public static void Tick()
        {
            TickListening();

            if (Time.unscaledTime >= _nextDeviceCheck)
            {
                _nextDeviceCheck = Time.unscaledTime + 3f;
                DetectDevice();
            }
        }

        private static void DetectDevice()
        {
            // Check for XInput controller
            if (XInputGamepad.HasAnyDevice())
            {
                _detectedDevice = DeviceType.Controller;
                return;
            }

            // Check for wheel (DirectInput device with wheel-related name)
            try
            {
                string[] joysticks = Input.GetJoystickNames();
                foreach (string name in joysticks)
                {
                    if (string.IsNullOrEmpty(name)) continue;
                    string lower = name.ToLowerInvariant();
                    if (lower.Contains("wheel") || lower.Contains("racing") ||
                        lower.Contains("g29") || lower.Contains("g920") ||
                        lower.Contains("g923") || lower.Contains("t300") ||
                        lower.Contains("t500") || lower.Contains("fanatec") ||
                        lower.Contains("moza") || lower.Contains("simucube") ||
                        lower.Contains("thrustmaster") || lower.Contains("logitech g"))
                    {
                        _detectedDevice = DeviceType.Wheel;
                        _wheelName = name;
                        return;
                    }
                }

                // Any DirectInput device that's not a wheel = generic controller
                foreach (string name in joysticks)
                {
                    if (!string.IsNullOrEmpty(name))
                    {
                        _detectedDevice = DeviceType.Controller;
                        return;
                    }
                }
            }
            catch { }

            _detectedDevice = DeviceType.Keyboard;
        }

        public static string DeviceDisplayString
        {
            get
            {
                switch (_detectedDevice)
                {
                    case DeviceType.Controller: return "CONTROLLER";
                    case DeviceType.Wheel: return "WHEEL: " + _wheelName;
                    default: return "KEYBOARD";
                }
            }
        }
    }
}
