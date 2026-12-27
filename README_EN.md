# Potato Please Co-op 4 Fix

Play **Potato Please** co-op with up to **4 players** in one lobby instead of the built-in 2.

[![Latest release](https://img.shields.io/github/v/release/z1ocode/Potato-Please-Co-op-4-Fix?label=download)](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

- **Download:** [Releases](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/releases/latest) -> [`PotatoPlease_Coop4Fix_v1.0.2.zip`](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/releases/download/v1.0.2/PotatoPlease_Coop4Fix_v1.0.2.zip)
- **Mirror:** [Nexus Mods](https://www.nexusmods.com/potatoplease/mods/11)
- **Русский:** [README.md](README.md)
- **Changelog:** [CHANGELOG.md](CHANGELOG.md)
- **Feedback / bug reports:** [Issues](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/issues)

## What it fixes

`Potato Please` hardcodes a 2-player limit in `PotatoPeeler.Net.CoopSession`:

| Method | Vanilla behaviour | With Coop4Fix |
| --- | --- | --- |
| `OnPeerJoined` | treats a lobby with 2+ members as full, rejects the 3rd/4th player | accepts up to 4 players |
| `FreeSlot` | only looks for free slots `1..<2` | uses slots `1..<4` |
| `ReadRoster` | clients read only `min(count, 2)` roster entries, so the 3rd/4th player is missing from the roster (mixed-up slots / avatars in the lobby) | clients read and apply up to 4 entries |
| `get_TeamSize` | returns `min(Roster.Count, 2)` in the lobby | returns the real roster size, up to 4 |
| `MaxPlayers` | returns 2 | returns 4 |

The plugin only patches these methods at runtime. It does not modify game files, saves, or profiles; removing the DLL returns the game to vanilla.

## Requirements

- Windows x64, Steam version of **Potato Please** (tested on game build 1.1.2, December 2026).
- [BepInEx 6 bleeding-edge](https://builds.bepinex.dev/projects/bepinex_be) for Unity IL2CPP x64 (tested with **6.0.0-be.791**). BepInEx 5 is **not** supported.
- The mod must be installed on the **host and every guest**, same version everywhere.

## Installation

1. Install BepInEx 6 into the game folder once (if you do not have it yet): download `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.*.zip`, extract it into `...\steamapps\common\Potato Please\`, and run the game once so BepInEx generates its folders.
2. Close the game on all PCs.
3. Download the latest release ZIP and copy **all files** from its `BepInEx\plugins\` folder into `...\Potato Please\BepInEx\plugins\` on every PC. The archive contains three plugins:
   - `PotatoPlease.Coop4Fix.dll` — lobby/roster/team fixes (v1.0.2);
   - `PotatoPlease.Coop4Patch.dll` — legacy `Coop4Patch` v0.2 (Steam lobby member limit / `MaxPlayers`);
   - `PotatoPlease.Coop4UIExpansion.dll` — legacy `Coop4UIExpansion` v0.8 (4-seat lobby UI).
   If those two older DLLs were already in `plugins`, replace them with the bundled copies. Without them the 4-player lobby does not work fully.
4. If you previously used the test plugin `PotatoPlease.Coop4HandshakeProbe.dll`, delete it from `BepInEx\plugins\` - it patches the same methods and must not be used together with Coop4Fix.

## How to play

1. Host starts the game and creates the lobby as usual (New shift -> the "+" invite buttons).
2. Host invites 3 friends through Steam.
3. Guests accept the invite and enter the lobby.
4. Host starts the shift - all four characters should appear in the same game.

No environment variables or test tools are needed for normal play.

## What you should see in the log

Coop4Fix writes only a few lines; Steam IDs are masked:

```text
[Info   :   BepInEx] Loading [Potato Please Coop4 Fix 1.0.2]
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Void PotatoPeeler_Net_ICoopTransportSink_OnPeerJoined(ICoopTransport transport, UInt64 peer).
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Byte FreeSlot().
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Void ReadRoster(BinaryReader reader).
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Int32 get_TeamSize().
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Int32 get_MaxPlayers().
[Info   :Potato Please Coop4 Fix] [Coop4Fix] v1.0.2 ready: up to 4 players per lobby.
```

Coop4Fix also silences the repeated `[ClickProbe] ... already wired` spam that the bundled legacy `PotatoPlease.Coop4UIExpansion.dll` v0.8 writes while refreshing the lobby (the old DLL itself is not modified).

When the 3rd and 4th player join, the host logs one line each:

```text
[Coop4Fix] Extra peer joined: peer=...4002 slot=2 tag=2 roster=2->3.
[Coop4Fix] Extra peer joined: peer=...4004 slot=3 tag=3 roster=3->4.
```

## Feedback and bug reports

Please use [Issues](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/issues) - a bug report template is pre-filled there.

Useful info for any report:

- mod version (from the ZIP name / `BepInEx\LogOutput.log`);
- how many players were in the lobby and who was host;
- what happened and what you expected;
- logs: `BepInEx\LogOutput.log` (or `PotatoPlease_Coop4Fix_log.txt` produced by `collect-log.ps1` from the release ZIP).

`collect-log.ps1` finds the game log automatically and copies only the mod lines:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\collect-log.ps1
```

## Building from source

Needs the .NET 6 SDK and an installed game with BepInEx 6:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
# or build only, without installing into the game:
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -NoInstall
```

`build.ps1` compiles `Coop4Fix\PotatoPlease.Coop4Fix.csproj` against the BepInEx DLLs in the game folder and installs `PotatoPlease.Coop4Fix.dll` into `BepInEx\plugins`.

Release archive:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

`package.ps1` puts the fresh `PotatoPlease.Coop4Fix.dll` plus the unmodified `legacy\PotatoPlease.Coop4Patch.dll` and `legacy\PotatoPlease.Coop4UIExpansion.dll` into `BepInEx\plugins\` in the archive.

The repository also contains `test\HandshakeProbe` (test-only stand helper, not part of the release) and `tools\` (local Couchlink stand scripts). They are not needed to play.

## Notes

- This is an unofficial community mod. It is not affiliated with, endorsed by, or sponsored by Golden Horn Studios.
- Use at your own risk; see [LICENSE](LICENSE).
- If you want to help translate the mod description or test a new game update, open an issue or a pull request.

## License

[MIT](LICENSE) (c) 2026 z1o
