/*
    Copyright (C) 2026 alexhcx

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.

    Contact: ale.df.hc@gmail.com
*/

using System;
using System.Collections.Generic;
using HarmonyLib;
using UnderrailModFramework;

namespace KillXpThreshold
{
    public sealed class KillXpThresholdModule : IUnderrailModule
    {
        public string Id { get { return "KillXpThreshold"; } }
        public string Name { get { return "Kill XP Damage Threshold"; } }
        public string Version { get { return "1.0.0"; } }
        public string Author { get { return "CustomMod"; } }
        public string Description
        {
            get { return "Requires a configurable minimum player damage percentage (default 25% of enemy Max HP) to receive Classic kill XP when any NPC or companion kills an enemy."; }
        }

        private sealed class VictimDamageRecord
        {
            public float PlayerDamageDealt;
            public float MaxHp;
        }

        private sealed class PendingHit
        {
            public float HpBefore;
            public float MaxHp;
        }

        private sealed class DeathEvalContext
        {
            public Guid VictimGuid;
            public string VictimName;
            public float DamagePercent;
            public bool ShouldGrantAssistXp;
            public bool ShouldSuppressVanillaXp;
            public bool VanillaXpWasSuppressed;
            public bool ShouldNotifyDeniedAssist;
        }

        private static ModContext _context;
        private static KillXpThresholdConfig _config;

        private static readonly Dictionary<Guid, VictimDamageRecord> _damageByVictim = new Dictionary<Guid, VictimDamageRecord>();
        private static readonly Dictionary<Guid, PendingHit> _pendingPlayerHits = new Dictionary<Guid, PendingHit>();
        private static readonly Stack<DeathEvalContext> _deathEvalStack = new Stack<DeathEvalContext>();

        public void Initialize(ModContext context)
        {
            _context = context;
            _config = context.LoadConfig(KillXpThresholdConfig.CreateDefault);
            _config.Clamp();
            context.SaveConfig(_config);

            UnderrailGameApi api = context.GameApi;
            if (api == null || !api.IsInitialized || api.Xp == null || !api.Xp.IsInitialized)
            {
                context.Logger.Error("UnderrailXpApi is not ready; KillXpThreshold patches were not applied.");
                return;
            }

            UnderrailXpApi xp = api.Xp;

            context.Harmony.Patch(
                xp.TakeDamageMethod,
                prefix: new HarmonyMethod(typeof(KillXpThresholdModule), "OnTakeDamagePrefix"),
                postfix: new HarmonyMethod(typeof(KillXpThresholdModule), "OnTakeDamagePostfix"));

            context.Harmony.Patch(
                api.CharacterDieMethod,
                prefix: new HarmonyMethod(typeof(KillXpThresholdModule), "OnCharacterDiePrefix"));

            context.Harmony.Patch(
                xp.AspectDeathMethod,
                prefix: new HarmonyMethod(typeof(KillXpThresholdModule), "OnAspectDeathPrefix"),
                postfix: new HarmonyMethod(typeof(KillXpThresholdModule), "OnAspectDeathPostfix"));

            context.Harmony.Patch(
                xp.AwardExperienceMethod,
                prefix: new HarmonyMethod(typeof(KillXpThresholdModule), "OnAwardExperiencePrefix"));

            if (api.Companion != null && api.Companion.IsInitialized)
            {
                context.Harmony.Patch(
                    api.Companion.ZoneEnterMethod,
                    postfix: new HarmonyMethod(typeof(KillXpThresholdModule), "OnZoneOrLoadResetPostfix"));

                context.Harmony.Patch(
                    api.Companion.LoadGameMethod,
                    postfix: new HarmonyMethod(typeof(KillXpThresholdModule), "OnZoneOrLoadResetPostfix"));
            }

            context.Logger.Info(string.Format(
                "Patches applied! MinPlayerDamagePercent={0:0.#}%, RequireMinDamageOnPlayerKillingBlow={1}, ShowCombatLogMessages={2}",
                _config.MinPlayerDamagePercent, _config.RequireMinDamageOnPlayerKillingBlow, _config.ShowCombatLogMessages));
        }

        public void Unload()
        {
            _damageByVictim.Clear();
            _pendingPlayerHits.Clear();
            _deathEvalStack.Clear();

            if (_context != null && _context.Harmony != null)
            {
                _context.Harmony.UnpatchAll(_context.Harmony.Id);
            }
        }

        // --- Damage Tracking Hooks ---

        private static void OnTakeDamagePrefix(object __instance, object __0)
        {
            if (_context == null || _config == null || __instance == null || __0 == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailXpApi xp = api.Xp;

                object victimChar = xp.GetCharacterFromCombatStats(__instance);
                if (victimChar == null || xp.IsPlayerCharacter(victimChar) || api.IsCharacterDead(victimChar))
                {
                    return;
                }

                if (!IsAttackFromRealPlayer(xp, __0))
                {
                    return;
                }

                Guid victimGuid = api.GetCharacterGuid(victimChar);
                if (victimGuid == Guid.Empty) return;

                float curHp, maxHp;
                xp.GetHealthFromCombatStats(__instance, out curHp, out maxHp);
                if (curHp <= 0f || maxHp <= 0f) return;

                _pendingPlayerHits[victimGuid] = new PendingHit
                {
                    HpBefore = curHp,
                    MaxHp = maxHp
                };
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnTakeDamagePrefix.", ex);
            }
        }

        private static void OnCharacterDiePrefix(object __instance)
        {
            if (_context == null || __instance == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                Guid victimGuid = api.GetCharacterGuid(__instance);
                if (victimGuid == Guid.Empty) return;

                PendingHit pending;
                if (_pendingPlayerHits.TryGetValue(victimGuid, out pending))
                {
                    _pendingPlayerHits.Remove(victimGuid);
                    RecordPlayerDamage(victimGuid, pending.HpBefore, pending.MaxHp);
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnCharacterDiePrefix.", ex);
            }
        }

        private static void OnTakeDamagePostfix(object __instance)
        {
            if (_context == null || __instance == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailXpApi xp = api.Xp;

                object victimChar = xp.GetCharacterFromCombatStats(__instance);
                if (victimChar == null) return;

                Guid victimGuid = api.GetCharacterGuid(victimChar);
                if (victimGuid == Guid.Empty) return;

                PendingHit pending;
                if (!_pendingPlayerHits.TryGetValue(victimGuid, out pending)) return;
                _pendingPlayerHits.Remove(victimGuid);

                float hpAfter, maxHp;
                xp.GetHealthFromCombatStats(__instance, out hpAfter, out maxHp);
                float delta = pending.HpBefore - Math.Max(0f, hpAfter);
                if (delta > 0f)
                {
                    RecordPlayerDamage(victimGuid, delta, maxHp > 0f ? maxHp : pending.MaxHp);
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnTakeDamagePostfix.", ex);
            }
        }

        private static void RecordPlayerDamage(Guid victimGuid, float damageDealt, float maxHp)
        {
            if (victimGuid == Guid.Empty || damageDealt <= 0f) return;
            VictimDamageRecord rec;
            if (!_damageByVictim.TryGetValue(victimGuid, out rec))
            {
                rec = new VictimDamageRecord();
                _damageByVictim[victimGuid] = rec;
            }
            rec.PlayerDamageDealt += damageDealt;
            if (maxHp > rec.MaxHp)
            {
                rec.MaxHp = maxHp;
            }
        }

        // --- Kill XP Evaluation Hooks ---

        private static void OnAspectDeathPrefix(object __instance, object __0)
        {
            if (_context == null || _config == null || __instance == null) return;

            var eval = new DeathEvalContext();
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailXpApi xp = api.Xp;

                object victimChar = api.GetCharacterFromAspect(__instance);
                if (victimChar == null || xp.IsPlayerCharacter(victimChar) || !xp.IsClassicExperienceSystem())
                {
                    _deathEvalStack.Push(eval);
                    return;
                }

                Guid victimGuid = api.GetCharacterGuid(victimChar);
                string victimName = api.GetCharacterName(victimChar);
                eval.VictimGuid = victimGuid;
                eval.VictimName = victimName;

                float playerDmg = 0f;
                float maxHp = xp.GetCharacterMaxHp(victimChar);
                VictimDamageRecord rec;
                if (victimGuid != Guid.Empty && _damageByVictim.TryGetValue(victimGuid, out rec))
                {
                    playerDmg = rec.PlayerDamageDealt;
                    if (rec.MaxHp > maxHp) maxHp = rec.MaxHp;
                }

                float dmgPct = (maxHp > 0f) ? (playerDmg / maxHp) * 100f : 0f;
                if (dmgPct > 100f) dmgPct = 100f;
                eval.DamagePercent = dmgPct;

                bool meetsThreshold = (dmgPct + 0.001f) >= _config.MinPlayerDamagePercent;

                Guid attackerGuid;
                string attackerFaction;
                bool isDoppelganger;
                bool hasAttacker = xp.ReadAttackSource(__0, out attackerGuid, out attackerFaction, out isDoppelganger);

                if (!hasAttacker)
                {
                    // Environmental or unattributed death: grant XP only if player met the threshold
                    eval.ShouldGrantAssistXp = meetsThreshold;
                    _deathEvalStack.Push(eval);
                    return;
                }

                Guid playerGuid = xp.GetPlayerCharacterGuid();
                bool killerIsRealPlayer = (playerGuid != Guid.Empty && attackerGuid == playerGuid) || isDoppelganger;
                bool vanillaWouldAwardXp =
                    string.Equals(attackerFaction, api.PlayerFactionId, StringComparison.Ordinal) ||
                    isDoppelganger;

                bool shouldGetXp = killerIsRealPlayer
                    ? (_config.RequireMinDamageOnPlayerKillingBlow ? meetsThreshold : true)
                    : meetsThreshold;

                if (vanillaWouldAwardXp && !shouldGetXp)
                {
                    // Example: DogCompanion (faction "player") landed the killing blow, but player dealt < 25% damage
                    eval.ShouldSuppressVanillaXp = true;
                }
                else if (!vanillaWouldAwardXp && shouldGetXp)
                {
                    // Example: Guard or ally NPC landed the killing blow, and player dealt >= 25% damage
                    eval.ShouldGrantAssistXp = true;
                }
                else if (!vanillaWouldAwardXp && !shouldGetXp && dmgPct > 0f)
                {
                    // Player damaged the enemy, an NPC landed the killing blow, and player fell short of the threshold
                    eval.ShouldNotifyDeniedAssist = true;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnAspectDeathPrefix.", ex);
            }

            _deathEvalStack.Push(eval);
        }

        private static bool OnAwardExperiencePrefix(int __0, string __1)
        {
            if (_deathEvalStack.Count == 0) return true;

            // Kill XP in amc::a(cwt, bool) always passes reason (__1) == null
            if (__1 == null)
            {
                DeathEvalContext eval = _deathEvalStack.Peek();
                if (eval.ShouldSuppressVanillaXp)
                {
                    eval.ShouldSuppressVanillaXp = false;
                    eval.VanillaXpWasSuppressed = true;
                    return false;
                }
            }

            return true;
        }

        private static void OnAspectDeathPostfix(object __instance)
        {
            if (_context == null || _config == null || _deathEvalStack.Count == 0) return;

            DeathEvalContext eval = _deathEvalStack.Pop();
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailXpApi xp = api.Xp;

                if (eval.ShouldGrantAssistXp && __instance != null)
                {
                    int nativeXp = xp.CalculateNativeKillXp(__instance);
                    if (nativeXp > 0)
                    {
                        xp.AwardPlayerExperience(nativeXp, null);
                        _context.Logger.Info(string.Format(
                            "Granted assist kill XP ({0} base XP) for '{1}' (player damage: {2:0.#}% >= {3:0.#}%).",
                            nativeXp, eval.VictimName, eval.DamagePercent, _config.MinPlayerDamagePercent));
                    }
                }
                else if (eval.VanillaXpWasSuppressed || (eval.ShouldNotifyDeniedAssist && __instance != null && xp.CalculateNativeKillXp(__instance) > 0))
                {
                    _context.Logger.Info(string.Format(
                        "Denied kill XP for '{0}' (player damage: {1:0.#}% < {2:0.#}%).",
                        eval.VictimName, eval.DamagePercent, _config.MinPlayerDamagePercent));

                    if (_config.ShowCombatLogMessages)
                    {
                        api.PostCombatLog(
                            string.Format(
                                "No XP gained for {0} (you dealt {1:0}% damage; minimum required: {2:0}%).",
                                eval.VictimName, eval.DamagePercent, _config.MinPlayerDamagePercent),
                            210, 185, 130);
                    }
                }

                if (eval.VictimGuid != Guid.Empty)
                {
                    _damageByVictim.Remove(eval.VictimGuid);
                    _pendingPlayerHits.Remove(eval.VictimGuid);
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnAspectDeathPostfix.", ex);
            }
        }

        private static void OnZoneOrLoadResetPostfix()
        {
            _damageByVictim.Clear();
            _pendingPlayerHits.Clear();
            _deathEvalStack.Clear();
        }

        private static bool IsAttackFromRealPlayer(UnderrailXpApi xp, object cwt)
        {
            Guid attackerGuid;
            string attackerFaction;
            bool isDoppelganger;
            if (!xp.ReadAttackSource(cwt, out attackerGuid, out attackerFaction, out isDoppelganger))
            {
                return false;
            }

            if (isDoppelganger) return true;

            Guid playerGuid = xp.GetPlayerCharacterGuid();
            return playerGuid != Guid.Empty && attackerGuid == playerGuid;
        }
    }
}
