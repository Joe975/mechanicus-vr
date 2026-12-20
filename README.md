# Mechanicus VR

Play [Warhammer 40,000: Mechanicus](https://store.steampowered.com/app/673880/)
as a seated tabletop with a laser pointer in each hand. Battles use stereo
cameras. The Ark, tomb map, menus, dialogue and movies appear on a screen
in front of you.

**Unofficial, free, non-commercial fan mod.** No affiliation with or endorsement
by Bulwark Studios, Kasedo Games or Games Workshop. Single-player only.

**[Download the experimental Windows installer ZIP](https://github.com/Joe975/mechanicus-vr/releases/download/v0.0.1/MechanicusVR-0.0.1.zip)**
or see the [release notes and SHA-256](https://github.com/Joe975/mechanicus-vr/releases/tag/v0.0.1).
Use the installer ZIP, not the GitHub source archive.

## Before you start

- Windows 10 or 11 x64, Windows PowerShell 5.1, Steam and a local NTFS drive.
  The installer checks Steam build **14431362**. After a game update it
  refuses to start an incompatible copy. Check Releases for an update.
- Set SteamVR as your OpenXR runtime. The test system used a Valve Index,
  D3D11 and RTX 4090. Index and Quest Touch bindings are included. Quest,
  other graphics cards and other runtimes have not been verified.
- Allow about 250 MB free and extra space for save backups. The first
  install downloads a pinned copy of BepInEx from GitHub.
- **Early preview.** Automated hands completed the tutorial, The Killing Jar
  and Winds of Change using the VR input path. Eye pairs and SteamVR
  captures were checked along the way. The final installer has passed
  installation tests. It still needs a human playthrough from the ZIP.
  Late missions, controller feel and seated comfort remain unverified.
- Expect reprojection. Some busy deployment tests showed around 40 new
  frames per second on a 90 Hz headset. Long battles can use increasing
  memory. If the view is uncomfortable, stop and adjust your seat or setup.

## Install and play

1. Start Steam and SteamVR. Close the game. Extract the entire ZIP to a
   new folder outside your Steam library.
2. Double-click **MechanicusVR.cmd** as your normal user. The download is
   unsigned. Windows SmartScreen or antivirus software may flag it. Check
   the release hash and source before deciding whether to run it.
3. Check the Steam folder. Use **Change** if necessary. Choose **Install**.
   The launcher creates a private copy in
   `%LOCALAPPDATA%\MechanicusVR\player\game` linked to the game's data.
   Your Steam installation stays unmodified. The installer downloads
   BepInEx 5.4.23.2 and checks its SHA-256.
4. Choose your seated view and turning mode. Click **Play in VR**.
   The launcher starts the private executable directly. Windows Firewall
   may ask about that copy. Keep the 1280 by 720 game window in front
   and leave the launcher running until you exit.
5. Sit facing the table. Hold **B or Y** for a second to recenter.
   Click the **left stick** at the main or pause menu for a controls card.

VR and flat play share your campaign. Back up your own saves. The launcher
also copies existing saves to `player\backups` before first play with this
version. It restores the previous display options on exit. After a forced
shutdown reopen the launcher with the game closed for recovery.

## Controls

| Action | Controller |
| --- | --- |
| Select or drag | Aim either laser and pull or hold the trigger |
| Back or recenter | Tap B/Y or hold it for one second |
| Move a screen or the table | Grip with one hand and move it |
| Scale or rotate | Spread two gripped hands or twist to turn the table |
| Move around the battlefield | Left stick to travel, right stick to turn or change height |
| Scroll a list | Point at it and move the right stick vertically |
| Confirm a pending order | Aim at its check mark and use the trigger or A/X |
| End turn | Hold the End Turn button for 0.75 seconds |
| Tactical overview | Click the right stick in battle |
| Clear a covered target | Click the left stick in battle to hide the HUD for one action |
| Save or rename | Select the name field and use the laser keyboard |

If you start inside scenery, hold B/Y to recenter and push the right
stick up. Try **Raised** at the next launch to clear the deployment bar.
Walls can still hide targets. Pan or use the tactical overview if your
laser cannot reach a tile. The HUD can overlap the board. A visible
button on the desktop can take priority over a floor tile.

## Update, uninstall and report issues

Extract each new ZIP into a new folder. Run the new launcher and click
**Update**. Use **Custom** to keep hand-edited seat and HUD values in
`game\BepInEx\config\local.mechanicus-vr.cfg`. The selected turning
mode and safety settings take priority. Start normally through Steam
to play flat. **Uninstall** removes the owned VR files and data link.
Settings, backups, logs, downloaded loader and unrecognised files stay
under `%LOCALAPPDATA%\MechanicusVR\player`.

Use **Save report** after exiting and [open an issue](https://github.com/Joe975/mechanicus-vr/issues).
Review logs for personal details before sharing. The launcher never
uploads reports. Include your headset, GPU, game build and the last
action you took.

## Build from source

Use a .NET SDK supporting net35 reference assemblies, .NET 7 runtime for
the xUnit tests and Windows PowerShell. Supply your own installed game.
From PowerShell at the repository root run the following, replacing the path.

```powershell
.\scripts\build.ps1 -GameDir 'D:\SteamLibrary\steamapps\common\Mechanicus'
```

This verifies the game files, fetches BepInEx, builds the plugin and
runs the core and installer checks. The ZIP goes under `build`. No game
data or Unity assemblies are distributed. See [LICENSE](LICENSE) and
[third-party notices](player/THIRD_PARTY_NOTICES.txt).
