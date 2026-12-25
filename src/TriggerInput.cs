using System;
using System.Text;
using BepInEx.Configuration;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Produces the car's throttle/brake axis. Preference order:
    ///   1. an XInput pad (standard layout, analog triggers);
    ///   2. calibrated Unity joystick axes (any DirectInput pad).
    /// If neither is available the patch leaves the vanilla axis alone.
    /// </summary>
    internal static class TriggerInput
    {
        internal static ConfigEntry<string> Source;
        internal static ConfigEntry<int> LeftAxis;
        internal static ConfigEntry<int> RightAxis;
        internal static ConfigEntry<float> LeftRest;
        internal static ConfigEntry<float> LeftTravel;
        internal static ConfigEntry<float> RightRest;
        internal static ConfigEntry<float> RightTravel;

        private static bool _warnedUncalibrated;
        private static bool _loggedSource;

        public static void Bind(ConfigFile config)
        {
            Source = config.Bind(
                "Throttle",
                "Source",
                "Auto",
                "Auto: XInput when a pad is visible to Windows, otherwise calibrated Unity axes. " +
                "Valid values: Auto, XInput, UnityAxes.");

            LeftAxis = config.Bind("Throttle", "LeftAxis", -1,
                "Unity joystick axis index used as L2/brake after calibration (-1 = not calibrated).");
            RightAxis = config.Bind("Throttle", "RightAxis", -1,
                "Unity joystick axis index used as R2/throttle after calibration (-1 = not calibrated).");
            LeftRest = config.Bind("Throttle", "LeftRest", 0f,
                "L2 value with the trigger released (written by calibration).");
            LeftTravel = config.Bind("Throttle", "LeftTravel", 0f,
                "L2 travel from released to fully pressed (written by calibration).");
            RightRest = config.Bind("Throttle", "RightRest", 0f,
                "R2 value with the trigger released (written by calibration).");
            RightTravel = config.Bind("Throttle", "RightTravel", 0f,
                "R2 travel from released to fully pressed (written by calibration).");
        }

        public static bool IsCalibrated
        {
            get
            {
                return LeftAxis.Value >= 0 && RightAxis.Value >= 0 &&
                       Math.Abs(LeftTravel.Value) > 0.1f && Math.Abs(RightTravel.Value) > 0.1f;
            }
        }

        public static void Save()
        {
            Plugin.Instance.Config.Save();
        }

        public static void SetCalibration(int leftAxis, float leftRest, float leftTravel,
            int rightAxis, float rightRest, float rightTravel)
        {
            LeftAxis.Value = leftAxis;
            LeftRest.Value = leftRest;
            LeftTravel.Value = leftTravel;
            RightAxis.Value = rightAxis;
            RightRest.Value = rightRest;
            RightTravel.Value = rightTravel;
            Save();
        }

        public static bool TryRead(out float axis, out float left, out float right, out string source)
        {
            axis = 0f;
            left = 0f;
            right = 0f;
            source = null;

            bool useXInput = !string.Equals(Source.Value, "UnityAxes", StringComparison.OrdinalIgnoreCase);
            if (useXInput)
            {
                float xLeft;
                float xRight;
                float xAxis;
                int slot;
                if (XInputGamepad.TryReadTriggerAxis(out xAxis, out slot, out xLeft, out xRight))
                {
                    float deadzone = Mathf.Clamp(Plugin.TriggerDeadzone.Value, 0f, 0.5f);
                    left = ApplyDeadzone(xLeft, deadzone);
                    right = ApplyDeadzone(xRight, deadzone);
                    axis = right - left;
                    source = "XInput slot " + slot;
                    LogSourceOnce(source);
                    return true;
                }
            }

            bool useUnityAxes = !string.Equals(Source.Value, "XInput", StringComparison.OrdinalIgnoreCase);
            if (useUnityAxes && IsCalibrated)
            {
                Evaluate(
                    LeftAxis.Value, LeftRest.Value, LeftTravel.Value,
                    RightAxis.Value, RightRest.Value, RightTravel.Value,
                    out left, out right, out axis);
                source = "Unity axis " + LeftAxis.Value + "/" + RightAxis.Value;
                LogSourceOnce(source);
                return true;
            }

            if (!_warnedUncalibrated && Time.unscaledTime > 5f)
            {
                _warnedUncalibrated = true;
                Plugin.Log.LogWarning(
                    "No XInput pad and no calibrated Unity trigger axes. " +
                    "Press F10 in game to calibrate L2/R2, or set Throttle.Source/LeftAxis/RightAxis in the config.");
            }

            return false;
        }

        public static void Dump(string reason)
        {
            StringBuilder builder = new StringBuilder();
            for (int index = 0; index < 10; index++)
            {
                if (index > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(index).Append('=')
                    .Append(Input.GetAxisRaw("BEWARE_AXIS" + index).ToString("0.000"));
            }

            Plugin.Log.LogInfo("Axis dump (" + reason + "): " + builder);

            float axis;
            float left;
            float right;
            string source;
            if (TryRead(out axis, out left, out right, out source))
            {
                Plugin.Log.LogInfo("Calibrated triggers (" + source + "): L2=" + left.ToString("0.00") +
                    " R2=" + right.ToString("0.00") + " axis=" + axis.ToString("0.00"));
            }
        }

        public static void Evaluate(
            int leftAxis, float leftRest, float leftTravel,
            int rightAxis, float rightRest, float rightTravel,
            out float left, out float right, out float axis)
        {
            float deadzone = Mathf.Clamp(Plugin.TriggerDeadzone.Value, 0f, 0.5f);
            left = ApplyDeadzone(ReadAxis(leftAxis, leftRest, leftTravel), deadzone);
            right = ApplyDeadzone(ReadAxis(rightAxis, rightRest, rightTravel), deadzone);
            axis = right - left;
        }

        private static void LogSourceOnce(string source)
        {
            if (_loggedSource)
            {
                return;
            }

            _loggedSource = true;
            Plugin.Log.LogInfo("Trigger throttle source: " + source);
        }

        private static float ReadAxis(int index, float rest, float travel)
        {
            if (index < 0 || index > 9 || Math.Abs(travel) < 0.1f)
            {
                return 0f;
            }

            string name = "BEWARE_AXIS" + index;
            float raw = Input.GetAxisRaw(name);
            return Mathf.Clamp01((raw - rest) / travel);
        }

        private static float ApplyDeadzone(float value, float deadzone)
        {
            if (value <= deadzone)
            {
                return 0f;
            }

            return (value - deadzone) / (1f - deadzone);
        }
    }
}
