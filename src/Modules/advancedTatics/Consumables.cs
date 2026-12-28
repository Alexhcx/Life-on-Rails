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
using System.Collections;
using System.Reflection;
using UnderrailModFramework;

namespace AdvancedTatics
{
    internal sealed partial class SoldierApi
    {
        internal enum Supply { Vanilla, None, Adrenaline, Healing, Booster, Spirit }
        private ConsumableApi _supplies;

        internal void ResolveConsumables() { _supplies = new ConsumableApi(this); }

        internal void InstallConsumables(object owner, Func<AdvancedTaticsModule.Decision> current, ModLogger logger)
        {
            if (_supplies != null) new ConsumableController(_supplies, owner, current, logger).Install();
        }

        private bool HalfHealth(object character)
        {
            float current, maximum;
            _game.Companion.GetHealth(character, out current, out maximum);
            return maximum > 0 && current > 0 && current <= maximum * 0.5f;
        }

        private bool BothWounded(object attacker, object victim)
        {
            return _supplies != null && HalfHealth(attacker) && HalfHealth(victim);
        }

        private sealed class ConsumableApi
        {
            internal readonly SoldierApi Soldier;
            internal readonly FieldInfo TurnSelector, TargetSelector, Combat, Healing, Adrenaline, Booster, Spirit;
            internal readonly MethodInfo Round, CanHeal, CanAdrenaline, CanBoost, CanSpirit;
            private readonly MethodInfo _traits, _hasPsi, _pool, _current, _maximum;

            internal ConsumableApi(SoldierApi soldier)
            {
                Soldier = soldier;
                Type tactic = soldier.Native("e1k"), type = soldier._soldier;
                TurnSelector = Field(soldier.Native("or"), "j");
                TargetSelector = Field(type, "c");
                Combat = Field(soldier.Native("d4n"), "a");
                Round = Method(Combat.FieldType, "ahm");
                Healing = Field(type, "v");
                Adrenaline = Field(type, "aa");
                Booster = Field(type, "ab");
                Spirit = Field(type, "ac");
                CanHeal = Method(soldier.Native("cot"), "b", soldier.Native("amc"));
                CanAdrenaline = Method(Adrenaline.FieldType, "a", tactic);
                CanBoost = Method(Booster.FieldType, "a", tactic);
                CanSpirit = Method(Spirit.FieldType, "a", tactic);
                _traits = Method(soldier.Native("efk"), "aj");
                _hasPsi = Method(_traits.ReturnType, "Contains").MakeGenericMethod(soldier.Native("c3v"));
                _pool = Method(soldier.Native("dcu"), "aa");
                _current = Method(_pool.ReturnType, "zo");
                _maximum = Method(_pool.ReturnType, "zm");
            }

            internal bool LowPsi(object character)
            {
                if (!(bool)_hasPsi.Invoke(_traits.Invoke(character, null), null)) return false;
                object pool = _pool.Invoke(Soldier._stats.Invoke(character, null), null);
                if (pool == null) return false;
                float max = (float)_maximum.Invoke(pool, null);
                return max > 0 && (float)_current.Invoke(pool, null) <= max * 0.5f;
            }
        }

        // Each tactic owns its attempt flags. No inventory, ability or save data is edited.
        private sealed class ConsumableController
        {
            private readonly ConsumableApi _api;
            private readonly SoldierApi _soldierApi;
            private readonly object _owner, _adrenaline, _healing, _booster, _spirit;
            private readonly Func<AdvancedTaticsModule.Decision> _current;
            private readonly ModLogger _log;
            private object _turn;
            private Guid _round;
            private bool _usedAdrenaline, _usedHealing, _usedPsi, _warned;

            internal ConsumableController(ConsumableApi api, object owner,
                Func<AdvancedTaticsModule.Decision> current, ModLogger log)
            {
                _api = api;
                _soldierApi = api.Soldier;
                _owner = owner;
                _current = current;
                _log = log;
                _adrenaline = api.Adrenaline.GetValue(owner);
                _healing = api.Healing.GetValue(owner);
                _booster = api.Booster.GetValue(owner);
                _spirit = api.Spirit.GetValue(owner);
            }

            internal void Install()
            {
                var turn = (IList)_soldierApi._choices.GetValue(_api.TurnSelector.GetValue(_owner));
                var target = (IList)_soldierApi._choices.GetValue(_api.TargetSelector.GetValue(_owner));
                object[] nodes = { _adrenaline, _healing, _booster, _spirit };
                int[] indices = new int[nodes.Length];
                for (int i = 0; i < nodes.Length; i++)
                {
                    int index = 0;
                    while (index < turn.Count && _soldierApi._node.GetValue(turn[index]) != nodes[i]) index++;
                    if (index == turn.Count) throw new InvalidOperationException("Missing soldier consumable decision.");
                    indices[i] = index;
                }
                // Keep the original predicates and their positions for actors outside the module.
                for (int i = 0; i < nodes.Length; i++)
                {
                    int index = indices[i];
                    var original = (Delegate)_soldierApi._condition.GetValue(turn[index]);
                    turn[index] = _soldierApi.Entry(nodes[i], owner =>
                        Choose() == Supply.Vanilla && (bool)original.DynamicInvoke(owner));
                }
                // The turn selector can run before a primary target has been chosen.
                // Check again after native targeting (including RandomEnemyTargeting).
                Insert(turn, indices[1]);
                Insert(target, 0);
            }

            private void Insert(IList choices, int index)
            {
                choices.Insert(index, _soldierApi.Entry(_adrenaline, owner => Choose() == Supply.Adrenaline));
                choices.Insert(index + 1, _soldierApi.Entry(_healing, owner => Choose() == Supply.Healing));
                choices.Insert(index + 2, _soldierApi.Entry(_booster, owner => Choose() == Supply.Booster));
                choices.Insert(index + 3, _soldierApi.Entry(_spirit, owner => Choose() == Supply.Spirit));
            }

            private Supply Choose()
            {
                var decision = _current();
                if (decision == null || decision.Tactic != _owner) return Supply.Vanilla;
                if (decision.SupplyChoice.HasValue) return decision.SupplyChoice.Value;
                decision.SupplyChoice = Supply.Vanilla;
                try { decision.SupplyChoice = Select(decision); }
                catch (Exception ex)
                {
                    if (!_warned) _log.Warn("Using original consumable decisions: " + ex.GetBaseException());
                    _warned = true;
                }
                return decision.SupplyChoice.Value;
            }

            private Supply Select(AdvancedTaticsModule.Decision decision)
            {
                object character = _soldierApi.EligibleCharacter(_owner), turn;
                var game = _soldierApi._game;
                if (character == null || !game.Companion.IsCharactersActiveCombatTurn(character, out turn))
                    return Supply.Vanilla;
                object combat = _api.Combat.GetValue(turn);
                if (combat == null) return Supply.Vanilla;
                Guid round = (Guid)_api.Round.Invoke(combat, null);
                if (turn != _turn || round != _round)
                {
                    _turn = turn;
                    _round = round;
                    _usedAdrenaline = _usedHealing = _usedPsi = false;
                }
                // A failed native action also returns to the selector. Do not retry it in a loop.
                bool lowHealth = (!_usedAdrenaline || !_usedHealing) && _soldierApi.HalfHealth(character);
                bool lowPsi = !_usedPsi && _api.LowPsi(character);
                if (!lowHealth && !lowPsi) return Supply.None;
                var target = _soldierApi.PrimaryTarget(decision);
                if (decision.Targets == null) return Supply.Vanilla;
                if (target == null && decision.Targets.Candidates.Exists(c => c.IsVisible)) return Supply.None;
                if (lowHealth)
                {
                    // Take the AP boost before healing raises HP above the threshold.
                    if (!_usedAdrenaline && target != null && (bool)_api.CanAdrenaline.Invoke(_adrenaline, new[] { _owner }))
                    {
                        _usedAdrenaline = true;
                        TacticalFeedback.Decision(decision.Targets.AttackerAmc, "Adrenaline selected: low health, enemy in sight.",
                            target: target.TargetAmc);
                        return Supply.Adrenaline;
                    }
                    if (!_usedHealing && (target == null || !_soldierApi.HalfHealth(game.GetCharacterFromAspect(target.TargetAmc))) &&
                        (bool)_api.CanHeal.Invoke(null, new[] { decision.Targets.AttackerAmc }))
                    {
                        _usedHealing = true;
                        TacticalFeedback.Decision(decision.Targets.AttackerAmc, "Healing selected: health at 50% or less.");
                        return Supply.Healing;
                    }
                }
                if (lowPsi && target != null)
                {
                    if ((bool)_api.CanBoost.Invoke(_booster, new[] { _owner }))
                    {
                        _usedPsi = true;
                        TacticalFeedback.Decision(decision.Targets.AttackerAmc, "Psi Booster selected: low psi.");
                        return Supply.Booster;
                    }
                    if ((bool)_api.CanSpirit.Invoke(_spirit, new[] { _owner }))
                    {
                        _usedPsi = true;
                        TacticalFeedback.Decision(decision.Targets.AttackerAmc, "Spirit Potion selected: low psi, no usable booster.");
                        return Supply.Spirit;
                    }
                }
                return Supply.None;
            }
        }
    }
}
