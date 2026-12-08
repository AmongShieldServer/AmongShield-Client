using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using InnerNet;
using UnityEngine;

namespace AmongShieldClient;

// Game-state helpers: phase, assigned roles, position history, task consoles.
internal static class Game
{
    internal static string Phase()
    {
        var c = AmongUsClient.Instance;
        if (c == null) return "none";
        if (c.GameState == InnerNetClient.GameStates.Started)
            return MeetingHud.Instance != null ? "meeting" : "game";
        if (LobbyBehaviour.Instance != null) return "lobby";
        if (ShipStatus.Instance != null) return "freeplay"; // a map without a started online game
        return c.GameState.ToString();
    }
    internal static bool InLobby => Phase() == "lobby";
    internal static bool InMatch { get { var p = Phase(); return p == "game" || p == "meeting" || p == "freeplay"; } }
    internal static bool AmHost => AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;

    // ---- Assigned roles ----------------------------------------------------------------
    // Recorded only from real role assignment (the host's RpcSetRole, or a SetRole received from the
    // host), never from a local RoleManager.SetRole call, which is how "fake role" cheats work.
    internal static readonly Dictionary<byte, RoleTypes> TrueRole = new();
    internal static readonly Dictionary<byte, bool> TrueImpostor = new(); // team at game start (ghost roles keep it)
    internal static bool RealSetRoleInProgress;

    internal static RoleTypes RoleOf(PlayerControl p)
    {
        if (p == null) return RoleTypes.Crewmate;
        if (TrueRole.TryGetValue(p.PlayerId, out var r)) return r;
        return p.Data != null ? p.Data.RoleType : RoleTypes.Crewmate;
    }
    internal static bool IsImpostorTeam(PlayerControl p)
    {
        if (p != null && TrueImpostor.TryGetValue(p.PlayerId, out var imp)) return imp;
        return RoleManager.IsImpostorRole(RoleOf(p));
    }
    internal static bool CanVent(PlayerControl p)
    {
        var role = RoleOf(p);
        if (RoleManager.IsImpostorRole(role)) return true;
        var rb = RoleManager.Instance != null ? RoleManager.Instance.GetRole(role) : null;
        return rb != null && rb.CanVent;
    }
    internal static void RecordTrueRole(PlayerControl p, RoleTypes role)
    {
        TrueRole[p.PlayerId] = role;
        if (!RoleManager.IsGhostRole(role)) TrueImpostor[p.PlayerId] = RoleManager.IsImpostorRole(role);
    }
    internal static void ResetRoles() { TrueRole.Clear(); TrueImpostor.Clear(); }

    // Can this client believe the roles it was told? The host always can. A non-host is told what the
    // host (or the server) says. Anti-cheat servers like AmongShield deliberately tell crewmates fake
    // impostors (decoys against role ESP), and modded hosts use custom roles, so role checks only run
    // as a non-host on Innersloth's official regions, and only while the story adds up (no more
    // impostors than the lobby allows).
    static readonly HashSet<string> OfficialRegions = new(StringComparer.OrdinalIgnoreCase) { "North America", "Europe", "Asia" };
    internal static bool RolesTrusted()
    {
        if (AmHost) return true;
        try
        {
            var region = ServerManager.Instance?.CurrentRegion?.Name;
            if (!Plugin.TrustCustomServerRoles.Value && (region == null || !OfficialRegions.Contains(region))) return false;
            int imps = 0;
            foreach (var kv in TrueImpostor) if (kv.Value) imps++;
            int max = GameOptionsManager.Instance?.CurrentGameOptions?.NumImpostors ?? 3;
            return imps <= max;
        }
        catch { return false; }
    }

    // ---- Position history (10 Hz, last 4 s) --------------------------------------------
    internal struct Sample { public float T; public Vector2 P; }
    static readonly Dictionary<byte, Queue<Sample>> _hist = new();
    static float _nextSample;

    internal static void SampleAll()
    {
        float now = Time.realtimeSinceStartup;
        if (now < _nextSample) return;
        _nextSample = now + 0.1f;
        foreach (var p in PlayerControl.AllPlayerControls)
        {
            if (p == null || p.Data == null) continue;
            if (!_hist.TryGetValue(p.PlayerId, out var q)) _hist[p.PlayerId] = q = new Queue<Sample>();
            q.Enqueue(new Sample { T = now, P = p.GetTruePosition() });
            while (q.Count > 0 && now - q.Peek().T > 4f) q.Dequeue();
        }
    }
    internal static IEnumerable<Sample> History(byte playerId, float seconds)
    {
        if (!_hist.TryGetValue(playerId, out var q)) yield break;
        float since = Time.realtimeSinceStartup - seconds;
        foreach (var s in q) if (s.T >= since) yield return s;
    }

    // ---- Task consoles (read live from the map, so every map works) --------------------
    internal sealed class ConsoleInfo { public Vector2 Pos; public float Range; public HashSet<TaskTypes> Types = new(); public string Name; }
    static readonly List<ConsoleInfo> _consoles = new();
    static IntPtr _shipPtr;

    // Cleared every match: a new map's ShipStatus can reuse the old one's memory address.
    internal static void ResetConsoles() { _consoles.Clear(); _shipPtr = IntPtr.Zero; }

    internal static List<ConsoleInfo> Consoles()
    {
        var ship = ShipStatus.Instance;
        if (ship == null) return _consoles;
        if (ship.Pointer == _shipPtr && _consoles.Count > 0) return _consoles;
        _consoles.Clear(); _shipPtr = ship.Pointer;
        foreach (var con in ship.AllConsoles)
        {
            if (con == null) continue;
            var ci = new ConsoleInfo { Pos = con.transform.position, Range = con.UsableDistance, Name = con.gameObject.name };
            if (con.TaskTypes != null) foreach (var t in con.TaskTypes) ci.Types.Add(t);
            if (con.ValidTasks != null) foreach (var ts in con.ValidTasks) if (ts != null) ci.Types.Add(ts.taskType);
            if (ci.Types.Count > 0) _consoles.Add(ci);
        }
        return _consoles;
    }

    internal static TaskTypes? TaskTypeOf(PlayerControl p, uint idx, out NetworkedPlayerInfo.TaskInfo info)
    {
        info = null;
        if (p?.Data?.Tasks == null) return null;
        foreach (var ti in p.Data.Tasks)
            if (ti.Id == idx)
            {
                info = ti;
                var nt = ShipStatus.Instance != null ? ShipStatus.Instance.GetTaskById(ti.TypeId) : null;
                return nt != null ? nt.TaskType : null;
            }
        return null;
    }
}
