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

namespace UnderrailModFramework
{
    public sealed partial class UnderrailCompanionApi
    {
        private readonly Dictionary<string, Func<object>> _waitingProviders =
            new Dictionary<string, Func<object>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Func<bool>> _recallProviders =
            new Dictionary<string, Func<bool>>(StringComparer.OrdinalIgnoreCase);

        public void RegisterCompanionStatus(string id, Func<object> waiting, Func<bool> recalled)
        {
            _waitingProviders[id] = waiting;
            _recallProviders[id] = recalled;
        }

        // Waiting companions are never returned by the combat coordinator.
        public object GetWaitingCompanionEntity()
        {
            if (_waitingProviders.Count == 0 || !string.IsNullOrEmpty(GetActiveCompanionId()) || IsPlayerInVehicle())
                return null;
            object player = GetPlayerEntity();
            object area = GetEntityArea(player);
            if (area == null) return null;
            foreach (var provider in _waitingProviders.Values)
            {
                object entity = provider();
                if (entity != player && GetEntityArea(entity) == area) return entity;
            }
            return null;
        }

        public bool IsCompanionRecalled()
        {
            Func<bool> provider;
            return _recallProviders.TryGetValue(GetActiveCompanionId(), out provider) && provider();
        }

        public event Action<object> CompanionRecalled;

        public void NotifyRecall(object entity)
        {
            var handler = CompanionRecalled;
            if (handler == null) return;
            try { handler(entity); }
            catch (Exception ex) { _logger.Warn("Could not display recall feedback: " + ex.GetBaseException().Message); }
        }

        private MethodInfo _resolveAction, _actionState;
        private Type _skillAction;

        public object CurrentAction(object entity)
        {
            if (entity == null || _entityGetAspectNyMethod == null || _nyGetCurrentActionMethod == null) return null;
            object actions = _entityGetAspectNyMethod.Invoke(entity, null);
            if (actions == null) return null;
            // ny.a() only covers channel 1. Skills (ad5) use channel 2 and can
            // own animation subactions. Prefer the executing skill over its animation.
            var queue = _nyActionsDictField == null ? null : _nyActionsDictField.GetValue(actions) as IDictionary;
            if (queue != null && queue.Count != 0)
            {
                if (_resolveAction == null)
                {
                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    Type reference = _nyActionsDictField.FieldType.GetGenericArguments()[0];
                    _skillAction = actions.GetType().Assembly.GetType("ad5", true);
                    _actionState = actions.GetType().Assembly.GetType("auv", true).GetMethod("x", flags);
                    _resolveAction = reference.GetMethod("ao", flags, null, Type.EmptyTypes, null);
                }
                foreach (object reference in queue.Keys)
                {
                    object action = _resolveAction.Invoke(reference, null);
                    if (_skillAction.IsInstanceOfType(action) && Convert.ToInt32(_actionState.Invoke(action, null)) == 1)
                        return action;
                }
            }
            return _nyGetCurrentActionMethod.Invoke(actions, null);
        }

        // Movement intent belongs to one native action, never to a future move or save.
        private readonly ConditionalWeakTable<object, string> _movementLabels = new ConditionalWeakTable<object, string>();

        public void LabelMovement(object action, string label)
        {
            _movementLabels.Remove(action);
            _movementLabels.Add(action, label);
        }

        public string MovementLabel(object action)
        {
            string label;
            return _movementLabels.TryGetValue(action, out label) ? label : "Moving";
        }
    }

    // Both the HUD and the optional tactical log can read native actions independently.
    public sealed class CompanionActions
    {
        private readonly Type _attack, _use, _move;
        private readonly MethodInfo _invocation, _skill, _state, _attacker, _owner;
        public readonly MethodInfo Start;

        private static MethodInfo Method(Type type, string name, params Type[] args)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, args, null);
            if (method == null) throw new MissingMethodException(type.Name, name);
            return method;
        }

        public CompanionActions(Assembly game)
        {
            _attack = game.GetType("btk", true);
            _use = game.GetType("ad5", true);
            _move = game.GetType("em1", true);
            _invocation = Method(_use, "e");
            _skill = Method(game.GetType("av", true), "p");
            _state = Method(game.GetType("auv", true), "x");
            _attacker = Method(_attack, "c");
            _owner = Method(_use, "q");
            Start = Method(game.GetType("dvv", true), "v", game.GetType("cix", true));
        }

        public bool IsFollowerAttackOrUse(object action, UnderrailCompanionApi companion)
        {
            if (!_attack.IsInstanceOfType(action) && !_use.IsInstanceOfType(action)) return false;
            object entity = companion.GetActiveCompanionEntity();
            if (entity == null) return false;
            if (_use.IsInstanceOfType(action)) return _owner.Invoke(action, null) == entity;
            object actor = _attacker.Invoke(action, null);
            return actor != null && actor == companion.GetAmcAspect(entity);
        }

        public int State(object action) { return Convert.ToInt32(_state.Invoke(action, null)); }

        public string Describe(object action, UnderrailCompanionApi companion)
        {
            if (_move.IsInstanceOfType(action)) return companion.MovementLabel(action);
            if (_attack.IsInstanceOfType(action)) return "Attacking";
            if (!_use.IsInstanceOfType(action)) return null;
            object invocation = _invocation.Invoke(action, null);
            object skill = invocation == null ? null : _skill.Invoke(invocation, null);
            if (skill == null) return null;
            switch (skill.GetType().Name)
            {
                case "dg4": return "Reloading";
                case "uw": return "Rapid Fire";
                case "e77": return "Aimed Shot";
                case "d5j": return "Point Shot";
                case "d9w": return "Kneecap Shot";
                case "b13": return "Execute";
                case "czi": return "Dirty Kick";
                case "cit": return "Snipe";
                case "bho": return "Pummel";
                case "cbi": return "Super Slam";
                case "b67": return "Flurry";
                case "bwh": return "Decapitate";
                case "bs": return "Heavy Punch";
                case "bsk": return "Cut-Throat";
                case "csr": return "Expose Weakness";
                case "c91": case "bom": return "Burst";
                case "bbc": return "Sprint";
                case "do0": return "Adrenaline Shot";
                case "b6b": return "Psi Booster";
                case "bai": return "Spirit Potion";
                case "cwn": return "Health Hypo";
                case "ezp": return "Healing Salve";
                case "v0": case "dyp": case "d1n": case "d6z": case "dno": case "c9":
                case "e0d": case "ep7": case "a0t": case "byr": case "bmc": case "bvu":
                case "c0p": return "Throwing a grenade";
                default: return "Using an ability";
            }
        }
    }
}
