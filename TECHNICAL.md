# Technical Documentation

Detailed information for users who want to understand, configure, or
contribute to the BEWARE QoL Suite.

---

## Architecture

The mod is a **BepInEx 5 plugin** (targeting .NET Framework 4.7.2) that runs
alongside the game without modifying any game assemblies. It uses:

- **Harmony 2** for runtime IL patching (method detours and transpilers)
- **Unity IMGUI** for all custom UI (pause menu, debug menu, console)
- **XInput 1.4** (P/Invoke) for direct controller reads, bypassing Unity's
  Input Manager for reliability

### Project structure

```
src/
├── Plugin.cs              # Entry point, config, update loop, OnGUI dispatch
├── Patches.cs             # Harmony patches (MouseLooker, VPStandardInput)
├── XInputGamepad.cs       # XInput P/Invoke wrapper
├── ControllerNav.cs       # Menu navigation (D-pad, stick, buttons)
├── ControlBindings.cs     # Rebinding system with config persistence
├── PauseMenu.cs           # Pause menu UI and logic
├── DebugMenu.cs           # Debug menu UI and logic
├── ConsoleWindow.cs       # Developer console
├── GameMenu.cs            # Field Kit menu
├── StartMenuNavigator.cs  # Main menu controller navigation
├── FreeCamera.cs          # Free camera implementation
├── CarReset.cs            # Reset to road / unstuck logic
├── RoadNetwork.cs         # Road network caching (A* + EasyRoads)
├── WiperControl.cs        # Wiper override (transpiler-based)
├── SteeringInput.cs       # Steering input (XInput + calibrated axis)
├── TriggerInput.cs        # Trigger throttle (XInput + calibrated axes)
├── DpadInput.cs           # D-pad state (XInput + calibrated)
├── Calibration.cs         # F10 trigger calibration wizard
├── DpadCalibration.cs     # F11 D-pad calibration wizard
├── GamePauseManager.cs    # Disables original pause menu, manages cursor
├── RetroFilter.cs         # CRT post-processing effect
├── ButtonIcons.cs         # Procedural controller button graphics
└── DebugOverlay.cs        # F1 telemetry overlay
```

---

## Building from Source

### Prerequisites

- [.NET SDK](https://dotnet.microsoft.com/download) (6.0 or later)
- BEWARE v0.16 installed
- BepInEx 5.4.23.2 installed in the game folder (run the game once after
  copying `payload/` to generate the `BepInEx/core/` folder)

### Build

Set the `BEWARE_DIR` environment variable to your game folder, then:

```bash
# Windows (Command Prompt)
set BEWARE_DIR=C:\Program Files (x86)\Steam\steamapps\common\BEWARE
cd src
dotnet build -c Release

# Git Bash / Linux
export BEWARE_DIR="/c/Program Files (x86)/Steam/steamapps/common/BEWARE"
cd src
dotnet build -c Release
```

The compiled DLL will be at `src/bin/Release/BewareQoL.dll`. Copy it to
`BepInEx/plugins/BewareQoL/` in your game folder.

### References

The csproj references these assemblies from your game installation:
- `BEWAREv016_Data/Managed/*.dll` (UnityEngine modules, Assembly-CSharp,
  VehiclePhysics, EasyRoads3Dv3, AstarPathfindingProject)
- `BepInEx/core/BepInEx.dll` and `0Harmony.dll`

---

## Configuration

After first launch, the config file is created at:
```
BepInEx/config/local.beware.qol.cfg
```

### Sections

| Section | Description |
|---------|-------------|
| `[Bindings]` | Per-action, per-device key/button bindings |
| `[Camera]` | Auto-recenter toggle |
| `[CarReset]` | Reset distance, height offset |
| `[Controller]` | DirectInput button indices, stick threshold |
| `[Dpad]` | Calibrated D-pad axis/button mappings |
| `[Hotkeys]` | F-key overrides, start menu hints toggle |
| `[Steering]` | Steering source, axis, deadzone, invert |
| `[Throttle]` | Trigger source, axes, deadzone |
| `[Unstuck]` | Unstuck distance, keyboard key |
| `[Wipers]` | Wiper override toggle, button bindings |

### Binding format

Each action has three binding slots:
- `ActionName_Keyboard` — Unity `KeyCode` name (e.g., `P`, `F4`, `Return`)
- `ActionName_XInput` — XInput button bitmask (e.g., `16` = Start, `4096` = A)
- `ActionName_DirectInput` — DirectInput button index (0-19)

XInput button masks:

| Mask | Button | Mask | Button |
|------|--------|------|--------|
| 0x0001 | D-pad Up | 0x0100 | LB |
| 0x0002 | D-pad Down | 0x0200 | RB |
| 0x0004 | D-pad Left | 0x1000 | A |
| 0x0008 | D-pad Right | 0x2000 | B |
| 0x0010 | Start | 0x4000 | X |
| 0x0020 | Back | 0x8000 | Y |
| 0x0040 | L3 | | |
| 0x0080 | R3 | | |

---

## DirectInput Controller Support (Optional)

XInput controllers and keyboard work without any game file modifications.
DirectInput controllers (older pads, some third-party controllers in D-mode)
need additional joystick axes registered in the game's InputManager for
analog stick and trigger support.

### Applying the patch

```bash
pip install UnityPy
python tools/add_axes.py [path_to_game_folder]
```

The script:
1. Auto-detects the game folder (or accepts a path argument)
2. Backs up the original `globalgamemanagers` file
3. Adds `BEWARE_AXIS0` through `BEWARE_AXIS9` as joystick axis entries
4. Verifies the patch was applied correctly

The patch is **idempotent** — running it multiple times is safe. Backups are
stored in `BepInEx/config/BewareQoL/backups/`.

### After patching

Use the in-game calibration wizards:
- **F10** — Trigger calibration (L2/R2 analog axes)
- **F11** — D-pad calibration (identifies D-pad buttons or axes)

---

## How It Works

### Input reading

The mod reads controller input through three layers:

1. **XInput direct reads** (preferred) — P/Invoke to `xinput1_4.dll`,
   bypassing Unity's Input Manager entirely. Most reliable, zero latency.
2. **Calibrated Unity axes** (fallback) — For DirectInput controllers after
   running the axes patch and calibration wizards.
3. **Unity Input Manager** (vanilla fallback) — The game's default axes.

### Wiper control

The game's `CarLights.Update` method checks `Input.GetButtonDown("Wipers")`
and `Input.GetButtonDown("jWipers")`. A Harmony **transpiler** redirects
these calls to `WiperControl.GameGetButtonDown()`, which checks the
`OverrideEnabled` config at runtime:

- **Override ON**: Returns the mod's RB button state, blocks game input.
- **Override OFF**: Passes through to the real `Input.GetButtonDown`, so the
  game's native E-key and joystick controls work normally.

Only the `wenabled` field is toggled — the game handles all animation and
audio natively, preventing the audio glitches that direct animation
manipulation caused.

### Car reset / unstuck

Uses A* pathfinding (`AstarPath.active.GetNearest()`) to find the nearest
road node, then raycasts down to find the road surface. The car is placed
0.5m above the surface with its velocity zeroed.

Unstuck moves the car 10m ahead along the road direction, useful when pinned
by the enemy vehicle during chases.

### Menu rendering

All menus use Unity's immediate-mode GUI (IMGUI) with a custom scroll
implementation (replacing `GUI.BeginScrollView` to prevent unwanted
mouse-move scrolling). The CRT filter is drawn as overlay textures after
each menu renders.

---

## Logging

Log output goes to `BepInEx/LogOutput.log` in the game folder. The Unity
player log is at:
```
%USERPROFILE%\AppData\LocalLow\OndrejSvadlena\BEWAREv016\Player.log
```

Diagnostic logging (controller button presses, wiper state) is disabled by
default. Enable it in the config file if troubleshooting:
```ini
[Wipers]
DiagnosticLogging = true
```

---

## Known Limitations

- Only **BEWARE v0.16** is supported. Other versions will not work and may
  crash.
- The start menu navigation requires the scene name to match
  `StartScreenConcept_MOVIE_C07`.
- Free camera creates a new camera GameObject rather than hijacking the
  game's camera (the game's `MouseLooker` snaps the original camera back
  every frame).
- DirectInput analog support requires the optional axes patch and
  calibration.
