using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AmongShieldClient;

// v0.4 gap checks: votes, reports, chat, account (level/name/platform), meeting movement and
// remote sabotage repair. Vote/overrule messages arrive on the host-owned MeetingHud, so the
// actor is read from the message itself (a claimed id): those findings stay at Tier B.
internal static class Extra
{
    internal static PlayerControl PlayerById(byte id)
    {
        foreach (var p in PlayerControl.AllPlayerControls) if (p != null && p.PlayerId == id) return p;
        return null;
    }

    internal static string ReadString(Il2CppStructArray<byte> buf, int p, int end)
    {
        int len = (int)NetTap.ReadPacked(buf, ref p, end);
        len = Math.Max(0, Math.Min(len, end - p));
        var bytes = new byte[len];
        for (int i = 0; i < len; i++) bytes[i] = buf[p + i];
        return Encoding.UTF8.GetString(bytes);
    }

    static float Now => Time.realtimeSinceStartup;

    // ---- Votes ----------------------------------------------------------------------------
    static readonly HashSet<byte> _voted = new();

    // Called on every meeting start (object addresses can be reused, so no pointer tracking).
    internal static void OnMeetingStart() { _voted.Clear(); _movedFlagged.Clear(); _meetingStart = Time.realtimeSinceStartup; }
    const byte SkipVote = 253;

    internal static void Vote(byte voterId, byte suspectId, bool selfTest)
    {
        var voter = PlayerById(voterId);
        if (voter == null) return;
        const string src = " (voter id taken from the message)";
        if (voter.Data != null && voter.Data.IsDead)
            Judge.Flag(voter, Tier.B, "voted while dead", "ghosts can't vote" + src, selfTest);
        if (!_voted.Add(voterId))
            Judge.Flag(voter, Tier.B, "voted twice in one meeting", src, selfTest);
        if (suspectId < SkipVote)
        {
            var s = PlayerById(suspectId);
            if (s == null || s.Data == null || s.Data.IsDead || s.Data.Disconnected)
                Judge.Flag(voter, Tier.B, "voted for a dead or missing player", $"target id {suspectId}" + src, selfTest);
        }
    }

    // ---- Reports (ReportDeadBody: target player id, 255 = emergency button) --------------
    internal static void Report(PlayerControl p, byte targetId, bool selfTest)
    {
        if (targetId == 255) return; // emergency button
        var target = PlayerById(targetId);
        if (target?.Data != null && !target.Data.IsDead)
        { Judge.Flag(p, Tier.A, "reported a living player", target.Data.PlayerName, selfTest); return; }

        Vector2? bodyPos = null;
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<DeadBody>()))
        {
            var b = o.TryCast<DeadBody>();
            if (b != null && b.ParentId == targetId) { bodyPos = b.transform.position; break; }
        }
        if (bodyPos == null) return; // body gone (e.g. dissolved): can't judge reach
        float best = Game.History(p.PlayerId, 1.5f).Select(s => Vector2.Distance(s.P, bodyPos.Value))
                         .DefaultIfEmpty(Vector2.Distance(p.GetTruePosition(), bodyPos.Value)).Min();
        float max = p.MaxReportDistance > 0 ? p.MaxReportDistance : 5f;
        if (best > max + 8f) Judge.Flag(p, Tier.A, "report reach extended", $"{best:0.0} units from the body, max {max:0.0}", selfTest);
        else if (best > max + 2f) Judge.Flag(p, Tier.B, "reported a body from too far", $"{best:0.0} units from the body, max {max:0.0}", selfTest);
    }

    // ---- Chat -----------------------------------------------------------------------------
    static readonly Dictionary<byte, Queue<float>> _chat = new();
    internal static void Chat(PlayerControl p, bool quick, Il2CppStructArray<byte> buf, int pos, int end, bool selfTest)
    {
        float now = Now;
        if (!_chat.TryGetValue(p.PlayerId, out var q)) _chat[p.PlayerId] = q = new Queue<float>();
        q.Enqueue(now);
        while (q.Count > 0 && now - q.Peek() > 2f) q.Dequeue();
        if (q.Count == 3) Judge.Flag(p, Tier.B, "chat spam", "3 messages within 2 s", selfTest);

        // Grace after a meeting/eject screen and the intro: messages typed at the last moment arrive late.
        if (Game.Phase() == "game" && p.Data != null && !p.Data.IsDead && Abilities.SinceMeetingEnd > 6f && Abilities.SinceMatchStart > 15f)
            Judge.Flag(p, Tier.B, "chatted mid-round while alive", "living players can only chat in meetings and the lobby", selfTest);

        if (!quick)
        {
            var text = ReadString(buf, pos, end);
            if (text.Length > 120) Judge.Flag(p, Tier.B, "oversized chat message", $"{text.Length} characters", selfTest);
        }
    }

    // ---- Account: level, name, platform (spoofs = evidence a cheat menu is installed) -----
    static readonly Dictionary<int, uint> _firstLevel = new();   // clientId -> first level seen
    static readonly HashSet<int> _hinted = new();

    internal static void Level(PlayerControl p, uint level, bool selfTest)
    {
        var c = AmongUsClient.Instance;
        int clientId = c.GetClientIdFromCharacter(p);
        if (_firstLevel.TryGetValue(clientId, out var first))
        {
            // Levelling up after a game is normal; a drop or a jump of more than 2 isn't.
            if (level < first || level > first + 2)
                Judge.Flag(p, Tier.B, "level changed mid-lobby", $"{first} -> {level} (level spoofing)", selfTest);
        }
        else _firstLevel[clientId] = level;

        if (level > (uint)Plugin.SuspiciousLevel.Value && _hinted.Add(clientId))
            Judge.Flag(p, Tier.C, "unusually high level (hint)", $"level {level}; real levels can't be verified, often spoofed", selfTest);

        // Platform sanity: console platforms carry a console account id.
        var cd = c.GetClient(clientId);
        var pd = cd?.PlatformData;
        if (pd != null && _hinted.Add(clientId + 1_000_000))
        {
            string issue =
                !Enum.IsDefined(typeof(Platforms), pd.Platform) ? $"unknown platform value {(int)pd.Platform}" :
                pd.Platform == Platforms.Xbox && pd.XboxPlatformId == 0 ? "claims Xbox without an Xbox id" :
                pd.Platform == Platforms.Playstation && pd.PsnPlatformId == 0 ? "claims PlayStation without a PSN id" : null;
            if (issue != null) Judge.Flag(p, Tier.C, "platform looks spoofed (hint)", issue, selfTest);
        }
    }

    // New match: forget lobby-level baselines (players level up between games).
    internal static void NewMatch() => _firstLevel.Clear();

    internal static void Name(PlayerControl p, string name, bool selfTest)
    {
        if (name.IndexOf('<') >= 0 || name.IndexOf('\n') >= 0)
            Judge.Flag(p, Tier.B, "formatted name", "colour/format tags or line breaks the game doesn't allow", selfTest);
        else if (name.Length > 12)
            Judge.Flag(p, Tier.B, "name too long", $"{name.Length} characters", selfTest);
    }

    // ---- Meeting movement -------------------------------------------------------------------
    static float _meetingStart, _nextMove;
    static readonly HashSet<byte> _movedFlagged = new();
    internal static void MeetingTick()
    {
        var m = MeetingHud.Instance;
        if (m == null) return;
        float now = Now;
        if (now - _meetingStart < 8f || now < _nextMove) return; // the table snap arrives in steps for laggy players
        _nextMove = now + 0.5f;
        foreach (var p in PlayerControl.AllPlayerControls)
        {
            if (p == null || p.Data == null || p.Data.IsDead || p == PlayerControl.LocalPlayer) continue;
            var h = Game.History(p.PlayerId, 1f).ToList();
            if (h.Count < 3) continue;
            float d = Vector2.Distance(h[0].P, h[^1].P);
            // Honest drift after the table snap reached 0.5-1.0 units; walking is 2.5+ units/s.
            if (d > 2f && _movedFlagged.Add(p.PlayerId))
                Judge.Flag(p, Tier.B, "moving during a meeting", $"{d:0.0} units in 1 s");
        }
    }

    // ---- Remote sabotage repair ---------------------------------------------------------------
    static readonly Dictionary<SystemTypes, TaskTypes> RepairTask = new()
    {
        [SystemTypes.Reactor] = TaskTypes.ResetReactor, [SystemTypes.Laboratory] = TaskTypes.ResetSeismic,
        [SystemTypes.LifeSupp] = TaskTypes.RestoreOxy, [SystemTypes.Comms] = TaskTypes.FixComms,
        [SystemTypes.Electrical] = TaskTypes.FixLights, [SystemTypes.HeliSabotage] = TaskTypes.StopCharles,
    };

    internal static void Repair(PlayerControl p, SystemTypes sys, byte amount)
    {
        if (amount == 128 || amount == 16 || !RepairTask.TryGetValue(sys, out var task)) return;
        var cons = Game.Consoles().Where(c => c.Types.Contains(task)).ToList();
        if (cons.Count == 0) return;
        var hist = Game.History(p.PlayerId, 2f).Select(s => s.P).DefaultIfEmpty(p.GetTruePosition());
        float best = float.MaxValue; Game.ConsoleInfo bc = null;
        foreach (var pos in hist) foreach (var c in cons)
        {
            float d = Vector2.Distance(pos, c.Pos) - c.Range;
            if (d < best) { best = d; bc = c; }
        }
        string where = $"{sys}: {best + bc.Range:0.0} from {bc.Name}";
        if (best > 8f) Judge.Flag(p, Tier.A, "repaired a sabotage remotely", where);
        else if (best > 2f) Judge.Flag(p, Tier.B, "repaired a sabotage from too far", where);
    }
}
