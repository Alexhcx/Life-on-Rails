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
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnderrailModFramework;

namespace AdvancedTatics
{
    internal sealed partial class SoldierApi
    {
        private Survival _survival;

        internal void ResolveSurvival(ModLogger log)
        {
            if (_supplies == null || !_game.Companion.HasCombatRetreatApi)
                throw new InvalidOperationException("Missing combat or consumable checks.");
            _survival = new Survival(this, log);
        }

        internal bool HandleRetreat(object tactic, ref bool finished)
        {
            return _survival != null && _survival.Handle(tactic, ref finished);
        }

        // All native turn-based tactics share e1k::avi, including creatures that
        // never use the soldier weapon and ability selectors.
        private sealed class Survival
        {
            private sealed class State
            {
                internal object Combatant, Move;
                internal Guid Turn;
                internal bool Checked, Spent, Holding;
            }

            private readonly ConditionalWeakTable<object, State> _states = new ConditionalWeakTable<object, State>();
            private readonly SoldierApi _api;
            private readonly CombatMovement _movement;
            private readonly ModLogger _log;
            private readonly MethodInfo _combat, _turn, _actionState;
            private readonly FieldInfo _mp, _immobile, _frozen;
            private readonly Type _observe, _setup;
            private readonly List<Func<object, bool>> _items = new List<Func<object, bool>>();
            private readonly Func<object, bool> _booster, _spirit;
            private bool _warned;

            internal Survival(SoldierApi api, ModLogger log)
            {
                _api = api;
                _movement = api.Movement;
                _movement.ResolveSight(api);
                _log = log;
                _combat = Method(api.Native("e1k"), "h");
                _turn = Method(_combat.ReturnType, "ahm");
                _actionState = Method(api.Native("auv"), "x");
                _mp = Field(api.Native("d4n"), "d");
                _immobile = Field(api.Native("cbg"), "b");
                _frozen = Field(api.Native("cbg"), "h");
                _observe = api.Native("vw");
                _setup = api.Native("ej0");
                _items.Add(Item("aa", "adrenalineShot"));
                _items.Add(Item("x", "morphineShot"));
                _items.Add(Item("w", "herculesDrug"));
                _items.Add(Item("ad", "med.vitalityPowder"));
                _items.Add(Item("ae", "supersoldierDrug"));
                _booster = Item("ab", "psiBooster");
                _spirit = Item("ac", "spiritPotion");
                // Antidote and coagulant also require a relevant status effect.
                foreach (string name in new[] { "l", "k" })
                {
                    var predicate = Method(api._soldier, name, api.Native("e1k"));
                    _items.Add(t => api._soldier.IsInstanceOfType(t) && (bool)predicate.Invoke(t, new[] { t }));
                }
            }

            // The native availability test checks inventory, restrictions, AP and
            // cooldown without activating the item or changing the tactic's nodes.
            private Func<object, bool> Item(string field, string id)
            {
                Type type = Field(_api._soldier, field).FieldType;
                object node = Activator.CreateInstance(type, Instance, null, new object[] { id }, null);
                MethodInfo ready = Method(type, "a", _api.Native("e1k"));
                return tactic => (bool)ready.Invoke(node, new[] { tactic });
            }

            private bool HasSupplies(object tactic, object actor, object character)
            {
                if ((bool)_api._supplies.CanHeal.Invoke(null, new[] { actor })) return true;
                foreach (var available in _items)
                    if (available(tactic)) return true;
                return _api._supplies.LowPsi(character) && (_booster(tactic) || _spirit(tactic));
            }

            internal bool Handle(object tactic, ref bool finished)
            {
                // Let native turn cleanup and perception finish before reading the battlefield.
                object node = _api._current.GetValue(tactic);
                if (node == null || _observe.IsInstanceOfType(node) || _setup.IsInstanceOfType(node)) return false;
                object combat = _combat.Invoke(tactic, null);
                if (combat == null) return false;
                Guid turn = (Guid)_turn.Invoke(combat, null);
                var state = _states.GetOrCreateValue(tactic);
                try
                {
                    if (!state.Checked || state.Turn != turn)
                    {
                        state.Turn = turn;
                        state.Checked = true;
                        state.Holding = false;
                        state.Move = null;
                        Decide(tactic, node, state);
                    }
                    if (state.Move != null)
                    {
                        int status = Convert.ToInt32(_actionState.Invoke(state.Move, null));
                        // Match the native action node: pending/executing, completed, interrupted/failed.
                        if (status == 0 || status == 1) { finished = false; return true; }
                        state.Move = null;
                        state.Holding = status == 2;
                    }
                    if (!state.Holding) return false;
                    // bm6 ends this turn when avi returns true. Never move back into
                    // view or spend leftover AP attacking after a successful escape.
                    finished = true;
                    return true;
                }
                catch (Exception ex)
                {
                    state.Move = null;
                    state.Holding = false;
                    if (!_warned) _log.Warn("Using native combat behavior after a retreat check failed: " + ex.GetBaseException());
                    _warned = true;
                    return false;
                }
            }

            private void Decide(object tactic, object node, State state)
            {
                var game = _api._game;
                var companion = game.Companion;
                object actor = _api._actor.Invoke(tactic, null), combatant;
                object character = game.GetCharacterFromAspect(actor);
                if (character == null || game.Xp.IsPlayerCharacter(character) || game.IsCharacterDead(character) ||
                    game.IsCharacterPassive(character) || !companion.IsCharactersActiveCombatTurn(character, out combatant)) return;
                float hp, max;
                companion.GetHealth(character, out hp, out max);
                if (state.Combatant != combatant || hp > max * 0.15f) state.Spent = false;
                state.Combatant = combatant;
                if (state.Spent || max <= 0 || hp <= 0 || hp > max * 0.15f ||
                    companion.IsCharacterIncapacitated(character) ||
                    companion.IsCharacterFeared(character) || companion.IsCharacterInVehicle(character)) return;
                Role role = _api.CombatRole(actor, character);
                // Rex already has his own panic response. Vance needs the recall
                // hook and path guard before he can start an autonomous retreat.
                if (role != Role.Enemy && (role != Role.Gunslinger || _api.Spacing == null)) return;
                object status = _api._status.Invoke(character, null);
                if ((bool)_immobile.GetValue(status) || (bool)_frozen.GetValue(status) ||
                    (bool)_api._stasis.GetValue(status) || companion.IsEntityExecutingAction(_api._entity.Invoke(actor, null))) return;
                // Native combat movement spends MP first and can then use remaining AP.
                int budget = (int)Math.Min(120d, (double)_mp.GetValue(combatant) + (double)_api._ap.GetValue(combatant));
                if (budget < 10 || HasSupplies(tactic, actor, character)) return;
                var eval = game.Ai.EvaluateTargetsForNode(node);
                if (eval == null || eval.AttackerEfk != character) return;
                state.Move = _movement.SeekCover(eval, budget, out state.Holding);
                if (state.Move != null && role == Role.Gunslinger)
                {
                    _api.TrackFollowerMove(tactic, actor, role, state.Move);
                    companion.LabelMovement(state.Move, "Seeking cover");
                    TacticalFeedback.Decision(actor, "Seeking cover: critical health and no usable supplies.", true,
                        "I need cover!", "I'm hit!");
                }
                else if (state.Holding && role == Role.Gunslinger)
                    TacticalFeedback.Decision(actor, "Staying in cover: critical health and no usable supplies.", true);
                state.Spent = state.Holding || state.Move != null;
            }
        }

        private sealed partial class CombatMovement
        {
            private MethodInfo _view, _scan, _seen, _sightRange, _center;
            private ConstructorInfo _fieldOfView;

            internal void ResolveSight(SoldierApi api)
            {
                _view = Method(api.Native("bm6"), "d");
                _scan = Method(_view.ReturnType, "j");
                _seen = Method(_view.ReturnType, "f");
                _sightRange = Method(api.Native("efk"), "ay");
                _center = api._center;
                _fieldOfView = _view.ReturnType.GetConstructor(Instance, null, new[] {
                    _point.ReturnType, api.Native("aud"), typeof(float), typeof(long), typeof(bool), typeof(long)
                }, null);
                if (_fieldOfView == null) throw new MissingMethodException("Missing field of view constructor.");
            }

            private sealed class Observer
            {
                internal object Entity;
                internal HashSet<object> Visible;
            }

            private HashSet<object> VisibleTiles(object enemy, object aspect, object area)
            {
                // Use an independent, synchronous field so this check cannot change
                // detection, explored tiles or either character's targeting memory.
                object accessor = _ai.GetValue(enemy);
                object ai = accessor == null ? null : _aiValue.GetValue(accessor);
                object view;
                if (ai != null) view = _view.Invoke(ai, null);
                else
                {
                    // A player-controlled observer may have no combat AI.
                    object center = _point.Invoke(null, new[] { _center.Invoke(enemy, null) });
                    float range = (float)_sightRange.Invoke(_game.GetCharacterFromAspect(aspect), null);
                    view = _fieldOfView.Invoke(new object[] { center, area, range, 1L, false, 0L });
                }
                _scan.Invoke(view, null);
                var points = new HashSet<object>();
                foreach (object point in (IEnumerable)_seen.Invoke(view, null)) points.Add(point);
                return points;
            }

            private int Exposure(List<Observer> observers, object point, out float nearest)
            {
                int count = 0;
                nearest = float.MaxValue;
                foreach (var observer in observers)
                {
                    if (observer.Visible.Contains(point)) count++;
                    nearest = Math.Min(nearest, (float)_distanceTo.Invoke(null, new[] { point, observer.Entity }));
                }
                return count;
            }

            internal object SeekCover(AiTargetEvaluation eval, int budget, out bool holding)
            {
                holding = false;
                object actor = Entity(eval.AttackerAmc);
                object area = _game.Companion.GetEntityArea(actor);
                if (area == null) return null;
                object accessor = _movement.GetValue(actor);
                if (accessor == null || _moveValue.GetValue(accessor) == null) return null;
                var observers = new List<Observer>();
                foreach (var target in eval.Candidates)
                {
                    if (!target.IsVisible) continue;
                    object enemy = Entity(target.TargetAmc);
                    if (area != _game.Companion.GetEntityArea(enemy)) continue;
                    var points = VisibleTiles(enemy, target.TargetAmc, area);
                    if (points.Count == 0) return null;
                    observers.Add(new Observer { Entity = enemy, Visible = points });
                }
                if (observers.Count == 0)
                {
                    holding = eval.VisibleEnemyCount == 0;
                    return null;
                }
                object movement, origin;
                var balances = ReachableTiles(actor, area, _areaId.Invoke(area, null), budget, out movement, out origin);
                if (balances == null) return null;
                float bestDistance;
                int bestExposure = Exposure(observers, origin, out bestDistance);
                if (bestExposure == 0) { holding = true; return null; }
                int bestBalance = budget;
                object best = null;
                foreach (DictionaryEntry entry in balances)
                {
                    int balance = (int)entry.Value;
                    object point = entry.Key;
                    if (balance < 0 || point.Equals(origin)) continue;
                    float distance;
                    int exposure = Exposure(observers, point, out distance);
                    if (distance <= 0 || exposure > bestExposure) continue;
                    // First break sight with as many threats as possible, then
                    // maximize distance to the nearest one. Prefer a cheaper tie.
                    if (exposure == bestExposure && (distance < bestDistance ||
                        (distance == bestDistance && balance <= bestBalance))) continue;
                    bestExposure = exposure;
                    bestDistance = distance;
                    bestBalance = balance;
                    best = point;
                }
                if (best == null) return null;
                object tile = _tile.Invoke(area, new[] { best });
                return tile == null ? null : _move.Invoke(movement, new object[] { tile, 0d, 1, 0, true });
            }
        }
    }
}
