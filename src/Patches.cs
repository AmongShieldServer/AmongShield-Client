using System;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using InnerNet;

namespace AmongShieldClient;

internal static class Patches
{
    // ---- Roles: only from real assignment ----------------------------------------------
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    [HarmonyPrefix] static void HostSetRoleStart() => Game.RealSetRoleInProgress = true;
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole))]
    [HarmonyFinalizer] static void HostSetRoleEnd() => Game.RealSetRoleInProgress = false;

    // Only a non-host trusts a received SetRole (it came from the host). On the host, a received
    // SetRole came from a player and is forged; it must never overwrite the real role.
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    [HarmonyPrefix] static void RpcStart(byte callId) { if (callId == (byte)RpcCalls.SetRole && !Game.AmHost) Game.RealSetRoleInProgress = true; }
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
    [HarmonyFinalizer] static void RpcEnd() => Game.RealSetRoleInProgress = false;

    [HarmonyPatch(typeof(RoleManager), nameof(RoleManager.SetRole))]
    [HarmonyPostfix]
    static void RoleSet(PlayerControl targetPlayer, RoleTypes roleType)
    {
        if (targetPlayer == null || !Game.RealSetRoleInProgress) return;
        Game.RecordTrueRole(targetPlayer, roleType);
    }

    // ---- Per-frame: position samples, listed-player joins, timed checks -----------------
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.FixedUpdate))]
    [HarmonyPostfix]
    static void Tick(PlayerControl __instance)
    {
        if (__instance != PlayerControl.LocalPlayer) return;
        try { Game.SampleAll(); Judge.CheckJoins(); Abilities.Tick(); }
        catch (Exception e) { Plugin.L.LogWarning("tick: " + e.Message); }
    }

    // ---- Sabotage requests (only the host processes these) ------------------------------
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.UpdateSystem), typeof(SystemTypes), typeof(PlayerControl), typeof(MessageReader))]
    [HarmonyPrefix]
    static void UpdateSystem(SystemTypes systemType, PlayerControl player, MessageReader msgReader)
    {
        try
        {
            if (msgReader == null || msgReader.BytesRemaining < 1) return;
            byte amount = msgReader.Buffer[msgReader.Offset + msgReader.Position];
            Rules.Sabotage(player, systemType, amount);
        }
        catch (Exception e) { Plugin.L.LogWarning("sabotage: " + e.Message); }
    }

    // ---- New match: forget last match's state -------------------------------------------
    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    [HarmonyPostfix]
    static void NewMatch()
    {
        Judge.ResetMatch();
        Abilities.NewMatch();
        Extra.NewMatch();
        Game.ResetConsoles();
        Evidence.Write(new J("match_start").S("ship", ShipStatus.Instance != null ? ShipStatus.Instance.name : "?")
            .N("consoles", Game.Consoles().Count)
            .N("killCooldown", Abilities.Opt(FloatOptionNames.KillCooldown, -1)).N("killReach", Abilities.KillReach()));
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    [HarmonyPostfix]
    static void GameEnd() => Game.ResetRoles();

    // Every kill this client's game applies (host or not): start that killer's cooldown.
    // A kill blocked by a Guardian Angel also resets the impostor's cooldown in Among Us.
    [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.MurderPlayer))]
    [HarmonyPostfix]
    static void Murder(PlayerControl __instance, MurderResultFlags resultFlags)
    {
        if ((resultFlags & (MurderResultFlags.Succeeded | MurderResultFlags.FailedProtected)) != 0) Abilities.KillHappened(__instance);
    }
}
