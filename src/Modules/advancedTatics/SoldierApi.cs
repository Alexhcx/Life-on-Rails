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
    // Native humanSoldier decision tree and capability lists in Underrail 1.3.1.2.
    internal sealed partial class SoldierApi
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly UnderrailGameApi _game;
        private readonly Type _soldier, _rapidNode, _pointNode, _attackNode, _abilityNode, _selector;
        private readonly MethodInfo _actor, _level, _stats, _weapon, _definition, _subtype, _range, _ammo;
        private readonly MethodInfo _attacks, _abilities, _gear, _count, _item, _canUse, _canKneecap, _canBurst;
        private readonly MethodInfo _canAim, _status, _entity, _distance, _center, _vector, _angle, _burstArc;
        private readonly FieldInfo _stasis;
        private readonly FieldInfo _current, _branch, _advance, _aimed, _choices, _node, _success, _failure;
        private readonly FieldInfo _kneecapNode, _burstNode, _condition;
        private readonly FieldInfo _exposeNode, _ap;
        private readonly MethodInfo _canExpose, _canPoint, _normalCost;
        private readonly ConstructorInfo _entry;
        private readonly ConstructorInfo _actionNode;
        private readonly MethodInfo _callback;
        private readonly Type _burst, _shotgunBurst;
        private readonly Dictionary<string, Type> _types;
        private readonly HashSet<Type> _tactics, _supported;
        internal readonly MethodInfo Step, HasCapability;
        internal readonly ConstructorInfo CreateSoldier;

        private Type Native(string name) { return _game.GameAssembly.GetType(name, true); }

        private static MethodInfo Method(Type type, string name, params Type[] parameters)
        {
            MethodInfo method = type.GetMethod(name, Instance | BindingFlags.Static, null, parameters, null);
            if (method == null) throw new MissingMethodException(type.Name, name);
            return method;
        }

        private static FieldInfo Field(Type type, string name)
        {
            FieldInfo field = type.GetField(name, Instance | BindingFlags.DeclaredOnly);
            if (field == null) throw new MissingFieldException(type.Name, name);
            return field;
        }

        internal SoldierApi(UnderrailGameApi game)
        {
            _game = game;
            _soldier = Native("esk");
            _selector = Native("fh");
            Type tactic = Native("e1k"), character = Native("efk"), list = Native("cyr");
            CreateSoldier = _soldier.GetConstructor(Instance, null, Type.EmptyTypes, null);
            Step = Method(tactic, "avi");
            HasCapability = Method(list, "a", typeof(Type));
            _current = Field(tactic, "f");
            _actor = Method(tactic, "g");
            _level = Method(character, "q");
            _stats = Method(character, "u");
            _weapon = Method(Native("dcu"), "u");
            _definition = Method(Native("cd1"), "fu");
            _ammo = Method(Native("cd1"), "b");
            _subtype = Method(Native("bke"), "ae");
            _range = Method(Native("bke"), "ad");
            _attacks = Method(character, "a5");
            _abilities = Method(character, "bi");
            _gear = Method(character, "r");
            _count = Method(list, "a");
            _item = Method(list, "a", typeof(int));
            _burst = Native("c91");
            _shotgunBurst = Native("bom");
            _types = new Dictionary<string, Type> {
                { "RapidFire", Native("uw") }, { "AimedShot", Native("e77") }, { "PointShot", Native("d5j") },
                { "KneecapShot", Native("d9w") }, { "Execute", Native("b13") },
                { "DirtyKick", Native("czi") }, { "Pummel", Native("bho") },
                { "SuperSlam", Native("cbi") }, { "ExposeWeakness", Native("csr") },
                { "CripplingStrike", Native("fz") }, { "HeavyPunch", Native("bs") },
                { "Flurry", Native("b67") }, { "Decapitate", Native("bwh") },
                { "Impale", Native("e21") }, { "Sprint", Native("bbc") },
                { "Yell", Native("cv5") }, { "LastStand", Native("hy") },
                { "UncannyDodge", Native("amv") }, { "Fend", Native("b84") }
            };
            _supported = new HashSet<Type>(_types.Values);
            _tactics = new HashSet<Type> { _types["Sprint"], _types["Yell"], _types["LastStand"],
                                          _types["UncannyDodge"], _types["Fend"] };
            _branch = Field(_soldier, "d");
            _advance = Field(_soldier, "u");
            _aimed = Field(_soldier, "ai");
            _kneecapNode = Field(_soldier, "ap");
            _burstNode = Field(_soldier, "ao");
            _attackNode = _aimed.FieldType.GetGenericTypeDefinition();
            _abilityNode = Field(_soldier, "c6").FieldType.GetGenericTypeDefinition();
            _rapidNode = _attackNode.MakeGenericType(_types["RapidFire"]);
            _pointNode = _attackNode.MakeGenericType(_types["PointShot"]);
            _canPoint = Method(_pointNode, "a", tactic);
            _normalCost = Method(Native("dcu"), "av");
            _ap = Field(Native("d4n"), "c");
            _exposeNode = Field(_soldier, "a1");
            _canExpose = Method(_soldier, "bw", tactic);
            _canUse = Method(_rapidNode, "a", tactic);
            _canKneecap = Method(_soldier, "bx", tactic);
            _canBurst = Method(_soldier, "cn", tactic);
            _canAim = Method(_soldier, "ck", tactic);
            _status = Method(character, "ai");
            _stasis = Field(Native("cbg"), "k");
            Type body = Native("b0b");
            _entity = Method(Native("amc"), "a8");
            _distance = Method(Native("aw1"), "b", body, body);
            _center = Method(body, "aj");
            _vector = Method(Native("d6e"), "b", _center.ReturnType);
            Type vector = _vector.ReturnType;
            _angle = Method(Native("bnx"), "a", vector, vector, vector);
            _burstArc = Method(Native("bke"), "x");
            _choices = Field(_selector, "a");
            _node = Field(Native("arr"), "a");
            _condition = Field(Native("arr"), "b");
            _success = Field(Native("t7"), "a");
            _failure = Field(Native("t7"), "b");
            _entry = Native("arr").GetConstructor(Instance, null, new[] {
                Native("abg"), typeof(Func<,>).MakeGenericType(tactic, typeof(bool)) }, null);
            Type callback = typeof(Func<,>).MakeGenericType(_advance.FieldType, Native("cst"));
            _actionNode = _advance.FieldType.GetConstructor(Instance, null, new[] { callback }, null);
            _callback = typeof(SoldierApi).GetMethod("Wrap", BindingFlags.NonPublic | BindingFlags.Static)
                .MakeGenericMethod(callback.GetGenericArguments());
            if (_entry == null || CreateSoldier == null || _actionNode == null)
                throw new MissingMethodException("Missing soldier or decision entry constructor.");
        }

        internal bool IsSoldierStep(object tactic)
        {
            if (tactic.GetType() != _soldier) return false;
            object node = _current.GetValue(tactic);
            if (node == null) return false;
            Type type = node.GetType();
            if (type == _selector || type == _advance.FieldType ||
                (_magazines != null && type == _magazines.Swap.FieldType)) return true;
            if (!type.IsGenericType) return false;
            Type generic = type.GetGenericTypeDefinition();
            return generic == _attackNode || generic == _abilityNode ||
                (_grenades != null && generic == _grenades.QuickSlot);
        }

        internal enum Shot { Vanilla, KneecapShot, Burst, AimedShot, RapidFire, SkipBurst }

        private object Entry(object node, Func<object, bool> condition)
        {
            return _entry.Invoke(new object[] { node, condition });
        }

        // Both reloads and combos need a native action node that waits for completion.
        private static Delegate Wrap<TNode, TResult>(Func<object> issue)
        {
            return new Func<TNode, TResult>(node => (TResult)issue());
        }

        private object NewAction(Func<object> issue, object success, object failure)
        {
            object node = _actionNode.Invoke(new[] { _callback.Invoke(null, new object[] { issue }) });
            _success.SetValue(node, success);
            _failure.SetValue(node, failure);
            return node;
        }

        // The original selector can advance for Burst before it even checks Kneecap Shot.
        // Preserve both original branches for actors outside this module's scope.
        private object VanillaOnly(object entry, Func<object, Shot> select)
        {
            var original = (Delegate)_condition.GetValue(entry);
            return Entry(_node.GetValue(entry), owner =>
                select(owner) == Shot.Vanilla && (bool)original.DynamicInvoke(owner));
        }

        private object NewActionNode(Type type, object template)
        {
            object shot = Activator.CreateInstance(type, true);
            _success.SetValue(shot, _success.GetValue(template));
            _failure.SetValue(shot, _failure.GetValue(template));
            return shot;
        }

        internal bool InstallShotPriority(object tactic, Func<object, object, Shot> choose,
            Func<object, object, bool> chooseAttack)
        {
            object selector = _branch.GetValue(tactic);
            IList choices = (IList)_choices.GetValue(selector);
            object advance = _advance.GetValue(tactic);
            object aimed = _aimed.GetValue(tactic);
            object burst = _burstNode.GetValue(tactic);
            int advanceIndex = -1, burstIndex = -1;
            for (int i = 0; i < choices.Count; i++)
            {
                object node = _node.GetValue(choices[i]);
                if (_rapidNode.IsInstanceOfType(node)) return false;
                if (node == advance) advanceIndex = i;
                if (node == burst) burstIndex = i;
            }
            if (advanceIndex < 0 || burstIndex <= advanceIndex)
                throw new InvalidOperationException("Cannot find the native Burst decisions.");

            // Reuse the game's attack nodes and continuations. Evaluate the shot once per step.
            object rapid = NewActionNode(_rapidNode, aimed);
            object point = NewActionNode(_pointNode, aimed);
            object expose = _exposeNode.GetValue(tactic);
            if (_condition.GetValue(choices[choices.Count - 1]) != null)
                throw new InvalidOperationException("Cannot find the native weapon fallback.");
            Func<object, Shot> select = owner => choose(owner, rapid);
            object vanillaAdvance = VanillaOnly(choices[advanceIndex], select);
            object vanillaBurst = VanillaOnly(choices[burstIndex], select);
            choices[advanceIndex] = vanillaAdvance;
            choices[burstIndex] = vanillaBurst;
            choices.Insert(advanceIndex, Entry(burst, owner => select(owner) == Shot.Burst));
            choices.Insert(advanceIndex + 1, Entry(_kneecapNode.GetValue(tactic), owner => select(owner) == Shot.KneecapShot));
            choices.Insert(advanceIndex + 2, Entry(aimed, owner => select(owner) == Shot.AimedShot));
            choices.Insert(advanceIndex + 3, Entry(rapid, owner => select(owner) == Shot.RapidFire));
            // The original Expose Weakness entry remains available to the native AI.
            choices.Insert(0, Entry(expose, owner => chooseAttack(owner, expose)));
            // Let every other native ability run its own predicate before spending spare AP.
            choices.Insert(choices.Count - 1, Entry(point, owner => chooseAttack(owner, point)));
            return true;
        }

        internal bool Supports(Type capability) { return _supported.Contains(capability); }

        private void ReadKnown(object list, HashSet<Type> known, bool gear)
        {
            int count = (int)_count.Invoke(list, null);
            for (int i = 0; i < count; i++)
            {
                object action = _item.Invoke(list, new object[] { i });
                if (action == null) continue;
                Type type = action.GetType();
                if (type == _burst || type == _shotgunBurst || (gear && !Supports(type))) continue;
                known.Add(type);
            }
        }

        internal sealed class Plan
        {
            internal object Character, Attacks, Abilities, Weapon, Definition;
            internal WeaponProfile Profile;
            internal int Level;
            internal bool AllowGrants;
            internal readonly HashSet<Type> ExtraAttacks = new HashSet<Type>();
            internal readonly HashSet<Type> ExtraAbilities = new HashSet<Type>();

            internal bool Grants(object list, Type capability)
            {
                return (list == Attacks && ExtraAttacks.Contains(capability)) ||
                       (list == Abilities && ExtraAbilities.Contains(capability));
            }
        }

        private object EligibleCharacter(object tactic)
        {
            int level;
            Role role;
            return EligibleCharacter(tactic, out level, out role);
        }

        private object EligibleCharacter(object tactic, out int level, out Role role)
        {
            level = 0;
            role = Role.None;
            object actor = _actor.Invoke(tactic, null);
            object character = _game.GetCharacterFromAspect(actor);
            if (character == null || _game.IsCharacterDead(character) || _game.IsCharacterPassive(character))
                return null;
            level = (int)_level.Invoke(character, null);
            if (level < 10) return null;
            role = CombatRole(actor, character);
            return role == Role.Enemy || role == Role.Gunslinger ? character : null;
        }

        internal Plan BuildPlan(object tactic, TacticsConfig config)
        {
            int level;
            Role role;
            object character = EligibleCharacter(tactic, out level, out role);
            if (character == null) return null;
            object weapon = _weapon.Invoke(_stats.Invoke(character, null), null);
            if (weapon == null) return null;
            object definition = _definition.Invoke(weapon, null);
            if (definition == null) return null;
            WeaponProfile profile = WeaponProfile.ForWeapon(Convert.ToString(_subtype.Invoke(definition, null)));
            if (profile == null && !config.EnableCombos) return null;

            var plan = new Plan {
                Character = character, Weapon = weapon, Definition = definition, Profile = profile, Level = level,
                AllowGrants = role == Role.Enemy && config.EnableAbilityDistribution,
                Attacks = _attacks.Invoke(character, null), Abilities = _abilities.Invoke(character, null)
            };
            if (!plan.AllowGrants || profile == null) return plan;
            var known = new HashSet<Type>();
            ReadKnown(plan.Attacks, known, false);
            int attacks = known.Count;
            ReadKnown(plan.Abilities, known, false);
            int tactics = known.Count - attacks;
            // Gear can already supply a requested action. It is not a permanent skill.
            ReadKnown(_gear.Invoke(character, null), known, true);
            int minimum = config.MinimumAbilitiesByLevel.At(level);
            foreach (string name in profile.Additions(minimum, attacks, tactics, known, _types))
            {
                Type type = _types[name];
                if (_tactics.Contains(type)) plan.ExtraAbilities.Add(type);
                else plan.ExtraAttacks.Add(type);
            }
            // The native node checks membership again in a separate execution step.
            if (_pointNode.IsInstanceOfType(_current.GetValue(tactic)) && BelowNormalAttackCost(plan))
                plan.ExtraAttacks.Add(_types["PointShot"]);
            return plan;
        }

        private bool BelowNormalAttackCost(Plan plan)
        {
            object turn;
            if (!plan.Profile.UsesRapidFire || !_game.Companion.IsCharactersActiveCombatTurn(plan.Character, out turn))
                return false;
            // dcu.av includes the active weapon and the attacker's current AP modifiers.
            // Point Shot's own predicate checks its discounted cost and cooldown.
            double remaining = (double)_ap.GetValue(turn);
            return remaining > 0 && remaining < (int)_normalCost.Invoke(_stats.Invoke(plan.Character, null), null);
        }

        private AiTargetCandidate PrimaryTarget(AdvancedTaticsModule.Decision decision)
        {
            var ai = _game.Ai;
            if (decision.Targets == null)
                decision.Targets = ai.EvaluateTargetsForNode(_current.GetValue(decision.Tactic));
            if (decision.Targets == null) return null;
            object primary = ai.GetCurrentPrimaryTarget(decision.Targets.AiProps);
            var target = decision.Targets.Candidates.Find(c => c.TargetAmc == primary && c.IsVisible);
            if (target == null || target.IsStasisDeprioritized || InStasis(_game.GetCharacterFromAspect(primary)))
                return null;
            return target;
        }

        internal bool CanUseAttack(AdvancedTaticsModule.Decision decision, object node)
        {
            Plan plan = decision.GetPlan();
            if (plan == null || plan.Profile == null) return false;
            object tactic = decision.Tactic;
            bool point = _pointNode.IsInstanceOfType(node);
            if (point)
            {
                if (!BelowNormalAttackCost(plan) || ((ICollection)_ammo.Invoke(plan.Weapon, null)).Count == 0) return false;
            }
            else if (plan.Profile.UsesRangedShots || !(bool)_canExpose.Invoke(tactic, new[] { tactic }))
                return false;

            var target = PrimaryTarget(decision);
            if (target == null) return false;
            float range = (float)_range.Invoke(plan.Definition, null);
            if (!point)
            {
                bool inRange = target.Distance <= (range == 0 ? 1.415d : range);
                if (inRange) TacticalFeedback.Decision(decision.Targets.AttackerAmc,
                    "Expose Weakness selected: target within melee reach.", target: target.TargetAmc);
                return inRange;
            }
            if (target.Distance > range) return false;
            if (plan.AllowGrants) plan.ExtraAttacks.Add(_types["PointShot"]);
            bool available = (bool)_canPoint.Invoke(node, new[] { tactic });
            if (available) TacticalFeedback.Decision(decision.Targets.AttackerAmc,
                "Point Shot selected: too few AP for a normal shot.", target: target.TargetAmc);
            return available;
        }

        private object Center(object entity)
        {
            return _vector.Invoke(null, new[] { _center.Invoke(entity, null) });
        }

        private bool InStasis(object character)
        {
            return (bool)_stasis.GetValue(_status.Invoke(character, null));
        }

        private AiTargetCandidate BurstNeighbor(Plan plan, AiTargetEvaluation eval, AiTargetCandidate primary, float range)
        {
            if (eval.Candidates.Count < 2) return null;
            object target = _entity.Invoke(primary.TargetAmc, null);
            // Match avt's center-to-center cone, including the default 36-degree spread.
            int halfArc = ((int?)_burstArc.Invoke(plan.Definition, null) ?? 36) / 2;
            object origin = Center(_entity.Invoke(eval.AttackerAmc, null)), aim = Center(target);
            foreach (AiTargetCandidate other in eval.Candidates)
            {
                if (other.TargetGuid == primary.TargetGuid || !other.IsVisible || other.Distance > range ||
                    other.IsStasisDeprioritized || InStasis(_game.GetCharacterFromAspect(other.TargetAmc))) continue;
                object neighbor = _entity.Invoke(other.TargetAmc, null);
                if ((double)_distance.Invoke(null, new[] { target, neighbor }) <= 2d &&
                    (double)_angle.Invoke(null, new[] { origin, aim, Center(neighbor) }) <= halfArc) return other;
            }
            return null;
        }

        private Shot PriorityShot(object tactic, Plan plan, AiTargetEvaluation eval, AiTargetCandidate target,
            object victim, float range)
        {
            var neighbor = plan.Profile.UsesBurst ? BurstNeighbor(plan, eval, target, range) : null;
            bool group = neighbor != null;
            // Native cn checks ammunition, AP, range, previous failures and friendly fire.
            if (group && (bool)_canBurst.Invoke(tactic, new[] { tactic }))
            {
                TacticalFeedback.Decision(eval.AttackerAmc, "Burst selected: multiple targets in the firing cone.",
                    target: target.TargetAmc, other: neighbor.TargetAmc);
                return Shot.Burst;
            }
            if (target.Distance <= 7d && _game.Ai.GetCombatArchetype(victim) == AiCombatArchetype.Melee)
            {
                // When both sides are wounded, spend the turn on damage instead of slowing the target.
                if (!BothWounded(plan.Character, victim) && (bool)_canKneecap.Invoke(tactic, new[] { tactic }))
                {
                    TacticalFeedback.Decision(eval.AttackerAmc, "Kneecap Shot selected: nearby melee threat.", target: target.TargetAmc);
                    return Shot.KneecapShot;
                }
                if (!group && plan.Profile.UsesBurst && (bool)_canBurst.Invoke(tactic, new[] { tactic }))
                {
                    TacticalFeedback.Decision(eval.AttackerAmc, "Burst selected: nearby melee threat.", target: target.TargetAmc);
                    return Shot.Burst;
                }
            }
            if (((ICollection)_ammo.Invoke(plan.Weapon, null)).Count > 0 && (bool)_canAim.Invoke(tactic, new[] { tactic }))
            {
                float hp, max;
                _game.Companion.GetHealth(victim, out hp, out max);
                if ((max > 0f && hp >= max) ||
                    (target.Distance > 6d && _game.Ai.GetRangedHitChance(eval, target) >= 0.70d))
                {
                    TacticalFeedback.Decision(eval.AttackerAmc, max > 0f && hp >= max ?
                        "Aimed Shot selected: target at full health." : "Aimed Shot selected: good odds at long range.",
                        target: target.TargetAmc);
                    return Shot.AimedShot;
                }
            }
            return Shot.SkipBurst;
        }

        internal Shot SelectShot(AdvancedTaticsModule.Decision decision, object rapid, TacticsConfig config, ModLogger logger)
        {
            Plan plan = decision.GetPlan();
            if (plan == null || plan.Profile == null || !plan.Profile.UsesRangedShots)
                return Shot.Vanilla;

            object tactic = decision.Tactic;
            var target = PrimaryTarget(decision);
            if (target == null) return decision.Targets == null ? Shot.Vanilla : Shot.SkipBurst;

            float range = (float)_range.Invoke(plan.Definition, null);
            if (target.Distance > range) return Shot.SkipBurst;
            object victim = _game.GetCharacterFromAspect(target.TargetAmc);
            Shot priority = PriorityShot(tactic, plan, decision.Targets, target, victim, range);
            if (priority != Shot.SkipBurst) return priority;

            if (!plan.Profile.UsesRapidFire || target.Distance > config.RapidFireMaxDistance ||
                ((ICollection)_ammo.Invoke(plan.Weapon, null)).Count < 3 ||
                !(bool)_canUse.Invoke(rapid, new[] { tactic })) return Shot.SkipBurst;
            if (config.LogRapidFireDecisions)
                logger.Info("Selected Rapid Fire: " + decision.Targets.AttackerName + " -> " + target.TargetName);
            TacticalFeedback.Decision(decision.Targets.AttackerAmc, "Rapid Fire selected: target within rapid-fire range.",
                target: target.TargetAmc);
            return Shot.RapidFire;
        }
    }
}
