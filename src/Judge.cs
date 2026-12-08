using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InnerNet;

namespace AmongShieldClient;

internal enum Tier { A, B, C }

// Turns flags into notices, strikes, kicks and ban-list entries.
internal static class Judge
{
    static readonly Dictionary<int, int> _strikes = new();          // clientId -> Tier B count
    static readonly Dictionary<string, float> _lastNotice = new();  // clientId|rule -> time
    static readonly HashSet<int> _removed = new();

    internal static void Flag(PlayerControl p, Tier tier, string rule, string detail, bool selfTest = false, bool attributed = true)
    {
        try
        {
            var c = AmongUsClient.Instance;
            int clientId = p != null && c != null ? c.GetClientIdFromCharacter(p) : -1;
            var cd = c != null && clientId >= 0 ? c.GetClient(clientId) : null;
            string name = p?.Data?.PlayerName ?? cd?.PlayerName ?? "?";
            string fc = cd?.FriendCode ?? p?.Data?.FriendCode ?? "";
            string puidHash = Hash(cd?.ProductUserId ?? p?.Data?.Puid);

            // Never warn about another lobby's host (hosts legitimately send host-only
            // messages, and host-mod lobbies like Town of Host would look like cheating).
            if (c != null && !c.AmHost && clientId >= 0 && clientId == c.HostId) return;
            // Warnings about myself go to the logs only.
            bool onScreen = !(p != null && p == PlayerControl.LocalPlayer && Game.AmHost);

            if (!attributed) tier = Tier.C; // sender can't be proven: never punish
            string action = "notify";
            bool canAct = !selfTest && Game.AmHost && p != null && p != PlayerControl.LocalPlayer && clientId >= 0;

            if (tier == Tier.B && canAct)
            {
                _strikes.TryGetValue(clientId, out var n); _strikes[clientId] = ++n;
                if (n >= Plugin.TierBStrikes.Value) { tier = Tier.A; rule += $" (strike {n})"; }
            }
            if (tier == Tier.A && canAct)
            {
                BanList.Add(name, fc, puidHash, rule);
                action = Enforce(clientId);
            }

            Evidence.Write(new J("flag").S("tier", tier.ToString()).S("rule", rule).S("detail", detail)
                .S("name", name).S("friendCode", fc).S("puidHash", puidHash).N("clientId", clientId)
                .B("selfTest", selfTest).B("attributed", attributed).S("action", action)
                .V("pos", p != null ? p.GetTruePosition() : default));
            Plugin.L.LogWarning($"[{tier}] {name}: {rule} — {detail} ({action}{(selfTest ? ", self-test" : "")})");
            if (onScreen)
                Notice(clientId, rule, $"{(selfTest ? "[self-test] " : "")}{name}: {rule} ({tier}{(action != "notify" ? ", " + action : "")})");
        }
        catch (Exception e) { Plugin.L.LogError(e); }
    }

    static string Enforce(int clientId)
    {
        var mode = Plugin.TierAAction.Value;
        if (mode == "Notify" || _removed.Contains(clientId)) return "notify";
        _removed.Add(clientId);
        AmongUsClient.Instance.KickPlayer(clientId, mode == "Ban");
        return mode == "Ban" ? "banned" : "kicked";
    }

    // Direct pop-up, no de-duplication (used for the shield toggle). Local only.
    internal static void Popup(string text)
    {
        try { var n = HudManager.Instance?.Notifier; if (n != null) n.AddDisconnectMessage("<color=#FF6060>[AmongShield]</color> " + text); }
        catch (Exception e) { Plugin.L.LogWarning("popup: " + e.Message); }
    }

    internal static void Notice(int clientId, string rule, string text)
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        string key = clientId + "|" + rule;
        if (_lastNotice.TryGetValue(key, out var t) && now - t < 10f) return;
        _lastNotice[key] = now;
        var hud = HudManager.Instance;
        if (hud == null) return;
        // Both are local only: nothing here is sent to other players.
        if (Plugin.ChatNotices.Value)
            try { if (hud.Chat != null) hud.Chat.AddChatWarning("[AmongShield] " + text); }
            catch (Exception e) { Plugin.L.LogWarning("chat notice: " + e.Message); }
        // Pop-up (bottom-left, like "X left the game"): visible mid-round, when chat is closed.
        if (Plugin.PopupNotices.Value)
            try { if (hud.Notifier != null) hud.Notifier.AddDisconnectMessage("<color=#FF6060>[AmongShield]</color> " + text); }
            catch (Exception e) { Plugin.L.LogWarning("popup notice: " + e.Message); }
    }

    // ---- Listed players joining (checked periodically, because friend codes arrive late) ----
    static readonly HashSet<int> _checkedClients = new();
    static float _nextJoinCheck;
    internal static void CheckJoins()
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now < _nextJoinCheck) return;
        _nextJoinCheck = now + 2f;
        var c = AmongUsClient.Instance;
        if (c == null || c.allClients == null) return;
        foreach (var cd in c.allClients)
        {
            if (cd == null || cd.Id == c.ClientId || _checkedClients.Contains(cd.Id) || string.IsNullOrEmpty(cd.FriendCode)) continue;
            _checkedClients.Add(cd.Id);
            string puidHash = Hash(cd.ProductUserId);
            // Every player's IDs go in the evidence log, so anyone can be listed later by name.
            Evidence.Write(new J("player_seen").S("name", cd.PlayerName).S("friendCode", cd.FriendCode)
                .S("puidHash", puidHash).B("isHost", cd.Id == c.HostId).B("amHost", c.AmHost));
            var hit = BanList.Find(cd.FriendCode, puidHash);
            bool byName = false;
            if (hit == null) { hit = BanList.FindByNameOnly(cd.PlayerName); byName = hit != null; }
            if (hit == null) continue;
            // A name-only entry is a guess (names aren't unique): notice only, never kick. It learns
            // the real IDs on this first sighting, so later sightings match by ID.
            if (byName) BanList.Learn(hit, cd.FriendCode, puidHash);
            string action = Game.AmHost && !byName ? Enforce(cd.Id) : "notify";
            Evidence.Write(new J("listed_join").S("name", cd.PlayerName).S("friendCode", cd.FriendCode)
                .S("listedReason", hit.Reason).S("listedOn", hit.Date).B("nameMatch", byName)
                .B("isHost", cd.Id == c.HostId).S("action", action));
            // Listed players are announced in every lobby, even when
            // they are the lobby's host (the host exception applies to cheat flags only).
            string who = cd.Id == c.HostId && !c.AmHost ? " (lobby HOST)" : "";
            Notice(cd.Id, "listed", $"{cd.PlayerName}{who} is on your list ({hit.Reason}, {hit.Date}){(byName ? " [name match]" : "")} ({action})");
        }
    }

    internal static void ResetMatch() { _strikes.Clear(); }

    internal static string Hash(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(s)))[..16].ToLowerInvariant();
    }
}

// bans.json: everyone who got a Tier A flag while you were host, plus hand-added entries.
// In Notify mode it's a watch list (you get a notice when they join, in any lobby); in Kick/Ban
// mode they are removed on join when you host. An entry with only a Name matches by name
// (notice only) and fills in the friend code/PUID on first sighting. Hand edits are picked up live.
internal static class BanList
{
    internal sealed class Entry
    {
        public string Name { get; set; } = "";
        public string FriendCode { get; set; } = "";
        public string PuidHash { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Date { get; set; } = "";
    }
    static List<Entry> _list = new();
    static string _path;
    static DateTime _stamp;

    internal static void Load(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
            {
                _list = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? new();
                _stamp = File.GetLastWriteTimeUtc(path);
            }
        }
        catch (Exception e) { Plugin.L.LogError($"bans.json unreadable, starting empty: {e.Message}"); _list = new(); }
    }

    // Pick up hand edits made while the game runs (and never overwrite them with a stale copy).
    static void Refresh()
    {
        try { if (_path != null && File.Exists(_path) && File.GetLastWriteTimeUtc(_path) != _stamp) Load(_path); }
        catch { }
    }

    static void Save()
    {
        try
        {
            File.WriteAllText(_path, JsonSerializer.Serialize(_list, new JsonSerializerOptions { WriteIndented = true }));
            _stamp = File.GetLastWriteTimeUtc(_path);
        }
        catch (Exception e) { Plugin.L.LogError(e); }
    }

    internal static Entry Find(string friendCode, string puidHash)
    {
        Refresh();
        return _list.FirstOrDefault(e => (!string.IsNullOrEmpty(friendCode) && e.FriendCode == friendCode) ||
                                         (!string.IsNullOrEmpty(puidHash) && e.PuidHash == puidHash));
    }

    // Entries added by hand with only a Name (no friend code / PUID yet).
    internal static Entry FindByNameOnly(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        Refresh();
        return _list.FirstOrDefault(e => string.IsNullOrEmpty(e.FriendCode) && string.IsNullOrEmpty(e.PuidHash) &&
                                         string.Equals(e.Name?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    internal static void Learn(Entry e, string friendCode, string puidHash)
    {
        if (string.IsNullOrEmpty(friendCode) && string.IsNullOrEmpty(puidHash)) return;
        e.FriendCode = friendCode ?? ""; e.PuidHash = puidHash ?? "";
        Save();
    }

    internal static void Add(string name, string friendCode, string puidHash, string reason)
    {
        if (string.IsNullOrEmpty(friendCode) && string.IsNullOrEmpty(puidHash)) return;
        if (Find(friendCode, puidHash) != null) return;
        _list.Add(new Entry { Name = name, FriendCode = friendCode, PuidHash = puidHash, Reason = reason, Date = DateTime.Now.ToString("yyyy-MM-dd") });
        Save();
    }
}
