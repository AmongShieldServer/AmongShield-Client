using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

namespace AmongShieldClient;

// Ability timing and movement checks. Everything here is something every player's game is
// told about (vent in/out, shapeshift, vanish, kills, positions), so host and non-host can time it.
// Purely local abilities (Scientist vitals, Tracker arrow, Detective info) send nothing and can't be seen.
internal static class Abilities
{
    // ---- Settings ---------------------------------------------------------------------
    internal static float Opt(FloatOptionNames n, float fallback)
    {
        try
        {
            var o = GameOptionsManager.Instance?.CurrentGameOptions;
            if (o != null && o.TryGetFloat(n, out var v)) return v;
        }
        catch { }
        return fallback;
    }
    internal static float KillReach()
    {
        try
        {
            int i = GameOptionsManager.Instance.CurrentGameOptions.GetInt(Int32OptionNames.KillDistance);
            var arr = NormalGameOptionsV10.KillDistances;
            return arr[Mathf.Clamp(i, 0, arr.Length - 1)];
        }
        catch { return 2.5f; }
    }

    // ---- State (per match) --------------------------------------------------------------
    static readonly Dictionary<byte, float> _ventIn = new(), _ventOut = new(), _shiftStart = new(), _shiftEnd = new(),
        _vanishStart = new(), _vanishEnd = new(), _lastKill = new(), _exempt = new();
    // Players whose post-meeting (or game-start) placement has arrived. Until then their first move IS the
    // placement: paused or backgrounded games (phones) send it 18-44 s late.
    static readonly HashSet<byte> _placed = new();
    static readonly HashSet<string> _onceFlags = new();
    static readonly Dictionary<byte, int> _overruleMeeting = new(); // judge -> meeting of first overrule
    static float _meetingEnd = -999f, _matchStart = -999f;
    static bool _wasMeeting;
    internal static int _meetingNo;
    internal static float SinceMeetingEnd => Now - _meetingEnd;
    internal static float SinceMatchStart => Now - _matchStart;

    internal static void NewMatch()
    {
        _ventIn.Clear(); _ventOut.Clear(); _shiftStart.Clear(); _shiftEnd.Clear(); _vanishStart.Clear();
        _vanishEnd.Clear(); _lastKill.Clear(); _exempt.Clear(); _placed.Clear(); _onceFlags.Clear(); _overruleMeeting.Clear(); _meetingNo = 0;
        _matchStart = Now; _meetingEnd = -999f;
    }
    static float Now => Time.realtimeSinceStartup;
    static bool Once(string key) => _onceFlags.Add(key);

    // Movement that is legitimately fast (vents, ladders, ziplines, platforms) exempts speed checks.
    internal static void Exempt(PlayerControl p) { if (p != null) _exempt[p.PlayerId] = Now; }

    // ---- Vents (Engineer limits; impostors have none) -----------------------------------
    internal static void VentEnter(PlayerControl p, bool selfTest)
    {
        Exempt(p);
        if (Game.RoleOf(p) == RoleTypes.Engineer && _ventOut.TryGetValue(p.PlayerId, out var outAt))
        {
            float cd = Opt(FloatOptionNames.EngineerCooldown, 0), since = Now - outAt;
            if (cd > 2 && since < cd - 1.5f)
                Judge.Flag(p, Tier.B, "vent cooldown skipped", $"re-entered after {since:0.0}s, cooldown {cd:0}s", selfTest);
        }
        _ventIn[p.PlayerId] = Now;
    }
    internal static void VentExit(PlayerControl p)
    {
        Exempt(p);
        _ventIn.Remove(p.PlayerId);
        _ventOut[p.PlayerId] = Now;
    }

    // ---- Shapeshifter ---------------------------------------------------------------------
    internal static void Shapeshift(PlayerControl p, PlayerControl target, bool animate, bool selfTest)
    {
        bool revert = target == null || target == p;
        // Only a shift INTO someone without animation: reverts without animation happen legitimately
        // around meetings.
        if (!animate && !revert && MeetingHud.Instance == null)
            Judge.Flag(p, Tier.B, "shapeshift without animation", revert ? "revert" : $"into {target?.Data?.PlayerName}", selfTest);
        if (revert)
        {
            _shiftStart.Remove(p.PlayerId); _shiftEnd[p.PlayerId] = Now;
            return;
        }
        if (_shiftEnd.TryGetValue(p.PlayerId, out var endAt))
        {
            float cd = Opt(FloatOptionNames.ShapeshifterCooldown, 0), since = Now - Math.Max(endAt, _meetingEnd);
            if (cd > 2 && since < cd - 1.5f)
                Judge.Flag(p, Tier.B, "shapeshift cooldown skipped", $"shifted again after {since:0.0}s, cooldown {cd:0}s", selfTest);
        }
        _shiftStart[p.PlayerId] = Now;
    }

    // ---- Phantom ----------------------------------------------------------------------------
    internal static void Vanish(PlayerControl p, bool selfTest)
    {
        if (_vanishEnd.TryGetValue(p.PlayerId, out var endAt))
        {
            float cd = Opt(FloatOptionNames.PhantomCooldown, 0), since = Now - Math.Max(endAt, _meetingEnd);
            if (cd > 2 && since < cd - 1.5f)
                Judge.Flag(p, Tier.B, "vanish cooldown skipped", $"vanished again after {since:0.0}s, cooldown {cd:0}s", selfTest);
        }
        _vanishStart[p.PlayerId] = Now;
    }
    internal static void Appear(PlayerControl p) { _vanishStart.Remove(p.PlayerId); _vanishEnd[p.PlayerId] = Now; }

    // ---- Kills (CheckMurder timing; reach is checked in Rules.Kill) ------------------------
    internal static void KillRequest(PlayerControl p, bool selfTest)
    {
        // Self-test can't time my own kills: the game applies my kill locally (which starts my cooldown via the
        // MurderPlayer postfix) before the message is sent, so it always read "0.0 s since the last kill".
        if (selfTest) return;
        float cd = Opt(FloatOptionNames.KillCooldown, 0);
        float baseAt = Math.Max(_meetingEnd, _lastKill.TryGetValue(p.PlayerId, out var k) ? k : -999f);
        float since = Now - baseAt;
        if (cd >= 5 && since < cd * 0.5f)
            Judge.Flag(p, Tier.A, "kill cooldown skipped", $"kill request {since:0.0}s after the last kill/meeting, cooldown {cd:0}s", selfTest);
        else if (cd >= 5 && since < cd - 1.5f)
            Judge.Flag(p, Tier.B, "kill cooldown shortened", $"kill request {since:0.0}s after the last kill/meeting, cooldown {cd:0}s", selfTest);
    }
    internal static void KillHappened(PlayerControl killer) { if (killer != null) _lastKill[killer.PlayerId] = Now; }

    // ---- Judge (once per game) -----------------------------------------------------------
    internal static void Overrule(PlayerControl p, bool selfTest)
    {
        if (Game.RoleOf(p) != RoleTypes.Judge)
        { Judge.Flag(p, Tier.A, "overrule without the Judge role", $"true role {Game.RoleOf(p)}", selfTest); return; }
        // Several overrule messages in ONE meeting are normal (the Judge can change target). A second
        // meeting is suspicious, but the number of uses isn't verified, so it's only a hint.
        if (!_overruleMeeting.TryGetValue(p.PlayerId, out var first)) _overruleMeeting[p.PlayerId] = _meetingNo;
        else if (first != _meetingNo && Once($"ovr{p.PlayerId}{_meetingNo}"))
            Judge.Flag(p, Tier.C, "overrule used in more than one meeting (hint)", "", selfTest);
    }

    // ---- Every tick: meeting transitions, overstayed abilities, speed --------------------
    static float _nextCheck;
    internal static void Tick()
    {
        // The eject screen counts as part of the meeting: everyone is placed back on the map when it ENDS,
        // so "meeting end" (speed grace, cooldown baselines) is when the eject screen closes.
        bool meeting = MeetingHud.Instance != null || ExileController.Instance != null;
        if (meeting && !_wasMeeting) { _ventIn.Clear(); _shiftStart.Clear(); _vanishStart.Clear(); _placed.Clear(); _meetingNo++; Extra.OnMeetingStart(); } // host resets these
        if (!meeting && _wasMeeting) _meetingEnd = Now;
        _wasMeeting = meeting;
        Extra.MeetingTick(); // after the meeting-start transition, so its 5 s grace starts first

        // A game that ends mid-vanish/shift/vent sends no end message: forget it, or the NEXT game
        // flags an 80 s "overstay" in the seconds before roles are assigned.
        if (Game.InLobby) { _ventIn.Clear(); _shiftStart.Clear(); _vanishStart.Clear(); }
        if (Now < _nextCheck || !Game.InMatch || meeting) return;
        _nextCheck = Now + 0.5f;
        // Runs for host and non-host alike: positions and ability start/end messages reach every player.

        foreach (var p in PlayerControl.AllPlayerControls)
        {
            if (p == null || p.Data == null) continue;
            bool isMe = p == PlayerControl.LocalPlayer;
            if (isMe) continue;
            byte id = p.PlayerId;

            Overstay(p, _ventIn, Game.RoleOf(p) == RoleTypes.Engineer ? Opt(FloatOptionNames.EngineerInVentMaxTime, 0) : 0, "vent", "stayed in a vent past the time limit", isMe);
            Overstay(p, _shiftStart, Opt(FloatOptionNames.ShapeshifterDuration, 0), "shift", "stayed shapeshifted past the duration", isMe);
            Overstay(p, _vanishStart, Opt(FloatOptionNames.PhantomDuration, 0), "vanish", "stayed invisible past the duration", isMe);

            if (!p.Data.IsDead) Speed(p, isMe);
        }
    }

    static void Overstay(PlayerControl p, Dictionary<byte, float> starts, float limit, string key, string rule, bool selfTest)
    {
        if (limit <= 0 || !starts.TryGetValue(p.PlayerId, out var at)) return;
        float held = Now - at;
        // B only: whether the game always sends the end message (revert/appear/vent exit) on time is
        // unverified, so overstays escalate through strikes, never straight to A.
        if (held > limit + 2f && Once($"{key}B{p.PlayerId}{at}"))
            Judge.Flag(p, Tier.B, rule, $"{held:0.0}s, limit {limit:0}s", selfTest);
    }

    // Speed/teleport: distance covered in the last ~0.5 s vs this player's walking speed.
    static void Speed(PlayerControl p, bool selfTest)
    {
        float now = Now;
        if (!_placed.Contains(p.PlayerId))
        {
            var ph = Game.History(p.PlayerId, 0.6f).ToList();
            if (ph.Count >= 2 && Vector2.Distance(ph[0].P, ph[^1].P) > 0.05f) { _placed.Add(p.PlayerId); _exempt[p.PlayerId] = now; }
            return;
        }
        // Spawn and post-meeting placement. The Airship (map 4) lets players pick a spawn point at the
        // start and after every meeting, which teleports them, so it gets a longer grace period.
        bool airship = false;
        try { airship = GameOptionsManager.Instance.CurrentGameOptions.MapId == 4; } catch { }
        if (now - _matchStart < (airship ? 30f : 15f) || now - _meetingEnd < (airship ? 25f : 10f)) return; // shorter grace periods flagged laggy players
        if (_exempt.TryGetValue(p.PlayerId, out var ex) && now - ex < 3f) return;
        if (_ventIn.ContainsKey(p.PlayerId) || p.inVent) return;
        var h = Game.History(p.PlayerId, 0.6f).ToList();
        if (h.Count < 3) return;
        var a = h[0]; var b = h[^1];
        float dt = b.T - a.T; if (dt < 0.3f) return;
        float dist = Vector2.Distance(a.P, b.P);
        float speed = p.MyPhysics != null ? p.MyPhysics.TrueSpeed : 2.5f;
        float allowed = speed * dt * 1.5f + 0.75f;
        // Unvalidated against real lobbies: a big jump (> 8 units) is a strike (B); smaller overspeed,
        // which lag catch-up can cause, is only a hint (C) so it never adds up to a ban-list entry.
        // Hints need a clear margin (a 3.1-vs-3.1 rounding case fired in a real lobby).
        if (dist > allowed + (dist > 8f ? 0f : 1f) && Once($"spd{p.PlayerId}{(int)(now / 5)}"))
            Judge.Flag(p, dist > 8f ? Tier.B : Tier.C,
                dist > 8f ? "teleported" : "moving too fast",
                $"{dist:0.0} units in {dt:0.00}s (walking allows {allowed:0.0})", selfTest);
    }
}
