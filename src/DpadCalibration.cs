using System;
using System.Text;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// F11 wizard that calibrates D-pad directions for DirectInput controllers.
    /// Monitors all joystick buttons (0-19) and all BEWARE_AXIS0-9 entries to
    /// auto-detect whether the D-pad is exposed as buttons, axes, or a POV hat.
    ///
    /// Flow: press F11 → press D-pad UP → DOWN → LEFT → RIGHT → done.
    /// Each step listens for ~5 seconds and picks the input with the biggest
    /// change from baseline.
    /// </summary>
    internal static class DpadCalibration
    {
        private const int AxisCount = 10;
        private const int ButtonCount = 20;
        private const float ListenSeconds = 6f;
        private const float GapSeconds = 1.5f;
        private const float ResultSeconds = 4f;
        private const float ButtonThreshold = 0.5f;   // button considered pressed
        private const float AxisThreshold = 0.3f;      // minimum axis delta to count

        private enum Phase
        {
            None,
            ListenUp,
            GapAfterUp,
            ListenDown,
            GapAfterDown,
            ListenLeft,
            GapAfterLeft,
            ListenRight,
            Result
        }

        private enum InputKind { None, Button, AxisPositive, AxisNegative }

        private struct DetectedInput
        {
            public InputKind Kind;
            public int Index;
            public float Magnitude;
        }

        private static Phase _phase = Phase.None;
        private static float _phaseEnd;
        private static string _message = string.Empty;

        // Baseline snapshots
        private static readonly float[] _axisBaseline = new float[AxisCount];
        private static readonly bool[] _buttonBaseline = new bool[ButtonCount];

        // Live max-delta tracking during listen phases
        private static readonly float[] _axisMaxDelta = new float[AxisCount];
        private static readonly bool[] _buttonPressed = new bool[ButtonCount];

        // Results per direction
        private static DetectedInput _up, _down, _left, _right;

        public static bool Active => _phase != Phase.None;
        public static string Message => _message;

        public static void Tick()
        {
            if (!Active && Input.GetKeyDown(KeyCode.F11))
            {
                Start();
                return;
            }

            if (!Active)
                return;

            float now = Time.unscaledTime;

            // During listen phases, sample inputs every frame
            if (IsListenPhase(_phase) && now < _phaseEnd)
            {
                Sample();
                return;
            }

            if (now >= _phaseEnd)
            {
                Advance(now);
            }
        }

        private static bool IsListenPhase(Phase p)
        {
            return p == Phase.ListenUp || p == Phase.ListenDown ||
                   p == Phase.ListenLeft || p == Phase.ListenRight;
        }

        private static void Start()
        {
            _phase = Phase.ListenUp;
            _phaseEnd = Time.unscaledTime + ListenSeconds;
            _message = "D-pad calibration: press and hold D-pad UP now...";
            TakeBaseline();
            Plugin.Log.LogInfo("DpadCalibration: started, listening for UP");
        }

        private static void TakeBaseline()
        {
            for (int i = 0; i < AxisCount; i++)
            {
                _axisBaseline[i] = ReadAxis(i);
                _axisMaxDelta[i] = 0f;
            }
            for (int i = 0; i < ButtonCount; i++)
            {
                _buttonBaseline[i] = ReadButton(i);
                _buttonPressed[i] = false;
            }
        }

        private static void Sample()
        {
            // Sample axes
            for (int i = 0; i < AxisCount; i++)
            {
                float delta = Math.Abs(ReadAxis(i) - _axisBaseline[i]);
                if (delta > _axisMaxDelta[i])
                    _axisMaxDelta[i] = delta;
            }

            // Sample buttons
            for (int i = 0; i < ButtonCount; i++)
            {
                if (ReadButton(i) && !_buttonBaseline[i])
                    _buttonPressed[i] = true;
            }
        }

        private static void Advance(float now)
        {
            switch (_phase)
            {
                case Phase.ListenUp:
                    _up = DetectBest();
                    if (_up.Kind == InputKind.None)
                    {
                        Fail("No input detected for D-pad UP. Make sure the controller is on and press the direction firmly.");
                        return;
                    }
                    LogDetection("UP", _up);
                    _phase = Phase.GapAfterUp;
                    _phaseEnd = now + GapSeconds;
                    _message = "UP detected. Release everything...";
                    return;

                case Phase.GapAfterUp:
                    _phase = Phase.ListenDown;
                    _phaseEnd = now + ListenSeconds;
                    _message = "Now press and hold D-pad DOWN...";
                    TakeBaseline();
                    return;

                case Phase.ListenDown:
                    _down = DetectBest();
                    if (_down.Kind == InputKind.None)
                    {
                        Fail("No input detected for D-pad DOWN.");
                        return;
                    }
                    LogDetection("DOWN", _down);
                    _phase = Phase.GapAfterDown;
                    _phaseEnd = now + GapSeconds;
                    _message = "DOWN detected. Release everything...";
                    return;

                case Phase.GapAfterDown:
                    _phase = Phase.ListenLeft;
                    _phaseEnd = now + ListenSeconds;
                    _message = "Now press and hold D-pad LEFT...";
                    TakeBaseline();
                    return;

                case Phase.ListenLeft:
                    _left = DetectBest();
                    if (_left.Kind == InputKind.None)
                    {
                        Fail("No input detected for D-pad LEFT.");
                        return;
                    }
                    LogDetection("LEFT", _left);
                    _phase = Phase.GapAfterLeft;
                    _phaseEnd = now + GapSeconds;
                    _message = "LEFT detected. Release everything...";
                    return;

                case Phase.GapAfterLeft:
                    _phase = Phase.ListenRight;
                    _phaseEnd = now + ListenSeconds;
                    _message = "Now press and hold D-pad RIGHT...";
                    TakeBaseline();
                    return;

                case Phase.ListenRight:
                    _right = DetectBest();
                    if (_right.Kind == InputKind.None)
                    {
                        Fail("No input detected for D-pad RIGHT.");
                        return;
                    }
                    LogDetection("RIGHT", _right);
                    ApplyResults();
                    return;

                case Phase.Result:
                    _phase = Phase.None;
                    _message = string.Empty;
                    return;
            }
        }

        /// <summary>
        /// Find the input (button or axis) with the strongest signal during the
        /// listen window. Buttons win over axes if both fired (a button press is
        /// more deliberate than analog drift).
        /// </summary>
        private static DetectedInput DetectBest()
        {
            // First check buttons
            for (int i = 0; i < ButtonCount; i++)
            {
                if (_buttonPressed[i])
                {
                    return new DetectedInput
                    {
                        Kind = InputKind.Button,
                        Index = i,
                        Magnitude = 1f
                    };
                }
            }

            // Then check axes for the largest delta
            int bestAxis = -1;
            float bestDelta = AxisThreshold;
            bool bestPositive = true;

            for (int i = 0; i < AxisCount; i++)
            {
                float raw = ReadAxis(i);
                float delta = raw - _axisBaseline[i];
                float absDelta = Math.Abs(delta);
                if (absDelta > bestDelta)
                {
                    bestDelta = absDelta;
                    bestAxis = i;
                    bestPositive = delta > 0;
                }
            }

            if (bestAxis >= 0)
            {
                return new DetectedInput
                {
                    Kind = bestPositive ? InputKind.AxisPositive : InputKind.AxisNegative,
                    Index = bestAxis,
                    Magnitude = bestDelta
                };
            }

            return new DetectedInput { Kind = InputKind.None, Index = -1, Magnitude = 0f };
        }

        private static void ApplyResults()
        {
            DpadInput.SetMapping("up", MappingFromDetection(_up));
            DpadInput.SetMapping("down", MappingFromDetection(_down));
            DpadInput.SetMapping("left", MappingFromDetection(_left));
            DpadInput.SetMapping("right", MappingFromDetection(_right));
            DpadInput.Save();

            _phase = Phase.Result;
            _phaseEnd = Time.unscaledTime + ResultSeconds;
            _message = "D-pad calibrated! UP=" + MappingFromDetection(_up) +
                " DOWN=" + MappingFromDetection(_down) +
                " LEFT=" + MappingFromDetection(_left) +
                " RIGHT=" + MappingFromDetection(_right);
            Plugin.Log.LogInfo("DpadCalibration: " + _message);
        }

        private static string MappingFromDetection(DetectedInput d)
        {
            switch (d.Kind)
            {
                case InputKind.Button:
                    return DpadInput.BuildButtonMapping(d.Index);
                case InputKind.AxisPositive:
                    return DpadInput.BuildAxisMapping(d.Index, true, AxisThreshold);
                case InputKind.AxisNegative:
                    return DpadInput.BuildAxisMapping(d.Index, false, AxisThreshold);
                default:
                    return "";
            }
        }

        private static void LogDetection(string direction, DetectedInput d)
        {
            string desc;
            switch (d.Kind)
            {
                case InputKind.Button:
                    desc = "button " + d.Index;
                    break;
                case InputKind.AxisPositive:
                    desc = "axis " + d.Index + " (+)";
                    break;
                case InputKind.AxisNegative:
                    desc = "axis " + d.Index + " (-)";
                    break;
                default:
                    desc = "unknown";
                    break;
            }
            Plugin.Log.LogInfo("DpadCalibration: " + direction + " = " + desc);
        }

        private static void Fail(string reason)
        {
            _phase = Phase.Result;
            _phaseEnd = Time.unscaledTime + ResultSeconds;
            _message = "D-pad calibration failed: " + reason;
            Plugin.Log.LogWarning("DpadCalibration: " + _message);
        }

        private static float ReadAxis(int index)
        {
            try
            {
                return Input.GetAxisRaw("BEWARE_AXIS" + index);
            }
            catch
            {
                return 0f;
            }
        }

        private static bool ReadButton(int index)
        {
            try
            {
                // Check all 4 joystick slots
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
    }
}
