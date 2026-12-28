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
using UnderrailModFramework;

namespace AdvancedTatics
{
    internal sealed partial class SoldierApi
    {
        // One controller per native tactic. Only a successful t7 action enters the
        // continuation selector. No plan or extra capability is written to the actor.
        private sealed class ComboController
        {
            private readonly ComboApi _api;
            private readonly SoldierApi _soldierApi;
            private readonly object _owner;
            private readonly Func<AdvancedTaticsModule.Decision> _current;
            private readonly TacticsConfig _config;
            private readonly ModLogger _log;
            private readonly HashSet<string> _attempted = new HashSet<string>();
            private Guid _round, _target;
            private object _turn, _weapon;
            private WeaponProfile _profile;
            private int _level;
            private string[] _steps;
            private int _index;
            private bool _issued, _warned;
            private Guid? _pendingAim;

            private sealed class Frame
            {
                internal AdvancedTaticsModule.Decision Decision;
                internal Plan Plan;
                internal AiTargetEvaluation Eval;
                internal AiTargetCandidate Target;
                internal object Victim, Status, Turn, Context;
                internal Guid Round;
                internal int AP, MP;
            }

            internal ComboController(ComboApi api, object owner, Func<AdvancedTaticsModule.Decision> current,
                TacticsConfig config, ModLogger log)
            {
                _api = api;
                _soldierApi = api.Soldier;
                _owner = owner;
                _current = current;
                _config = config;
                _log = log;
            }

            internal void Install()
            {
                object aimed = _soldierApi._aimed.GetValue(_owner);
                object resume = _soldierApi._success.GetValue(aimed);
                object action = _soldierApi.NewAction(Issue, null, _soldierApi._failure.GetValue(aimed));
                object next = _api.NextSelector(action, owner => Continue(), resume);
                _soldierApi._success.SetValue(action, next);
                // Expose Weakness opens the weapon selector when it is ready.
                Choices(_soldierApi._branch.GetValue(_owner)).Insert(1,
                    _soldierApi.Entry(action, owner => Start(false)));
                // Both native Premeditation branches: regular casting and immobilized casters.
                Choices(_api.PsiSelector.GetValue(_owner)).Insert(0,
                    _soldierApi.Entry(action, owner => Start(true)));
                Choices(_api.UtilitySelector.GetValue(_owner)).Insert(1,
                    _soldierApi.Entry(action, owner => Start(true, true)));
            }

            private IList Choices(object selector) { return (IList)_soldierApi._choices.GetValue(selector); }

            private Frame Read()
            {
                var decision = _current();
                if (decision == null || decision.Tactic != _owner || !_config.EnableCombos) return null;
                Plan plan = decision.GetPlan();
                if (plan == null || plan.Level < 15) return null;
                var game = _soldierApi._game;
                object turn;
                if (!game.Companion.IsCharactersActiveCombatTurn(plan.Character, out turn) ||
                    game.Companion.IsCharacterIncapacitated(plan.Character) ||
                    game.Companion.IsCharacterFeared(plan.Character)) return null;
                var target = _soldierApi.PrimaryTarget(decision);
                if (target == null) return null;
                var eval = decision.Targets;
                object victim = game.GetCharacterFromAspect(target.TargetAmc);
                object status = _api.Status.Invoke(victim, null);
                object combat = _api.Combat.GetValue(turn);
                if (combat == null) return null;
                return new Frame {
                    Decision = decision, Plan = plan, Eval = eval, Target = target, Victim = victim, Status = status,
                    Turn = turn, Round = (Guid)_api.Round.Invoke(combat, null),
                    AP = (int)(double)_api.AP.GetValue(turn), MP = Math.Max(0, (int)(double)_api.MP.GetValue(turn)),
                    Context = _api.Preview.Invoke(new[] { eval.AttackerEfk, null, null })
                };
            }

            private bool Start(bool psi, bool immobilizedOnly = false)
            {
                try
                {
                    var decision = _current();
                    if (decision == null || decision.Tactic != _owner || !_config.EnableCombos) return false;
                    Plan plan = decision.GetPlan();
                    if (plan == null || plan.Level < 15) return false;
                    if (plan.Profile != WeaponProfile.Precision || plan.Weapon != _weapon) _pendingAim = null;
                    if (psi)
                    {
                        object actor = plan.Character;
                        if (immobilizedOnly && !(bool)_api.Immobile.GetValue(_api.Status.Invoke(actor, null))) return false;
                        if ((int)_soldierApi._count.Invoke(_api.PsiList.Invoke(actor, null), null) == 0) return false;
                    }
                    else if (plan.Profile == null || !plan.Profile.SupportsCombos) return false;
                    Frame f = Read();
                    if (f == null) { _pendingAim = null; return false; }
                    if (f.Turn != _turn || f.Round != _round)
                    {
                        if (f.Turn != _turn) _pendingAim = null;
                        _attempted.Clear();
                        _turn = f.Turn;
                        _round = f.Round;
                    }
                    if (_pendingAim.HasValue && _pendingAim != f.Target.TargetGuid) _pendingAim = null;
                    if (!psi && _pendingAim.HasValue && !_attempted.Contains("Snipe") &&
                        !_attempted.Contains("Stealth"))
                    {
                        _pendingAim = null;
                        if (Rounds(f) > 0 && Can(f, "AimedShot")) return Begin(f, "AimedShot");
                    }
                    if (plan.Level < 30 && _attempted.Count != 0) return false;
                    return psi ? StartPsi(f) : StartWeapon(f);
                }
                catch (Exception ex) { return Cancel(ex); }
            }

            private bool Begin(Frame f, params string[] steps)
            {
                if (!_attempted.Add(steps[0])) return false;
                _target = f.Target.TargetGuid;
                _weapon = f.Plan.Weapon;
                _profile = f.Plan.Profile;
                _level = f.Plan.Level;
                _steps = steps;
                _index = 0;
                _issued = false;
                if (_config.LogRapidFireDecisions && steps[0] == "RapidFire")
                    _log.Info("Selected Rapid Fire: " + f.Eval.AttackerName + " -> " + f.Target.TargetName);
                if (_config.LogComboDecisions)
                    _log.Info("Planned " + string.Join(" -> ", steps) + ": " + f.Eval.AttackerName + " -> " + f.Target.TargetName);
                if (!f.Plan.AllowGrants)
                    TacticalFeedback.Plan(f.Eval.AttackerAmc, f.Target.TargetAmc, steps);
                return true;
            }

            private bool SameFight(Frame f)
            {
                return f != null && f.Turn == _turn && f.Round == _round && f.Plan.Level == _level &&
                    f.Target.TargetGuid == _target && f.Plan.Weapon == _weapon && f.Plan.Profile == _profile;
            }

            private bool Continue()
            {
                try
                {
                    if (!_issued || _steps == null || ++_index >= _steps.Length) return false;
                    _issued = false;
                    Frame f = Read();
                    if (!SameFight(f)) return false;
                    string next = _steps[_index];
                    if (!ValidStep(f, next))
                    {
                        if (next == "AimedShot" && f.AP < Cost(f, next) && !_api.Flag(f.Victim, 1024, true))
                            _pendingAim = _target;
                        return false;
                    }
                    return true;
                }
                catch (Exception ex) { return Cancel(ex); }
            }

            private object Issue()
            {
                try
                {
                    if (_issued || _steps == null || _index >= _steps.Length) return null;
                    Frame f = Read();
                    string name = _steps[_index];
                    if (!SameFight(f) || !ValidStep(f, name)) return null;
                    _issued = true;
                    object action;
                    if (name == "MoveBehind")
                        action = _api.Rear.Move(f.Eval, f.Target, f.MP);
                    else
                    {
                        ComboApi.Skill skill = _api.Skills[name];
                        object node = skill.Create(_owner);
                        _api.Bind.Invoke(node, new[] { _owner });
                        f.Decision.ComboAction = skill.Psi ? null : skill.Capability;
                        try { action = skill.Queue.Invoke(node, null); }
                        finally { f.Decision.ComboAction = null; }
                    }
                    if (action != null && _config.LogComboDecisions)
                        _log.Info("Queued " + name + ": " + f.Eval.AttackerName + " -> " + f.Target.TargetName);
                    return action;
                }
                catch (Exception ex) { Cancel(ex); return null; }
            }

            private bool Cancel(Exception ex)
            {
                _steps = null;
                if (!_warned) _log.Warn("Combo cancelled: " + ex.GetBaseException());
                _warned = true;
                return false;
            }

            private object Ability(string name)
            {
                return _api.GetSkill.Invoke(null, new object[] { _api.Skills[name].Capability });
            }

            private int Cost(Frame f, string name)
            {
                return (int)_api.Cost.Invoke(Ability(name), new[] { f.Context });
            }

            private bool Can(Frame f, string name, bool checkPredicate = true, bool checkRange = true)
            {
                ComboApi.Skill skill = _api.Skills[name];
                f.Decision.ComboAction = skill.Psi ? null : skill.Capability;
                try
                {
                    if (!(bool)skill.Available.Invoke(skill.Create(_owner), new[] { _owner })) return false;
                    if (checkRange && skill.Self == null && name != "Stealth")
                    {
                        float range = (float)_api.Range.Invoke(Ability(name), new[] { f.Context });
                        // Zero is the native range marker for an adjacent melee attack.
                        if (f.Target.Distance > (range == 0 ? 1.415d : range)) return false;
                    }
                    return !checkPredicate || skill.Predicate == null ||
                        (bool)skill.Predicate.Invoke(_owner, new[] { _owner });
                }
                finally { f.Decision.ComboAction = null; }
            }

            private bool Pair(Frame f, string first, string second)
            {
                return !_attempted.Contains(first) && Can(f, first) && CanFinish(f, first, second) &&
                    Begin(f, first, second);
            }

            private bool CanFinish(Frame f, string first, string second)
            {
                // Decapitate's health threshold is evaluated after Flurry lands.
                return Can(f, second, false) &&
                    (f.Plan.Level < 20 || f.AP >= Cost(f, first) + Cost(f, second));
            }

            private int Rounds(Frame f) { return ((ICollection)_soldierApi._ammo.Invoke(f.Plan.Weapon, null)).Count; }

            private bool YieldToShot(Frame f, float range)
            {
                Shot shot = _soldierApi.PriorityShot(_owner, f.Plan, f.Eval, f.Target, f.Victim, range);
                if (shot == Shot.SkipBurst) return false;
                f.Decision.SelectedShot = shot;
                return true;
            }

            private bool PistolOpening(Frame f)
            {
                // Leave disabled targets to native Execute and priority shots to the weapon selector.
                float range = (float)_soldierApi._range.Invoke(f.Plan.Definition, null);
                return !_soldierApi._game.Companion.IsCharacterIncapacitated(f.Victim) &&
                    !(bool)_api.Frozen.GetValue(f.Status) &&
                    f.Target.Distance <= range && !YieldToShot(f, range);
            }

            private bool StartWeapon(Frame f)
            {
                WeaponProfile profile = f.Plan.Profile;
                if (profile == WeaponProfile.Pistol)
                {
                    if (!PistolOpening(f)) return false;
                    if (f.Plan.Level >= 20 && Rounds(f) > 0 && CanKick(f) && Pair(f, "DirtyKick", "Execute"))
                        return true;
                    return f.Target.Distance <= _config.RapidFireMaxDistance && Rounds(f) >= 4 &&
                        Pair(f, "RapidFire", "PointShot");
                }
                if (profile == WeaponProfile.Precision) return StartSniper(f);
                if (profile == WeaponProfile.Hammer) return Pair(f, "Pummel", "SuperSlam");
                if (profile == WeaponProfile.Fists) return CanKick(f) && Pair(f, "DirtyKick", "HeavyPunch");
                if (profile == WeaponProfile.Sword && f.Plan.Level >= 20)
                    return CanSetUpDecapitate(f) && Pair(f, "Flurry", "Decapitate");
                return profile == WeaponProfile.Blade && f.Plan.Level >= 25 && StartAssassin(f);
            }

            private bool CanSetUpDecapitate(Frame f)
            {
                return !_api.Flag(f.Victim, 4194304, true) && !_api.Flag(f.Victim, 2056) && !Can(f, "Decapitate");
            }

            private bool CanKick(Frame f)
            {
                return f.Target.Distance <= 1.415d && !_api.Flag(f.Victim, 8) && !_api.Flag(f.Victim, 4, true)
                    && !_soldierApi._game.Companion.IsCharacterIncapacitated(f.Victim);
            }

            private bool StartSniper(Frame f)
            {
                float range = (float)_soldierApi._range.Invoke(f.Plan.Definition, null);
                if (Rounds(f) == 0 || f.Target.Distance > range) return false;
                // Keep a ready stealth opener and its Aimed Shot follow-up.
                if (_soldierApi._game.Companion.IsCharacterInStealth(f.Eval.AttackerEfk))
                    return Can(f, "Snipe") && Begin(f, "Snipe", "AimedShot");
                return f.Plan.Level >= 20 && !YieldToShot(f, range) && CanHideForSnipe(f) &&
                    Begin(f, "Stealth", "Snipe", "AimedShot");
            }

            private bool CanHideForSnipe(Frame f)
            {
                if (Rounds(f) == 0 || f.Target.Distance > (float)_soldierApi._range.Invoke(f.Plan.Definition, null) ||
                    _soldierApi._game.Companion.IsCharacterInStealth(f.Plan.Character) || !Can(f, "Stealth")) return false;
                // Snipe's normal predicate requires active stealth. Preview only its cost
                // and cooldown until the aura succeeds; never toggle a character flag.
                if (!f.Plan.AllowGrants &&
                    !(bool)_api.Has.Invoke(f.Plan.Attacks, new object[] { _api.Skills["Snipe"].Capability })) return false;
                return _api.Cooldown.Invoke(Ability("Snipe"), new[] { f.Context }) == null &&
                    f.AP >= Cost(f, "Stealth") + Cost(f, "Snipe");
            }

            private bool CanCut(Frame f)
            {
                return _api.Flag(f.Victim, 2) && !_api.Flag(f.Victim, 2048, true) &&
                    (((bool)_api.Incapacitated.GetValue(f.Status) && !(bool)_api.Frozen.GetValue(f.Status)) ||
                    (_soldierApi._game.Companion.IsCharacterIncapacitated(f.Victim) &&
                     _api.Rear.Undetected(f.Eval, f.Target)));
            }

            private bool StartAssassin(Frame f)
            {
                if (!CanCut(f) || !Can(f, "CutThroat", true, false)) return false;
                if (_api.Rear.InPosition(f.Eval, f.Target)) return Begin(f, "CutThroat");
                if ((bool)_api.Immobile.GetValue(_api.Status.Invoke(f.Eval.AttackerEfk, null))) return false;
                if (_api.Rear.Reachable(f.Eval, f.Target, f.MP)) return Begin(f, "MoveBehind", "CutThroat");
                return CanSprintBehind(f) && Begin(f, "Sprint", "MoveBehind", "CutThroat");
            }

            private bool CanSprintBehind(Frame f)
            {
                if (!Can(f, "Sprint") || f.AP < Cost(f, "Sprint") + Cost(f, "CutThroat")) return false;
                int bonus = (int)_api.SprintBonus.Invoke(null, new[] { f.Context });
                return _api.Rear.Reachable(f.Eval, f.Target, f.MP + bonus);
            }

            private static readonly string[] Powers = {
                "PlasmaBeam", "CryokineticOrb", "Pyrokinesis", "Electrokinesis", "PyrokineticStream",
                "NeuralOverload", "EntropicRecurrence", "TemporalDistortion", "Cryokinesis", "TelekineticPunch", "Implosion"
            };

            private bool Premeditated(Frame f)
            {
                return (bool)_api.HasStatus.Invoke(_api.StatusList.Invoke(f.Eval.AttackerEfk, null),
                    new object[] { "premeditation" });
            }

            private bool StartPsi(Frame f)
            {
                if (_attempted.Contains("Premeditation") || Premeditated(f) || !Can(f, "Premeditation")) return false;
                object psi = _api.PsiList.Invoke(f.Eval.AttackerEfk, null);
                foreach (string power in Powers)
                {
                    if ((bool)_api.Has.Invoke(psi, new object[] { _api.Skills[power].Capability }) && Can(f, power))
                        return Begin(f, "Premeditation", power);
                }
                return false;
            }

            private bool RecheckPower(Frame f, string name)
            {
                // The native Temporal Distortion predicate rolls a random preference
                // at two stacks. Roll once when choosing and recheck immunity separately.
                if (name == "TemporalDistortion") return !_api.Flag(f.Victim, 1048576, true) && Can(f, name, false);
                return Can(f, name);
            }

            private bool ValidStep(Frame f, string name)
            {
                if (_index > 0 && _steps[_index - 1] == "DirtyKick" &&
                    !_soldierApi._game.Companion.IsCharacterIncapacitated(f.Victim)) return false;
                if (name == "DirtyKick" && !CanKick(f)) return false;
                if (name == "RapidFire" && (Rounds(f) < 4 || f.Target.Distance > _config.RapidFireMaxDistance)) return false;
                if ((name == "Execute" || name == "PointShot" || name == "Snipe" || name == "AimedShot") &&
                    (Rounds(f) == 0 || _soldierApi.ReloadBeforeFollowUp(f.Decision))) return false;
                if (name == "Stealth") return CanHideForSnipe(f);
                if (name == "Premeditation")
                    return !Premeditated(f) && Can(f, name) && RecheckPower(f, _steps[1]);
                if (name == "MoveBehind" || name == "Sprint" || name == "CutThroat")
                {
                    if (!CanCut(f) || f.AP < Cost(f, "CutThroat")) return false;
                    bool behind = _api.Rear.InPosition(f.Eval, f.Target);
                    if (name == "CutThroat") return behind && Can(f, name);
                    if (behind || (bool)_api.Immobile.GetValue(_api.Status.Invoke(f.Plan.Character, null)) ||
                        !Can(f, "CutThroat", true, false)) return false;
                    if (name == "Sprint") return !_api.Rear.Reachable(f.Eval, f.Target, f.MP) && CanSprintBehind(f);
                    return true; // Move checks the route again when queuing the action.
                }
                if (_index == 0 && _steps.Length == 2 && name != "Snipe")
                {
                    if (f.Plan.Profile == WeaponProfile.Pistol && !PistolOpening(f)) return false;
                    if (name == "Flurry" && !CanSetUpDecapitate(f)) return false;
                    if (_steps[1] == "Execute" && Rounds(f) == 0) return false;
                    if (!CanFinish(f, name, _steps[1])) return false;
                }
                if (_api.Skills[name].Psi) return Premeditated(f) && RecheckPower(f, name);
                return Can(f, name);
            }
        }
    }
}
