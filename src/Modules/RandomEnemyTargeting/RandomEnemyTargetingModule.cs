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
using System.Globalization;
using System.Text;
using HarmonyLib;
using UnderrailModFramework;

namespace RandomEnemyTargeting
{
    public sealed class RandomEnemyTargetingModule : IUnderrailModule
    {
        public string Id { get { return "RandomEnemyTargeting"; } }
        public string Name { get { return "Random Enemy Targeting"; } }
        public string Version { get { return "1.4.0"; } }
        public string Author { get { return "CustomMod"; } }
        public string Description
        {
            get { return "Randomizes combat targets with separate targeting rules for melee, ranged and psi attackers."; }
        }

        private static ModContext _context;
        private static RandomEnemyTargetingConfig _config;
        private static readonly Random _rng = new Random();

        // Tracks combatants who have already had their Turn-1 randomization in the current combat
        private static readonly HashSet<Guid> _randomizedThisCombat = new HashSet<Guid>();
        // Tracks combatants queued to re-evaluate their target once at the start of their current turn
        private static readonly HashSet<Guid> _pendingTurnRetarget = new HashSet<Guid>();
        private static readonly HashSet<Guid> _pendingRetreat = new HashSet<Guid>();

        public void Initialize(ModContext context)
        {
            _context = context;
            _config = context.LoadConfig(RandomEnemyTargetingConfig.CreateDefault);
            _config.Clamp();
            context.SaveConfig(_config);

            UnderrailGameApi api = context.GameApi;
            if (api == null || !api.IsInitialized || api.Ai == null || !api.Ai.IsInitialized)
            {
                context.Logger.Error("UnderrailAiApi is not ready; RandomEnemyTargeting patches were not applied.");
                return;
            }

            UnderrailAiApi ai = api.Ai;

            context.Harmony.Patch(
                ai.CombatTurnStartMethod,
                prefix: new HarmonyMethod(typeof(RandomEnemyTargetingModule), "OnCombatTurnStartPrefix"));

            context.Harmony.Patch(
                ai.ShouldClearTargetMethod,
                postfix: new HarmonyMethod(typeof(RandomEnemyTargetingModule), "OnShouldClearTargetPostfix"));

            context.Harmony.Patch(
                ai.SelectTargetExecuteMethod,
                prefix: new HarmonyMethod(typeof(RandomEnemyTargetingModule), "OnSelectTargetPrefix"));

            if (ai.CheckTargetExecuteMethod != null && _config.Ranged.MinEnemyDistance > 0)
            {
                context.Harmony.Patch(
                    ai.CheckTargetExecuteMethod,
                    prefix: new HarmonyMethod(typeof(RandomEnemyTargetingModule), "OnCheckTargetPrefix"));
            }

            if (api.StartCombatMethod != null)
            {
                context.Harmony.Patch(
                    api.StartCombatMethod,
                    prefix: new HarmonyMethod(typeof(RandomEnemyTargetingModule), "OnStartCombatPrefix"));
            }

            if (api.EndCombatMethod != null)
            {
                context.Harmony.Patch(
                    api.EndCombatMethod,
                    postfix: new HarmonyMethod(typeof(RandomEnemyTargetingModule), "OnCombatOrZoneResetPostfix"));
            }

            if (api.Companion != null && api.Companion.IsInitialized)
            {
                if (api.Companion.ZoneEnterMethod != null)
                {
                    context.Harmony.Patch(
                        api.Companion.ZoneEnterMethod,
                        postfix: new HarmonyMethod(typeof(RandomEnemyTargetingModule), "OnCombatOrZoneResetPostfix"));
                }

                if (api.Companion.LoadGameMethod != null)
                {
                    context.Harmony.Patch(
                        api.Companion.LoadGameMethod,
                        postfix: new HarmonyMethod(typeof(RandomEnemyTargetingModule), "OnCombatOrZoneResetPostfix"));
                }
            }

            context.Logger.Info(string.Format(
                CultureInfo.InvariantCulture,
                "Patches applied! OnlyHostileToPlayer={0}, PreferVisibleTargets={1}, ReevaluateEachTurn={2} ({3}%), MaxTargetDistance={4:0.#}, RespectScriptedTargets={5}",
                _config.OnlyHostileToPlayer,
                _config.PreferVisibleTargets,
                _config.ReevaluateEachTurn,
                _config.ReevaluateChancePercent,
                _config.MaxTargetDistance,
                _config.RespectScriptedTargets));
        }

        public void Unload()
        {
            OnCombatOrZoneResetPostfix();
            _context = null;
            _config = null;
        }

        private static void OnStartCombatPrefix()
        {
            try
            {
                if (_context == null || _context.GameApi == null) return;
                // crp::ahn also fires when additional combatants join an already-active combat.
                // Only wipe combat-wide tracking when transitioning from out-of-combat into combat.
                if (!_context.GameApi.IsInCombat())
                {
                    OnCombatOrZoneResetPostfix();
                }
            }
            catch
            {
            }
        }

        private static void OnCombatOrZoneResetPostfix()
        {
            _randomizedThisCombat.Clear();
            _pendingTurnRetarget.Clear();
            _pendingRetreat.Clear();
        }

        /// <summary>
        /// Prefix on bm6::u() (called from crp::f() at the start of EVERY NPC combat turn before sensors and tactics run).
        /// Queues eligible enemies for a single target re-evaluation on their first check this turn,
        /// overriding real-time first-sight lock on Turn 1 and optionally re-rolling on Turns 2+.
        /// </summary>
        private static void OnCombatTurnStartPrefix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return;
                UnderrailAiApi ai = _context.GameApi.Ai;
                if (ai == null || !ai.IsInitialized) return;

                object entity = ai.GetEntityFromAi(__instance);
                object attacker = ai.GetCharacterAspectFromEntity(entity);
                if (_config.OnlyHostileToPlayer && !ai.IsCharacterAspectHostileToPlayer(attacker))
                {
                    return;
                }

                Guid attackerGuid = ai.GetEntityGuid(entity);
                if (attackerGuid == Guid.Empty) return;

                object character = _context.GameApi.GetCharacterFromAspect(attacker);
                AiCombatArchetype archetype = ai.GetCombatArchetype(character);
                _pendingRetreat.Remove(attackerGuid);
                if (archetype == AiCombatArchetype.Ranged && _config.Ranged.MinEnemyDistance > 0 &&
                    ai.CheckTargetExecuteMethod != null)
                    _pendingRetreat.Add(attackerGuid);

                // An unused request from a skipped turn must not override this turn's profile.
                _pendingTurnRetarget.Remove(attackerGuid);
                if (_randomizedThisCombat.Add(attackerGuid))
                {
                    // Always randomize on the combatant's first turn so real-time pre-combat targeting
                    // does not lock them onto whichever ally walked into sight first.
                    _pendingTurnRetarget.Add(attackerGuid);
                    return;
                }

                TargetingRules rules = _config.GetRules(archetype);
                int chance = rules.ReevaluateChancePercent;
                if (rules.ReevaluateEachTurn && chance > 0 && (chance >= 100 || _rng.Next(100) < chance))
                {
                    _pendingTurnRetarget.Add(attackerGuid);
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnCombatTurnStartPrefix: " + ex.Message);
            }
        }

        // Some tactics check an existing target, others go directly to selection. Resume
        // the same node after movement so the shot preview uses the new position.
        private static bool OnCheckTargetPrefix(object __instance, ref object __result)
        {
            if (_pendingRetreat.Count == 0 || _context == null) return true;
            try
            {
                UnderrailAiApi ai = _context.GameApi.Ai;
                if (!_pendingRetreat.Contains(ai.GetAttackerGuidFromNode(__instance))) return true;
                return !TryRetreat(__instance, ai.EvaluateTargetsForNode(__instance), ref __result);
            }
            catch (Exception ex)
            {
                _context.Logger.Warn("Could not check ranged movement: " + ex.GetBaseException().Message);
                return true;
            }
        }

        private static bool TryRetreat(object node, AiTargetEvaluation eval, ref object result)
        {
            if (eval == null || !_pendingRetreat.Remove(eval.AttackerGuid) || eval.VisibleEnemyCount <= 0 ||
                (_config.RespectScriptedTargets && (eval.HasFixedEnemy || eval.HasPreferredEnemy))) return false;
            try
            {
                UnderrailAiApi ai = _context.GameApi.Ai;
                if ((_config.OnlyHostileToPlayer && !ai.IsCharacterAspectHostileToPlayer(eval.AttackerAmc)) ||
                    ai.GetCombatArchetype(eval.AttackerEfk) != AiCombatArchetype.Ranged ||
                    !ai.TryRetreatFromVisibleEnemies(eval, _config.Ranged.MinEnemyDistance)) return false;
                result = node;
                if (_config.DebugLogTargetChoices)
                    _context.Logger.Info(eval.AttackerName + " [Ranged] queued a retreat before targeting.");
                return true;
            }
            catch (Exception ex)
            {
                _context.Logger.Warn("Could not retreat: " + ex.GetBaseException().Message);
                return false;
            }
        }

        /// <summary>
        /// Postfix on cf4::a() ("Should clear current PrimaryTarget and re-select?").
        /// Consumes the once-per-turn retarget flag so the enemy clears its stale target and runs bq1::f7(),
        /// when there are alternatives or the only eligible target differs from the current one.
        /// </summary>
        private static void OnShouldClearTargetPostfix(object __instance, ref bool __result)
        {
            try
            {
                if (_pendingTurnRetarget.Count == 0 || _context == null || _config == null || __instance == null)
                {
                    return;
                }

                UnderrailAiApi ai = _context.GameApi.Ai;
                if (ai == null || !ai.IsInitialized) return;

                Guid attackerGuid = ai.GetAttackerGuidFromNode(__instance);
                if (attackerGuid == Guid.Empty || !_pendingTurnRetarget.Remove(attackerGuid))
                {
                    return;
                }

                // Vanilla already decided to clear and re-select the target.
                if (__result) return;

                AiTargetEvaluation eval = ai.EvaluateTargetsForNode(__instance);
                if (eval == null) return;

                if (_config.OnlyHostileToPlayer && !ai.IsCharacterAspectHostileToPlayer(eval.AttackerAmc))
                {
                    return;
                }

                if (_config.RespectScriptedTargets && (eval.HasFixedEnemy || eval.HasPreferredEnemy))
                {
                    return;
                }

                AiCombatArchetype archetype = ai.GetCombatArchetype(eval.AttackerEfk);
                List<AiTargetCandidate> pool = BuildCandidatePool(eval, _config.GetRules(archetype));
                if (pool.Count >= 2)
                {
                    __result = true;
                }
                else if (pool.Count == 1)
                {
                    Guid currentTargetGuid = ai.GetCurrentPrimaryTargetGuid(eval.AiProps);
                    if (currentTargetGuid != Guid.Empty && pool[0].TargetGuid != currentTargetGuid)
                    {
                        __result = true;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnShouldClearTargetPostfix: " + ex.Message);
            }
        }

        /// <summary>
        /// Prefix on bq1::f7() (Underrail's turn-based primary target selector).
        /// Replaces deterministic closest-target selection with random selection from the highest-priority
        /// valid target pool while preserving stealth, faction hostility, turret LoS, stasis, force-field, and scripted rules.
        /// </summary>
        private static bool OnSelectTargetPrefix(object __instance, ref object __result)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return true;
                UnderrailAiApi ai = _context.GameApi.Ai;
                if (ai == null || !ai.IsInitialized) return true;

                AiTargetEvaluation eval = ai.EvaluateTargetsForNode(__instance);
                if (eval == null) return true;
                if (TryRetreat(__instance, eval, ref __result)) return false;

                if (eval.AttackerGuid != Guid.Empty)
                {
                    _pendingTurnRetarget.Remove(eval.AttackerGuid);
                }

                if (_config.OnlyHostileToPlayer && !ai.IsCharacterAspectHostileToPlayer(eval.AttackerAmc))
                {
                    return true;
                }

                if (_config.RespectScriptedTargets && (eval.HasFixedEnemy || eval.HasPreferredEnemy))
                {
                    return true;
                }

                if (eval.VisibleEnemyCount <= 0)
                {
                    return true;
                }

                AiCombatArchetype archetype = ai.GetCombatArchetype(eval.AttackerEfk);
                TargetingRules rules = _config.GetRules(archetype);
                List<AiTargetCandidate> pool = BuildCandidatePool(eval, rules);
                if (pool.Count == 0)
                {
                    return true;
                }

                double[] weights = null;
                double?[] chances = null;
                AiTargetCandidate chosen;
                // Only melee breaks ties uniformly when everyone is outside the radius.
                bool meleeTie = archetype == AiCombatArchetype.Melee && rules.MaxTargetDistance > 0f &&
                    pool[0].Distance > rules.MaxTargetDistance;
                if (rules.Weights != null && pool.Count > 1 && !meleeTie)
                {
                    weights = new double[pool.Count];
                    if (archetype == AiCombatArchetype.Ranged) chances = new double?[pool.Count];
                    for (int i = 0; i < pool.Count; i++)
                    {
                        weights[i] = WeightedTargeting.GetWeight(_context.GameApi, pool[i], rules.Weights);
                        if (chances != null) chances[i] = ai.GetRangedHitChance(eval, pool[i]);
                    }
                    if (chances != null) WeightedTargeting.ApplyHitChances(weights, chances);
                    chosen = pool[WeightedTargeting.Roll(weights, _rng.NextDouble())];
                }
                else
                {
                    chosen = pool[_rng.Next(pool.Count)];
                }
                ai.SetPrimaryTarget(eval.AiProps, chosen.TargetAmc);
                __result = ai.GetSelectTargetSuccessNode(__instance);

                if (_config.DebugLogTargetChoices)
                {
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < pool.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "{0} (d={1:0.0}{2}",
                            pool[i].TargetName,
                            pool[i].Distance,
                            pool[i].IsVisible ? ", LoS" : "");
                        if (chances != null && chances[i].HasValue)
                            sb.AppendFormat(CultureInfo.InvariantCulture, ", hit={0:0%}", chances[i].Value);
                        if (weights != null) sb.AppendFormat(CultureInfo.InvariantCulture, ", w={0:0.##}", weights[i]);
                        sb.Append(')');
                    }
                    string attackerLabel = eval.AttackerName + " [" + archetype + "]";
                    string logMsg = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} randomly targeted '{1}' (d={2:0.0}) from {3} candidate(s): [{4}]",
                        attackerLabel,
                        chosen.TargetName,
                        chosen.Distance,
                        pool.Count,
                        sb.ToString());
                    _context.Logger.Info(logMsg);
                    _context.GameApi.PostCombatLog(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "[RandomTarget] {0} -> {1} (d={2:0.0}) [{3}]",
                            attackerLabel,
                            chosen.TargetName,
                            chosen.Distance,
                            sb.ToString()),
                        190, 210, 255);
                }

                return false;
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnSelectTargetPrefix (falling back to vanilla): " + ex.Message);
                return true;
            }
        }

        private static List<AiTargetCandidate> BuildCandidatePool(AiTargetEvaluation eval, TargetingRules rules)
        {
            List<AiTargetCandidate> tier1 = new List<AiTargetCandidate>();
            List<AiTargetCandidate> tier2 = new List<AiTargetCandidate>();
            List<AiTargetCandidate> tier3 = new List<AiTargetCandidate>();

            for (int i = 0; i < eval.Candidates.Count; i++)
            {
                AiTargetCandidate c = eval.Candidates[i];
                if (c.IsStasisDeprioritized)
                {
                    tier3.Add(c);
                }
                else if (c.IsDeprioritized)
                {
                    tier2.Add(c);
                }
                else
                {
                    tier1.Add(c);
                }
            }

            List<AiTargetCandidate> pool = tier1.Count > 0
                ? tier1
                : (tier2.Count > 0 ? tier2 : tier3);

            if (pool.Count <= 1) return pool;

            if (rules.PreferVisibleTargets)
            {
                List<AiTargetCandidate> visiblePool = new List<AiTargetCandidate>();
                for (int i = 0; i < pool.Count; i++)
                {
                    if (pool[i].IsVisible) visiblePool.Add(pool[i]);
                }
                if (visiblePool.Count > 0)
                {
                    pool = visiblePool;
                }
            }

            if (pool.Count <= 1) return pool;

            if (rules.MaxTargetDistance > 0f)
            {
                List<AiTargetCandidate> inRangePool = new List<AiTargetCandidate>();
                for (int i = 0; i < pool.Count; i++)
                {
                    if (pool[i].Distance <= rules.MaxTargetDistance) inRangePool.Add(pool[i]);
                }
                if (inRangePool.Count > 0)
                {
                    pool = inRangePool;
                }
                else if (rules.Weights is MeleeOverrides)
                {
                    // Keep equidistant nearest targets so clearing and selection agree.
                    double nearest = double.MaxValue;
                    for (int i = 0; i < pool.Count; i++)
                        nearest = Math.Min(nearest, pool[i].Distance);
                    for (int i = 0; i < pool.Count; i++)
                        if (pool[i].Distance == nearest) inRangePool.Add(pool[i]);
                    pool = inRangePool;
                }
            }

            return pool;
        }
    }
}
