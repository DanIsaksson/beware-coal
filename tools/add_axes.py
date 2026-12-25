#!/usr/bin/env python3
"""Add BEWARE_AXIS0..9 joystick axes to BEWARE v0.16's InputManager.

This is OPTIONAL and only needed for DirectInput (non-XInput) controllers
that need analog stick / trigger support in the QoL Suite.

XInput controllers (Xbox, 8BitDo in X-mode, etc.) and keyboard-only setups
do NOT need this patch.

Usage:
    python add_axes.py [path_to_beware_game_folder]

If no path is given, the script will attempt to auto-detect the game.

Requirements:
    pip install UnityPy

The script backs up the original globalgamemanagers file before modifying.
It is idempotent: running it multiple times is safe.
"""

import os
import shutil
import sys
import time

try:
    import UnityPy
except ImportError:
    print("ERROR: UnityPy not installed. Run: pip install UnityPy")
    sys.exit(1)

COUNT = 10


def find_game_dir():
    """Auto-detect the BEWARE game directory."""
    candidates = []
    for drive in "CDEFGH":
        candidates.append(f"{drive}:\\SteamLibrary\\steamapps\\common\\BEWARE")
        candidates.append(f"{drive}:\\Program Files (x86)\\Steam\\steamapps\\common\\BEWARE")
    for c in candidates:
        if os.path.isfile(os.path.join(c, "BEWAREv016.exe")):
            return c
    return None


def axis_entry(index):
    """Create a joystick axis entry matching Unity's InputManager format."""
    return {
        "m_Name": f"BEWARE_AXIS{index}",
        "descriptiveName": "",
        "descriptiveNegativeName": "",
        "negativeButton": "",
        "positiveButton": "",
        "altNegativeButton": "",
        "altPositiveButton": "",
        "gravity": 0.0,
        "dead": 0.0,
        "sensitivity": 1.0,
        "snap": False,
        "invert": False,
        "type": 2,       # 2 = joystick axis
        "axis": index,   # which joystick axis to read
        "joyNum": 0,     # 0 = all joysticks
    }


def modify(src, out_dir):
    """Read globalgamemanagers, add BEWARE_AXIS entries, write to out_dir."""
    env = UnityPy.load(src)
    manager = None
    for obj in env.objects:
        if obj.type.name == "InputManager":
            manager = obj
            break
    if manager is None:
        raise SystemExit("ERROR: InputManager not found in globalgamemanagers")

    tree = manager.read_typetree()
    axes = tree.get("m_Axes") or []
    # Strip any existing BEWARE_AXIS entries (idempotent)
    kept = [a for a in axes if not str(a.get("m_Name", "")).startswith("BEWARE_AXIS")]
    added = [axis_entry(i) for i in range(COUNT)]
    tree["m_Axes"] = kept + added
    manager.save_typetree(tree)

    os.makedirs(out_dir, exist_ok=True)
    env.save(pack="none", out_path=out_dir)

    saved = os.path.join(out_dir, "globalgamemanagers")
    if not os.path.isfile(saved):
        raise SystemExit(f"ERROR: UnityPy did not write {saved}")
    return saved, len(kept), len(added)


def verify(path):
    """Verify the patched file has exactly COUNT BEWARE_AXIS entries."""
    env = UnityPy.load(path)
    for obj in env.objects:
        if obj.type.name == "InputManager":
            tree = obj.read_typetree()
            names = [a.get("m_Name") for a in tree.get("m_Axes") or []]
            bew = [n for n in names if n and str(n).startswith("BEWARE_AXIS")]
            print(f"  Verified: {len(names)} total axes, {len(bew)} BEWARE_AXIS entries")
            return len(bew) == COUNT
    raise SystemExit("ERROR: verify failed - no InputManager found")


def main():
    # Determine game directory
    if len(sys.argv) > 1:
        game_dir = sys.argv[1]
    else:
        game_dir = find_game_dir()
        if game_dir is None:
            print("ERROR: Could not auto-detect BEWARE game folder.")
            print("Usage: python add_axes.py <path_to_game_folder>")
            sys.exit(1)

    game_dir = os.path.normpath(game_dir)
    exe_path = os.path.join(game_dir, "BEWAREv016.exe")
    if not os.path.isfile(exe_path):
        print(f"ERROR: BEWAREv016.exe not found in {game_dir}")
        sys.exit(1)

    # Find the data folder
    data_dir = None
    for name in ("BEWAREv016_Data", "BEWARE_Data"):
        candidate = os.path.join(game_dir, name)
        if os.path.isdir(candidate):
            data_dir = candidate
            break
    if data_dir is None:
        print(f"ERROR: Game data folder not found in {game_dir}")
        sys.exit(1)

    source = os.path.join(data_dir, "globalgamemanagers")
    if not os.path.isfile(source):
        print(f"ERROR: globalgamemanagers not found at {source}")
        sys.exit(1)

    print(f"Game directory: {game_dir}")
    print(f"Data folder:    {data_dir}")
    print()

    # Backup directory (inside the game folder, in a QoL subfolder)
    backup_dir = os.path.join(game_dir, "BepInEx", "config", "BewareQoL", "backups")
    os.makedirs(backup_dir, exist_ok=True)

    # Backup original if not already backed up
    backup_original = os.path.join(backup_dir, "globalgamemanagers.original")
    if not os.path.isfile(backup_original):
        shutil.copy2(source, backup_original)
        print(f"Backed up original to: {backup_original}")
    else:
        print(f"Original backup already exists: {backup_original}")

    # Check if already patched
    if verify(source):
        print("BEWARE_AXIS entries already present. No changes needed.")
        return

    # Stage the modified file
    import tempfile
    stage_dir = tempfile.mkdtemp(prefix="beware_axes_")
    try:
        saved, kept, added = modify(source, stage_dir)
        print(f"  Kept {kept} existing axes, added {added} BEWARE_AXIS entries")

        if not verify(saved):
            raise SystemExit("ERROR: Staged file verification failed")

        # Timestamped backup before applying
        stamp = time.strftime("%Y%m%d-%H%M%S")
        backup = os.path.join(backup_dir, f"globalgamemanagers.{stamp}.bak")
        shutil.copy2(source, backup)
        print(f"  Backup saved to: {backup}")

        # Apply
        shutil.copy2(saved, source)
        print()

        if verify(source):
            print("SUCCESS: BEWARE_AXIS0..9 added to InputManager.")
            print("DirectInput analog controls are now available.")
        else:
            raise SystemExit("ERROR: Applied file verification failed")
    finally:
        shutil.rmtree(stage_dir, ignore_errors=True)


if __name__ == "__main__":
    main()
