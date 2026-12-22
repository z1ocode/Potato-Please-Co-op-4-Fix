using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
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
    public const string PluginVersion = "1.1.0";

    private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags AllFlags = InstanceFlags | StaticFlags;

    private static Plugin? _plugin;
    private static Harmony? _harmony;
    private static Type? _sessionType;

    private static readonly HashSet<string> SessionMethods = new(StringComparer.Ordinal)
    {
        "FreeSlot", "SendRoster", "ReadRoster", "SetRoster", "SlotOf", "IsMember",
        "Activate", "HostOnSteam", "OpenSteamLobbyQuietly", "Leave", "Kick", "TellKicked",
        "OnSessionStarted", "OnPeerJoined", "OnPeerLeft", "OnJoinedAsGuest",
        "OnMessage", "Dispatch", "Forward", "SendToAll", "Send",
        "PotatoPeeler_Net_ICoopTransportSink_OnSessionStarted",
        "PotatoPeeler_Net_ICoopTransportSink_OnPeerJoined",
        "PotatoPeeler_Net_ICoopTransportSink_OnPeerLeft",
        "PotatoPeeler_Net_ICoopTransportSink_OnJoinedAsGuest",
        "PotatoPeeler_Net_ICoopTransportSink_OnMessage"
    };

    private static readonly HashSet<string> SteamCallbackMethods = new(StringComparer.Ordinal)
    {
        "OnLobbyCreated", "OnLobbyEnter", "OnLobbyChat", "OnLobbyChatUpdate", "OnLobbyDataUpdate",
        "OnJoinRequested", "OnSessionRequest", "OnSessionFailed", "AddMember", "DropMember",
        "HostAndInvite", "Join", "Leave", "Dispose", "LeaveIfHostBroken", "NoteHostBroken",
        "OnP2PSessionRequest", "OnP2PSessionConnectFail", "OnP2PSessionStateChange",
        "OnP2PConnectionFailed", "OnLobbyGameCreated", "OnLobbyKicked",
        "OnLobbyMemberStateChange", "OnLobbyChatMsg"
    };

    private static readonly HashSet<string> SteamMethodHints = new(StringComparer.Ordinal)
    {
        "Connect", "Disconnect", "Close", "Leave", "Shutdown", "Start", "Stop",
        "OnMessage", "OnPeerJoined", "OnPeerLeft"
    };

    public override void Load()
    {
        _plugin = this;
        Log.LogInfo($"[{PluginName}] Loading {PluginVersion}. READ-ONLY: no game state or network data will be changed.");

        try
        {
            _harmony = new Harmony(PluginGuid);
            var gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Assembly-CSharp", StringComparison.Ordinal));
            if (gameAssembly == null)
            {
                Log.LogError("Assembly-CSharp not found. Probe remains loaded but inactive.");
                return;
            }

            _sessionType = gameAssembly.GetType("PotatoPeeler.Net.CoopSession", false);
            if (_sessionType == null)
            {
                Log.LogError("Could not find PotatoPeeler.Net.CoopSession.");
                return;
            }

            Log.LogInfo("[HandshakeProbe:INIT] CoopSession method map:");
            DumpMatchingMethodMap(_sessionType, SessionMethods, false);
            PatchMethods(_sessionType, SessionMethods, "CoopSession", false);

            PatchSteamType(gameAssembly, "PotatoPeeler.Net.SteamTransport");
            PatchSteamType(gameAssembly, "PotatoPeeler.Net.SteamMatchmaking");

            Log.LogInfo("[HandshakeProbe:INIT] Probe ready. Capture host, second player and third player from the SAME fresh session.");
            DumpSessionSnapshot("PLUGIN LOAD", GetSessionInstance());
        }
        catch (Exception ex)
        {
            Log.LogError("Handshake probe initialization failed: " + ex);
        }
    }

    private static void PatchSteamType(Assembly assembly, string fullName)
    {
        var type = assembly.GetType(fullName, false);
        if (type == null)
        {
            _plugin?.Log.LogWarning($"[HandshakeProbe:INIT] Type not found: {fullName}");
            return;
        }

        var methods = type.GetMethods(AllFlags)
            .Where(IsInterestingSteamMethod)
            .ToArray();
        _plugin?.Log.LogInfo($"[HandshakeProbe:INIT] {fullName}: discovered {methods.Length} interesting methods.");
        foreach (var method in methods)
            _plugin?.Log.LogInfo($"[HandshakeProbe:INIT] {FormatSignature(method)}");

        // Patch each discovered method only once. The fuzzy matcher already
        // includes callback names, P2P/Peer/Lobby methods and selected transport methods.
        PatchMethods(type, new HashSet<string>(StringComparer.Ordinal), type.Name, true);
    }

    private static bool IsInterestingSteamMethod(MethodInfo method)
    {
        if (method.IsSpecialName || method.ContainsGenericParameters || method.GetParameters().Length > 8)
            return false;

        var name = method.Name;
        if (SteamCallbackMethods.Contains(name) || SteamMethodHints.Contains(name))
            return true;

        return name.Contains("P2P", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Peer", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Lobby", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Connection", StringComparison.OrdinalIgnoreCase);
    }

    private static void DumpMatchingMethodMap(Type type, HashSet<string> names, bool fuzzy)
    {
        foreach (var method in type.GetMethods(AllFlags)
                     .Where(m => !m.IsSpecialName && !m.ContainsGenericParameters &&
                         (names.Contains(m.Name) || (fuzzy && IsInterestingSteamMethod(m))))
                     .OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            _plugin?.Log.LogInfo($"[HandshakeProbe:INIT] {FormatSignature(method)}");
        }
    }

    private static void PatchMethods(Type type, HashSet<string> names, string label, bool fuzzy)
    {
        var methods = type.GetMethods(AllFlags)
            .Where(m => !m.IsSpecialName && !m.ContainsGenericParameters &&
                (names.Contains(m.Name) || (fuzzy && IsInterestingSteamMethod(m))))
            .Distinct()
            .ToArray();

        foreach (var method in methods)
        {
            try
            {
                var prefix = new HarmonyMethod(typeof(Plugin).GetMethod(nameof(TracePrefix), StaticFlags)!);
                var postfixName = method.ReturnType == typeof(void)
                    ? nameof(TraceVoidPostfix)
                    : nameof(TracePostfix);
                var postfix = new HarmonyMethod(typeof(Plugin).GetMethod(postfixName, StaticFlags)!);
                _harmony!.Patch(method, prefix: prefix, postfix: postfix);
                _plugin?.Log.LogInfo($"[HandshakeProbe:INIT] Patched {label}.{FormatSignature(method)}");
            }
            catch (Exception ex)
            {
                _plugin?.Log.LogWarning($"[HandshakeProbe:INIT] Could not patch {label}.{FormatSignature(method)}: {ex.Message}");
            }
        }
    }

    private static void TracePrefix(object? __instance, object[] __args, MethodBase __originalMethod)
    {
        try
        {
            var methodName = __originalMethod.Name;
            var label = __originalMethod.DeclaringType?.Name ?? "?";
            _plugin?.Log.LogInfo($"[HandshakeProbe:BEFORE] {label}.{FormatSignature(__originalMethod)} args=[{FormatArguments(__args)}]");

            if (string.Equals(methodName, "SetRoster", StringComparison.Ordinal) && __args.Length > 0 && __args[0] != null)
                DumpCollectionObject("SetRoster argument", __args[0]!);

            if (__originalMethod.DeclaringType == _sessionType)
            {
                if (ShouldDumpSession(methodName))
                    DumpSessionSnapshot("BEFORE " + methodName, __instance ?? GetSessionInstance());
            }
            else if (IsSteamStateEvent(methodName))
            {
                DumpSessionSnapshot("BEFORE " + label + "." + methodName, GetSessionInstance());
            }
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning("[HandshakeProbe] Prefix trace failed: " + ex.Message);
        }
    }

    private static void TraceVoidPostfix(object? __instance, object[] __args, MethodBase __originalMethod)
    {
        TraceAfter(__instance, __originalMethod, "void");
    }

    private static void TracePostfix(object? __instance, object[] __args, MethodBase __originalMethod, object? __result)
    {
        TraceAfter(__instance, __originalMethod, FormatValue(__result));
    }

    private static void TraceAfter(object? instance, MethodBase originalMethod, string result)
    {
        try
        {
            var methodName = originalMethod.Name;
            var label = originalMethod.DeclaringType?.Name ?? "?";
            _plugin?.Log.LogInfo($"[HandshakeProbe:AFTER] {label}.{methodName} result={result}");

            if (originalMethod.DeclaringType == _sessionType)
            {
                if (ShouldDumpSession(methodName))
                    DumpSessionSnapshot("AFTER " + methodName, instance ?? GetSessionInstance());
            }
            else if (IsSteamStateEvent(methodName))
            {
                DumpSessionSnapshot("AFTER " + label + "." + methodName, GetSessionInstance());
            }
        }
        catch (Exception ex)
        {
            _plugin?.Log.LogWarning("[HandshakeProbe] Postfix trace failed: " + ex.Message);
        }
    }

    private static bool IsSteamStateEvent(string methodName)
    {
        return methodName.StartsWith("OnLobby", StringComparison.Ordinal)
            || methodName.StartsWith("OnSession", StringComparison.Ordinal)
            || methodName.Contains("P2P", StringComparison.OrdinalIgnoreCase)
            || methodName.Contains("Peer", StringComparison.OrdinalIgnoreCase)
            || methodName.Contains("Connection", StringComparison.OrdinalIgnoreCase)
            || methodName is "OnJoinRequested" or "AddMember" or "DropMember" or "HostAndInvite"
                or "Join" or "Leave" or "Dispose" or "LeaveIfHostBroken" or "NoteHostBroken";
    }

    private static bool ShouldDumpSession(string methodName)
    {
        return methodName is "FreeSlot" or "SendRoster" or "ReadRoster" or "SetRoster"
            or "SlotOf" or "IsMember" or "HostOnSteam" or "OpenSteamLobbyQuietly" or "Leave"
            or "OnSessionStarted" or "OnPeerJoined" or "OnPeerLeft"
            or "OnJoinedAsGuest" or "OnMessage" or "Dispatch" or "Forward" or "SendToAll" or "Send"
            || methodName.Contains("ICoopTransportSink", StringComparison.Ordinal);
    }

    private static void DumpSessionSnapshot(string label, object? session)
    {
        if (session == null)
        {
            _plugin?.Log.LogInfo($"[HandshakeProbe:{label}] CoopSession instance is NULL.");
            return;
        }

        _plugin?.Log.LogInfo($"[HandshakeProbe:{label}] SESSION type={session.GetType().FullName}");
        foreach (var name in new[]
        {
            "MaxPlayers", "ProtocolVersion", "InLobby", "HasPeers", "IsHost", "IsGuest",
            "OnSteam", "CanInvite", "TeamSize", "LocalId", "HostId", "LocalTag", "LeavingKicked"
        })
        {
            var value = ReadMember(session.GetType(), session, name);
            if (value != null)
                _plugin?.Log.LogInfo($"[HandshakeProbe:{label}] {name}={FormatValue(value)}");
        }

        foreach (var name in new[] { "Peers", "Roster", "_peers", "_roster", "_rosterScratch" })
        {
            var value = ReadMember(session.GetType(), session, name);
            if (value != null)
                DumpCollectionObject(label + " " + name, value);
        }

        foreach (var name in new[] { "_active", "_steam" })
        {
            var transport = ReadMember(session.GetType(), session, name);
            _plugin?.Log.LogInfo($"[HandshakeProbe:{label}] {name}={(transport == null ? "null" : transport.GetType().FullName)}");
            if (name == "_steam" && transport != null)
                DumpSteamTransportState(label + " _steam", transport);
        }
    }

    private static void DumpSteamTransportState(string label, object steam)
    {
        var type = steam.GetType();
        foreach (var name in new[] { "_isHost", "_inviteAfterCreate", "_self", "_lobby" })
        {
            var value = ReadMember(type, steam, name);
            if (value != null)
                _plugin?.Log.LogInfo($"[HandshakeProbe:{label}] {name}={FormatValue(value)}");
        }

        var members = ReadMember(type, steam, "_members");
        if (members != null)
            DumpCollectionObject(label + " _members", members);
    }

    private static void DumpCollectionObject(string label, object collection)
    {
        var count = TryGetCount(collection);
        _plugin?.Log.LogInfo($"[HandshakeProbe:COLLECTION] {label}: type={collection.GetType().FullName}, count={(count >= 0 ? count.ToString(CultureInfo.InvariantCulture) : "?")}");

        var items = new List<object?>();
        if (count >= 0)
        {
            var cap = Math.Min(count, 4);
            for (var i = 0; i < cap; i++)
                items.Add(TryGetIndex(collection, i));
        }
        else
        {
            for (var i = 0; i < 4; i++)
            {
                var (found, value) = TryGetIndexResult(collection, i);
                if (!found) break;
                items.Add(value);
            }
            if (items.Count == 0)
                items.AddRange(EnumerateItems(collection, 4));
        }

        for (var i = 0; i < items.Count; i++)
            _plugin?.Log.LogInfo($"[HandshakeProbe:COLLECTION] {label}[{i}]={DescribeItem(items[i])}");
    }

    private static string DescribeItem(object? item)
    {
        if (item == null) return "<null>";
        if (item is string or bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal || item.GetType().IsEnum)
            return FormatAtomic(item);
        var type = item.GetType();
        var pieces = new List<string> { type.Name };
        var names = type.GetProperties(InstanceFlags).Select(p => p.Name)
            .Concat(type.GetFields(InstanceFlags).Select(f => f.Name))
            .Where(n => n.Contains("slot", StringComparison.OrdinalIgnoreCase)
                || n.Contains("steam", StringComparison.OrdinalIgnoreCase)
                || n.Contains("name", StringComparison.OrdinalIgnoreCase)
                || n.Contains("tag", StringComparison.OrdinalIgnoreCase)
                || n.Equals("id", StringComparison.OrdinalIgnoreCase)
                || n.Contains("userId", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Take(10);

        foreach (var name in names)
        {
            var value = ReadMember(type, item, name);
            if (value != null)
                pieces.Add(name + "=" + FormatValue(value));
        }
        return string.Join(" ", pieces);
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
        return TryGetIndexResult(collection, index).value;
    }

    private static (bool found, object? value) TryGetIndexResult(object collection, int index)
    {
        var type = collection.GetType();
        var value = TryGetIndexFromType(type, collection, index);
        if (value.found) return value;

        foreach (var iface in type.GetInterfaces())
        {
            value = TryGetIndexFromType(iface, collection, index);
            if (value.found) return value;
        }
        return (false, null);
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

    private static IEnumerable<object?> EnumerateItems(object collection, int maxItems)
    {
        var result = new List<object?>();
        try
        {
            if (collection is IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                {
                    result.Add(item);
                    if (result.Count >= maxItems) break;
                }
                return result;
            }
        }
        catch { }

        try
        {
            var getEnumerator = collection.GetType().GetMethods(InstanceFlags)
                .FirstOrDefault(m => m.Name == "GetEnumerator" && m.GetParameters().Length == 0);
            var enumerator = getEnumerator?.Invoke(collection, null);
            if (enumerator == null) return result;
            var enumType = enumerator.GetType();
            var moveNext = enumType.GetMethods(InstanceFlags)
                .FirstOrDefault(m => m.Name == "MoveNext" && m.GetParameters().Length == 0);
            var current = enumType.GetProperty("Current", InstanceFlags);
            if (moveNext == null || current == null) return result;

            while (result.Count < maxItems)
            {
                var moved = moveNext.Invoke(enumerator, null);
                if (moved is not bool hasNext || !hasNext) break;
                result.Add(current.GetValue(enumerator));
            }
        }
        catch { }
        return result;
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

        var count = TryGetCount(value);
        if (count >= 0) return value.GetType().Name + "(Count=" + count.ToString(CultureInfo.InvariantCulture) + ")";

        if (value.GetType().IsValueType)
        {
            var fields = value.GetType().GetFields(InstanceFlags)
                .Where(f => !f.IsStatic)
                .Take(8)
                .Select(f =>
                {
                    try { return f.Name + "=" + FormatAtomic(f.GetValue(value)); }
                    catch { return f.Name + "=<unreadable>"; }
                });
            var fieldText = string.Join(", ", fields);
            if (!string.IsNullOrEmpty(fieldText)) return value.GetType().Name + "{" + fieldText + "}";
        }
        return value.GetType().Name;
    }

    private static string FormatAtomic(object? value)
    {
        if (value == null) return "<null>";
        if (value is ulong u) return MaskId(u);
        if (value is long l && l > 1000000000000000L) return MaskId(unchecked((ulong)l));
        if (value is string s) return "\"" + s.Replace("\r", " ").Replace("\n", " ") + "\"";
        if (value is bool or byte or sbyte or short or ushort or int or uint or long or float or double or decimal)
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? value.GetType().Name;
        if (value.GetType().IsEnum) return value.GetType().Name + "." + value;
        return value.GetType().Name;
    }

    private static string MaskId(ulong id)
    {
        if (id == 0) return "0";
        return "SteamID(…" + (id % 10000).ToString("D4", CultureInfo.InvariantCulture) + ")";
    }

    private static string FormatSignature(MethodBase method)
    {
        var args = string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name));
        var returnType = method is MethodInfo info ? info.ReturnType.Name + " " : string.Empty;
        return returnType + method.Name + "(" + args + ")";
    }
}
