using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace PotatoPlease.Coop4Fix;

/// <summary>
/// Permanent 4-player co-op patch for Potato Please.
/// The game hardcodes a 2-player limit in CoopSession.OnPeerJoined / FreeSlot
/// (roster.Count >= 2 and slot search 1..&lt;2). This plugin lifts both limits
/// to 4 players and keeps MaxPlayers = 4 even without the older Coop4Patch.
/// </summary>
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "community.potatoplease.coop4fix";
    public const string PluginName = "Potato Please Coop4 Fix";
    public const string PluginVersion = "1.0.2";

    private const int MaxCoopPlayers = 4;

    private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags AllFlags = InstanceFlags | StaticFlags;

    private static Plugin? _plugin;
    private static Harmony? _harmony;
    private static Type? _sessionType;
    private static Type? _memberType;
    private static int _loggedProblems;

    public override void Load()
    {
        _plugin = this;
        try
        {
            _harmony = new Harmony(PluginGuid);
            var gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Assembly-CSharp", StringComparison.Ordinal));
            if (gameAssembly == null)
            {
                Log.LogError("[Coop4Fix] Assembly-CSharp not found; plugin is inactive.");
                return;
            }

            _sessionType = gameAssembly.GetType("PotatoPeeler.Net.CoopSession", false);
            _memberType = gameAssembly.GetType("PotatoPeeler.Net.CoopMember", false);
            if (_sessionType == null)
            {
                Log.LogError("[Coop4Fix] Could not find PotatoPeeler.Net.CoopSession; plugin is inactive.");
                return;
            }

            PatchCoreFix();
            StartLegacyUiSpamFilter();
            Log.LogInfo($"[Coop4Fix] v{PluginVersion} ready: up to {MaxCoopPlayers} players per lobby.");
        }
        catch (Exception ex)
        {
            Log.LogError("[Coop4Fix] Initialization failed: " + ex);
        }
    }

    private static void StartLegacyUiSpamFilter()
    {
        try
        {
            var thread = new Thread(LegacyUiSpamFilterLoop)
            {
                IsBackground = true,
                Name = "Coop4Fix legacy UI log filter"
            };
            thread.Start();
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogDebug("[Coop4Fix] Legacy UI log filter not started: " + ex.Message);
        }
    }

    private static void LegacyUiSpamFilterLoop()
    {
        try
        {
            var deadline = Environment.TickCount64 + 15000;
            while (Environment.TickCount64 < deadline)
            {
                foreach (var source in Logger.Sources.ToArray())
                {
                    if (source is LegacyUiLogSource) continue;
                    if (source.SourceName == null
                        || source.SourceName.IndexOf("Coop4 UI Patch", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    var filtered = new LegacyUiLogSource(source);
                    Logger.Sources.Remove(source);
                    Logger.Sources.Add(filtered);
                    _plugin?.Log.LogInfo("[Coop4Fix] Suppressed repeated legacy Coop4UIExpansion ClickProbe log lines.");
                    return;
                }
                Thread.Sleep(100);
            }
        }
        catch
        {
            // Optional compatibility filter; never let it affect plugin startup.
        }
    }

    /// <summary>
    /// Wraps the legacy Coop4UIExpansion v0.8 log source. That plugin logs
    /// "[ClickProbe] Extra seat click listener already wired" for both extra
    /// seats on every lobby Refresh; those lines are dropped while warnings,
    /// errors and one-off diagnostics pass through unchanged.
    /// </summary>
    private sealed class LegacyUiLogSource : ILogSource
    {
        private readonly ILogSource _inner;

        public LegacyUiLogSource(ILogSource inner)
        {
            _inner = inner;
            _inner.LogEvent += OnInnerLogEvent;
        }

        public string SourceName => _inner.SourceName;

        public event EventHandler<LogEventArgs>? LogEvent;

        public void Dispose()
        {
            _inner.LogEvent -= OnInnerLogEvent;
        }

        private void OnInnerLogEvent(object? sender, LogEventArgs e)
        {
            if (IsLegacyUiSpam(e.Data)) return;
            LogEvent?.Invoke(this, new LogEventArgs(e.Data, e.Level, this));
        }

        private static bool IsLegacyUiSpam(object? data)
        {
            return data is string text
                && text.IndexOf("[ClickProbe]", StringComparison.Ordinal) >= 0
                && text.IndexOf("already wired", StringComparison.OrdinalIgnoreCase) >= 0;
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
            _plugin?.Log.LogError("[Coop4Fix] OnPeerJoined(ICoopTransport, UInt64) not found; extra players cannot join.");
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

        // ReadRoster reads only min(count, 2) entries from a Roster message, so every
        // client silently drops players beyond the first two. Read and apply up to 4.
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

        // Keep MaxPlayers = 4 even if the older Coop4Patch is absent.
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
    }

    private static void MaxPlayersPostfix(ref int __result)
    {
        __result = MaxCoopPlayers;
    }

    private static void TeamSizePostfix(ref int __result)
    {
        if (_sessionType == null) return;
        try
        {
            // Only the in-lobby branch is capped at 2 in the native getter; outside the
            // lobby it returns 1 (or the game's own value), which we leave untouched.
            var inLobby = ReadMember(_sessionType, null, "InLobby");
            if (!(inLobby is bool inLobbyFlag) || !inLobbyFlag) return;

            var session = ReadMember(_sessionType, null, "Instance");
            if (session == null) return;
            var roster = ReadMember(_sessionType, session, "_roster");
            if (roster == null) return;

            var count = TryGetCount(roster);
            if (count >= 1) __result = Math.Min(count, MaxCoopPlayers);
        }
        catch
        {
            // Keep the game's original result if anything is unavailable.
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

                // Always consume every record so the reader ends where the host left it.
                if (next != null && added < MaxCoopPlayers)
                {
                    InvokeListAdd(next, CreateMember(id, slot, tag, name));
                    added++;
                }
            }

            WriteMember(_sessionType, session, "_selfId", selfId);
            if (next != null) InvokeSessionMethod(session, "SetRoster", next);

            if (count > MaxCoopPlayers)
            {
                LogProblem(() => _plugin?.Log.LogWarning(
                    $"[Coop4Fix] Roster message had {count} members; kept first {MaxCoopPlayers}."));
            }
            return false;
        }
        catch (Exception ex)
        {
            LogProblem(() => _plugin?.Log.LogError("[Coop4Fix] ReadRoster fix failed: " + ex.GetBaseException()));
            // Do not fall through to the vanilla method: it would re-read from an
            // already partially consumed stream. Leaving the previous roster is safer.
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
            // Fall back to copying and clearing an existing roster list below.
        }

        if (like == null) return null;
        var copy = CopyList(like);
        var clear = FindCompatibleMethod(copy.GetType(), "Clear", Array.Empty<object>());
        if (clear != null)
        {
            clear.Invoke(copy, null);
            return copy;
        }
        // Last resort: remove items one by one from the end.
        var removeAt = FindCompatibleMethod(copy.GetType(), "RemoveAt", new object[] { 0 });
        if (removeAt != null)
        {
            for (var i = TryGetCount(copy) - 1; i >= 0; i--) removeAt.Invoke(copy, new object[] { i });
            return copy;
        }
        return null;
    }

    private static bool FreeSlotFix(object __instance, ref byte __result)
    {
        if (_sessionType == null) return true;
        try
        {
            var roster = ReadMember(_sessionType, __instance, "_roster");
            if (roster == null) return true;
            var used = ReadUsedSlots(roster);
            for (byte slot = 1; slot < MaxCoopPlayers; slot++)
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

            // First guest: original code handles it correctly. Duplicates / non-host: leave to the game.
            if (rosterCount < 2 || CollectionContains(peers, peer) || transport == null || !isHost)
                return true;

            if (rosterCount >= MaxCoopPlayers)
            {
                LogProblem(() => _plugin?.Log.LogWarning(
                    $"[Coop4Fix] Peer {MaskId(peer)} tried to join a full lobby ({rosterCount}/{MaxCoopPlayers})."));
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
            for (byte candidate = 1; candidate < MaxCoopPlayers; candidate++)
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

            _plugin?.Log.LogInfo(
                $"[Coop4Fix] Extra peer joined: peer={MaskId(peer)} slot={slot} tag={tag} roster={rosterCount}->{rosterCount + 1}.");
            return false;
        }
        catch (Exception ex)
        {
            LogProblem(() => _plugin?.Log.LogError("[Coop4Fix] Extra peer join failed: " + ex.GetBaseException()));
            return false;
        }
    }

    private static void LogProblem(Action log)
    {
        if (_loggedProblems >= 5) return;
        _loggedProblems++;
        log();
    }

    private static bool[] ReadUsedSlots(object roster)
    {
        var used = new bool[MaxCoopPlayers];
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
