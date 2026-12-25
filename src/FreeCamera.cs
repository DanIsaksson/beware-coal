using System;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Free camera / noclip. Creates a NEW camera GameObject rather than
    /// hijacking the game's camera — the game's MouseLooker and
    /// DriverCameraStabilizer scripts rewrite the original camera's transform
    /// every frame, so detaching it would just snap back. Instead we disable
    /// the original camera component and render through our own.
    ///
    /// Controller scheme (8BitDo Pro 3 / any DirectInput pad):
    ///   Left stick       — move / strafe (forward, back, left, right)
    ///   Right stick      — aim camera (look up, down, left, right)
    ///   L1 (LB)          — lower altitude
    ///   R1 (RB)          — raise altitude
    ///   L2 (LT)          — decrease speed
    ///   R2 (RT)          — increase speed
    ///
    /// Keyboard/mouse still works:
    ///   WASD + QE        — move
    ///   Right mouse      — look
    ///   Scroll wheel     — speed
    ///   Shift/Ctrl       — fast/slow
    ///
    /// While active, car controls are disconnected (VPStandardInput returns 0).
    /// </summary>
    internal static class FreeCamera
    {
        private static bool _active;
        private static GameObject _freeCamObj;
        private static Camera _freeCam;
        private static Camera _originalCam;
        private static bool _originalCamWasEnabled;
        private static float _speed = 15f;
        private static float _rotationX;
        private static float _rotationY;

        public static bool Active => _active;
        public static float Speed => _speed;

        // Speed limits
        private const float MinSpeed = 1f;
        private const float MaxSpeed = 200f;
        private const float TriggerSpeedRate = 30f; // speed units per second at full trigger

        public static void Toggle()
        {
            if (_active) Disable();
            else Enable();
        }

        public static void Enable()
        {
            if (_active) return;

            // Find the currently active camera to copy settings from
            _originalCam = Camera.main;
            if (_originalCam == null)
            {
                Camera[] allCams = UnityEngine.Object.FindObjectsOfType<Camera>();
                foreach (Camera c in allCams)
                {
                    if (c.enabled && c.gameObject.activeInHierarchy)
                    {
                        _originalCam = c;
                        break;
                    }
                }
            }

            if (_originalCam == null)
            {
                Plugin.Log.LogWarning("FreeCamera: no active camera found");
                return;
            }

            // Create our own camera, copying position/rotation/fov from the original
            _freeCamObj = new GameObject("BewareQoL_FreeCamera");
            _freeCam = _freeCamObj.AddComponent<Camera>();
            _freeCamObj.transform.position = _originalCam.transform.position;
            _freeCamObj.transform.rotation = _originalCam.transform.rotation;
            _freeCam.fieldOfView = _originalCam.fieldOfView;
            _freeCam.nearClipPlane = _originalCam.nearClipPlane;
            _freeCam.farClipPlane = _originalCam.farClipPlane;
            _freeCam.depth = _originalCam.depth + 1; // Render on top

            // Copy clear flags and background
            _freeCam.clearFlags = _originalCam.clearFlags;
            _freeCam.backgroundColor = _originalCam.backgroundColor;

            _rotationX = _freeCamObj.transform.eulerAngles.y;
            _rotationY = _freeCamObj.transform.eulerAngles.x;
            if (_rotationY > 180f) _rotationY -= 360f;

            // Disable the original camera so ours is the one rendering
            _originalCamWasEnabled = _originalCam.enabled;
            _originalCam.enabled = false;

            // Also disable any other enabled cameras to avoid split-screen
            Camera[] otherCams = UnityEngine.Object.FindObjectsOfType<Camera>();
            foreach (Camera c in otherCams)
            {
                if (c != _freeCam && c != _originalCam && c.enabled)
                {
                    c.enabled = false;
                }
            }

            _active = true;
            Plugin.Log.LogInfo("FreeCamera: enabled (new camera created, original '" +
                _originalCam.gameObject.name + "' disabled, car controls disconnected)");
        }

        public static void Disable()
        {
            if (!_active) return;

            // Re-enable the original camera
            if (_originalCam != null)
            {
                _originalCam.enabled = _originalCamWasEnabled;
            }

            // Destroy our camera
            if (_freeCamObj != null)
            {
                UnityEngine.Object.Destroy(_freeCamObj);
                _freeCamObj = null;
                _freeCam = null;
            }

            _active = false;
            _originalCam = null;
            Plugin.Log.LogInfo("FreeCamera: disabled (original camera restored, car controls reconnected)");
        }

        public static void Tick()
        {
            if (!_active || _freeCamObj == null)
                return;

            Transform t = _freeCamObj.transform;
            float dt = Time.unscaledDeltaTime;

            // === Camera aim ===
            // Right stick (Mouse X/Y axes are mapped to right stick by the game)
            // Right mouse button + mouse also works
            float lookX = 0f;
            float lookY = 0f;

            try
            {
                lookX = Input.GetAxis("Mouse X");
                lookY = Input.GetAxis("Mouse Y");
            }
            catch { }

            // Mouse look with right mouse button held (keyboard/mouse fallback)
            if (Input.GetMouseButton(1))
            {
                _rotationX += lookX * 3f;
                _rotationY -= lookY * 3f;
            }
            else
            {
                // Right stick always controls aim (no button needed)
                // Scale by deltaTime for consistent speed
                float stickLookSpeed = 120f; // degrees per second at full deflection
                _rotationX += lookX * stickLookSpeed * dt;
                _rotationY -= lookY * stickLookSpeed * dt;
            }

            _rotationY = Mathf.Clamp(_rotationY, -89f, 89f);
            t.rotation = Quaternion.Euler(_rotationY, _rotationX, 0f);

            // === Speed adjustment via triggers ===
            // R2 increases speed, L2 decreases speed
            float triggerAxis = 0f;
            float triggerL = 0f;
            float triggerR = 0f;
            string triggerSource = "";
            if (TriggerInput.TryRead(out triggerAxis, out triggerL, out triggerR, out triggerSource))
            {
                // triggerAxis = R2 - L2 (positive = R2 pressed = faster)
                if (Mathf.Abs(triggerAxis) > 0.05f)
                {
                    _speed = Mathf.Clamp(
                        _speed + triggerAxis * TriggerSpeedRate * dt,
                        MinSpeed, MaxSpeed);
                }
            }

            // Scroll wheel also adjusts speed (keyboard/mouse fallback)
            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (Mathf.Abs(scroll) > 0.01f)
            {
                _speed = Mathf.Clamp(_speed + scroll * 5f, MinSpeed, MaxSpeed);
            }

            // === Movement ===
            float speed = _speed;
            if (Input.GetKey(KeyCode.LeftShift)) speed *= 4f;
            if (Input.GetKey(KeyCode.LeftControl)) speed *= 0.25f;

            Vector3 move = Vector3.zero;

            // Left stick for movement (Horizontal/Vertical axes)
            float stickH = 0f;
            float stickV = 0f;
            try
            {
                stickH = Input.GetAxis("Horizontal");
                stickV = Input.GetAxis("Vertical");
            }
            catch { }

            // Apply deadzone to stick input
            float stickDeadzone = 0.15f;
            if (Mathf.Abs(stickH) > stickDeadzone)
                move += t.right * stickH;
            if (Mathf.Abs(stickV) > stickDeadzone)
                move += t.forward * stickV;

            // Keyboard fallback (WASD)
            if (Input.GetKey(KeyCode.W)) move += t.forward;
            if (Input.GetKey(KeyCode.S)) move -= t.forward;
            if (Input.GetKey(KeyCode.A)) move -= t.right;
            if (Input.GetKey(KeyCode.D)) move += t.right;

            // === Altitude ===
            // L1/R1 bumpers for down/up
            if (ControllerNav.L1Held)
                move -= Vector3.up;
            if (ControllerNav.R1Held)
                move += Vector3.up;

            // XInput bumpers as fallback (LB=0x0100, RB=0x0200)
            if (XInputGamepad.TryReadButton(0x0100, out bool lb) && lb)
                move -= Vector3.up;
            if (XInputGamepad.TryReadButton(0x0200, out bool rb) && rb)
                move += Vector3.up;

            // Keyboard QE fallback
            if (Input.GetKey(KeyCode.E)) move += Vector3.up;
            if (Input.GetKey(KeyCode.Q)) move -= Vector3.up;

            // Apply movement
            if (move.sqrMagnitude > 0.001f)
            {
                // Don't normalize stick input - analog magnitude matters
                // But clamp to prevent diagonal speed boost
                if (move.magnitude > 1f)
                    move.Normalize();
                t.position += move * speed * dt;
            }
        }

        public static void SetSpeed(float speed)
        {
            _speed = Mathf.Clamp(speed, MinSpeed, MaxSpeed);
        }

        /// <summary>
        /// Draw a small HUD showing free camera status and controls.
        /// Called from Plugin.OnGUI when freecam is active.
        /// </summary>
        public static void DrawHud()
        {
            if (!_active) return;

            const float w = 340f;
            const float h = 130f;
            Rect box = new Rect(10f, Screen.height - h - 10f, w, h);

            GUI.color = new Color(0.04f, 0.08f, 0.09f, 0.85f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = Color.white;
            Plugin.DrawBorder(box, new Color(0.3f, 0.8f, 0.8f, 0.9f), 1);

            GUIStyle titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold
            };
            titleStyle.normal.textColor = new Color(0.4f, 0.9f, 0.9f);

            GUIStyle textStyle = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            textStyle.normal.textColor = new Color(0.7f, 0.85f, 0.85f);

            GUIStyle valueStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.UpperRight };
            valueStyle.normal.textColor = new Color(0.4f, 1f, 1f);

            float y = box.y + 6f;
            GUI.Label(new Rect(box.x + 10f, y, box.width - 20f, 20f), "FREE CAMERA", titleStyle);
            y += 22f;

            GUI.Label(new Rect(box.x + 10f, y, 100f, 18f), "Speed:", textStyle);
            GUI.Label(new Rect(box.x + 110f, y, box.width - 120f, 18f), _speed.ToString("0.0") + " m/s", valueStyle);
            y += 18f;

            Vector3 pos = _freeCamObj.transform.position;
            GUI.Label(new Rect(box.x + 10f, y, 100f, 18f), "Position:", textStyle);
            GUI.Label(new Rect(box.x + 110f, y, box.width - 120f, 18f),
                pos.x.ToString("0") + ", " + pos.y.ToString("0") + ", " + pos.z.ToString("0"), valueStyle);
            y += 22f;

            GUI.Label(new Rect(box.x + 10f, y, box.width - 20f, 16f),
                "L-stick move  R-stick look  L1/R1 alt  L2/R2 speed", textStyle);
            y += 16f;
            GUI.Label(new Rect(box.x + 10f, y, box.width - 20f, 16f),
                "Car controls disconnected while active", textStyle);
        }
    }
}
