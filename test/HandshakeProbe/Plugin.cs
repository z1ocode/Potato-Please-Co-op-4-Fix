using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace PotatoPlease.Coop4HandshakeProbe;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "community.potatoplease.coop4handshakeprobe";
    public const string PluginName = "Potato Please Coop4 Handshake Probe";
    public const string PluginVersion = "1.3.3";

    private const int FixedMaxPlayers = 4;

    private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags AllFlags = InstanceFlags | StaticFlags;

    private static Plugin? _plugin;
    private static Harmony? _harmony;
    private static Type? _sessionType;
    private static Type? _memberType;

    // Test-only helper for local multi-copy runs under Goldberg (no Steam overlay):
    // enabled only when the environment variable COOP4_TEST_AUTOJOIN=1 is set.
    // Host publishes its created lobby ID to a temp file; guest copies poll the file
    // and call SteamTransport.Join(CSteamID) exactly like accepting a Steam invite does.
    private static bool _autoJoinEnabled;
    private static string? _lobbyFilePath;
    private static ulong _publishedLobbyId;
    private static ulong _lastAutoJoinAttemptId;
    private static DateTime _lastAutoJoinAttemptUtc;
    private static DateTime _lastAutoJoinPollUtc;

    private static readonly HashSet<byte> SeenDispatchTypes = new();
    private static int _fixErrorsLogged;

    private static readonly HashSet<string> SessionDiagNames = new(StringComparer.Ordinal)
    {
        "OnSessionStarted", "PotatoPeeler_Net_ICoopTransportSink_OnSessionStarted",
        "OnJoinedAsGuest", "PotatoPeeler_Net_ICoopTransportSink_OnJoinedAsGuest",
        "OnPeerLeft", "PotatoPeeler_Net_ICoopTransportSink_OnPeerLeft",
        "ReadRoster", "SetRoster", "SendRoster", "Activate", "Dispatch"
    };

    private static readonly HashSet<string> SteamDiagNames = new(StringComparer.Ordinal)
    {
        "HostAndInvite", "Join", "OnLobbyCreated", "OnLobbyEnter", "Leave"
    };

    public override void Load()
    {
        _plugin = this;
        Log.LogInfo($"[Coop4Fix] Loading v{PluginVersion} (max players {FixedMaxPlayers}, extra peer join + slot fixes).");

        try
        {
            _harmony = new Harmony(PluginGuid);
            var gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Assembly-CSharp", StringComparison.Ordinal));
            if (gameAssembly == null)
            {
                Log.LogError("Assembly-CSharp not found. Plugin remains loaded but inactive.");
                return;
            }

            _sessionType = gameAssembly.GetType("PotatoPeeler.Net.CoopSession", false);
            _memberType = gameAssembly.GetType("PotatoPeeler.Net.CoopMember", false);
            if (_sessionType == null)
            {
                Log.LogError("Could not find PotatoPeeler.Net.CoopSession.");
                return;
            }

            var hasCoop4Fix = AppDomain.CurrentDomain.GetAssemblies()
                .Any(a => string.Equals(a.GetName().Name, "PotatoPlease.Coop4Fix", StringComparison.OrdinalIgnoreCase));
            if (hasCoop4Fix)
            {
                Log.LogInfo("[Coop4Fix:TEST] PotatoPlease.Coop4Fix is loaded; skipping duplicate core patches (auto-join only).");
            }
            else
            {
                PatchCoreFix();
            }
            PatchDiagnostics();

            _autoJoinEnabled = string.Equals(Environment.GetEnvironmentVariable("COOP4_TEST_AUTOJOIN"), "1", StringComparison.Ordinal);
            _lobbyFilePath = Path.Combine(Path.GetTempPath(), "potato_coop4_lobby.txt");
            if (_autoJoinEnabled)
            {
                Log.LogInfo($"[Coop4Fix:TEST] COOP4_TEST_AUTOJOIN=1, lobby file={_lobbyFilePath}");
                try
                {
                    var update = _sessionType.GetMethod("Update", InstanceFlags, null, Type.EmptyTypes, null);
                    if (update != null)
                    {
                        _harmony!.Patch(update, postfix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(UpdatePostfix), StaticFlags)!));
                        Log.LogInfo("[Coop4Fix:TEST] Patched CoopSession.Update postfix (auto-join watcher).");
                    }
                }
                catch (Exception ex)
                {
                    Log.LogWarning("[Coop4Fix:TEST] Could not patch CoopSession.Update: " + ex.Message);
                }
            }

            Log.LogInfo("[Coop4Fix] Ready.");
        }
        catch (Exception ex)
        {
            Log.LogError("Coop4 fix initialization failed: " + ex);
        }
    }

    private static void PatchCoreFix()
    {
        if (_sessionType == null || _harmony == null) return;

        // Replace the hardcoded "roster.Count >= 2 -> full session" guard and
        // the hardcoded slot loop upper bound inside OnPeerJoined.
        var onPeerJoined = _sessionType.GetMethods(AllFlags)
            .FirstOrDefault(m => m.Name == "PotatoPeeler_Net_ICoopTransportSink_OnPeerJoined"
                && m.GetParameters().Length == 2);
        if (onPeerJoined != null)
        {
            _harmony.Patch(onPeerJoined, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(OnPeerJoinedFix), StaticFlags)!));
            _plugin?.Log.LogInfo($"[Coop4Fix] Patched {FormatSignature(onPeerJoined)}.");
        }
        else
        {
            _plugin?.Log.LogError("[Coop4Fix] OnPeerJoined(ICoopTransport, UInt64) not found!");
        }

        // FreeSlot also hardcodes slots 1..<2; make it use slots 1..<4.
        var freeSlot = _sessionType.GetMethods(AllFlags)
            .FirstOrDefault(m => m.Name == "FreeSlot" && m.GetParameters().Length == 0);
        if (freeSlot != null)
        {
            _harmony.Patch(freeSlot, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(FreeSlotFix), StaticFlags)!));
            _plugin?.Log.LogInfo($"[Coop4Fix] Patched {FormatSignature(freeSlot)}.");
        }
        else
        {
            _plugin?.Log.LogWarning("[Coop4Fix] FreeSlot not found; continuing without slot fix.");
        }

        // Keep MaxPlayers=4 even if the older Coop4Patch is absent.
        var maxPlayers = _sessionType.GetProperty("MaxPlayers", AllFlags)?.GetMethod;
        if (maxPlayers != null)
        {
            try
            {
                _harmony.Patch(maxPlayers, postfix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(MaxPlayersPostfix), StaticFlags)!));
                _plugin?.Log.LogInfo($"[Coop4Fix] Patched {FormatSignature(maxPlayers)}.");
            }
            catch (Exception ex)
            {
                _plugin?.Log.LogWarning("[Coop4Fix] Could not patch MaxPlayers getter: " + ex.Message);
            }
        }

        // ReadRoster reads only min(count, 2) entries from a Roster message;
        // read and apply up to 4 members instead.
        var readRoster = _sessionType.GetMethods(InstanceFlags)
            .FirstOrDefault(m => m.Name == "ReadRoster" && m.GetParameters().Length == 1);
        if (readRoster != null)
        {
            _harmony.Patch(readRoster, prefix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(ReadRosterFix), StaticFlags)!));
            _plugin?.Log.LogInfo($"[Coop4Fix] Patched {FormatSignature(readRoster)}.");
        }
        else
        {
            _plugin?.Log.LogWarning("[Coop4Fix] ReadRoster not found; clients will only see 2 players in the roster.");
        }

        // get_TeamSize reports min(Roster.Count, 2) while in the lobby; allow up to 4.
        var teamSize = _sessionType.GetMethods(StaticFlags)
            .FirstOrDefault(m => m.Name == "get_TeamSize" && m.GetParameters().Length == 0);
        if (teamSize != null)
        {
            _harmony.Patch(teamSize, postfix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(TeamSizePostfix), StaticFlags)!));
            _plugin?.Log.LogInfo($"[Coop4Fix] Patched {FormatSignature(teamSize)}.");
        }
        else
        {
            _plugin?.Log.LogWarning("[Coop4Fix] get_TeamSize not found; continuing without team size fix.");
        }
    }

    private static void PatchDiagnostics()
    {
        if (_sessionType == null || _harmony == null) return;
        foreach (var method in _sessionType.GetMethods(AllFlags)
                     .Where(m => !m.IsSpecialName && !m.ContainsGenericParameters && SessionDiagNames.Contains(m.Name))
                     .Distinct())
        {
            PatchDiagnosticMethod(method, "CoopSession");
        }

        var steamType = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Assembly-CSharp", StringComparison.Ordinal))
            ?.GetType("PotatoPeeler.Net.SteamTransport", false);
        if (steamType != null)
        {
            foreach (var method in steamType.GetMethods(AllFlags)
                         .Where(m => !m.IsSpecialName && !m.ContainsGenericParameters && SteamDiagNames.Contains(m.Name))
                         .Distinct())
            {
                PatchDiagnosticMethod(method, "SteamTransport");
            }
        }
    }

    private static void PatchDiagnosticMethod(MethodInfo method, string label)
    {
        try
        {
            var prefix = new HarmonyMethod(typeof(Plugin).GetMethod(nameof(DiagPrefix), StaticFlags)!);
            HarmonyMethod? postfix = method.ReturnType == typeof(void)
                ? new HarmonyMethod(typeof(Plugin).GetMethod(nameof(DiagVoidPostfix), StaticFlags)!)
                : null;
            _harmony!.Patch(method, prefix: prefix, postfix: postfix);
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning($"[Coop4Fix] Could not patch {label}.{FormatSignature(method)}: {ex.Message}");
        }
    }

    private static void MaxPlayersPostfix(ref int __result)
    {
        __result = FixedMaxPlayers;
    }

    private static void TeamSizePostfix(ref int __result)
    {
        if (_sessionType == null) return;
        try
        {
            var inLobby = ReadMember(_sessionType, null, "InLobby");
            if (!(inLobby is bool inLobbyFlag) || !inLobbyFlag) return;

            var session = ReadMember(_sessionType, null, "Instance");
            if (session == null) return;
            var roster = ReadMember(_sessionType, session, "_roster");
            if (roster == null) return;

            var count = TryGetCount(roster);
            if (count >= 1) __result = Math.Min(count, FixedMaxPlayers);
            _plugin?.Log.LogInfo($"[Coop4Fix] TeamSize -> {__result} (roster={count})");
        }
        catch (Exception ex)
        {
            LogFixProblem($"[Coop4Fix] TeamSize fix failed: {ex.Message}");
        }
    }

    private static bool ReadRosterFix(object __instance, object[] __args)
    {
        if (_sessionType == null || __args.Length < 1 || __args[0] == null) return true;
        try
        {
            var session = __instance;
            var reader = __args[0];
            var readerType = reader.GetType();
            var readUInt64 = FindCompatibleMethod(readerType, "ReadUInt64", Array.Empty<object>())
                ?? throw new InvalidOperationException("BinaryReader.ReadUInt64 not found");
            var readByte = FindCompatibleMethod(readerType, "ReadByte", Array.Empty<object>())
                ?? throw new InvalidOperationException("BinaryReader.ReadByte not found");
            var readString = FindCompatibleMethod(readerType, "ReadString", Array.Empty<object>())
                ?? throw new InvalidOperationException("BinaryReader.ReadString not found");

            // Wire format of a Roster message (CoopMessage.Roster = 29):
            //   UInt64 selfId (the recipient's own id, assigned by the host)
            //   Byte count
            //   count * [UInt64 Id, Byte Slot, Byte Tag, String Name]
            var selfId = ToUInt64(readUInt64.Invoke(reader, null));
            var count = Convert.ToInt32(readByte.Invoke(reader, null), CultureInfo.InvariantCulture);

            var roster = ReadMember(_sessionType, session, "_roster");
            var next = CreateEmptyList(roster);

            var added = 0;
            for (var i = 0; i < count; i++)
            {
                var id = ToUInt64(readUInt64.Invoke(reader, null));
                var slot = Convert.ToByte(readByte.Invoke(reader, null), CultureInfo.InvariantCulture);
                var tag = Convert.ToByte(readByte.Invoke(reader, null), CultureInfo.InvariantCulture);
                var name = (readString.Invoke(reader, null) as string) ?? string.Empty;
                if (next != null && added < FixedMaxPlayers)
                {
                    InvokeListAdd(next, CreateMember(id, slot, tag, name));
                    added++;
                }
            }

            WriteMember(_sessionType, session, "_selfId", selfId);
            if (next != null) InvokeSessionMethod(session, "SetRoster", next);

            _plugin?.Log.LogInfo(
                $"[Coop4Fix] ReadRoster read selfId={MaskId(selfId)} count={count} added={added} roster={SummarizeRoster(next)}");
            if (count > FixedMaxPlayers)
                _plugin?.Log.LogWarning($"[Coop4Fix] Roster message had {count} members; kept first {FixedMaxPlayers}.");
            return false;
        }
        catch (Exception ex)
        {
            LogFixProblem("[Coop4Fix] ReadRoster fix failed: " + ex.GetBaseException());
            return false;
        }
    }

    private static object? CreateEmptyList(object? like)
    {
        var listType = like?.GetType();
        if (listType == null) return null;
        try
        {
            var created = Activator.CreateInstance(listType);
            if (created != null) return created;
        }
        catch
        {
        }
        if (like == null) return null;
        var copy = CopyList(like);
        var clear = FindCompatibleMethod(copy.GetType(), "Clear", Array.Empty<object>());
        if (clear != null)
        {
            clear.Invoke(copy, null);
            return copy;
        }
        var removeAt = FindCompatibleMethod(copy.GetType(), "RemoveAt", new object[] { 0 });
        if (removeAt != null)
        {
            for (var i = TryGetCount(copy) - 1; i >= 0; i--) removeAt.Invoke(copy, new object[] { i });
            return copy;
        }
        return null;
    }

    private static void LogFixProblem(string message)
    {
        if (_fixErrorsLogged >= 5) return;
        _fixErrorsLogged++;
        _plugin?.Log.LogError("[Coop4Fix] " + message);
    }

    private static bool FreeSlotFix(object __instance, ref byte __result)
    {
        if (_sessionType == null) return true;
        try
        {
            var roster = ReadMember(_sessionType, __instance, "_roster");
            if (roster == null) return true;
            var used = ReadUsedSlots(roster);
            for (byte slot = 1; slot < FixedMaxPlayers; slot++)
            {
                if (!used[slot])
                {
                    __result = slot;
                    return false;
                }
            }
            __result = 1;
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool OnPeerJoinedFix(object __instance, object[] __args)
    {
        if (_sessionType == null || __args.Length < 2) return true;
        try
        {
            var session = __instance;
            var transport = __args[0];
            var peer = ToUInt64(__args[1]);
            var roster = ReadMember(_sessionType, session, "_roster");
            var peers = ReadMember(_sessionType, session, "_peers");
            if (roster == null || peers == null) return true;

            var rosterCount = TryGetCount(roster);
            var isHost = ReadMember(_sessionType, session, "IsHost") is bool host && host;
            var already = CollectionContains(peers, peer);

            // First guest: original code handles it correctly. Duplicates: let original return.
            if (rosterCount < 2 || already || transport == null)
            {
                _plugin?.Log.LogInfo($"[Coop4Fix] OnPeerJoined peer={MaskId(peer)} roster={rosterCount} already={already} host={isHost} -> original path");
                return true;
            }

            if (!isHost)
            {
                _plugin?.Log.LogInfo($"[Coop4Fix] OnPeerJoined peer={MaskId(peer)} roster={rosterCount} guest -> original path");
                return true;
            }

            if (rosterCount >= FixedMaxPlayers)
            {
                var nameFull = InvokeSessionMethod(session, "NameOf", new object[] { peer }) as string ?? peer.ToString(CultureInfo.InvariantCulture);
                _plugin?.Log.LogWarning($"[Coop4Fix] {nameFull} tried to join a full session (roster={rosterCount}/{FixedMaxPlayers}, peer={MaskId(peer)}).");
                return false;
            }

            // Keep _active in sync with the transport argument, like the original method does.
            try { WriteMember(_sessionType, session, "_active", transport); } catch { }

            if (!CollectionContains(peers, peer))
                InvokeListAdd(peers, peer);

            // Send the same "linked" hello packet the original method sends:
            // Begin(CoopMessage value 1), Write(ProtocolVersion byte), Send(peer, true).
            var beginMethod = _sessionType.GetMethods(InstanceFlags)
                .FirstOrDefault(m => m.Name == "Begin" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsEnum);
            if (beginMethod != null)
            {
                var enumValue = Enum.ToObject(beginMethod.GetParameters()[0].ParameterType, 1);
                var writer = beginMethod.Invoke(session, new[] { enumValue });
                if (writer != null)
                {
                    var protocolRaw = ReadMember(_sessionType, null, "ProtocolVersion");
                    var protocol = protocolRaw == null ? (byte)66 : Convert.ToByte(protocolRaw, CultureInfo.InvariantCulture);
                    var writeByte = FindCompatibleMethod(writer.GetType(), "Write", new object[] { protocol });
                    writeByte?.Invoke(writer, new object[] { protocol });
                }
            }
            InvokeSessionMethod(session, "Send", new object[] { peer, true });

            var usedSlots = ReadUsedSlots(roster);
            byte slot = 1;
            for (byte candidate = 1; candidate < FixedMaxPlayers; candidate++)
            {
                if (!usedSlots[candidate])
                {
                    slot = candidate;
                    break;
                }
            }

            var nextRaw = ReadMember(_sessionType, session, "_nextTag");
            var nextTag = nextRaw == null ? (byte)0 : Convert.ToByte(nextRaw, CultureInfo.InvariantCulture);
            var tag = nextTag == 255 ? (byte)1 : (byte)(nextTag + 1);
            WriteMember(_sessionType, session, "_nextTag", tag);

            var name = InvokeSessionMethod(session, "NameOf", new object[] { peer }) as string ?? string.Empty;
            var member = CreateMember(peer, slot, tag, name);
            var newRoster = CopyList(roster);
            InvokeListAdd(newRoster, member);

            InvokeSessionMethod(session, "SetRoster", newRoster);
            InvokeSessionMethod(session, "SendRoster");

            var joined = ReadMember(_sessionType, session, "PeerJoined");
            if (joined != null) InvokeDelegate(joined, new object[] { peer });

            _plugin?.Log.LogInfo($"[Coop4Fix] OnPeerJoined EXTRA peer={MaskId(peer)} roster={rosterCount}->{rosterCount + 1} slot={slot} tag={tag} name=\"{name}\" state={StateSummary(session)}");
            return false;
        }
        catch (Exception ex)
        {
            if (_fixErrorsLogged++ < 5)
                _plugin?.Log.LogError($"[Coop4Fix] Extra peer join failed: {ex.GetBaseException()}");
            return false;
        }
    }

    private static void DiagPrefix(object? __instance, object[] __args, MethodBase __originalMethod)
    {
        try
        {
            var method = __originalMethod.Name;
            var label = __originalMethod.DeclaringType?.Name ?? "?";
            if (label == "CoopSession")
            {
                var session = __instance ?? GetSessionInstance();
                switch (method)
                {
                    case "SetRoster":
                    {
                        var next = __args.Length > 0 ? __args[0] : null;
                        _plugin?.Log.LogInfo($"[Coop4Fix] SetRoster next={SummarizeRoster(next)} state={StateSummary(session)}");
                        break;
                    }
                    case "ReadRoster":
                        _plugin?.Log.LogInfo($"[Coop4Fix] ReadRoster start state={StateSummary(session)}");
                        break;
                    case "SendRoster":
                        _plugin?.Log.LogInfo($"[Coop4Fix] SendRoster state={StateSummary(session)}");
                        break;
                    case "Dispatch":
                    {
                        if (__args.Length >= 2)
                        {
                            var type = Convert.ToByte(__args[1], CultureInfo.InvariantCulture);
                            if (SeenDispatchTypes.Add(type))
                            {
                                var from = ToUInt64(__args[0]);
                                _plugin?.Log.LogInfo($"[Coop4Fix] First message type={type} from={MaskId(from)}");
                            }
                        }
                        break;
                    }
                    case "Activate":
                        _plugin?.Log.LogInfo($"[Coop4Fix] Activate transport={DescribeArg(__args.Length > 0 ? __args[0] : null)}");
                        break;
                    case "OnPeerLeft":
                    case "PotatoPeeler_Net_ICoopTransportSink_OnPeerLeft":
                        _plugin?.Log.LogInfo($"[Coop4Fix] OnPeerLeft peer={MaskId(ToUInt64(__args.Length > 1 ? __args[1] : null))} state={StateSummary(session)}");
                        break;
                    case "OnSessionStarted":
                    case "PotatoPeeler_Net_ICoopTransportSink_OnSessionStarted":
                        _plugin?.Log.LogInfo($"[Coop4Fix] OnSessionStarted transport={DescribeArg(__args.Length > 0 ? __args[0] : null)} state={StateSummary(session)}");
                        break;
                    case "OnJoinedAsGuest":
                    case "PotatoPeeler_Net_ICoopTransportSink_OnJoinedAsGuest":
                        _plugin?.Log.LogInfo($"[Coop4Fix] OnJoinedAsGuest start state={StateSummary(session)}");
                        break;
                }
            }
            else if (label == "SteamTransport")
            {
                _plugin?.Log.LogInfo($"[Coop4Fix] SteamTransport.{method} args=[{FormatArguments(__args)}]");
            }
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning("[Coop4Fix] Diag prefix failed: " + ex.Message);
        }
    }

    private static void DiagVoidPostfix(object? __instance, object[] __args, MethodBase __originalMethod)
    {
        try
        {
            var method = __originalMethod.Name;
            if (__originalMethod.DeclaringType?.Name != "CoopSession") return;
            var session = __instance ?? GetSessionInstance();
            switch (method)
            {
                case "SetRoster":
                    _plugin?.Log.LogInfo($"[Coop4Fix] SetRoster done state={StateSummary(session)}");
                    break;
                case "ReadRoster":
                    _plugin?.Log.LogInfo($"[Coop4Fix] ReadRoster done state={StateSummary(session)}");
                    break;
                case "OnJoinedAsGuest":
                case "PotatoPeeler_Net_ICoopTransportSink_OnJoinedAsGuest":
                    _plugin?.Log.LogInfo($"[Coop4Fix] OnJoinedAsGuest done state={StateSummary(session)}");
                    break;
                case "OnSessionStarted":
                case "PotatoPeeler_Net_ICoopTransportSink_OnSessionStarted":
                    _plugin?.Log.LogInfo($"[Coop4Fix] OnSessionStarted done state={StateSummary(session)}");
                    break;
            }
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning("[Coop4Fix] Diag postfix failed: " + ex.Message);
        }
    }

    private static void TryPublishHostLobby()
    {
        try
        {
            var session = GetSessionInstance();
            if (session == null || _sessionType == null) return;
            var steam = ReadMember(_sessionType, session, "_steam");
            if (steam == null) return;
            var steamType = steam.GetType();
            if (ReadMember(steamType, steam, "_isHost") is not bool isHost || !isHost) return;
            var lobbyId = ReadSteamId(ReadMember(steamType, steam, "_lobby"));
            if (lobbyId == 0 || lobbyId == _publishedLobbyId) return;
            _publishedLobbyId = lobbyId;
            File.WriteAllText(_lobbyFilePath!, lobbyId.ToString(CultureInfo.InvariantCulture));
            _plugin?.Log.LogInfo($"[Coop4Fix:TEST] Published host lobby to temp file (SteamID …{(lobbyId % 10000).ToString("D4", CultureInfo.InvariantCulture)}).");
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning("[Coop4Fix:TEST] Publish failed: " + ex.Message);
        }
    }

    private static void UpdatePostfix(object? __instance)
    {
        if (!_autoJoinEnabled || __instance == null || _sessionType == null || _lobbyFilePath == null) return;
        var now = DateTime.UtcNow;
        if ((now - _lastAutoJoinPollUtc).TotalMilliseconds < 500) return;
        _lastAutoJoinPollUtc = now;
        try
        {
            var steam = ReadMember(_sessionType, __instance, "_steam");
            if (steam == null) return;
            var steamType = steam.GetType();
            if (ReadMember(steamType, steam, "_isHost") is bool isHost && isHost)
            {
                // Host copy: publish the created Steam lobby as soon as it exists.
                TryPublishHostLobby();
                return;
            }
            if (!File.Exists(_lobbyFilePath)) return;
            var text = File.ReadAllText(_lobbyFilePath).Trim();
            if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var lobbyId) || lobbyId == 0) return;
            var currentId = ReadSteamId(ReadMember(steamType, steam, "_lobby"));
            if (currentId == lobbyId) return;
            if (lobbyId == _lastAutoJoinAttemptId && (now - _lastAutoJoinAttemptUtc).TotalSeconds < 3) return;
            _lastAutoJoinAttemptId = lobbyId;
            _lastAutoJoinAttemptUtc = now;

            var joinMethod = steamType.GetMethods(InstanceFlags)
                .FirstOrDefault(m => m.Name == "Join" && m.GetParameters().Length == 1);
            if (joinMethod == null) return;
            var csteamType = joinMethod.GetParameters()[0].ParameterType;
            object? arg = null;
            var ctor = csteamType.GetConstructor(new[] { typeof(ulong) });
            if (ctor != null)
            {
                arg = ctor.Invoke(new object[] { lobbyId });
            }
            else
            {
                arg = Activator.CreateInstance(csteamType);
                var field = csteamType.GetField("m_SteamID", InstanceFlags);
                if (arg != null && field != null) field.SetValue(arg, lobbyId);
            }
            if (arg == null) return;
            _plugin?.Log.LogInfo($"[Coop4Fix:TEST] Guest auto-join -> SteamTransport.Join(…{(lobbyId % 10000).ToString("D4", CultureInfo.InvariantCulture)}).");
            joinMethod.Invoke(steam, new[] { arg });
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning("[Coop4Fix:TEST] Auto-join attempt failed: " + ex.GetBaseException().Message);
        }
    }

    private static bool[] ReadUsedSlots(object roster)
    {
        var used = new bool[FixedMaxPlayers];
        var count = TryGetCount(roster);
        for (var i = 0; i < count && i < 16; i++)
        {
            var item = TryGetIndex(roster, i);
            if (item == null) continue;
            var slotRaw = ReadMember(item.GetType(), item, "Slot");
            if (slotRaw == null) continue;
            var slot = Convert.ToInt32(slotRaw, CultureInfo.InvariantCulture);
            if (slot >= 0 && slot < used.Length) used[slot] = true;
        }
        return used;
    }

    private static string SummarizeRoster(object? roster)
    {
        if (roster == null) return "<null>";
        var count = TryGetCount(roster);
        if (count < 0) return roster.GetType().Name;
        var parts = new List<string>();
        for (var i = 0; i < Math.Min(count, 8); i++)
        {
            var item = TryGetIndex(roster, i);
            if (item == null) { parts.Add("<null>"); continue; }
            var t = item.GetType();
            var id = ToUInt64(ReadMember(t, item, "Id"));
            var slot = ReadMember(t, item, "Slot");
            var tag = ReadMember(t, item, "Tag");
            var name = ReadMember(t, item, "Name") as string ?? "";
            parts.Add($"{MaskId(id)}:s{slot}:t{tag}:{name}");
        }
        return $"Count={count} [{string.Join(", ", parts)}]";
    }

    private static string StateSummary(object? session)
    {
        if (session == null || _sessionType == null) return "<null>";
        try
        {
            var roster = ReadMember(_sessionType, session, "_roster");
            var peers = ReadMember(_sessionType, session, "_peers");
            var localTag = ReadMember(_sessionType, session, "LocalTag");
            var teamSize = ReadMember(_sessionType, session, "TeamSize");
            return $"roster={SummarizeRoster(roster)} peers={SummarizeIds(peers)} team={teamSize} localTag={localTag}";
        }
        catch (Exception ex)
        {
            return "<state error: " + ex.Message + ">";
        }
    }

    private static string SummarizeIds(object? collection)
    {
        if (collection == null) return "<null>";
        var count = TryGetCount(collection);
        if (count < 0) return collection.GetType().Name;
        var ids = new List<string>();
        for (var i = 0; i < Math.Min(count, 8); i++)
        {
            var item = TryGetIndex(collection, i);
            ids.Add(item == null ? "<null>" : MaskId(ToUInt64(item)));
        }
        return $"Count={count} [{string.Join(", ", ids)}]";
    }

    private static bool CollectionContains(object collection, ulong value)
    {
        try
        {
            var contains = FindCompatibleMethod(collection.GetType(), "Contains", new object[] { value });
            if (contains != null)
            {
                var result = contains.Invoke(collection, new object[] { value });
                if (result is bool b) return b;
            }
        }
        catch { }

        var count = TryGetCount(collection);
        for (var i = 0; i < count; i++)
        {
            if (ToUInt64(TryGetIndex(collection, i)) == value) return true;
        }
        return false;
    }

    private static void InvokeListAdd(object list, object? item)
    {
        // List<T>.Add(T) from Il2CppInterop passes a boxed struct pointer directly to
        // il2cpp_runtime_invoke, but native code expects the raw struct data. For
        // Il2Cpp object wrappers (CoopMember) use the native IList.Add(object) path,
        // which unboxes the value itself and stores a proper struct copy.
        if (item is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)
        {
            var listArgs = new[] { item };
            var addViaList = list.GetType().GetMethods(AllFlags)
                .FirstOrDefault(m => m.Name == "System_Collections_IList_Add"
                    && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType.IsInstanceOfType(item));
            if (addViaList != null)
            {
                addViaList.Invoke(list, listArgs);
                return;
            }
        }

        var args = new[] { item };
        var add = FindCompatibleMethod(list.GetType(), "Add", args)
            ?? throw new InvalidOperationException($"Add not found on {list.GetType().FullName}");
        add.Invoke(list, args);
    }

    private static object CopyList(object source)
    {
        var type = source.GetType();
        var copyCtor = type.GetConstructors(InstanceFlags).FirstOrDefault(c =>
        {
            var ps = c.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType.IsInstanceOfType(source);
        });
        if (copyCtor != null) return copyCtor.Invoke(new[] { source });

        var created = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException($"Cannot create {type.FullName}");
        var count = TryGetCount(source);
        for (var i = 0; i < count; i++)
            InvokeListAdd(created, TryGetIndex(source, i));
        return created;
    }

    private static object CreateMember(ulong id, byte slot, byte tag, string name)
    {
        var memberType = _memberType ?? throw new InvalidOperationException("CoopMember type unavailable");
        var ctor = memberType.GetConstructors(InstanceFlags).FirstOrDefault(c =>
        {
            var ps = c.GetParameters();
            return ps.Length == 4
                && ps[0].ParameterType == typeof(ulong)
                && ps[1].ParameterType == typeof(byte)
                && ps[2].ParameterType == typeof(byte)
                && ps[3].ParameterType == typeof(string);
        });
        if (ctor != null) return ctor.Invoke(new object[] { id, slot, tag, name });

        var obj = Activator.CreateInstance(memberType)
            ?? throw new InvalidOperationException("Cannot create CoopMember");
        WriteMember(memberType, obj, "Id", id);
        WriteMember(memberType, obj, "Slot", slot);
        WriteMember(memberType, obj, "Tag", tag);
        WriteMember(memberType, obj, "Name", name);
        return obj;
    }

    private static object? InvokeSessionMethod(object session, string name, params object?[] args)
    {
        if (_sessionType == null) throw new InvalidOperationException("Session type unavailable");
        var method = FindCompatibleMethod(_sessionType, name, args)
            ?? throw new InvalidOperationException($"CoopSession.{name} not found");
        return method.Invoke(session, args);
    }

    private static MethodInfo? FindCompatibleMethod(Type type, string name, object?[] args)
    {
        foreach (var method in type.GetMethods(AllFlags))
        {
            if (method.Name != name || method.ContainsGenericParameters) continue;
            var ps = method.GetParameters();
            if (ps.Length != args.Length) continue;
            var ok = true;
            for (var i = 0; i < ps.Length; i++)
            {
                if (args[i] == null)
                {
                    if (ps[i].ParameterType.IsValueType) { ok = false; break; }
                }
                else if (!ps[i].ParameterType.IsInstanceOfType(args[i]))
                {
                    ok = false;
                    break;
                }
            }
            if (ok) return method;
        }
        return null;
    }

    private static void InvokeDelegate(object del, object?[] args)
    {
        var invoke = FindCompatibleMethod(del.GetType(), "Invoke", args);
        if (invoke != null)
        {
            invoke.Invoke(del, args);
            return;
        }
        if (del is Delegate d) d.DynamicInvoke(args);
    }

    private static ulong ToUInt64(object? value)
    {
        if (value == null) return 0;
        if (value is ulong u) return u;
        if (value is long l) return unchecked((ulong)l);
        try { return Convert.ToUInt64(value, CultureInfo.InvariantCulture); }
        catch { return 0; }
    }

    private static ulong ReadSteamId(object? csteamId)
    {
        if (csteamId == null) return 0;
        var value = ReadMember(csteamId.GetType(), csteamId, "m_SteamID");
        return ToUInt64(value);
    }

    private static object? GetSessionInstance()
    {
        if (_sessionType == null) return null;
        return ReadMember(_sessionType, null, "Instance");
    }

    private static object? ReadMember(Type type, object? instance, string name)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            var flags = instance == null ? StaticFlags | BindingFlags.DeclaredOnly : AllFlags | BindingFlags.DeclaredOnly;
            try
            {
                var property = current.GetProperty(name, flags);
                if (property != null && property.GetIndexParameters().Length == 0)
                    return property.GetValue(instance);
            }
            catch { }
            try
            {
                var field = current.GetField(name, flags);
                if (field != null)
                    return field.GetValue(instance);
            }
            catch { }
        }
        return null;
    }

    private static bool WriteMember(Type type, object? instance, string name, object? value)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            var flags = instance == null ? StaticFlags | BindingFlags.DeclaredOnly : AllFlags | BindingFlags.DeclaredOnly;
            try
            {
                var property = current.GetProperty(name, flags);
                if (property != null && property.CanWrite && property.GetIndexParameters().Length == 0)
                {
                    property.SetValue(instance, value);
                    return true;
                }
            }
            catch { }
            try
            {
                var field = current.GetField(name, flags);
                if (field != null)
                {
                    field.SetValue(instance, value);
                    return true;
                }
            }
            catch { }
        }
        return false;
    }

    private static int TryGetCount(object value)
    {
        if (value is Array array) return array.Length;
        if (value is ICollection collection) return collection.Count;

        var type = value.GetType();
        var direct = TryReadCountFromType(type, value);
        if (direct >= 0) return direct;

        foreach (var iface in type.GetInterfaces())
        {
            direct = TryReadCountFromType(iface, value);
            if (direct >= 0) return direct;
        }
        return -1;
    }

    private static int TryReadCountFromType(Type type, object instance)
    {
        try
        {
            var property = type.GetProperty("Count", InstanceFlags);
            if (property != null && property.GetIndexParameters().Length == 0)
            {
                var raw = property.GetValue(instance);
                if (raw != null) return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
            }
        }
        catch { }

        try
        {
            var getter = type.GetMethods(InstanceFlags)
                .FirstOrDefault(m => m.Name == "get_Count" && m.GetParameters().Length == 0);
            var raw = getter?.Invoke(instance, null);
            if (raw != null) return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
        }
        catch { }
        return -1;
    }

    private static object? TryGetIndex(object collection, int index)
    {
        var type = collection.GetType();
        var value = TryGetIndexFromType(type, collection, index);
        if (value.found) return value.value;

        foreach (var iface in type.GetInterfaces())
        {
            value = TryGetIndexFromType(iface, collection, index);
            if (value.found) return value.value;
        }
        return null;
    }

    private static (bool found, object? value) TryGetIndexFromType(Type type, object collection, int index)
    {
        try
        {
            var property = type.GetProperty("Item", InstanceFlags);
            if (property != null && property.GetIndexParameters().Length == 1)
                return (true, property.GetValue(collection, new object[] { index }));
        }
        catch { }

        try
        {
            var getter = type.GetMethods(InstanceFlags)
                .FirstOrDefault(m => m.Name == "get_Item" && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType == typeof(int));
            if (getter != null) return (true, getter.Invoke(collection, new object[] { index }));
        }
        catch { }
        return (false, null);
    }

    private static string DescribeArg(object? value)
    {
        if (value == null) return "<null>";
        return value.GetType().FullName ?? value.GetType().Name;
    }

    private static string FormatArguments(object[]? args)
    {
        if (args == null || args.Length == 0) return "none";
        return string.Join(", ", args.Select(FormatValue));
    }

    private static string FormatValue(object? value)
    {
        if (value == null) return "<null>";
        if (value is ulong u) return MaskId(u);
        if (value is long l && l > 1000000000000000L) return MaskId(unchecked((ulong)l));
        if (value is string text) return "\"" + text.Replace("\r", " ").Replace("\n", " ") + "\"";
        if (value is bool or byte or sbyte or short or ushort or int or uint or long or float or double or decimal)
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? value.GetType().Name;
        if (value.GetType().IsEnum) return value.GetType().Name + "." + value;
        return value.GetType().Name;
    }

    private static string MaskId(ulong id)
    {
        if (id == 0) return "0";
        return "…" + (id % 10000).ToString("D4", CultureInfo.InvariantCulture);
    }

    private static string FormatSignature(MethodBase method)
    {
        var args = string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name));
        var returnType = method is MethodInfo info ? info.ReturnType.Name + " " : string.Empty;
        return returnType + method.Name + "(" + args + ")";
    }
}
