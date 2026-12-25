using System;
using System.Text;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// One-time, in-game L2/R2 calibration for pads that Windows exposes as a
    /// generic joystick instead of XInput. The wizard samples the ten
    /// BEWARE_AXIS entries added to Unity's InputManager and stores the axis,
    /// rest value and travel of each trigger in the BepInEx config.
    /// </summary>
    internal static class Calibration
    {
        private const int AxisCount = 10;
        private const float ReleaseSeconds = 4f;
        private const float PressSeconds = 4f;
        private const float GapSeconds = 1.5f;
        private const float VerifySeconds = 2.5f;
        private const float ResultSeconds = 5f;
        private const float MinimumTravel = 0.25f;
        private const float MaximumRestError = 0.15f;

        private enum Phase
        {
            None,
            Release,
            Left,
            Gap,
            Right,
            Verify,
            SteerCenter,
            SteerLeft,
            SteerRight,
            SteerVerify,
            Result
        }

        private static Phase _phase = Phase.None;
        private static float _phaseEnd;
        private static readonly float[] _baseline = new float[AxisCount];
        private static readonly float[] _delta = new float[AxisCount];
        private static int _leftAxis = -1;
        private static int _rightAxis = -1;
        private static float _leftTravel;
        private static float _rightTravel;
        private static int _steerAxis = -1;
        private static float _steerRest;
        private static float _steerTravelLeft;
        private static float _steerTravelRight;
        private static string _message = string.Empty;

        public static bool Active
        {
            get { return _phase != Phase.None; }
        }

        public static string Message
        {
            get { return _message; }
        }

        public static void Tick()
        {
            if (!Active && Input.GetKeyDown(KeyCode.F10))
            {
                Start();
                return;
            }

            if (!Active)
            {
                return;
            }

            float now = Time.unscaledTime;
            if (now >= _phaseEnd)
            {
                Advance(now);
                return;
            }

            if (_phase == Phase.Left || _phase == Phase.Right ||
                _phase == Phase.SteerLeft || _phase == Phase.SteerRight)
            {
                Sample();
            }
        }

        private static void Start()
        {
            _phase = Phase.Release;
            _phaseEnd = Time.unscaledTime + ReleaseSeconds;
            _message = "Calibration: release all sticks and triggers...";
            _leftAxis = -1;
            _rightAxis = -1;
            _leftTravel = 0f;
            _rightTravel = 0f;
            _steerAxis = -1;
            _steerRest = 0f;
            _steerTravelLeft = 0f;
            _steerTravelRight = 0f;
            for (int i = 0; i < AxisCount; i++)
            {
                _baseline[i] = 0f;
                _delta[i] = 0f;
            }

            Plugin.Log.LogInfo("Calibration started");
        }

        private static void Advance(float now)
        {
            switch (_phase)
            {
                case Phase.Release:
                    for (int i = 0; i < AxisCount; i++)
                    {
                        _baseline[i] = Read(i);
                        _delta[i] = 0f;
                    }

                    LogBaseline();
                    _phase = Phase.Left;
                    _phaseEnd = now + PressSeconds;
                    _message = "Calibration: hold L2 (left trigger) fully down...";
                    return;

                case Phase.Left:
                    LogDeltas("L2");
                    _leftAxis = BestAxis(-1);
                    if (_leftAxis < 0)
                    {
                        Fail("No trigger axis moved while L2 was held. Is the controller connected?");
                        return;
                    }

                    _leftTravel = _delta[_leftAxis];
                    ResetDeltas();
                    _phase = Phase.Gap;
                    _phaseEnd = now + GapSeconds;
                    _message = "Calibration: release L2...";
                    return;

                case Phase.Gap:
                    _phase = Phase.Right;
                    _phaseEnd = now + PressSeconds;
                    _message = "Calibration: now hold R2 (right trigger) fully down...";
                    return;

                case Phase.Right:
                    LogDeltas("R2");
                    _rightAxis = BestAxis(_leftAxis);
                    if (_rightAxis < 0 && _leftAxis >= 0 &&
                        Math.Abs(_delta[_leftAxis]) > MinimumTravel &&
                        Math.Sign(_delta[_leftAxis]) != Math.Sign(_leftTravel))
                    {
                        // Some DirectInput pads expose both triggers on one
                        // combined axis (one direction per trigger). Separate
                        // rest/travel values still decode both directions.
                        _rightAxis = _leftAxis;
                    }

                    if (_rightAxis < 0)
                    {
                        Fail("No second trigger axis moved while R2 was held. Is the controller connected?");
                        return;
                    }

                    _rightTravel = _delta[_rightAxis];
                    if (Math.Abs(_leftTravel) < 0.5f || Math.Abs(_rightTravel) < 0.5f)
                    {
                        Fail("The trigger range is too small to use. Press each trigger fully down.");
                        return;
                    }

                    if (_leftAxis == _rightAxis && Math.Sign(_leftTravel) == Math.Sign(_rightTravel))
                    {
                        Fail("Both triggers landed on the same axis in the same direction.");
                        return;
                    }

                    _phase = Phase.Verify;
                    _phaseEnd = now + VerifySeconds;
                    _message = "Calibration: release both triggers to verify...";
                    return;

                case Phase.Verify:
                {
                    float left;
                    float right;
                    float axis;
                    TriggerInput.Evaluate(
                        _leftAxis, _baseline[_leftAxis], _leftTravel,
                        _rightAxis, _baseline[_rightAxis], _rightTravel,
                        out left, out right, out axis);

                    float restError = Math.Max(Math.Max(left, right), Math.Abs(axis));
                    if (restError > MaximumRestError)
                    {
                        Fail("The triggers did not read neutral (L2=" + left.ToString("0.00") +
                            ", R2=" + right.ToString("0.00") +
                            "). Nothing was saved; press F10 and only press a trigger when prompted.");
                        return;
                    }

                    TriggerInput.SetCalibration(
                        _leftAxis, _baseline[_leftAxis], _leftTravel,
                        _rightAxis, _baseline[_rightAxis], _rightTravel);

                    Plugin.Log.LogInfo("Triggers calibrated: L2 = axis " + _leftAxis + ", R2 = axis " + _rightAxis);

                    // Continue to steering calibration
                    ResetDeltas();
                    _phase = Phase.SteerCenter;
                    _phaseEnd = now + GapSeconds;
                    _message = "Triggers OK! Now center the left stick (don't touch it)...";
                    return;
                }

                case Phase.SteerCenter:
                    // Record the center position of all axes
                    for (int i = 0; i < AxisCount; i++)
                    {
                        _baseline[i] = Read(i);
                        _delta[i] = 0f;
                    }
                    _phase = Phase.SteerLeft;
                    _phaseEnd = now + PressSeconds;
                    _message = "Calibration: hold left stick FULL LEFT...";
                    return;

                case Phase.SteerLeft:
                    LogDeltas("SteerLeft");
                    // Find the axis that moved most (excluding trigger axes)
                    _steerAxis = BestAxisExcluding(_leftAxis, _rightAxis);
                    if (_steerAxis < 0)
                    {
                        // Steering calibration failed, but triggers are already saved.
                        // Just finish with a partial success message.
                        _phase = Phase.Result;
                        _phaseEnd = now + ResultSeconds;
                        _message = "Triggers calibrated. Steering axis not detected — " +
                            "set Steering.Axis manually in config if needed.";
                        Plugin.Log.LogWarning(_message);
                        return;
                    }
                    _steerRest = _baseline[_steerAxis];
                    _steerTravelLeft = _delta[_steerAxis];
                    ResetDeltas();
                    _phase = Phase.SteerRight;
                    _phaseEnd = now + PressSeconds;
                    _message = "Calibration: now hold left stick FULL RIGHT...";
                    return;

                case Phase.SteerRight:
                    LogDeltas("SteerRight");
                    _steerTravelRight = _delta[_steerAxis];

                    // Validate: left and right should be opposite directions
                    if (Math.Abs(_steerTravelLeft) < 0.3f || Math.Abs(_steerTravelRight) < 0.3f)
                    {
                        _phase = Phase.Result;
                        _phaseEnd = now + ResultSeconds;
                        _message = "Triggers calibrated. Steering range too small — " +
                            "set Steering.Axis manually in config if needed.";
                        Plugin.Log.LogWarning(_message);
                        return;
                    }

                    // Use the larger of the two travels as the calibration travel.
                    // The sign determines direction.
                    float travel = Math.Abs(_steerTravelLeft) > Math.Abs(_steerTravelRight)
                        ? _steerTravelLeft : _steerTravelRight;

                    SteeringInput.SetCalibration(_steerAxis, _steerRest, travel);

                    _phase = Phase.SteerVerify;
                    _phaseEnd = now + VerifySeconds;
                    _message = "Calibration: center the stick to verify...";
                    return;

                case Phase.SteerVerify:
                {
                    float steer;
                    string source;
                    if (SteeringInput.TryRead(out steer, out source))
                    {
                        if (Math.Abs(steer) > 0.2f)
                        {
                            _phase = Phase.Result;
                            _phaseEnd = now + ResultSeconds;
                            _message = "Steering did not read center (" + steer.ToString("0.00") +
                                "). Triggers saved; re-run F10 for steering.";
                            Plugin.Log.LogWarning(_message);
                            return;
                        }
                    }

                    _phase = Phase.Result;
                    _phaseEnd = now + ResultSeconds;
                    _message = "Calibrated! Triggers: L2=ax" + _leftAxis + " R2=ax" + _rightAxis +
                        "  Steering: ax" + _steerAxis;
                    Plugin.Log.LogInfo(_message);
                    return;
                }

                default:
                    _phase = Phase.None;
                    _message = string.Empty;
                    return;
            }
        }

        private static void Fail(string message)
        {
            _phase = Phase.Result;
            _phaseEnd = Time.unscaledTime + ResultSeconds;
            _message = "Calibration failed: " + message;
            Plugin.Log.LogWarning(_message);
        }

        private static void Sample()
        {
            for (int i = 0; i < AxisCount; i++)
            {
                float delta = Read(i) - _baseline[i];
                if (Math.Abs(delta) > Math.Abs(_delta[i]))
                {
                    _delta[i] = delta;
                }
            }
        }

        private static void ResetDeltas()
        {
            for (int i = 0; i < AxisCount; i++)
            {
                _delta[i] = 0f;
            }
        }

        private static void LogBaseline()
        {
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < AxisCount; i++)
            {
                if (i > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(i).Append('=').Append(_baseline[i].ToString("0.00"));
            }

            Plugin.Log.LogInfo("Trigger rest values: " + builder);
        }

        private static void LogDeltas(string label)
        {
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < AxisCount; i++)
            {
                if (i > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(i).Append('=').Append(_delta[i].ToString("0.00"));
            }

            Plugin.Log.LogInfo(label + " axis deltas: " + builder);
        }

        private static int BestAxis(int exclude)
        {
            int best = -1;
            float bestAbs = MinimumTravel;
            for (int i = 0; i < AxisCount; i++)
            {
                if (i == exclude)
                {
                    continue;
                }

                float value = Math.Abs(_delta[i]);
                if (value > bestAbs)
                {
                    bestAbs = value;
                    best = i;
                }
            }

            return best;
        }

        private static int BestAxisExcluding(int exclude1, int exclude2)
        {
            int best = -1;
            float bestAbs = MinimumTravel;
            for (int i = 0; i < AxisCount; i++)
            {
                if (i == exclude1 || i == exclude2)
                {
                    continue;
                }

                float value = Math.Abs(_delta[i]);
                if (value > bestAbs)
                {
                    bestAbs = value;
                    best = i;
                }
            }

            return best;
        }

        private static float Read(int index)
        {
            return Input.GetAxisRaw("BEWARE_AXIS" + index);
        }
    }
}
