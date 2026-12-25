using System;
using System.Reflection;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Manages the replacement of the game's built-in GamePause011 pause menu.
    ///
    /// GamePause011 is a raw-IMGUI slider panel toggled by the P key. We let its
    /// Start() run once (it applies PlayerPrefs settings like shadows, vsync,
    /// window mode on load), then disable the component so it stops handling
    /// input and cursor state. The QoL PauseMenu takes over completely.
    ///
    /// We also replicate the per-frame cursor management the original did
    /// during gameplay (cursor locked+hidden while driving).
    /// </summary>
    internal static class GamePauseManager
    {
        private static Component _gamePause;
        private static FieldInfo _mouseLookField;
        private static FieldInfo _inputGuiField;
        private static Component _mouseLook;
        private static GameObject _inputGui;
        private static bool _initialized;
        private static bool _originalDisabled;
        private static float _nextSearch;

        /// <summary>
        /// Whether the original GamePause011 was found and disabled.
        /// </summary>
        public static bool OriginalDisabled => _originalDisabled;

        public static void Tick()
        {
            if (!_initialized)
            {
                if (Time.unscaledTime < _nextSearch)
                    return;
                _nextSearch = Time.unscaledTime + 1f;
                TryInitialize();
                return;
            }

            // Replicate the original's gameplay cursor management.
            // When no QoL window is open and we're not paused, keep the
            // cursor locked and hidden (as GamePause011.LateUpdate did).
            bool anyUiOpen = PauseMenu.IsOpen || DebugMenu.IsOpen ||
                Plugin.GameMenuVisible || Plugin.ConsoleVisible ||
                FreeCamera.Active || Plugin.DebugOverlayVisible;

            if (_originalDisabled && !anyUiOpen)
            {
                if (Cursor.lockState != CursorLockMode.Confined)
                    Cursor.lockState = CursorLockMode.Confined;
                if (Cursor.visible)
                    Cursor.visible = false;
                if (_mouseLook != null)
                {
                    var behaviour = _mouseLook as Behaviour;
                    if (behaviour != null && !behaviour.enabled)
                        behaviour.enabled = true;
                }
            }
            else if (Plugin.ConsoleVisible && _mouseLook != null)
            {
                // Console is open: disable mouse look so moving the mouse
                // doesn't rotate the in-game camera while typing/navigating.
                var behaviour = _mouseLook as Behaviour;
                if (behaviour != null && behaviour.enabled)
                    behaviour.enabled = false;
            }
        }

        private static void TryInitialize()
        {
            try
            {
                Type gamePauseType = CarReset.GetTypeByName("UnityStandardAssets.CinematicEffects.GamePause011");
                if (gamePauseType == null)
                {
                    // Try without namespace
                    gamePauseType = CarReset.GetTypeByName("GamePause011");
                }
                if (gamePauseType == null)
                {
                    Plugin.Log.LogInfo("GamePauseManager: GamePause011 not found (may not be in this scene yet)");
                    return;
                }

                UnityEngine.Object[] instances = UnityEngine.Object.FindObjectsOfType(gamePauseType);
                if (instances == null || instances.Length == 0)
                {
                    Plugin.Log.LogInfo("GamePauseManager: GamePause011 not in scene yet");
                    return;
                }

                _gamePause = instances[0] as Component;
                if (_gamePause == null)
                    return;

                // Grab references to the fields we need to manage
                _mouseLookField = gamePauseType.GetField("mouseLookScript");
                _inputGuiField = gamePauseType.GetField("inputGui");

                if (_mouseLookField != null)
                {
                    _mouseLook = _mouseLookField.GetValue(_gamePause) as Component;
                }
                if (_inputGuiField != null)
                {
                    _inputGui = _inputGuiField.GetValue(_gamePause) as GameObject;
                }

                // Disable the original component. Its Start() has already run
                // by now (we search on a delay), so PlayerPrefs settings have
                // been applied. From here on, our PauseMenu handles everything.
                var behaviour = _gamePause as Behaviour;
                if (behaviour != null)
                {
                    behaviour.enabled = false;
                    _originalDisabled = true;
                    Plugin.Log.LogInfo("GamePauseManager: disabled original GamePause011 (replaced by QoL PauseMenu)");
                    Plugin.Log.LogInfo("GamePauseManager: mouseLook=" + (_mouseLook != null ? _mouseLook.gameObject.name : "null") +
                        " inputGui=" + (_inputGui != null ? _inputGui.name : "null"));
                }

                _initialized = true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("GamePauseManager: init error: " + ex.Message);
                _nextSearch = Time.unscaledTime + 5f;
            }
        }

        /// <summary>
        /// Called when the scene changes — the original component may need to
        /// be found and disabled again in the new scene.
        /// </summary>
        public static void OnSceneLoaded()
        {
            _initialized = false;
            _originalDisabled = false;
            _gamePause = null;
            _mouseLook = null;
            _inputGui = null;
            _nextSearch = Time.unscaledTime + 2f;
        }

        /// <summary>
        /// Enable/disable the game's MouseLooker (camera look) component.
        /// Used by PauseMenu to freeze camera look while paused.
        /// </summary>
        public static void SetMouseLookEnabled(bool enabled)
        {
            if (_mouseLook != null)
            {
                var behaviour = _mouseLook as Behaviour;
                if (behaviour != null)
                    behaviour.enabled = enabled;
            }
            else
            {
                // Fallback: find any MouseLooker in the scene
                try
                {
                    Type mlType = CarReset.GetTypeByName("MouseLooker");
                    if (mlType != null)
                    {
                        UnityEngine.Object[] lookers = UnityEngine.Object.FindObjectsOfType(mlType);
                        foreach (UnityEngine.Object o in lookers)
                        {
                            var b = o as Behaviour;
                            if (b != null)
                                b.enabled = enabled;
                        }
                    }
                }
                catch { }
            }
        }

        /// <summary>
        /// Show/hide the original pause menu's inputGui GameObject.
        /// We keep it hidden since our menu replaces it.
        /// </summary>
        public static void SetInputGuiActive(bool active)
        {
            if (_inputGui != null)
                _inputGui.SetActive(active);
        }
    }
}
