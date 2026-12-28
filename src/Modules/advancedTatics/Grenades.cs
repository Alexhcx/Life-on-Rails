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
using UnderrailModFramework;

namespace AdvancedTatics
{
    internal sealed partial class SoldierApi
    {
        private GrenadeApi _grenades;

        internal void ResolveGrenades() { _grenades = new GrenadeApi(this); }

        internal void InstallGrenades(object owner, Func<AdvancedTaticsModule.Decision> current, ModLogger logger)
        {
            if (_grenades != null) new GrenadeController(this, owner, current, logger).Install();
        }

        private sealed class GrenadeApi
        {
            internal sealed class Kind
            {
                internal Type Node;
                internal FieldInfo Aim;
                internal MethodInfo Available;
                internal int Radius;
            }

            internal readonly FieldInfo Utility, Frag, Flash, Stunned;
            internal readonly Type QuickSlot;
            internal readonly MethodInfo Safe, Access, HasFlag, SuperAi, Effects, HasEffect;
            internal readonly ConstructorInfo Memory;
            internal readonly object Mechanical;
            internal readonly int Range;
            internal readonly List<Kind> Priority = new List<Kind>();
            internal readonly Kind Molotov, Stingball, Flashbang;

            internal GrenadeApi(SoldierApi api)
            {
                Utility = Field(api._soldier, "a");
                Frag = Field(api._soldier, "b1");
                Flash = Field(api._soldier, "b4");
                QuickSlot = Frag.FieldType.GetGenericTypeDefinition();
                Type actor = api.Native("amc"), flag = api.Native("d8o"), memory = api.Native("bzv");
                Access = Method(memory, "d");
                Memory = memory.GetConstructor(Instance, null, new[] { Method(api.Native("bm6"), "y6").ReturnType }, null);
                if (Memory == null) throw new MissingMethodException("Missing AI memory constructor.");
                Type b = typeof(bool);
                Safe = Method(api.Native("eb4"), "IsSafeToThrow", actor, actor, typeof(int), typeof(int),
                    Access.ReturnType, b, b, b, b).MakeGenericMethod(api.Native("dei"));
                Range = (int)api.Native("as3").GetField("at", BindingFlags.Static | BindingFlags.Public |
                    BindingFlags.NonPublic).GetValue(null);
                Mechanical = Enum.ToObject(flag, 8);
                HasFlag = Method(api.Native("efk"), "b", flag);
                Stunned = Field(api.Native("cbg"), "a");
                SuperAi = Method(api.Native("ew0"), "a");
                Effects = Method(api.Native("efk"), "a7");
                HasEffect = Method(Effects.ReturnType, "a", typeof(string));

                // Keep the soldier's relative order for the middle choices. Include other
                // equipped grenade capabilities before falling back to Flashbang.
                Add(api, "v0"); // EMP
                Molotov = Add(api, "dyp");
                Add(api, "d1n"); // Frag
                Add(api, "d6z"); // HE
                Add(api, "dno"); // Plasma
                Add(api, "c9"); // Nail Bomb
                Stingball = Add(api, "e0d");
                Add(api, "ep7"); // Cryogas
                Add(api, "a0t"); // Toxic Gas
                Add(api, "byr"); // Chemhaze
                Add(api, "bmc"); // Psimorphic Biocide
                Add(api, "bvu"); // Herbicide Gas
                Flashbang = Add(api, "c0p");
            }

            private Kind Add(SoldierApi api, string name)
            {
                Type skill = api.Native(name);
                Type node = QuickSlot.MakeGenericType(skill);
                // All grenade radii in 1.3.1.2 are independent of the invocation context.
                var kind = new Kind {
                    Node = node, Aim = Field(node, "c"), Available = Method(node, "a", api.Native("e1k")),
                    Radius = (int)Method(skill, "d2", api.Native("cnm")).Invoke(
                        Activator.CreateInstance(skill, true), new object[] { null })
                };
                Priority.Add(kind);
                return kind;
            }
        }

        private sealed class GrenadeController
        {
            private static readonly object Vanilla = new object(), Skip = new object();
            private readonly SoldierApi _api;
            private readonly GrenadeApi _g;
            private readonly object _owner;
            private readonly Func<AdvancedTaticsModule.Decision> _current;
            private readonly ModLogger _log;
            private readonly Delegate _aim;
            private readonly List<object> _nodes = new List<object>();
            private Guid _selectedTarget;
            private bool _warned;

            internal GrenadeController(SoldierApi api, object owner, Func<AdvancedTaticsModule.Decision> current,
                ModLogger logger)
            {
                _api = api;
                _g = api._grenades;
                _owner = owner;
                _current = current;
                _log = logger;
                _aim = (Delegate)Field(_g.Frag.FieldType, "c").GetValue(_g.Frag.GetValue(owner));
            }

            internal void Install()
            {
                var choices = (IList)_api._choices.GetValue(_g.Utility.GetValue(_owner));
                var entries = new List<object>();
                foreach (var kind in _g.Priority)
                {
                    var template = kind == _g.Flashbang ? _g.Flash : _g.Frag;
                    object node = _api.NewActionNode(kind.Node, template.GetValue(_owner));
                    kind.Aim.SetValue(node, new Func<object, object>(owner => Aim(kind)));
                    _nodes.Add(node);
                    entries.Add(_api.Entry(node, owner => Choose() == node));
                }
                // Leave the original six entries at their original positions for vanilla actors.
                for (int i = 0; i < choices.Count; i++)
                {
                    object node = _api._node.GetValue(choices[i]);
                    if (!_g.Priority.Exists(k => k.Node.IsInstanceOfType(node))) continue;
                    var original = (Delegate)_api._condition.GetValue(choices[i]);
                    choices[i] = _api.Entry(node, owner => Choose() == Vanilla && (bool)original.DynamicInvoke(owner));
                }
                // Keep the alarm check ahead of combat actions.
                for (int i = 0; i < entries.Count; i++) choices.Insert(i + 1, entries[i]);
            }

            private object Choose()
            {
                var decision = _current();
                if (decision == null || decision.Tactic != _owner) return Vanilla;
                if (decision.GrenadeChoice != null) return decision.GrenadeChoice;
                decision.GrenadeChoice = Vanilla;
                try
                {
                    if (!Active()) return Vanilla;
                    var primary = _api.PrimaryTarget(decision);
                    if (decision.Targets == null) return Vanilla;
                    decision.GrenadeChoice = Skip;
                    if (primary == null || primary.Distance > _g.Range) return Skip;
                    object neighbor;
                    double nearest = NearestEnemy(decision.Targets, primary, out neighbor);
                    string blocked = null;
                    for (int i = 0; i < _nodes.Count; i++)
                    {
                        var kind = _g.Priority[i];
                        if (nearest <= kind.Radius && (bool)kind.Available.Invoke(_nodes[i], new[] { _owner }) &&
                            CanThrow(decision.Targets, primary.TargetAmc, kind, ref blocked))
                        {
                            _selectedTarget = primary.TargetGuid;
                            return decision.GrenadeChoice = _nodes[i];
                        }
                    }
                    ReportBlocked(decision.Targets.AttackerAmc, primary.TargetAmc, neighbor, blocked);
                }
                catch (Exception ex) { Warn(ex); }
                return decision.GrenadeChoice;
            }

            private bool Active()
            {
                object actor = _api.EligibleCharacter(_owner), turn;
                return actor != null && _api._game.Companion.IsCharactersActiveCombatTurn(actor, out turn);
            }

            private double NearestEnemy(AiTargetEvaluation eval, AiTargetCandidate primary, out object closest)
            {
                closest = null;
                object center = _api._entity.Invoke(primary.TargetAmc, null);
                double nearest = double.PositiveInfinity;
                foreach (var other in eval.Candidates)
                {
                    if (other.TargetGuid == primary.TargetGuid || !other.IsVisible || other.IsStasisDeprioritized ||
                        _api.InStasis(_api._game.GetCharacterFromAspect(other.TargetAmc))) continue;
                    object neighbor = _api._entity.Invoke(other.TargetAmc, null);
                    double distance = (double)_api._distance.Invoke(null, new[] { center, neighbor });
                    if (distance < nearest) closest = other.TargetAmc;
                    nearest = Math.Min(nearest, distance);
                }
                return nearest;
            }

            // The native quick-slot node requests its impact tile on a later AI step.
            // Returning null takes its normal failure branch without queuing a throw.
            private object Aim(GrenadeApi.Kind kind)
            {
                try
                {
                    var decision = _current();
                    if (decision == null || decision.Tactic != _owner || !Active()) return null;
                    var primary = _api.PrimaryTarget(decision);
                    object neighbor;
                    if (primary == null || primary.TargetGuid != _selectedTarget || primary.Distance > _g.Range ||
                        NearestEnemy(decision.Targets, primary, out neighbor) > kind.Radius) return null;
                    string blocked = null;
                    if (!CanThrow(decision.Targets, primary.TargetAmc, kind, ref blocked))
                    {
                        ReportBlocked(decision.Targets.AttackerAmc, primary.TargetAmc, neighbor, blocked);
                        return null;
                    }
                    return _aim.DynamicInvoke(_owner);
                }
                catch (Exception ex) { Warn(ex); return null; }
            }

            private static void ReportBlocked(object actor, object target, object neighbor, string blocked)
            {
                if (blocked == "player")
                    TacticalFeedback.Decision(actor, "Grenade withheld: you're too close to the blast.", true,
                        "You're too close!", "Clear the blast area!", target, neighbor);
                else if (blocked == "self")
                    TacticalFeedback.Decision(actor, "Grenade withheld: too close to the blast.", true,
                        target: target, other: neighbor);
                else if (blocked == "unsafe")
                    TacticalFeedback.Decision(actor, "Grenade withheld: no safe throw.", true,
                        target: target, other: neighbor);
            }

            private bool CanThrow(AiTargetEvaluation eval, object target, GrenadeApi.Kind kind, ref string blocked)
            {
                // The native safety check can skip allies outside the target's
                // sight. Always protect the player and Vance with its one-tile margin.
                var game = _api._game;
                if (string.Equals(game.GetCharacterFactionId(eval.AttackerEfk), game.PlayerFactionId,
                    StringComparison.OrdinalIgnoreCase))
                {
                    object player = game.Companion.GetPlayerEntity();
                    object center = _api._entity.Invoke(target, null);
                    object thrower = _api._entity.Invoke(eval.AttackerAmc, null);
                    if (player == null || center == null || thrower == null) return false;
                    if ((double)_api._distance.Invoke(null, new[] { player, center }) <= kind.Radius + 1)
                    {
                        blocked = "player";
                        return false;
                    }
                    if ((double)_api._distance.Invoke(null, new[] { thrower, center }) <= kind.Radius + 1)
                    {
                        if (blocked == null) blocked = "self";
                        return false;
                    }
                }
                object victim = _api._game.GetCharacterFromAspect(target);
                if ((kind == _g.Flashbang || kind == _g.Stingball) &&
                    (bool)_g.HasFlag.Invoke(victim, new[] { _g.Mechanical })) return false;
                if (kind == _g.Stingball && (bool)_g.Stunned.GetValue(_api._status.Invoke(victim, null))) return false;
                if (kind == _g.Molotov && (bool)_g.SuperAi.Invoke(null, null) &&
                    (bool)_g.HasEffect.Invoke(_g.Effects.Invoke(victim, null), new object[] { "exothermicAura" })) return false;
                object access = _g.Access.Invoke(_g.Memory.Invoke(new[] { eval.AiProps }), null);
                // Skip the AI's random decision to abstain. Use the game's obstruction
                // and friendly-fire checks, then let the native action roll its actual throw.
                bool safe = access != null && (bool)_g.Safe.Invoke(null, new object[] {
                    eval.AttackerAmc, target, _g.Range, kind.Radius, access, true, false, false, true });
                if (!safe && blocked == null && access != null) blocked = "unsafe";
                return safe;
            }

            private void Warn(Exception ex)
            {
                if (!_warned) _log.Warn("Could not evaluate grenade use: " + ex.GetBaseException());
                _warned = true;
            }
        }
    }
}
