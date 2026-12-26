# Changelog

## 1.0.1 - 2026-12-25

- Fixed clients reading only the first 2 players from the roster (`ReadRoster`): the 3rd/4th player was missing from the client roster and lobby slots/avatars could be mixed up.
- Fixed `get_TeamSize` in the lobby (was capped at 2).
- Verified in a real 3-player Steam session (host + 2 guests, including a guest reconnect) and on a 4-window local stand.

## 1.0.0 - 2026-12-24

- First release: permanent 4-player patch for `Potato Please` (BepInEx 6).
- `OnPeerJoined` and `FreeSlot` now support 4 players / slots 1-3.
- Works standalone; does not modify or require the older `Coop4Patch` v0.2 and `Coop4UIExpansion` v0.8 plugins.
- Test-only `Coop4HandshakeProbe` moved to `test/`, not shipped in releases.
