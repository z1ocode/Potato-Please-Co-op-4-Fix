# Bundled legacy plugins

These two older Coop4 plugins are bundled **unmodified** into the release
archive under `BepInEx\plugins\` because the full 4-player lobby still relies
on them:

- `PotatoPlease.Coop4Patch.dll` — v0.2 (`raises the Steam lobby member limit / MaxPlayers`)
  SHA256: `bd09bc18705bdfaf20dd44f3c682059e97d92783d8aa9eecc9feb4ca1cb2bfdf`
- `PotatoPlease.Coop4UIExpansion.dll` — v0.8 (`expands the lobby UI to 4 seat buttons`)
  SHA256: `82b871616d8972431e4544b83b4309a42f43522cfbb538944bca04d2e315e75f`

Part of the same community project, (c) 2026 z1o, MIT License.
`package.ps1` copies both files into `BepInEx\plugins\` in the release ZIP.
