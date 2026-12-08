<p align="center">
  <img src="assets/banner.svg" alt="AmongShield Client: the anti-cheat mod for Among Us" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/works%20as-host%20%26%20player-4fd1c5?style=for-the-badge" alt="Works as host and player">
  <img src="https://img.shields.io/badge/mode-detection%20only-805ad5?style=for-the-badge" alt="Detection only">
  <img src="https://img.shields.io/badge/Among%20Us-19.1%20(PC)-3182ce?style=for-the-badge" alt="Among Us 19.1 PC">
  <img src="https://img.shields.io/badge/BepInEx-6%20IL2CPP-2b6cb0?style=for-the-badge" alt="BepInEx 6 IL2CPP">
  <img src="https://img.shields.io/badge/license-GPL--3.0-38a169?style=for-the-badge" alt="GPL-3.0">
  <a href="../../releases"><img src="https://img.shields.io/github/downloads/AmongShieldServer/AmongShield-Client/total?style=for-the-badge&color=dd6b20&label=downloads" alt="Downloads"></a>
</p>

<p align="center">
  A free, open-source <b>BepInEx mod</b> that watches your Among Us lobby for cheaters<br>
  and tells you, privately, who is doing something an honest game can't do.<br><br>
  <b>Host or not.</b> Official servers or custom ones. It only reads what your game already receives.<br><br>
  <a href="#-install"><b>👉 Install (PC)</b></a> &nbsp;·&nbsp;
  <a href="#-what-it-catches"><b>What it catches</b></a> &nbsp;·&nbsp;
  <a href="https://amongshieldserver.github.io/AmongShield/"><b>AmongShield server</b></a>
</p>

---

## ✨ What it is

Most Among Us anti-cheats only work for the **host**. AmongShield Client also protects you when
you're **just a player** in someone else's lobby: if another player speed-hacks, teleports, vents as
a crewmate, fakes their tasks or runs a known cheat menu, you get a private warning naming them.

- 🔒 **Detection only.** The anti-cheat sends nothing of its own and changes nothing other players see.
- 👀 **Private notices.** Warnings appear only on your screen (chat warning + pop-up). Nobody else is told.
- 🦵 **Optional kick/ban as host.** Off by default; turn it on once you trust it.
- 📒 **Watch list.** Players flagged for something impossible are remembered, and you're warned when they join any lobby again.
- 🧾 **Evidence log.** Every flag is written to a log file with the details, so you can check it later.
- 🔦 **Host extra: custom vision.** Set crewmate and impostor vision in 0.05 steps instead of 0.25 ([details](#-host-extra-custom-vision)).

> Want protection that needs **no mod at all** and also hides the impostor from ESP cheats and stops zoom hacks?
> Play on the **[AmongShield server](https://amongshieldserver.github.io/AmongShield/)**. The client mod and the server work well together.

---

## 🔎 What it catches

| Cheat | As a player | As host |
|---|:-:|:-:|
| Known cheat menus announcing themselves (Sicko, AmongUsMenu, KillNetwork, ModMenuCrew) | ✅ | ✅ |
| Message flooding (lag / freeze attacks) and messages the game never sends | ✅ | ✅ |
| Speed hacks and teleporting | ✅ | ✅ |
| Moving during a meeting | ✅ | ✅ |
| Venting, shapeshifting, vanishing or protecting without the role | ✅ * | ✅ |
| Skipping cooldowns (vents, shapeshift, vanish, kills) and overstaying ability limits | ✅ | ✅ |
| Kills from too far away, by a crewmate, or while dead | ✅ * | ✅ |
| Fake or instant task completion, tasks done across the map, impostors doing tasks | ✅ * | ✅ |
| Gameplay actions in the pre-game lobby | ✅ | ✅ |
| Spam, chatting mid-round while alive, oversized messages | ✅ | ✅ |
| Fake names, level spoofing, spoofed platform | ✅ | ✅ |
| Reporting a living player or from across the map | | ✅ |
| Votes from dead players, double votes | | ✅ |
| Sabotage by crewmates, forced sabotages, repairs from across the map | | ✅ |
| Players sending messages only the host may send | | ✅ |

Some checks need the host because those requests only ever reach the host.

\* **Role checks as a player** run on Innersloth's official regions only. Some custom servers
(including AmongShield) and modded hosts deliberately tell players fake roles, which would cause false
flags. You can turn them on anyway with `TrustCustomServerRoles`.

### How sure is it?
| Tier | Meaning | What happens |
|---|---|---|
| **A** | Impossible for an unmodded game (e.g. a crewmate venting) | Notice + watch list. As host: optional kick/ban |
| **B** | Almost certainly cheating, but lag could explain one | Notice. As host, 3 strikes count as a Tier A |
| **C** | A hint only | Notice, never acted on |

As a player you see other players a fraction of a second late, so position-based proof (reach, task
spots) is capped at Tier B there.

---

## 🔦 Host extra: custom vision

The game's menu only moves vision in 0.25 steps. When you **host**, AmongShield Client lets you set it in
**0.05 steps** (0.25x to 5x), right from the lobby:

| Key | Does |
|---|---|
| `[` / `]` | Lower / raise **crewmate** vision |
| `Shift` + `[` / `]` | Lower / raise **impostor** vision |

The lobby menu's Vision settings also move in 0.05 steps. Your values are saved and re-applied in every
lobby you host. It uses the game's own settings, so every player gets the vision you chose with no mod
needed on their side.

It's **off on Innersloth's official servers** unless you turn on `AllowOnOfficialServers`: vision values
between the normal 0.25 steps are unusual there and could be seen as tampering.

---

## 📥 Install

**PC only** (Steam, Epic or itch.io). Consoles and phones can't run mods; use the
[AmongShield server](https://amongshieldserver.github.io/AmongShield/) there instead.

1. Install **BepInEx 6 (IL2CPP, Windows x64)** into your Among Us folder
   ([BepInEx builds](https://builds.bepinex.dev/projects/bepinex_be)) and start the game once, so BepInEx finishes setting up.
2. Download **`AmongShieldClient.dll`** from the [latest release](../../releases/latest).
3. Put it in `Among Us\BepInEx\plugins\`.
4. Start Among Us. You'll see `AmongShield Client ... loaded` in the BepInEx console.

To remove it, delete the DLL.

---

## ⚙️ Settings

`Among Us\BepInEx\config\amongshield.client.cfg` (created on first start):

| Setting | Default | What it does |
|---|---|---|
| `TierAAction` | `Notify` | As host: `Notify`, `Kick` or `Ban` on a Tier A flag |
| `TierBStrikes` | `3` | As host: Tier B flags that count as one Tier A |
| `ChatNotices` / `PopupNotices` | `true` | Where your private warnings appear |
| `SuspiciousLevel` | `1000` | Levels above this get a hint |
| `TrustCustomServerRoles` | `false` | Run role checks as a player on custom servers too |
| `HostVision.Enabled` | `true` | The custom vision keys and 0.05 menu steps when you host |
| `HostVision.AllowOnOfficialServers` | `false` | Also allow custom vision on Innersloth's official servers |
| `CrewVision` / `ImpostorVision` | `0` | Your saved vision values (0 = use the lobby menu value) |

Files in `BepInEx\config\AmongShield\`:
- `evidence.jsonl` is the log of every flag.
- `bans.json` is your watch list. You can add a player by hand with just a `"Name"`; their IDs are filled in when they're next seen.

---

## ❓ FAQ

**Will this get me banned?** It only reads what your game receives and sends nothing new, like any
client-side HUD mod. As host, the optional kick uses the game's own kick. Use mods at your own risk; see Innersloth's terms.

**Can it be wrong?** Tier A checks are things an unmodded game can't do, but bad lag and modded hosts
(custom-role lobbies like Town of Host) can confuse any anti-cheat. That's why the default is
**Notify**, why lag-prone checks are Tier B/C, and why warnings about a lobby's host are never shown.

**Does it work in modded lobbies?** It's built for normal Among Us. In custom-role lobbies expect some
noise and keep it on Notify.

---

## 🛠️ Build from source

```
dotnet build -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Among Us"
```
`GameDir` must point at an Among Us folder with BepInEx installed and started once. The DLL is written to `bin\Release\`.

---

## 🙏 Credits & license

- Cheat-menu identifiers and host-only sabotage values: facts from
  [BetterAmongUs](https://github.com/D1GQ/BetterAmongUs) (GPL-3.0).
- Built on [BepInEx](https://github.com/BepInEx/BepInEx) and [Harmony](https://github.com/pardeike/Harmony).

AmongShield Client is free software under the **[GNU GPL v3](LICENSE)**.

<sub>Not affiliated with or endorsed by Innersloth. Among Us is a trademark of Innersloth LLC.</sub>
