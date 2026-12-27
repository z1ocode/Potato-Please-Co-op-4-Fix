# Changelog

## 1.0.2 - 2026-12-26

- Release archive now bundles all three plugins in `BepInEx\plugins\`: `PotatoPlease.Coop4Fix.dll` v1.0.2 plus the unmodified `PotatoPlease.Coop4Patch.dll` v0.2 and `PotatoPlease.Coop4UIExpansion.dll` v0.8 (required for the full 4-player lobby).
- Silences the repeated legacy `Coop4UIExpansion` v0.8 log spam (`[ClickProbe] Extra seat click listener already wired...`); the old DLL is left untouched and its other messages pass through.

## 1.0.1 - 2026-12-25

- Fixed clients reading only the first 2 players from the roster (`ReadRoster`): the 3rd/4th player was missing from the client roster and lobby slots/avatars could be mixed up.
- Fixed `get_TeamSize` in the lobby (was capped at 2).
- Verified in a real 3-player Steam session (host + 2 guests, including a guest reconnect) and on a 4-window local stand.

## 1.0.0 - 2026-12-24

- First release: permanent 4-player patch for `Potato Please` (BepInEx 6).
- `OnPeerJoined` and `FreeSlot` now support 4 players / slots 1-3.
- Works standalone; does not modify or require the older `Coop4Patch` v0.2 and `Coop4UIExpansion` v0.8 plugins.
- Test-only `Coop4HandshakeProbe` moved to `test/`, not shipped in releases.
