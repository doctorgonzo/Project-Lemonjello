# X-Wing Alliance on Mac — plan

## What "porting" can mean here

X-Wing Alliance (LucasArts, 1999) has never had its source code released. That rules out
a normal port, which means recompiling the game's code for macOS. The other options:

| Option | Effort | Verdict |
|---|---|---|
| Recompile from source | n/a | Not possible: the source isn't public |
| Decompile/reverse-engineer the 32-bit x86 exe into a native Mac build | Years of work, legally murky | Not worth it |
| Rebuild the game from scratch with its assets and look | Huge, and copies a commercial game | Off the table |
| **Run your own copy on macOS with a Windows compatibility layer (Wine/CrossOver)** | An afternoon | **Do this** |

Wine translates Windows API calls into macOS calls as the game runs, so the game plays
natively without a VM. On Apple Silicon, Rosetta 2 handles the x86 code.

## Requirements

- A legal copy of the game. The **GOG** version is easiest (an offline installer `.exe`,
  no DRM). The Steam version works too, but needs Steam for Windows inside Wine.
- macOS 13 or later. Intel or Apple Silicon (M1 or newer).
- Rosetta 2 on Apple Silicon: `softwareupdate --install-rosetta --agree-to-license`.
- Optional: a USB/Bluetooth joystick. Wine passes HID controllers through.

## Two paths

### Path A: CrossOver (paid, easiest)
1. Install CrossOver (14-day free trial) from codeweavers.com.
2. Install Software → Unlisted application → point it at the GOG installer `.exe`.
3. Pick a new Windows 10 bottle and let the installer run.
4. Launch `XWINGALLIANCE.EXE` from the bottle.

CodeWeavers' compatibility page for the game says it needs a manual install. That's the
"unlisted application" route above.

### Path B: free Wine, scripted (`mac/setup-xwa.sh`)
1. Install Homebrew, then the `wine-stable` cask.
2. Create a dedicated Wine prefix at `~/Games/xwa-prefix`.
3. Run the GOG installer inside that prefix.
4. Find the game exe and write a double-clickable launcher, `~/Games/X-Wing Alliance.command`.

## Tuning after the first launch
- **Graphics:** the original Direct3D path works through Wine's wined3d. If you get
  black screens or flicker, switch the in-game renderer to software or lower the resolution.
  The community DirectX 11 renderer (Jérémy Ansel's "XWA hooks" / effects package) also
  runs under Wine with DXMT or wined3d. Try it after the vanilla game works.
- **Mouse capture:** if the cursor escapes the window, use winecfg → Graphics → "Automatically
  capture the mouse in full-screen windows", or play in a virtual desktop.
- **Joystick:** check it shows up under `wine control` → Game Controllers.
- **Saves:** they stay in the game folder inside the prefix. Back up `drive_c/.../PILOT` files.

## Milestones
1. Installer runs in Wine. ✅ = the game files are in the prefix
2. Game boots to the concourse menu
3. A training mission plays at a steady frame rate with sound
4. Joystick and keyboard bindings work
5. Optional: upgraded renderer and hi-res mods

## Limits
- This was written on Windows and **has not been run on a Mac yet**.
  Expect to adjust things on the first try.
- Whisky, an older free front end, is no longer developed. Don't use it.
