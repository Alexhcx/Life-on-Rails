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
        private readonly Type _soldier, _rapidNode, _attackNode, _abilityNode, _selector;
        private readonly MethodInfo _actor, _level, _stats, _weapon, _definition, _subtype, _range, _ammo;
        private readonly MethodInfo _attacks, _abilities, _gear, _count, _item, _canUse, _canKneecap, _canBurst;
        private readonly FieldInfo _current, _branch, _advance, _aimed, _choices, _node, _success, _failure;
        private readonly FieldInfo _kneecapNode, _burstNode, _condition;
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
            _kneecapNode = Field(_soldier, "ap");
            _burstNode = Field(_soldier, "ao");
            _attackNode = _aimed.FieldType.GetGenericTypeDefinition();
            _abilityNode = Field(_soldier, "c6").FieldType.GetGenericTypeDefinition();
            _rapidNode = _attackNode.MakeGenericType(_types["RapidFire"]);
            _canUse = Method(_rapidNode, "a", tactic);
            _canKneecap = Method(_soldier, "bx", tactic);
            _canBurst = Method(_soldier, "cn", tactic);
            _choices = Field(_selector, "a");
            _node = Field(Native("arr"), "a");
            _condition = Field(Native("arr"), "b");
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
            if (type == _selector || (_combos != null && type == _advance.FieldType)) return true;
            if (!type.IsGenericType) return false;
            Type generic = type.GetGenericTypeDefinition();
            return generic == _attackNode || generic == _abilityNode;
        }

        internal enum Shot { Vanilla, KneecapShot, Burst, RapidFire, SkipBurst }

        private object Entry(object node, Func<object, bool> condition)
        {
            return _entry.Invoke(new object[] { node, condition });
        }

        // The original selector can advance for Burst before it even checks Kneecap Shot.
        // Preserve both original branches for actors outside this module's scope.
        private object VanillaOnly(object entry, Func<object, Shot> select)
        {
            var original = (Delegate)_condition.GetValue(entry);
            return Entry(_node.GetValue(entry), owner =>
                select(owner) == Shot.Vanilla && (bool)original.DynamicInvoke(owner));
        }

        internal bool InstallShotPriority(object tactic, Func<object, object, Shot> choose)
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
            object rapid = Activator.CreateInstance(_rapidNode, true);
            _success.SetValue(rapid, _success.GetValue(aimed));
            _failure.SetValue(rapid, _failure.GetValue(aimed));
            Func<object, Shot> select = owner => choose(owner, rapid);
            object vanillaAdvance = VanillaOnly(choices[advanceIndex], select);
            object vanillaBurst = VanillaOnly(choices[burstIndex], select);
            object kneeFirst = Entry(_kneecapNode.GetValue(tactic), owner => select(owner) == Shot.KneecapShot);
            object burstSecond = Entry(burst, owner => select(owner) == Shot.Burst);
            object rapidThird = Entry(rapid, owner => select(owner) == Shot.RapidFire);
            choices[advanceIndex] = vanillaAdvance;
            choices[burstIndex] = vanillaBurst;
            choices.Insert(advanceIndex, kneeFirst);
            choices.Insert(advanceIndex + 1, burstSecond);
            choices.Insert(advanceIndex + 2, rapidThird);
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
            if (profile == null && !config.EnableCombos) return null;

            var plan = new Plan {
                Character = character, Weapon = weapon, Definition = definition, Profile = profile, Level = level,
                Attacks = _attacks.Invoke(character, null), Abilities = _abilities.Invoke(character, null)
            };
            if (!config.EnableAbilityDistribution || profile == null) return plan;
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

        internal Shot DefensiveShot(object tactic, AiTargetCandidate target)
        {
            // The seven-tile Kneecap Shot limit is independent of Rapid Fire. Native cn
            // checks Burst range, ammo, previous failures and the friendly-fire policy.
            if (target.Distance > 7d ||
                _game.Ai.GetCombatArchetype(_game.GetCharacterFromAspect(target.TargetAmc)) != AiCombatArchetype.Melee)
                return Shot.SkipBurst;
            if ((bool)_canKneecap.Invoke(tactic, new[] { tactic })) return Shot.KneecapShot;
            return (bool)_canBurst.Invoke(tactic, new[] { tactic }) ? Shot.Burst : Shot.SkipBurst;
        }

        internal Shot SelectShot(object tactic, object rapid, Plan plan, TacticsConfig config, ModLogger logger,
            AiTargetEvaluation evaluation)
        {
            if (plan == null || plan.Profile == null || (!plan.Profile.UsesRapidFire && !plan.Profile.UsesKneecapShot))
                return Shot.Vanilla;

            UnderrailAiApi ai = _game.Ai;
            AiTargetEvaluation eval = evaluation ?? ai.EvaluateTargetsForNode(_branch.GetValue(tactic));
            if (eval == null) return Shot.Vanilla;
            object primary = ai.GetCurrentPrimaryTarget(eval.AiProps);
            AiTargetCandidate target = eval.Candidates.Find(c => c.TargetAmc == primary && c.IsVisible);
            if (target == null || target.IsStasisDeprioritized ||
                target.Distance > (float)_range.Invoke(plan.Definition, null)) return Shot.SkipBurst;

            Shot defensive = DefensiveShot(tactic, target);
            if (defensive != Shot.SkipBurst) return defensive;

            if (!plan.Profile.UsesRapidFire || target.Distance > config.RapidFireMaxDistance ||
                ((ICollection)_ammo.Invoke(plan.Weapon, null)).Count < 3 ||
                !(bool)_canUse.Invoke(rapid, new[] { tactic })) return Shot.SkipBurst;
            if (config.LogRapidFireDecisions)
                logger.Info("Selected Rapid Fire: " + eval.AttackerName + " -> " + target.TargetName);
            return Shot.RapidFire;
        }
    }
}
