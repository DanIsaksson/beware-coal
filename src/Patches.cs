using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BewareQoL
{
    internal static class Patches
    {
        private static FieldInfo _reCenterTime;
        private static bool _recenterPatched;
        private static bool _throttlePatched;
        private static float _nextThrottleLog;
        private static float _lastLoggedAxis = float.NaN;
        private static bool _loggedRecenter;
        private static readonly HashSet<string> _seenAxisNames = new HashSet<string>();
        internal static MethodInfo ThrottleGetAxis;

        public static void Apply()
        {
            Harmony harmony = new Harmony(Plugin.Guid);
            PatchCameraRecenter(harmony);
            PatchThrottleAxis(harmony);
            WiperControl.Apply(harmony);
        }

        private static void PatchCameraRecenter(Harmony harmony)
        {
            Type mouseLooker = AccessTools.TypeByName("MouseLooker");
            if (mouseLooker == null)
            {
                Plugin.Log.LogWarning("MouseLooker not found; camera recenter patch skipped");
                return;
            }

            MethodInfo lateUpdate = AccessTools.Method(mouseLooker, "LateUpdate");
            _reCenterTime = AccessTools.Field(mouseLooker, "reCenterTime");
            if (lateUpdate == null || _reCenterTime == null)
            {
                Plugin.Log.LogWarning("MouseLooker.LateUpdate/reCenterTime not found; camera recenter patch skipped");
                return;
            }

            try
            {
                harmony.Patch(
                    lateUpdate,
                    postfix: new HarmonyMethod(typeof(Patches), nameof(AfterMouseLooker)));
                _recenterPatched = true;
                Plugin.Log.LogInfo("Patched MouseLooker.LateUpdate (auto-recenter disabled)");
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("Could not patch MouseLooker.LateUpdate: " + exception);
            }
        }

        private static void PatchThrottleAxis(Harmony harmony)
        {
            Type standardInput = AccessTools.TypeByName("VehiclePhysics.VPStandardInput");
            if (standardInput == null)
            {
                Plugin.Log.LogWarning("VehiclePhysics.VPStandardInput not found; trigger throttle patch skipped");
                return;
            }

            MethodInfo getAxis = AccessTools.Method(standardInput, "GetAxis", new[] { typeof(string) });
            MethodInfo getAxisRaw = AccessTools.Method(standardInput, "GetAxisRaw", new[] { typeof(string) });

            if (getAxis == null)
            {
                Plugin.Log.LogWarning("VPStandardInput.GetAxis(string) not found; trigger throttle patch skipped");
                return;
            }

            try
            {
                harmony.Patch(
                    getAxis,
                    prefix: new HarmonyMethod(typeof(Patches), nameof(BeforeGetAxis)));
                ThrottleGetAxis = getAxis;
                _throttlePatched = true;
                Plugin.Log.LogInfo("Patched VPStandardInput.GetAxis (L2/R2 throttle)");
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("Could not patch VPStandardInput.GetAxis: " + exception);
            }

            // Also patch GetAxisRaw (used for steering) to disconnect during freecam
            if (getAxisRaw != null)
            {
                try
                {
                    harmony.Patch(
                        getAxisRaw,
                        prefix: new HarmonyMethod(typeof(Patches), nameof(BeforeGetAxisRaw)));
                    Plugin.Log.LogInfo("Patched VPStandardInput.GetAxisRaw (freecam disconnect)");
                }
                catch (Exception exception)
                {
                    Plugin.Log.LogError("Could not patch VPStandardInput.GetAxisRaw: " + exception);
                }
            }
        }

        /// <summary>
        /// Prefix for GetAxisRaw — handles steering override and freecam disconnect.
        /// </summary>
        private static bool BeforeGetAxisRaw(string axisName, ref float __result)
        {
            if (FreeCamera.Active)
            {
                __result = 0f;
                return false;
            }

            // Steering override for DirectInput controllers
            if (string.Equals(axisName, "Horizontal", StringComparison.OrdinalIgnoreCase))
            {
                float steer;
                string source;
                if (SteeringInput.TryRead(out steer, out source))
                {
                    __result = Mathf.Clamp(steer, -1f, 1f);
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Runs after MouseLooker.LateUpdate. Zeroes reCenterTime so the vanilla
        /// auto-recenter branch can never trigger. All other look behaviour untouched.
        /// </summary>
        private static void AfterMouseLooker(object __instance)
        {
            if (!Plugin.DisableAutoRecenter.Value || __instance == null || !_recenterPatched)
                return;

            if (_reCenterTime != null)
            {
                _reCenterTime.SetValue(__instance, 0f);
                if (!_loggedRecenter)
                {
                    _loggedRecenter = true;
                    Plugin.Log.LogInfo("MouseLooker running; recenter timer pinned at zero");
                }
            }
        }

        /// <summary>
        /// Replaces the car's vertical axis with controller triggers (R2 - L2)
        /// and the horizontal axis with controller steering (left stick X).
        /// When free camera is active, ALL axes return 0 to disconnect car controls.
        /// </summary>
        private static bool BeforeGetAxis(string axisName, ref float __result)
        {
            LogAxisName(axisName);

            // Free camera active: disconnect ALL car controls
            if (FreeCamera.Active)
            {
                __result = 0f;
                return false;
            }

            if (!_throttlePatched || !Plugin.UseTriggerThrottle.Value)
                return true;

            // Steering override
            if (string.Equals(axisName, "Horizontal", StringComparison.OrdinalIgnoreCase))
            {
                float steer;
                string source;
                if (SteeringInput.TryRead(out steer, out source))
                {
                    __result = Mathf.Clamp(steer, -1f, 1f);
                    return false;
                }
                return true;
            }

            // Throttle override (Vertical axis)
            if (!string.Equals(axisName, "Vertical", StringComparison.OrdinalIgnoreCase))
                return true;

            if (Plugin.KeyboardOverride.Value && KeyboardThrottleHeld())
                return true;

            float axis, left, right;
            string throttleSource;
            if (Calibration.Active || !TriggerInput.TryRead(out axis, out left, out right, out throttleSource))
                return true;

            __result = Mathf.Clamp(axis, -1f, 1f);

            if (Time.unscaledTime >= _nextThrottleLog && Math.Abs(__result - _lastLoggedAxis) > 0.02f)
            {
                _nextThrottleLog = Time.unscaledTime + 1f;
                _lastLoggedAxis = __result;
                Plugin.Log.LogInfo("Throttle from " + throttleSource + ": " + __result.ToString("0.00") +
                    " (L2=" + left.ToString("0.00") + ", R2=" + right.ToString("0.00") + ")");
            }

            return false;
        }

        private static void LogAxisName(string axisName)
        {
            string name = axisName ?? "<null>";
            if (_seenAxisNames.Add(name))
                Plugin.Log.LogInfo("VPStandardInput.GetAxis called with: '" + name + "'");
        }

        private static bool KeyboardThrottleHeld()
        {
            return Input.GetKey(KeyCode.W)
                || Input.GetKey(KeyCode.S)
                || Input.GetKey(KeyCode.UpArrow)
                || Input.GetKey(KeyCode.DownArrow);
        }
    }
}
