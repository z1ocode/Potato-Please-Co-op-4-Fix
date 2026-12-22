# Potato Please Co-op 4 — Handshake Probe v1.1.0

Отдельный диагностический BepInEx 6 / IL2CPP-плагин. **Только чтение.** Не меняет Steam-лимит, roster, массивы UI, состояние игры или сетевые сообщения.

## Что нового в v1.1.0

- Дополнительно перехватываются `SteamTransport.OnSessionRequest`, `OnSessionFailed`, `AddMember`, `DropMember`, `OnJoinRequested`, `HostAndInvite`, `Join`, `Leave`, `Dispose` — они закрывают разрыв между входом в Steam-лобби и созданием P2P-сессии SteamNetworkingMessages.
- Снятие снимка сессии теперь показывает состояние `_steam` (`_isHost`, `_inviteAfterCreate`, `_self`, `_lobby`, `_members`).
- Состав `_members` и `_peers` читается с перебором по индексу (даже если `Count` не выставлен), SteamID маскируются.
- В `CoopSession` добавлены `HostOnSteam`, `OpenSteamLobbyQuietly`, `Leave`, `Kick`, `TellKicked`.

## Почему нужна эта версия

В предыдущих логах третий игрок успешно получил `LobbyEnter_t` с `m_EChatRoomEnterResponse=1`, после чего у него появились `InLobby=True`, `HasPeers=True`, `OnSteam=True`. Но в его фрагменте нет `ReadRoster` / `SetRoster`. У второго игрока, напротив, видны `ReadRoster` и `SetRoster(List, Count=2)`. Значит, нужно сравнить не только Steam-вход, но и игровые события `OnPeerJoined`, `OnJoinedAsGuest`, `OnMessage`, `Dispatch`, а также фактические элементы внутреннего `_roster` и `_peers`.

## Что логирует

- `CoopSession`: `FreeSlot`, `SendRoster`, `ReadRoster`, `SetRoster`, `SlotOf`, `IsMember`, `OnSessionStarted`, `OnPeerJoined`, `OnPeerLeft`, `OnJoinedAsGuest`, `OnMessage`, `Dispatch`, `Forward`, `SendToAll`, `Send` и IL2CPP-имена явных реализаций интерфейса транспорта.
- `SteamTransport` / `SteamMatchmaking`: `OnLobbyCreated`, `OnLobbyEnter`, `OnLobbyChatUpdate`, `OnLobbyDataUpdate`, P2P callbacks и найденные методы Peer/P2P/Connect/Disconnect.
- Состояние сессии до и после вызовов: `IsHost`, `IsGuest`, `InLobby`, `HasPeers`, `OnSteam`, `TeamSize`, `MaxPlayers`, `LocalId`, `HostId`, `LocalTag`.
- Публичные коллекции `Peers` / `Roster` и внутренние `_peers`, `_roster`, `_rosterScratch`, включая count и первые четыре элемента.
- Аргументы `SetRoster`, возвращаемое значение `FreeSlot`, `SlotOf`, `IsMember`.

SteamID маскируются: логируются только последние четыре цифры.

## Сборка

Нужен .NET 6 SDK и локальная установка BepInEx 6.

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\build.ps1
```

Для другого пути игры:

```powershell
.\build.ps1 -BepInExDirectory "F:\SteamLibrary\steamapps\common\Potato Please\BepInEx"
```

Результат:

`bin\Release\net6.0\PotatoPlease.Coop4HandshakeProbe.dll`

## Сборка лога для отправки

Если `LogOutput.log` большой (десятки МБ), выполни:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\collect-log.ps1
```

Скрипт оставит в `PotatoPlease_HandshakeProbe_log.txt` только строки `HandshakeProbe`, `Coop4Patch`, `Coop4 UI Patch` и `STEAM LOBBY LIMIT`.

## Установка и тест

1. Полностью закрой игру у всех участников.
2. Удали только старый `PotatoPlease.Coop4SessionProbe.dll` v0.9, чтобы не было двойного логирования.
3. Оставь `PotatoPlease.Coop4UIExpansion.dll` v0.8 и `Potato Please Co-op 4 Patch 0.2.0`.
4. Положи новый `PotatoPlease.Coop4HandshakeProbe.dll` в `BepInEx/plugins` на ПК хоста, второго и третьего игроков.
5. Запустите одну новую тестовую сессию в следующем порядке: хост создаёт лобби → второй игрок входит → третий входит → дождитесь его экрана ожидания → хост начинает игру.
6. До выхода хоста соберите логи всех троих. Затем можно отдельно проверить выход хоста, но для главного анализа важнее лог до его выхода.

Ищи строки `[HandshakeProbe:`. Пришли полные участки от первого `OnLobbyEnter` до нескольких секунд после нажатия хостом «Начать игру».

## На что будем смотреть

- Хост: пришёл ли `OnPeerJoined` для третьего, что вернул `FreeSlot`, стал ли `_roster.Count` равен 3 и вызывался ли `SendRoster`.
- Третий клиент: появился ли `OnJoinedAsGuest`, был ли `ReadRoster`, что пришло в `_roster` и `_peers`.
- Второй клиент: получил ли обновлённый roster из двух до трёх.
- Если Steam `OnLobbyChatUpdate` видит третьего, а `OnPeerJoined` не появляется, сбой расположен между Steam membership и транспортом игры.
- Если `OnPeerJoined` появляется и `FreeSlot` возвращает индекс, но roster остаётся 2, проблема в распределении/сборке roster.
- Если хост отправляет roster из трёх, но третий его не читает, проблема в передаче/peer-соединении.

Это диагностические развилки, а не заранее утверждённый диагноз.

## Откат

Закрой игру и удали `PotatoPlease.Coop4HandshakeProbe.dll`. Плагин ничего не записывает в сохранения и не меняет игровое состояние.

## Ограничение проверки

В архиве исходный проект, а не готовая DLL. Я проверил структуру ZIP, но не запускал компиляцию: для неё нужны .NET SDK и локальные игровые IL2CPP-библиотеки.
