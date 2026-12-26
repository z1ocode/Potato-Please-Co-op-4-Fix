# Potato Please Co-op 4 Fix (Coop4Fix)

Играйте в **Potato Please** в кооперативе до **4 игроков** в одном лобби вместо встроенных двух.

[![Последний релиз](https://img.shields.io/github/v/release/z1ocode/Potato-Please-Co-op-4-Fix?label=download)](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/releases/latest)
[![Лицензия: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

- **Скачать:** [Releases](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/releases/latest) → [`PotatoPlease_Coop4Fix_v1.0.1.zip`](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/releases/download/v1.0.1/PotatoPlease_Coop4Fix_v1.0.1.zip)
- **Зеркало:** [Nexus Mods](https://www.nexusmods.com/potatoplease/mods/11)
- **English:** [README_EN.md](README_EN.md)
- **История изменений:** [CHANGELOG.md](CHANGELOG.md)
- **Обратная связь и баг-репорты:** [Issues](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/issues)

## Что исправляет

В `Potato Please` лимит на 2 игрока жёстко зашит в `PotatoPeeler.Net.CoopSession`:

| Метод | Как в оригинале | С Coop4Fix |
| --- | --- | --- |
| `OnPeerJoined` | считает лобби с 2+ игроками полным и не пускает 3-го/4-го | принимает до 4 игроков |
| `FreeSlot` | ищет свободный слот только среди `1..<2` | использует слоты `1..<4` |
| `ReadRoster` | клиенты читают из сообщения ростера только `min(count, 2)` записей, поэтому 3-й/4-й пропадает из списка (путаются слоты и аватарки в лобби) | клиенты читают и применяют до 4 записей |
| `get_TeamSize` | в лобби возвращает `min(Roster.Count, 2)` | возвращает реальный размер ростера, до 4 |
| `MaxPlayers` | возвращает 2 | возвращает 4 |

Плагин патчит только эти методы во время работы игры. Он не меняет файлы игры, сохранения и профили; после удаления DLL игра возвращается в исходное состояние.

## Требования

- Windows x64, Steam-версия **Potato Please** (проверено на сборке игры 1.1.2, декабрь 2026).
- [BepInEx 6 bleeding-edge](https://builds.bepinex.dev/projects/bepinex_be) для Unity IL2CPP x64 (проверено с **6.0.0-be.791**). BepInEx 5 **не поддерживается**.
- Мод должен стоять **у хоста и у всех гостей**, версия везде одна и та же.

## Установка

1. Если BepInEx 6 ещё не установлен: скачайте `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.*.zip`, распакуйте в `...\steamapps\common\Potato Please\` и один раз запустите игру, чтобы BepInEx создал свои папки.
2. Полностью закройте игру на всех ПК.
3. Скачайте последний релизный ZIP и положите `BepInEx\plugins\PotatoPlease.Coop4Fix.dll` в `...\Potato Please\BepInEx\plugins\` на каждом ПК.
4. Если раньше ставили тестовый `PotatoPlease.Coop4HandshakeProbe.dll` — удалите его из `BepInEx\plugins\`: он патчит те же методы и не должен стоять вместе с Coop4Fix.
5. Старые моды `PotatoPlease.Coop4Patch.dll` (v0.2) и `PotatoPlease.Coop4UIExpansion.dll` (v0.8) **не обязательны**: Coop4Fix работает без них и не трогает их, если они есть.

## Как играть

1. Хост запускает игру и создаёт лобби как обычно (новая смена → кнопки приглашения «+»).
2. Хост приглашает троих друзей через Steam.
3. Гости принимают приглашение и заходят в лобби.
4. Хост запускает смену — все четыре персонажа должны появиться в одной игре.

Никаких переменных окружения и тестовых инструментов для обычной игры не нужно.

## Что будет в логе

Coop4Fix пишет мало строк, SteamID маскируются:

```text
[Info   :   BepInEx] Loading [Potato Please Coop4 Fix 1.0.1]
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Void PotatoPeeler_Net_ICoopTransportSink_OnPeerJoined(ICoopTransport transport, UInt64 peer).
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Byte FreeSlot().
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Void ReadRoster(BinaryReader reader).
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Int32 get_TeamSize().
[Info   :Potato Please Coop4 Fix] [Coop4Fix] Patched Int32 get_MaxPlayers().
[Info   :Potato Please Coop4 Fix] [Coop4Fix] v1.0.1 ready: up to 4 players per lobby.
```

При входе третьего и четвёртого игрока хост пишет по строке:

```text
[Coop4Fix] Extra peer joined: peer=…4002 slot=2 tag=2 roster=2->3.
[Coop4Fix] Extra peer joined: peer=…4004 slot=3 tag=3 roster=3->4.
```

Ошибки выводятся не чаще первых пяти.

## Обратная связь и баги

Пишите в [Issues](https://github.com/z1ocode/Potato-Please-Co-op-4-Fix/issues) — там уже готов шаблон баг-репорта.

Что полезно указать:

- версию мода (из имени ZIP или строки `[Coop4Fix] v... ready` в `BepInEx\LogOutput.log`);
- сколько игроков было в лобби и кто был хостом;
- что произошло и что вы ожидали;
- логи: `BepInEx\LogOutput.log` (или `PotatoPlease_Coop4Fix_log.txt`, который делает `collect-log.ps1` из релизного архива).

`collect-log.ps1` сам находит лог игры и копирует только строки модов:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\collect-log.ps1
```

## Сборка из исходников

Нужны .NET 6 SDK и установленная игра с BepInEx 6:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
# или только собрать, без установки в игру:
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -NoInstall
```

Для другого пути игры:

```powershell
.\build.ps1 -BepInExDirectory "F:\SteamLibrary\steamapps\common\Potato Please\BepInEx"
```

`build.ps1` собирает `Coop4Fix\PotatoPlease.Coop4Fix.csproj` против DLL BepInEx из папки игры и (если не указан `-NoInstall`) кладёт `PotatoPlease.Coop4Fix.dll` в `BepInEx\plugins`, заодно удаляя оттуда старый `PotatoPlease.Coop4HandshakeProbe.dll`. Старые `Coop4Patch.dll` и `Coop4UIExpansion.dll` скрипт не трогает.

Сборка релизного архива:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

В репозитории также лежат `test\HandshakeProbe` (тестовый помощник для стенда, в релиз не входит) и `tools\` (скрипты локального стенда Couchlink). Для игры они не нужны.

## Откат

Закройте игру и удалите `PotatoPlease.Coop4Fix.dll` из `BepInEx/plugins`. Сохранения и файлы игры плагин не меняет.

## Примечания

- Это неофициальный мод сообщества. Он не связан с Golden Horn Studios, не одобрен и не спонсируется ими.
- Используйте на свой страх и риск; подробности в [LICENSE](LICENSE).
- Если хотите помочь с переводом описания или протестировать обновление игры — создайте issue или pull request.

## Лицензия

[MIT](LICENSE) © 2026 z1o
