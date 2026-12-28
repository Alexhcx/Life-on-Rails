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
using System.Globalization;
using HarmonyLib;
using UnderrailModFramework;

namespace DogCompanion
{
    public sealed class DogCompanionModule : IUnderrailModule
    {
        private const string CompanionId = "DogCompanion";
        public string Id { get { return CompanionId; } }
        public string Name { get { return "Dog Companion"; } }
        public string Version { get { return "1.12.0"; } }
        public string Author { get { return "CustomMod"; } }
        public string Description
        {
            get { return "Adds a recruitable dog companion outside the player's quarters in SGS Level 5 using Underrail's Heavy Duty companion AI, with level scaling, native command dialogue, and revival at any doctor."; }
        }

        // Fixed deterministic GUID so the dog entity is uniquely identifiable across zones and saves
        private static readonly Guid DogEntityGuid = new Guid("7c2f4e1a-9b3d-4c8e-a1f2-6d5e8b0c3a41");

        private const string StartingZoneName = "StationAlpha-Level5";
        private const string GauntletReceptionZoneName = "cc13";
        private static readonly string[] StartingWaypoints =
        {
            "global:ezra:outside",
            "ezra_unlock",
            "player_openDoor",
            "start"
        };

        // Save-persistent keys stored in Underrail's global PropertyCollection (cyt::r())
        private const string KeyRecruited = "mod_dog_recruited";
        private const string KeyFollowing = "mod_dog_following";
        private const string KeyPassive = "mod_dog_passive";
        private const string KeyDowned = "mod_dog_downed";
        private const string KeyWaitZone = "mod_dog_wait_zone";
        private const string KeyWaitOrder = "mod_dog_wait_order";
        private const string KeyWaitArea = "mod_dog_wait_area";
        private const string KeyWaitX = "mod_dog_wait_x";
        private const string KeyWaitY = "mod_dog_wait_y";
        private const string KeyWaitZ = "mod_dog_wait_z";
        private const string KeyHpRatio = "mod_dog_hp_ratio";
        private const string KeyDogPack = "mod_dog_pack";

        // Faction IDs
        private const string SgsDogsFactionId = "southGateStation_dogs";

        // AI property keys (from Underrail's ddq and eqf)
        private const string AiPropFollowTarget = "FollowTargetRegCategory";
        private const string AiPropFollowDistance = "FollowDistance";
        private const string AiPropDogForceStand = "DogForceStand";
        private const string AiPropDogState = "DogState";

        // eqf (RathoundBehavior) priorities: Standing/Sitting = 0.60, NoiseBackup = 0.65, CombatNearEnemies = 1.00, InitDialog = 3.00
        private const float FollowTargetPriority = 0.85f;
        // Margin = 1.2f with FollowDistance = 2.5f -> starts at 3.7 tiles and walks continuously to 1.3 tiles (multi-tile stride)
        private const float FollowTargetMargin = 1.2f;

        private static ModContext _context;
        private static DogCompanionConfig _config;
        private static CompanionStatsSnapshot _blueprintBaseline;

        // Cached runtime state for level and stealth synchronization and combat survival
        private static object _activeDogAi;
        private static object _activeDogEfk;
        private static bool _dogFollowing;
        private static bool? _lastSyncedPlayerStealth;
        private static bool _dogPanickedThisCombat;
        private static bool _dogRetreatActive;
        private static bool _retreatMoveIssuedThisTurn;

        // Cached Gauntlet reception (cc13) position when leaving cc13 into the Gauntlet
        private static bool _hasLastGauntletReceptionPos;
        private static string _lastGauntletReceptionArea;
        private static float _lastGauntletReceptionX;
        private static float _lastGauntletReceptionY;
        private static float _lastGauntletReceptionZ;

        // Cached active doctor conversation state for live ad7::a response injection
        private static bool _activeDoctorOfferHeal;
        private static bool _activeDoctorDogDowned;
        private static bool _activeDoctorHasServiceHubs;
        private static readonly HashSet<object> _injectedDoctorReplyNodes = new HashSet<object>();
        private static readonly HashSet<object> _injectedDoctorHubNodes = new HashSet<object>();

        // Persistent loot pack container state
        private static readonly object DogPackOwnerToken = new object();
        private static object _activeDogPackDcw;
        private static object _lastSpawnedDogEfk;
        private static Guid _lastSpawnedDogCharGuid;
        private static DateTime _lastPackOverweightLogUtc = DateTime.MinValue;

        private const float RetreatStayDistanceTiles = 2.2f;

        public void Initialize(ModContext context)
        {
            _context = context;
            _config = context.LoadConfig(DogCompanionConfig.CreateDefault);
            _config.EnsureNestedDefaults();

            if (_config.FollowDistance < 1.0f) _config.FollowDistance = 1.0f;

            // Re-save config so existing config.json files automatically get newly added stat fields
            context.SaveConfig(_config);

            UnderrailGameApi api = context.GameApi;
            if (api == null || !api.IsInitialized || api.Companion == null || !api.Companion.IsInitialized)
            {
                context.Logger.Error("UnderrailCompanionApi is not ready; DogCompanion patches were not applied.");
                return;
            }

            UnderrailCompanionApi comp = api.Companion;

            context.Harmony.Patch(
                comp.ZoneEnterMethod,
                postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnZoneEnterPostfix"));

            context.Harmony.Patch(
                comp.LoadGameMethod,
                postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnLoadGamePostfix"));

            context.Harmony.Patch(
                comp.ZoneExitMethod,
                prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnZoneExitPrefix"));

            context.Harmony.Patch(
                comp.AiCreateBehaviorMethod,
                postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnAiCreateBehaviorPostfix"));

            if (comp.AiUpdateTickMethod != null)
            {
                context.Harmony.Patch(
                    comp.AiUpdateTickMethod,
                    postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnAiUpdateTickPostfix"));
            }

            if (comp.HasCombatRetreatApi && comp.AiCombatUpdateMethod != null)
            {
                context.Harmony.Patch(
                    comp.AiCombatUpdateMethod,
                    prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnAiCombatUpdatePrefix"));
            }

            if (comp.HasHotkeyApi && comp.PlayfieldKeyDownMethod != null)
            {
                context.Harmony.Patch(
                    comp.PlayfieldKeyDownMethod,
                    postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnPlayfieldKeyDownPostfix"));
            }

            if (comp.HasFearApi && api.Xp != null && api.Xp.TakeDamageMethod != null)
            {
                context.Harmony.Patch(
                    api.Xp.TakeDamageMethod,
                    postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnTakeDamagePostfix"));
            }

            if (api.StartCombatMethod != null)
            {
                context.Harmony.Patch(
                    api.StartCombatMethod,
                    prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnStartCombatPrefix"));
            }

            if (api.EndCombatMethod != null)
            {
                context.Harmony.Patch(
                    api.EndCombatMethod,
                    postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnCombatStateResetPostfix"));
            }

            if (comp.HasVehicleApi)
            {
                if (comp.MountVehicleMethod != null)
                {
                    context.Harmony.Patch(
                        comp.MountVehicleMethod,
                        postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnMountVehiclePostfix"));
                }
                if (comp.DisembarkVehicleMethod != null)
                {
                    context.Harmony.Patch(
                        comp.DisembarkVehicleMethod,
                        postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnDisembarkVehiclePostfix"));
                }
                if (comp.DismountDreadnoughtMethod != null)
                {
                    context.Harmony.Patch(
                        comp.DismountDreadnoughtMethod,
                        postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnDisembarkVehiclePostfix"));
                }
            }

            if (comp.DogSitOrBarkCondMethod != null)
            {
                context.Harmony.Patch(
                    comp.DogSitOrBarkCondMethod,
                    prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnDogSitOrBarkCondPrefix"));
            }

            if (comp.DogStandOrScratchCondMethod != null)
            {
                context.Harmony.Patch(
                    comp.DogStandOrScratchCondMethod,
                    prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnDogStandOrScratchCondPrefix"));
            }

            if (comp.FollowTargetStartActionMethod != null)
            {
                context.Harmony.Patch(
                    comp.FollowTargetStartActionMethod,
                    postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnFollowTargetStartActionPostfix"));
            }

            context.Harmony.Patch(
                api.CharacterDieMethod,
                postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnCharacterDiePostfix"));

            if (comp.PlayerDeathEventHandlerMethod != null)
            {
                context.Harmony.Patch(
                    comp.PlayerDeathEventHandlerMethod,
                    prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnPlayerDeathEventHandlerPrefix"));
            }

            if (comp.RecalcHealthMethod != null)
            {
                context.Harmony.Patch(
                    comp.RecalcHealthMethod,
                    prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnRecalcHealthPrefix"));
            }

            context.Harmony.Patch(
                comp.StartDialogByNameMethod,
                prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnStartDialogByNamePrefix"));

            context.Harmony.Patch(
                comp.StartDialogByModelMethod,
                prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnStartDialogByModelPrefix"));

            context.Harmony.Patch(
                comp.DialogExecuteActionsMethod,
                postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnDialogActionPostfix"));

            if (comp.DialogNodeGetResponsesMethod != null)
            {
                context.Harmony.Patch(
                    comp.DialogNodeGetResponsesMethod,
                    prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnDialogNodeGetResponsesPrefix"));
            }

            if (comp.HasContainerPackApi && comp.ItemTransferMethod != null)
            {
                context.Harmony.Patch(
                    comp.ItemTransferMethod,
                    prefix: new HarmonyMethod(typeof(DogCompanionModule), "OnItemTransferPrefix"),
                    postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnItemTransferPostfix"));
            }

            if (comp.GenerateDeathLootMethod != null)
            {
                context.Harmony.Patch(
                    comp.GenerateDeathLootMethod,
                    postfix: new HarmonyMethod(typeof(DogCompanionModule), "OnGenerateDeathLootPostfix"));
            }

            comp.RegisterCompanionController(Id, OnDismissedForAnotherCompanion, delegate
            {
                if (!_dogFollowing || comp.GetGlobalBool(KeyDowned)) return null;
                return comp.GetEntityFromAi(_activeDogAi);
            });
            comp.RegisterCompanionStatus(Id, delegate
            {
                if (_activeDogAi == null || _dogFollowing || !comp.GetGlobalBool(KeyRecruited) ||
                    comp.GetGlobalBool(KeyDowned)) return null;
                // Dismissal also saves coordinates at home. Older saves have no
                // order flag, so only infer waiting away from the home zone.
                string zone = comp.GetGlobalString(KeyWaitZone);
                bool away = !string.IsNullOrEmpty(zone) && !string.Equals(zone, StartingZoneName, StringComparison.OrdinalIgnoreCase);
                return comp.GetGlobalBool(KeyWaitOrder, away) ? comp.GetEntityFromAi(_activeDogAi) : null;
            }, () => _dogRetreatActive);

            context.Logger.Info(string.Format(
                "Patches applied! DogName='{0}', Blueprint='{1}', FollowDistance={2:0.0}, ScaleWithPlayerLevel={3}, BaseLevel={4}, BaseHealth={5}, MatchPlayerStealth={6}, PanicMode={7} (<={8}% HP, {9}t), RetreatHotkey='{10}', Pack={11} (MaxWeight={12:0.0})",
                _config.DogName, _config.BlueprintPath, _config.FollowDistance, _config.ScaleWithPlayerLevel, _config.BaseLevel, _config.BaseHealth,
                _config.MatchPlayerStealth, _config.EnablePanicMode, _config.PanicHealthPercent, _config.PanicFearDurationTurns, _config.RetreatHotkey,
                _config.EnableDogPack && comp.HasContainerPackApi, _config.MaxCarryWeight));
        }

        public void Unload()
        {
            if (_context != null && _context.GameApi != null && _context.GameApi.Companion != null)
            {
                _context.GameApi.Companion.UnregisterCompanionController(Id);
            }
            if (_context != null && _context.Harmony != null)
            {
                _context.Harmony.UnpatchAll(_context.Harmony.Id);
            }
        }

        // --- Zone Lifecycle Hooks ---

        private static void OnZoneExitPrefix(bool __0)
        {
            if (_context == null || _config == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;

                object zone = comp.GetCurrentZone();
                if (zone == null) return;

                string currentZoneName = comp.GetCurrentZoneName();
                List<object> dogs = comp.FindEntitiesByGuid(zone, DogEntityGuid);

                // Cache reception position when leaving the Core City Gauntlet building (cc13)
                // so if the next zone is a Gauntlet competition map, the dog waits right in the reception.
                if (__0 && string.Equals(currentZoneName, GauntletReceptionZoneName, StringComparison.OrdinalIgnoreCase))
                {
                    object anchor = dogs.Count > 0 ? dogs[0] : comp.GetPlayerEntity();
                    object anchorArea = comp.GetEntityArea(anchor);
                    object anchorPos = comp.GetEntityPosition(anchor);
                    if (anchorArea != null && anchorPos != null)
                    {
                        float rx, ry, rz;
                        comp.ReadVector3(anchorPos, out rx, out ry, out rz);
                        _lastGauntletReceptionArea = comp.GetEntityName(anchorArea);
                        _lastGauntletReceptionX = rx;
                        _lastGauntletReceptionY = ry;
                        _lastGauntletReceptionZ = rz;
                        _hasLastGauntletReceptionPos = true;
                    }
                }

                if (dogs.Count == 0) return;

                bool recruited = comp.GetGlobalBool(KeyRecruited, false);
                bool following = comp.GetGlobalBool(KeyFollowing, false);
                bool downed = comp.GetGlobalBool(KeyDowned, false);

                for (int i = 0; i < dogs.Count; i++)
                {
                    object dog = dogs[i];
                    if (i == 0 && !downed)
                    {
                        object amc = comp.GetAmcAspect(dog);
                        object efk = api.GetCharacterFromAspect(amc);
                        if (efk != null && !api.IsCharacterDead(efk))
                        {
                            float curHp, maxHp;
                            comp.GetHealth(efk, out curHp, out maxHp);
                            if (maxHp > 0f)
                            {
                                comp.SetGlobalFloat(KeyHpRatio, curHp / maxHp);
                            }

                            if (recruited && !following)
                            {
                                SaveWaitPosition(comp, dog);
                            }
                        }
                    }

                    // d6f::arr(true) is called when actually leaving the zone;
                    // d6f::arr(false) is called during Save/Autosave/Quicksave while staying in the zone.
                    if (__0)
                    {
                        comp.DespawnEntity(dog);
                        _activeDogAi = null;
                        _activeDogEfk = null;
                        _lastSyncedPlayerStealth = null;
                    }
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnZoneExitPrefix.", ex);
            }
        }

        private static void OnZoneEnterPostfix()
        {
            EnsureDogForCurrentZone("ZoneEnter");
        }

        private static void OnLoadGamePostfix()
        {
            OnCombatStateResetPostfix();
            _activeDogPackDcw = null;
            _activeDogAi = null;
            _activeDogEfk = null;
            _lastSyncedPlayerStealth = null;
            EnsureDogForCurrentZone("LoadGame");
        }

        private static void EnsureDogForCurrentZone(string trigger)
        {
            if (_context == null || _config == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;

                object zone = comp.GetCurrentZone();
                string zoneName = comp.GetCurrentZoneName();
                if (zone == null || string.IsNullOrEmpty(zoneName)) return;

                // Remove any stale dog instances (e.g., from mid-zone quicksave reload) before placing cleanly
                List<object> existing = comp.FindEntitiesByGuid(zone, DogEntityGuid);
                float savedHpFromExisting = -1f;
                for (int i = 0; i < existing.Count; i++)
                {
                    if (i == 0)
                    {
                        object amc = comp.GetAmcAspect(existing[i]);
                        object efk = api.GetCharacterFromAspect(amc);
                        if (efk != null && !api.IsCharacterDead(efk))
                        {
                            float curHp, maxHp;
                            comp.GetHealth(efk, out curHp, out maxHp);
                            if (maxHp > 0f) savedHpFromExisting = curHp / maxHp;
                        }
                    }
                    comp.DespawnEntity(existing[i]);
                }

                bool recruited = comp.GetGlobalBool(KeyRecruited, false);
                bool following = comp.GetGlobalBool(KeyFollowing, false);
                bool downed = comp.GetGlobalBool(KeyDowned, false);

                // Enforce single-active-companion invariant across saves
                if (recruited && following && !downed)
                {
                    string activeId = comp.GetActiveCompanionId();
                    if (!string.IsNullOrEmpty(activeId) && !string.Equals(activeId, CompanionId, StringComparison.OrdinalIgnoreCase))
                    {
                        following = false;
                        comp.SetGlobalBool(KeyFollowing, false);
                        comp.SetGlobalBool(KeyWaitOrder, false);
                        _dogFollowing = false;
                        comp.SetGlobalString(KeyWaitZone, StartingZoneName);
                        comp.SetGlobalString(KeyWaitArea, string.Empty);
                        comp.SetGlobalFloat(KeyWaitX, -1f);
                        comp.SetGlobalFloat(KeyWaitY, -1f);
                        _context.Logger.Info(string.Format(
                            "Companion '{0}' is currently active; keeping '{1}' stationed at {2}.",
                            activeId, _config.DogName, StartingZoneName));
                    }
                    else if (string.IsNullOrEmpty(activeId))
                    {
                        comp.SetGlobalString(UnderrailCompanionApi.ActiveCompanionPropertyKey, CompanionId);
                    }
                }

                _context.Logger.Info(string.Format(
                    "Zone ready ({0}): zone='{1}', recruited={2}, following={3}, downed={4}",
                    trigger, zoneName, recruited, following, downed));

                if (downed)
                {
                    _context.Logger.Info("Dog is downed; waiting for player to revive him at a doctor.");
                    return;
                }

                // Prevent the dog from entering the Core City Gauntlet competition;
                // switch him to Waiting mode at the Gauntlet building reception (cc13).
                if (IsGauntletCompetitionZone(zoneName))
                {
                    _activeDogAi = null;
                    _activeDogEfk = null;
                    _lastSyncedPlayerStealth = null;
                    if (recruited && following)
                    {
                        comp.SetGlobalBool(KeyFollowing, false);
                        comp.SetGlobalBool(KeyWaitOrder, true);
                        comp.ClearActiveCompanionIf(CompanionId);
                        _dogFollowing = false;
                        comp.SetGlobalString(KeyWaitZone, GauntletReceptionZoneName);
                        if (_hasLastGauntletReceptionPos && !string.IsNullOrEmpty(_lastGauntletReceptionArea))
                        {
                            comp.SetGlobalString(KeyWaitArea, _lastGauntletReceptionArea);
                            comp.SetGlobalFloat(KeyWaitX, _lastGauntletReceptionX);
                            comp.SetGlobalFloat(KeyWaitY, _lastGauntletReceptionY);
                            comp.SetGlobalFloat(KeyWaitZ, _lastGauntletReceptionZ);
                        }
                        else
                        {
                            comp.SetGlobalString(KeyWaitArea, string.Empty);
                            comp.SetGlobalFloat(KeyWaitX, -1f);
                            comp.SetGlobalFloat(KeyWaitY, -1f);
                            comp.SetGlobalFloat(KeyWaitZ, 0f);
                        }

                        _context.Logger.Info(string.Format(
                            "Entered Gauntlet competition zone '{0}'; switched '{1}' to Waiting mode at Gauntlet reception ({2}).",
                            zoneName, _config.DogName, GauntletReceptionZoneName));

                        if (_config.ShowCombatLogMessages)
                        {
                            api.PostCombatLog(
                                string.Format("{0} cannot enter the Gauntlet and is waiting for you at the Gauntlet reception.", _config.DogName),
                                220, 210, 150);
                        }
                    }
                    else
                    {
                        _context.Logger.Info("Gauntlet competition zone '" + zoneName + "': dog will not spawn inside the Gauntlet.");
                    }
                    return;
                }

                float hpRatio = _config.HealOnZoneTransition
                    ? 1.0f
                    : (savedHpFromExisting > 0f ? savedHpFromExisting : comp.GetGlobalFloat(KeyHpRatio, 1.0f));
                if (hpRatio <= 0f || hpRatio > 1f) hpRatio = 1.0f;

                if (!recruited)
                {
                    if (string.Equals(zoneName, StartingZoneName, StringComparison.OrdinalIgnoreCase))
                    {
                        object wpArea, wpPos;
                        string spotReason;
                        if (FindStartingRoomSpot(comp, zone, out wpArea, out wpPos, out spotReason))
                        {
                            object spawned = SpawnAndConfigureDog(api, comp, wpArea, wpPos, false, false, false, 1.0f);
                            if (spawned != null)
                            {
                                float sx, sy, sz;
                                comp.ReadVector3(comp.GetEntityPosition(spawned), out sx, out sy, out sz);
                                _context.Logger.Info(string.Format(
                                    "Spawned unrecruited stray dog in {0} via {1} at ({2:0.0}, {3:0.0}).",
                                    zoneName, spotReason, sx, sy));
                            }
                        }
                        else
                        {
                            List<string> wps = comp.ListWaypointNames(zone);
                            _context.Logger.Warn("Could not find starting spot in " + zoneName + ". Waypoints: " + string.Join(", ", wps.ToArray()));
                        }
                    }
                    return;
                }

                bool passive = comp.GetGlobalBool(KeyPassive, false);

                if (following)
                {
                    if (comp.IsPlayerInVehicle())
                    {
                        _activeDogAi = null;
                        _activeDogEfk = null;
                        _dogFollowing = true;
                        _lastSyncedPlayerStealth = null;
                        _context.Logger.Info(string.Format(
                            "Player is riding a vehicle in '{0}'; keeping '{1}' despawned until disembark.",
                            zoneName, _config.DogName));
                        return;
                    }

                    object player = comp.GetPlayerEntity();
                    object playerArea = comp.GetEntityArea(player);
                    object playerPos = comp.GetEntityPosition(player);
                    if (playerArea != null && playerPos != null)
                    {
                        SpawnAndConfigureDog(api, comp, playerArea, playerPos, true, true, passive, hpRatio);
                        _context.Logger.Info("Spawned following companion '" + _config.DogName + "' next to player in " + zoneName + ".");
                    }
                }
                else
                {
                    string waitZone = comp.GetGlobalString(KeyWaitZone, StartingZoneName);
                    if (string.Equals(zoneName, waitZone, StringComparison.OrdinalIgnoreCase))
                    {
                        object targetArea = comp.FindAreaByName(zone, comp.GetGlobalString(KeyWaitArea, null));
                        object targetPos = null;
                        if (targetArea != null)
                        {
                            float wx = comp.GetGlobalFloat(KeyWaitX, -1f);
                            float wy = comp.GetGlobalFloat(KeyWaitY, -1f);
                            float wz = comp.GetGlobalFloat(KeyWaitZ, 0f);
                            if (wx >= 0f && wy >= 0f)
                            {
                                targetPos = comp.CreateVector3(wx, wy, wz);
                            }
                        }

                        if (targetArea == null || targetPos == null)
                        {
                            string spotReason;
                            if (!FindStartingRoomSpot(comp, zone, out targetArea, out targetPos, out spotReason))
                            {
                                object player = comp.GetPlayerEntity();
                                targetArea = comp.GetEntityArea(player);
                                targetPos = comp.GetEntityPosition(player);
                            }
                        }

                        if (targetArea != null && targetPos != null)
                        {
                            SpawnAndConfigureDog(api, comp, targetArea, targetPos, true, false, passive, hpRatio);
                            _context.Logger.Info("Spawned waiting companion '" + _config.DogName + "' in " + zoneName + ".");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in EnsureDogForCurrentZone (" + trigger + ").", ex);
            }
        }

        private static bool FindStartingRoomSpot(UnderrailCompanionApi comp, object zone, out object area, out object pos, out string reason)
        {
            // 1. Try explicit outside-quarters waypoints first
            for (int i = 0; i < StartingWaypoints.Length - 1; i++)
            {
                if (comp.FindWaypoint(zone, StartingWaypoints[i], out area, out pos))
                {
                    reason = "waypoint '" + StartingWaypoints[i] + "'";
                    return true;
                }
            }

            // 2. Locate the 'start' waypoint (inside player's quarters) and step 2.2 tiles past the nearest door into the hallway
            object startArea, startPos;
            if (comp.FindWaypoint(zone, "start", out startArea, out startPos))
            {
                object doorPos = comp.FindNearestDoorPosition(startArea, startPos, 14f);
                if (doorPos != null)
                {
                    float sx, sy, sz, dx, dy, dz;
                    comp.ReadVector3(startPos, out sx, out sy, out sz);
                    comp.ReadVector3(doorPos, out dx, out dy, out dz);
                    float vx = dx - sx;
                    float vy = dy - sy;
                    float len = (float)Math.Sqrt(vx * vx + vy * vy);
                    if (len > 0.1f)
                    {
                        float outX = dx + (vx / len) * 2.2f;
                        float outY = dy + (vy / len) * 2.2f;
                        area = startArea;
                        pos = comp.CreateVector3(outX, outY, dz);
                        reason = "outside nearest door from 'start'";
                        return true;
                    }
                }

                area = startArea;
                pos = startPos;
                reason = "waypoint 'start'";
                return true;
            }

            // 3. Final fallback: spawn near the player in the starting zone
            object player = comp.GetPlayerEntity();
            area = comp.GetEntityArea(player);
            pos = comp.GetEntityPosition(player);
            reason = "player position fallback";
            return area != null && pos != null;
        }

        private static object SpawnAndConfigureDog(
            UnderrailGameApi api,
            UnderrailCompanionApi comp,
            object area,
            object desiredPos,
            bool recruited,
            bool following,
            bool passive,
            float hpRatio)
        {
            object dog = comp.InstantiateBlueprint(_config.BlueprintPath, DogEntityGuid);
            if (dog == null)
            {
                _context.Logger.Error("Failed to instantiate dog blueprint '" + _config.BlueprintPath + "'.");
                return null;
            }

            // The vanilla dog blueprint reapplies its definition on area activation.
            // Keep the companion's stats and stripped inventory on this instance.
            if (api.HumanCompanion.IsInitialized) api.HumanCompanion.RemoveBlueprintOverrides(dog);

            string displayName = recruited ? _config.DogName : _config.UnrecruitedName;
            comp.SetEntityName(dog, displayName);

            object amc = comp.GetAmcAspect(dog);
            object efk = api.GetCharacterFromAspect(amc);
            if (efk != null)
            {
                // Capture pristine vanilla blueprint stats once before applying custom base stats/scaling
                if (_blueprintBaseline == null)
                {
                    _blueprintBaseline = comp.CaptureBaseStatsSnapshot(efk);
                }

                comp.SetCharacterName(efk, displayName);
                if (recruited)
                {
                    comp.SetCharacterFaction(efk, api.PlayerFactionId, 0);
                    comp.SetCharacterPersonalRelation(efk, api.PlayerFactionId, 3);
                    comp.SetCharacterFlag(efk, UnderrailGameApi.VanillaIgnorePlayerFriendlyFireFlag, true);
                }
                else
                {
                    comp.SetCharacterFaction(efk, SgsDogsFactionId, 0);
                    comp.SetCharacterPersonalRelation(efk, api.PlayerFactionId, 3);
                    comp.SetCharacterFlag(efk, UnderrailGameApi.VanillaIgnorePlayerFriendlyFireFlag, true);
                }
                comp.SetCompanionPassive(dog, efk, !recruited || passive);

                _activeDogEfk = efk;
                _lastSpawnedDogEfk = efk;
                _lastSpawnedDogCharGuid = comp.GetCharacterGuid(efk);

                // Strip any vanilla enemy dog blueprint loot (e.g. Dog Leather, Raw Meat) so our companion
                // never drops creature farm loot; only items from his own pack will drop if he dies.
                object dogVanillaInv = comp.GetCharacterInventory(efk);
                int strippedItems = comp.ClearInventory(dogVanillaInv);
                if (strippedItems > 0)
                {
                    _context.Logger.Info(string.Format(
                        "Stripped {0} vanilla blueprint loot item(s) from companion '{1}'.",
                        strippedItems, displayName));
                }

                int targetLevel = ComputeTargetDogLevel(comp);
                comp.ApplyCompanionStats(efk, _blueprintBaseline, BuildStatsSpec(), targetLevel, hpRatio);
                if (recruited && _config.MatchPlayerStealth)
                {
                    comp.EnsureStealthAbility(efk);
                }

                string abSummary, skSummary;
                float curHp, maxHp;
                comp.GetHealth(efk, out curHp, out maxHp);
                comp.GetCharacterStatsSummary(efk, out abSummary, out skSummary);
                _context.Logger.Info(string.Format(
                    "Configured '{0}': Level={1}, HP={2:0}/{3:0} | {4} | {5}",
                    displayName, targetLevel, curHp, maxHp, abSummary, skSummary));
            }

            comp.AttachDialogAspect(dog, DogCompanionDialogBuilder.DogDialogModelName, DogCompanionDialogBuilder.DogActorId);
            comp.EnsureSpeechAspect(dog);

            // Configure AI follow properties before adding to area (so bm6::mx / bm6::h reads them cleanly)
            ApplyAiFollowProperties(comp, dog, recruited && following);

            comp.PlaceEntityInArea(area, dog, desiredPos);

            // Ensure FollowTarget node is present on the created AI behavior tree
            object bm6 = comp.GetAiAspect(dog);
            if (bm6 != null)
            {
                comp.InjectFollowTargetBehavior(bm6, FollowTargetPriority, FollowTargetMargin, true);
            }

            _activeDogAi = bm6;
            _dogFollowing = recruited && following;
            _lastSyncedPlayerStealth = null;
            _dogPanickedThisCombat = false;
            _dogRetreatActive = false;
            _retreatMoveIssuedThisTurn = false;

            return dog;
        }

        private static void ApplyAiFollowProperties(UnderrailCompanionApi comp, object dog, bool shouldFollow)
        {
            object bm6 = comp.GetAiAspect(dog);
            if (bm6 == null) return;
            object props = comp.GetAiProperties(bm6);
            if (props == null) return;

            bool inWorld = comp.GetEntityArea(dog) != null;
            if (shouldFollow)
            {
                comp.SetProperty(props, AiPropFollowTarget, "player");
                comp.SetProperty(props, AiPropFollowDistance, _config.FollowDistance);
                comp.SetProperty(props, AiPropDogForceStand, true);
                comp.SetProperty(props, AiPropDogState, "stand");
                comp.SetDogSittingPose(dog, false, inWorld);
            }
            else
            {
                comp.RemoveProperty(props, AiPropFollowTarget);
                comp.RemoveProperty(props, AiPropDogForceStand);
                comp.SetProperty(props, AiPropDogState, "sit");
                comp.SetDogSittingPose(dog, true, inWorld);
            }
        }

        private static void SaveWaitPosition(UnderrailCompanionApi comp, object dog)
        {
            string zoneName = comp.GetCurrentZoneName();
            object area = comp.GetEntityArea(dog);
            object pos = comp.GetEntityPosition(dog);
            if (!string.IsNullOrEmpty(zoneName))
            {
                comp.SetGlobalString(KeyWaitZone, zoneName);
            }
            if (area != null)
            {
                comp.SetGlobalString(KeyWaitArea, comp.GetEntityName(area));
            }
            if (pos != null)
            {
                float x, y, z;
                comp.ReadVector3(pos, out x, out y, out z);
                comp.SetGlobalFloat(KeyWaitX, x);
                comp.SetGlobalFloat(KeyWaitY, y);
                comp.SetGlobalFloat(KeyWaitZ, z);
            }
        }

        // --- AI Injection Hook ---

        private static void OnAiCreateBehaviorPostfix(object __instance)
        {
            if (_context == null || __instance == null) return;
            try
            {
                UnderrailCompanionApi comp = _context.GameApi.Companion;
                object entity = comp.GetEntityFromAi(__instance);
                if (entity == null || comp.GetEntityGuid(entity) != DogEntityGuid) return;

                object efk = _context.GameApi.GetCharacterFromAspect(comp.GetAmcAspect(entity));
                comp.SyncPassiveBehavior(__instance, efk);
                if (comp.InjectFollowTargetBehavior(__instance, FollowTargetPriority, FollowTargetMargin, true))
                {
                    bool recruited = comp.GetGlobalBool(KeyRecruited, false);
                    bool following = comp.GetGlobalBool(KeyFollowing, false);
                    ApplyAiFollowProperties(comp, entity, recruited && following);
                    _activeDogAi = __instance;
                    _dogFollowing = recruited && following;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnAiCreateBehaviorPostfix.", ex);
            }
        }

        private static void OnAiUpdateTickPostfix(object __instance)
        {
            if (_context == null || _config == null || __instance == null || !ReferenceEquals(__instance, _activeDogAi)) return;

            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;
                object dog = comp.GetEntityFromAi(__instance);
                if (dog == null || comp.GetEntityGuid(dog) != DogEntityGuid)
                {
                    _activeDogAi = null;
                    return;
                }

                object dogAmc = comp.GetAmcAspect(dog);
                object dogEfk = api.GetCharacterFromAspect(dogAmc);
                if (dogEfk == null || api.IsCharacterDead(dogEfk)) return;

                // The player's final level may become available after the dog spawns.
                // Compare the live dog, even when waiting or not mirroring stealth.
                if (_config.ScaleWithPlayerLevel)
                    SyncDogLevel(api, dogEfk, ComputeTargetDogLevel(comp));

                if (!_dogFollowing || !_config.MatchPlayerStealth || !comp.HasStealthApi) return;
                bool playerStealth = comp.IsPlayerInStealth();
                if (_lastSyncedPlayerStealth == playerStealth || api.IsInCombat() || comp.IsCharacterInCombat(dogEfk)) return;

                bool dogStealth = comp.IsCharacterInStealth(dogEfk);
                if (dogStealth == playerStealth)
                {
                    _lastSyncedPlayerStealth = playerStealth;
                    return;
                }

                bool toggled = comp.TrySetCharacterStealth(dog, dogAmc, dogEfk, playerStealth);
                if (toggled)
                {
                    _lastSyncedPlayerStealth = playerStealth;
                    _context.Logger.Info(string.Format(
                        "Companion '{0}' {1} Stealth Mode to match player.",
                        _config.DogName, playerStealth ? "entered" : "exited"));
                }
                else if (playerStealth)
                {
                    // If entering stealth was blocked (e.g. detected by an enemy), avoid retrying every tick
                    // until the player toggles stealth again.
                    _lastSyncedPlayerStealth = true;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnAiUpdateTickPostfix (level or stealth sync).", ex);
            }
        }

        // --- Combat Survival Hooks (Panic Mode & Retreat Hotkey) ---

        private static void OnStartCombatPrefix()
        {
            // crp::ahn(amc, bool) is called BOTH to start a new combat AND whenever another NPC joins an
            // already-active combat. Only reset panic/retreat flags when transitioning from out-of-combat.
            if (_context != null && _context.GameApi != null && _context.GameApi.IsInCombat())
            {
                return;
            }
            _dogPanickedThisCombat = false;
            _dogRetreatActive = false;
            _retreatMoveIssuedThisTurn = false;
        }

        private static void OnCombatStateResetPostfix()
        {
            _dogPanickedThisCombat = false;
            _dogRetreatActive = false;
            _retreatMoveIssuedThisTurn = false;
        }

        private static void OnTakeDamagePostfix(object __instance)
        {
            if (_context == null || _config == null || !_config.EnablePanicMode || __instance == null) return;
            if (_dogPanickedThisCombat) return;

            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;
                if (!comp.HasFearApi || !api.IsInCombat()) return;

                object damagedChar = api.Xp != null ? api.Xp.GetCharacterFromCombatStats(__instance) : null;
                if (damagedChar == null) return;

                if (!comp.GetGlobalBool(KeyRecruited, false)) return;

                object dog = FindDogInCurrentZone(comp);
                if (dog == null) return;

                object dogAmc = comp.GetAmcAspect(dog);
                object dogEfk = api.GetCharacterFromAspect(dogAmc);
                if (!ReferenceEquals(dogEfk, damagedChar)) return;

                if (api.IsCharacterDead(dogEfk) || comp.IsCharacterFeared(dogEfk)) return;

                float curHp, maxHp;
                comp.GetHealth(dogEfk, out curHp, out maxHp);
                if (curHp <= 0f || maxHp <= 0f) return;

                float hpPercent = (curHp / maxHp) * 100f;
                if (hpPercent > _config.PanicHealthPercent) return;

                if (comp.ApplyFearStatus(dogEfk, _config.PanicFearDurationTurns, null))
                {
                    _dogPanickedThisCombat = true;
                    api.SpeakOverhead(dogAmc, "*yelps in fear!*", true);
                    _context.Logger.Info(string.Format(
                        "Panic Mode triggered on '{0}' at {1:0}/{2:0} HP ({3:0.0}% <= {4}%): applied Fear for {5} turn(s).",
                        _config.DogName, curHp, maxHp, hpPercent, _config.PanicHealthPercent, _config.PanicFearDurationTurns));

                    if (_config.ShowCombatLogMessages)
                    {
                        api.PostCombatLog(
                            string.Format("{0} panicked at low health and is fleeing in fear for {1} turn(s)!",
                                _config.DogName, _config.PanicFearDurationTurns),
                            255, 190, 90);
                    }
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnTakeDamagePostfix (Panic Mode).", ex);
            }
        }

        private static void OnPlayfieldKeyDownPostfix(object __instance, object __1)
        {
            if (_context == null || _config == null || __1 == null) return;
            if (string.IsNullOrEmpty(_config.RetreatHotkey)) return;

            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;
                if (!comp.HasHotkeyApi || !api.IsInCombat()) return;
                if (comp.IsHotkeyInputBlocked(__instance)) return;

                string keyName;
                bool hasModifiers;
                if (!comp.TryReadKeyEvent(__1, out keyName, out hasModifiers) || hasModifiers) return;
                if (!string.Equals(keyName, _config.RetreatHotkey.Trim(), StringComparison.OrdinalIgnoreCase)) return;

                if (!comp.GetGlobalBool(KeyRecruited, false)) return;

                object dog = FindDogInCurrentZone(comp);
                if (dog == null) return;

                object dogAmc = comp.GetAmcAspect(dog);
                object dogEfk = api.GetCharacterFromAspect(dogAmc);
                if (dogEfk == null || api.IsCharacterDead(dogEfk)) return;

                object dogAi = comp.GetAiAspect(dog);
                if (dogAi != null) _activeDogAi = dogAi;
                _activeDogEfk = dogEfk;

                _dogRetreatActive = !_dogRetreatActive;
                _retreatMoveIssuedThisTurn = false;

                if (_dogRetreatActive)
                {
                    comp.ResetCombatTactic(dogAi);
                    comp.NotifyRecall(dog);
                    if (!string.IsNullOrEmpty(_config.RetreatPlayerBark))
                    {
                        string bark;
                        try
                        {
                            bark = string.Format(_config.RetreatPlayerBark, _config.DogName);
                        }
                        catch
                        {
                            bark = _config.RetreatPlayerBark;
                        }

                        object player = comp.GetPlayerEntity();
                        if (player != null)
                        {
                            comp.EnsureSpeechAspect(player);
                            object playerAmc = comp.GetAmcAspect(player);
                            if (playerAmc != null)
                            {
                                api.SpeakOverhead(playerAmc, bark, true);
                            }
                        }
                    }

                    _context.Logger.Info(string.Format(
                        "Combat retreat hotkey '{0}' activated: '{1}' will fall back and stay near the player.",
                        _config.RetreatHotkey, _config.DogName));

                    if (_config.ShowCombatLogMessages)
                    {
                        api.PostCombatLog(
                            string.Format("{0} is falling back to stay close to you! (Press {1} again to resume attacking.)",
                                _config.DogName, _config.RetreatHotkey),
                            180, 220, 255);
                    }
                }
                else
                {
                    api.SpeakOverhead(dogAmc, "Grrr!", true);
                    _context.Logger.Info(string.Format(
                        "Combat retreat hotkey '{0}' deactivated: '{1}' resumed attacking.",
                        _config.RetreatHotkey, _config.DogName));

                    if (_config.ShowCombatLogMessages)
                    {
                        api.PostCombatLog(
                            string.Format("{0} resumed attacking!", _config.DogName),
                            180, 220, 255);
                    }
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnPlayfieldKeyDownPostfix (combat retreat hotkey).", ex);
            }
        }

        private static bool OnAiCombatUpdatePrefix(object __instance)
        {
            if (_context == null || _config == null || __instance == null) return true;

            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;
                if (!comp.HasCombatRetreatApi || (!_dogRetreatActive && !comp.IsPassiveCompanionAi(__instance))) return true;

                object dog;
                if (_activeDogAi != null && ReferenceEquals(__instance, _activeDogAi))
                {
                    dog = comp.GetEntityFromAi(__instance);
                    if (dog == null || comp.GetEntityGuid(dog) != DogEntityGuid)
                    {
                        _activeDogAi = null;
                        return true;
                    }
                }
                else
                {
                    // Fallback identification in case _activeDogAi was cleared or refreshed after load/respawn
                    dog = comp.GetEntityFromAi(__instance);
                    if (dog == null || comp.GetEntityGuid(dog) != DogEntityGuid)
                    {
                        return true;
                    }
                    _activeDogAi = __instance;
                }

                object dogAmc = comp.GetAmcAspect(dog);
                object dogEfk = api.GetCharacterFromAspect(dogAmc);
                if (dogEfk == null || api.IsCharacterDead(dogEfk)) return true;

                // If Feared (e.g. Panic Mode) or stunned/incapacitated, let native combat AI handle it.
                if (comp.IsCharacterFeared(dogEfk) || comp.IsCharacterIncapacitated(dogEfk))
                {
                    return true;
                }

                object combatant;
                bool isTurnActive;
                if (!comp.IsCharactersCombatTurn(dogEfk, out combatant, out isTurnActive))
                {
                    _retreatMoveIssuedThisTurn = false;
                    return true;
                }

                // Wait until the turn reaches active state without falling through to vanilla attack AI.
                if (!isTurnActive)
                {
                    return false;
                }

                // Hold fire on passive turns, but still allow an explicit retreat order.
                comp.ResetCombatTactic(__instance);

                if (_dogRetreatActive && comp.IsEntityExecutingAction(dog))
                {
                    return false;
                }

                if (!_dogRetreatActive || _retreatMoveIssuedThisTurn)
                {
                    comp.EndCombatTurn(combatant);
                    _retreatMoveIssuedThisTurn = false;
                    return false;
                }

                object player = comp.GetPlayerEntity();
                object playerArea = comp.GetEntityArea(player);
                object dogArea = comp.GetEntityArea(dog);
                object playerPos = comp.GetEntityPosition(player);
                object dogPos = comp.GetEntityPosition(dog);

                if (player == null || playerArea == null || !ReferenceEquals(playerArea, dogArea) ||
                    playerPos == null || dogPos == null)
                {
                    comp.EndCombatTurn(combatant);
                    return false;
                }

                float px, py, pz, dx, dy, dz;
                comp.ReadVector3(playerPos, out px, out py, out pz);
                comp.ReadVector3(dogPos, out dx, out dy, out dz);
                float dist = (float)Math.Sqrt((px - dx) * (px - dx) + (py - dy) * (py - dy));

                if (dist > RetreatStayDistanceTiles)
                {
                    if (comp.TryIssueCombatMoveNear(dog, playerArea, playerPos))
                    {
                        _retreatMoveIssuedThisTurn = true;
                        _context.Logger.Info(string.Format(
                            "Retreat turn: '{0}' moving back toward player (distance {1:0.0} tiles).",
                            _config.DogName, dist));
                        return false;
                    }
                }

                // Already close to player (or cannot move further): hold position and end turn cleanly.
                _context.Logger.Info(string.Format(
                    "Retreat turn: '{0}' holding position beside player (distance {1:0.0} tiles).",
                    _config.DogName, dist));
                comp.EndCombatTurn(combatant);
                _retreatMoveIssuedThisTurn = false;
                return false;
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnAiCombatUpdatePrefix (combat retreat).", ex);
                return true;
            }
        }

        // --- Vehicle (Jet Ski) Mount & Disembark Hooks ---

        private static void OnMountVehiclePostfix(object __instance)
        {
            if (_context == null || _config == null || __instance == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;
                if (!comp.HasVehicleApi) return;

                object player = comp.GetPlayerEntity();
                object playerAmc = comp.GetAmcAspect(player);
                if (playerAmc == null || !ReferenceEquals(__instance, playerAmc)) return;
                if (!comp.IsPlayerInVehicle()) return;

                if (!comp.GetGlobalBool(KeyRecruited, false) || !comp.GetGlobalBool(KeyFollowing, false)) return;

                object zone = comp.GetCurrentZone();
                if (zone == null) return;

                List<object> dogs = comp.FindEntitiesByGuid(zone, DogEntityGuid);
                if (dogs.Count == 0) return;

                for (int i = 0; i < dogs.Count; i++)
                {
                    object dog = dogs[i];
                    if (i == 0)
                    {
                        object dogAmc = comp.GetAmcAspect(dog);
                        object dogEfk = api.GetCharacterFromAspect(dogAmc);
                        if (dogEfk != null && !api.IsCharacterDead(dogEfk))
                        {
                            float curHp, maxHp;
                            comp.GetHealth(dogEfk, out curHp, out maxHp);
                            if (maxHp > 0f)
                            {
                                comp.SetGlobalFloat(KeyHpRatio, curHp / maxHp);
                            }
                        }
                    }
                    comp.DespawnEntity(dog);
                }

                _activeDogAi = null;
                _activeDogEfk = null;
                _lastSyncedPlayerStealth = null;
                _dogRetreatActive = false;
                _retreatMoveIssuedThisTurn = false;

                _context.Logger.Info("Player boarded a vehicle; despawned companion '" + _config.DogName + "' until disembark.");
                if (_config.ShowCombatLogMessages)
                {
                    api.PostCombatLog(_config.DogName + " stays clear while you ride your vehicle.", 180, 220, 255);
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnMountVehiclePostfix.", ex);
            }
        }

        private static void OnDisembarkVehiclePostfix()
        {
            if (_context == null || _config == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;
                if (!comp.HasVehicleApi || comp.IsPlayerInVehicle()) return;

                if (!comp.GetGlobalBool(KeyRecruited, false) ||
                    !comp.GetGlobalBool(KeyFollowing, false) ||
                    comp.GetGlobalBool(KeyDowned, false))
                {
                    return;
                }

                string zoneName = comp.GetCurrentZoneName();
                if (IsGauntletCompetitionZone(zoneName)) return;

                if (FindDogInCurrentZone(comp) != null) return;

                object player = comp.GetPlayerEntity();
                object playerArea = comp.GetEntityArea(player);
                object playerPos = comp.GetEntityPosition(player);
                if (playerArea == null || playerPos == null) return;

                bool passive = comp.GetGlobalBool(KeyPassive, false);
                float hpRatio = comp.GetGlobalFloat(KeyHpRatio, 1.0f);
                if (hpRatio <= 0f || hpRatio > 1f) hpRatio = 1.0f;

                object spawned = SpawnAndConfigureDog(api, comp, playerArea, playerPos, true, true, passive, hpRatio);
                if (spawned != null)
                {
                    _context.Logger.Info("Player disembarked vehicle; respawned companion '" + _config.DogName + "' beside player in " + zoneName + ".");
                    if (_config.ShowCombatLogMessages)
                    {
                        api.PostCombatLog(_config.DogName + " is back at your side.", 180, 220, 255);
                    }
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnDisembarkVehiclePostfix.", ex);
            }
        }

        private static bool IsGauntletCompetitionZone(string zoneName)
        {
            if (string.IsNullOrEmpty(zoneName)) return false;
            if (string.Equals(zoneName, "cc_enterGauntlet", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(zoneName, "cc_gfin", StringComparison.OrdinalIgnoreCase)) return true;

            if (zoneName.Length > 4 && zoneName.StartsWith("cc_g", StringComparison.OrdinalIgnoreCase))
            {
                int mapNumber;
                if (int.TryParse(zoneName.Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out mapNumber))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool OnDogSitOrBarkCondPrefix(object __instance, ref bool __result)
        {
            if (_context == null || __instance == null) return true;
            try
            {
                UnderrailCompanionApi comp = _context.GameApi.Companion;
                object entity = comp.GetEntityFromBehavior(__instance);
                if (entity != null && comp.GetEntityGuid(entity) == DogEntityGuid)
                {
                    // Prevent random Sit-or-Bark cycles so the dog never sits while following
                    // and stays cleanly seated when told to wait.
                    __result = false;
                    return false;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnDogSitOrBarkCondPrefix.", ex);
            }
            return true;
        }

        private static bool OnDogStandOrScratchCondPrefix(object __instance, ref bool __result)
        {
            if (_context == null || __instance == null) return true;
            try
            {
                UnderrailCompanionApi comp = _context.GameApi.Companion;
                object entity = comp.GetEntityFromBehavior(__instance);
                if (entity != null && comp.GetEntityGuid(entity) == DogEntityGuid)
                {
                    // Keep the dog peacefully seated while waiting instead of randomly standing up.
                    __result = false;
                    return false;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnDogStandOrScratchCondPrefix.", ex);
            }
            return true;
        }

        private static void OnFollowTargetStartActionPostfix(object __instance, object __result)
        {
            if (_context == null || __instance == null || __result == null) return;
            try
            {
                UnderrailCompanionApi comp = _context.GameApi.Companion;
                object entity = comp.GetEntityFromBehavior(__instance);
                if (entity != null && comp.GetEntityGuid(entity) == DogEntityGuid)
                {
                    // Vanilla aqs::ru sets em1::g = 1, which aborts the walk action on the very first repath
                    // and causes choppy stop-start walking. Setting em1::g = 0 allows continuous out-of-combat repathing.
                    comp.SetMoveActionMaxRepaths(__result, 0);
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnFollowTargetStartActionPostfix.", ex);
            }
        }

        // --- Companion Death Hook (Non-Permanent, Doctor Revival) ---

        private static bool OnPlayerDeathEventHandlerPrefix(object __0)
        {
            if (_context == null || __0 == null) return true;
            try
            {
                UnderrailCompanionApi comp = _context.GameApi.Companion;
                if (comp != null && comp.IsNonPlayerDeathInPlayerFaction(__0))
                {
                    _context.Logger.Info("Suppressed false player-death Game Over trigger for companion in 'player' faction.");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnPlayerDeathEventHandlerPrefix.", ex);
            }
            return true;
        }

        private static void OnCharacterDiePostfix(object __instance)
        {
            if (_context == null || _config == null || __instance == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;

                object dog = FindDogInCurrentZone(comp);
                if (dog == null) return;

                object dogAmc = comp.GetAmcAspect(dog);
                object dogChar = api.GetCharacterFromAspect(dogAmc);
                if (!ReferenceEquals(dogChar, __instance)) return;

                if (!comp.GetGlobalBool(KeyRecruited, false))
                {
                    return;
                }

                comp.SetGlobalBool(KeyDowned, true);
                comp.SetGlobalFloat(KeyHpRatio, 0f);
                _activeDogAi = null;
                _activeDogEfk = null;
                _lastSyncedPlayerStealth = null;

                _context.Logger.Info("Companion '" + _config.DogName + "' fell in combat and needs a doctor to revive.");
                if (_config.ShowCombatLogMessages)
                {
                    api.PostCombatLog(
                        string.Format("{0} has fallen in battle! Visit any doctor and ask to heal your dog to revive him.", _config.DogName),
                        255, 95, 95);
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnCharacterDiePostfix.", ex);
            }
        }

        private static bool OnRecalcHealthPrefix(object __instance)
        {
            if (_context == null || _config == null || _config.BaseHealth <= 0 || __instance == null) return true;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;

                object ownerEfk = comp.GetCharacterFromCombatStats(__instance);
                if (ownerEfk == null) return true;

                if (_activeDogEfk != null)
                {
                    if (!ReferenceEquals(ownerEfk, _activeDogEfk)) return true;
                }
                else
                {
                    object dog = FindDogInCurrentZone(comp);
                    if (dog == null) return true;
                    object dogEfk = api.GetCharacterFromAspect(comp.GetAmcAspect(dog));
                    if (!ReferenceEquals(ownerEfk, dogEfk)) return true;
                    _activeDogEfk = dogEfk;
                }

                if (comp.RecalculateHealthWithPlayerFormula(__instance, _config.BaseHealth, _config.HealthMultiplier))
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnRecalcHealthPrefix.", ex);
            }
            return true;
        }

        // --- Native Dialogue Hooks (Dog Menu & Universal Doctor Revival) ---

        private static bool OnStartDialogByNamePrefix(
            object __instance,
            string __0,
            object __1,
            object __2,
            object __3,
            bool __4,
            bool __5,
            bool __6,
            object __7,
            bool __8,
            bool __9,
            ref bool __result)
        {
            if (_context == null || _config == null) return true;
            if (!string.Equals(__0, DogCompanionDialogBuilder.DogDialogModelName, StringComparison.Ordinal))
            {
                return true;
            }

            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;

                bool recruited = comp.GetGlobalBool(KeyRecruited, false);
                bool following = comp.GetGlobalBool(KeyFollowing, false);
                bool passive = comp.GetGlobalBool(KeyPassive, false);

                int level = ComputeTargetDogLevel(comp);
                int curHp = 100;
                int maxHp = 100;
                string abilitiesSummary = string.Empty;
                string skillsSummary = string.Empty;

                object dog = __2 ?? FindDogInCurrentZone(comp);
                if (dog != null)
                {
                    object amc = comp.GetAmcAspect(dog);
                    object efk = api.GetCharacterFromAspect(amc);
                    if (efk != null)
                    {
                        SyncDogLevel(api, efk, level);
                        level = comp.GetCharacterLevel(efk);
                        float cf, mf;
                        comp.GetHealth(efk, out cf, out mf);
                        curHp = (int)Math.Round(cf);
                        maxHp = (int)Math.Round(mf);
                        comp.GetCharacterStatsSummary(efk, out abilitiesSummary, out skillsSummary);
                    }
                }

                bool showPack = recruited && _config.EnableDogPack && comp.HasContainerPackApi;
                double packWeight = 0.0;
                if (showPack)
                {
                    object packDcw = comp.GetGlobalInventoryIfExists(KeyDogPack);
                    if (packDcw != null)
                    {
                        _activeDogPackDcw = packDcw;
                        packWeight = comp.GetInventoryWeight(packDcw);
                    }
                }

                object customDialog = DogCompanionDialogBuilder.BuildDogDialog(
                    comp, _config, recruited, following, passive, level, curHp, maxHp,
                    abilitiesSummary, skillsSummary, showPack, packWeight, _config.MaxCarryWeight);

                object ret = comp.StartDialogByModelMethod.Invoke(__instance, new object[]
                {
                    customDialog, __1, __2, __3, __4, __5, __6, __7, __8, __9
                });
                __result = ret is bool && (bool)ret;
                return false;
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error opening custom dog companion dialogue.", ex);
                return true;
            }
        }

        private static void OnStartDialogByModelPrefix(object __0, object __2)
        {
            if (_context == null || _config == null || __0 == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;

                // Never treat our own dog dialogue as a doctor
                if (__2 != null && comp.GetEntityGuid(__2) == DogEntityGuid)
                {
                    _activeDoctorOfferHeal = false;
                    _activeDoctorDogDowned = false;
                    _activeDoctorHasServiceHubs = false;
                    return;
                }

                // Clear state from any previous conversation before preparing the new one
                DogCompanionDialogBuilder.RemoveInjectedDoctorChoices(comp, _injectedDoctorHubNodes);
                _injectedDoctorHubNodes.Clear();
                _injectedDoctorReplyNodes.Clear();
                _activeDoctorOfferHeal = false;
                _activeDoctorDogDowned = false;
                _activeDoctorHasServiceHubs = false;

                bool recruited = comp.GetGlobalBool(KeyRecruited, false);
                bool downed = comp.GetGlobalBool(KeyDowned, false);
                bool injured = false;

                if (recruited && !downed)
                {
                    object dog = FindDogInCurrentZone(comp);
                    if (dog != null)
                    {
                        object efk = api.GetCharacterFromAspect(comp.GetAmcAspect(dog));
                        if (efk != null)
                        {
                            if (api.IsCharacterDead(efk))
                            {
                                downed = true;
                                comp.SetGlobalBool(KeyDowned, true);
                            }
                            else
                            {
                                float curHp, maxHp;
                                comp.GetHealth(efk, out curHp, out maxHp);
                                if (maxHp > 0f && curHp < maxHp - 0.5f)
                                {
                                    injured = true;
                                }
                            }
                        }
                    }
                    else
                    {
                        float savedRatio = comp.GetGlobalFloat(KeyHpRatio, 1.0f);
                        if (savedRatio < 0.99f) injured = true;
                    }
                }

                bool shouldOffer = recruited && (downed || injured);
                bool isDoctor;
                bool hasServiceHubs;
                bool injectedUpfront = DogCompanionDialogBuilder.TryPrepareDoctorDialog(
                    comp, _config, __0, __2, shouldOffer, downed, out isDoctor, out hasServiceHubs,
                    _injectedDoctorReplyNodes, _injectedDoctorHubNodes);

                if (isDoctor && shouldOffer)
                {
                    _activeDoctorOfferHeal = true;
                    _activeDoctorDogDowned = downed;
                    _activeDoctorHasServiceHubs = hasServiceHubs;
                    string dlgName = comp.GetDialogName(__0) ?? string.Empty;
                    string npcName = __2 != null ? (comp.GetEntityName(__2) ?? string.Empty) : string.Empty;
                    _context.Logger.Info(string.Format(
                        "Prepared doctor revival/healing dialogue for '{0}' (dialog='{1}', downed={2}, serviceHubs={3}).",
                        npcName, dlgName, downed, _injectedDoctorHubNodes.Count));
                }
                else if (injectedUpfront)
                {
                    _context.Logger.Info("Injected dog healing/revival dialogue option into doctor conversation.");
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnStartDialogByModelPrefix.", ex);
            }
        }

        private static void OnDialogNodeGetResponsesPrefix(object __instance)
        {
            if (_context == null || _config == null || !_activeDoctorOfferHeal || __instance == null) return;
            try
            {
                UnderrailCompanionApi comp = _context.GameApi.Companion;

                // Only inject on doctor service-hub nodes (offering healing or trading) so first-time
                // introductions and quest story dialogues are never interrupted or overridden.
                bool eligibleHub = DogCompanionDialogBuilder.IsDoctorServiceHubNode(comp, __instance) ||
                    (!_activeDoctorHasServiceHubs && DogCompanionDialogBuilder.IsFallbackExitHubNode(comp, __instance));

                if (!eligibleHub) return;

                if (DogCompanionDialogBuilder.TryInjectChoiceIntoDoctorNode(
                    comp, _config, __instance, _activeDoctorDogDowned,
                    _injectedDoctorReplyNodes, _injectedDoctorHubNodes))
                {
                    _context.Logger.Info("Injected dog healing/revival option live into doctor service-hub node.");
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnDialogNodeGetResponsesPrefix.", ex);
            }
        }

        private static void OnDialogActionPostfix(object __instance)
        {
            if (_context == null || _config == null || __instance == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;

                string tag = comp.GetChoiceTag(__instance) as string;
                if (string.IsNullOrEmpty(tag) || !tag.StartsWith("mod_dog_", StringComparison.Ordinal))
                {
                    return;
                }

                switch (tag)
                {
                    case DogCompanionDialogBuilder.TagRecruit:
                        HandleRecruit(api, comp);
                        break;
                    case DogCompanionDialogBuilder.TagFollow:
                        HandleSetFollowing(api, comp, true);
                        break;
                    case DogCompanionDialogBuilder.TagWait:
                        HandleSetFollowing(api, comp, false);
                        break;
                    case DogCompanionDialogBuilder.TagSwitchPlaces:
                        HandleSwitchPlaces(api, comp);
                        break;
                    case DogCompanionDialogBuilder.TagPassive:
                        HandleSetPassive(api, comp, true);
                        break;
                    case DogCompanionDialogBuilder.TagAggressive:
                        HandleSetPassive(api, comp, false);
                        break;
                    case DogCompanionDialogBuilder.TagPet:
                        HandlePet(api, comp);
                        break;
                    case DogCompanionDialogBuilder.TagDismissSgs:
                        HandleDismissToSgs(api, comp);
                        break;
                    case DogCompanionDialogBuilder.TagDoctorHeal:
                        HandleDoctorHealOrRevive(api, comp);
                        break;
                    case DogCompanionDialogBuilder.TagOpenPack:
                        HandleOpenPack(api, comp);
                        break;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnDialogActionPostfix.", ex);
            }
        }

        // --- Loot Pack Container & Weight Limit Hooks ---

        private static string FormatDogPackTitle(double currentWeight)
        {
            if (_config != null && _config.MaxCarryWeight > 0f)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}'s Pack ({1:0.0} / {2:0.0})",
                    _config.DogName, currentWeight, _config.MaxCarryWeight);
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}'s Pack ({1:0.0})",
                _config != null ? _config.DogName : "Dog", currentWeight);
        }

        private static void HandleOpenPack(UnderrailGameApi api, UnderrailCompanionApi comp)
        {
            if (!_config.EnableDogPack || !comp.HasContainerPackApi) return;

            object packDcw = comp.GetOrCreateGlobalInventory(KeyDogPack);
            if (packDcw == null)
            {
                _context.Logger.Warn("Failed to obtain or create persistent dog pack inventory.");
                return;
            }

            _activeDogPackDcw = packDcw;
            double curWeight = comp.GetInventoryWeight(packDcw);
            string title = FormatDogPackTitle(curWeight);

            if (comp.OpenContainerPackUi(packDcw, title, DogPackOwnerToken))
            {
                _context.Logger.Info(string.Format(
                    CultureInfo.InvariantCulture,
                    "Opened companion pack UI for '{0}' ({1:0.0}/{2:0.0} wt, {3} item stack(s)).",
                    _config.DogName, curWeight, _config.MaxCarryWeight, comp.GetInventoryItemCount(packDcw)));
            }
        }

        private static bool OnItemTransferPrefix(object __0, object __1, object __2, ref bool __result)
        {
            if (_context == null || _config == null || !_config.EnableDogPack || _config.MaxCarryWeight <= 0f) return true;
            if (_activeDogPackDcw == null || __1 == null || __2 == null) return true;

            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;
                if (!comp.HasContainerPackApi) return true;

                object dstInv = comp.GetInventoryFromSlotOrPanel(__1);
                if (!ReferenceEquals(dstInv, _activeDogPackDcw)) return true;

                object srcInv = comp.GetInventoryFromSlotOrPanel(__0);
                if (ReferenceEquals(srcInv, _activeDogPackDcw))
                {
                    // Reordering or stacking items already inside the dog's pack does not add weight.
                    return true;
                }

                double curWeight = comp.GetInventoryWeight(_activeDogPackDcw);
                double deltaWeight = comp.ComputeTransferNetWeightDelta(__1, __2);
                double maxWeight = _config.MaxCarryWeight;

                if (deltaWeight > 0.0 && (curWeight + deltaWeight) > (maxWeight + 0.0001))
                {
                    DateTime now = DateTime.UtcNow;
                    if ((now - _lastPackOverweightLogUtc).TotalMilliseconds >= 250.0)
                    {
                        _lastPackOverweightLogUtc = now;
                        string itemName = comp.GetItemDisplayName(__2);
                        _context.Logger.Info(string.Format(
                            CultureInfo.InvariantCulture,
                            "Blocked transfer of '{0}' (+{1:0.0} wt) into '{2}'s pack ({3:0.0}/{4:0.0} wt).",
                            itemName, deltaWeight, _config.DogName, curWeight, maxWeight));

                        if (_config.ShowCombatLogMessages)
                        {
                            api.PostCombatLog(
                                string.Format(
                                    CultureInfo.InvariantCulture,
                                    "{0} cannot carry {1} (+{2:0.0} wt — pack is at {3:0.0}/{4:0.0} max weight).",
                                    _config.DogName, itemName, deltaWeight, curWeight, maxWeight),
                                255, 190, 90);
                        }
                    }

                    __result = false;
                    return false;
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnItemTransferPrefix (dog pack weight check).", ex);
            }

            return true;
        }

        private static void OnItemTransferPostfix(object __0, object __1, bool __result)
        {
            if (!__result || _context == null || _config == null || !_config.EnableDogPack) return;
            if (_activeDogPackDcw == null) return;

            try
            {
                UnderrailCompanionApi comp = _context.GameApi.Companion;
                if (!comp.HasContainerPackApi) return;

                object srcInv = comp.GetInventoryFromSlotOrPanel(__0);
                object dstInv = comp.GetInventoryFromSlotOrPanel(__1);
                if (!ReferenceEquals(srcInv, _activeDogPackDcw) && !ReferenceEquals(dstInv, _activeDogPackDcw))
                {
                    return;
                }

                double newWeight = comp.GetInventoryWeight(_activeDogPackDcw);
                comp.UpdateOpenContainerTitle(DogPackOwnerToken, FormatDogPackTitle(newWeight));
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnItemTransferPostfix (dog pack title refresh).", ex);
            }
        }

        private static void OnGenerateDeathLootPostfix(object __0, System.Collections.IList __result)
        {
            if (_context == null || _config == null || __0 == null || __result == null) return;
            try
            {
                UnderrailCompanionApi comp = _context.GameApi.Companion;
                bool isOurDog = ReferenceEquals(__0, _lastSpawnedDogEfk);
                if (!isOurDog && _lastSpawnedDogCharGuid != Guid.Empty)
                {
                    isOurDog = comp.GetCharacterGuid(__0) == _lastSpawnedDogCharGuid;
                }
                if (!isOurDog) return;

                // Always suppress vanilla enemy dog drops (Dog Leather, Raw Meat, etc.)
                __result.Clear();

                int droppedCount = 0;
                if (_config.EnableDogPack && comp.HasContainerPackApi)
                {
                    object packDcw = comp.GetGlobalInventoryIfExists(KeyDogPack);
                    if (packDcw != null)
                    {
                        // Move items from the dog's pack onto his corpse/remains so they can be recovered
                        // without any duplication when he is later revived at a doctor.
                        droppedCount = comp.MoveInventoryItemsToList(packDcw, __result);
                    }
                }

                if (droppedCount > 0)
                {
                    _context.Logger.Info(string.Format(
                        "Companion '{0}' dropped {1} item stack(s) from his pack onto his corpse (vanilla creature loot suppressed).",
                        _config.DogName, droppedCount));
                }
                else
                {
                    _context.Logger.Info(string.Format(
                        "Companion '{0}' dropped no loot on death (pack was empty; vanilla creature loot suppressed).",
                        _config.DogName));
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnGenerateDeathLootPostfix.", ex);
            }
        }

        // --- Command Handlers ---

        private static void HandleRecruit(UnderrailGameApi api, UnderrailCompanionApi comp)
        {
            comp.NotifyCompanionActivated(CompanionId, _config.DogName);
            comp.SetGlobalBool(KeyRecruited, true);
            comp.SetGlobalBool(KeyFollowing, true);
            comp.SetGlobalBool(KeyPassive, false);
            comp.SetGlobalBool(KeyDowned, false);
            comp.SetGlobalFloat(KeyHpRatio, 1.0f);

            object dog = FindDogInCurrentZone(comp);
            if (dog != null)
            {
                comp.SetEntityName(dog, _config.DogName);
                object amc = comp.GetAmcAspect(dog);
                object efk = api.GetCharacterFromAspect(amc);
                if (efk != null)
                {
                    comp.SetCharacterName(efk, _config.DogName);
                    comp.SetCharacterFaction(efk, api.PlayerFactionId, 0);
                    comp.SetCharacterPersonalRelation(efk, api.PlayerFactionId, 3);
                    comp.SetCharacterFlag(efk, UnderrailGameApi.VanillaIgnorePlayerFriendlyFireFlag, true);
                    comp.SetCompanionPassive(dog, efk, false);
                    if (_blueprintBaseline != null)
                    {
                        comp.ApplyCompanionStats(efk, _blueprintBaseline, BuildStatsSpec(), ComputeTargetDogLevel(comp), 1.0f);
                    }
                }
                ApplyAiFollowProperties(comp, dog, true);
                object bm6 = comp.GetAiAspect(dog);
                if (bm6 != null) comp.InjectFollowTargetBehavior(bm6, FollowTargetPriority, FollowTargetMargin, true);
                if (efk != null && _config.MatchPlayerStealth) comp.EnsureStealthAbility(efk);
                _activeDogAi = bm6;
                _dogFollowing = true;
                _lastSyncedPlayerStealth = null;
                api.SpeakOverhead(amc, "Woof!", true);
            }

            _context.Logger.Info("Player recruited dog companion '" + _config.DogName + "'.");
            if (_config.ShowCombatLogMessages)
            {
                api.PostCombatLog(_config.DogName + " has joined you as a companion!", 120, 235, 130);
            }
        }

        private static void HandleSwitchPlaces(UnderrailGameApi api, UnderrailCompanionApi comp)
        {
            if (!comp.GetGlobalBool(KeyRecruited) || comp.GetGlobalBool(KeyDowned)) return;
            object dog = FindDogInCurrentZone(comp);
            if (!comp.TrySwitchPlacesWithPlayer(api, dog))
            {
                if (_config.ShowCombatLogMessages)
                    api.PostCombatLog("You can't switch places with " + _config.DogName + " right now.", 240, 210, 120);
                return;
            }
            if (!comp.GetGlobalBool(KeyFollowing)) SaveWaitPosition(comp, dog);
        }

        private static void HandleSetFollowing(UnderrailGameApi api, UnderrailCompanionApi comp, bool follow)
        {
            if (follow)
            {
                comp.NotifyCompanionActivated(CompanionId, _config.DogName);
            }
            else
            {
                comp.ClearActiveCompanionIf(CompanionId);
            }
            comp.SetGlobalBool(KeyFollowing, follow);
            comp.SetGlobalBool(KeyWaitOrder, !follow);
            _dogFollowing = follow;
            _lastSyncedPlayerStealth = null;
            object dog = FindDogInCurrentZone(comp);
            if (dog != null)
            {
                ApplyAiFollowProperties(comp, dog, follow);
                object amc = comp.GetAmcAspect(dog);
                if (follow)
                {
                    object bm6 = comp.GetAiAspect(dog);
                    if (bm6 != null) comp.InjectFollowTargetBehavior(bm6, FollowTargetPriority, FollowTargetMargin, true);
                    _activeDogAi = bm6;
                }
                else
                {
                    SaveWaitPosition(comp, dog);
                    object efk = api.GetCharacterFromAspect(amc);
                    if (efk != null && comp.IsCharacterInStealth(efk))
                    {
                        comp.TrySetCharacterStealth(dog, amc, efk, false);
                    }
                }
                api.SpeakOverhead(amc, follow ? "Woof!" : "*sits down*", true);
            }

            _context.Logger.Info("Dog companion '" + _config.DogName + "' mode changed: Following=" + follow);
            if (_config.ShowCombatLogMessages)
            {
                api.PostCombatLog(
                    follow ? (_config.DogName + " is now following you.") : (_config.DogName + " will wait here."),
                    180, 220, 255);
            }
        }

        private static void HandleSetPassive(UnderrailGameApi api, UnderrailCompanionApi comp, bool passive)
        {
            comp.SetGlobalBool(KeyPassive, passive);
            object dog = FindDogInCurrentZone(comp);
            if (dog != null)
            {
                object amc = comp.GetAmcAspect(dog);
                object efk = api.GetCharacterFromAspect(amc);
                if (efk != null)
                {
                    comp.SetCompanionPassive(dog, efk, passive);
                }
                api.SpeakOverhead(amc, passive ? "*whines softly*" : "Grrr!", true);
            }

            _context.Logger.Info("Dog companion '" + _config.DogName + "' stance changed: Passive=" + passive);
            if (_config.ShowCombatLogMessages)
            {
                api.PostCombatLog(
                    passive ? (_config.DogName + " switched to Passive mode.") : (_config.DogName + " switched to Aggressive mode."),
                    180, 220, 255);
            }
        }

        private static void HandlePet(UnderrailGameApi api, UnderrailCompanionApi comp)
        {
            object dog = FindDogInCurrentZone(comp);
            if (dog != null)
            {
                object amc = comp.GetAmcAspect(dog);
                api.SpeakOverhead(amc, "*wags tail happily*", true);
            }
        }

        private static void HandleDismissToSgs(UnderrailGameApi api, UnderrailCompanionApi comp)
        {
            comp.ClearActiveCompanionIf(CompanionId);
            comp.SetGlobalBool(KeyFollowing, false);
            comp.SetGlobalBool(KeyWaitOrder, false);
            _dogFollowing = false;
            _lastSyncedPlayerStealth = null;
            comp.SetGlobalString(KeyWaitZone, StartingZoneName);
            comp.SetGlobalString(KeyWaitArea, string.Empty);
            comp.SetGlobalFloat(KeyWaitX, -1f);
            comp.SetGlobalFloat(KeyWaitY, -1f);

            object dog = FindDogInCurrentZone(comp);
            if (dog != null)
            {
                string currentZone = comp.GetCurrentZoneName();
                if (string.Equals(currentZone, StartingZoneName, StringComparison.OrdinalIgnoreCase))
                {
                    ApplyAiFollowProperties(comp, dog, false);
                    SaveWaitPosition(comp, dog);
                }
                else
                {
                    comp.DespawnEntity(dog);
                    _activeDogAi = null;
                    _activeDogEfk = null;
                }
            }

            _context.Logger.Info("Dismissed '" + _config.DogName + "' back to " + StartingZoneName + ".");
            if (_config.ShowCombatLogMessages)
            {
                api.PostCombatLog(_config.DogName + " headed back to your quarters at SGS Level 5.", 220, 210, 150);
            }
        }

        private static void HandleDoctorHealOrRevive(UnderrailGameApi api, UnderrailCompanionApi comp)
        {
            _activeDoctorOfferHeal = false;
            _activeDoctorDogDowned = false;
            DogCompanionDialogBuilder.RemoveInjectedDoctorChoices(comp, _injectedDoctorHubNodes);
            _injectedDoctorHubNodes.Clear();

            bool wasDowned = comp.GetGlobalBool(KeyDowned, false);
            comp.SetGlobalBool(KeyDowned, false);
            comp.SetGlobalFloat(KeyHpRatio, 1.0f);

            object zone = comp.GetCurrentZone();
            object existingDog = FindDogInCurrentZone(comp);

            if (existingDog != null)
            {
                object amc = comp.GetAmcAspect(existingDog);
                object efk = api.GetCharacterFromAspect(amc);
                if (efk != null && !api.IsCharacterDead(efk) && !wasDowned)
                {
                    comp.HealCharacterFull(efk);
                    api.SpeakOverhead(amc, "Woof!", true);
                    _context.Logger.Info("Doctor healed '" + _config.DogName + "' to full HP.");
                    if (_config.ShowCombatLogMessages)
                    {
                        api.PostCombatLog("The doctor healed " + _config.DogName + " back to full health!", 120, 235, 130);
                    }
                    return;
                }

                // Despawn fallen/corpse entity before respawning fresh at full health
                comp.DespawnEntity(existingDog);
            }

            // Revive & respawn right beside the player in the doctor's clinic
            comp.NotifyCompanionActivated(CompanionId, _config.DogName);
            comp.SetGlobalBool(KeyFollowing, true);
            bool passive = comp.GetGlobalBool(KeyPassive, false);

            object player = comp.GetPlayerEntity();
            object playerArea = comp.GetEntityArea(player);
            object playerPos = comp.GetEntityPosition(player);

            if (zone != null && playerArea != null && playerPos != null)
            {
                object revived = SpawnAndConfigureDog(api, comp, playerArea, playerPos, true, true, passive, 1.0f);
                if (revived != null)
                {
                    api.SpeakOverhead(comp.GetAmcAspect(revived), "Woof!", true);
                }
            }

            _context.Logger.Info("Doctor revived '" + _config.DogName + "' at full HP beside the player.");
            if (_config.ShowCombatLogMessages)
            {
                api.PostCombatLog("The doctor revived and healed " + _config.DogName + "! He is back at your side.", 120, 235, 130);
            }
        }

        private static void OnDismissedForAnotherCompanion(string newCompanionName)
        {
            if (_context == null || _config == null) return;
            try
            {
                UnderrailGameApi api = _context.GameApi;
                UnderrailCompanionApi comp = api.Companion;
                if (comp == null) return;

                bool recruited = comp.GetGlobalBool(KeyRecruited, false);
                bool following = comp.GetGlobalBool(KeyFollowing, false);
                if (!recruited || !following) return;

                object dog = FindDogInCurrentZone(comp);
                if (dog != null)
                {
                    object amc = comp.GetAmcAspect(dog);
                    object efk = api.GetCharacterFromAspect(amc);
                    if (efk != null && !api.IsCharacterDead(efk))
                    {
                        float curHp, maxHp;
                        comp.GetHealth(efk, out curHp, out maxHp);
                        if (maxHp > 0f)
                        {
                            comp.SetGlobalFloat(KeyHpRatio, curHp / maxHp);
                        }
                        if (comp.IsCharacterInStealth(efk))
                        {
                            comp.TrySetCharacterStealth(dog, amc, efk, false);
                        }
                    }
                }

                comp.SetGlobalBool(KeyFollowing, false);
                comp.SetGlobalBool(KeyWaitOrder, false);
                _dogFollowing = false;
                _lastSyncedPlayerStealth = null;
                _dogRetreatActive = false;
                _retreatMoveIssuedThisTurn = false;
                comp.SetGlobalString(KeyWaitZone, StartingZoneName);
                comp.SetGlobalString(KeyWaitArea, string.Empty);
                comp.SetGlobalFloat(KeyWaitX, -1f);
                comp.SetGlobalFloat(KeyWaitY, -1f);

                if (dog != null)
                {
                    string currentZone = comp.GetCurrentZoneName();
                    if (string.Equals(currentZone, StartingZoneName, StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyAiFollowProperties(comp, dog, false);
                        SaveWaitPosition(comp, dog);
                    }
                    else
                    {
                        comp.DespawnEntity(dog);
                        _activeDogAi = null;
                        _activeDogEfk = null;
                    }
                }

                _context.Logger.Info(string.Format(
                    "Auto-dismissed '{0}' back to {1} because '{2}' became the active companion.",
                    _config.DogName, StartingZoneName, newCompanionName ?? "another companion"));

                if (_config.ShowCombatLogMessages)
                {
                    string msg = string.IsNullOrEmpty(newCompanionName)
                        ? string.Format("{0} headed back to your quarters at SGS Level 5.", _config.DogName)
                        : string.Format("{0} headed back to your quarters at SGS Level 5 while {1} joins you.", _config.DogName, newCompanionName);
                    api.PostCombatLog(msg, 220, 210, 150);
                }
            }
            catch (Exception ex)
            {
                _context.Logger.Error("Error in OnDismissedForAnotherCompanion.", ex);
            }
        }

        private static void SyncDogLevel(UnderrailGameApi api, object efk, int targetLevel)
        {
            UnderrailCompanionApi comp = api.Companion;
            if (_blueprintBaseline == null || comp.GetCharacterLevel(efk) == targetLevel) return;
            // GetPlayerLevel falls back to 1 while the world is unavailable.
            if (comp.GetPlayerEntity() == null || comp.GetGlobalBool(KeyDowned) || api.IsCharacterDead(efk)) return;

            float current, max;
            comp.GetHealth(efk, out current, out max);
            if (current <= 0f || max <= 0f) return;
            comp.ApplyCompanionStats(efk, _blueprintBaseline, BuildStatsSpec(), targetLevel, current / max);
            _context.Logger.Info(string.Format("Synchronized dog companion to level {0}.", targetLevel));
        }

        private static int ComputeTargetDogLevel(UnderrailCompanionApi comp)
        {
            int baseLevel = _config.BaseLevel < 1 ? 1 : _config.BaseLevel;
            if (!_config.ScaleWithPlayerLevel)
            {
                return baseLevel;
            }
            int playerLevel = comp.GetPlayerLevel();
            return playerLevel > baseLevel ? playerLevel : baseLevel;
        }

        private static CompanionStatsSpec BuildStatsSpec()
        {
            return new CompanionStatsSpec
            {
                BaseLevel = _config.BaseLevel,
                BaseHealth = _config.BaseHealth,
                SkillPointsPerLevel = _config.SkillPointsPerLevel,
                EnableAbilityPointProgression = _config.EnableAbilityPointProgression,
                AbilityPointOrder = _config.AbilityPointOrder,
                HealthMultiplier = _config.HealthMultiplier,
                AbilityOverrides = _config.BaseAbilities != null ? _config.BaseAbilities.ToOverrideDictionary() : null,
                SkillOverrides = _config.BaseSkills != null ? _config.BaseSkills.ToOverrideDictionary() : null
            };
        }

        private static object FindDogInCurrentZone(UnderrailCompanionApi comp)
        {
            object zone = comp.GetCurrentZone();
            if (zone == null) return null;
            List<object> dogs = comp.FindEntitiesByGuid(zone, DogEntityGuid);
            return dogs.Count > 0 ? dogs[0] : null;
        }
    }
}
