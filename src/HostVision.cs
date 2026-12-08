using System;
using System.Globalization;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;

namespace AmongShieldClient;

// Host extra: custom vision in 0.05 steps (the vanilla menu only allows 0.25 steps).
//   [ / ]          crewmate vision -/+ 0.05
//   Shift + [ / ]  impostor vision -/+ 0.05
// Only when you host, only in the lobby. The values are saved in the config ([HostVision], 0 = leave
// the menu value alone) and re-applied every 2 s in the lobby, so the vanilla menu can't undo them.
// The lobby menu's own Vision settings also move in 0.05 steps.
// Off on Innersloth's official servers unless AllowOnOfficialServers is on: values between the
// normal 0.25 steps are unusual there and could be seen as tampering.
internal static class HostVision
{
    const float Step = 0.05f, Min = 0.25f, Max = 5f;

    internal static bool Active =>
        Plugin.HostVisionEnabled.Value && Game.AmHost && Game.InLobby
        && (Plugin.HostVisionOnOfficial.Value || !OfficialServer());

    internal static bool OfficialServer()
    {
        try
        {
            var cur = ServerManager.Instance?.CurrentRegion?.Name;
            if (string.IsNullOrEmpty(cur)) return true;
            foreach (var r in ServerManager.DefaultRegions) if (r != null && r.Name == cur) return true;
            return false;
        }
        catch { return true; }
    }

    static string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture) + "x";

    static void Adjust(BepInEx.Configuration.ConfigEntry<float> entry, FloatOptionNames opt, string label, float delta)
    {
        var o = GameOptionsManager.Instance?.CurrentGameOptions;
        if (o == null) return;
        float cur = entry.Value > 0 ? entry.Value : o.GetFloat(opt);
        float next = Mathf.Clamp(Mathf.Round((cur + delta) / Step) * Step, Min, Max);
        entry.Value = next;
        Apply(force: true);
        Judge.Popup($"{label} vision: <color=#FFFF80>{F(next)}</color>");
    }

    static float _nextApply;
    internal static void Apply(bool force = false)
    {
        if (!Active) return;
        float now = Time.realtimeSinceStartup;
        if (!force && now < _nextApply) return;
        _nextApply = now + 2f;
        var o = GameOptionsManager.Instance?.CurrentGameOptions;
        if (o == null) return;
        bool changed = Set(o, FloatOptionNames.CrewLightMod, Plugin.CrewVision.Value);
        changed |= Set(o, FloatOptionNames.ImpostorLightMod, Plugin.ImpostorVision.Value);
        if (changed) GameManager.Instance?.LogicOptions?.SyncOptions();
    }

    static bool Set(IGameOptions o, FloatOptionNames opt, float want)
    {
        if (want <= 0) return false;
        want = Mathf.Clamp(want, Min, Max);
        if (Mathf.Abs(o.GetFloat(opt) - want) < 0.001f) return false;
        o.SetFloat(opt, want);
        return true;
    }

    internal static void Keys()
    {
        if (!Active) return;
        bool down = Input.GetKeyDown(KeyCode.LeftBracket), up = Input.GetKeyDown(KeyCode.RightBracket);
        if (!down && !up) return;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        float d = up ? Step : -Step;
        if (shift) Adjust(Plugin.ImpostorVision, FloatOptionNames.ImpostorLightMod, "Impostor", d);
        else Adjust(Plugin.CrewVision, FloatOptionNames.CrewLightMod, "Crewmate", d);
    }
}

internal static class HostVisionPatches
{
    // The lobby menu's Crewmate/Impostor Vision settings move by 0.05 instead of 0.25.
    [HarmonyPatch(typeof(NumberOption), nameof(NumberOption.UpdateValue))]
    [HarmonyPrefix]
    static void FineMenuSteps(NumberOption __instance)
    {
        try
        {
            if (__instance == null || !Plugin.HostVisionEnabled.Value) return;
            if (!Plugin.HostVisionOnOfficial.Value && HostVision.OfficialServer()) return;
            var n = __instance.floatOptionName;
            if ((n == FloatOptionNames.CrewLightMod || n == FloatOptionNames.ImpostorLightMod) && __instance.Increment > 0.051f)
                __instance.Increment = 0.05f;
        }
        catch (Exception e) { Plugin.L.LogWarning("vision menu: " + e.Message); }
    }

    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    [HarmonyPostfix]
    static void Update(HudManager __instance)
    {
        try
        {
            var chat = __instance.Chat;
            bool typing = chat != null && (chat.IsOpenOrOpening
                || (chat.freeChatField != null && chat.freeChatField.textArea != null && chat.freeChatField.textArea.hasFocus));
            if (!typing) HostVision.Keys();
            HostVision.Apply();
        }
        catch (Exception e) { Plugin.L.LogWarning("host vision: " + e.Message); }
    }
}
