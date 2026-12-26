# Potato Please Co-op 4 Fix (Coop4Fix) v1.0.1

Постоянный патч для Potato Please (BepInEx 6 / IL2CPP), который снимает жёсткий лимит игры в 2 игрока и позволяет играть вчетвером в одном лобби.

- **Скачать:** [Releases](https://github.com/z1ocode/potato-please-coop4/releases/latest) → `PotatoPlease_Coop4Fix_v1.0.1.zip`
- **English:** [README.md](README.md)
- **История изменений:** [CHANGELOG.md](CHANGELOG.md)
- **Обратная связь и баги:** [Issues](https://github.com/z1ocode/potato-please-coop4/issues)

## Что исправляет

В нативном коде игры лимит на 2 игрока зашит в `PotatoPeeler.Net.CoopSession`:

- `OnPeerJoined` — при составе из 2 и более игроков считает лобби полным и не принимает третьего/четвёртого;
- `FreeSlot` — ищет свободный слот только среди `1..<2`;
- `ReadRoster` — клиент читает из сообщения ростера только первых 2 игроков, поэтому 3-й и 4-й не видны в списке (и путаются слоты/аватарки в лобби);
- `get_TeamSize` — в лобби возвращает не больше 2;
- `MaxPlayers` — возвращает 2.

Плагин снимает все эти ограничения до 4 игроков (слоты 1–3) и самодостаточен: старый `PotatoPlease.Coop4Patch.dll` v0.2 для работы не нужен, но и не мешает.

## Установка

1. Полностью закройте игру у всех участников.
2. Уберите из `BepInEx/plugins` старый тестовый `PotatoPlease.Coop4HandshakeProbe.dll`, если он там есть (он патчит те же методы, вместе с новым фиксом его ставить нельзя).
3. Положите `PotatoPlease.Coop4Fix.dll` в `BepInEx/plugins` **на всех ПК**: у хоста и у всех гостей.
4. `PotatoPlease.Coop4Patch.dll` v0.2 и `PotatoPlease.Coop4UIExpansion.dll` v0.8 можно оставить как есть.

## Как играть

1. Хост запускает игру, создаёт лобби (кнопка «+») и приглашает троих друзей через Steam как обычно.
2. Гости принимают приглашение и заходят в лобби.
3. Хост запускает смену — все четыре персонажа должны появиться в одной игре.

Никаких переменных окружения и авто-джойна в обычном запуске нет.

## Что будет в логе

Плагин пишет мало строк, SteamID маскируются:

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

## Сборка и установка своими руками

Нужен .NET 6 SDK и установленная игра с BepInEx 6.

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\build.ps1
```

Скрипт соберёт `Coop4Fix\bin\Release\net6.0\PotatoPlease.Coop4Fix.dll`, удалит из `BepInEx\plugins` старый `PotatoPlease.Coop4HandshakeProbe.dll` и положит туда новый плагин. Старые `Coop4Patch.dll` и `Coop4UIExpansion.dll` скрипт не трогает.

Для другого пути игры:

```powershell
.\build.ps1 -BepInExDirectory "F:\SteamLibrary\steamapps\common\Potato Please\BepInEx"
```

Только собрать, без установки:

```powershell
.\build.ps1 -NoInstall
```

## Если нужен лог для отправки

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\collect-log.ps1
```

Скрипт соберёт строки плагина и старых модов в `PotatoPlease_Coop4Fix_log.txt`.

## Обратная связь

Ошибки и пожелания — в [Issues](https://github.com/z1ocode/potato-please-coop4/issues) (шаблон баг-репорта уже там). К отчёту приложите:
- версию мода (из имени ZIP или строки `[Coop4Fix] v... ready` в логе);
- сколько было игроков и кто был хостом;
- что произошло и что ожидалось;
- `PotatoPlease_Coop4Fix_log.txt` (или `BepInEx\LogOutput.log`) с хоста и гостей.

## Лицензия

[MIT](LICENSE) © 2026 z1ocode. Неофициальный мод сообщества; не связан с Golden Horn Studios.

## Откат

Закройте игру и удалите `PotatoPlease.Coop4Fix.dll` из `BepInEx/plugins`. Сохранения и файлы игры плагин не меняет.

## Тестовый стенд

Папка `test\HandshakeProbe` — только локальный тестовый вариант для стенда Couchlink/Goldberg с авто-джойном (`COOP4_TEST_AUTOJOIN=1`). В продакшн-плагин `PotatoPlease.Coop4Fix.dll` этот код не входит. Стенд использует виртуальные геймпады для копий 1–3, поэтому клавиатура (включая `Esc`) в них не работает — это ограничение стенда, а не мода.
