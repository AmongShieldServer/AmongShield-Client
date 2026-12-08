using System;
using HarmonyLib;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InnerNet;

namespace AmongShieldClient;

// Reads every RPC as it arrives, before the game processes it. Read-only: nothing is blocked,
// changed or sent.
internal static class NetTap
{
    internal static uint ReadPacked(Il2CppStructArray<byte> buf, ref int p, int end)
    {
        uint v = 0; int shift = 0;
        while (p < end)
        {
            byte b = buf[p++];
            v |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
            if (shift > 28) break;
        }
        return v;
    }

    // Who it is about: the owner of the object the RPC targets. Only player-owned objects can be
    // attributed; RPCs on host- or server-owned objects (ship, meeting, player info) have no provable sender.
    // Note for non-hosts: the server doesn't say who SENT a message, so an RPC the host sends on a
    // player's object (an approved kill or shapeshift) is attributed to that player. The checks
    // only use such messages for things that are wrong no matter who sent them.
    [ThreadStatic] internal static bool FromServer;
    static PlayerControl SenderOf(uint netId, out bool attributed)
    {
        attributed = false;
        FromServer = false;
        var c = AmongUsClient.Instance;
        if (c?.allObjects == null || !c.allObjects.allObjectsFast.TryGetValue(netId, out var obj) || obj == null) return null;
        if (obj.OwnerId == -2) { FromServer = true; return null; } // server-owned (e.g. LobbyBehaviour, MeetingHud)
        var pc = obj.TryCast<PlayerControl>(); if (pc != null) { attributed = true; return pc; }
        var ph = obj.TryCast<PlayerPhysics>(); if (ph != null) { attributed = true; return ph.myPlayer; }
        var nt = obj.TryCast<CustomNetworkTransform>(); if (nt != null) { attributed = true; return nt.myPlayer; }
        var npi = obj.TryCast<NetworkedPlayerInfo>(); if (npi != null) return npi.Object; // about this player, not provably from them
        return null;
    }

    // HandleGameData(parentReader) is the patchable entry for game data; it holds a batch of
    // sub-messages [u16 len][u8 tag][body]. The bytes are read without moving the reader.
    [HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.HandleGameData))]
    [HarmonyPrefix]
    static void Incoming(MessageReader parentReader)
    {
        try
        {
            if (parentReader == null) return;
            var buf = parentReader.Buffer;
            int q = parentReader.Offset + parentReader.Position, end = parentReader.Offset + parentReader.Length;
            while (q + 3 <= end)
            {
                int slen = buf[q] | buf[q + 1] << 8; byte stag = buf[q + 2];
                int s = q + 3, sEnd = Math.Min(end, s + slen);
                if (stag == 2 && sEnd - s >= 2)
                {
                    int r = s;
                    uint netId = ReadPacked(buf, ref r, sEnd);
                    byte call = buf[r++];
                    var sender = SenderOf(netId, out bool attributed);
                    // Non-host: a received SetRole comes from the host, so it is the role the host assigned.
                    // Recorded here because the game applies it later in a coroutine.
                    if (call == (byte)RpcCalls.SetRole && !Game.AmHost && sender != null && sEnd - r >= 2)
                        Game.RecordTrueRole(sender, (AmongUs.GameOptions.RoleTypes)(ushort)(buf[r] | buf[r + 1] << 8));
                    // Server messages aren't player actions, EXCEPT player requests on the MeetingHud, which
                    // the server owns: votes and overrules from players arrive on it.
                    bool meetingRequest = call == (byte)RpcCalls.CastVote || call == (byte)RpcCalls.QueueOverruleVotes;
                    if (sender != PlayerControl.LocalPlayer && (!FromServer || meetingRequest))
                        Rules.OnRpc(sender, attributed, call, buf, r, sEnd, selfTest: false);
                }
                q = sEnd;
            }
        }
        catch (Exception e) { Plugin.L.LogWarning("in: " + e.Message); }
    }
}
