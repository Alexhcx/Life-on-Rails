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
using HarmonyLib;
using UnderrailModFramework;

namespace AdvancedTatics
{
    public sealed class AdvancedTaticsModule : IUnderrailModule
    {
        public string Id { get { return "advancedTatics"; } }
        public string Name { get { return "Advanced Tactics"; } }
        public string Version { get { return "1.11.0"; } }
        public string Author { get { return "CustomMod"; } }
        public string Description { get { return "Improves combat movement for enemies and active companions. Manages soldier ammunition, attacks, combos and items."; } }

        private static SoldierApi _api;
        private static TacticsConfig _config;
        private static ModLogger _logger;
        private static bool _warned;

        // The game checks membership once while choosing a node and again when running it.
        // Restrict each grant to one AI step; never edit the serialized capability collections.
        [ThreadStatic] private static Decision _decision;

        internal sealed class Decision
        {
            internal object Tactic;
            private bool _evaluated;
            private SoldierApi.Plan _plan;
            internal SoldierApi.Shot? SelectedShot;
            internal SoldierApi.Supply? SupplyChoice;
            internal object GrenadeChoice;
            internal SoldierApi.AmmoState Ammo;
            internal Type ComboAction;
            internal AiTargetEvaluation Targets;

            internal SoldierApi.Plan GetPlan()
            {
                if (!_evaluated)
                {
                    _evaluated = true;
                    _plan = _api.BuildPlan(Tactic, _config);
                }
                return _plan;
            }
        }

        public void Initialize(ModContext context)
        {
            _logger = context.Logger;
            _warned = false;
            _config = context.LoadConfig(() => new TacticsConfig());
            if (_config.MinimumAbilitiesByLevel == null) _config.MinimumAbilitiesByLevel = new MinimumAbilities();
            _config.RapidFireMaxDistance = Math.Max(1, Math.Min(30, _config.RapidFireMaxDistance));
            _config.CombatBarkChancePercent = Math.Max(0, Math.Min(100, _config.CombatBarkChancePercent));
            _config.CombatBarkCooldownTurns = Math.Max(0, Math.Min(100, _config.CombatBarkCooldownTurns));
            string level = (_config.LogTacticalDecisions ?? "").Trim();
            _config.LogTacticalDecisions = level.Equals("Off", StringComparison.OrdinalIgnoreCase) ? "Off" :
                level.Equals("Detailed", StringComparison.OrdinalIgnoreCase) ? "Detailed" : "Essential";
            context.SaveConfig(_config);
            if (!_config.Enabled) return;
            if (!context.GameApi.IsInitialized || !context.GameApi.Ai.IsInitialized)
            {
                _logger.Error("The AI API is unavailable. No soldier tactics were changed.");
                return;
            }
            var api = new SoldierApi(context.GameApi);
            try { api.ResolveConsumables(); }
            catch (Exception ex) { _logger.Warn("Consumable priorities unavailable: " + ex.GetBaseException()); }
            try { api.ResolveSurvival(_logger); }
            catch (Exception ex) { _logger.Warn("Survival retreat unavailable: " + ex.GetBaseException()); }
            try { api.ResolveGrenades(); }
            catch (Exception ex) { _logger.Warn("Grenade priorities unavailable: " + ex.GetBaseException()); }
            if (_config.EnableCombos)
            {
                try { api.ResolveCombos(); }
                catch (Exception ex) { _logger.Warn("Combos unavailable: " + ex.GetBaseException()); }
            }
            Type patch = typeof(AdvancedTaticsModule);
            try { api.InstallSpacing(context.Harmony); }
            catch (Exception ex) { _logger.Warn("Enemy spacing unavailable: " + ex.GetBaseException()); }
            try
            {
                api.ResolveAmmo();
                context.Harmony.Patch(api.NormalAttack, prefix: new HarmonyMethod(patch, "AllowNormalAttack"));
            }
            catch (Exception ex) { _logger.Warn("Ammo management unavailable: " + ex.GetBaseException()); }
            context.Harmony.Patch(api.Step, prefix: new HarmonyMethod(patch, "StartStep"),
                finalizer: new HarmonyMethod(patch, "FinishStep"));
            if (_config.EnableAbilityDistribution)
                context.Harmony.Patch(api.HasCapability, postfix: new HarmonyMethod(patch, "CheckGrant"));
            context.Harmony.Patch(api.CreateSoldier, postfix: new HarmonyMethod(patch, "OnSoldierCreated"));
            _api = api;
            try { TacticalFeedback.Install(context, _config); }
            catch (Exception ex) { _logger.Warn("Companion feedback unavailable: " + ex.GetBaseException()); }
            _logger.Info("Combat tactics enabled. Rapid Fire maximum distance: " + _config.RapidFireMaxDistance);
        }

        public void Unload()
        {
            TacticalFeedback.Unload();
            _decision = null;
            _api = null;
        }

        private static bool StartStep(object __instance, out Decision __state, ref bool __result)
        {
            __state = _decision;
            _decision = null;
            try
            {
                if (_api == null) return true;
                if (_api.HandleRetreat(__instance, ref __result)) return false;
                if (_api.HandleSpacing(__instance))
                {
                    __result = false;
                    return false;
                }
                if (_api.IsSoldierStep(__instance)) _decision = new Decision { Tactic = __instance };
            }
            catch (Exception ex) { Warn(ex); }
            return true;
        }

        private static void FinishStep(Decision __state) { _decision = __state; }

        private static void OnTacticReset(object __instance)
        {
            try { if (_api != null) _api.CancelFollowerMove(__instance); }
            catch (Exception ex) { Warn(ex); }
        }

        private static bool CheckSpacingPath(object __instance)
        {
            return _api == null || _api.Spacing == null || _api.Spacing.AllowPath(__instance);
        }

        private static void LimitSpacingCost(object __instance, ref float __3)
        {
            if (_api != null && _api.Spacing != null) _api.Spacing.LimitCost(__instance, ref __3);
        }

        private static void CheckGrant(object __instance, Type __0, ref bool __result)
        {
            if (__result || _decision == null || _api == null || !_api.Supports(__0)) return;
            try
            {
                SoldierApi.Plan plan = _decision.GetPlan();
                if (plan != null && plan.AllowGrants && (plan.Grants(__instance, __0) ||
                    (_decision.ComboAction == __0 && _api.IsActionList(plan, __instance, __0)))) __result = true;
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void OnSoldierCreated(object __instance)
        {
            try
            {
                if (_api == null) return;
                if (!_api.InstallShotPriority(__instance, ChooseShot, ChooseAttack)) return;
                Func<Decision> current = () => _api == null ? null : _decision;
                if (_config.EnableCombos) _api.InstallCombos(__instance, current, _config, _logger);
                _api.InstallConsumables(__instance, current, _logger);
                _api.InstallGrenades(__instance, current, _logger);
                _api.InstallAmmo(__instance, current, _logger);
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static bool AllowNormalAttack(object __instance)
        {
            try { return _api == null || _api.CanFire(__instance); }
            catch (Exception ex) { Warn(ex); return true; }
        }

        private static bool ChooseAttack(object tactic, object node)
        {
            if (_api == null || _decision == null || _decision.Tactic != tactic) return false;
            try { return _api.CanUseAttack(_decision, node); }
            catch (Exception ex) { Warn(ex); return false; }
        }

        private static SoldierApi.Shot ChooseShot(object tactic, object rapid)
        {
            if (_api == null || _decision == null || _decision.Tactic != tactic) return SoldierApi.Shot.Vanilla;
            if (_decision.SelectedShot.HasValue) return _decision.SelectedShot.Value;
            _decision.SelectedShot = SoldierApi.Shot.Vanilla;
            try
            {
                _decision.SelectedShot = _api.SelectShot(_decision, rapid, _config, _logger);
            }
            catch (Exception ex) { Warn(ex); }
            return _decision.SelectedShot.Value;
        }

        private static void Warn(Exception ex)
        {
            if (_warned) return;
            _warned = true;
            _logger.Warn("Could not evaluate additional soldier actions; retaining native behavior. " + ex.GetBaseException());
        }
    }
}
