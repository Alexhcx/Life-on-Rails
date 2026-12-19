using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnderrailModFramework;

namespace AdvancedTatics
{
    // Native humanSoldier decision tree and capability lists in Underrail 1.3.1.2.
    internal sealed class SoldierApi
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly UnderrailGameApi _game;
        private readonly Type _soldier, _rapidNode, _attackNode, _abilityNode, _selector;
        private readonly MethodInfo _actor, _level, _stats, _weapon, _definition, _subtype, _range, _ammo;
        private readonly MethodInfo _attacks, _abilities, _gear, _count, _item, _canUse, _canBurst, _distance, _entity;
        private readonly FieldInfo _current, _branch, _advance, _aimed, _choices, _node, _success, _failure;
        private readonly ConstructorInfo _entry;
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
            _entity = Method(Native("amc"), "a8");
            _distance = Method(Native("aw1"), "b", Native("b0b"), Native("b0b"));
            _burst = Native("c91");
            _shotgunBurst = Native("bom");
            _types = new Dictionary<string, Type> {
                { "RapidFire", Native("uw") }, { "AimedShot", Native("e77") },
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
            _attackNode = _aimed.FieldType.GetGenericTypeDefinition();
            _abilityNode = Field(_soldier, "c6").FieldType.GetGenericTypeDefinition();
            _rapidNode = _attackNode.MakeGenericType(_types["RapidFire"]);
            _canUse = Method(_rapidNode, "a", tactic);
            _canBurst = Method(_soldier, "cn", tactic);
            _choices = Field(_selector, "a");
            _node = Field(Native("arr"), "a");
            _success = Field(Native("t7"), "a");
            _failure = Field(Native("t7"), "b");
            _entry = Native("arr").GetConstructor(Instance, null, new[] {
                Native("abg"), typeof(Func<,>).MakeGenericType(tactic, typeof(bool)) }, null);
            if (_entry == null || CreateSoldier == null)
                throw new MissingMethodException("Missing soldier or decision entry constructor.");
        }

        internal bool IsSoldierStep(object tactic)
        {
            if (tactic.GetType() != _soldier) return false;
            object node = _current.GetValue(tactic);
            if (node == null) return false;
            Type type = node.GetType();
            if (type == _selector) return true;
            if (!type.IsGenericType) return false;
            Type generic = type.GetGenericTypeDefinition();
            return generic == _attackNode || generic == _abilityNode;
        }

        // Install a real TryInvokeSpecialAttackNode<RapidFire>. The game handles entry,
        // action completion, cooldown, ammo, retries and the ordinary-shot fallback.
        internal void InsertRapidFire(object tactic, Func<object, object, bool> choose)
        {
            object selector = _branch.GetValue(tactic);
            IList choices = (IList)_choices.GetValue(selector);
            object advance = _advance.GetValue(tactic);
            object aimed = _aimed.GetValue(tactic);
            for (int i = 0; i < choices.Count; i++)
            {
                object node = _node.GetValue(choices[i]);
                if (_rapidNode.IsInstanceOfType(node)) return;
                if (node != advance) continue;
                object rapid = Activator.CreateInstance(_rapidNode, true);
                _success.SetValue(rapid, _success.GetValue(aimed));
                _failure.SetValue(rapid, _failure.GetValue(aimed));
                Func<object, bool> condition = owner => choose(owner, rapid);
                choices.Insert(i, _entry.Invoke(new object[] { rapid, condition }));
                return;
            }
            throw new InvalidOperationException("Cannot find the advance-for-burst decision.");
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
            internal object Attacks, Abilities, Weapon, Definition;
            internal bool UsesRapidFire;
            internal readonly HashSet<Type> ExtraAttacks = new HashSet<Type>();
            internal readonly HashSet<Type> ExtraAbilities = new HashSet<Type>();

            internal bool Grants(object list, Type capability)
            {
                return (list == Attacks && ExtraAttacks.Contains(capability)) ||
                       (list == Abilities && ExtraAbilities.Contains(capability));
            }
        }

        internal Plan BuildPlan(object tactic, TacticsConfig config)
        {
            object actor = _actor.Invoke(tactic, null);
            object character = _game.GetCharacterFromAspect(actor);
            if (character == null || _game.IsCharacterDead(character) || _game.IsCharacterPassive(character))
                return null;
            int level = (int)_level.Invoke(character, null);
            if (level < 10 || !_game.Ai.IsCharacterAspectHostileToPlayer(actor)) return null;
            object weapon = _weapon.Invoke(_stats.Invoke(character, null), null);
            if (weapon == null) return null;
            object definition = _definition.Invoke(weapon, null);
            if (definition == null) return null;
            WeaponProfile profile = WeaponProfile.ForWeapon(Convert.ToString(_subtype.Invoke(definition, null)));
            if (profile == null) return null;

            var plan = new Plan {
                Weapon = weapon, Definition = definition, UsesRapidFire = profile.UsesRapidFire,
                Attacks = _attacks.Invoke(character, null), Abilities = _abilities.Invoke(character, null)
            };
            if (!config.EnableAbilityDistribution) return plan;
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
            return plan;
        }

        internal string RapidFireTarget(object tactic, object rapid, Plan plan, int maxDistance)
        {
            if (plan == null || !plan.UsesRapidFire || ((ICollection)_ammo.Invoke(plan.Weapon, null)).Count < 3 ||
                !(bool)_canUse.Invoke(rapid, new[] { tactic })) return null;

            UnderrailAiApi ai = _game.Ai;
            AiTargetEvaluation eval = ai.EvaluateTargetsForNode(_branch.GetValue(tactic));
            if (eval == null) return null;
            object primary = ai.GetCurrentPrimaryTarget(eval.AiProps);
            AiTargetCandidate target = eval.Candidates.Find(c => c.TargetAmc == primary && c.IsVisible);
            if (target == null || target.IsStasisDeprioritized || target.Distance > maxDistance ||
                target.Distance > (float)_range.Invoke(plan.Definition, null)) return null;

            // Leave a usable Burst in front of Rapid Fire for a group of visible enemies.
            // cn also checks the native friendly-fire cone, ammo and failed-burst flag.
            if (eval.Candidates.Count > 1 && (bool)_canBurst.Invoke(tactic, new[] { tactic }))
            {
                object center = _entity.Invoke(primary, null);
                foreach (AiTargetCandidate other in eval.Candidates)
                {
                    if (other == target || !other.IsVisible || other.IsStasisDeprioritized) continue;
                    object neighbour = _entity.Invoke(other.TargetAmc, null);
                    if ((double)_distance.Invoke(null, new[] { center, neighbour }) <= 2d) return null;
                }
            }
            return eval.AttackerName + " -> " + target.TargetName;
        }
    }
}
