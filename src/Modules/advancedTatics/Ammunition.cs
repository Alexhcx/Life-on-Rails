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
        private AmmoApi _magazines;
        internal MethodInfo NormalAttack { get { return _magazines.NormalAttack; } }
        internal void ResolveAmmo() { _magazines = new AmmoApi(this); }

        internal void InstallAmmo(object owner, Func<AdvancedTaticsModule.Decision> current, ModLogger logger)
        {
            if (_magazines != null) new AmmoController(this, owner, current, logger).Install();
        }

        internal sealed class AmmoState
        {
            internal object Actor, Weapon, Turn, Reload;
            internal Guid Round;
            internal int Rounds;
            internal bool Magazine, Exhausted, Switch, LowBattery;
            internal bool Empty { get { return Magazine && Rounds == 0; } }
        }

        // The regular attack fallback can also run after a failed special attack, without
        // visiting the weapon selector again. Never queue an empty gun through that path.
        internal bool CanFire(object node)
        {
            object owner = _magazines.Owner.Invoke(node, null);
            if (owner == null || owner.GetType() != _soldier) return true;
            var state = _magazines.Read(owner, false);
            return state == null || !state.Empty;
        }

        private bool ReloadBeforeFollowUp(AdvancedTaticsModule.Decision decision)
        {
            if (_magazines == null) return false;
            var state = _magazines.Read(decision.Tactic, true);
            return state != null && state.Reload != null;
        }

        private sealed class AmmoApi
        {
            private readonly SoldierApi _api;
            internal readonly FieldInfo Prepare, Resume, End, Stow, Swap, Equip, Reload, Perform;
            internal readonly MethodInfo Owner, NormalAttack, Queue;
            private readonly FieldInfo _combat;
            private readonly MethodInfo _round;
            private readonly MethodInfo _type, _capacity, _free, _other, _usable, _unarmed, _power, _charge;
            private readonly MethodInfo _inventory, _items, _count, _definition, _roundType, _caliber;
            private readonly MethodInfo _skill, _invoke, _ready;
            private readonly Type _cartridge, _reload, _invocation;
            private readonly ConstructorInfo _aspectRef, _actorRef;

            internal AmmoApi(SoldierApi api)
            {
                _api = api;
                Type soldier = api._soldier, root = api.Native("or"), character = api.Native("efk");
                Type gun = api.Native("cd1"), definition = api.Native("bke"), actor = api.Native("amc");
                Prepare = Field(soldier, "c");
                Stow = Field(soldier, "l");
                Swap = Field(soldier, "g");
                Equip = Field(soldier, "k");
                Reload = Field(soldier, "h");
                Resume = Field(root, "j");
                End = Field(root, "c");
                Perform = Field(Swap.FieldType, "a");
                _combat = Field(api.Native("d4n"), "a");
                _round = Method(_combat.FieldType, "ahm");
                Owner = Method(api.Native("abg"), "b");
                NormalAttack = Method(api.Native("clo"), "ip");
                _type = Method(definition, "ak");
                _capacity = Method(definition, "f");
                _power = Method(api.Native("bk3"), "ba");
                _charge = Method(api.Native("coh"), "agl");
                _free = Method(api.Native("eub"), "a", gun);
                _other = Method(api.Native("dcu"), "q");
                _usable = Method(api.Native("d3k"), "a", character, gun, typeof(bool));
                _unarmed = Method(api.Native("euf"), "o", gun);
                _inventory = Method(character, "m");
                _items = Method(_inventory.ReturnType, "z2");
                _count = Method(api.Native("coh"), "agg");
                _cartridge = api.Native("dng");
                _definition = Method(_cartridge, "fu");
                _roundType = Method(_definition.ReturnType, "b");
                _caliber = Method(api.Native("eub"), "g", _type.ReturnType);
                _reload = api.Native("dg4");
                _skill = Method(api.Native("dgk"), "c", typeof(Type));
                Type reference = api.Native("eru");
                Type aspect = api.Native("Ouroboros.Playfield.References.EntityAspectReference`2")
                    .MakeGenericType(actor, actor);
                _aspectRef = aspect.GetConstructor(Instance, null, new[] { actor }, null);
                _actorRef = reference.GetConstructor(Instance, null, new[] { aspect }, null);
                if (_aspectRef == null || _actorRef == null) throw new MissingMethodException("Missing reload actor reference.");
                _invoke = Method(api.Native("ecf"), "a", api.Native("c3n"), reference.BaseType, typeof(object));
                _invocation = api.Native("eu7");
                _ready = Method(api.Native("av"), "yw");
                Queue = Method(api.Native("cp"), "b", _invocation, api.Native("c5x"), typeof(object));
            }

            internal AmmoState Read(object owner, bool preview)
            {
                object actor = _api._actor.Invoke(owner, null), turn;
                object character = _api._game.GetCharacterFromAspect(actor);
                var game = _api._game;
                if (character == null || game.Xp.IsPlayerCharacter(character) || game.IsCharacterDead(character) ||
                    game.IsCharacterPassive(character) || !game.Companion.IsCharactersActiveCombatTurn(character, out turn))
                    return null;
                object stats = _api._stats.Invoke(character, null);
                object weapon = _api._weapon.Invoke(stats, null);
                if (weapon == null || (bool)_unarmed.Invoke(null, new[] { weapon })) return null;
                object definition = _api._definition.Invoke(weapon, null);
                if (definition == null) return null;
                object caliber = _type.Invoke(definition, null);
                int type = Convert.ToInt32(caliber), capacity = (int)_capacity.Invoke(definition, null);
                var state = new AmmoState { Actor = actor, Weapon = weapon, Turn = turn };
                // Preserve native energy charging, crossbow bolts and ammo-free attacks.
                state.Magazine = UsesMagazine(weapon, type, capacity);
                if (state.Magazine)
                {
                    var rounds = (IList)_api._ammo.Invoke(weapon, null);
                    state.Rounds = rounds.Count;
                    if (!preview) return state;
                    // Some firearms also have a battery. Keep the native charging branch
                    // available independently of the number of cartridges in the magazine.
                    int power = (int?)_power.Invoke(definition, null) ?? 0;
                    state.LowBattery = power > 0 && (double)_charge.Invoke(weapon, null) < power * 0.25;
                    if (rounds.Count > capacity / 4) return state;
                    object stack = Reserve(character, caliber, rounds);
                    // Insufficient AP is temporary. Only running out of ammunition permits a swap.
                    state.Exhausted = rounds.Count == 0 && stack == null;
                    if (stack != null) Preview(state, actor, stack);
                }
                else if (preview)
                    state.Exhausted = !(bool)_usable.Invoke(null, new object[] { character, weapon, true });

                if (state.Exhausted)
                {
                    state.Round = (Guid)_round.Invoke(_combat.GetValue(turn), null);
                    object other = _other.Invoke(stats, null);
                    state.Switch = other != null && other != weapon && CanSwitchTo(character, other);
                }
                return state;
            }

            private bool UsesMagazine(object weapon, int type, int capacity)
            {
                return type > 0 && type < 10000 && capacity > 0 && !(bool)_free.Invoke(null, new[] { weapon });
            }

            private bool CanSwitchTo(object character, object other)
            {
                if (!(bool)_usable.Invoke(null, new object[] { character, other, true })) return false;
                // The native check counts depleted stacks, which can make two empty guns alternate.
                object definition = _api._definition.Invoke(other, null);
                object caliber = _type.Invoke(definition, null);
                if (!UsesMagazine(other, Convert.ToInt32(caliber), (int)_capacity.Invoke(definition, null))) return true;
                var rounds = (IList)_api._ammo.Invoke(other, null);
                return rounds.Count > 0 || Reserve(character, caliber, rounds) != null;
            }

            private object Reserve(object character, object caliber, IList rounds)
            {
                foreach (object stack in (IEnumerable)_items.Invoke(_inventory.Invoke(character, null), null))
                {
                    if (!_cartridge.IsInstanceOfType(stack) || (int)_count.Invoke(stack, null) <= 0) continue;
                    object ammo = _roundType.Invoke(_definition.Invoke(stack, null), null);
                    if (!caliber.Equals(_caliber.Invoke(null, new[] { ammo }))) continue;
                    // Match the native reload policy: never mix variants in a partial magazine.
                    if (rounds.Count == 0 || ammo.Equals(rounds[0])) return stack;
                }
                return null;
            }

            private void Preview(AmmoState state, object actor, object stack)
            {
                object combat = _combat.GetValue(state.Turn);
                if (combat == null) return;
                object source = _actorRef.Invoke(new[] { _aspectRef.Invoke(new[] { actor }) });
                object skill = _skill.Invoke(null, new object[] { _reload });
                if (skill == null) return;
                object action = _invoke.Invoke(null, new[] { skill, source, stack });
                if (!_invocation.IsInstanceOfType(action) || !(bool)_ready.Invoke(action, null)) return;
                state.Round = (Guid)_round.Invoke(combat, null);
                state.Reload = action;
            }
        }

        private sealed class AmmoController
        {
            private readonly SoldierApi _api;
            private readonly AmmoApi _ammo;
            private readonly object _owner;
            private readonly Func<AdvancedTaticsModule.Decision> _current;
            private readonly ModLogger _log;
            private AmmoState _selected, _lastAttempt, _pendingSwitch;
            private bool _warned;

            internal AmmoController(SoldierApi api, object owner, Func<AdvancedTaticsModule.Decision> current, ModLogger log)
            {
                _api = api;
                _ammo = api._magazines;
                _owner = owner;
                _current = current;
                _log = log;
            }

            internal void Install()
            {
                object prepare = _ammo.Prepare.GetValue(_owner);
                var choices = (IList)_api._choices.GetValue(prepare);
                object reload = _api.NewAction(Issue, _ammo.Resume.GetValue(_owner), prepare);
                int first = -1;
                for (int i = 0; i < choices.Count; i++)
                {
                    object node = _api._node.GetValue(choices[i]);
                    bool stow = node == _ammo.Stow.GetValue(_owner), swap = node == _ammo.Swap.GetValue(_owner);
                    bool equip = node == _ammo.Equip.GetValue(_owner);
                    if (!stow && !swap && !equip && node != _ammo.Reload.GetValue(_owner)) continue;
                    if (first < 0) first = i;
                    var original = (Delegate)_api._condition.GetValue(choices[i]);
                    if (swap || equip) GuardSwitch(node, swap, original);
                    choices[i] = _api.Entry(node, owner => {
                        var state = State();
                        if (swap || equip)
                        {
                            _pendingSwitch = null;
                            if (state != null)
                            {
                                if (!CanSwitch(state, swap, original)) return false;
                                _pendingSwitch = state;
                                return true;
                            }
                        }
                        else if (state != null && (stow || (state.Magazine && !state.LowBattery))) return false;
                        return (bool)original.DynamicInvoke(owner);
                    });
                }
                if (first < 0) throw new InvalidOperationException("Missing soldier weapon preparation.");
                choices.Insert(first, _api.Entry(reload, owner => SelectReload()));
                // Utility and psi actions remain available even when the weapon cannot fire.
                var attacks = (IList)_api._choices.GetValue(_api._branch.GetValue(_owner));
                attacks.Insert(0, _api.Entry(reload, owner => SelectReload()));
                attacks.Insert(1, _api.Entry(_ammo.End.GetValue(_owner), owner => {
                    var state = State();
                    return state != null && state.Empty;
                }));
            }

            private bool CanSwitch(AmmoState state, bool swap, Delegate predicate)
            {
                return swap ? state.Switch :
                    state.Exhausted && !state.Switch && (bool)predicate.DynamicInvoke(_owner);
            }

            private void GuardSwitch(object node, bool swap, Delegate predicate)
            {
                var original = (Delegate)_ammo.Perform.GetValue(node);
                _ammo.Perform.SetValue(node, new Action<object>(step => {
                    var pending = _pendingSwitch;
                    _pendingSwitch = null;
                    if (pending != null)
                    {
                        var state = State();
                        if (state == null || state.Weapon != pending.Weapon || state.Turn != pending.Turn ||
                            state.Round != pending.Round || !CanSwitch(state, swap, predicate)) return;
                    }
                    original.DynamicInvoke(step);
                    if (pending != null && pending.Magazine)
                        TacticalFeedback.Decision(pending.Actor, "Weapon switch requested: out of ammunition.", true,
                            "I'm out!", "Switching weapons!");
                    else if (pending != null)
                        TacticalFeedback.Decision(pending.Actor, "Weapon switch requested: weapon unusable.", true);
                }));
            }

            private AmmoState State()
            {
                var decision = _current();
                if (decision == null || decision.Tactic != _owner) return null;
                try { return decision.Ammo ?? (decision.Ammo = _ammo.Read(_owner, true)); }
                catch (Exception ex) { Warn(ex); return null; }
            }

            private bool SelectReload()
            {
                var state = State();
                if (state == null || state.Reload == null) return false;
                // Failures return to preparation. Only retry after progress or a new turn.
                if (_lastAttempt != null && state.Turn == _lastAttempt.Turn && state.Weapon == _lastAttempt.Weapon &&
                    state.Rounds == _lastAttempt.Rounds && state.Round == _lastAttempt.Round) return false;
                _selected = state;
                return true;
            }

            private object Issue()
            {
                try
                {
                    var state = State();
                    if (state == null || _selected == null || state.Weapon != _selected.Weapon ||
                        state.Turn != _selected.Turn || state.Round != _selected.Round || state.Reload == null) return null;
                    _lastAttempt = state;
                    _selected = null;
                    object entity = _api._entity.Invoke(_api._actor.Invoke(_owner, null), null);
                    object action = state.Reload;
                    state.Reload = null;
                    object queued = _ammo.Queue.Invoke(null, new[] { action, entity, entity });
                    if (queued != null)
                        TacticalFeedback.Decision(state.Actor, "Reload requested: magazine at 25% or less.", true);
                    return queued;
                }
                catch (Exception ex) { Warn(ex); return null; }
            }

            private void Warn(Exception ex)
            {
                if (!_warned) _log.Warn("Could not evaluate soldier ammunition: " + ex.GetBaseException());
                _warned = true;
            }
        }
    }
}
