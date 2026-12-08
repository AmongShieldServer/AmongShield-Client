using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AmongShieldClient;

// AmongShield Client: a detection-only anti-cheat for Among Us that works whether you host or not.
// It only reads what your game receives. It sends nothing of its own and changes nothing other
// players see; as host it can optionally kick or ban with the game's own kick button.
// Host extra (HostVision.cs): custom crewmate/impostor vision in 0.05 steps, using the game's own settings.
[BepInPlugin(Id, "AmongShield Client", Version)]
public class Plugin : BasePlugin
{
    public const string Id = "amongshield.client";
    public const string Version = "1.0.0";

    internal static ManualLogSource L;
    internal static ConfigEntry<string> TierAAction;
    internal static ConfigEntry<int> TierBStrikes;
    internal static ConfigEntry<bool> ChatNotices;
    internal static ConfigEntry<bool> PopupNotices;
    internal static ConfigEntry<int> SuspiciousLevel;
    internal static ConfigEntry<bool> TrustCustomServerRoles;
    internal static ConfigEntry<bool> HostVisionEnabled;
    internal static ConfigEntry<bool> HostVisionOnOfficial;
    internal static ConfigEntry<float> CrewVision;
    internal static ConfigEntry<float> ImpostorVision;

    public override void Load()
    {
        L = Log;
        TierAAction = Config.Bind("Enforcement", "TierAAction", "Notify",
            new ConfigDescription("What to do when you HOST and a player gets a Tier A flag (impossible for an unmodded game). " +
                "Notify = private notice + log only. Kick / Ban = remove the player. As a non-host it is always Notify.",
                new AcceptableValueList<string>("Notify", "Kick", "Ban")));
        TierBStrikes = Config.Bind("Enforcement", "TierBStrikes", 3,
            "Tier B flags (very unlikely, but lag could explain one) needed before a player is treated as Tier A (host only).");
        ChatNotices = Config.Bind("Notices", "ChatNotices", true,
            "Show flags as private chat warnings (only you see them).");
        PopupNotices = Config.Bind("Notices", "PopupNotices", true,
            "Also show flags as a bottom-left pop-up (only you see them), so they appear mid-round while chat is closed.");
        SuspiciousLevel = Config.Bind("Checks", "SuspiciousLevel", 1000,
            "Levels above this get a hint (Tier C). Levels are self-reported and can't be verified.");
        TrustCustomServerRoles = Config.Bind("Checks", "TrustCustomServerRoles", false,
            "As a non-host, run role checks (venting, killing, tasks by role) on custom servers too. Off by default: " +
            "some servers (AmongShield) and modded hosts tell players fake roles on purpose, which would cause false flags.");
        HostVisionEnabled = Config.Bind("HostVision", "Enabled", true,
            "When you host, in the lobby: [ and ] change crewmate vision by 0.05, Shift+[ and Shift+] change impostor vision, " +
            "and the lobby menu's Vision settings move in 0.05 steps instead of 0.25.");
        HostVisionOnOfficial = Config.Bind("HostVision", "AllowOnOfficialServers", false,
            "Also allow custom vision on Innersloth's official servers. Off by default: values between the normal 0.25 steps " +
            "are unusual there and could be seen as tampering. Use at your own risk.");
        CrewVision = Config.Bind("HostVision", "CrewVision", 0f,
            "Crewmate vision when you host (0.25 to 5; 0 = use the lobby menu value). Changed in-game with [ and ].");
        ImpostorVision = Config.Bind("HostVision", "ImpostorVision", 0f,
            "Impostor vision when you host (0.25 to 5; 0 = use the lobby menu value). Changed in-game with Shift+[ and Shift+].");

        var dir = Path.Combine(Paths.ConfigPath, "AmongShield");
        Directory.CreateDirectory(dir);
        Evidence.Init(Path.Combine(dir, "evidence.jsonl"));
        BanList.Load(Path.Combine(dir, "bans.json"));
        Evidence.Write(new J("session").S("version", Version).S("game", Application.version).S("tierA", TierAAction.Value));

        // Patch only in a lobby, match or Freeplay; the main menu (sign-in, matchmaking) stays untouched.
        SceneManager.add_sceneLoaded((Action<Scene, LoadSceneMode>)OnScene);
        L.LogInfo($"AmongShield Client {Version} loaded (active in lobbies and games). Tier A action as host: {TierAAction.Value}");
    }

    static Harmony _h;
    static void OnScene(Scene scene, LoadSceneMode mode)
    {
        try
        {
            if (scene.name == "MainMenu" && _h != null)
            {
                _h.UnpatchSelf(); _h = null;
                L.LogInfo("inactive (main menu)");
                return;
            }
            if (_h != null || (scene.name != "OnlineGame" && scene.name != "Tutorial")) return;
            _h = new Harmony(Id);
            HookSafety.PatchAllSafe(_h, typeof(NetTap), typeof(Patches), typeof(HostVisionPatches));
            L.LogInfo($"active (scene {scene.name})");
        }
        catch (Exception e) { L.LogError(e); }
    }
}
