# Underrail Modular Mod Framework

A modular C# (.NET Framework 4.0 / Harmony) mod loader and module framework for **Underrail** that patches the game at runtime without modifying `underrail.exe`.

## Project Structure

- `src/Core/` -> `UnderrailModFramework.dll`: `IUnderrailModule` contract, JSON configuration utilities, file logger, `UnderrailGameApi`, and `UnderrailCompanionApi` (centralized reflection bridge to Underrail's obfuscated internals).
- `src/Loader/` -> `UnderrailModLoader.exe`: 32-bit (x86) Large Address Aware launcher that loads `underrail.exe`, discovers and initializes enabled modules from `UnderrailMods/modules.json`, and starts the game.
- `src/Modules/AlliesFriendlyFire/` -> Configurable friendly-fire hit tolerance and random overhead barks for allies during turn-based combat.
- `src/Modules/DogCompanion/` -> Recruitable dog companion outside the player's quarters on SGS Level 5 using Underrail's Heavy Duty `FollowTarget` AI, level scaling, native command dialogue, and doctor revival.
- `build.ps1` -> Compiles the framework, loader, and all modules into `dist/` using Windows' built-in .NET Framework 4.0 `csc.exe`.
- `install.ps1` -> Deploys `dist/` into your Underrail installation directory while preserving existing user configuration files.

---

## Building and Installing

From PowerShell in the repository root:

```powershell
.\build.ps1
.\install.ps1
```

Launch the game with mods enabled using:
`D:\SteamLibrary\steamapps\common\Underrail\UnderrailModLoader.exe`

> **Steam Tip:** You can also set Underrail's Steam Launch Options to:
> `"D:\SteamLibrary\steamapps\common\Underrail\UnderrailModLoader.exe" %command%`

---

## Managing Modules (`UnderrailMods/modules.json`)

On first launch, the loader creates `UnderrailMods/modules.json`:

```json
{
  "AutoDiscoverNewModules": true,
  "Modules": [
    {
      "Id": "AlliesFriendlyFire",
      "Enabled": true,
      "LoadOrder": 100
    },
    {
      "Id": "DogCompanion",
      "Enabled": true,
      "LoadOrder": 100
    }
  ]
}
```

- Set `"Enabled": false` to disable any module without deleting its DLL.
- New module DLLs placed under `UnderrailMods/Modules/<ModuleName>/` are auto-discovered when `AutoDiscoverNewModules` is `true`.

---

## Modules

### 1. `AlliesFriendlyFire`

Prevents allied NPCs from immediately turning hostile when accidentally hit by the player during turn-based combat, and makes them shout random overhead barks (such as `"Hey!"`, `"Stop!"`, `"Are you blind!?"`, `"I will kill you next time!"`, `"Clown!"`, and `"Dumbass!!"`).

Configuration file (auto-generated at `UnderrailMods/Modules/AlliesFriendlyFire/config.json`):

```json
{
  "HitsToTurnHostile": 3,
  "OnlyInCombat": true,
  "ResetOnCombatEnd": true,
  "HostileOnKill": true,
  "MinRelationLevel": 3,
  "MultiHitCooldownMs": 150,
  "ShowCombatLogWarnings": true,
  "ShowAllyBarks": true,
  "AllyHitBarks": [
    "Hey!",
    "Stop!",
    "Are you blind!?",
    "I will kill you next time!",
    "Clown!",
    "Dumbass!!"
  ],
  "ExcludedFactionIds": []
}
```

- **`HitsToTurnHostile`** *(default `3`)*: Number of hits on the same ally before turning hostile (`3` = hits 1 and 2 are tolerated with combat log warnings; hit 3 triggers hostility; `1` = vanilla behavior).
- **`OnlyInCombat`** *(default `true`)*: Only applies during turn-based combat.
- **`ResetOnCombatEnd`** *(default `true`)*: Resets all per-NPC hit counters when combat ends or a new combat starts.
- **`HostileOnKill`** *(default `true`)*: Killing an ally triggers hostility immediately even if below the hit limit.
- **`MinRelationLevel`** *(default `3`)*: Minimum relation required to be treated as an ally (`2` = Neutral, `3` = Friendly, `4` = Allied).
- **`MultiHitCooldownMs`** *(default `150`)*: Debounce window in milliseconds so multi-pellet/burst hits in the same attack count as 1 hit (set `0` to disable).
- **`ShowCombatLogWarnings`** *(default `true`)*: Displays colored warnings in Underrail's in-game combat log.
- **`ShowAllyBarks`** *(default `true`)*: Displays a random overhead speech bark above allies when hit by tolerated friendly fire.
- **`AllyHitBarks`**: Customizable list of random lines allies can shout when hit (avoids repeating the same line back-to-back on the same NPC).
- **`ExcludedFactionIds`** *(default `[]`)*: Optional list of faction IDs that keep vanilla friendly-fire behavior.

---

### 2. `DogCompanion`

Adds a recruitable dog companion right outside your quarters at the start of the game (**South Gate Station, Level 5 / `StationAlpha-Level5`**) powered by Underrail's Heavy Duty DLC companion-following AI (`FollowTarget`).

**Features:**
- **Early Recruitment**: Click the stray dog waiting outside your SGS Level 5 quarters to talk and recruit him.
- **Native Command Dialogue**: Talk to your dog at any time to check his Level/HP/Mode, tell him to **Follow me** or **Wait right here**, toggle **Aggressive / Passive** combat stance, **Pet** him, or **Dismiss** him back to your quarters at SGS Level 5.
- **Cross-Zone Persistence**: Companion state, wait location, and HP are stored directly in Underrail's save-game global properties so they travel cleanly across zones and saves without duplicating entities.
- **Automatic Level Scaling**: Automatically scales level, physical abilities, combat skills, and Max HP to match the player's level.
- **Non-Permanent Death & Universal Doctor Revival**: If your dog falls in combat, he stays downed until you talk to **any doctor** in the game (e.g., Dr. Pasquale at SGS, Dr. Mordre, Dr. Oliver, Formedicator, etc.) and select `"My dog is hurt! Can you heal him?"` to revive and respawn him at full health beside you (also works to heal an injured dog).

Configuration file (auto-generated at `UnderrailMods/Modules/DogCompanion/config.json`):

```json
{
  "DogName": "Rex",
  "UnrecruitedName": "Stray Dog",
  "BlueprintPath": "locale\\creatures\\dog",
  "FollowDistance": 2.5,
  "ScaleWithPlayerLevel": true,
  "HealOnZoneTransition": false,
  "ShowCombatLogMessages": true,
  "DoctorHealDialogLine": "My dog is hurt! Can you heal him?"
}
```

- **`DogName`** *(default `"Rex"`)*: Display name of your dog after recruitment.
- **`UnrecruitedName`** *(default `"Stray Dog"`)*: Display name before recruitment outside your SGS Level 5 quarters.
- **`BlueprintPath`** *(default `"locale\\creatures\\dog"`)*: Underrail entity blueprint path used to spawn the dog.
- **`FollowDistance`** *(default `2.5`)*: Target tile distance maintained by the `FollowTarget` AI behavior while following the player.
- **`ScaleWithPlayerLevel`** *(default `true`)*: Automatically scales the dog's level, core physical abilities, combat skills, and Max HP with the player's level.
- **`HealOnZoneTransition`** *(default `false`)*: If `true`, restores the dog to full HP whenever transitioning to a new zone (only while alive; downed dogs still require a doctor).
- **`ShowCombatLogMessages`** *(default `true`)*: Posts status notifications (recruitment, stance/follow changes, downed warning, doctor revival) to Underrail's combat log.
- **`DoctorHealDialogLine`** *(default `"My dog is hurt! Can you heal him?"`)*: Dialogue choice text injected into doctor conversations when the dog is injured or downed.

---

## Creating New Modules

1. Create a folder `src/Modules/<YourModuleName>/`.
2. Implement `UnderrailModFramework.IUnderrailModule`.
3. Run `.\build.ps1` and `.\install.ps1` — all modules under `src/Modules/` are compiled and packaged automatically.

## Logs

Runtime and module logs are written to:
`<UnderrailGameDir>\UnderrailMods\logs\modloader.log`
