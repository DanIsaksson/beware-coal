using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Developer console window. Toggle with hotkey (default F3).
    /// - Type commands and press Enter to execute
    /// - "?" button shows available commands
    /// - Mouse cursor is visible while open
    /// - Clicking on game objects (outside the window) copies their name to clipboard
    /// </summary>
    internal static class ConsoleWindow
    {
        private static string _input = string.Empty;
        private static readonly List<string> _history = new List<string>();
        private static readonly List<string> _output = new List<string>();
        private static Vector2 _scrollPos;
        private static Vector2 _cmdScrollPos;
        private static bool _showCommands;
        private static bool _pickMode;
        private static bool _pickExternalOnly; // Skip player car colliders when picking
        private static string _pickedObject = string.Empty;
        private static float _pickedUntil;
        private static int _historyIndex = -1;

        // Drag state
        private static Vector2 _windowPos = new Vector2(-1f, -1f); // -1 = uninitialized
        private static bool _isDragging;
        private static Vector2 _dragOffset;
        private const float WindowWidth = 640f;
        private const float WindowHeight = 380f;
        private const float TitleBarHeight = 30f;

        private static GUIStyle _inputStyle;
        private static GUIStyle _outputStyle;
        private static GUIStyle _buttonStyle;
        private static GUIStyle _titleStyle;
        private static GUIStyle _cmdStyle;

        private const int MaxOutputLines = 200;
        private const int MaxHistory = 50;

        // Command registry: name -> (description, handler)
        private static readonly Dictionary<string, CommandInfo> _commands = new Dictionary<string, CommandInfo>
        {
            { "help",     new CommandInfo("Show this command list", CmdHelp) },
            { "clear",    new CommandInfo("Clear console output", CmdClear) },
            { "tp",       new CommandInfo("tp <x> <y> <z> [heading] - teleport car", CmdTeleport) },
            { "tpn",      new CommandInfo("tpn - teleport to nearest road", CmdTeleportNearest) },
            { "unstuck",  new CommandInfo("unstuck - move 10m ahead along road (escape chase)", CmdUnstuck) },
            { "pos",      new CommandInfo("pos - show car position", CmdPos) },
            { "setpos",   new CommandInfo("setpos - copy car position to input as tp command", CmdSetPos) },
            { "speed",    new CommandInfo("speed - show car speed/RPM/gear", CmdSpeed) },
            { "freecam",  new CommandInfo("freecam [on|off] - toggle free camera", CmdFreecam) },
            { "pref",     new CommandInfo("pref <key> [value] - get/set PlayerPrefs int", CmdPref) },
            { "preff",    new CommandInfo("preff <key> [value] - get/set PlayerPrefs float", CmdPrefFloat) },
            { "prefs",    new CommandInfo("prefs - list known save flags", CmdPrefs) },
            { "unlock",   new CommandInfo("unlock - unlock all progress flags", CmdUnlock) },
            { "wipe",     new CommandInfo("wipe - delete all save data", CmdWipe) },
            { "roads",    new CommandInfo("roads - show road network info", CmdRoads) },
            { "rescan",   new CommandInfo("rescan - rescan road network", CmdRescan) },
            { "flip",     new CommandInfo("flip - flip car upright in place", CmdFlip) },
            { "repair",   new CommandInfo("repair - fully repair car damage", CmdRepair) },
            { "find",     new CommandInfo("find <text> - find objects by name, copy first to clipboard", CmdFind) },
            { "pick",     new CommandInfo("pick - toggle click-to-pick object mode", CmdPick) },
            { "pext",     new CommandInfo("pext - toggle pick filter: skip car parts, pick external objects", CmdPickExternal) },
            { "time",     new CommandInfo("time - show game time / Time.timeScale", CmdTime) },
            { "scene",    new CommandInfo("scene - show current scene name", CmdScene) },
            { "axes",     new CommandInfo("axes - dump input axis values", CmdAxes) },
            { "quit",     new CommandInfo("quit - exit game", CmdQuit) },
        };

        private class CommandInfo
        {
            public string Description;
            public Action<string[]> Handler;

            public CommandInfo(string desc, Action<string[]> handler)
            {
                Description = desc;
                Handler = handler;
            }
        }

        public static void OnOpen()
        {
            _input = string.Empty;
            _showCommands = false;
            _pickMode = false;
            WriteLine("Console ready. Type 'help' or click [?] for commands.");
        }

        public static void OnClose()
        {
            _pickMode = false;
        }

        public static void Draw()
        {
            EnsureStyles();

            float w = WindowWidth;
            float h = WindowHeight;

            // Initialize window position on first draw
            if (_windowPos.x < 0f)
            {
                _windowPos = new Vector2(
                    (Screen.width - w) * 0.5f,
                    Screen.height - h - 120f);
            }

            // Clamp window to stay on screen
            _windowPos.x = Mathf.Clamp(_windowPos.x, 0f, Screen.width - w);
            _windowPos.y = Mathf.Clamp(_windowPos.y, 0f, Screen.height - h);

            Rect box = new Rect(_windowPos.x, _windowPos.y, w, h);
            Rect titleBarRect = new Rect(box.x, box.y, box.width, TitleBarHeight);

            // --- Pick mode check BEFORE RetroFilter.Begin() ---
            // RetroFilter may modify GUI.matrix which shifts the coordinate space.
            // Event.current.mousePosition is always in raw GUI space, so we must
            // do the exclusion check before any matrix transformation is applied.
            if (_pickMode && !_isDragging &&
                Event.current.type == EventType.MouseDown && Event.current.button == 0)
            {
                Vector2 mousePos = Event.current.mousePosition;
                Rect pickExclusion = new Rect(
                    box.x - 40f, box.y - 40f,
                    box.width + 80f, box.height + 80f);

                if (_showCommands)
                {
                    Rect cmdRect = GetCommandListRect(box);
                    pickExclusion = Rect.MinMaxRect(
                        Mathf.Min(pickExclusion.xMin, cmdRect.xMin - 20f),
                        Mathf.Min(pickExclusion.yMin, cmdRect.yMin - 20f),
                        Mathf.Max(pickExclusion.xMax, cmdRect.xMax + 20f),
                        Mathf.Max(pickExclusion.yMax, cmdRect.yMax + 20f));
                }

                if (!pickExclusion.Contains(mousePos))
                {
                    PickObjectAtMouse();
                    Event.current.Use();
                }
            }

            // --- Drag handling ---
            HandleDrag(box, titleBarRect);

            // Recalculate box after potential drag
            box = new Rect(_windowPos.x, _windowPos.y, w, h);
            titleBarRect = new Rect(box.x, box.y, box.width, TitleBarHeight);

            RetroFilter.Begin();

            // Background with retro styling
            RetroFilter.DrawPanel(box, new Color(0.3f, 0.8f, 0.8f, 0.9f), 2f);

            // Title bar
            GUI.color = new Color(0.08f, 0.12f, 0.14f, 1f);
            GUI.DrawTexture(titleBarRect, Texture2D.whiteTexture);
            GUI.color = Color.white;

            GUI.Label(new Rect(box.x + 10f, box.y + 4f, 300f, 24f),
                "DEV CONSOLE" + (_pickMode ? (_pickExternalOnly ? "  [PICK: EXT]" : "  [PICK: ALL]") : "") + (_isDragging ? "  [DRAGGING]" : ""), _titleStyle);

            // Command list button
            if (GUI.Button(new Rect(box.x + box.width - 172f, box.y + 4f, 40f, 22f), "[?]", _buttonStyle))
            {
                _showCommands = !_showCommands;
            }

            // Pick mode button
            Color oldColor = GUI.color;
            if (_pickMode)
                GUI.color = new Color(0.3f, 1f, 0.3f);
            if (GUI.Button(new Rect(box.x + box.width - 128f, box.y + 4f, 48f, 22f), "[pick]", _buttonStyle))
            {
                _pickMode = !_pickMode;
                WriteLine(_pickMode
                    ? ("Pick mode ON (" + (_pickExternalOnly ? "external only — car parts skipped" : "all objects") + ") - click any object to copy its name")
                    : "Pick mode OFF");
            }
            GUI.color = oldColor;

            // External-only toggle (only meaningful when pick mode is on)
            if (_pickExternalOnly)
                GUI.color = new Color(1f, 0.8f, 0.3f);
            if (GUI.Button(new Rect(box.x + box.width - 76f, box.y + 4f, 44f, 22f), "[ext]", _buttonStyle))
            {
                _pickExternalOnly = !_pickExternalOnly;
                WriteLine("Pick filter: " + (_pickExternalOnly
                    ? "EXTERNAL ONLY - car parts are skipped, picks object behind the car"
                    : "ALL OBJECTS - closest collider wins (usually the car)"));
            }
            GUI.color = oldColor;

            // Close button — positioned after ext button with clear gap
            Rect closeRect = new Rect(box.x + box.width - 28f, box.y + 2f, 24f, 26f);
            if (GUI.Button(closeRect, "X", _buttonStyle))
            {
                Plugin.ConsoleVisible = false;
                OnClose();
                return;
            }

            // Command list panel
            if (_showCommands)
            {
                DrawCommandList(box);
            }

            // Output area
            Rect outputRect = new Rect(box.x + 8f, box.y + 36f, box.width - 16f, box.height - 80f);
            GUI.BeginGroup(outputRect);
            _scrollPos = GUI.BeginScrollView(
                new Rect(0, 0, outputRect.width, outputRect.height),
                _scrollPos,
                new Rect(0, 0, outputRect.width - 20f, _output.Count * 20f));

            for (int i = 0; i < _output.Count; i++)
            {
                GUI.Label(new Rect(0, i * 20f, outputRect.width - 20f, 20f), _output[i], _outputStyle);
            }

            GUI.EndScrollView();
            GUI.EndGroup();

            // Scroll to bottom if new content
            if (Event.current.type == EventType.Repaint && _output.Count > 0)
            {
                _scrollPos.y = float.MaxValue;
            }

            // Input field
            Rect inputRect = new Rect(box.x + 8f, box.y + box.height - 36f, box.width - 90f, 28f);
            GUI.SetNextControlName("console_input");
            _input = GUI.TextField(inputRect, _input, _inputStyle);

            // Enter key handling
            if (Event.current.type == EventType.KeyDown)
            {
                if (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)
                {
                    ExecuteCommand(_input);
                    _input = string.Empty;
                    Event.current.Use();
                }
                else if (Event.current.keyCode == KeyCode.UpArrow)
                {
                    NavigateHistory(-1);
                    Event.current.Use();
                }
                else if (Event.current.keyCode == KeyCode.DownArrow)
                {
                    NavigateHistory(1);
                    Event.current.Use();
                }
                else if (Event.current.keyCode == KeyCode.Escape)
                {
                    Plugin.ConsoleVisible = false;
                    OnClose();
                    Event.current.Use();
                }
            }

            // Run button
            if (GUI.Button(new Rect(box.x + box.width - 78f, box.y + box.height - 36f, 70f, 28f), "RUN", _buttonStyle))
            {
                ExecuteCommand(_input);
                _input = string.Empty;
            }

            // Picked object notification
            if (Time.unscaledTime < _pickedUntil)
            {
                Rect notifRect = new Rect(box.x, box.y - 30f, box.width, 26f);
                GUI.color = new Color(0f, 0.3f, 0f, 0.9f);
                GUI.DrawTexture(notifRect, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(notifRect.x + 8f, notifRect.y + 3f, notifRect.width - 16f, 22f),
                    "Copied to clipboard: " + _pickedObject, _outputStyle);
            }

            // Focus the input field (but not while dragging)
            if (Event.current.type == EventType.Repaint && !_isDragging)
            {
                GUI.FocusControl("console_input");
            }

            RetroFilter.End(box);
        }

        /// <summary>
        /// Handles window dragging via the title bar.
        /// </summary>
        private static void HandleDrag(Rect box, Rect titleBarRect)
        {
            Vector2 mousePos = Event.current.mousePosition;

            switch (Event.current.type)
            {
                case EventType.MouseDown:
                    if (Event.current.button == 0 && titleBarRect.Contains(mousePos))
                    {
                        // Don't start drag if clicking a button in the title bar
                        float buttonZoneX = box.x + box.width - 176f;
                        if (mousePos.x < buttonZoneX)
                        {
                            _isDragging = true;
                            _dragOffset = mousePos - new Vector2(box.x, box.y);
                            Event.current.Use();
                        }
                    }
                    break;

                case EventType.MouseDrag:
                    if (_isDragging)
                    {
                        _windowPos = mousePos - _dragOffset;
                        Event.current.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (_isDragging && Event.current.button == 0)
                    {
                        _isDragging = false;
                        Event.current.Use();
                    }
                    break;
            }
        }

        /// <summary>
        /// Calculates the command list panel rect, clamped to stay within the viewport.
        /// </summary>
        private static Rect GetCommandListRect(Rect box)
        {
            float listH = Mathf.Min(_commands.Count * 22f + 40f, 400f);
            float listW = 380f;

            // Try to position to the right of the console
            float x = box.x + box.width + 10f;
            float y = box.y;

            // If it would go off the right edge, position to the left instead
            if (x + listW > Screen.width - 10f)
                x = box.x - listW - 10f;

            // If it would go off the left edge, clamp to the left edge
            if (x < 10f)
                x = 10f;

            // Clamp vertical position
            if (y + listH > Screen.height - 10f)
                y = Screen.height - listH - 10f;
            if (y < 10f)
                y = 10f;

            // If the list is taller than the screen, shrink it
            if (listH > Screen.height - 20f)
                listH = Screen.height - 20f;

            return new Rect(x, y, listW, listH);
        }

        private static void DrawCommandList(Rect box)
        {
            Rect listRect = GetCommandListRect(box);

            GUI.color = new Color(0.06f, 0.08f, 0.1f, 0.98f);
            GUI.DrawTexture(listRect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            Plugin.DrawBorder(listRect, new Color(0.3f, 0.8f, 0.8f, 0.9f), 1);

            GUI.Label(new Rect(listRect.x + 10f, listRect.y + 6f, listRect.width - 20f, 24f),
                "AVAILABLE COMMANDS (click to insert)", _titleStyle);

            // Scrollable command list
            Rect scrollRect = new Rect(listRect.x + 4f, listRect.y + 34f, listRect.width - 8f, listRect.height - 40f);
            float contentHeight = _commands.Count * 22f + 10f;

            // Consume scroll wheel to prevent mouse hijacking
            if (Event.current.type == EventType.ScrollWheel && scrollRect.Contains(Event.current.mousePosition))
            {
                _cmdScrollPos.y += Event.current.delta.y * 20f;
                _cmdScrollPos.y = Mathf.Clamp(_cmdScrollPos.y, 0f, Mathf.Max(0f, contentHeight - scrollRect.height));
                Event.current.Use();
            }

            _cmdScrollPos = GUI.BeginScrollView(scrollRect, _cmdScrollPos,
                new Rect(0, 0, scrollRect.width - 20f, contentHeight), false, false);

            float y = 4f;
            foreach (var kvp in _commands)
            {
                // Command name button on the left (fixed width)
                Rect cmdRect = new Rect(0, y, 80f, 20f);
                if (GUI.Button(cmdRect, kvp.Key, _cmdStyle))
                {
                    _input = kvp.Key + " ";
                    GUI.FocusControl("console_input");
                }
                // Description label to the right of the button
                GUI.Label(new Rect(85f, y, scrollRect.width - 109f, 20f),
                    kvp.Value.Description, _outputStyle);
                y += 22f;
            }

            GUI.EndScrollView();
        }

        private static void PickObjectAtMouse()
        {
            try
            {
                Ray ray = Camera.main.ScreenPointToRay(new Vector3(Input.mousePosition.x, Input.mousePosition.y, 0f));

                // Find the player car root for filtering
                Transform carRoot = null;
                if (_pickExternalOnly)
                {
                    Rigidbody rb = CarReset.CarRigidbody;
                    if (rb != null)
                        carRoot = rb.transform.root;
                }

                GameObject go = null;

                if (carRoot != null)
                {
                    // External-only mode: raycast all, skip car hierarchy, pick closest non-car hit
                    RaycastHit[] hits = Physics.RaycastAll(ray, 5000f);
                    System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                    int skipped = 0;
                    foreach (RaycastHit hit in hits)
                    {
                        if (hit.collider == null) continue;
                        if (hit.collider.transform.IsChildOf(carRoot))
                        {
                            skipped++;
                            continue;
                        }
                        go = hit.collider.gameObject;
                        if (skipped > 0)
                            WriteLine("Pick: skipped " + skipped + " car part(s), selected external object");
                        break;
                    }
                    if (go == null && skipped > 0)
                    {
                        WriteLine("Pick: only car parts hit (" + skipped + "), no external object behind");
                        return;
                    }
                }
                else
                {
                    // Normal mode: single raycast, closest hit wins
                    RaycastHit hit;
                    if (Physics.Raycast(ray, out hit, 5000f))
                        go = hit.collider.gameObject;
                }

                if (go != null)
                {
                    string objectInfo = go.name;
                    Transform parent = go.transform.parent;
                    int depth = 0;
                    while (parent != null && depth < 5)
                    {
                        objectInfo = parent.name + "/" + objectInfo;
                        parent = parent.parent;
                        depth++;
                    }

                    // Copy to clipboard
                    GUIUtility.systemCopyBuffer = objectInfo;
                    _pickedObject = objectInfo;
                    _pickedUntil = Time.unscaledTime + 3f;
                    _input += objectInfo + " ";
                    WriteLine("Picked: " + objectInfo);
                    _pickMode = false;
                }
                else
                {
                    WriteLine("Pick: no object hit");
                }
            }
            catch (Exception ex)
            {
                WriteLine("Pick error: " + ex.Message);
            }
        }

        // --- Command execution ---

        private static void ExecuteCommand(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return;

            WriteLine("> " + input);
            AddHistory(input);

            string[] parts = input.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return;

            string cmd = parts[0].ToLowerInvariant();
            string[] args = new string[parts.Length - 1];
            Array.Copy(parts, 1, args, 0, args.Length);

            if (_commands.TryGetValue(cmd, out CommandInfo info))
            {
                try
                {
                    info.Handler(args);
                }
                catch (Exception ex)
                {
                    WriteLine("Error: " + ex.Message);
                }
            }
            else
            {
                WriteLine("Unknown command: '" + cmd + "'. Type 'help' for list.");
            }
        }

        private static void WriteLine(string line)
        {
            _output.Add(line);
            if (_output.Count > MaxOutputLines)
                _output.RemoveAt(0);
        }

        private static void AddHistory(string cmd)
        {
            _history.Add(cmd);
            if (_history.Count > MaxHistory)
                _history.RemoveAt(0);
            _historyIndex = _history.Count;
        }

        private static void NavigateHistory(int direction)
        {
            if (_history.Count == 0)
                return;

            _historyIndex = Mathf.Clamp(_historyIndex + direction, 0, _history.Count);
            if (_historyIndex >= 0 && _historyIndex < _history.Count)
                _input = _history[_historyIndex];
            else
                _input = string.Empty;
        }

        // --- Command handlers ---

        private static void CmdHelp(string[] args)
        {
            WriteLine("=== Available commands ===");
            foreach (var kvp in _commands)
            {
                WriteLine("  " + kvp.Key.PadRight(10) + " " + kvp.Value.Description);
            }
        }

        private static void CmdClear(string[] args)
        {
            _output.Clear();
        }

        private static void CmdTeleport(string[] args)
        {
            if (args.Length < 3)
            {
                WriteLine("Usage: tp <x> <y> <z> [heading]");
                return;
            }
            try
            {
                float x = float.Parse(args[0]);
                float y = float.Parse(args[1]);
                float z = float.Parse(args[2]);
                float heading = args.Length > 3 ? float.Parse(args[3]) : -1f;
                if (CarReset.TeleportCar(new Vector3(x, y, z), heading))
                    WriteLine("Teleported to " + x + ", " + y + ", " + z);
                else
                    WriteLine("Teleport failed: car not found");
            }
            catch
            {
                WriteLine("Invalid coordinates");
            }
        }

        private static void CmdTeleportNearest(string[] args)
        {
            CarReset.TryResetToNearestRoad();
            WriteLine(CarReset.LastStatus);
        }

        private static void CmdUnstuck(string[] args)
        {
            CarReset.TryUnstuck();
            WriteLine(CarReset.LastStatus);
        }

        private static void CmdPos(string[] args)
        {
            Rigidbody rb = CarReset.CarRigidbody;
            if (rb == null)
            {
                WriteLine("Car not found");
                return;
            }
            Vector3 pos = rb.position;
            WriteLine("Position: " + pos.x.ToString("0.0") + ", " + pos.y.ToString("0.0") + ", " + pos.z.ToString("0.0"));
            WriteLine("Heading: " + rb.transform.eulerAngles.y.ToString("0"));
        }

        private static void CmdSetPos(string[] args)
        {
            Rigidbody rb = CarReset.CarRigidbody;
            if (rb == null)
            {
                WriteLine("Car not found");
                return;
            }
            Vector3 pos = rb.position;
            _input = "tp " + pos.x.ToString("0.0") + " " + pos.y.ToString("0.0") + " " + pos.z.ToString("0.0");
            GUIUtility.systemCopyBuffer = _input;
            WriteLine("Copied: " + _input);
        }

        private static void CmdSpeed(string[] args)
        {
            Type t = GetTypeByName("GetCarData");
            if (t == null)
            {
                WriteLine("GetCarData type not found");
                return;
            }
            Component carData = UnityEngine.Object.FindObjectOfType(t) as Component;
            if (carData == null)
            {
                WriteLine("GetCarData component not found in scene");
                return;
            }
            try
            {
                var speedF = t.GetField("car_speed_kmh");
                var rpmF = t.GetField("car_rpm");
                var gearF = t.GetField("car_gear");
                float speed = speedF != null ? (float)speedF.GetValue(carData) : 0f;
                float rpm = rpmF != null ? (float)rpmF.GetValue(carData) : 0f;
                int gear = gearF != null ? (int)gearF.GetValue(carData) : 0;
                WriteLine("Speed: " + speed.ToString("0") + " km/h  RPM: " + rpm.ToString("0") + "  Gear: " + gear);
            }
            catch (Exception ex)
            {
                WriteLine("Error reading car data: " + ex.Message);
            }
        }

        private static void CmdFreecam(string[] args)
        {
            if (args.Length > 0)
            {
                string mode = args[0].ToLowerInvariant();
                if (mode == "on" && !FreeCamera.Active) FreeCamera.Enable();
                else if (mode == "off" && FreeCamera.Active) FreeCamera.Disable();
            }
            else
            {
                FreeCamera.Toggle();
            }
            WriteLine("Freecam: " + (FreeCamera.Active ? "ON" : "OFF"));
        }

        private static void CmdPref(string[] args)
        {
            if (args.Length < 1)
            {
                WriteLine("Usage: pref <key> [value]");
                return;
            }
            if (args.Length == 1)
            {
                WriteLine(args[0] + " = " + PlayerPrefs.GetInt(args[0], 0) + " (int, default 0)");
            }
            else
            {
                try
                {
                    int val = int.Parse(args[1]);
                    PlayerPrefs.SetInt(args[0], val);
                    PlayerPrefs.Save();
                    WriteLine("Set " + args[0] + " = " + val);
                }
                catch
                {
                    WriteLine("Invalid int value");
                }
            }
        }

        private static void CmdPrefFloat(string[] args)
        {
            if (args.Length < 1)
            {
                WriteLine("Usage: preff <key> [value]");
                return;
            }
            if (args.Length == 1)
            {
                WriteLine(args[0] + " = " + PlayerPrefs.GetFloat(args[0], 0f).ToString("0.00") + " (float)");
            }
            else
            {
                try
                {
                    float val = float.Parse(args[1]);
                    PlayerPrefs.SetFloat(args[0], val);
                    PlayerPrefs.Save();
                    WriteLine("Set " + args[0] + " = " + val);
                }
                catch
                {
                    WriteLine("Invalid float value");
                }
            }
        }

        private static void CmdPrefs(string[] args)
        {
            string[] known = { "PowerOn", "PowerOnB", "BabkaPhase", "GameTime", "UpgradeUnlocked", "EngineUpgraded" };
            WriteLine("=== Known save flags ===");
            foreach (string key in known)
            {
                if (PlayerPrefs.HasKey(key))
                {
                    WriteLine("  " + key + " = " + PlayerPrefs.GetInt(key, 0) + " (int)");
                }
                else
                {
                    WriteLine("  " + key + " = <not set>");
                }
            }
        }

        private static void CmdUnlock(string[] args)
        {
            PlayerPrefs.SetInt("PowerOn", 1);
            PlayerPrefs.SetInt("PowerOnB", 1);
            PlayerPrefs.SetInt("BabkaPhase", 3);
            PlayerPrefs.SetInt("UpgradeUnlocked", 1);
            PlayerPrefs.SetInt("EngineUpgraded", 1);
            PlayerPrefs.Save();
            WriteLine("All progress flags unlocked");
        }

        private static void CmdWipe(string[] args)
        {
            PlayerPrefs.DeleteKey("PowerOn");
            PlayerPrefs.DeleteKey("PowerOnB");
            PlayerPrefs.DeleteKey("BabkaPhase");
            PlayerPrefs.DeleteKey("GameTime");
            PlayerPrefs.DeleteKey("UpgradeUnlocked");
            PlayerPrefs.DeleteKey("EngineUpgraded");
            PlayerPrefs.Save();
            WriteLine("Save data wiped");
        }

        private static void CmdRoads(string[] args)
        {
            WriteLine("Road network points cached: " + RoadNetwork.PointCount);
            if (RoadNetwork.HasData)
            {
                Rigidbody rb = CarReset.CarRigidbody;
                if (rb != null)
                {
                    Vector3 nearest;
                    float dist;
                    if (RoadNetwork.TryGetNearestRoadPoint(rb.position, out nearest, out dist))
                    {
                        WriteLine("Nearest road: " + dist.ToString("0") + "m away at " +
                            nearest.x.ToString("0") + ", " + nearest.y.ToString("0") + ", " + nearest.z.ToString("0"));
                    }
                }
            }
        }

        private static void CmdRescan(string[] args)
        {
            RoadNetwork.Rescan();
            WriteLine("Rescanned: " + RoadNetwork.PointCount + " road points");
        }

        private static void CmdFlip(string[] args)
        {
            if (CarReset.FlipUpright())
                WriteLine(CarReset.LastStatus);
            else
                WriteLine("Car not found");
        }

        private static void CmdRepair(string[] args)
        {
            Type t = GetTypeByName("ImpactDeformable");
            if (t == null)
            {
                WriteLine("ImpactDeformable type not found");
                return;
            }
            UnityEngine.Object[] deformables = UnityEngine.Object.FindObjectsOfType(t);
            int repaired = 0;
            foreach (UnityEngine.Object obj in deformables)
            {
                try
                {
                    var repairMethod = t.GetMethod("Repair");
                    if (repairMethod != null)
                    {
                        repairMethod.Invoke(obj, new object[] { 1f });
                        repaired++;
                    }
                }
                catch { }
            }
            WriteLine("Repaired " + repaired + " deformable components");
        }

        private static void CmdFind(string[] args)
        {
            if (args.Length < 1)
            {
                WriteLine("Usage: find <text>");
                return;
            }
            string search = args[0].ToLowerInvariant();
            GameObject[] all = UnityEngine.Object.FindObjectsOfType<GameObject>();
            int count = 0;
            foreach (GameObject go in all)
            {
                if (go.name.ToLowerInvariant().Contains(search))
                {
                    WriteLine("  " + go.name + " (id: " + go.GetInstanceID() + ")");
                    if (count == 0)
                    {
                        GUIUtility.systemCopyBuffer = go.name;
                        WriteLine("  ^ copied first match to clipboard");
                    }
                    count++;
                    if (count >= 20)
                    {
                        WriteLine("  ... (truncated at 20 results)");
                        break;
                    }
                }
            }
            if (count == 0)
                WriteLine("No objects found matching '" + search + "'");
            else
                WriteLine(count + " result(s)");
        }

        private static void CmdPick(string[] args)
        {
            _pickMode = !_pickMode;
            WriteLine(_pickMode
                ? ("Pick mode ON (" + (_pickExternalOnly ? "external only" : "all objects") + ") - click any object to copy its name")
                : "Pick mode OFF");
        }

        private static void CmdPickExternal(string[] args)
        {
            _pickExternalOnly = !_pickExternalOnly;
            WriteLine("Pick filter: " + (_pickExternalOnly
                ? "EXTERNAL ONLY - car parts skipped, picks object behind the car"
                : "ALL OBJECTS - closest collider wins"));
        }

        private static void CmdTime(string[] args)
        {
            WriteLine("Time.time: " + Time.time.ToString("0.0"));
            WriteLine("Time.timeScale: " + Time.timeScale.ToString("0.00"));
            WriteLine("GameTime pref: " + PlayerPrefs.GetFloat("GameTime", 0f).ToString("0.0"));
        }

        private static void CmdScene(string[] args)
        {
            WriteLine("Active scene: " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
            WriteLine("Scene count: " + UnityEngine.SceneManagement.SceneManager.sceneCount);
        }

        private static void CmdAxes(string[] args)
        {
            try
            {
                WriteLine("Horizontal: " + Input.GetAxis("Horizontal").ToString("0.00"));
                WriteLine("Vertical: " + Input.GetAxis("Vertical").ToString("0.00"));
                WriteLine("Mouse X: " + Input.GetAxis("Mouse X").ToString("0.00"));
                WriteLine("Mouse Y: " + Input.GetAxis("Mouse Y").ToString("0.00"));
                for (int i = 0; i < 10; i++)
                {
                    try
                    {
                        WriteLine("BEWARE_AXIS" + i + ": " + Input.GetAxisRaw("BEWARE_AXIS" + i).ToString("0.000"));
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                WriteLine("Axis error: " + ex.Message);
            }
        }

        private static void CmdQuit(string[] args)
        {
            WriteLine("Quitting...");
            Application.Quit();
        }

        // --- Helpers ---

        private static Type GetTypeByName(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type t = assembly.GetType(name);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        private static void EnsureStyles()
        {
            if (_titleStyle == null)
            {
                _titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft
                };
                _titleStyle.normal.textColor = new Color(0.4f, 0.9f, 0.9f);
            }
            if (_outputStyle == null)
            {
                _outputStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    alignment = TextAnchor.UpperLeft,
                    wordWrap = false
                };
                _outputStyle.normal.textColor = new Color(0.7f, 0.9f, 0.7f);
            }
            if (_inputStyle == null)
            {
                _inputStyle = new GUIStyle(GUI.skin.textField)
                {
                    fontSize = 14,
                    alignment = TextAnchor.MiddleLeft
                };
                _inputStyle.normal.textColor = Color.white;
                _inputStyle.normal.background = MakeTex(new Color(0.02f, 0.02f, 0.03f, 1f));
                _inputStyle.focused.background = MakeTex(new Color(0.05f, 0.08f, 0.1f, 1f));
            }
            if (_buttonStyle == null)
            {
                _buttonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleCenter
                };
                _buttonStyle.normal.textColor = new Color(0.4f, 0.9f, 0.9f);
                _buttonStyle.normal.background = MakeTex(new Color(0.08f, 0.12f, 0.14f, 1f));
                _buttonStyle.hover.background = MakeTex(new Color(0.12f, 0.2f, 0.22f, 1f));
            }
            if (_cmdStyle == null)
            {
                _cmdStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(6, 2, 2, 2)
                };
                _cmdStyle.normal.textColor = new Color(1f, 0.85f, 0.4f);
                _cmdStyle.normal.background = MakeTex(new Color(0.08f, 0.1f, 0.12f, 1f));
                _cmdStyle.hover.background = MakeTex(new Color(0.15f, 0.2f, 0.22f, 1f));
                _cmdStyle.active.background = MakeTex(new Color(0.2f, 0.3f, 0.3f, 1f));
            }
        }

        private static Texture2D MakeTex(Color color)
        {
            Texture2D tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }
    }
}
