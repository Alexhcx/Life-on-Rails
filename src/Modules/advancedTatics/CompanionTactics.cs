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
using System.Runtime.CompilerServices;
using UnderrailModFramework;

namespace AdvancedTatics
{
    internal sealed partial class SoldierApi
    {
        private enum Role { None, Enemy, Gunslinger, Dog }

        // The coordinator checks recruitment, follow state, area and the actual live
        // entity. A faction, character name or soldier blueprint alone is insufficient.
        private Role CombatRole(object actor, object character)
        {
            if (_game.Ai.IsCharacterAspectHostileToPlayer(actor)) return Role.Enemy;
            var companion = _game.Companion;
            if (!string.Equals(_game.GetCharacterFactionId(character), _game.PlayerFactionId,
                    StringComparison.OrdinalIgnoreCase) || _game.Xp.IsPlayerCharacter(character))
                return Role.None;
            object entity = _entity.Invoke(actor, null), turn;
            if (entity == null || entity != companion.GetActiveCompanionEntity() ||
                companion.IsCharacterFeared(character) || companion.IsCharacterIncapacitated(character) ||
                companion.IsCharacterInVehicle(character) || InStasis(character) ||
                !companion.IsCharactersActiveCombatTurn(character, out turn)) return Role.None;
            string id = companion.GetActiveCompanionId();
            if (string.Equals(id, "gunslingerAlly", StringComparison.OrdinalIgnoreCase)) return Role.Gunslinger;
            if (string.Equals(id, "DogCompanion", StringComparison.OrdinalIgnoreCase)) return Role.Dog;
            return Role.None;
        }

        private bool DogInMelee(object tactic, object character)
        {
            // The primary target may have been cleared at turn end. Check every
            // detected opponent, including diagonally adjacent enemies.
            var eval = _game.Ai.EvaluateTargetsForNode(_current.GetValue(tactic));
            if (eval == null || eval.AttackerEfk != character) return true;
            return Movement.AdjacentToOpponent(eval);
        }

        // The companion modules reset the native tactic on recall. Our moves
        // run outside its action nodes, so they need their own cancellation.
        private sealed class FollowerMove
        {
            internal object Action, Tactic, Actor;
            internal Role Owner;
            internal bool Cancelled;
        }

        private readonly ConditionalWeakTable<object, FollowerMove> _byTactic = new ConditionalWeakTable<object, FollowerMove>();
        private readonly ConditionalWeakTable<object, FollowerMove> _byAction = new ConditionalWeakTable<object, FollowerMove>();

        private void TrackFollowerMove(object tactic, object actor, Role owner, object action)
        {
            var move = new FollowerMove { Tactic = tactic, Actor = actor, Action = action, Owner = owner };
            _byTactic.Remove(tactic);
            _byTactic.Add(tactic, move);
            _byAction.Add(action, move);
        }

        internal void CancelFollowerMove(object tactic)
        {
            FollowerMove move;
            if (!_byTactic.TryGetValue(tactic, out move)) return;
            _byTactic.Remove(tactic);
            move.Cancelled = true;
            Spacing.Cancel(move.Action);
        }

        private bool AllowFollowerPath(object action)
        {
            FollowerMove move;
            if (!_byAction.TryGetValue(action, out move)) return true;
            if (move.Cancelled) return false;
            object character = _game.GetCharacterFromAspect(move.Actor);
            return character != null && !_game.IsCharacterDead(character) && !_game.IsCharacterPassive(character) &&
                CombatRole(move.Actor, character) == move.Owner &&
                (move.Owner != Role.Dog || !DogInMelee(move.Tactic, character));
        }

        private sealed partial class CombatMovement
        {
            internal bool AdjacentToOpponent(AiTargetEvaluation eval)
            {
                object origin = _point.Invoke(null, new[] { _position.Invoke(Entity(eval.AttackerAmc), null) });
                foreach (var target in eval.Candidates)
                {
                    if (!target.IsVisible) continue;
                    // Measure to the closest occupied tile of larger creatures.
                    if (target.Distance <= 1.415d ||
                        (float)_distanceTo.Invoke(null, new[] { origin, Entity(target.TargetAmc) }) <= 1.415f)
                    {
                        TacticalFeedback.Decision(eval.AttackerAmc, "Skipping spacing: enemy in melee range.",
                            target: target.TargetAmc);
                        return true;
                    }
                }
                return false;
            }
        }
    }
}
