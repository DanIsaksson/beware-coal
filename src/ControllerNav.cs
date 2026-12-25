using System;
using BepInEx.Configuration;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Controller navigation input helper. Reads D-pad (calibrated), left
    /// analog stick, and face buttons for menu navigation. Supports edge
    /// detection (press vs hold) with key-repeat for directional input.
    ///
    /// When an XInput controller is detected, ALL buttons are read directly
    /// via XInput (bypassing Unity's joystick button mapping entirely). This
    /// prevents conflicts where Unity maps XInput L3/R3 to joystick buttons
    /// 8/9, which collided with DirectInput Select/Start defaults.
    ///
    /// When only DirectInput is available, configurable button indices are
    /// used (defaults target the 8BitDo Pro 3 in D-Input mode).
    /// </summary>
    internal static class ControllerNav
    {
        // Configurable button indices (DirectInput button numbers — only used
        // when no XInput controller is present)
        internal static ConfigEntry<int> ButtonConfirm;   // A
        internal static ConfigEntry<int> ButtonCancel;    // B
        internal static ConfigEntry<int> ButtonStart;     // Start/Plus
        internal static ConfigEntry<int> ButtonSelect;    // Select/Minus
        internal static ConfigEntry<int> ButtonL1;        // Left bumper
        internal static ConfigEntry<int> ButtonR1;        // Right bumper
        internal static ConfigEntry<int> ButtonY;         // Y / Triangle

        // Stick navigation threshold
        internal static ConfigEntry<float> StickThreshold;

        // XInput button masks (used when XInput controller is detected)
        private const ushort XI_DPAD_UP     = 0x0001;
        private const ushort XI_DPAD_DOWN   = 0x0002;
        private const ushort XI_DPAD_LEFT   = 0x0004;
        private const ushort XI_DPAD_RIGHT  = 0x0008;
        private const ushort XI_START       = 0x0010;
        private const ushort XI_BACK        = 0x0020;
        private const ushort XI_L3          = 0x0040;
        private const ushort XI_R3          = 0x0080;
        private const ushort XI_LB          = 0x0100;
        private const ushort XI_RB          = 0x0200;
        private const ushort XI_A           = 0x1000;
        private const ushort XI_B           = 0x2000;
        private const ushort XI_X           = 0x4000;
        private const ushort XI_Y           = 0x8000;

        // Whether to use direct XInput reads (set once at startup and periodically)
        private static bool _useXInput;
        private static float _nextXInputCheck;

        // Edge detection state
        private static bool _prevConfirm, _prevCancel, _prevStart, _prevSelect, _prevY;
        private static bool _prevUp, _prevDown, _prevLeft, _prevRight;
        private static float _nextRepeatTime;
        private static int _lastDirection = -1; // 0=up 1=down 2=left 3=right

        // Button press diagnostic — disabled by default for release.
        // Enable via SetDiagnosticLogging(true) or config for troubleshooting.
        private static readonly bool[] _prevButtonState = new bool[20];
        private static bool _diagnosticEnabled = false;

        private const float InitialRepeatDelay = 0.4f;
        private const float RepeatRate = 0.12f;

        public static void Bind(ConfigFile config)
        {
            ButtonConfirm = config.Bind("Controller", "ButtonConfirm", 0,
                "DirectInput button index for Confirm/A. Default 0. Only used when no XInput controller is detected.");
            ButtonCancel = config.Bind("Controller", "ButtonCancel", 1,
                "DirectInput button index for Cancel/B. Default 1. Only used when no XInput controller is detected.");
            ButtonStart = config.Bind("Controller", "ButtonStart", 9,
                "DirectInput button index for Start/Plus. Default 9. Only used when no XInput controller is detected.");
            ButtonSelect = config.Bind("Controller", "ButtonSelect", 8,
                "DirectInput button index for Select/Minus. Default 8. Only used when no XInput controller is detected.");
            ButtonL1 = config.Bind("Controller", "ButtonL1", 4,
                "DirectInput button index for L1/LB (left bumper). Default 4. Only used when no XInput controller is detected.");
            ButtonR1 = config.Bind("Controller", "ButtonR1", 5,
                "DirectInput button index for R1/RB (right bumper). Default 5. Only used when no XInput controller is detected.");
            ButtonY = config.Bind("Controller", "ButtonY", 3,
                "DirectInput button index for Y/Triangle. Default 3. Only used when no XInput controller is detected.");
            StickThreshold = config.Bind("Controller", "StickThreshold", 0.5f,
                "Analog stick deflection (0-1) to register as a direction press.");
        }

        /// <summary>
        /// Called periodically to refresh the XInput detection state.
        /// </summary>
        public static void Tick()
        {
            if (Time.unscaledTime >= _nextXInputCheck)
            {
                _nextXInputCheck = Time.unscaledTime + 3f;
                bool hasXInput = XInputGamepad.HasAnyDevice();
                if (hasXInput != _useXInput)
                {
                    _useXInput = hasXInput;
                    Plugin.Log.LogInfo("ControllerNav: XInput mode = " + (_useXInput ? "ON (direct XInput reads)" : "OFF (Unity joystick buttons)"));
                }
            }
        }

        // --- Raw button reading ---

        /// <summary>
        /// Reads a logical button. When XInput is active, uses direct XInput
        /// masks. Otherwise falls back to Unity joystick button indices.
        /// </summary>
        private static bool ReadLogicalButton(ushort xiMask, int diIndex)
        {
            if (_useXInput)
            {
                return XInputGamepad.TryReadButton(xiMask, out bool pressed) && pressed;
            }
            return ReadDirectInputButton(diIndex);
        }

        private static bool ReadDirectInputButton(int index)
        {
            if (index < 0) return false;
            try
            {
                for (int joy = 1; joy <= 4; joy++)
                {
                    KeyCode key = (KeyCode)((int)KeyCode.JoystickButton0 + (joy - 1) * 20 + index);
                    if (Input.GetKey(key))
                        return true;
                }
            }
            catch { }
            return false;
        }

        // --- Edge-detected buttons (true only on the frame pressed) ---

        public static bool ConfirmPressed()
        {
            bool current = ReadLogicalButton(XI_A, ButtonConfirm.Value);
            bool pressed = current && !_prevConfirm;
            _prevConfirm = current;
            return pressed;
        }

        public static bool CancelPressed()
        {
            bool current = ReadLogicalButton(XI_B, ButtonCancel.Value);
            bool pressed = current && !_prevCancel;
            _prevCancel = current;
            return pressed;
        }

        public static bool StartPressed()
        {
            bool current = ReadLogicalButton(XI_START, ButtonStart.Value);
            bool pressed = current && !_prevStart;
            _prevStart = current;
            return pressed;
        }

        public static bool SelectPressed()
        {
            bool current = ReadLogicalButton(XI_BACK, ButtonSelect.Value);
            bool pressed = current && !_prevSelect;
            _prevSelect = current;
            return pressed;
        }

        public static bool YPressed()
        {
            bool current = ReadLogicalButton(XI_Y, ButtonY.Value);
            bool pressed = current && !_prevY;
            _prevY = current;
            return pressed;
        }

        // --- Held button state (for hold-to-confirm etc.) ---

        public static bool ConfirmHeld => ReadLogicalButton(XI_A, ButtonConfirm.Value);
        public static bool CancelHeld => ReadLogicalButton(XI_B, ButtonCancel.Value);
        public static bool L1Held => ReadLogicalButton(XI_LB, ButtonL1.Value);
        public static bool R1Held => ReadLogicalButton(XI_RB, ButtonR1.Value);

        // --- Directional navigation with key-repeat ---

        /// <summary>
        /// Returns -1 if no direction, 0=Up, 1=Down, 2=Left, 3=Right.
        /// Supports D-pad (calibrated), left analog stick, and keyboard arrows.
        /// Includes key-repeat: initial delay then rapid repeat while held.
        /// </summary>
        public static int GetDirection()
        {
            bool up = ReadUp();
            bool down = ReadDown();
            bool left = ReadLeft();
            bool right = ReadRight();

            int dir = -1;
            if (up) dir = 0;
            else if (down) dir = 1;
            else if (left) dir = 2;
            else if (right) dir = 3;

            if (dir == -1)
            {
                _lastDirection = -1;
                _prevUp = _prevDown = _prevLeft = _prevRight = false;
                return -1;
            }

            // Edge detection with repeat
            bool isNewPress = false;
            switch (dir)
            {
                case 0: isNewPress = !_prevUp; _prevUp = true; _prevDown = _prevLeft = _prevRight = false; break;
                case 1: isNewPress = !_prevDown; _prevDown = true; _prevUp = _prevLeft = _prevRight = false; break;
                case 2: isNewPress = !_prevLeft; _prevLeft = true; _prevUp = _prevDown = _prevRight = false; break;
                case 3: isNewPress = !_prevRight; _prevRight = true; _prevUp = _prevDown = _prevLeft = false; break;
            }

            if (isNewPress || dir != _lastDirection)
            {
                _lastDirection = dir;
                _nextRepeatTime = Time.unscaledTime + InitialRepeatDelay;
                return dir;
            }

            if (Time.unscaledTime >= _nextRepeatTime)
            {
                _nextRepeatTime = Time.unscaledTime + RepeatRate;
                return dir;
            }

            return -1;
        }

        private static bool ReadUp()
        {
            // When XInput is active, use direct XInput D-pad reads only.
            // Skip calibrated DirectInput mappings — they may be stale from
            // a previous DirectInput session and would take wrong priority.
            if (_useXInput)
            {
                if (XInputGamepad.TryReadButton(XI_DPAD_UP, out bool xiUp) && xiUp) return true;
            }
            else if (DpadInput.IsCalibrated && DpadInput.ReadUp()) return true;
            // Left stick via Unity axis (works for both XInput and DirectInput)
            try { if (Input.GetAxisRaw("Vertical") > StickThreshold.Value) return true; } catch { }
            // Keyboard
            if (Input.GetKey(KeyCode.UpArrow)) return true;
            return false;
        }

        private static bool ReadDown()
        {
            if (_useXInput)
            {
                if (XInputGamepad.TryReadButton(XI_DPAD_DOWN, out bool xiDown) && xiDown) return true;
            }
            else if (DpadInput.IsCalibrated && DpadInput.ReadDown()) return true;
            try { if (Input.GetAxisRaw("Vertical") < -StickThreshold.Value) return true; } catch { }
            if (Input.GetKey(KeyCode.DownArrow)) return true;
            return false;
        }

        private static bool ReadLeft()
        {
            if (_useXInput)
            {
                if (XInputGamepad.TryReadButton(XI_DPAD_LEFT, out bool xiLeft) && xiLeft) return true;
            }
            else if (DpadInput.IsCalibrated && DpadInput.ReadLeft()) return true;
            try { if (Input.GetAxisRaw("Horizontal") < -StickThreshold.Value) return true; } catch { }
            if (Input.GetKey(KeyCode.LeftArrow)) return true;
            return false;
        }

        private static bool ReadRight()
        {
            if (_useXInput)
            {
                if (XInputGamepad.TryReadButton(XI_DPAD_RIGHT, out bool xiRight) && xiRight) return true;
            }
            else if (DpadInput.IsCalibrated && DpadInput.ReadRight()) return true;
            try { if (Input.GetAxisRaw("Horizontal") > StickThreshold.Value) return true; } catch { }
            if (Input.GetKey(KeyCode.RightArrow)) return true;
            return false;
        }

        /// <summary>
        /// Diagnostic: logs any joystick button press with its index.
        /// Call once per frame to identify controller button mapping.
        /// </summary>
        public static void LogButtonPresses()
        {
            if (!_diagnosticEnabled) return;

            // When XInput is active, log XInput button presses instead
            if (_useXInput)
            {
                LogXInputButtonPresses();
                return;
            }

            for (int i = 0; i < 20; i++)
            {
                bool current = ReadDirectInputButton(i);
                if (current && !_prevButtonState[i])
                {
                    Plugin.Log.LogInfo("ControllerNav: Joystick button " + i + " PRESSED");
                }
                _prevButtonState[i] = current;
            }
        }

        private static readonly ushort[] _xiMasks = {
            XI_DPAD_UP, XI_DPAD_DOWN, XI_DPAD_LEFT, XI_DPAD_RIGHT,
            XI_START, XI_BACK, XI_L3, XI_R3, XI_LB, XI_RB,
            XI_A, XI_B, XI_X, XI_Y
        };
        private static readonly string[] _xiNames = {
            "DpadUp", "DpadDown", "DpadLeft", "DpadRight",
            "Start", "Back", "L3", "R3", "LB", "RB",
            "A", "B", "X", "Y"
        };
        private static readonly bool[] _prevXiState = new bool[14];

        private static void LogXInputButtonPresses()
        {
            for (int i = 0; i < _xiMasks.Length; i++)
            {
                bool current = XInputGamepad.TryReadButton(_xiMasks[i], out bool pressed) && pressed;
                if (current && !_prevXiState[i])
                {
                    Plugin.Log.LogInfo("ControllerNav: XInput " + _xiNames[i] + " PRESSED");
                }
                _prevXiState[i] = current;
            }
        }

        public static void SetDiagnostic(bool enabled)
        {
            _diagnosticEnabled = enabled;
        }

        /// <summary>
        /// Reset all edge-detection state. Call when opening a menu so the
        /// button that opened it doesn't also trigger an action.
        /// </summary>
        public static void ResetState()
        {
            _prevConfirm = ReadLogicalButton(XI_A, ButtonConfirm.Value);
            _prevCancel = ReadLogicalButton(XI_B, ButtonCancel.Value);
            _prevStart = ReadLogicalButton(XI_START, ButtonStart.Value);
            _prevSelect = ReadLogicalButton(XI_BACK, ButtonSelect.Value);
            _prevY = ReadLogicalButton(XI_Y, ButtonY.Value);
            _prevUp = _prevDown = _prevLeft = _prevRight = false;
            _lastDirection = -1;
        }
    }
}
