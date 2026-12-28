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
using HarmonyLib;
using UnderrailModFramework;

namespace AdvancedTatics
{
    internal sealed partial class SoldierApi
    {
        internal EnemySpacing Spacing { get; private set; }

        internal void InstallSpacing(Harmony harmony)
        {
            if (!_game.Companion.HasCombatRetreatApi)
                throw new InvalidOperationException("Missing combat turn checks.");
            var spacing = new EnemySpacing(this);
            Type move = Native("em1"), vector = _center.ReturnType;
            harmony.Patch(Method(Native("e1k"), "avf"),
                prefix: new HarmonyMethod(typeof(AdvancedTaticsModule), "OnTacticReset"));
            harmony.Patch(Method(move, "a"), prefix: new HarmonyMethod(typeof(AdvancedTaticsModule), "CheckSpacingPath"));
            harmony.Patch(Method(move, "hj", Native("b0b"), vector, vector, typeof(float)),
                prefix: new HarmonyMethod(typeof(AdvancedTaticsModule), "LimitSpacingCost"));
            // Never enable a move without both MP guards.
            Spacing = spacing;
        }

        internal bool HandleSpacing(object tactic)
        {
            return Spacing != null && Spacing.EndNode.IsInstanceOfType(_current.GetValue(tactic))
                && Spacing.WaitForMove(tactic);
        }

        internal sealed class EnemySpacing
        {
            private sealed class State
            {
                internal Guid Turn;
                internal object Action, Actor, Combatant, Combat;
            }

            private readonly ConditionalWeakTable<object, State> _turns = new ConditionalWeakTable<object, State>();
            private readonly ConditionalWeakTable<object, State> _moves = new ConditionalWeakTable<object, State>();
            private readonly SoldierApi _api;
            private readonly CombatMovement _movement;
            internal readonly Type EndNode;
            private readonly Type _walk;
            private readonly MethodInfo _combat, _turn, _active, _roster, _status, _mobile, _queue, _steps, _cancel;
            private readonly FieldInfo _mp, _aspect, _frozen, _actions, _actionsValue, _path, _sequence, _phase;
            private readonly FieldInfo _location, _point, _x, _y;
            private readonly object _priority, _failed;

            internal EnemySpacing(SoldierApi api)
            {
                _api = api;
                _movement = api.Movement;
                EndNode = api.Native("aij");
                _combat = Method(api.Native("e1k"), "h");
                _turn = Method(_combat.ReturnType, "ahm");
                _active = Method(_combat.ReturnType, "ahe");
                _roster = Method(_combat.ReturnType, "ahl");
                _aspect = Field(api.Native("d4n"), "b");
                _mp = Field(api.Native("d4n"), "d");
                _mobile = Method(api.Native("efk"), "at");
                _frozen = Field(api.Native("cbg"), "h");
                _status = Method(api.Native("auv"), "x");
                _actions = Field(api.Native("c5x"), "i");
                _actionsValue = Field(_actions.FieldType, "b");
                Type priority = api.Native("atp"), move = api.Native("em1");
                _priority = Enum.ToObject(priority, 0);
                _queue = Method(api.Native("ny"), "a", api.Native("cst"), priority, typeof(bool), typeof(bool));
                _path = Field(move, "k");
                _sequence = Field(move, "l");
                _phase = Field(move, "e");
                _failed = Enum.ToObject(_phase.FieldType, 7);
                _cancel = Method(api.Native("dvv"), "j");
                _steps = Method(_path.FieldType, "aus");
                _walk = api.Native("bne");
                _location = Field(api.Native("yz"), "a");
                _point = Field(_location.FieldType, "a");
                _x = Field(_point.FieldType, "X");
                _y = Field(_point.FieldType, "Y");
            }

            // aij::f7 runs the native cleanup callbacks and ends the turn. Delay it
            // only while this particular move is pending, then let it run unchanged.
            internal bool WaitForMove(object tactic)
            {
                object combat = _combat.Invoke(tactic, null);
                if (combat == null) return false;
                var game = _api._game;
                var companion = game.Companion;
                object actor = _api._actor.Invoke(tactic, null), combatant;
                object character = game.GetCharacterFromAspect(actor);
                if (character == null || !companion.IsCharactersActiveCombatTurn(character, out combatant)) return false;
                Guid turn = (Guid)_turn.Invoke(combat, null);
                State state;
                if (_turns.TryGetValue(combatant, out state) && state.Turn == turn)
                {
                    if (state.Action == null) return false;
                    int status = Convert.ToInt32(_status.Invoke(state.Action, null));
                    if (status == 0 || status == 1) return true;
                    _moves.Remove(state.Action);
                    state.Action = null;
                    return false;
                }

                double mp = (double)_mp.GetValue(combatant);
                if (mp < 10 || game.Xp.IsPlayerCharacter(character) || game.IsCharacterDead(character) ||
                    game.IsCharacterPassive(character) ||
                    !(bool)_mobile.Invoke(character, null) || (bool)_frozen.GetValue(_api._status.Invoke(character, null)) ||
                    companion.IsCharacterFeared(character) || companion.IsCharacterInVehicle(character)) return false;
                Role role = _api.CombatRole(actor, character);
                if (role == Role.None || (role == Role.Dog && _api.DogInMelee(tactic, character))) return false;
                object entity = _api._entity.Invoke(actor, null);
                if (entity == null || companion.IsEntityExecutingAction(entity)) return false;
                object area = companion.GetEntityArea(entity);
                object queue = _actionsValue.GetValue(_actions.GetValue(entity));
                if (area == null || queue == null) return false;

                var allies = new List<object>();
                string faction = game.GetCharacterFactionId(character);
                foreach (object other in (IEnumerable)_roster.Invoke(combat, null))
                {
                    if (other == null || other == combatant) continue;
                    object aspect = _aspect.GetValue(other);
                    object ally = game.GetCharacterFromAspect(aspect);
                    if (ally == null || ally == character || game.IsCharacterDead(ally)) continue;
                    object body = _api._entity.Invoke(aspect, null);
                    if (body == null || companion.GetEntityArea(body) != area) continue;
                    // Match the game's movement controller: same faction or explicitly allied.
                    string id = game.GetCharacterFactionId(ally);
                    if (!string.IsNullOrEmpty(id) && (id == faction ||
                        game.GetRelationToFaction(character, id) == FactionRelation.Allied)) allies.Add(body);
                }
                if (allies.Count == 0) return false;
                object action = _movement.SpreadOut(entity, area, allies, mp);
                if (action == null) return false;
                state = new State { Turn = turn, Action = action, Actor = entity, Combatant = combatant, Combat = combat };
                _turns.Remove(combatant);
                _turns.Add(combatant, state);
                _moves.Add(action, state);
                if (role != Role.Enemy) _api.TrackFollowerMove(tactic, actor, role, action);
                // Register before submitting the action so even immediate path callbacks are guarded.
                _queue.Invoke(queue, new[] { action, _priority, true, false });
                if (role != Role.Enemy)
                {
                    companion.LabelMovement(action, "Spreading out");
                    TacticalFeedback.Decision(actor, "Spacing move requested: using spare MP to spread out.");
                }
                return true;
            }

            // g8 estimates diagonals at 14 MP. em1 actually charges 10 times
            // distance travelled, and its asynchronous path can include detours.
            internal bool AllowPath(object action)
            {
                try
                {
                    if (!_api.AllowFollowerPath(action)) return Stop(action);
                    State state;
                    if (!_moves.TryGetValue(action, out state)) return true;
                    if (_active.Invoke(state.Combat, null) != state.Combatant ||
                        (Guid)_turn.Invoke(state.Combat, null) != state.Turn) return Stop(action);
                    var steps = (IList)_steps.Invoke(_path.GetValue(action), null);
                    if (steps == null || steps.Count == 0) return Stop(action);
                    object position = _movement.Position(state.Actor);
                    double x = (float)_x.GetValue(position), y = (float)_y.GetValue(position);
                    double remaining = (double)_mp.GetValue(state.Combatant);
                    foreach (object step in steps)
                    {
                        // Reject interactions (such as opening a door) and area transitions.
                        if (!_walk.IsInstanceOfType(step)) return Stop(action);
                        object point = _point.GetValue(_location.GetValue(step));
                        double nx = (float)_x.GetValue(point) / 4d, ny = (float)_y.GetValue(point) / 4d;
                        double dx = nx - x, dy = ny - y;
                        remaining -= 10d * Math.Sqrt(dx * dx + dy * dy);
                        if (!(remaining >= 0)) return Stop(action);
                        x = nx;
                        y = ny;
                    }
                    return true;
                }
                catch { return Stop(action); }
            }

            internal void Cancel(object action)
            {
                if (Convert.ToInt32(_status.Invoke(action, null)) == 1)
                    _cancel.Invoke(action, null);
            }

            private bool Stop(object action)
            {
                _phase.SetValue(action, _failed);
                object sequence = _sequence.GetValue(action);
                if (sequence != null) _cancel.Invoke(sequence, null);
                return false;
            }

            // Recheck each movement callback in case MP changed en route. The native
            // d4n::a(float) automatically debits AP for any shortfall, even rounding.
            internal void LimitCost(object action, ref float distance)
            {
                State state;
                if (!_moves.TryGetValue(action, out state)) return;
                double mp = (double)_mp.GetValue(state.Combatant);
                if (distance * 10f <= mp) return;
                // Keep the float multiplication below the remaining double balance.
                distance = mp > 0 ? (float)(mp / 10d) : 0f;
                if (distance * 10f > mp) distance *= 0.999999f;
                Stop(action);
            }
        }

        private sealed partial class CombatMovement
        {
            private const float DesiredSpacing = 3f;

            internal object SpreadOut(object actor, object area, List<object> allies, double mp)
            {
                object start = _point.Invoke(null, new[] { _position.Invoke(actor, null) });
                float initial = NearestAlly(start, allies);
                if (initial >= DesiredSpacing) return null;
                int budget = (int)Math.Min(40d, mp);
                object movement, origin;
                var balances = ReachableTiles(actor, area, _areaId.Invoke(area, null), budget, out movement, out origin);
                if (balances == null) return null;
                float bestDistance = initial;
                double bestCost = double.MaxValue;
                object best = null;
                foreach (DictionaryEntry entry in balances)
                {
                    int balance = (int)entry.Value;
                    if (balance < 0 || entry.Key.Equals(origin)) continue;
                    // Within 40 points the cost uniquely identifies the number of diagonals.
                    int estimate = budget - balance;
                    int diagonals = (estimate % 10) / 4;
                    double cost = estimate + diagonals * (10d * Math.Sqrt(2d) - 14d);
                    if (cost > mp) continue;
                    float distance = NearestAlly(entry.Key, allies);
                    if (distance <= initial || distance < bestDistance ||
                        (distance == bestDistance && cost >= bestCost)) continue;
                    best = entry.Key;
                    bestCost = cost;
                    bestDistance = distance;
                }
                if (best == null) return null;
                object tile = _tile.Invoke(area, new[] { best });
                return tile == null ? null : _move.Invoke(movement, new object[] { tile, 0d, 1, 0, false });
            }

            private float NearestAlly(object point, List<object> allies)
            {
                float nearest = DesiredSpacing;
                foreach (object ally in allies)
                    nearest = Math.Min(nearest, (float)_distanceTo.Invoke(null, new[] { point, ally }));
                return nearest;
            }
        }
    }
}
