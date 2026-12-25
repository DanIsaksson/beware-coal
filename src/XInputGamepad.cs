using System;
using System.Runtime.InteropServices;
using System.Text;

namespace BewareQoL
{
    /// <summary>
    /// Reads Xbox-compatible controllers through XInput. The game's own
    /// VehiclePhysics.VPXboxInput does the same thing but disables itself before
    /// a controller is connected, so it cannot take over the throttle axis.
    /// </summary>
    internal static class XInputGamepad
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_GAMEPAD
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_STATE
        {
            public uint dwPacketNumber;
            public XINPUT_GAMEPAD Gamepad;
        }

        private delegate int GetStateDelegate(int dwUserIndex, out XINPUT_STATE state);

        private static bool _initialized;
        private static GetStateDelegate _getState;
        private static string _moduleName = string.Empty;

        private static void Initialize()
        {
            _initialized = true;

            string[] candidates = { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" };
            foreach (string candidate in candidates)
            {
                IntPtr module = NativeMethods.LoadLibrary(candidate);
                if (module == IntPtr.Zero)
                {
                    continue;
                }

                IntPtr proc = NativeMethods.GetProcAddress(module, "XInputGetState");
                if (proc == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    _getState = (GetStateDelegate)Marshal.GetDelegateForFunctionPointer(
                        proc, typeof(GetStateDelegate));
                    _moduleName = candidate;
                    Plugin.Log.LogInfo("XInput: loaded " + candidate);
                    return;
                }
                catch (Exception exception)
                {
                    Plugin.Log.LogWarning("XInput: could not bind " + candidate + ": " + exception.Message);
                }
            }

            Plugin.Log.LogWarning("XInput: no usable xinput DLL found; trigger throttle will stay inactive");
        }

        /// <summary>
        /// True when an XInput controller is connected. The output axis is
        /// rightTrigger - leftTrigger in [-1, 1], where the game expects
        /// positive = throttle and negative = brake/reverse.
        /// </summary>
        public static bool TryReadTriggerAxis(out float axis, out int slot, out float leftTrigger, out float rightTrigger)
        {
            axis = 0f;
            slot = -1;
            leftTrigger = 0f;
            rightTrigger = 0f;

            if (!_initialized)
            {
                Initialize();
            }

            if (_getState == null)
            {
                return false;
            }

            int bestSlot = -1;
            float bestActivity = -1f;
            float bestAxis = 0f;
            float bestLeft = 0f;
            float bestRight = 0f;

            for (int index = 0; index < 4; index++)
            {
                XINPUT_STATE state;
                int result;
                try
                {
                    result = _getState(index, out state);
                }
                catch (Exception)
                {
                    continue;
                }

                if (result != 0)
                {
                    continue;
                }

                float left = state.Gamepad.bLeftTrigger / 255f;
                float right = state.Gamepad.bRightTrigger / 255f;
                float activity = Math.Max(
                    Math.Max(Math.Abs(state.Gamepad.sThumbLX / 32767f), Math.Abs(state.Gamepad.sThumbLY / 32767f)),
                    Math.Max(Math.Abs(state.Gamepad.sThumbRX / 32767f), Math.Abs(state.Gamepad.sThumbRY / 32767f)));
                activity = Math.Max(activity, Math.Max(left, right));
                if (state.Gamepad.wButtons != 0)
                {
                    activity = Math.Max(activity, 1f);
                }

                if (activity > bestActivity)
                {
                    bestActivity = activity;
                    bestSlot = index;
                    bestAxis = right - left;
                    bestLeft = left;
                    bestRight = right;
                }
            }

            if (bestSlot < 0)
            {
                return false;
            }

            slot = bestSlot;
            axis = bestAxis;
            leftTrigger = bestLeft;
            rightTrigger = bestRight;
            return true;
        }

        /// <summary>
        /// Reads the D-pad Up button state from the first active XInput pad.
        /// D-pad Up = wButtons bit 0x0001.
        /// </summary>
        public static bool TryReadDpadUp(out bool isUp)
        {
            isUp = false;

            if (!_initialized)
            {
                Initialize();
            }

            if (_getState == null)
            {
                return false;
            }

            for (int index = 0; index < 4; index++)
            {
                XINPUT_STATE state;
                int result;
                try
                {
                    result = _getState(index, out state);
                }
                catch (Exception)
                {
                    continue;
                }

                if (result != 0)
                {
                    continue;
                }

                // XINPUT_GAMEPAD_DPAD_UP = 0x0001
                isUp = (state.Gamepad.wButtons & 0x0001) != 0;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Reads an arbitrary XInput button by bitmask.
        /// Common masks: DpadUp=0x0001, DpadDown=0x0002, DpadLeft=0x0004,
        /// DpadRight=0x0008, Start=0x0010, Back/Select=0x0020,
        /// L3=0x0040, R3=0x0080, LB=0x0100, RB=0x0200,
        /// A=0x1000, B=0x2000, X=0x4000, Y=0x8000.
        /// </summary>
        public static bool TryReadButton(ushort buttonMask, out bool isPressed)
        {
            isPressed = false;

            if (!_initialized)
            {
                Initialize();
            }

            if (_getState == null)
            {
                return false;
            }

            for (int index = 0; index < 4; index++)
            {
                XINPUT_STATE state;
                int result;
                try
                {
                    result = _getState(index, out state);
                }
                catch (Exception)
                {
                    continue;
                }

                if (result != 0)
                {
                    continue;
                }

                isPressed = (state.Gamepad.wButtons & buttonMask) != 0;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Reads the full state of the most active XInput pad.
        /// Returns false if no pad is connected.
        /// </summary>
        public static bool TryReadFullState(out ushort buttons, out float leftTrigger, out float rightTrigger,
            out float leftStickX, out float leftStickY, out float rightStickX, out float rightStickY, out int slot)
        {
            buttons = 0;
            leftTrigger = 0f;
            rightTrigger = 0f;
            leftStickX = 0f;
            leftStickY = 0f;
            rightStickX = 0f;
            rightStickY = 0f;
            slot = -1;

            if (!_initialized)
            {
                Initialize();
            }

            if (_getState == null)
            {
                return false;
            }

            int bestSlot = -1;
            float bestActivity = -1f;
            XINPUT_STATE bestState = default(XINPUT_STATE);

            for (int index = 0; index < 4; index++)
            {
                XINPUT_STATE state;
                int result;
                try
                {
                    result = _getState(index, out state);
                }
                catch (Exception)
                {
                    continue;
                }

                if (result != 0)
                {
                    continue;
                }

                float activity = Math.Max(
                    Math.Max(Math.Abs(state.Gamepad.sThumbLX / 32767f), Math.Abs(state.Gamepad.sThumbLY / 32767f)),
                    Math.Max(Math.Abs(state.Gamepad.sThumbRX / 32767f), Math.Abs(state.Gamepad.sThumbRY / 32767f)));
                activity = Math.Max(activity, Math.Max(state.Gamepad.bLeftTrigger / 255f, state.Gamepad.bRightTrigger / 255f));
                if (state.Gamepad.wButtons != 0)
                {
                    activity = Math.Max(activity, 1f);
                }

                if (activity > bestActivity)
                {
                    bestActivity = activity;
                    bestSlot = index;
                    bestState = state;
                }
            }

            if (bestSlot < 0)
            {
                return false;
            }

            slot = bestSlot;
            buttons = bestState.Gamepad.wButtons;
            leftTrigger = bestState.Gamepad.bLeftTrigger / 255f;
            rightTrigger = bestState.Gamepad.bRightTrigger / 255f;
            leftStickX = bestState.Gamepad.sThumbLX / 32767f;
            leftStickY = bestState.Gamepad.sThumbLY / 32767f;
            rightStickX = bestState.Gamepad.sThumbRX / 32767f;
            rightStickY = bestState.Gamepad.sThumbRY / 32767f;
            return true;
        }

        /// <summary>
        /// Reads the left analog stick from the most active XInput pad.
        /// Y is NOT inverted (positive = up, standard XInput convention).
        /// </summary>
        public static bool TryReadLeftStick(out float x, out float y)
        {
            x = 0f;
            y = 0f;

            ushort buttons;
            float lt, rt, lx, ly, rx, ry;
            int slot;
            if (!TryReadFullState(out buttons, out lt, out rt, out lx, out ly, out rx, out ry, out slot))
                return false;

            x = lx;
            y = ly;
            return true;
        }

        public static bool HasAnyDevice()
        {
            if (!_initialized)
            {
                Initialize();
            }

            if (_getState == null)
            {
                return false;
            }

            for (int index = 0; index < 4; index++)
            {
                XINPUT_STATE state;
                if (_getState(index, out state) == 0)
                {
                    return true;
                }
            }

            return false;
        }

        public static void LogStatus()
        {
            if (!_initialized)
            {
                return;
            }

            if (_getState == null)
            {
                return;
            }

            StringBuilder builder = new StringBuilder();
            int connected = 0;
            for (int index = 0; index < 4; index++)
            {
                XINPUT_STATE state;
                if (_getState(index, out state) != 0)
                {
                    continue;
                }

                connected++;
                if (builder.Length > 0)
                {
                    builder.Append("; ");
                }

                builder.Append("slot ").Append(index)
                    .Append(" LT=").Append(state.Gamepad.bLeftTrigger)
                    .Append(" RT=").Append(state.Gamepad.bRightTrigger)
                    .Append(" LX=").Append(state.Gamepad.sThumbLX)
                    .Append(" LY=").Append(state.Gamepad.sThumbLY);
            }

            Plugin.Log.LogInfo("XInput (" + _moduleName + "): " + connected + " connected" +
                (builder.Length > 0 ? " [" + builder + "]" : string.Empty));
        }

        private static class NativeMethods
        {
            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Ansi, BestFitMapping = false)]
            internal static extern IntPtr LoadLibrary(string fileName);

            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Ansi, BestFitMapping = false)]
            internal static extern IntPtr GetProcAddress(IntPtr module, string procName);
        }
    }
}
