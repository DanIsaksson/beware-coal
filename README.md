# BEWARE QoL Suite

A fan-made quality-of-life mod for **BEWARE v0.16** that adds full controller
support, a better pause menu, free camera, car recovery tools, and more.

Made with [BepInEx](https://github.com/BepInEx/BepInEx). Your save files are
never touched, and uninstalling restores the game to its original state.

---

## How to Install

### Step 1: Download

Download the latest release ZIP from the
[Releases page](../../releases) and extract it to any folder.

### Step 2: Find your BEWARE game folder

This is the folder that contains `BEWAREv016.exe`. Common locations:

| Where you bought it | Typical path |
|---|---|
| Steam (default) | `C:\Program Files (x86)\Steam\steamapps\common\BEWARE` |
| Steam (other drive) | `D:\SteamLibrary\steamapps\common\BEWARE` |

**Easy way to find it:** In Steam, right-click BEWARE → **Manage** →
**Browse local files**. The folder that opens is your game folder.

### Step 3: Copy the files

Open the extracted release folder. You'll see a folder called **`payload`**.

**Copy everything inside `payload` into your BEWARE game folder.**

When done, your game folder should look like this:

```
BEWARE/
├── BEWAREv016.exe          ← your game (already there)
├── BEWAREv016_Data/        ← your game data (already there)
├── winhttp.dll             ← new (from payload)
├── doorstop_config.ini     ← new (from payload)
├── .doorstop_version       ← new (from payload)
├── changelog.txt           ← new (from payload)
└── BepInEx/                ← new (from payload)
    ├── core/
    └── plugins/
        └── BewareQoL/
            └── BewareQoL.dll
```

### Step 4: Play!

Launch BEWARE. The mod loads automatically. You'll see new options in the
pause menu and can use your controller right away.

---

## How to Uninstall

Delete these from your BEWARE game folder:

- `winhttp.dll`
- `doorstop_config.ini`
- `.doorstop_version`
- `changelog.txt`
- The entire `BepInEx` folder

The game returns to normal. Your saves are untouched.

---

## Controls

### Keyboard

| Key | What it does |
|-----|-------------|
| **P** | Pause menu |
| **F4** | Debug menu |
| **F3** | Developer console |
| **F1** | Debug overlay (FPS, speed, position) |
| **F** | Free camera on/off |
| **R** | Reset car to nearest road |
| **G** | Unstuck (moves car forward 10m) |
| **E** | Windshield wipers |
| **Q** | Headlights |
| **Escape** | Close any menu |
| **Enter** | Confirm in menus |
| **Arrow keys** | Navigate menus |

### Controller (Xbox / 8BitDo X-mode / compatible)

| Button | What it does |
|--------|-------------|
| **Start** | Pause menu |
| **Back / Select** | Debug menu |
| **A** | Confirm / select |
| **B** | Back / cancel |
| **D-pad** | Navigate menus |
| **D-pad Up** | Reset car to road |
| **D-pad Down** | Unstuck |
| **Left stick** | Steering / menu navigation |
| **Right stick** | Camera look / menu scrolling |
| **L2 / R2** | Brake / accelerate |
| **RB** | Windshield wipers |
| **L3** (stick click) | Headlights |

### Free Camera controls

Press **F** (keyboard) or use the Debug menu to toggle free camera.

| Input | What it does |
|-------|-------------|
| Left stick | Move / strafe |
| Right stick | Look around |
| LB / RB | Lower / raise altitude |
| L2 / R2 | Slower / faster movement |

---

## The Pause Menu

Press **P** or **Start** to open it. Navigate with arrow keys / D-pad,
adjust settings with left/right, and press **Enter** / **A** to select.

**Important:** Changes are saved when you click the **APPLY** button at the
bottom of the menu. If you close the menu without clicking Apply, your
changes are discarded.

### Sections

- **Display** — Fullscreen/windowed, resolution scale, VSync
- **Graphics** — Shadows, shadow distance, motion blur, textures
- **Audio** — Music volume
- **Controls** — View and change your key/button bindings
- **Driving** — Steering assist, transmission, suspension
- **AI Traffic** — Traffic behavior settings
- **World** — Day/night speed
- **Game** — Quit to desktop
- **Mods** — Toggle the wiper control override

### Changing your controls

1. Open **Pause Menu → Controls**
2. Select the action you want to change
3. Press the new key or button you want to use
4. Press **X** (controller) to clear a binding

---

## Troubleshooting

### "The mod doesn't seem to be working"

Check that these files exist in your game folder:
- `winhttp.dll`
- `BepInEx/plugins/BewareQoL/BewareQoL.dll`

If they're there, look for a file called `BepInEx/LogOutput.log` — it
contains diagnostic information.

### "My controller isn't detected"

- **Xbox / 8BitDo in X-mode**: Make sure it's connected *before* launching
  the game. For 8BitDo, hold the mode button until the light shows the
  X-input pattern.
- **Other controllers**: See [TECHNICAL.md](TECHNICAL.md) for optional
  DirectInput support.

### "The wipers act strange"

The game has a built-in auto-wiper that sweeps once every 20 seconds — this
is normal. The mod's wiper button (RB) can be toggled in
**Pause Menu → Mods** if you prefer the game's original E-key behavior.

### "My settings aren't saving"

Remember to click the **APPLY** button at the bottom of the pause menu
before closing it.

---

## Want to know more?

See **[TECHNICAL.md](TECHNICAL.md)** for:
- Building from source
- Configuration file reference
- DirectInput controller setup
- How the mod works under the hood

---

## Credits

- **BEWARE** by [Ondrej Svadlena](https://twitter.com/Ondrej_Svadlena) —
  [support the developer on Patreon](https://patreon.com/ondrejsvadlena)
- **BepInEx** — the mod loading framework that makes this possible

*This project is not affiliated with or endorsed by the developer of BEWARE.*
