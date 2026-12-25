using System;
using BepInEx.Configuration;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Stores and reads the calibrated D-pad mapping. D-pad can be exposed by
    /// DirectInput controllers as either buttons (JoystickButtonN) or analog
    /// axes (BEWARE_AXISn with a direction). The F11 wizard auto-detects which.
    /// </summary>
    internal static class DpadInput
    {
        // Config entries for each direction
        internal static ConfigEntry<string> UpMapping;    // "button:11" or "axis:6:positive:0.5"
        internal static ConfigEntry<string> DownMapping;
        internal static ConfigEntry<string> LeftMapping;
        internal static ConfigEntry<string> RightMapping;

        public static void Bind(ConfigFile config)
        {
            UpMapping = config.Bind("Dpad", "UpMapping", "",
                "Calibrated D-pad Up input. Format: 'button:N' or 'axis:N:direction:threshold'. " +
                "Empty = not calibrated. Written by the F11 wizard.");
            DownMapping = config.Bind("Dpad", "DownMapping", "",
                "Calibrated D-pad Down input. Written by the F11 wizard.");
            LeftMapping = config.Bind("Dpad", "LeftMapping", "",
                "Calibrated D-pad Left input. Written by the F11 wizard.");
            RightMapping = config.Bind("Dpad", "RightMapping", "",
                "Calibrated D-pad Right input. Written by the F11 wizard.");
        }

        public static bool IsCalibrated => !string.IsNullOrEmpty(UpMapping.Value);

        /// <summary>
        /// Parse a mapping string into its components.
        /// Formats: "button:11" or "axis:6:positive:0.5" or "axis:6:negative:0.5"
        /// </summary>
        public static bool TryParseMapping(string mapping, out bool isButton, out int index,
            out float threshold, out bool positive)
        {
            isButton = false;
            index = -1;
            threshold = 0.5f;
            positive = true;

            if (string.IsNullOrEmpty(mapping))
                return false;

            string[] parts = mapping.Split(':');
            if (parts.Length < 2)
                return false;

            if (parts[0] == "button" && parts.Length >= 2)
            {
                isButton = true;
                return int.TryParse(parts[1], out index);
            }

            if (parts[0] == "axis" && parts.Length >= 4)
            {
                isButton = false;
                if (!int.TryParse(parts[1], out index))
                    return false;
                positive = parts[2] == "positive";
                return float.TryParse(parts[3], out threshold);
            }

            return false;
        }

        /// <summary>
        /// Build a mapping string from detected input.
        /// </summary>
        public static string BuildButtonMapping(int buttonIndex)
        {
            return "button:" + buttonIndex;
        }

        public static string BuildAxisMapping(int axisIndex, bool positive, float threshold)
        {
            return "axis:" + axisIndex + ":" + (positive ? "positive" : "negative") + ":" + threshold.ToString("0.00");
        }

        /// <summary>
        /// Read whether D-pad Up is currently pressed, using the calibrated mapping.
        /// </summary>
        public static bool ReadUp()
        {
            return ReadDirection(UpMapping.Value);
        }

        public static bool ReadDown()
        {
            return ReadDirection(DownMapping.Value);
        }

        public static bool ReadLeft()
        {
            return ReadDirection(LeftMapping.Value);
        }

        public static bool ReadRight()
        {
            return ReadDirection(RightMapping.Value);
        }

        private static bool ReadDirection(string mapping)
        {
            bool isButton;
            int index;
            float threshold;
            bool positive;

            if (!TryParseMapping(mapping, out isButton, out index, out threshold, out positive))
                return false;

            try
            {
                if (isButton)
                {
                    // Check the button on all joysticks (1-4)
                    for (int joy = 1; joy <= 4; joy++)
                    {
                        KeyCode key = (KeyCode)((int)KeyCode.JoystickButton0 + (joy - 1) * 20 + index);
                        if (Input.GetKey(key))
                            return true;
                    }
                    return false;
                }
                else
                {
                    // Read the axis
                    if (index < 0 || index > 9)
                        return false;
                    float value = Input.GetAxisRaw("BEWARE_AXIS" + index);
                    if (positive)
                        return value >= threshold;
                    else
                        return value <= -threshold;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Save all mappings to config.
        /// </summary>
        public static void Save()
        {
            Plugin.Instance.Config.Save();
        }

        public static void SetMapping(string direction, string mapping)
        {
            switch (direction.ToLowerInvariant())
            {
                case "up": UpMapping.Value = mapping; break;
                case "down": DownMapping.Value = mapping; break;
                case "left": LeftMapping.Value = mapping; break;
                case "right": RightMapping.Value = mapping; break;
            }
        }
    }
}
