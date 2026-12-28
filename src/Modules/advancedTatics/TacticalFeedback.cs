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
using System.Collections.Generic;
using HarmonyLib;
using UnderrailModFramework;

namespace AdvancedTatics
{
    // Only observe decisions and native action starts. Never run an AI predicate,
    // queue an action or draw from the game's random number generator here.
    internal static class TacticalFeedback
    {
        private static UnderrailGameApi _game;
        private static TacticsConfig _config;
        private static ModLogger _log;
        private static CompanionActions _actions;
        private static WeakReference _owner;
        private static string _ownerId;
        private static Guid _target;
        private static bool _warned, _dog, _kill;
        private static int _turn, _nextBark;
        private static string _lastBark;
        private static readonly Random Random = new Random();
        private static readonly HashSet<string> Seen = new HashSet<string>();

        internal static void Install(ModContext context, TacticsConfig config)
        {
            Unload();
            if (config.LogTacticalDecisions == "Off" && (!config.EnableCombatBarks || config.CombatBarkChancePercent == 0))
                return;
            var game = context.GameApi;
            var actions = new CompanionActions(game.GameAssembly);
            Type hooks = typeof(TacticalFeedback);
            context.Harmony.Patch(game.Ai.CombatTurnStartMethod, prefix: new HarmonyMethod(hooks, "TurnStart"));
            context.Harmony.Patch(game.Ai.SelectTargetExecuteMethod, postfix: new HarmonyMethod(hooks, "TargetSelected"));
            context.Harmony.Patch(actions.Start, postfix: new HarmonyMethod(hooks, "ActionStarted"));
            context.Harmony.Patch(game.EndCombatMethod, prefix: new HarmonyMethod(hooks, "CombatEnded"));
            context.Harmony.Patch(game.Companion.LoadGameMethod, prefix: new HarmonyMethod(hooks, "Reset"));
            context.Harmony.Patch(game.Companion.ZoneExitMethod, prefix: new HarmonyMethod(hooks, "ZoneExit"));
            if (config.EnableCombatBarks && game.Xp.IsInitialized)
                context.Harmony.Patch(game.Xp.AspectDeathMethod, postfix: new HarmonyMethod(hooks, "Death"));
            _actions = actions;
            _log = context.Logger;
            _config = config;
            _warned = false;
            _game = game;
            game.Companion.CompanionRecalled += Recalled;
        }

        internal static void Unload()
        {
            if (_game != null) _game.Companion.CompanionRecalled -= Recalled;
            _game = null;
            _actions = null;
            Reset();
        }

        private static void ZoneExit(bool __0)
        {
            if (__0) Reset(); // In-zone saves also call this method with false.
        }

        private static void Reset()
        {
            _owner = null;
            _ownerId = null;
            _lastBark = null;
            _target = Guid.Empty;
            _turn = _nextBark = 0;
            _kill = false;
            Seen.Clear();
        }

        private static void Warn(Exception ex)
        {
            if (!_warned) _log.Warn("Could not display companion feedback: " + ex.GetBaseException());
            _warned = true;
        }

        private static object Follower()
        {
            if (_game == null || !_game.IsInCombat()) return null;
            var c = _game.Companion;
            object entity = c.GetActiveCompanionEntity();
            if (entity == null) return null;
            string id = c.GetActiveCompanionId();
            if (_owner == null || _owner.Target != entity || _ownerId != id)
            {
                Reset();
                _owner = new WeakReference(entity);
                _ownerId = id;
                _dog = string.Equals(id, "DogCompanion", StringComparison.OrdinalIgnoreCase);
                if (!_dog && !string.Equals(id, "gunslingerAlly", StringComparison.OrdinalIgnoreCase))
                {
                    _owner = null;
                    return null;
                }
            }
            object character = _game.GetCharacterFromAspect(c.GetAmcAspect(entity));
            if (character == null || _game.IsCharacterDead(character) || c.IsCharacterInVehicle(character) ||
                c.IsCharacterIncapacitated(character) || c.IsCharacterFeared(character)) return null;
            return entity;
        }

        private static bool Holding(object actor)
        {
            return _game.Companion.IsCompanionRecalled() || _game.IsCharacterPassive(_game.GetCharacterFromAspect(actor));
        }

        private static void Log(object actor, string message, bool essential)
        {
            if (_config.LogTacticalDecisions == "Off" || (!essential && _config.LogTacticalDecisions != "Detailed")) return;
            string name = _game.GetCharacterName(_game.GetCharacterFromAspect(actor));
            _game.PostCombatLog("[" + name + "] " + message, 159, 210, 237);
        }

        private static void Bark(object actor, string first, string second)
        {
            if (!_config.EnableCombatBarks || _turn < _nextBark || _config.CombatBarkChancePercent == 0 ||
                _game.Companion.IsCharacterInStealth(_game.GetCharacterFromAspect(actor)) ||
                _game.Companion.IsPlayerInStealth() || Random.Next(100) >= _config.CombatBarkChancePercent) return;
            string line = Random.Next(2) == 0 ? first : second;
            if (line == _lastBark) line = line == first ? second : first;
            if (!_game.SpeakOverhead(actor, line, false)) return;
            _lastBark = line;
            _nextBark = _turn + _config.CombatBarkCooldownTurns;
        }

        internal static void Plan(object actor, object target, string[] steps)
        {
            if (_game == null || _config.LogTacticalDecisions != "Detailed") return;
            string sequence = string.Join(" -> ", steps);
            Decision(actor, "Planned: " + System.Text.RegularExpressions.Regex.Replace(sequence,
                "([a-z])([A-Z])", "$1 $2") + ".", target: target);
        }

        internal static void Decision(object actor, string message, bool essential = false,
            string first = null, string second = null, object target = null, object other = null)
        {
            if (_game == null || actor == null) return;
            try
            {
                if (first == null && (_config.LogTacticalDecisions == "Off" ||
                    (!essential && _config.LogTacticalDecisions != "Detailed"))) return;
                if (!string.Equals(_game.GetCharacterFactionId(_game.GetCharacterFromAspect(actor)),
                    _game.PlayerFactionId, StringComparison.OrdinalIgnoreCase)) return;
                object entity = Follower();
                if (entity == null || actor != _game.Companion.GetAmcAspect(entity) || Holding(actor)) return;
                // Even an unnamed enemy's health, position or presence in a group
                // can disclose information unavailable to the player.
                if ((target != null && !_game.Ai.IsSharedTarget(entity, target)) ||
                    (other != null && !_game.Ai.IsSharedTarget(entity, other)) || !Seen.Add(message)) return;
                Log(actor, message, essential);
                if (first != null) Bark(actor, first, second);
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void TurnStart(object __instance)
        {
            try
            {
                object entity = Follower();
                if (entity == null || _game.Companion.GetAiAspect(entity) != __instance) return;
                Seen.Clear();
                _turn++;
                var c = _game.Companion;
                object actor = c.GetAmcAspect(entity);
                if (Holding(actor))
                {
                    _target = Guid.Empty;
                    if (!c.IsCompanionRecalled()) Log(actor, "Holding fire: passive mode.", false);
                    return;
                }
                if (!_dog && _config.EnableCombatBarks)
                {
                    float hp, max;
                    c.GetHealth(_game.GetCharacterFromAspect(c.GetAmcAspect(c.GetPlayerEntity())), out hp, out max);
                    if (hp > 0 && hp <= max * 0.25f) Bark(actor, "Stay with me!", "Get to cover!");
                }
                Target(entity, actor);
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void TargetSelected(object __instance)
        {
            try
            {
                object entity = Follower();
                if (entity == null || _game.Ai.GetAttackerGuidFromNode(__instance) != _game.Ai.GetEntityGuid(entity)) return;
                object actor = _game.Companion.GetAmcAspect(entity);
                if (!Holding(actor)) Target(entity, actor);
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void Target(object entity, object actor)
        {
            object target = _game.Ai.GetVisiblePrimaryTarget(entity);
            if (target == null) { _target = Guid.Empty; return; }
            object character = _game.GetCharacterFromAspect(target);
            Guid id = _game.GetCharacterGuid(character);
            if (id == Guid.Empty || id == _target) return;
            _target = id;
            if (!Seen.Add("target:" + id)) return;
            Log(actor, "Targeting " + _game.GetCharacterName(character) + ".", true);
            if (_dog) Bark(actor, "*growls*", "*barks!*");
        }

        // dvv.v has already run the native start check. 0/3/4 are pending,
        // interrupted or failed. Starting an attack says nothing about a hit.
        private static void ActionStarted(object __instance)
        {
            try
            {
                if (_game == null || !_actions.IsFollowerAttackOrUse(__instance, _game.Companion)) return;
                int state = _actions.State(__instance);
                if (state != 1 && state != 2) return;
                object entity = Follower();
                if (entity == null) return;
                object actor = _game.Companion.GetAmcAspect(entity);
                if (Holding(actor)) return;
                Target(entity, actor);
                string action = _actions.Describe(__instance, _game.Companion);
                if (action == null || !Seen.Add("started:" + action)) return;
                bool item = action == "Adrenaline Shot" || action == "Health Hypo" || action == "Healing Salve" ||
                    action == "Psi Booster" || action == "Spirit Potion";
                Log(actor, (state == 1 ? "Started: " : "Completed: ") + action + ".", item);
                if (_dog) return;
                if (action == "Reloading") Bark(actor, "Reloading!", "Cover me!");
                if (action == "Throwing a grenade") Bark(actor, "Fire in the hole!", "Grenade!");
                if (action == "Adrenaline Shot") Bark(actor, "Let's finish this!", "Here we go!");
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void Recalled(object entity)
        {
            if (entity == null || Follower() != entity) return;
            _target = Guid.Empty;
            if (!Seen.Add("recall")) return;
            object actor = _game.Companion.GetAmcAspect(entity);
            if (_dog) Bark(actor, "*whines*", "*yips*");
            else Bark(actor, "Falling back!", "On my way!");
        }

        private static void Death(object __instance, object __0)
        {
            try
            {
                object entity = Follower();
                if (entity == null || __0 == null) return;
                object actor = _game.Companion.GetAmcAspect(entity);
                Guid source;
                string faction;
                bool copy;
                if (Holding(actor) || !_game.Xp.ReadAttackSource(__0, out source, out faction, out copy) ||
                    source == Guid.Empty || copy || source != _game.GetCharacterGuid(_game.GetCharacterFromAspect(actor)) ||
                    !_game.IsCharacterDead(_game.GetCharacterFromAspect(__instance)) ||
                    !_game.Ai.IsSharedTarget(entity, __instance) ||
                    !_game.Ai.IsCharacterAspectHostileToPlayer(__instance)) return;
                _kill = true;
                if (!_dog && Seen.Add("kill")) Bark(actor, "Target down.", "Got one!");
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void CombatEnded()
        {
            try
            {
                if (!_kill || !_dog) return;
                object entity = Follower();
                if (entity == null || !_kill) return;
                object actor = _game.Companion.GetAmcAspect(entity);
                if (!Holding(actor)) Bark(actor, "*wags tail*", "*pants happily*");
            }
            catch (Exception ex) { Warn(ex); }
            finally { Reset(); }
        }
    }
}
