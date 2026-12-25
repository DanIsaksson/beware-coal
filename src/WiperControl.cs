using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Controller button for toggling the player car's windshield wipers.
    ///
    /// APPROACH: Surgically block the game's own wiper input via a Harmony
    /// transpiler on CarLights.Update, then toggle wenabled ourselves.
    ///
    /// The game natively checks: Input.GetButtonDown("Wipers") || Input.GetButtonDown("jWipers")
    /// "jWipers" is mapped to joystick button 3 = Y on XInput (the top face button).
    /// The transpiler replaces both GetButtonDown calls with "false", so the game
    /// never toggles wenabled itself. We become the sole controller.
    ///
    /// We ONLY toggle the wenabled field — we do NOT touch animations or audio.
    /// The game's own Update loop handles animation play/stop based on wenabled:
    ///   wenabled=true  → game calls Play() each time the clip finishes (continuous)
    ///   wenabled=false → game lets the current sweep finish, then stops
    /// This preserves the game's native animation timing and audio behavior.
    ///
    /// Controls:
    ///   RB (right bumper, XInput 0x0200) — toggle wipers
    ///   E key                             — toggle wipers (keyboard)
    /// </summary>
    internal static class WiperControl
    {
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> OverrideEnabled;
        internal static ConfigEntry<int> ButtonIndex;
        internal static ConfigEntry<ushort> XInputMask;
        internal static ConfigEntry<string> KeyboardKey;
        internal static ConfigEntry<bool> DiagnosticLogging;

        private const ushort XInputRB = 0x0200;

        // Cached reflection handles for CarLights
        private static Type _carLightsType;
        private static FieldInfo _wenabledField;

        // Cached player car's CarLights component
        private static Component _carLights;
        private static float _nextSearch;

        // Desired state
        private static bool _desiredState;
        private static bool _hasDesiredState;

        // Edge detection
        private static bool _prevPressed;
        private static bool _prevKeyboardPressed;

        // Reference to the original Input.GetButtonDown method (for pass-through)
        private static MethodInfo _originalGetButtonDown;

        public static void Bind(ConfigFile config)
        {
            Enabled = config.Bind("Wipers", "Enabled", true,
                "Enable controller button for wiper toggle.");
            OverrideEnabled = config.Bind("Wipers", "OverrideEnabled", true,
                "When ON, the plugin takes over wiper control (RB button) and blocks " +
                "the game's native E key / joystick wiper input. When OFF, the game's " +
                "native wiper controls (E key, joystick button) work normally and the " +
                "plugin's RB binding is inactive. Toggle this in Pause Menu > MODS.");
            ButtonIndex = config.Bind("Wipers", "ButtonIndex", 5,
                "DirectInput button index for wipers. Default 5 (RB). Only used when no XInput controller is detected.");
            XInputMask = config.Bind("Wipers", "XInputMask", XInputRB,
                "XInput button bitmask for wipers. Default 512 (0x0200 = RB/right bumper).");
            KeyboardKey = config.Bind("Wipers", "KeyboardKey", "E",
                "Keyboard key for wiper toggle. Default E.");
            DiagnosticLogging = config.Bind("Wipers", "DiagnosticLogging", false,
                "Log raw XInput button state when wiper toggles are triggered.");
        }

        /// <summary>
        /// Runtime-checkable replacement for Input.GetButtonDown in CarLights.Update.
        /// The transpiler redirects the game's wiper input checks through this method.
        /// When OverrideEnabled is ON, returns false (blocks game input).
        /// When OverrideEnabled is OFF, passes through to the real Input.GetButtonDown.
        /// </summary>
        public static bool GameGetButtonDown(string buttonName)
        {
            if (OverrideEnabled != null && OverrideEnabled.Value)
                return false; // Block game's native wiper input

            // Pass through to the original
            if (_originalGetButtonDown == null)
            {
                _originalGetButtonDown = typeof(Input).GetMethod("GetButtonDown",
                    BindingFlags.Static | BindingFlags.Public);
            }
            if (_originalGetButtonDown != null)
            {
                try
                {
                    return (bool)_originalGetButtonDown.Invoke(null, new object[] { buttonName });
                }
                catch { }
            }
            return false;
        }

        /// <summary>
        /// Apply the Harmony transpiler to block the game's own wiper input.
        /// Called from Patches.Apply().
        /// </summary>
        public static void Apply(Harmony harmony)
        {
            EnsureInitialized();
            if (_carLightsType == null)
            {
                Plugin.Log.LogWarning("WiperControl: cannot patch — CarLights type not found");
                return;
            }

            MethodInfo update = _carLightsType.GetMethod("Update",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (update == null)
            {
                Plugin.Log.LogWarning("WiperControl: CarLights.Update not found");
                return;
            }

            try
            {
                harmony.Patch(
                    update,
                    transpiler: new HarmonyMethod(typeof(WiperControl), nameof(WiperTranspiler)));
                Plugin.Log.LogInfo("WiperControl: transpiler applied — game wiper input (Wipers/jWipers) blocked");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("WiperControl: transpiler failed: " + ex);
            }
        }

        /// <summary>
        /// Harmony transpiler for CarLights.Update.
        /// Finds calls to Input.GetButtonDown("Wipers") and Input.GetButtonDown("jWipers")
        /// and redirects them to WiperControl.GameGetButtonDown, which checks the
        /// OverrideEnabled config at runtime. When the override is ON, the game's
        /// input is blocked. When OFF, it passes through to the real Input.GetButtonDown.
        /// </summary>
        private static IEnumerable<CodeInstruction> WiperTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int patchedCount = 0;

            // Get our replacement method
            MethodInfo replacement = typeof(WiperControl).GetMethod("GameGetButtonDown",
                BindingFlags.Static | BindingFlags.Public);
            if (replacement == null)
            {
                Plugin.Log.LogError("WiperControl: GameGetButtonDown method not found!");
                return codes;
            }

            for (int i = 0; i < codes.Count; i++)
            {
                // Look for: ldstr "Wipers" or ldstr "jWipers" followed by a call to Input.GetButtonDown
                if (codes[i].opcode == OpCodes.Ldstr)
                {
                    string str = codes[i].operand as string;
                    if (str == "Wipers" || str == "jWipers")
                    {
                        // Find the subsequent call to Input.GetButtonDown
                        for (int j = i + 1; j < Math.Min(i + 5, codes.Count); j++)
                        {
                            if (codes[j].opcode == OpCodes.Call || codes[j].opcode == OpCodes.Callvirt)
                            {
                                var method = codes[j].operand as MethodInfo;
                                if (method != null && method.Name == "GetButtonDown" &&
                                    method.DeclaringType != null && method.DeclaringType.Name == "Input")
                                {
                                    // Redirect the call to our runtime-checkable helper.
                                    // The method signature is identical: bool (string)
                                    codes[j].operand = replacement;

                                    patchedCount++;
                                    Plugin.Log.LogInfo("WiperControl: transpiler redirected GetButtonDown(\"" + str + "\") -> GameGetButtonDown at IL_" + i.ToString("X4"));
                                    break;
                                }
                            }
                        }
                    }
                }
            }

            if (patchedCount == 0)
            {
                Plugin.Log.LogWarning("WiperControl: transpiler found no GetButtonDown calls to patch! " +
                    "The game's wiper input may use a different pattern.");
            }
            else
            {
                Plugin.Log.LogInfo("WiperControl: transpiler redirected " + patchedCount + " input check(s) (runtime-toggleable)");
            }

            return codes;
        }

        /// <summary>
        /// Called every frame from Plugin.Update.
        /// Checks for toggle button presses and applies the desired state.
        /// </summary>
        public static void Tick()
        {
            if (!Enabled.Value)
                return;

            EnsureInitialized();
            if (_carLightsType == null)
                return;

            // When override is disabled, the plugin doesn't control wipers at all.
            // The game's native input (E key, joystick button) works normally.
            if (!OverrideEnabled.Value)
            {
                _prevPressed = false;
                _prevKeyboardPressed = false;
                _hasDesiredState = false;
                return;
            }

            // Find the player car's CarLights if not cached
            if (_carLights == null && Time.unscaledTime >= _nextSearch)
            {
                _nextSearch = Time.unscaledTime + 2f;
                FindPlayerCarLights();
            }

            // --- Button input handling ---
            bool menuOpen = PauseMenu.IsOpen || DebugMenu.IsOpen || Plugin.GameMenuVisible ||
                Plugin.ConsoleVisible || Calibration.Active || DpadCalibration.Active;

            if (!menuOpen)
            {
                bool pressed = ReadWiperButton();
                bool keyboardPressed = ReadKeyboardKey();

                if (pressed && !_prevPressed)
                {
                    LogRawButtonState("controller");
                    ToggleDesiredState();
                }
                if (keyboardPressed && !_prevKeyboardPressed)
                {
                    ToggleDesiredState();
                }

                _prevPressed = pressed;
                _prevKeyboardPressed = keyboardPressed;
            }
            else
            {
                _prevPressed = ReadWiperButton();
                _prevKeyboardPressed = ReadKeyboardKey();
            }

            // --- Apply desired state to the player car ---
            // We ONLY set wenabled and autoWipers. The game's own Update loop
            // handles animations and audio based on wenabled.
            if (_carLights != null && _hasDesiredState)
            {
                TryApplyState();
            }
        }

        /// <summary>
        /// Toggle the desired wiper state.
        /// </summary>
        private static void ToggleDesiredState()
        {
            _desiredState = !_desiredState;
            _hasDesiredState = true;
            Plugin.Log.LogInfo("Wipers: desired state -> " + (_desiredState ? "ON" : "OFF"));
            TryApplyState();
        }

        /// <summary>
        /// Apply the desired state to the player car's CarLights.
        /// Only sets wenabled — the game handles animations, audio, and
        /// the autoWipers feature (single sweep every 20s when off) natively.
        /// Also enforces wenabled every frame in case the game tries to change it.
        /// </summary>
        private static void TryApplyState()
        {
            if (_carLights == null)
                return;

            try
            {
                bool current = (bool)_wenabledField.GetValue(_carLights);
                if (current != _desiredState)
                {
                    _wenabledField.SetValue(_carLights, _desiredState);
                    if (DiagnosticLogging.Value && _hasDesiredState)
                        Plugin.Log.LogInfo("WiperControl: set wenabled=" + _desiredState +
                            " (was " + current + ")");
                }

                // NOTE: We intentionally do NOT touch autoWipers.
                // The game's native behavior is: when wenabled=false and
                // autoWipers=true, a single automatic sweep fires every 20
                // seconds. This is a feature the user wants preserved.
            }
            catch (Exception)
            {
                // Component may be destroyed during scene transitions
            }
        }

        /// <summary>
        /// Find the CarLights component on the player car (or its children).
        /// </summary>
        private static void FindPlayerCarLights()
        {
            GameObject carObj = CarReset.CarObject;
            if (carObj == null)
                return;

            _carLights = carObj.GetComponent(_carLightsType) as Component;
            if (_carLights == null)
            {
                _carLights = carObj.GetComponentInChildren(_carLightsType) as Component;
            }

            if (_carLights != null)
            {
                Plugin.Log.LogInfo("WiperControl: found CarLights on player car '" + carObj.name + "'");
                // Apply current desired state to the newly found component
                if (_hasDesiredState)
                    TryApplyState();
            }
        }

        private static void EnsureInitialized()
        {
            if (_carLightsType != null)
                return;

            _carLightsType = CarReset.GetTypeByName("CarLights");
            if (_carLightsType == null)
            {
                Plugin.Log.LogWarning("WiperControl: CarLights type not found");
                return;
            }

            _wenabledField = _carLightsType.GetField("wenabled");

            if (_wenabledField == null)
            {
                Plugin.Log.LogWarning("WiperControl: wenabled field not found on CarLights");
                _carLightsType = null;
                return;
            }

            Plugin.Log.LogInfo("WiperControl: initialized. Mask=0x" + XInputMask.Value.ToString("X4") +
                " (" + XInputMask.Value + "), KeyboardKey=" + KeyboardKey.Value);
        }

        private static bool ReadWiperButton()
        {
            if (XInputGamepad.HasAnyDevice())
            {
                return XInputGamepad.TryReadButton(XInputMask.Value, out bool xiPressed) && xiPressed;
            }

            int index = ButtonIndex.Value;
            if (index >= 0)
            {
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
            }

            return false;
        }

        private static bool ReadKeyboardKey()
        {
            try
            {
                KeyCode key = Plugin.ParseKey(KeyboardKey.Value, KeyCode.E);
                return Input.GetKey(key);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Log the raw XInput button state for diagnostics.
        /// </summary>
        private static void LogRawButtonState(string source)
        {
            if (!DiagnosticLogging.Value)
                return;

            if (!XInputGamepad.HasAnyDevice())
                return;

            ushort buttons;
            float lt, rt, lx, ly, rx, ry;
            int slot;
            if (XInputGamepad.TryReadFullState(out buttons, out lt, out rt, out lx, out ly, out rx, out ry, out slot))
            {
                string decoded = "";
                if ((buttons & 0x0001) != 0) decoded += "DpadUp ";
                if ((buttons & 0x0002) != 0) decoded += "DpadDown ";
                if ((buttons & 0x0004) != 0) decoded += "DpadLeft ";
                if ((buttons & 0x0008) != 0) decoded += "DpadRight ";
                if ((buttons & 0x0010) != 0) decoded += "Start ";
                if ((buttons & 0x0020) != 0) decoded += "Back ";
                if ((buttons & 0x0040) != 0) decoded += "L3 ";
                if ((buttons & 0x0080) != 0) decoded += "R3 ";
                if ((buttons & 0x0100) != 0) decoded += "LB ";
                if ((buttons & 0x0200) != 0) decoded += "RB ";
                if ((buttons & 0x1000) != 0) decoded += "A ";
                if ((buttons & 0x2000) != 0) decoded += "B ";
                if ((buttons & 0x4000) != 0) decoded += "X ";
                if ((buttons & 0x8000) != 0) decoded += "Y ";
                Plugin.Log.LogInfo("WiperControl: toggle via " + source +
                    " | wButtons=0x" + buttons.ToString("X4") +
                    " | held: " + (decoded.Length > 0 ? decoded.Trim() : "(none)"));
            }
        }

        /// <summary>
        /// Called when the scene changes to clear the cached component.
        /// </summary>
        public static void OnSceneLoaded()
        {
            _carLights = null;
            _nextSearch = 0f;
        }
    }
}
