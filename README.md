# Underrail Modular Mod Framework

A modular C# (.NET Framework 4.0 / Harmony) mod loader and module framework for **Underrail** that patches the game at runtime without modifying `underrail.exe`.

## Project Structure

- `src/Core/` -> `UnderrailModFramework.dll`: `IUnderrailModule` contract, JSON configuration utilities, file logger, and `UnderrailGameApi` (centralized reflection bridge to Underrail's obfuscated internals).
- `src/Loader/` -> `UnderrailModLoader.exe`: 32-bit (x86) Large Address Aware launcher that loads `underrail.exe`, discovers and initializes enabled modules from `UnderrailMods/modules.json`, and starts the game.
- `src/Modules/AlliesFriendlyFire/` -> First module: configurable friendly-fire hit tolerance for allies during turn-based combat.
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

## Creating New Modules

1. Create a folder `src/Modules/<YourModuleName>/`.
2. Implement `UnderrailModFramework.IUnderrailModule`.
3. Run `.\build.ps1` and `.\install.ps1` — all modules under `src/Modules/` are compiled and packaged automatically.

## Logs

Runtime and module logs are written to:
`<UnderrailGameDir>\UnderrailMods\logs\modloader.log`
