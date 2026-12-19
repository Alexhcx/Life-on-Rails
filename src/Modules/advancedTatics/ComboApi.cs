using System;
using System.Collections.Generic;
using System.Reflection;
using UnderrailModFramework;

namespace AdvancedTatics
{
    internal sealed partial class SoldierApi
    {
        private ComboApi _combos;

        internal bool IsActionList(Plan plan, object list, Type type)
        {
            return list == (_tactics.Contains(type) ? plan.Abilities : plan.Attacks);
        }

        internal void ResolveCombos()
        {
            _combos = new ComboApi(this);
        }

        internal void InstallCombos(object tactic, Func<AdvancedTaticsModule.Decision> current,
            TacticsConfig config, ModLogger logger)
        {
            if (_combos != null) new ComboController(_combos, tactic, current, config, logger).Install();
        }

        // Bind the same nodes and predicates used by humanSoldier. The AI still owns
        // action creation, cost payment, animation, hit rolls and status effects.
        private sealed class ComboApi
        {
            internal readonly SoldierApi Soldier;
            internal readonly Dictionary<string, Skill> Skills = new Dictionary<string, Skill>();
            internal readonly MethodInfo Bind, GetSkill, Cost, Range, Cooldown, Has, PsiList, Status, HasFlag, Immune,
                Round, StatusList, HasStatus, SprintBonus, Callback;
            internal readonly FieldInfo Combat, AP, MP, Frozen, Incapacitated, Stasis, Immobile, PsiSelector, UtilitySelector;
            internal readonly ConstructorInfo Preview, ActionNode, Selector;
            internal readonly Type EntryType;
            internal readonly RearApproach Rear;

            internal sealed class Skill
            {
                internal Type Capability, Node;
                internal MethodInfo Available, Queue, Predicate;
                internal FieldInfo Self, Original, Aura;
                internal bool Psi;

                internal object Create(object owner)
                {
                    // Some powers use a point or a direction computed by the original delegate.
                    if (Original != null) return Original.GetValue(owner);
                    object node = Activator.CreateInstance(Node, true);
                    if (Self != null) Self.SetValue(node, Enum.ToObject(Self.FieldType, 1));
                    if (Aura != null) Aura.SetValue(node, true);
                    return node;
                }
            }

            internal ComboApi(SoldierApi api)
            {
                Soldier = api;
                Type actor = api.Native("efk"), tactic = api.Native("e1k"), context = api.Native("cnm");
                Type turn = api.Native("d4n"), status = api.Native("cbg"), action = api.Native("a6w");
                EntryType = api.Native("arr");
                Selector = api._selector.GetConstructor(Instance, null, new[] { EntryType.MakeArrayType() }, null);
                Type callback = typeof(Func<,>).MakeGenericType(action, api.Native("cst"));
                ActionNode = action.GetConstructor(Instance, null, new[] { callback }, null);
                Callback = typeof(ComboApi).GetMethod("Wrap", BindingFlags.NonPublic | BindingFlags.Static)
                    .MakeGenericMethod(callback.GetGenericArguments());
                Preview = api.Native("eoj").GetConstructor(Instance, null, new[] { actor, typeof(object), typeof(object) }, null);
                if (ActionNode == null || Selector == null || Preview == null)
                    throw new MissingMethodException("Missing combat action, selector or cost preview constructor.");
                Bind = Method(api.Native("abg"), "c", tactic);
                GetSkill = Method(api.Native("dgk"), "c", typeof(Type));
                Cost = Method(api.Native("c3n"), "afh", context);
                Range = Method(api.Native("ehl"), "afi", context);
                Cooldown = Method(api.Native("c3n"), "v", context);
                Has = api.HasCapability;
                PsiList = Method(actor, "ad");
                Status = Method(actor, "ai");
                StatusList = Method(actor, "a7");
                HasStatus = Method(api.Native("br5"), "a", typeof(string));
                HasFlag = Method(actor, "b", api.Native("d8o"));
                Immune = Method(actor, "d", Field(actor, "a1").FieldType);
                SprintBonus = Method(api.Native("bbc"), "b", context);
                Combat = Field(turn, "a");
                Round = Method(Combat.FieldType, "ahm");
                AP = Field(turn, "c");
                MP = Field(turn, "d");
                Incapacitated = Field(status, "c");
                Frozen = Field(status, "h");
                Stasis = Field(status, "k");
                Immobile = Field(status, "b");
                PsiSelector = Field(api._soldier, "e");
                UtilitySelector = Field(api._soldier, "a");
                Rear = new RearApproach(api);

                Add("RapidFire", "uw");
                Add("PointShot", "d5j");
                Add("DirtyKick", "czi");
                Add("Execute", "b13");
                Add("Stealth", "e5b", null, "af");
                Add("Snipe", "cit");
                Add("AimedShot", "e77", "ck");
                Add("Pummel", "bho");
                Add("SuperSlam", "cbi");
                Add("Flurry", "b67", "cf");
                Add("Decapitate", "bwh", "ci");
                Add("HeavyPunch", "bs");
                Add("Sprint", "bbc", null, "c6");
                Add("CutThroat", "bsk");
                Add("Premeditation", "e9", null, "c3");
                // Keep the native safety and immunity checks, including area attacks.
                Add("PlasmaBeam", "evz", "w", "cv", true);
                Add("CryokineticOrb", "d7l", "v", "cx", true);
                Add("Pyrokinesis", "c67", "u", "cw", true);
                Add("Electrokinesis", "dl3", "t", "ct", true);
                Add("PyrokineticStream", "c5y", "s", "cu", true);
                Add("NeuralOverload", "dzs", "r", "cs", true);
                Add("EntropicRecurrence", "e6s", "q", "c0", true);
                Add("TemporalDistortion", "ed3", "p", "cy", true);
                Add("Cryokinesis", "h7", "o", "cr", true);
                Add("TelekineticPunch", "dxh", "ay", "ce", true);
                Add("Implosion", "byu", "an", "ck", true);
            }

            private void Add(string name, string id, string predicate = null, string template = null, bool psi = false)
            {
                Type capability = Soldier.Native(id), tactic = Soldier.Native("e1k");
                Type generic = template == null ? Soldier._attackNode :
                    Field(Soldier._soldier, template).FieldType.GetGenericTypeDefinition();
                Type node = generic.MakeGenericType(capability);
                bool self = generic == Soldier._abilityNode;
                Skills.Add(name, new Skill {
                    Capability = capability, Node = node, Psi = psi,
                    Available = Method(node, self ? "b" : "a", tactic),
                    Queue = Method(node, "ip"),
                    Predicate = predicate == null ? null : Method(Soldier._soldier, predicate, tactic),
                    Original = psi ? Field(Soldier._soldier, template) : null,
                    Aura = name == "Stealth" ? Field(node, "a") : null,
                    Self = self ? Field(node, "a") : null
                });
                if (psi) return;
                Soldier._supported.Add(capability);
                if (self || name == "Stealth") Soldier._tactics.Add(capability);
            }

            // a6w accepts Func<a6w,cst>; the game types are resolved at runtime.
            private static Delegate Wrap<TNode, TResult>(Func<object> issue)
            {
                return new Func<TNode, TResult>(node => (TResult)issue());
            }

            internal object NewAction(Func<object> issue, object success, object failure)
            {
                object node = ActionNode.Invoke(new[] { Callback.Invoke(null, new object[] { issue }) });
                Soldier._success.SetValue(node, success);
                Soldier._failure.SetValue(node, failure);
                return node;
            }

            internal object NextSelector(object action, Func<object, bool> more, object fallback)
            {
                Array entries = Array.CreateInstance(EntryType, 2);
                entries.SetValue(Soldier.Entry(action, more), 0);
                entries.SetValue(Soldier.Entry(fallback, null), 1);
                return Selector.Invoke(new object[] { entries });
            }

            internal bool Flag(object character, int bits, bool immunity = false)
            {
                MethodInfo check = immunity ? Immune : HasFlag;
                return (bool)check.Invoke(character, new[] { Enum.ToObject(check.GetParameters()[0].ParameterType, bits) });
            }
        }
    }
}
