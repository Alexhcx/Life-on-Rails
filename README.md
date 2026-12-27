# Life on Rails — Underrail Modular Mod Framework

A modular C# (.NET Framework 4.0 / Harmony) mod loader and module framework for **Underrail** that patches the game at runtime without modifying `underrail.exe`.

## Project Structure

- `src/Core/` -> `UnderrailModFramework.dll`: `IUnderrailModule` contract, JSON configuration utilities, file logger, `UnderrailGameApi`, `UnderrailCompanionApi`, `UnderrailHumanCompanionApi`, `UnderrailXpApi`, and `UnderrailAiApi` (centralized reflection bridge to Underrail's obfuscated internals).
- `src/Loader/` -> `UnderrailModLoader.exe`: 32-bit (x86) Large Address Aware launcher that loads `underrail.exe` (or chains automatically into BepInEx when installed), discovers and initializes enabled modules from `UnderrailMods/modules.json`, and starts the game.
- `src/Modules/advancedTatics/` -> Improves combat movement for enemies and active companions, manages soldier ammunition, and adds weapon, grenade, consumable and combo decisions. Only hostile soldiers receive temporary abilities.
- `src/Modules/AlliesFriendlyFire/` -> Configurable friendly-fire hit tolerance and random overhead barks for allies during turn-based combat.
- `src/Modules/CompanionHud/` -> Native companion portrait, resource bars, status effects, orders, visible target and current action below the player HUD.
- `src/Modules/DogCompanion/` -> Recruitable dog companion outside the player's quarters on SGS Level 5 using Underrail's Heavy Duty `FollowTarget` AI, level scaling, native command dialogue, loot pack, and doctor revival.
- `src/Modules/gunslingerAlly/` -> Vance, a recruitable **Gunslinger** with live visual equipment swapping, native side-by-side Paperdoll & Inventory UI, archetype gear restrictions, level-gated feats, real ammo/consumables, and single-active-companion swapping with `DogCompanion`.
- `src/Modules/KillXpThreshold/` -> Configurable minimum player damage percentage (default `25%`) required to earn Classic kill XP when any NPC or companion kills an enemy.
- `src/Modules/RandomEnemyTargeting/` -> Makes hostile enemies pick their combat target randomly among valid targets instead of always focusing the closest or first target in sight.
- `build.ps1` -> Compiles the framework, loader, and all modules into `dist/` using Windows' built-in .NET Framework 4.0 `csc.exe`.
- `install.ps1` -> Deploys `dist/` into your Underrail installation directory while preserving existing user configuration files.
- `LICENSE` -> GNU General Public License v3.0 (GPL-3.0).
- `THIRD_PARTY_LICENSES.md` -> Licenses and attributions for bundled libraries (`0Harmony.dll` / MonoMod / Mono.Cecil) and external tools.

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

## Compatibility with BepInEx & Third-Party Plugins (e.g. White Grey's Flippy Switchy)

`UnderrailModLoader.exe` automatically supports running alongside **BepInEx (.NET Framework Launcher)** and BepInEx plugins such as **White Grey's Flippy Switchy Underrail Plugin**, without bundling any third-party files.

You can install BepInEx in either of two layouts:

1. **Organized inside `UnderrailMods/Modules/` (Recommended — keeps the game root clean):**
   - Create a subfolder such as `UnderrailMods/Modules/FlippySwitchy/` and place `BepInEx.NET.Framework.Launcher.exe` and the `BepInEx/` directory inside it (no loose BepInEx/Harmony/Mono DLLs needed in the Underrail root folder).
   - `UnderrailModLoader.exe` automatically redirects `BepInEx.Paths` (`config/`, `plugins/`, `patchers/`, `core/`, `cache/`, and `LogOutput.log`) to that subfolder while keeping `GameRootPath` pointed at the Underrail root directory.
2. **Legacy root layout:**
   - Extract BepInEx directly into the Underrail root folder (`BepInEx.NET.Framework.Launcher.exe`, `BepInEx/`, etc.) as instructed by its author.

Then install this mod framework using `.\install.ps1` and always launch the game via **`UnderrailModLoader.exe`**.

When `UnderrailModLoader.exe` detects a BepInEx installation (`BepInEx.NET.Framework.Launcher.exe` + `BepInEx/core/0Harmony.dll`), it automatically:
- Shares BepInEx's single `0Harmony.dll` (HarmonyX) instance across both BepInEx plugins and all `UnderrailMods` modules (preventing dual-Harmony detour conflicts).
- Allocates the BepInEx console window when `[Logging.Console] Enabled = true` in `BepInEx/config/BepInEx.cfg`.
- Chains into BepInEx's preloader and plugin chainloader so `FlippySwitchy` and other BepInEx plugins initialize normally.
- Loads all enabled `UnderrailMods` modules (`advancedTatics`, `AlliesFriendlyFire`, `CompanionHud`, `DogCompanion`, `gunslingerAlly`, `KillXpThreshold`, `RandomEnemyTargeting`) onto the same `underrail.exe` assembly right before the game starts.

> To disable BepInEx without deleting its files, set `"EnableBepInEx": false` in `UnderrailMods/modules.json` (or pass `--no-bepinex` to `UnderrailModLoader.exe`).

---

## Managing Modules (`UnderrailMods/modules.json`)

On first launch, the loader creates `UnderrailMods/modules.json`:

```json
{
  "AutoDiscoverNewModules": true,
  "EnableBepInEx": true,
  "Modules": [
    {
      "Id": "advancedTatics",
      "Enabled": true,
      "LoadOrder": 100
    },
    {
      "Id": "AlliesFriendlyFire",
      "Enabled": true,
      "LoadOrder": 100
    },
    {
      "Id": "CompanionHud",
      "Enabled": true,
      "LoadOrder": 100
    },
    {
      "Id": "DogCompanion",
      "Enabled": true,
      "LoadOrder": 100
    },
    {
      "Id": "gunslingerAlly",
      "Enabled": true,
      "LoadOrder": 100
    },
    {
      "Id": "KillXpThreshold",
      "Enabled": true,
      "LoadOrder": 100
    },
    {
      "Id": "RandomEnemyTargeting",
      "Enabled": true,
      "LoadOrder": 100
    }
  ]
}
```

- Set `"EnableBepInEx": false` to disable BepInEx / third-party BepInEx plugins and run `UnderrailMods` in standalone mode without deleting any files.
- Set `"Enabled": false` on any module entry to disable that module without deleting its DLL.
- New module DLLs placed under `UnderrailMods/Modules/<ModuleName>/` are auto-discovered when `AutoDiscoverNewModules` is `true` (BepInEx folders placed in `UnderrailMods/Modules/` are automatically ignored during framework module scanning).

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
- **Native Command Dialogue & Companion Loot Pack**: Talk to your dog at any time to inspect his Level, HP, Pack weight, all 7 Abilities (`STR/DEX/AGI/CON/PER/WIL/INT`, showing `Base (Effective)` when buffed/debuffed), and Skills in Underrail character-sheet format (`Base (Effective)` for `Melee`, `Dodge`, `Evasion`, `Stealth`), **Open his Pack** (native Underrail storage UI with drag-and-drop, shift-click quick transfer, stack splitting, live weight indicator in the window title, save-game persistence across zones/saves, and a configurable carry weight limit — **`20.0`** by default; if the dog falls in combat, vanilla creature drops are suppressed and **only** the items in his pack drop onto his corpse without duplication), tell him to **Follow me** or **Wait right here** (sits cleanly when waiting and stays standing smoothly while following), toggle **Aggressive / Passive** combat stance, **Pet** him, or **Dismiss** him back to your quarters at SGS Level 5.
- **Cross-Zone Persistence**: Companion state, wait location, and HP are stored directly in Underrail's save-game global properties so they travel cleanly across zones and saves without duplicating entities.
- **Passive mode:** Rex holds fire when hostiles approach, even in stealth. He keeps following or waiting and can still retreat on command. Select **Aggressive** to resume automatic attacks.
- **Switch places with me.** After recruiting Rex, choose this dialogue option on foot outside combat to exchange tiles with him, even in a blocked corridor. Rex keeps following or waits at his new position.
- **Vehicle / Jet Ski Support**: Automatically despawns the dog (preserving HP and following state) whenever you board a jet ski or vehicle and keeps him despawned across waterway transitions until you disembark onto land, where he immediately respawns at your side.
- **Core City Gauntlet Exclusion**: Prevents the dog from entering the Core City Gauntlet competition (`cc_enterGauntlet`, `cc_g1`–`cc_g8`, `cc_gfin`). Entering the Gauntlet automatically switches him to **Waiting** mode at the Gauntlet building reception (`cc13`), where he sits waiting for you until you return.
- **Synchronized Stealth**: When `MatchPlayerStealth` is enabled (`true` by default), the dog automatically enters and exits Underrail's native Stealth Mode (including the pulsing dark translucent stealth visual effect) whenever you toggle stealth while he is following you, using his own `Stealth` skill.
- **Panic Mode & Combat Retreat Hotkey**:
  - **Panic Mode**: When the dog drops to or below `PanicHealthPercent` HP (`25%` by default) during combat, he automatically receives Underrail's native **Fear** status for `PanicFearDurationTurns` (`2` turns by default) and flees from danger (triggers once per combat).
  - **Combat Retreat Hotkey**: Press `RetreatHotkey` (default `K`, works only in combat) to make the player shout `"Get back, <DogName>!"` overhead and order the dog to retreat to your side and stay close instead of charging enemies (press again to resume attacking; resets automatically when combat ends).
- **Level-1 Baseline, Configurable Stats & Player-Style Health Scaling**: Starts at **Level 1** with configurable **`BaseHealth`** (`30` by default, matching the player's base health and using Underrail's native player Constitution bonus and per-level health formula), curated default companion abilities (`STR 7, DEX 8, AGI 10, CON 6, PER 3, WIL 3, INT 3`), and base skills (`Melee 5, Dodge 10, Evasion 10, Stealth 8`). When added to an existing save (or as you level up), automatically scales up to match the player's level. Base health, base abilities, base skills, HP multiplier, and per-level growth are all customizable in `config.json`.
- **Non-Permanent Death & Universal Doctor Revival**: If your dog falls in combat, he stays downed until you talk to **any doctor** in the game (e.g., Dr. Pasquale at SGS, Dr. Mordre, Dr. Oliver, Formedicator, etc.) and select `"My dog is hurt! Can you heal him?"` to revive and respawn him at full health beside you (also works to heal an injured dog).
- **Single Active Companion Swap**: When `gunslingerAlly` is also enabled, only **one** companion follows you at a time. Recruiting or telling Rex to follow sends Vance home (by default, the SGS Level 3 cantina) with his HP, gear, and inventory preserved.

Configuration file (auto-generated at `UnderrailMods/Modules/DogCompanion/config.json`):

```json
{
  "DogName": "Rex",
  "UnrecruitedName": "Stray Dog",
  "BlueprintPath": "locale\\creatures\\dog",
  "FollowDistance": 2.5,
  "ScaleWithPlayerLevel": true,
  "BaseLevel": 1,
  "BaseHealth": 30,
  "SkillPointsPerLevel": 5,
  "EnableAbilityPointProgression": true,
  "AbilityPointOrder": [
    "Agility",
    "Agility",
    "Dexterity",
    "Dexterity",
    "Constitution",
    "Strength"
  ],
  "HealthMultiplier": 1.0,
  "BaseAbilities": {
    "Strength": 7,
    "Dexterity": 8,
    "Agility": 10,
    "Constitution": 6,
    "Perception": 3,
    "Will": 3,
    "Intelligence": 3
  },
  "BaseSkills": {
    "Melee": 5,
    "Dodge": 10,
    "Evasion": 10,
    "Stealth": 8
  },
  "HealOnZoneTransition": false,
  "ShowCombatLogMessages": true,
  "DoctorHealDialogLine": "My dog is hurt! Can you heal him?",
  "MatchPlayerStealth": true,
  "EnablePanicMode": true,
  "PanicHealthPercent": 25,
  "PanicFearDurationTurns": 2,
  "RetreatHotkey": "K",
  "RetreatPlayerBark": "Get back, {0}!",
  "EnableDogPack": true,
  "MaxCarryWeight": 20.0
}
```

- **`DogName`** *(default `"Rex"`)*: Display name of your dog after recruitment.
- **`UnrecruitedName`** *(default `"Stray Dog"`)*: Display name before recruitment outside your SGS Level 5 quarters.
- **`BlueprintPath`** *(default `"locale\\creatures\\dog"`)*: Underrail entity blueprint path used to spawn the dog.
- **`FollowDistance`** *(default `2.5`)*: Target tile distance maintained by the `FollowTarget` AI behavior while following the player.
- **`ScaleWithPlayerLevel`** *(default `true`)*: Rex matches the player's level, with `BaseLevel` as the minimum. After loading an existing save or leveling up, his abilities, skills and maximum HP update automatically, even when he is waiting or `MatchPlayerStealth` is off. You do not need to open his dialogue or gain another level. When `false`, he stays at `BaseLevel`.
- **`BaseLevel`** *(default `1`)*: Starting level of the dog companion (overrides the vanilla enemy dog blueprint's Level 4).
- **`BaseHealth`** *(default `30`)*: Base health before Constitution bonuses and player-style per-level health scaling (matches the player's vanilla `30` base health). Uses Underrail's exact player Max HP formula `(BaseHealth + CON * 4 + Level * (4 + 1.2 * CON)) * PlayerDifficultyHealthModifier * HealthMultiplier` (honoring active buffs/debuffs without NPC rounding-to-10). Set to `-1` to fall back to Underrail's vanilla NPC creature health formula.
- **`SkillPointsPerLevel`** *(default `5`)*: Combat skill points (`Melee`, `Dodge`, `Evasion`, `Stealth`) added per level above `BaseLevel`.
- **`EnableAbilityPointProgression`** *(default `true`)*: Follows Underrail's standard player rule, granting `+1` base ability point every 4 levels up to Level 24 (at Levels `4`, `8`, `12`, `16`, `20`, and `24` — 6 points total), distributed in `AbilityPointOrder`. Set to `false` to disable ability point gains on level up.
- **`AbilityPointOrder`** *(default `["Agility", "Agility", "Dexterity", "Dexterity", "Constitution", "Strength"]`)*: Ordered list of abilities that receive the `+1` ability points earned at Levels `4`, `8`, `12`, `16`, `20`, and `24` (accepts full names or 3-letter abbreviations like `"AGI"`, `"DEX"`, `"CON"`, `"STR"`).
- **`HealthMultiplier`** *(default `1.0`)*: Multiplier applied to the dog's recalculated Max HP.
- **`BaseAbilities`**: Level-1 base abilities (`-1` falls back to the vanilla dog blueprint's value; any value `>= 1` sets that exact base ability).
- **`BaseSkills`**: Level-1 base skills (`-1` falls back to the vanilla dog blueprint's value; any value `>= 0` sets that exact base skill).
- **`HealOnZoneTransition`** *(default `false`)*: If `true`, restores the dog to full HP whenever transitioning to a new zone (only while alive; downed dogs still require a doctor).
- **`ShowCombatLogMessages`** *(default `true`)*: Posts status notifications (recruitment, stance/follow changes, downed warning, doctor revival) to Underrail's combat log.
- **`DoctorHealDialogLine`** *(default `"My dog is hurt! Can you heal him?"`)*: Dialogue choice text injected into doctor conversations when the dog is injured or downed.
- **`MatchPlayerStealth`** *(default `true`)*: Automatically toggles native Stealth Mode on the dog when the player enters or exits stealth while the dog is following (uses the dog's own Stealth skill).
- **`EnablePanicMode`** *(default `true`)*: Triggers Panic Mode (native **Fear** status so the dog flees) once per combat when the dog drops to or below `PanicHealthPercent` HP.
- **`PanicHealthPercent`** *(default `25`)*: HP percentage threshold (`1`–`99`) at which Panic Mode triggers during combat.
- **`PanicFearDurationTurns`** *(default `2`)*: Number of combat turns the native **Fear** status lasts when Panic Mode triggers.
- **`RetreatHotkey`** *(default `"K"`)*: Configurable keyboard key (XNA `Keys` name such as `"K"`, `"J"`, `"U"`, `"F6"`; set `""` to disable) that works **only in combat** to recall the dog back beside the player and keep him close (press again to resume attacking).
- **`RetreatPlayerBark`** *(default `"Get back, {0}!"`)*: Configurable overhead comment spoken by the player when activating the retreat hotkey (`{0}` is replaced by `DogName`; set `""` to disable).
- **`EnableDogPack`** *(default `true`)*: Enables the dog's persistent loot pack accessible from his dialogue menu using Underrail's native container interface alongside your inventory.
- **`MaxCarryWeight`** *(default `20.0`)*: Maximum total weight the dog can carry in his pack (set `0` for unlimited). Transfers that exceed this limit are cleanly blocked with a combat log notice.

---

### 3. `KillXpThreshold`

Tracks actual HP damage dealt by the player to each enemy and enforces a configurable minimum damage threshold (default **`25%`** of the enemy's Max HP) to earn **Classic XP** when any NPC or companion (including the dog companion) lands the killing blow. (Does not affect **Oddity** XP mode.)

- If any **NPC** (guard, ally, turret, etc.) lands the killing blow and the player dealt `>= MinPlayerDamagePercent` of the enemy's Max HP, the player receives Underrail's full native kill XP (with Intelligence bonus and Level Up VFX/SFX).
- If a **companion** (such as the dog companion) or any other NPC lands the killing blow and the player dealt `< MinPlayerDamagePercent`, no kill XP is awarded.

Configuration file (auto-generated at `UnderrailMods/Modules/KillXpThreshold/config.json`):

```json
{
  "MinPlayerDamagePercent": 25,
  "RequireMinDamageOnPlayerKillingBlow": false,
  "ShowCombatLogMessages": true
}
```

- **`MinPlayerDamagePercent`** *(default `25`)*: Minimum percentage (`0` to `100`) of an enemy's Max HP that the player must deal to earn kill XP on NPC or companion kills.
- **`RequireMinDamageOnPlayerKillingBlow`** *(default `false`)*: When `false`, landing the killing blow yourself always grants XP; when `true`, the minimum damage percentage is enforced even on player killing blows.
- **`ShowCombatLogMessages`** *(default `true`)*: Displays a combat log message when kill XP is denied due to dealing less than the minimum required damage.

---

### 4. `RandomEnemyTargeting`

Replaces Underrail's deterministic closest/first-in-sight combat target selection with randomized target selection so enemies split pressure unpredictably across you, your companions, and allied NPCs instead of tunnel-visioning whoever is closest or walked into view first.

- **Turn-1 Override & Per-Turn Re-Evaluation**: Requests a fresh target check on each attacker's first turn and optionally once per subsequent turn. A new roll can pick the same target. The game can also request a new selection during the turn.
- **Safe Vanilla Rules Preserved**: Never cheats against Stealth (only fully detected targets are eligible), respects faction hostility, stationary turret line-of-sight requirements, Stasis/doppelganger/force-field handling, and scripted `FixedEnemy` / `PreferredEnemy` boss & quest overrides.

Configuration file (auto-generated at `UnderrailMods/Modules/RandomEnemyTargeting/config.json`):

```json
{
  "OnlyHostileToPlayer": true,
  "PreferVisibleTargets": true,
  "ReevaluateEachTurn": true,
  "ReevaluateChancePercent": 75,
  "MaxTargetDistance": 0,
  "RespectScriptedTargets": true,
  "DebugLogTargetChoices": false,
  "Melee": {
    "MaxTargetDistance": 5,
    "MissingHealthWeight": 2,
    "VulnerableWeight": 1
  },
  "Ranged": {
    "MissingHealthWeight": 2,
    "VulnerableWeight": 1,
    "MinEnemyDistance": 4
  },
  "Psi": {
    "MissingHealthWeight": 2,
    "VulnerableWeight": 1
  }
}
```

- **`OnlyHostileToPlayer`** *(default `true`)*: Only enemies hostile to the player choose targets randomly (allies and companions keep vanilla closest-target AI). Set `false` to apply random targeting to all AI combatants.
- **`PreferVisibleTargets`** *(default `true`)*: Picks randomly among currently visible targets (in line of sight) first, falling back to out-of-sight detected targets only if no target is visible.
- **`ReevaluateEachTurn`** *(default `true`)*: Allows enemies to re-roll their target at the start of each turn (according to `ReevaluateChancePercent`). Setting this to `false` disables extra turn-start checks after the first turn.
- **`ReevaluateChancePercent`** *(default `75`)*: Percentage chance (`0` to `100`) on Turns 2+ that an enemy re-rolls its target at turn start when `ReevaluateEachTurn` is `true`.
- **`MaxTargetDistance`** *(default `0`)*: Optional radius for target selection (`0` = unlimited). A positive value favors targets inside the radius. Melee has its own default. Ranged attackers only apply this filter when explicitly set in `Ranged`.
- **`RespectScriptedTargets`** *(default `true`)*: Honors Underrail's scripted `FixedEnemy` and `PreferredEnemy` AI overrides so quest duels, boss mechanics, and taunts work normally.
- **`DebugLogTargetChoices`** *(default `false`)*: Logs each attacker's archetype, randomized target and candidate pool to both Underrail's in-game combat log and `modloader.log`.

#### Enemy archetypes

The module checks the attacker's current abilities and active weapon when applying turn-start and target selection rules. Weapon changes take effect on the next check.

| Profile | How the attacker qualifies |
| --- | --- |
| `Psi` | Has at least one ability in the game's Psi list. This takes precedence for mixed weapon/psi users, even when a psi ability is on cooldown. |
| `Melee` | Uses a close-combat weapon, unarmed strike or natural melee attack (e.g. a rathound's bite). |
| `Ranged` | Uses a ranged weapon or natural ranged attack (e.g. a crossbow, turret gun or burrower's spine shooter). |

Each profile can override `PreferVisibleTargets`, `MaxTargetDistance`, `ReevaluateEachTurn` and `ReevaluateChancePercent`. Omitted settings inherit the global values, with the distance exceptions below. `OnlyHostileToPlayer`, `RespectScriptedTargets` and `DebugLogTargetChoices` apply globally. Unclassified attackers use the global settings and appear as `Unknown` in debug logs.

#### Melee distance and vulnerability

After the normal priority and visibility filters, melee attackers choose among targets **within five tiles**, including the boundary. Distance uses the game's straight-line measurement, so obstacles can make the walking route longer. If everyone is outside the radius, the nearest target wins, with a random tie-break. A sole target stays eligible at any distance.

When multiple targets are in range, each starts with weight `1`. Visible targets get two possible bonuses:

- `MissingHealthWeight` (default `2`) times the fraction of maximum HP missing.
- `VulnerableWeight` (default `1`) once for **Stunned**, **Incapacitated**, **Trapped** or **Off-balance**, even if several apply.

For example, at full HP a healthy target has weight `1`. A stunned target at half HP has weight `3`. With only these two targets in range, their chances are 25% and 75%. Debug logs show each weight as `w` during weighted rolls.

On upgrade, an existing melee radius or positive global distance is preserved. Otherwise the module sets `Melee.MaxTargetDistance` to `5`. An explicit `0` in the melee profile removes the radius limit. Set both weights to `0` for uniform selection within the radius.

#### Ranged positioning and hit chance

**Positioning:** At the first target check each turn, a mobile ranged attacker tries to keep `MinEnemyDistance` (default `4` tiles) from the closest visible enemy, even with a single target or when the turn has no extra target roll. The desired separation is capped at the active weapon's range. Set `MinEnemyDistance` to `0` to disable this extra movement.

- The attacker checks reachable tiles within three steps, using available movement points and the game's movement rules. It favors the least costly move that reaches the minimum. If it cannot reach that distance, it tries to increase its distance from the nearest visible threat, accounting for all visible enemies at each destination. If no tile improves its position, normal combat continues.
- **Pistols** (firearm, energy and chemical) skip the extra retreat while equipped as the active weapon. They still use the ranged target weights. The game can still move them through its own tactics. Stationary turrets, immobilized attackers and characters in vehicles also skip the extra retreat.

**Selection:** After the usual priority and visibility checks, the module multiplies the same health and vulnerability weight used for melee by the game's estimated hit chance for an ordinary shot. `Ranged.MissingHealthWeight` and `Ranged.VulnerableWeight` can be adjusted separately. Special attacks can have different odds. For example, a healthy target at 90% accuracy has weight `0.9`, while a full-health stunned target at 60% has weight `1.2`. Their selection probabilities are about 43% and 57%.

Visible targets beyond weapon range get zero weight when a shot is available. If no shot is available, the health and vulnerability weights still let the attacker choose whom to approach. Unseen targets receive no health or status bonus. Unavailable previews use the mean known chance. A sole target remains eligible. The global `MaxTargetDistance` no longer applies to ranged attackers; an explicit `Ranged.MaxTargetDistance` is preserved as an optional filter.

`DebugLogTargetChoices` shows `hit` and `w` for weighted ranged choices and records queued retreats in `modloader.log`.

#### Psi health and status preferences

Psi attackers favor visible targets with a lower percentage of HP remaining. Each eligible target starts with weight `1`. For visible targets, add `Psi.MissingHealthWeight` (default `2`) times the fraction of HP missing, plus `Psi.VulnerableWeight` (default `1`) once if any of these conditions apply:

- **Stunned**, **Incapacitated**, **Trapped** or **Off-balance**, shared with melee and ranged attackers.
- **Frozen**, **Short Circuited**, **Chilled** or **Fear**, specific to Psi targeting.

For example, a target at half HP with both Chilled and Fear has weight `3`. Against a single healthy target at full HP, its selection chance is 75%. Set both Psi weights to `0` for uniform selection.

Psi uses the existing visibility and priority filters and inherits `MaxTargetDistance` (unlimited by default). It applies no accuracy multiplier or extra retreat. The game still decides which ability to use. Existing Psi overrides are preserved when the new weights are added on startup.

---

### 5. `gunslingerAlly`

Look for **SGS Gunslinger** near **Vencel** in the **South Gate Station Level 3 cantina** (`StationAlpha-Level3`, Commons and Cantina). He introduces himself as **Vance**, an SGS scout assigned to help the new recruit. The configurable Gunslinger build uses Underrail's native modular player sprites (`player` / `player_female`) to display equipped gear.

**Upgrading from `HumanCompanion`:** Run `build.ps1` and `install.ps1` with the game closed. The installer replaces the old DLL with `gunslingerAlly/gunslingerAlly.dll`, moves the existing config, and updates the module ID in `modules.json` while preserving the enabled flag and load order. If both versions have settings, the new settings take precedence and the old config stays in its original folder. Existing saves retain Vance's identity, equipment, inventory, and follow state.

**Upgrading from v1.17.x:** To adopt the new defaults, copy `FollowDistance`, `BaseSkills`, and `StarterInventoryItems` from the example below into `UnderrailMods/Modules/gunslingerAlly/config.json`. For v1.17.0 or v1.17.1, also update `HomeZone`, `StarterWeaponPath`, and `StarterArmorPath`. An unrecruited companion with an untouched default kit receives the new gear.

**Features:**
- **Equipment and inventory**: Choose `"Let's check your equipment and inventory."` to open Vance's gear on the left and your inventory on the right. Drag an item to his inventory grid to store it or to a matching equipment slot to equip it. For example, drop an energy shield emitter into his shield slot. Drag items back to your inventory to retrieve them. The inventory hotkey (default `I`) and HUD icon hide or reopen your inventory while Vance's gear stays open. Press `Esc` to close both windows.
- **Archetype Build & Gear Restrictions**:
  - **Gunslinger Default Build**: 40-point Level-1 abilities (`STR 5, DEX 9, AGI 7, CON 5, PER 8, WIL 3, INT 3`), focused skills (`Guns 10, Dodge 10, Evasion 10, Stealth 5, Throwing 5` scaling `+5` per level), player-style ability point progression (`+1` at Levels `4, 8, 12, 16, 20, 24` in configurable order), and **14 level-gated Gunslinger feats** (`Aimed Shot`, `Gunslinger`, `Nimble`, `Kneecap Shot`, `Point Shot`, `Recklessness`, `Rapid Fire`, `Steadfast Aim`, `Sharpshooter`, `Quick Pockets`, `Sprint`, `Critical Power`, `Execute`, `Uncanny Dodge`).
  - **Weapon & Armor Enforcement**: Weapon slots enforce `AllowedWeaponSubtypes` (all 11 pistol subtypes — 5mm, 7.62mm, 9mm, .44, Laser, Plasma, Chemical Blob, Electro, Sonic — by default), and the armor slot enforces `MaxArmorPenaltyPercent` (default `35%`). Attempting to equip disallowed gear is cleanly blocked with a combat log explanation.
- **Portrait and starting gear**: `Portrait` sets Vance's face before and after recruitment, including in existing saves. He starts with a **5mm Hawker** (10–16 base damage), **Rathound Leather Armor**, and **50 standard 5mm rounds**: 20 loaded and 30 in reserve. Area activation skips the SGS soldier's random equipment and appearance updates. Recruitment keeps the same items.
- **Stealth**: With `MatchPlayerStealth` enabled, Vance enters and exits stealth with you while following outside combat. He retries blocked attempts and respects the native cooldown if his stealth breaks. Synchronization pauses while his equipment window is open and resumes when it closes. His soldier AI cannot initiate stealth on its own.
- **Passive mode:** Vance holds fire when hostiles approach, even in stealth. He keeps following or waiting and can still retreat on command. Select **Aggressive** to resume automatic attacks.
- **Single-Active-Companion Automatic Swap**: Recruiting or telling Vance to follow sends Rex back to your SGS Level 5 quarters. Switching to Rex sends Vance to `HomeZone`. Both retain their HP and belongings.
- **Switch places with me.** After recruiting Vance, choose this dialogue option on foot outside combat to exchange tiles with him using Heavy Duty's native action. No spare tile is needed. If Vance was waiting, he waits at his new position.
- **Core City Arena and Gauntlet**: Vance follows you through the Arena reception. When you enter the ring, he waits four tiles along the positive X axis from the Lanista's waypoint (`guard_lanista`) in `cc_arena_lower`, at `(14, 13, 0)` or the nearest free tile. He also stays at the Gauntlet reception (`cc13`) throughout the competition (`cc_enterGauntlet`, `cc_g1`–`cc_g8`, `cc_gfin`). Talk to him afterward to resume following.
- **Full Companion Quality of Life**: Native character-sheet command dialogue (showing Level, HP, active weapon, abilities, skills, active feats, and gear restrictions), cross-zone & save-game persistence of all equipped slots and inventory, synchronized Stealth Mode, combat retreat hotkey (`K`), Jet Ski / vehicle auto-despawn & respawn, false Game-Over guard, safe gear protection on death (`DropGearOnDeath: false` by default), and universal quest-safe doctor revival.

Configuration file (auto-generated at `UnderrailMods/Modules/gunslingerAlly/config.json`):

```json
{
  "CompanionName": "Vance",
  "UnrecruitedName": "SGS Gunslinger",
  "Archetype": "Gunslinger",
  "Gender": "Male",
  "Portrait": "",
  "BlueprintPath": "locale\\creatures\\generichumans\\sgsoldier1",
  "HomeZone": "StationAlpha-Level3",
  "FollowDistance": 2.5,
  "KiteDistance": 4,
  "ScaleWithPlayerLevel": true,
  "BaseLevel": 1,
  "BaseHealth": 30,
  "SkillPointsPerLevel": 5,
  "EnableAbilityPointProgression": true,
  "AbilityPointOrder": [
    "Dexterity",
    "Dexterity",
    "Perception",
    "Perception",
    "Agility",
    "Dexterity"
  ],
  "HealthMultiplier": 1.0,
  "BaseAbilities": {
    "Strength": 5,
    "Dexterity": 9,
    "Agility": 7,
    "Constitution": 5,
    "Perception": 8,
    "Will": 3,
    "Intelligence": 3
  },
  "BaseSkills": [
    { "Skill": "Guns", "BaseValue": 10, "ScalePerLevel": true },
    { "Skill": "Dodge", "BaseValue": 10, "ScalePerLevel": true },
    { "Skill": "Evasion", "BaseValue": 10, "ScalePerLevel": true },
    { "Skill": "Stealth", "BaseValue": 5, "ScalePerLevel": true },
    { "Skill": "Throwing", "BaseValue": 5, "ScalePerLevel": true }
  ],
  "LevelFeats": [
    { "Level": 1, "Feat": "Aimed Shot" },
    { "Level": 1, "Feat": "Gunslinger" },
    { "Level": 2, "Feat": "Nimble" },
    { "Level": 4, "Feat": "Kneecap Shot" },
    { "Level": 6, "Feat": "Point Shot" },
    { "Level": 8, "Feat": "Recklessness" },
    { "Level": 10, "Feat": "Rapid Fire" },
    { "Level": 12, "Feat": "Steadfast Aim" },
    { "Level": 14, "Feat": "Sharpshooter" },
    { "Level": 16, "Feat": "Quick Pockets" },
    { "Level": 18, "Feat": "Sprint" },
    { "Level": 20, "Feat": "Critical Power" },
    { "Level": 22, "Feat": "Execute" },
    { "Level": 24, "Feat": "Uncanny Dodge" }
  ],
  "AllowedWeaponSubtypes": [
    "Pistol_5",
    "Pistol_762",
    "Pistol_9",
    "Pistol_44",
    "Pistol_Laser",
    "Pistol_Plasma",
    "Pistol_Acid_Blob",
    "Pistol_Cryo_Blob",
    "Pistol_Indendiary_Blob",
    "Pistol_Electro",
    "Pistol_Sonic"
  ],
  "MaxArmorPenaltyPercent": 35,
  "StarterWeaponPath": "Crafted\\Hawker5mm",
  "StarterArmorPath": "Crafted\\RathoundLeatherArmor",
  "StarterInventoryItems": [
    { "ItemPath": "Ammo\\Caliber_5_Std", "Count": 50 }
  ],
  "MatchPlayerStealth": true,
  "HealOnZoneTransition": false,
  "DropGearOnDeath": false,
  "ShowCombatLogMessages": true,
  "DoctorHealDialogLine": "My companion is hurt! Can you treat them?",
  "RetreatHotkey": "K",
  "RetreatPlayerBark": "Fall back, {0}!",
  "CarryWeightReduction": 100
}
```

- **`CompanionName` / `UnrecruitedName` / `Archetype` / `Gender`**: Companion identity, build label, and modular sprite gender (`"Male"` or `"Female"`).
- **`Portrait`** *(default `""`)*: Set a built-in portrait ID, e.g. `"Portrait": "xphw_gunsl"` for the Heavy Duty Gunslinger. Use the filename without `_l.xnb` from `data/portraits/male`, `female`, or `genderless`. IDs are case-insensitive and independent of `Gender` and `BlueprintPath`. Missing, empty or unknown IDs use `drifter` for Male or `cmn_f1` for Female. Restart the game and load your save to apply the change. Equipment, inventory and progress are preserved.
- **`HomeZone`** *(default `"StationAlpha-Level3"`)*: Zone where the companion spawns before recruitment and returns when dismissed or swapped out. In `GunslingerAllyModule.cs`, `FindHomeSpot` targets one tile along the positive X axis from Vencel's waypoint (`global:sgs_vencel`). `SpawnCompanionAtHome` places Vance on the nearest free tile. Other zones use the `start` waypoint or a free tile near the player.
- **`FollowDistance`** *(default `2.5`)*: Preferred distance in tiles between the companion and the player while following.
- **`CarryWeightReduction`** *(default `100`)*: Subtracts this amount from Vance's native carry capacity, with a minimum of 1 before item bonuses. At Strength 5, the default reduces 150 to **50**. Equipped items count toward the total. Strength changes, gear bonuses, and the game's normal encumbrance penalties still apply. Set to `0` to restore the original capacity.
- **`KiteDistance`** *(default `4`)*: Preferred tile distance maintained from melee enemies by the humanoid ranged combat AI (`humanSoldier`).
- **`ScaleWithPlayerLevel` / `BaseLevel` / `BaseHealth` / `SkillPointsPerLevel` / `EnableAbilityPointProgression` / `AbilityPointOrder` / `HealthMultiplier`**: Same player-style scaling system as `DogCompanion`.
- **`BaseAbilities` & `BaseSkills`**: Full archetype stat distribution; skills not listed in `BaseSkills` are zeroed so the companion stays strictly within their build.
- **`LevelFeats`**: Ordered list of `{ "Level": N, "Feat": "Feat Name" }` entries unlocked automatically as the companion reaches each level.
- **`AllowedWeaponSubtypes`**: List of Underrail `WeaponSubtype` enum names permitted in the companion's weapon slots (empty array allows any weapon).
- **`MaxArmorPenaltyPercent`** *(default `35`)*: Maximum allowed armor penalty percentage (`0`–`100`) for armor equipped in the companion's body slot.
- **`StarterWeaponPath` / `StarterArmorPath` / `StarterInventoryItems`**: Initial gear and supplies. `Crafted\Hawker5mm` uses the game's pistol recipe with a quality 1 frame and barrel. `Crafted\RathoundLeatherArmor` uses quality 20 leather. Other paths refer to regular game items. For the Hawker, the `Ammo\Caliber_5_Std` count includes the rounds loaded at spawn.
- **`DropGearOnDeath`** *(default `false`)*: When `false`, the companion's equipped gear and inventory are preserved safely for doctor revival (and vanilla blueprint drops are always suppressed). When `true`, their personal gear and inventory drop onto their corpse to be recovered.
- **`MatchPlayerStealth` / `HealOnZoneTransition` / `ShowCombatLogMessages` / `DoctorHealDialogLine` / `RetreatHotkey` / `RetreatPlayerBark`**: Same survival and convenience controls as `DogCompanion`.

---

### 6. `CompanionHud`

Shows the active follower directly below the player's portrait. The panel uses the game's own portrait, health, shield and psi bars, status effects, equipment warnings and hover tooltips as applicable to the character. Vance uses his configured `Portrait`; Rex uses his dog portrait. Level advancement stays automatic for companions.

- Select an action, then click the portrait to target the companion. Normal targeting rules still apply. Double-click the portrait to center the camera on the companion.
- The panel follows the game's HUD visibility and switches automatically between Vance and Rex. It hides when the companion is downed, in another area or traveling by vehicle. With no active follower, a recruited companion waiting in your area can appear as a single line below your portrait. This line has no mouse controls and does not activate the companion.
- Older saves store the same location data for Rex waiting at SGS Level 5 and Rex dismissed there. The HUD hides this ambiguous entry until you issue a new wait order. Future orders are distinguished without changing his saved position.
- The colored status row shows the follower's name, level, stance and order. `Aggressive` is red, `Passive` blue, `Following` green and `Retreating` yellow. Stealth appears in purple. Panic (orange) and incapacitation (dark red) take precedence while they prevent the companion from acting normally.
- During combat, `Target` shows the current primary enemy only when **both** you and your companion can see and fully detect it. The name disappears when either loses sight or the companion is passive, recalled, panicking or incapacitated. `Action` shows an executing action, such as `Rapid Fire`, `Reloading` or `Moving`. Brief actions may finish between frames. Unknown abilities use a generic label. The HUD does not display a queued attack as a current action.
- Requires an enabled companion module. Disable `CompanionHud` in `modules.json` to hide this panel independently of the companions.

Configuration file (auto-generated at `UnderrailMods/Modules/CompanionHud/config.json`):

```json
{
  "Scale": 0.75,
  "Gap": 8,
  "ShowCompanionStance": true,
  "ShowCompanionAction": true,
  "ShowCompanionTarget": true,
  "ShowWaitingCompanion": true
}
```

`Scale` controls the portrait and bar width relative to the player's portrait (`0.6`–`0.9`). `Gap` adds `0`–`60` pixels below the player's visible controls. The four `Show...` options independently control the status row, combat action, combat target and compact waiting line. Set all four to `false` for the original portrait and bars. The HUD works without `advancedTatics`; that module adds the reasons for special movement (`Seeking cover` and `Spreading out`). Restart the game after editing settings.

---

### 7. `advancedTatics`

The module works independently of `RandomEnemyTargeting` and keeps the current primary target. It leaves the character's saved abilities, feats, gear and psi powers intact.

#### Active companions

These tactics apply to the active companion while following you in **Aggressive** mode in the same area. Waiting, dismissed, downed and passive companions are excluded. The retreat command (`K` by default) takes priority and cancels autonomous spacing or cover movement. Other friendly NPCs keep their existing behavior.

- **Vance** manages ammunition, spreads out and can seek cover at any level. From level 10 he uses the soldier priorities below for compatible weapons, inventory consumables and equipped grenades. He checks your position and his own before selecting and throwing a grenade, allowing an extra tile beyond the blast radius. A throw can still scatter.
- Vance uses only actions already available to him. With his default progression and a conventional pistol, he can chain Rapid Fire into Point Shot from level 15. His default build lacks Dirty Kick, so unlocking Execute alone does not enable the Dirty Kick combo. `EnableAbilityDistribution` and the minimum ability counts apply only to enemies.
- **Rex** keeps his native attacks and skips spacing while a visible opponent is adjacent, including diagonally. His existing Panic Mode (25% HP by default) handles emergencies. He does not use the 15% cover rule or soldier abilities.

#### Companion feedback

The in-game combat log and overhead reactions work independently of `CompanionHud`. They follow the active companion only. Explanations about a target or a group require shared visibility of the enemies involved. The mod suppresses repeated decisions during a companion turn and clears combat feedback on combat end, loading a save or leaving a zone.

- **Essential** (default) reports visible target changes, critical cover decisions, unsafe grenade throws, ammunition decisions and use of medical or psi supplies. For example: `[Vance] Grenade withheld: you're too close to the blast.` The safety check includes the extra tile around the blast radius.
- **Detailed** adds attack and item selection reasons, planned combos, action starts, passive turns and positioning decisions. `Planned`, `selected` and `requested` describe intent. `Started` means the game began executing the action. Attacks can still miss or be interrupted.
- **Off** disables these tactical log entries. Existing companion dialogue, order confirmations, panic alerts and the separate debugging options keep their own settings.

Vance can call out a reload, a grenade, a retreat or a visible kill. Rex can growl at a new visible target, whine when recalled or wag his tail after a combat in which he made a visible kill. New reactions are silent outside combat and while you or the companion are in stealth. They leave speech already in progress alone. Your existing retreat hotkey and the companion modules' own voice lines remain independent.

#### Spacing

After the AI finishes its normal actions, a mobile enemy or active companion **less than three tiles** from an ally tries to spread out once before ending its turn. Attacks take priority. The AI reserves no points for spacing and uses **only leftover movement points (MP)**. It never spends action points (AP) or activates Sprint for this move.

- The same rule applies at every level and across factions. The AI considers living combatants in the same area who belong to its faction or have an Allied relationship with it. This includes the player when a companion moves.
- The AI looks for the cheapest reachable tile at least three tiles from every ally, searching within 40 available MP. If it cannot reach that distance, it tries to increase the distance to its nearest ally. It stays put if no tile improves its position.
- The game calculates the route. The mod checks the actual walking distance, including diagonal steps, and rejects routes that exceed the remaining MP or require interactions. An interrupted move ends the attempt for that turn.

#### Survival retreat

Mobile enemies and Vance try to take cover if they start their turn at **15% HP or less** with no usable combat consumables. This applies at every level, including creatures and other enemies outside `humanSoldier`. It excludes the player, other allies, passive characters, vehicle occupants and characters unable to move normally.

- The AI checks healing items, combat drugs, applicable status treatments and psi recovery for low-psi users. Native AP costs, cooldowns and item restrictions determine availability. Ammunition and grenades are separate from this check.
- The AI looks for a reachable tile outside the sight of all visible opponents. If none is available, it minimizes how many can see it, then increases its distance from the nearest one. The search uses up to 120 points of available MP and AP. The game handles pathfinding and movement costs.
- A character already out of sight holds position. A successful retreat ends the current turn. If there is no better tile or the move fails, the AI can continue its normal actions.
- Normal tactics resume on the next turn even if HP remains critical. During the same combat, the character can retreat again after starting a turn above 15% HP and later dropping back to the threshold. The retreat adds no fear, invisibility or protection against pursuit.

#### Reloading and switching weapons

Vance and hostile NPCs using `humanSoldier` use the weapon priorities from level 10. The module checks the active weapon during both selection and execution. Switching weapons updates the available actions.

During turn-based combat, allied and hostile NPCs using `humanSoldier` manage ammunition at every level. This includes Vance in aggressive mode. The player and passive companions are excluded. These rules work with combos and ability distribution disabled.

- At **25% of magazine capacity or less**, the soldier prioritizes a reload, including between shots of a combo. A 20-round magazine qualifies at five rounds; a seven-round magazine qualifies at one.
- A partial magazine needs the same ammunition variant. An empty magazine can take any compatible variant. The game checks the actual stack, AP cost and restrictions again before queuing its reload action.
- The soldier keeps the current weapon while rounds remain or compatible reserves are available. If AP are insufficient, the soldier can still use remaining rounds. An empty gun cannot make a normal attack or start another weapon attack.
- Once the gun and its reserves are empty, the soldier checks the alternate weapon and the game's inventory fallback. The game still handles batteries, including those on firearms with powered attachments, and crossbow bolts.

#### Weapon priorities

**Expose Weakness** comes first when choosing a melee attack, ahead of new weapon combos. The soldier uses it as soon as the attack is available and the visible primary target is in reach, regardless of mechanical resistance. The attack must be known, supplied by gear or granted through the usual level-based distribution. During cooldown the soldier can use other attacks and combos.

With ability distribution enabled, **Rapid Fire** is guaranteed for hostile soldiers using conventional firearm pistols, SMGs and assault rifles at level 10 or higher, even when the NPC already meets the minimum. It counts toward the minimum once. Energy and chemical pistols, sniper rifles, shotguns and heavy weapons never receive Rapid Fire from this module.

After the native Execute check, soldiers using conventional pistols, SMGs, assault rifles, sniper rifles or crossbows evaluate their visible primary target within weapon range:

1. **Burst against a group** comes first for SMGs and assault rifles. A second visible enemy must be within two tiles of the primary target, in weapon range and inside the weapon's firing cone. The AI excludes enemies in stasis and keeps its original target.
2. **Kneecap Shot** takes priority against a melee threat within seven tiles if the soldier can use it. **Burst** remains the defensive fallback when Kneecap Shot is unavailable. Both uses of Burst respect the native weapon, AP, ammunition, range, previous failure and friendly-fire checks. The soldier skips the advance-for-Burst maneuver.
3. **Aimed Shot** takes priority against a target at full health at any valid distance. A wounded target also qualifies beyond six tiles if the game's ranged attack preview gives at least a 70% hit chance. The soldier needs the attack, a loaded weapon and a target susceptible to critical hits. Both pistol combos yield to this shot. A sniper who can already fire Snipe from stealth keeps the Snipe → Aimed Shot sequence.
4. **Rapid Fire** requires an eligible firearm, at least three loaded rounds and a target within `RapidFireMaxDistance` tiles. This setting only affects Rapid Fire.

If none of these shots are selected, the soldier continues with the remaining native options, including the usual Aimed Shot check. **Point Shot** is the last weapon ability considered for conventional pistols, SMGs and assault rifles. If no other ability was selected and the soldier has fewer AP than a normal attack costs, the AI tries Point Shot against the visible primary target. The game calculates both costs using the current weapon and modifiers. Point Shot still requires enough AP, ammunition, range and a ready cooldown.

This low-AP option works even with combos disabled. With ability distribution enabled, the module temporarily supplies Point Shot for this action without changing the level minimum. Otherwise, the soldier must already have access to it. The Rapid Fire → Point Shot combo retains its own timing rules.

The game handles accuracy, damage, ammunition consumption, cooldowns and action failure. Soldiers outside these profiles keep their original Burst decisions, including Shotgun Burst.

| Level | Default minimum | Preferred attacks / tactical abilities |
|---|---:|---:|
| 1–9 | Unchanged | Unchanged |
| 10–14 | 1 | 1 / 0 |
| 15–19 | 2 | 1 / 1 |
| 20–24 | 3 | 2 / 1 |
| 25–29 | 4 | 2 / 2 |
| 30+ | 5 | 3 / 2 |

Original attacks and abilities count toward the total, excluding Burst and Shotgun Burst. The module fills open slots deterministically, prioritizing attacks for odd slots. For example, a level 20 assault rifle user with only Burst gains Rapid Fire, Aimed Shot and Sprint. A level 15 pistol user with Aimed Shot, Kneecap Shot and Execute keeps all three and gains Rapid Fire. Native targeting and activation conditions still apply.

Additional profiles cover sniper rifles, crossbows, sledgehammers, knives, swords, spears, combat gloves and recognized unarmed attacks. Unsupported weapon subtypes retain their native weapon actions. The distribution does not add passive feats, consumables or psi powers.

#### Combat consumables

From level 10, hostile soldiers and Vance check their current HP and psi points during their combat turn. These rules work independently of ability distribution and combos.

| Condition | Decision |
|---|---|
| Soldier at or below 50% HP with a visible target | Use an available Adrenaline Shot before healing so the AP boost is available this turn. |
| Soldier at or below 50% HP | Use the game's healing item selection, including regular, advanced, super and enriched Health Hypos or Healing Salve. If target selection is pending, check the selected enemy first. |
| Both soldier and visible primary target at or below 50% HP | Skip healing and prioritize damage. Offensive attacks and combos take precedence over defensive Kneecap Shot. Adrenaline Shot remains eligible. |
| Psi user at or below 50% of maximum psi points with a visible target | Use a Psi Booster, or a Spirit Potion if the booster is unavailable. The threshold uses current psi points, independent of psi reserves. |

The game checks inventory, AP, cooldowns and item restrictions and executes each action. The AI rechecks resources after each action and attempts each category (adrenaline, healing, psi) at most once per turn, including failed attempts. Other items retain their native rules.

#### Grenades against groups

From level 10, hostile soldiers and Vance reserve grenades for groups. They aim at the current visible primary target when at least one other visible hostile is within the grenade's radius. Plasma, Stingball and Chemhaze reach two tiles; the other grenades reach three. Enemies in stasis do not count. The soldier keeps the target selected by the game or `RandomEnemyTargeting`.

**EMP comes first**, even if the primary target has no charged shield or energy weapon. The soldier then checks Molotov, Frag, HE, Plasma, Nail Bomb, Stingball, Cryogas, Toxic Gas, Chemhaze, Psimorphic Biocide and Herbicide Gas, in that order. **Flashbang comes last** and can be used even with more than 30 AP remaining.

The soldier tries the first safe, usable grenade in this order without a random decision to pass. Only equipped quick-slot items qualify. The game checks AP, cooldowns, range, obstructions and friendly fire and handles accuracy, scatter and item consumption. The soldier rechecks the target, group and safety before queuing the throw. These rules work with combos and ability distribution turned off.

#### Combat combos

Levels 1–9 keep their original attack choices with the survival and ammunition rules above. Levels 10–14 use individual actions and situational shot priorities. At levels 15–19, soldiers can start a simple sequence and check the remaining AP after the opener. From level 20, they budget AP for both attacks before starting a pair. Level 25 adds movement behind the target. Below level 30 a soldier attempts one combo per turn. At level 30 and above, the soldier can attempt multiple compatible sequences with different opening actions while resources last.

| Minimum level | Profile | Sequence and conditions |
|---:|---|---|
| 15 | Conventional pistol | Rapid Fire → Point Shot. Requires four loaded rounds and respects `RapidFireMaxDistance`. |
| 15 | Sledgehammer | Pummel → Super Slam against an adjacent target. |
| 15 | Combat gloves or unarmed | Dirty Kick → Heavy Punch. Continue only if the target becomes stunned or incapacitated. |
| 15 | Psi caster | Premeditation → a usable offensive power the soldier already knows. The AI checks the power's native targeting and safety rules and confirms Premeditation took effect. |
| 15 / 20 | Sniper rifle | Snipe → Aimed Shot if already hidden. From level 20 the sniper can activate Stealth first, reserving AP for Snipe. If AP run out after Snipe, the sniper can try Aimed Shot on a later turn with the same weapon and target. |
| 20 | Conventional pistol | Dirty Kick → Execute at close range. The kick must leave the target stunned or incapacitated. Both pistol combos yield to defensive shots and leave already disabled targets to the original Execute check. |
| 20 | Sword or machete | Flurry → Decapitate. The native hit chance check applies to Flurry. Decapitate requires an eligible target below half health after Flurry. |
| 25 | Knife or dagger | Move behind the target → Cut-Throat. Skip movement if already in position. Use Sprint only when the extra movement points make a controlled rear tile reachable. Check the rear angle again on arrival. An incapacitated, unfrozen target qualifies; stun alone requires a stealthed attacker who has avoided full detection. |

With ability distribution enabled, missing combo actions are available temporarily during the relevant AI checks and execution. These grants are separate from the normal minimum and never enter the saved ability lists. The game handles movement, hit rolls, damage, AP, ammunition, psi and cooldowns. A failed action, changed weapon or target, lost visibility or unmet prerequisite stops the sequence. The AI can still choose its usual individual actions.

Configuration file (auto-generated at `UnderrailMods/Modules/advancedTatics/config.json`):

```json
{
  "Enabled": true,
  "EnableAbilityDistribution": true,
  "MinimumAbilitiesByLevel": {
    "10": 1,
    "15": 2,
    "20": 3,
    "25": 4,
    "30": 5
  },
  "RapidFireMaxDistance": 6,
  "LogRapidFireDecisions": false,
  "EnableCombos": true,
  "LogComboDecisions": false,
  "LogTacticalDecisions": "Essential",
  "EnableCombatBarks": true,
  "CombatBarkChancePercent": 35,
  "CombatBarkCooldownTurns": 2
}
```

- `Enabled`: set to `false` to disable all changes. Restart the game after editing settings.
- `EnableAbilityDistribution`: set to `false` to keep attack priorities and combos but use only actions already available to the soldier.
- `MinimumAbilitiesByLevel`: each fixed level band accepts a total of 0–5. The Rapid Fire guarantee still applies when distribution is enabled.
- `RapidFireMaxDistance`: 1–30 tiles, capped by the weapon's range.
- `LogRapidFireDecisions`: log the shooter and target when the AI selects Rapid Fire. The action can still fail during execution.
- `EnableCombos`: set to `false` to disable sequences while retaining individual actions and attack priorities.
- `LogComboDecisions`: log each planned sequence and each queued action with the soldier and target names. A queued action can miss or fail.
- `LogTacticalDecisions`: `Off`, `Essential` or `Detailed`, as described under **Companion feedback**. This setting controls the in-game log independently of overhead reactions.
- `EnableCombatBarks`: enable contextual companion reactions. Set to `false` to silence the new reactions.
- `CombatBarkChancePercent`: chance per eligible event, from `0` (never) to `100` (always when eligible). Uses a separate random generator.
- `CombatBarkCooldownTurns`: minimum interval between reactions in companion turns (`0`–`100`). With `2`, a reaction on turn 1 allows the next on turn 3. With `0`, different events may trigger reactions in the same turn.

When updating, install the framework and the companion, HUD and tactics DLLs together. Existing configuration files can omit the new options; the defaults above apply. No new game is required.

---

## Creating New Modules

1. Create a folder `src/Modules/<YourModuleName>/`.
2. Implement `UnderrailModFramework.IUnderrailModule`.
3. Run `.\build.ps1` and `.\install.ps1` — all modules under `src/Modules/` are compiled and packaged automatically.

## Logs

Runtime and module logs are written to:
`<UnderrailGameDir>\UnderrailMods\logs\modloader.log`

---

## License & Third-Party Notices

- This project is licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE).
- Third-party library licenses (including **Harmony** / **MonoMod** / **Mono.Cecil** under the MIT License) and external tool notices (**BepInEx**, **Ghidra**, **.NET Framework**, and **Underrail**) are documented in [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md).
- Underrail is a trademark and copyright of Stygian Software. This project is an unofficial community mod framework and does not distribute any game files or modified game executables.
