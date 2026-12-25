using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Adds controller navigation to the game's start menu (Unity UI Buttons).
    /// Buttons are grouped into columns by X position. Up/down navigates within
    /// the current column; left/right switches between columns. A clicks the
    /// selected button.
    ///
    /// Only active on the start menu scene. Uses reflection to avoid a
    /// compile-time dependency on UnityEngine.UI.
    /// </summary>
    internal static class StartMenuNavigator
    {
        private class NavButton
        {
            public Component Button;
            public RectTransform Rect;
            public string Label;
            public Vector2 ScreenPos;   // Cached screen position
        }

        // Columns of buttons, each sorted top-to-bottom
        private static readonly List<List<NavButton>> _columns = new List<List<NavButton>>();
        private static int _currentColumn = 0;
        private static int _selectedInColumn = 0;
        private static float _nextScan;
        private static bool _active;
        private static string _lastScene = "";

        // Reflection handles for UnityEngine.UI (loaded at runtime)
        private static Type _buttonType;
        private static PropertyInfo _interactableProp;
        private static PropertyInfo _onClickProperty;
        private static MethodInfo _invokeMethod;

        private const float ColumnJoinDistance = 200f; // px X proximity to be same column
        /// <summary>
        /// Called every frame from Plugin.Update.
        /// </summary>
        public static void Tick(bool isStartMenu)
        {
            if (!isStartMenu)
            {
                if (_active)
                {
                    _active = false;
                    _columns.Clear();
                }
                return;
            }

            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (scene != _lastScene)
            {
                _lastScene = scene;
                _columns.Clear();
                _currentColumn = 0;
                _selectedInColumn = 0;
                _nextScan = 0f;
            }

            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 1f;
                ScanButtons();
            }

            if (_columns.Count == 0)
                return;

            _active = true;

            // Don't navigate while any QoL modal is open
            if (PauseMenu.IsOpen || DebugMenu.IsOpen || Plugin.GameMenuVisible ||
                Plugin.ConsoleVisible || Calibration.Active || DpadCalibration.Active)
                return;

            // Clamp state
            if (_currentColumn >= _columns.Count) _currentColumn = 0;
            if (_selectedInColumn >= _columns[_currentColumn].Count)
                _selectedInColumn = _columns[_currentColumn].Count - 1;
            if (_selectedInColumn < 0) _selectedInColumn = 0;

            // Navigation
            int dir = ControllerNav.GetDirection();
            if (dir >= 0)
            {
                switch (dir)
                {
                    case 0: MoveVertical(-1); break; // Up
                    case 1: MoveVertical(1); break;  // Down
                    case 2: MoveColumn(-1); break;   // Left
                    case 3: MoveColumn(1); break;    // Right
                }
            }

            // A clicks the selected button
            if (ControllerNav.ConfirmPressed())
            {
                ClickSelected();
            }
        }

        /// <summary>
        /// Draw the selection highlight. Called from Plugin.OnGUI.
        /// </summary>
        public static void Draw()
        {
            if (!_active || _columns.Count == 0)
                return;

            if (PauseMenu.IsOpen || DebugMenu.IsOpen || Plugin.GameMenuVisible ||
                Plugin.ConsoleVisible || Calibration.Active || DpadCalibration.Active)
                return;

            NavButton nav = GetSelected();
            if (nav == null || nav.Rect == null)
                return;

            Vector3[] corners = new Vector3[4];
            nav.Rect.GetWorldCorners(corners);

            Camera uiCamera = GetUICamera(nav.Rect);

            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);

            foreach (Vector3 corner in corners)
            {
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(uiCamera, corner);
                Vector2 guiPos = new Vector2(screen.x, Screen.height - screen.y);
                min = Vector2.Min(min, guiPos);
                max = Vector2.Max(max, guiPos);
            }

            Rect buttonRect = new Rect(min.x, min.y, max.x - min.x, max.y - min.y);

            buttonRect.x -= 4f;
            buttonRect.y -= 4f;
            buttonRect.width += 8f;
            buttonRect.height += 8f;

            // Animated highlight border
            float pulse = 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 6f);
            Color highlightColor = new Color(1f, 0.75f, 0.2f, pulse);
            Plugin.DrawBorder(buttonRect, highlightColor, 3);

            // Corner accents
            float cornerSize = 12f;
            GUI.color = highlightColor;
            GUI.DrawTexture(new Rect(buttonRect.x, buttonRect.y, cornerSize, 3f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(buttonRect.x, buttonRect.y, 3f, cornerSize), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(buttonRect.x + buttonRect.width - cornerSize, buttonRect.y, cornerSize, 3f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(buttonRect.x + buttonRect.width - 3f, buttonRect.y, 3f, cornerSize), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(buttonRect.x, buttonRect.y + buttonRect.height - 3f, cornerSize, 3f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(buttonRect.x, buttonRect.y + buttonRect.height - cornerSize, 3f, cornerSize), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(buttonRect.x + buttonRect.width - cornerSize, buttonRect.y + buttonRect.height - 3f, cornerSize, 3f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(buttonRect.x + buttonRect.width - 3f, buttonRect.y + buttonRect.height - cornerSize, 3f, cornerSize), Texture2D.whiteTexture);
            GUI.color = Color.white;

            // Navigation hints are shown in the top-right instruction box (Plugin.DrawStartMenuHints),
            // not below the selected button. The old per-button hint text was removed
            // per user request for a cleaner look.
        }

        private static NavButton GetSelected()
        {
            if (_currentColumn < 0 || _currentColumn >= _columns.Count)
                return null;
            var col = _columns[_currentColumn];
            if (_selectedInColumn < 0 || _selectedInColumn >= col.Count)
                return null;
            return col[_selectedInColumn];
        }

        private static void MoveVertical(int delta)
        {
            var col = _columns[_currentColumn];
            if (col.Count <= 1) return;
            _selectedInColumn = (_selectedInColumn + delta + col.Count) % col.Count;
        }

        private static void MoveColumn(int delta)
        {
            if (_columns.Count <= 1) return;

            int newCol = (_currentColumn + delta + _columns.Count) % _columns.Count;

            // Try to keep a similar vertical position in the new column
            float currentY = GetSelected()?.ScreenPos.y ?? 0f;
            var newColumnButtons = _columns[newCol];

            int bestIndex = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < newColumnButtons.Count; i++)
            {
                float dist = Mathf.Abs(newColumnButtons[i].ScreenPos.y - currentY);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestIndex = i;
                }
            }

            _currentColumn = newCol;
            _selectedInColumn = bestIndex;
        }

        private static Camera GetUICamera(RectTransform rect)
        {
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                if (canvas.renderMode == RenderMode.ScreenSpaceCamera)
                    return canvas.worldCamera;
                if (canvas.renderMode == RenderMode.WorldSpace)
                    return Camera.main;
            }
            return null; // ScreenSpaceOverlay
        }

        private static Vector2 GetScreenPosition(RectTransform rect)
        {
            return RectTransformUtility.WorldToScreenPoint(GetUICamera(rect), rect.position);
        }

        private static void EnsureInitialized()
        {
            if (_buttonType != null) return;

            _buttonType = CarReset.GetTypeByName("UnityEngine.UI.Button");

            if (_buttonType != null)
            {
                _interactableProp = _buttonType.GetProperty("interactable");
                // onClick is a PROPERTY (not a field) in UnityEngine.UI.Button
                _onClickProperty = _buttonType.GetProperty("onClick");
                if (_onClickProperty != null)
                {
                    Type eventType = _onClickProperty.PropertyType;
                    _invokeMethod = eventType.GetMethod("Invoke", Type.EmptyTypes);
                    Plugin.Log.LogInfo("StartMenuNavigator: onClick property found, Invoke method: " + (_invokeMethod != null));
                }
                else
                {
                    Plugin.Log.LogWarning("StartMenuNavigator: onClick property NOT found on Button type");
                }
            }
        }

        private static void ScanButtons()
        {
            EnsureInitialized();
            if (_buttonType == null) return;

            _columns.Clear();

            try
            {
                UnityEngine.Object[] allButtons = UnityEngine.Object.FindObjectsOfType(_buttonType);
                var found = new List<NavButton>();

                foreach (UnityEngine.Object obj in allButtons)
                {
                    Component button = obj as Component;
                    if (button == null) continue;
                    if (!button.gameObject.activeInHierarchy) continue;

                    bool interactable = true;
                    if (_interactableProp != null)
                    {
                        object val = _interactableProp.GetValue(button, null);
                        if (val is bool b) interactable = b;
                    }
                    if (!interactable) continue;

                    RectTransform rect = button.GetComponent<RectTransform>();
                    if (rect == null) continue;
                    if (rect.rect.width < 10f || rect.rect.height < 10f) continue;

                    found.Add(new NavButton
                    {
                        Button = button,
                        Rect = rect,
                        Label = GetButtonLabel(button),
                        ScreenPos = GetScreenPosition(rect)
                    });
                }

                if (found.Count == 0) return;

                // Group into columns by X proximity.
                // Sort all by X first, then cluster adjacent buttons.
                found.Sort((a, b) => a.ScreenPos.x.CompareTo(b.ScreenPos.x));

                List<NavButton> currentCol = new List<NavButton> { found[0] };
                for (int i = 1; i < found.Count; i++)
                {
                    float xDiff = Mathf.Abs(found[i].ScreenPos.x - currentCol[0].ScreenPos.x);
                    if (xDiff <= ColumnJoinDistance)
                    {
                        currentCol.Add(found[i]);
                    }
                    else
                    {
                        _columns.Add(currentCol);
                        currentCol = new List<NavButton> { found[i] };
                    }
                }
                _columns.Add(currentCol);

                // Sort each column top-to-bottom.
                // NOTE: Unity screen Y increases UPWARD (0=bottom), so we sort
                // DESCENDING to get topmost button first.
                foreach (var col in _columns)
                {
                    col.Sort((a, b) => b.ScreenPos.y.CompareTo(a.ScreenPos.y));
                }

                // Sort columns left-to-right
                _columns.Sort((a, b) => a[0].ScreenPos.x.CompareTo(b[0].ScreenPos.x));

                // Default selection: find the "Play" button and select it
                SelectDefaultButton();

                Plugin.Log.LogInfo("StartMenuNavigator: " + _columns.Count + " column(s), " +
                    found.Count + " buttons");
                for (int c = 0; c < _columns.Count; c++)
                {
                    string labels = "";
                    foreach (var b in _columns[c])
                        labels += "'" + b.Label + "' ";
                    Plugin.Log.LogInfo("  Col " + c + " (x~" + _columns[c][0].ScreenPos.x.ToString("0") + "): " + labels);
                }

                // Clamp selection state
                if (_currentColumn >= _columns.Count) _currentColumn = 0;
                if (_selectedInColumn >= _columns[_currentColumn].Count)
                    _selectedInColumn = 0;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("StartMenuNavigator: scan error: " + ex.Message);
            }
        }

        /// <summary>
        /// Sets the initial selection to the "Play" button if found.
        /// Called after each scan so the default is always Play on scene load.
        /// </summary>
        private static void SelectDefaultButton()
        {
            // Only auto-select on the first scan of a scene (when _selectedInColumn is 0
            // and _currentColumn is 0, i.e. fresh state). Don't override user navigation.
            if (_currentColumn != 0 || _selectedInColumn != 0)
                return;

            for (int c = 0; c < _columns.Count; c++)
            {
                var col = _columns[c];
                for (int i = 0; i < col.Count; i++)
                {
                    string label = col[i].Label ?? "";
                    if (label.Equals("Play", StringComparison.OrdinalIgnoreCase) ||
                        label.Equals("PLAY", StringComparison.OrdinalIgnoreCase) ||
                        label.Contains("Play") || label.Contains("PLAY"))
                    {
                        _currentColumn = c;
                        _selectedInColumn = i;
                        Plugin.Log.LogInfo("StartMenuNavigator: default selection -> '" + label + "' (col " + c + ", row " + i + ")");
                        return;
                    }
                }
            }
        }

        private static string GetButtonLabel(Component button)
        {
            try
            {
                Type textType = CarReset.GetTypeByName("UnityEngine.UI.Text");
                if (textType == null) return button.gameObject.name;

                Component text = button.GetComponentInChildren(textType) as Component;
                if (text == null) return button.gameObject.name;

                PropertyInfo textProp = textType.GetProperty("text");
                if (textProp != null)
                {
                    object val = textProp.GetValue(text, null);
                    if (val != null) return val.ToString();
                }
            }
            catch { }
            return button.gameObject.name;
        }

        private static void ClickSelected()
        {
            NavButton nav = GetSelected();
            if (nav == null || nav.Button == null) return;

            try
            {
                Plugin.Log.LogInfo("StartMenuNavigator: clicking '" + nav.Label + "'");

                if (_onClickProperty != null && _invokeMethod != null)
                {
                    object onClick = _onClickProperty.GetValue(nav.Button, null);
                    if (onClick != null)
                    {
                        _invokeMethod.Invoke(onClick, null);
                        Plugin.Log.LogInfo("StartMenuNavigator: onClick.Invoke() succeeded for '" + nav.Label + "'");
                        return;
                    }
                    Plugin.Log.LogWarning("StartMenuNavigator: onClick property returned null");
                }
                else
                {
                    Plugin.Log.LogWarning("StartMenuNavigator: onClick property or Invoke method not available");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("StartMenuNavigator: click failed: " + ex);
            }
        }

    }
}
