using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AmongShieldClient;

// The checks. Tier A = impossible for an unmodded client; B = very unlikely (lag could explain it);
// C = hint only.
//
// Who can run what:
//  - Host: everything (the host receives every request and knows every real role).
//  - Non-host: everything the game broadcasts to all players (movement, vents, tasks, approved kills,
//    shapeshifts, chat, names, levels). Requests that only reach the host (kill requests, reports,
//    votes, sabotage) can't be seen, and "only the host sends this" can't be proven, because the server
//    doesn't tell a non-host who sent a message.
//  - Role checks need trustworthy roles (see Game.RolesTrusted).
internal static class Rules
{
    // Cheat-menu handshake RPC ids (bytes as received). Facts from BetterAmongUs' CustomRPC list (GPL-3.0).
    static readonly Dictionary<byte, string> Handshakes = new()
    {
        [164] = "Sicko", [85] = "AmongUsMenu", [101] = "AmongUsMenu chat",
        [250] = "KillNetwork", [119] = "KillNetwork chat",
        [202] = "ModMenuCrew", [201] = "ModMenuCrew chat",
    };

    // Gameplay actions that can't happen in the pre-game lobby (as the host sees them).
    static readonly HashSet<RpcCalls> NotInLobby = new()
    {
        RpcCalls.CompleteTask, RpcCalls.ReportDeadBody, RpcCalls.MurderPlayer, RpcCalls.CheckMurder,
        RpcCalls.StartMeeting, RpcCalls.CloseMeeting, RpcCalls.CastVote, RpcCalls.ClearVote, RpcCalls.Exiled,
        RpcCalls.EnterVent, RpcCalls.ExitVent, RpcCalls.BootFromVent, RpcCalls.CloseDoorsOfType,
        RpcCalls.ClimbLadder, RpcCalls.UsePlatform, RpcCalls.CheckZipline, RpcCalls.UseZipline,
        RpcCalls.Shapeshift, RpcCalls.CheckShapeshift, RpcCalls.RejectShapeshift,
        RpcCalls.CheckProtect, RpcCalls.ProtectPlayer, RpcCalls.CheckVanish, RpcCalls.StartVanish,
        RpcCalls.CheckAppear, RpcCalls.StartAppear, RpcCalls.SetRole, RpcCalls.SendChatNote, RpcCalls.QueueOverruleVotes,
    };
    // The subset a non-host receives and that no host would send in the lobby either.
    static readonly HashSet<RpcCalls> NotInLobbyBroadcast = new()
    {
        RpcCalls.CompleteTask, RpcCalls.MurderPlayer, RpcCalls.EnterVent, RpcCalls.ExitVent,
        RpcCalls.ClimbLadder, RpcCalls.UsePlatform, RpcCalls.UseZipline, RpcCalls.Shapeshift,
        RpcCalls.ProtectPlayer, RpcCalls.StartVanish, RpcCalls.StartAppear,
    };

    // Only the host ever sends these. Seen arriving at the host = forged.
    static readonly HashSet<RpcCalls> HostOnlyA = new()
    {
        RpcCalls.Shapeshift, RpcCalls.SetTasks, RpcCalls.CloseMeeting, RpcCalls.VotingComplete,
        RpcCalls.StartMeeting, RpcCalls.SyncSettings, RpcCalls.SetInfected, RpcCalls.ExtendLobbyTimer,
    };
    // Probably host-only, not fully verified: Tier B.
    static readonly HashSet<RpcCalls> HostOnlyB = new()
    {
        RpcCalls.SetRole, RpcCalls.SetStartCounter, RpcCalls.UseZipline, RpcCalls.TriggerSpores,
        RpcCalls.RejectShapeshift, RpcCalls.Exiled,
    };

    // Flood meter: same RPC from the same player more than FloodLimit times in 1 s.
    const int FloodLimit = 30;
    static readonly Dictionary<(byte, byte), Queue<float>> _rate = new();

    // Position-based proof is weaker for a non-host: it sees other players' positions a little late.
    static Tier Pos(Tier t) => Game.AmHost || t != Tier.A ? t : Tier.B;

    internal static void OnRpc(PlayerControl sender, bool attributed, byte call, Il2CppStructArray<byte> buf, int p, int end, bool selfTest)
    {
        bool host = Game.AmHost;

        if (Handshakes.TryGetValue(call, out var menu))
        { Judge.Flag(sender, Tier.A, $"cheat menu: {menu}", $"handshake RPC {call}", selfTest, attributed); return; }

        if (!Enum.IsDefined(typeof(RpcCalls), call))
        { Judge.Flag(sender, Tier.B, $"unknown RPC {call}", "not a vanilla RPC (could be another mod)", selfTest, attributed); return; }

        var rpc = (RpcCalls)call;
        if (sender != null) Flood(sender, call, attributed, selfTest);

        if (Game.InLobby && (host ? NotInLobby : NotInLobbyBroadcast).Contains(rpc))
        { Judge.Flag(sender, Tier.A, $"{rpc} in lobby", "gameplay action before the game started", selfTest, attributed); return; }

        if (host)
        {
            if (HostOnlyA.Contains(rpc)) { Judge.Flag(sender, Tier.A, $"forged host action: {rpc}", "only the host sends this", selfTest, attributed); return; }
            // Vanilla players send SetStartCounter = -1 (reset) when someone joins. Only a real countdown
            // value (0-5) from a player is a host action.
            if (rpc == RpcCalls.SetStartCounter) { int q = p; NetTap.ReadPacked(buf, ref q, end); if (q >= end || buf[q] == 0xFF) return; }
            if (HostOnlyB.Contains(rpc)) { Judge.Flag(sender, Tier.B, $"host action from player: {rpc}", "only the host should send this", selfTest, attributed); return; }
        }

        // Checks that also run in the lobby.
        switch (rpc)
        {
            case RpcCalls.SetLevel: if (sender != null) Extra.Level(sender, NetTap.ReadPacked(buf, ref p, end), selfTest); break;
            // The host checks the requested name; a non-host sees the name the host approved.
            case RpcCalls.CheckName: if (host && sender != null) Extra.Name(sender, Extra.ReadString(buf, p, end), selfTest); break;
            case RpcCalls.SetName: if (!host && sender != null) { int q = p; NetTap.ReadPacked(buf, ref q, end); Extra.Name(sender, Extra.ReadString(buf, q, end), selfTest); } break;
            case RpcCalls.SendChat:
            case RpcCalls.SendQuickChat: if (sender != null) Extra.Chat(sender, rpc == RpcCalls.SendQuickChat, buf, p, end, selfTest); break;
            case RpcCalls.CastVote: if (host && end - p >= 2) Extra.Vote(buf[p], buf[p + 1], selfTest); break;
            case RpcCalls.QueueOverruleVotes:
                if (host && end - p >= 1) { var judge = Extra.PlayerById(buf[p]); if (judge != null) Abilities.Overrule(judge, selfTest); }
                break;
        }

        if (!Game.InMatch || sender == null) return;
        bool roles = Game.RolesTrusted();
        switch (rpc)
        {
            case RpcCalls.CompleteTask: Task(sender, NetTap.ReadPacked(buf, ref p, end), roles, selfTest); break;
            // A non-host killer sends CheckMurder (target netId) to the host, which answers everyone with
            // MurderPlayer (flags 1 = succeeded, 4 = blocked by a Guardian Angel). The host's own kills go out
            // as MurderPlayer with flags 9. The host checks the request; a non-host checks the kill everyone
            // is told about. A miss-click often follows as flags 2 (FailedError): only real attempts count.
            case RpcCalls.MurderPlayer:
            case RpcCalls.CheckMurder:
            {
                if (rpc == RpcCalls.CheckMurder && !host) break;
                uint targetNetId = NetTap.ReadPacked(buf, ref p, end);
                int flags = rpc == RpcCalls.CheckMurder ? 1 : (end - p >= 4 ? buf[p] | buf[p + 1] << 8 | buf[p + 2] << 16 | buf[p + 3] << 24 : 1);
                if ((flags & (int)(MurderResultFlags.Succeeded | MurderResultFlags.FailedProtected)) == 0) break;
                Kill(sender, targetNetId, roles, selfTest);
                Abilities.KillRequest(sender, selfTest);
                break;
            }
            case RpcCalls.EnterVent:
                if (roles && !Game.CanVent(sender))
                    Judge.Flag(sender, Tier.A, "vent without a venting role", $"role {Game.RoleOf(sender)}", selfTest);
                Abilities.VentEnter(sender, selfTest);
                break;
            case RpcCalls.ExitVent: Abilities.VentExit(sender); break;
            // The host checks the request; a non-host checks the shapeshift everyone is told about.
            case RpcCalls.CheckShapeshift:
            case RpcCalls.Shapeshift:
            {
                if (host != (rpc == RpcCalls.CheckShapeshift)) break;
                if (roles && Game.RoleOf(sender) != RoleTypes.Shapeshifter)
                    Judge.Flag(sender, Tier.A, "shapeshift without the role", $"role {Game.RoleOf(sender)}", selfTest);
                var target = PlayerByNetId(NetTap.ReadPacked(buf, ref p, end));
                bool animate = p >= end || buf[p] != 0;
                Abilities.Shapeshift(sender, target, animate, selfTest);
                break;
            }
            // Phantom: the Phantom's own game may send StartVanish directly, or the host answers a CheckVanish.
            case RpcCalls.CheckVanish:
            case RpcCalls.StartVanish:
            case RpcCalls.CheckAppear:
            case RpcCalls.StartAppear:
            {
                bool check = rpc == RpcCalls.CheckVanish || rpc == RpcCalls.CheckAppear;
                if (check && !host) break;
                bool vanish = rpc == RpcCalls.CheckVanish || rpc == RpcCalls.StartVanish;
                if (roles && Game.RoleOf(sender) != RoleTypes.Phantom)
                    Judge.Flag(sender, Tier.A, vanish ? "vanish without the role" : "reappear without the role", $"role {Game.RoleOf(sender)}", selfTest);
                if (vanish) Abilities.Vanish(sender, selfTest); else Abilities.Appear(sender);
                break;
            }
            case RpcCalls.CheckProtect:
            case RpcCalls.ProtectPlayer:
                if (rpc == RpcCalls.CheckProtect && !host) break;
                if (roles && Game.RoleOf(sender) != RoleTypes.GuardianAngel)
                    Judge.Flag(sender, Tier.A, "protect without the Guardian Angel role", $"role {Game.RoleOf(sender)}", selfTest);
                break;
            case RpcCalls.ReportDeadBody:
                if (!host) break;
                if (sender.Data != null && sender.Data.IsDead)
                    Judge.Flag(sender, Tier.A, "reported a body while dead", "ghosts can't report (fake alive?)", selfTest);
                else if (end - p >= 1) Extra.Report(sender, buf[p], selfTest);
                break;
            case RpcCalls.ClimbLadder:
            case RpcCalls.UsePlatform:
            case RpcCalls.CheckZipline:
            case RpcCalls.UseZipline:
            case RpcCalls.SnapTo:
                Abilities.Exempt(sender); break;
        }
    }

    static PlayerControl PlayerByNetId(uint netId)
    {
        var c = AmongUsClient.Instance;
        if (c?.allObjects == null || !c.allObjects.allObjectsFast.TryGetValue(netId, out var obj) || obj == null) return null;
        return obj.TryCast<PlayerControl>();
    }

    static void Flood(PlayerControl sender, byte call, bool attributed, bool selfTest)
    {
        float now = Time.realtimeSinceStartup;
        var key = (sender.PlayerId, call);
        if (!_rate.TryGetValue(key, out var q)) _rate[key] = q = new Queue<float>();
        q.Enqueue(now);
        while (q.Count > 0 && now - q.Peek() > 1f) q.Dequeue();
        if (q.Count == FloodLimit + 1)
            Judge.Flag(sender, Tier.A, $"flood: {(Enum.IsDefined(typeof(RpcCalls), call) ? ((RpcCalls)call).ToString() : call.ToString())}",
                $">{FloodLimit} in 1 s (lag/freeze attack)", selfTest, attributed);
    }

    // ---- Tasks -------------------------------------------------------------------------
    static readonly Dictionary<byte, float> _lastTaskAt = new();
    const float NearMargin = 0.75f;   // on top of the console's own range
    const float FarMargin = 2.0f;     // beyond this it's clearly somewhere else

    static void Task(PlayerControl p, uint idx, bool roles, bool selfTest)
    {
        if (roles && Game.IsImpostorTeam(p))
        { Judge.Flag(p, Tier.A, "impostor completed a task", $"task #{idx}", selfTest); return; }

        var type = Game.TaskTypeOf(p, idx, out var info);
        if (info == null)
        { Judge.Flag(p, Tier.A, "completed a task they don't have", $"task #{idx}", selfTest); return; }
        // Host only: a non-host may get the player-data update (task done) before the task message itself.
        if (info.Complete && Game.AmHost)
        { Judge.Flag(p, Tier.A, "completed the same task twice", $"{type} #{idx}", selfTest); return; }

        float now = Time.realtimeSinceStartup;
        if (_lastTaskAt.TryGetValue(p.PlayerId, out var last))
        {
            float gap = now - last;
            // A non-host receives messages in batches after lag, so instant gaps prove less there.
            if (gap < 0.3f) { Judge.Flag(p, Game.AmHost ? Tier.A : Tier.B, "tasks completed instantly (complete-all)", $"{gap:0.00}s after the previous one", selfTest); _lastTaskAt[p.PlayerId] = now; return; }
            else if (gap < 1.0f && Game.AmHost) Judge.Flag(p, Tier.B, "tasks completed too quickly", $"{gap:0.00}s after the previous one", selfTest);
        }
        _lastTaskAt[p.PlayerId] = now;

        if (type == null) return;
        var cons = Game.Consoles().Where(c => c.Types.Contains(type.Value)).ToList();
        if (cons.Count == 0) return; // no known spot for this task: can't judge position

        var hist = Game.History(p.PlayerId, 2f).ToList();
        if (hist.Count == 0) hist.Add(new Game.Sample { T = now, P = p.GetTruePosition() });
        float best = float.MaxValue; Game.ConsoleInfo bestCon = null;
        foreach (var s in hist) foreach (var c in cons)
        {
            float d = Vector2.Distance(s.P, c.Pos) - c.Range;
            if (d < best) { best = d; bestCon = c; }
        }
        string where = $"{type}: {best + bestCon.Range:0.00} from {bestCon.Name} (range {bestCon.Range:0.##})";
        if (best > FarMargin) { Judge.Flag(p, Pos(Tier.A), "task done away from its task spot", where, selfTest); return; }
        if (best > NearMargin) { Judge.Flag(p, Tier.B, "task done slightly away from its task spot", where, selfTest); return; }

        int near = Game.History(p.PlayerId, 3f).Count(s => cons.Any(c => Vector2.Distance(s.P, c.Pos) <= c.Range + NearMargin));
        if (near < 3 && Game.AmHost) Judge.Flag(p, Tier.C, "task done with little time at the spot (hint)", $"{type}: {near * 0.1f:0.0}s near it in the last 3s", selfTest);
    }

    // ---- Kills ---------------------------------------------------------------------------
    static void Kill(PlayerControl p, uint targetNetId, bool roles, bool selfTest)
    {
        if (roles && !Game.IsImpostorTeam(p))
        { Judge.Flag(p, Tier.A, "kill by a non-impostor", $"role {Game.RoleOf(p)}", selfTest); return; }
        if (p.Data != null && p.Data.IsDead)
        { Judge.Flag(p, Tier.A, "kill while dead", "", selfTest); return; }
        var c = AmongUsClient.Instance;
        if (c.allObjects.allObjectsFast.TryGetValue(targetNetId, out var obj) && obj != null)
        {
            var target = obj.TryCast<PlayerControl>();
            if (target != null)
            {
                float d = Vector2.Distance(p.GetTruePosition(), target.GetTruePosition());
                float reach = Abilities.KillReach();
                if (d > reach + 3.0f) Judge.Flag(p, Pos(Tier.A), "kill reach extended", $"{d:0.0} units, setting {reach:0.0}", selfTest);
                else if (d > reach + 1.0f && Game.AmHost) Judge.Flag(p, Tier.B, "kill out of range", $"{d:0.0} units, setting {reach:0.0}", selfTest);
            }
        }
    }

    // ---- Sabotage (host's ShipStatus.UpdateSystem; called from Patches) -------------------
    // Values only the host sends (start/force-end), per system. Facts from BetterAmongUs (GPL-3.0):
    // reactor/seismic 128 or 16 (16 = instant full repair), comms any 128 bit, O2/lights/Airship
    // reactor/doors 128, Fungle mushroom mixup 1.
    static string HostOnlyValue(SystemTypes sys, byte amount) => sys switch
    {
        SystemTypes.Reactor or SystemTypes.Laboratory when amount == 128 => "start",
        SystemTypes.Reactor or SystemTypes.Laboratory when amount == 16 => "instant repair",
        SystemTypes.Comms when (amount & 128) != 0 => "start",
        SystemTypes.LifeSupp or SystemTypes.Electrical or SystemTypes.HeliSabotage or SystemTypes.Doors when amount == 128 => "start",
        SystemTypes.MushroomMixupSabotage when amount == 1 => "start",
        _ => null,
    };

    internal static void Sabotage(PlayerControl p, SystemTypes sys, byte amount)
    {
        if (p == null || p == PlayerControl.LocalPlayer || !Game.AmHost) return;
        if (sys == SystemTypes.Sabotage && !Game.IsImpostorTeam(p))
            Judge.Flag(p, Tier.A, "sabotage by a non-impostor", $"system {(SystemTypes)amount}, role {Game.RoleOf(p)}");
        else if (HostOnlyValue(sys, amount) is string what)
            Judge.Flag(p, Tier.A, what == "start" ? "forced sabotage" : "forced sabotage repair", $"{sys} {what} sent directly (only the host does this)");
        else
            Extra.Repair(p, sys, amount);
    }
}
