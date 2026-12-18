# Slime Rancher Multiplayer 0.9.30

See [0.9.30 release notes](Documentation/releases/v0.9.30.md) for the latest changes.

A network ranch preview for the original Slime Rancher. **F8** contains Ranch, Players, Chat and Settings pages. Supports full co-op playthrough from the Ranch to the Glass Desert: slimes, largos, breakable crates, toys, water, plort collectors/silos/feeders, gordos & keys, gates, pods, switches, puzzle slots, oases, map nodes, placed Slime Science gadgets, Slimepedia, and world progress.

## Changes in 0.9.29

- Fixed guest floating/flying up when vac-holding largos by disabling `SlimeHull` collision while pulling/holding/launching.
- Fixed throwing crates and largos with LMB by adding a post-launch re-grab cooldown and removing `MovePosition` interference in `GuestLargoGrip.Launch`.

## Changes in 0.9.28

- Restored the original 0.9.22 launcher look with in-game Slime Rancher icons while keeping all 0.9.23–0.9.27 fixes, the carrot-as-potato setting, manifest, and AssemblyInfo.

## Changes in 0.9.27

- Added a launcher Settings toggle to rename Carrots to Potato (`-srmp-potato`) without changing the icon.
- Added fallback material cleanup in `GuestWaterEffect.OnDestroy`.

## Changes in 0.9.26

- Hooked `SlimeGateActivator` so guests can unlock Slime Key Gates authoritatively through the host with proper key checks.
- Fixed linked ranch expansion doors (`linkedDoors`) and auto-closing purchase UIs after guest plot/door requests.

## Changes in 0.9.25

- Co-op Slime Key collection: when a guest walks up to a dropped Gordo `SlimeKey`, the host collects it for the team and syncs it immediately.
- Guest zone map node unlocks (`PlayerState.UnlockMap`) now sync authoritatively to the host and all players.
- Synchronized placed Slime Science gadgets (`AllGadgetSites`: teleporters, extractors, hydro turrets, warp depots, decorations).
- Two-way sync for corral Auto-Feeder speed (`SlimeFeeder`).

## Changes in 0.9.24

- Fixed extra Slime Key duplication (`SPARE_KEY` / guest local key) and added a host **Key & item duping: ON / OFF** toggle in **F8 → Settings**.
- Synchronized Plort Collectors, Silos, and Auto-Feeders (`LandPlotModel.siloAmmo`) with guest vacuum retrieval from collectors/silos.
- Fixed guest Pulse Wave (middle mouse button / `AirBurst`) using native `PhysicsUtil.SoftExplosionForce` and shared VFX.
- Added visible water stream & splash effects (`WaterSpray` + `GuestWaterEffect`) for both host and guest water shots.

## Changes in 0.9.23

- Fixed slime and vacuum delay by keeping unreliable `EntityFrame` packets under SteamNetworkingSockets' MTU, switching away from `NoDelay` drops, increasing snapshot cadence, adding instant local suction response, and keeping the host active in background.
- Full guest support for largos (native `Vacuumable.hold()` + zero-lag nozzle lock + LMB launch), breakable crates, slime toys, kookadoba balls, echoes, ornaments, fashions, and water/ancient water collection and spraying.
- Added world sync for treasure pods, switches, puzzle slots, oases, Slimepedia, world progress, vac air burst, and guest gate/pod/switch/plot actions.
- Replaced the embedded native C++ icon DLL (`LoadLibraryEx`/`%TEMP%`) with pure managed GDI+ icons, standard ZIP mod packaging, `AssemblyInfo`, and an `asInvoker` manifest to minimize VirusTotal/Windows Defender false positives.

## Changes in 0.9.16

Guest chickens retain their original skeleton. Host vacuum requests for ripe crops now persist between packets.

## Changes in 0.9.15

Open **F8 → Settings** for motion, connection stats and guest resync. The loss estimate uses gaps in recent player pose sequences. The host reports the highest peer latency. Between snapshots, only changed actors are sent. The host also supplies slime expressions, map unlocks, keys and weather timers. Select **Players → Invite a friend** in a lobby.

## Earlier changes

The map uses the same binding to open and close. F8 releases the gameplay cursor. World interaction prompts are hidden while menus are open. Remote slimes use game meshes where available, with a 3D placeholder for unsupported assets. New team awards refresh the open game achievements list and show an in-game toast.

The launcher checks GitHub at startup and verifies the download against the published size and SHA-256. To upgrade from 0.9.6, download the new Windows executable from the release page.

F8 and the launcher have a new layout. Opening regular menus should leave multiplayer time running. Characters remain in the world. Remote ranchers, slimes and birds have approximate collision shapes. The map shows teammate names on the main and desert maps.

The host keeps cells awake near guests within the same region set. Move into the same world to resume shared simulation after crossing between separate worlds. Both players can request personal upgrades from the shop. The host checks eligibility, cost and ownership. Newly earned in-game awards are shared through the ranch save. Steam achievements and partial counters remain personal.

After 1.25 seconds without a complete snapshot, the guest requests a reliable update. Newer movement samples still take priority. The host repeats the currency balance every five seconds.

Both players must use the same EXE. Protocol `srmp/14` requires the same version on both computers. F8 returns to Ranch after joining a lobby. Wait for **Join ranch**. If the panel keeps showing **Waiting for Steam**, check that the signed-in Steam account owns the game. Run the launcher and Steam under the same Windows account with matching permissions, then restart the game from the launcher.

## Install

1. Install the original Windows Steam game. Build `20421381` was used for development.
2. Each player opens the `0.9.30` version of `SlimeRancherMultiplayer-0.9.30.exe`. Press **Играть** in the Russian launcher. The launcher downloads SRML, creates a separate game copy, and uses `%LOCALAPPDATA%\SlimeRancherMultiplayer\multiplayer-profile` for mod saves.
3. First launch needs about 2 GB on the system drive. Use the same EXE for subsequent launches. Manual installation requires [SRML 0.2.1c](https://github.com/SlimeRancherModding/SRML/releases/tag/v0.2.1), the mod folder under `SRML/Mods`, and a separate profile path with `-srmp-profile`.

## Mods

The launcher downloads InfiniDrone and Steam Input Fix from GitHub with pinned SHA-256 checksums. Nexus listings open their author pages. Import only trusted standalone SRML DLLs with embedded modinfo.json, or ZIP files with one such DLL up to 64 MiB. Additional resources and dependencies are unsupported. Both players need the same enabled DLL files. The lobby compares a fingerprint of those files. Third-party simulations and configurations can still differ. Settings include a mode without extra mods. The Saves page backs up the multiplayer profile while the game is closed.

## Test with a friend

1. Open the modded installation in a Steam session. Press **F8** in the game.
2. Select **Friends**, set the player limit to `2`, and click **Create lobby**.
3. Click **Invite** and choose your friend in the overlay. Your friend can accept the invite or press **F8**, refresh the friends' lobbies, and select yours.
4. The host clicks **Start a new ranch** in the main menu. Use **Continue ranch** to reopen a previously saved network ranch.
5. The guest stays in the main menu and clicks **Join ranch** in **F8** once the host has loaded. Stay in the same area for the first check. Compare player movement and the positions of nearby chickens. Aim at an eligible chicken and hold the regular vacuum binding to pull it.

The host saves the ranch locally. The guest starts in a separate local scene and receives supported state from the host. Hold the default right mouse button to pull and collect, then use the left button to release from the selected slot. Host inventory is tracked by guest Steam ID in four stacks of 20 to 100 depending on upgrades and stored in the SRML companion file. Keep .mod with .sav. Water, largos, attached items, simultaneous simulation of separate worlds, full economy, missions, and story progress are unsupported. Guests see up to 192 nearby objects within 50 game units, using local models or fallback shapes. Replicas smooth movement and approximate slime bounce and chicken steps. Their full animation and AI states do not travel over the network. Two-account gameplay, closed-game invitations, and Steam Relay remain in the [test matrix](Documentation/Progress.md).

## Build

Windows needs the 64-bit .NET Framework compiler, references under `SlimeRancher_Data/Managed`, `SRML.dll`, and `0Harmony.dll`. The mod uses the Steamworks.NET and Steam API shipped with the game. The mod ZIP carries neither the game libraries nor SRML.

```powershell
.\Test.ps1
.\Build.ps1 -GamePath 'D:\SteamLibrary\steamapps\common\Slime Rancher'
.\Launcher\Build.ps1
```

Pass `-SrmlReferencePath` if `SRML.dll` is in a separate directory. The default output is `dist/SlimeRancherMultiplayer`.
