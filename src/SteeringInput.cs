using System;
using BepInEx.Configuration;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Produces the car's steering axis. Preference order:
    ///   1. an XInput pad (left stick X, standard layout);
    ///   2. calibrated Unity joystick axis (any DirectInput pad).
    /// If neither is available the patch leaves the vanilla axis alone.
    ///
    /// This mirrors TriggerInput but for the "Horizontal" axis. Without this,
    /// DirectInput controllers (8BitDo D-Input, PS4/PS5 without DS4Windows)
    /// have no steering because Unity's Input Manager can't map their axes.
    /// </summary>
    internal static class SteeringInput
    {
        internal static ConfigEntry<string> Source;
        internal static ConfigEntry<int> SteerAxis;
        internal static ConfigEntry<float> SteerRest;
        internal static ConfigEntry<float> SteerTravel;
        internal static ConfigEntry<bool> InvertSteer;
        internal static ConfigEntry<float> SteerDeadzone;

        private static bool _warnedUncalibrated;
        private static bool _loggedSource;

        public static void Bind(ConfigFile config)
        {
            Source = config.Bind(
                "Steering",
                "Source",
                "Auto",
                "Auto: XInput when a pad is visible to Windows, otherwise calibrated Unity axis. " +
                "Valid values: Auto, XInput, UnityAxis, Vanilla.");

            SteerAxis = config.Bind("Steering", "Axis", -1,
                "Unity joystick axis index used for steering after calibration (-1 = not calibrated).");
            SteerRest = config.Bind("Steering", "Rest", 0f,
                "Steering axis value at center (written by calibration).");
            SteerTravel = config.Bind("Steering", "Travel", 0f,
                "Steering axis travel from center to full lock (written by calibration).");
            InvertSteer = config.Bind("Steering", "Invert", false,
                "Invert the steering direction. Enable if the car steers the wrong way.");
            SteerDeadzone = config.Bind("Steering", "Deadzone", 0.12f,
                "Steering deadzone (0.0 - 0.5). Higher = less sensitive around center.");
        }

        public static bool IsCalibrated
        {
            get
            {
                return SteerAxis.Value >= 0 && Math.Abs(SteerTravel.Value) > 0.1f;
            }
        }

        public static void Save()
        {
            Plugin.Instance.Config.Save();
        }

        public static void SetCalibration(int axis, float rest, float travel)
        {
            SteerAxis.Value = axis;
            SteerRest.Value = rest;
            SteerTravel.Value = travel;
            Save();
        }

        /// <summary>
        /// Try to read the steering axis. Returns true if we have a value,
        /// false if the caller should fall through to the vanilla path.
        /// </summary>
        public static bool TryRead(out float steer, out string source)
        {
            steer = 0f;
            source = null;

            // Vanilla mode: never override
            if (string.Equals(Source.Value, "Vanilla", StringComparison.OrdinalIgnoreCase))
                return false;

            bool useXInput = !string.Equals(Source.Value, "UnityAxis", StringComparison.OrdinalIgnoreCase);
            if (useXInput)
            {
                float lx, ly;
                if (XInputGamepad.TryReadLeftStick(out lx, out ly))
                {
                    float deadzone = Mathf.Clamp(SteerDeadzone.Value, 0f, 0.5f);
                    steer = ApplyDeadzone(lx, deadzone);
                    if (InvertSteer.Value)
                        steer = -steer;
                    source = "XInput left stick X";
                    LogSourceOnce(source);
                    return true;
                }
            }

            bool useUnityAxis = !string.Equals(Source.Value, "XInput", StringComparison.OrdinalIgnoreCase);
            if (useUnityAxis && IsCalibrated)
            {
                steer = ReadCalibratedAxis();
                if (InvertSteer.Value)
                    steer = -steer;
                source = "Unity axis " + SteerAxis.Value;
                LogSourceOnce(source);
                return true;
            }

            if (!_warnedUncalibrated && Time.unscaledTime > 5f)
            {
                _warnedUncalibrated = true;
                Plugin.Log.LogWarning(
                    "No XInput pad and no calibrated steering axis. " +
                    "Steering will use the vanilla Horizontal axis. " +
                    "Press F10 in game to calibrate, or set Steering.Source/Axis in the config.");
            }

            return false;
        }

        private static float ReadCalibratedAxis()
        {
            int index = SteerAxis.Value;
            if (index < 0 || index > 9)
                return 0f;

            float raw = Input.GetAxisRaw("BEWARE_AXIS" + index);
            float rest = SteerRest.Value;
            float travel = SteerTravel.Value;

            if (Math.Abs(travel) < 0.1f)
                return 0f;

            // Normalize: (raw - rest) / travel gives -1..1 range
            float normalized = (raw - rest) / travel;
            return Mathf.Clamp(normalized, -1f, 1f);
        }

        private static float ApplyDeadzone(float value, float deadzone)
        {
            float abs = Mathf.Abs(value);
            if (abs <= deadzone)
                return 0f;
            float normalized = (abs - deadzone) / (1f - deadzone);
            return Mathf.Sign(value) * normalized;
        }

        private static void LogSourceOnce(string source)
        {
            if (_loggedSource)
                return;
            _loggedSource = true;
            Plugin.Log.LogInfo("Steering source: " + source);
        }
    }
}
