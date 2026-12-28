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
using System.Reflection;
using HarmonyLib;
using UnderrailModFramework;

namespace AlliesFriendlyFire
{
    public sealed class AlliesFriendlyFireModule : IUnderrailModule
    {
        public string Id { get { return "AlliesFriendlyFire"; } }
        public string Name { get { return "Allies Friendly Fire Tolerance"; } }
        public string Version { get { return "1.1.0"; } }
        public string Author { get { return "CustomMod"; } }
        public string Description
        {
            get { return "Allows a configurable number of friendly-fire hits on allies during combat before they turn hostile."; }
        }

        private sealed class AllyHitState
        {
            public int Hits;
            public DateTime LastHitUtc;
            public int LastBarkIndex = -1;
            public string VictimName;
            public string VictimFactionId;
            public object AttackerAmc;
            public object VictimAmc;
            public bool BreakAttackerStealth;
            public bool BreakVictimStealth;
            public object ZoneContext;
            public bool NotifyCombatMgr;
            public bool TriggerHostility;
            public bool StartCombatNullInit;
            public bool ForceHostility;
        }

        private static readonly object StateLock = new object();
        private static readonly Dictionary<Guid, AllyHitState> HitsByNpc = new Dictionary<Guid, AllyHitState>();
        private static readonly Random BarkRng = new Random();

        private static ModContext _context;
        private static AlliesFriendlyFireConfig _config;

        [ThreadStatic]
        private static bool _bypassHostilityPatch;

        public void Initialize(ModContext context)
        {
            _context = context;
            _config = context.LoadConfig(AlliesFriendlyFireConfig.CreateDefault);

            bool configUpdated = _config.EnsureUpgraded();
            if (_config.HitsToTurnHostile < 1) { _config.HitsToTurnHostile = 1; configUpdated = true; }
            if (_config.MultiHitCooldownMs < 0) { _config.MultiHitCooldownMs = 0; configUpdated = true; }
            if (configUpdated)
            {
                context.SaveConfig(_config);
            }

            UnderrailGameApi api = context.GameApi;
            if (api == null || !api.IsInitialized)
            {
                context.Logger.Error("UnderrailGameApi is not ready; AlliesFriendlyFire patches were not applied.");
                return;
            }

            // 1. Patch central hostility registration: awq::a(...)
            var hostilityPrefix = new HarmonyMethod(typeof(AlliesFriendlyFireModule), "OnRegisterHostilityPrefix");
            context.Harmony.Patch(api.RegisterHostilityMethod, prefix: hostilityPrefix);

            // 2. Patch combat start/end to reset per-battle counters
            var startCombatPrefix = new HarmonyMethod(typeof(AlliesFriendlyFireModule), "OnStartCombatPrefix");
            context.Harmony.Patch(api.StartCombatMethod, prefix: startCombatPrefix);

            var endCombatPostfix = new HarmonyMethod(typeof(AlliesFriendlyFireModule), "OnEndCombatPostfix");
            context.Harmony.Patch(api.EndCombatMethod, postfix: endCombatPostfix);

            // 3. Patch character death to guarantee immediate hostility if an ally is killed
            var diePostfix = new HarmonyMethod(typeof(AlliesFriendlyFireModule), "OnCharacterDiePostfix");
            context.Harmony.Patch(api.CharacterDieMethod, postfix: diePostfix);

            context.Logger.Info(string.Format(
                "Patches applied! HitsToTurnHostile={0}, OnlyInCombat={1}, ResetOnCombatEnd={2}, HostileOnKill={3}, MinRelationLevel={4}, MultiHitCooldownMs={5}, ShowAllyBarks={6} ({7} lines)",
                _config.HitsToTurnHostile,
                _config.OnlyInCombat,
                _config.ResetOnCombatEnd,
                _config.HostileOnKill,
                _config.MinRelationLevel,
                _config.MultiHitCooldownMs,
                _config.ShowAllyBarks,
                _config.AllyHitBarks != null ? _config.AllyHitBarks.Count : 0));
        }

        public void Unload()
        {
            if (_context != null && _context.Harmony != null)
            {
                _context.Harmony.UnpatchAll(_context.Harmony.Id);
            }
            ClearAllCounters("Unload");
        }

        private static void ClearAllCounters(string reason)
        {
            int cleared;
            lock (StateLock)
            {
                cleared = HitsByNpc.Count;
                HitsByNpc.Clear();
            }
            if (cleared > 0 && _context != null)
            {
                _context.Logger.Info("Friendly-fire counters reset (" + cleared + " NPC(s), reason: " + reason + ").");
            }
        }

        private static string PickRandomBark(AllyHitState state)
        {
            if (_config == null || _config.AllyHitBarks == null || _config.AllyHitBarks.Count == 0)
            {
                return null;
            }

            var validIndices = new List<int>(_config.AllyHitBarks.Count);
            for (int i = 0; i < _config.AllyHitBarks.Count; i++)
            {
                if (!string.IsNullOrEmpty(_config.AllyHitBarks[i]))
                {
                    validIndices.Add(i);
                }
            }
            if (validIndices.Count == 0) return null;

            int chosenIndex;
            if (validIndices.Count == 1)
            {
                chosenIndex = validIndices[0];
            }
            else
            {
                // Avoid repeating the same bark twice in a row on the same ally
                int pick;
                do
                {
                    pick = validIndices[BarkRng.Next(validIndices.Count)];
                }
                while (pick == state.LastBarkIndex);
                chosenIndex = pick;
            }

            state.LastBarkIndex = chosenIndex;
            return _config.AllyHitBarks[chosenIndex];
        }

        private static bool IsFactionExcluded(string factionId)
        {
            if (string.IsNullOrEmpty(factionId) || _config == null || _config.ExcludedFactionIds == null)
            {
                return false;
            }
            for (int i = 0; i < _config.ExcludedFactionIds.Count; i++)
            {
                if (string.Equals(_config.ExcludedFactionIds[i], factionId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Harmony Prefix for awq::a(amc attacker, amc victim, bool breakAttackerStealth, bool breakVictimStealth,
        /// object zoneContext, bool notifyCombatMgr, bool triggerHostility, bool startCombatNullInit, bool forceHostility).
        /// </summary>
        private static bool OnRegisterHostilityPrefix(
            object __0,
            object __1,
            bool __2,
            bool __3,
            object __4,
            bool __5,
            bool __6,
            bool __7,
            bool __8)
        {
            if (_bypassHostilityPatch || _context == null || _config == null)
            {
                return true;
            }

            if (_config.HitsToTurnHostile <= 1)
            {
                return true;
            }

            try
            {
                UnderrailGameApi api = _context.GameApi;
                if (__0 == null || __1 == null || ReferenceEquals(__0, __1))
                {
                    return true;
                }

                // When restricted to combat, require active turn-based combat
                if (_config.OnlyInCombat && !api.IsInCombat())
                {
                    return true;
                }

                object attackerChar = api.GetCharacterFromAspect(__0);
                object victimChar = api.GetCharacterFromAspect(__1);
                if (attackerChar == null || victimChar == null)
                {
                    return true;
                }

                string attackerFaction = api.GetCharacterFactionId(attackerChar);
                string victimFaction = api.GetCharacterFactionId(victimChar);

                // Only handle player hits on NPCs from another faction
                if (!string.Equals(attackerFaction, api.PlayerFactionId, StringComparison.Ordinal))
                {
                    return true;
                }
                if (string.IsNullOrEmpty(victimFaction) ||
                    string.Equals(victimFaction, api.PlayerFactionId, StringComparison.Ordinal))
                {
                    return true;
                }
                if (IsFactionExcluded(victimFaction))
                {
                    return true;
                }

                // If the game already ignores player friendly fire on this NPC (flag 524288), let vanilla proceed
                if (api.HasCharacterFlag(victimChar, UnderrailGameApi.VanillaIgnorePlayerFriendlyFireFlag))
                {
                    return true;
                }

                // Check whether the NPC is friendly/allied toward the player
                FactionRelation relation = api.GetRelationToFaction(victimChar, api.PlayerFactionId);
                if ((int)relation < _config.MinRelationLevel)
                {
                    return true;
                }

                // If the NPC is already dead before this call (e.g., Backblast), trigger hostility immediately
                if (_config.HostileOnKill && api.IsCharacterDead(victimChar))
                {
                    LogKillHostility(api, api.GetCharacterName(victimChar), victimFaction);
                    return true;
                }

                Guid victimGuid = api.GetCharacterGuid(victimChar);
                if (victimGuid == Guid.Empty)
                {
                    return true;
                }

                string victimName = api.GetCharacterName(victimChar);
                DateTime now = DateTime.UtcNow;
                int currentHits;
                bool debounced = false;
                string selectedBark = null;

                lock (StateLock)
                {
                    AllyHitState state;
                    if (!HitsByNpc.TryGetValue(victimGuid, out state))
                    {
                        state = new AllyHitState();
                        HitsByNpc[victimGuid] = state;
                    }

                    if (_config.MultiHitCooldownMs > 0 &&
                        state.Hits > 0 &&
                        (now - state.LastHitUtc).TotalMilliseconds < _config.MultiHitCooldownMs)
                    {
                        debounced = true;
                    }
                    else
                    {
                        state.Hits++;
                        state.LastHitUtc = now;
                        if (_config.ShowAllyBarks && state.Hits < _config.HitsToTurnHostile)
                        {
                            selectedBark = PickRandomBark(state);
                        }
                    }

                    state.VictimName = victimName;
                    state.VictimFactionId = victimFaction;
                    state.AttackerAmc = __0;
                    state.VictimAmc = __1;
                    state.BreakAttackerStealth = __2;
                    state.BreakVictimStealth = __3;
                    state.ZoneContext = __4;
                    state.NotifyCombatMgr = __5;
                    state.TriggerHostility = __6;
                    state.StartCombatNullInit = __7;
                    state.ForceHostility = __8;

                    currentHits = state.Hits;
                }

                if (currentHits >= _config.HitsToTurnHostile)
                {
                    lock (StateLock)
                    {
                        HitsByNpc.Remove(victimGuid);
                    }

                    _context.Logger.Info(string.Format(
                        "Friendly-fire limit reached on '{0}' (faction '{1}'): {2}/{3}. Allowing hostility.",
                        victimName, victimFaction, currentHits, _config.HitsToTurnHostile));

                    if (_config.ShowCombatLogWarnings)
                    {
                        api.PostCombatLog(
                            string.Format("{0} has reached the friendly-fire limit ({1}/{2}) and turned hostile!",
                                victimName, currentHits, _config.HitsToTurnHostile),
                            255, 80, 80);
                    }

                    // Let the original method execute and register hostility normally
                    return true;
                }

                // Suppress hostility while preserving vanilla stealth breaking (IL_0464 in awq::a)
                if (__2) api.BreakStealth(__0);
                if (__3) api.BreakStealth(__1);

                if (!debounced)
                {
                    int remaining = _config.HitsToTurnHostile - currentHits;
                    _context.Logger.Info(string.Format(
                        "Friendly-fire hit tolerated on '{0}' (faction '{1}', relation={2}): {3}/{4} ({5} remaining).",
                        victimName, victimFaction, relation, currentHits, _config.HitsToTurnHostile, remaining));

                    if (!string.IsNullOrEmpty(selectedBark))
                    {
                        if (api.SpeakOverhead(__1, selectedBark, true))
                        {
                            _context.Logger.Info(string.Format("Ally '{0}' barked: \"{1}\"", victimName, selectedBark));
                        }
                    }

                    if (_config.ShowCombatLogWarnings)
                    {
                        string msg = remaining == 1
                            ? string.Format("Warning: you hit ally {0} ({1}/{2}). The next hit will turn them hostile!",
                                victimName, currentHits, _config.HitsToTurnHostile)
                            : string.Format("Warning: you hit ally {0} ({1}/{2} hits before turning hostile).",
                                victimName, currentHits, _config.HitsToTurnHostile);
                        api.PostCombatLog(msg, 255, 195, 60);
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnRegisterHostilityPrefix; falling back to vanilla behavior.", ex);
                return true;
            }
        }

        /// <summary>
        /// Harmony Postfix for efk::a(cwt attackData, cru damageResult, bool flag) (Character.Die).
        /// Ensures killing an ally triggers immediate hostility even below the hit threshold.
        /// </summary>
        private static void OnCharacterDiePostfix(object __instance, object __0)
        {
            if (_bypassHostilityPatch || _context == null || _config == null || !_config.HostileOnKill)
            {
                return;
            }

            try
            {
                UnderrailGameApi api = _context.GameApi;
                if (__instance == null) return;

                Guid victimGuid = api.GetCharacterGuid(__instance);
                AllyHitState tracked = null;
                if (victimGuid != Guid.Empty)
                {
                    lock (StateLock)
                    {
                        if (HitsByNpc.TryGetValue(victimGuid, out tracked))
                        {
                            HitsByNpc.Remove(victimGuid);
                        }
                    }
                }

                string killerFaction = api.GetAttackerFactionFromAttackData(__0);
                bool killedByPlayer = string.Equals(killerFaction, api.PlayerFactionId, StringComparison.Ordinal);

                if (!killedByPlayer)
                {
                    return;
                }

                string victimFaction = api.GetCharacterFactionId(__instance);
                if (string.IsNullOrEmpty(victimFaction) ||
                    string.Equals(victimFaction, api.PlayerFactionId, StringComparison.Ordinal) ||
                    IsFactionExcluded(victimFaction))
                {
                    return;
                }

                // Already hostile; nothing else to do
                FactionRelation relation = api.GetRelationToFaction(__instance, api.PlayerFactionId);
                if (relation == FactionRelation.Hostile)
                {
                    return;
                }

                bool wasAlly = tracked != null || (int)relation >= _config.MinRelationLevel;
                if (!wasAlly)
                {
                    return;
                }

                if (api.HasCharacterFlag(__instance, UnderrailGameApi.VanillaIgnorePlayerFriendlyFireFlag))
                {
                    return;
                }

                string victimName = api.GetCharacterName(__instance);
                LogKillHostility(api, victimName, victimFaction);

                _bypassHostilityPatch = true;
                try
                {
                    if (tracked != null && tracked.AttackerAmc != null && tracked.VictimAmc != null)
                    {
                        api.RegisterHostilityMethod.Invoke(null, new object[]
                        {
                            tracked.AttackerAmc,
                            tracked.VictimAmc,
                            tracked.BreakAttackerStealth,
                            tracked.BreakVictimStealth,
                            tracked.ZoneContext,
                            tracked.NotifyCombatMgr,
                            true,
                            tracked.StartCombatNullInit,
                            tracked.ForceHostility
                        });
                    }
                    else
                    {
                        api.ForceCharacterHostileToPlayer(__instance);
                    }
                }
                finally
                {
                    _bypassHostilityPatch = false;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnCharacterDiePostfix.", ex);
            }
        }

        private static void LogKillHostility(UnderrailGameApi api, string victimName, string victimFaction)
        {
            _context.Logger.Info(string.Format(
                "Ally '{0}' (faction '{1}') was killed by the player. Registering immediate hostility.",
                victimName, victimFaction));

            if (_config.ShowCombatLogWarnings)
            {
                api.PostCombatLog(
                    string.Format("You killed ally {0}! Their faction has turned hostile.", victimName),
                    255, 65, 65);
            }
        }

        /// <summary>
        /// Harmony Prefix for crp::ahn(amc, bool) (StartCombat).
        /// Clears any stale state when a new battle starts (e.g., after loading a save).
        /// </summary>
        private static void OnStartCombatPrefix()
        {
            if (_context == null || _config == null || !_config.ResetOnCombatEnd) return;
            try
            {
                if (!_context.GameApi.IsInCombat())
                {
                    ClearAllCounters("StartCombat");
                }
            }
            catch { }
        }

        /// <summary>
        /// Harmony Postfix for crp::ahr() (EndCombat).
        /// Resets friendly-fire counters at the end of each battle.
        /// </summary>
        private static void OnEndCombatPostfix()
        {
            if (_context == null || _config == null || !_config.ResetOnCombatEnd) return;
            ClearAllCounters("EndCombat");
        }
    }
}
