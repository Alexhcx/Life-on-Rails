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
using System.Globalization;
using HarmonyLib;
using UnderrailModFramework;

namespace GunslingerAlly
{
    public sealed class GunslingerAllyModule : IUnderrailModule
    {
        private const string CompanionId = "gunslingerAlly";
        public string Id { get { return CompanionId; } }
        public string Name { get { return "Gunslinger Ally"; } }
        public string Version { get { return "1.8.0"; } }
        public string Author { get { return "CustomMod"; } }
        public string Description
        {
            get { return "Adds a recruitable, build-defined human companion (Gunslinger archetype by default) with live visual equipment swapping, archetype gear restrictions, level-gated feats, real ammo/consumables, and single-active-companion swapping with DogCompanion."; }
        }

        private static readonly Guid CompanionEntityGuid = new Guid("9e4a1b7c-3d2f-4e8a-b5c6-1a9f0e2d8c37");

        private const string VencelWaypoint = "global:sgs_vencel";
        private const string ArenaZoneName = "cc_arena";
        private const string ArenaReceptionArea = "cc_arena_lower";
        private const string LanistaWaypoint = "guard_lanista";

        private const string GauntletReceptionZoneName = "cc13";
        private const string SgsFriendlyFactionId = "southGateStation";

        // Save-game global property keys (cyt::r())
        private const string KeyRecruited = "mod_hc_recruited";
        private const string KeyFollowing = "mod_hc_following";
        private const string KeyPassive = "mod_hc_passive";
        private const string KeyDowned = "mod_hc_downed";
        private const string KeyWaitZone = "mod_hc_wait_zone";
        private const string KeyWaitArea = "mod_hc_wait_area";
        private const string KeyWaitX = "mod_hc_wait_x";
        private const string KeyWaitY = "mod_hc_wait_y";
        private const string KeyWaitZ = "mod_hc_wait_z";
        private const string KeyHpRatio = "mod_hc_hp_ratio";
        private const string KeyGearInitialized = "mod_hc_gear_init";
        private const string KeyStarterGearUpdated = "mod_hc_starter_gear_updated";
        private const string KeyInventory = "mod_hc_inv";
        private const string KeyEquipPrefix = "mod_hc_eq_";

        private static readonly string[] EquipSlotKeys =
        {
            "head", "armor", "belt", "boots", "shield", "weapon0", "weapon1",
            "quick0", "quick1", "quick2", "quick3", "quick4", "quick5"
        };

        // AI properties
        private const string AiPropFollowTarget = "FollowTargetRegCategory";
        private const string AiPropFollowDistance = "FollowDistance";
        private const float FollowTargetPriority = 0.85f;
        private const float FollowTargetMargin = 1.2f;

        private static ModContext _context;
        private static GunslingerAllyConfig _config;
        private static string _portraitId;
        private static CompanionStatsSnapshot _blueprintBaseline;
        private static object _activeEntity;
        private static object _lastSpawnedEfk;
        private static Guid _lastSpawnedCharGuid;
        private static int _lastSyncedPlayerLevel = -1;
        private static bool _playerWasStealthed;
        private static bool _aiUpdateErrorLogged;
        private static bool _retreatActive;
        private static bool _retreatMoveIssuedThisTurn;
        private static bool _inDoctorConversation;
        private static readonly HashSet<object> _injectedDoctorHubNodes = new HashSet<object>();
        private static bool _suppressDeathGearDrop;

        // Cached Gauntlet reception (cc13) position when leaving cc13 into the Gauntlet
        private static bool _hasLastGauntletReceptionPos;
        private static string _lastGauntletReceptionArea;
        private static float _lastGauntletReceptionX;
        private static float _lastGauntletReceptionY;
        private static float _lastGauntletReceptionZ;

        public void Initialize(ModContext context)
        {
            _context = context;
            _config = context.LoadConfig(GunslingerAllyConfig.CreateDefault);
            _config.EnsureDefaults();
            context.SaveConfig(_config);

            UnderrailGameApi gameApi = context.GameApi;
            if (gameApi == null || !gameApi.IsInitialized ||
                gameApi.Companion == null || !gameApi.Companion.IsInitialized ||
                gameApi.HumanCompanion == null || !gameApi.HumanCompanion.IsInitialized)
            {
                context.Logger.Error("Companion APIs are not ready; Gunslinger Ally patches were not applied.");
                return;
            }

            UnderrailCompanionApi api = gameApi.Companion;
            UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
            _portraitId = hc.ResolvePortraitId(context.GameDirectory, _config.Portrait, _config.IsFemale());

            api.RegisterCompanionController(Id, OnDismissedForAnotherCompanion, delegate
            {
                return IsRecruited(api) && IsFollowing(api) && !IsDowned(api) ? _activeEntity : null;
            });
            api.RegisterCompanionStatus(Id, delegate
            {
                return _activeEntity != null && IsRecruited(api) && !IsFollowing(api) && !IsDowned(api) &&
                    !string.IsNullOrEmpty(api.GetGlobalString(KeyWaitZone)) ? _activeEntity : null;
            }, () => _retreatActive);
            Type moduleType = typeof(GunslingerAllyModule);

            // Zone / Load / Save lifecycle
            context.Harmony.Patch(
                api.ZoneEnterMethod,
                postfix: new HarmonyMethod(moduleType, "OnZoneEnterPostfix"));

            context.Harmony.Patch(
                api.AreaTransitionMethod,
                prefix: new HarmonyMethod(moduleType, "OnAreaTransitionPrefix"));

            context.Harmony.Patch(
                api.ZoneExitMethod,
                prefix: new HarmonyMethod(moduleType, "OnZoneExitPrefix"));

            context.Harmony.Patch(
                api.LoadGameMethod,
                postfix: new HarmonyMethod(moduleType, "OnLoadGamePostfix"));

            if (hc.SaveGameMethod != null)
            {
                context.Harmony.Patch(
                    hc.SaveGameMethod,
                    prefix: new HarmonyMethod(moduleType, "OnSaveGamePrefix"));
            }

            // AI behavior & smooth FollowTarget
            context.Harmony.Patch(
                api.AiCreateBehaviorMethod,
                postfix: new HarmonyMethod(moduleType, "OnAiCreateBehaviorPostfix"));

            context.Harmony.Patch(
                api.AiUpdateTickMethod,
                postfix: new HarmonyMethod(moduleType, "OnAiUpdateTickPostfix"));

            if (api.FollowTargetStartActionMethod != null)
            {
                context.Harmony.Patch(
                    api.FollowTargetStartActionMethod,
                    postfix: new HarmonyMethod(moduleType, "OnFollowTargetStartActionPostfix"));
            }

            // Dialogues & Doctor revival
            context.Harmony.Patch(
                api.StartDialogByNameMethod,
                prefix: new HarmonyMethod(moduleType, "OnStartDialogByNamePrefix"));

            context.Harmony.Patch(
                api.StartDialogByModelMethod,
                prefix: new HarmonyMethod(moduleType, "OnStartDialogByModelPrefix"));

            context.Harmony.Patch(
                api.DialogExecuteActionsMethod,
                postfix: new HarmonyMethod(moduleType, "OnDialogExecuteActionsPostfix"));

            if (api.DialogNodeGetResponsesMethod != null)
            {
                context.Harmony.Patch(
                    api.DialogNodeGetResponsesMethod,
                    prefix: new HarmonyMethod(moduleType, "OnDialogNodeGetResponsesPrefix"));
            }

            // Death, loot, player-death guard, and player-style MaxHP
            context.Harmony.Patch(
                gameApi.CharacterDieMethod,
                postfix: new HarmonyMethod(moduleType, "OnCharacterDiePostfix"));

            if (api.GenerateDeathLootMethod != null)
            {
                context.Harmony.Patch(
                    api.GenerateDeathLootMethod,
                    postfix: new HarmonyMethod(moduleType, "OnGenerateDeathLootPostfix"));
            }

            if (api.PlayerDeathEventHandlerMethod != null)
            {
                context.Harmony.Patch(
                    api.PlayerDeathEventHandlerMethod,
                    prefix: new HarmonyMethod(moduleType, "OnPlayerDeathEventPrefix"));
            }

            if (api.RecalcHealthMethod != null)
            {
                context.Harmony.Patch(
                    api.RecalcHealthMethod,
                    prefix: new HarmonyMethod(moduleType, "OnRecalcHealthPrefix"));
            }

            if (_config.CarryWeightReduction > 0)
            {
                context.Harmony.Patch(
                    hc.RecalcCarryWeightMethod,
                    postfix: new HarmonyMethod(moduleType, "OnRecalcCarryWeightPostfix"));
            }

            // Combat start/end, retreat hotkey, vehicles
            if (gameApi.StartCombatMethod != null)
            {
                context.Harmony.Patch(
                    gameApi.StartCombatMethod,
                    prefix: new HarmonyMethod(moduleType, "OnStartCombatPrefix"));
            }

            if (gameApi.EndCombatMethod != null)
            {
                context.Harmony.Patch(
                    gameApi.EndCombatMethod,
                    postfix: new HarmonyMethod(moduleType, "OnEndCombatPostfix"));
            }

            if (api.HasCombatRetreatApi && api.AiCombatUpdateMethod != null)
            {
                context.Harmony.Patch(
                    api.AiCombatUpdateMethod,
                    prefix: new HarmonyMethod(moduleType, "OnAiCombatUpdatePrefix"));
            }

            if (api.HasHotkeyApi && api.PlayfieldKeyDownMethod != null)
            {
                context.Harmony.Patch(
                    api.PlayfieldKeyDownMethod,
                    postfix: new HarmonyMethod(moduleType, "OnPlayfieldKeyDownPostfix"));
            }

            if (api.HasVehicleApi)
            {
                context.Harmony.Patch(
                    api.MountVehicleMethod,
                    postfix: new HarmonyMethod(moduleType, "OnMountVehiclePostfix"));

                context.Harmony.Patch(
                    api.DisembarkVehicleMethod,
                    postfix: new HarmonyMethod(moduleType, "OnDisembarkVehiclePostfix"));

                if (api.DismountDreadnoughtMethod != null)
                {
                    context.Harmony.Patch(
                        api.DismountDreadnoughtMethod,
                        postfix: new HarmonyMethod(moduleType, "OnDisembarkVehiclePostfix"));
                }
            }

            // Equipment UI hooks (restrictions, title, right-click guard, close sync)
            if (api.ItemTransferMethod != null)
            {
                context.Harmony.Patch(
                    api.ItemTransferMethod,
                    prefix: new HarmonyMethod(moduleType, "OnItemTransferPrefix"),
                    postfix: new HarmonyMethod(moduleType, "OnItemTransferPostfix"));
            }

            if (hc.EvhUpdateTitleMethod != null)
            {
                context.Harmony.Patch(
                    hc.EvhUpdateTitleMethod,
                    postfix: new HarmonyMethod(moduleType, "OnEvhUpdateTitlePostfix"));
            }

            if (hc.EvhItemMouseClickMethod != null)
            {
                context.Harmony.Patch(
                    hc.EvhItemMouseClickMethod,
                    prefix: new HarmonyMethod(moduleType, "OnEvhItemMouseClickPrefix"));
            }

            if (hc.HasEquipmentUiApi)
            {
                // Both the hotkey and the HUD button call alv/alw. Only a panel switch
                // or Escape should close the companion, not toggling the player's window.
                context.Harmony.Patch(
                    hc.OpenPlayerInventoryMethod,
                    prefix: new HarmonyMethod(moduleType, "OnOpenPlayerInventoryPrefix"));
                context.Harmony.Patch(
                    hc.CloseConflictingWindowsMethod,
                    postfix: new HarmonyMethod(moduleType, "OnCloseConflictingWindowsPostfix"));
                context.Harmony.Patch(
                    hc.EscapeWindowMethod,
                    prefix: new HarmonyMethod(moduleType, "OnEscapeWindowPrefix"),
                    postfix: new HarmonyMethod(moduleType, "OnCloseConflictingWindowsPostfix"));
            }

            context.Logger.Info(string.Format(
                CultureInfo.InvariantCulture,
                "Patches applied! Name='{0}', Archetype='{1}', Gender='{2}', HomeZone='{3}', ScaleWithPlayer={4}, BaseHealth={5}, MaxArmorPenalty={6}%, AllowedWeapons={7}, LevelFeats={8}, Portrait='{9}'",
                _config.CompanionName,
                _config.Archetype,
                _config.Gender,
                _config.HomeZone,
                _config.ScaleWithPlayerLevel,
                _config.BaseHealth,
                _config.MaxArmorPenaltyPercent,
                _config.AllowedWeaponSubtypes != null ? _config.AllowedWeaponSubtypes.Count : 0,
                _config.LevelFeats != null ? _config.LevelFeats.Count : 0,
                _portraitId));
        }

        public void Unload()
        {
            try
            {
                if (_context != null && _context.GameApi != null)
                {
                    if (_context.GameApi.HumanCompanion != null)
                    {
                        _context.GameApi.HumanCompanion.CloseCompanionEquipmentWindow();
                    }
                    if (_context.GameApi.Companion != null)
                    {
                        _context.GameApi.Companion.UnregisterCompanionController(Id);
                    }
                }
            }
            catch { }

            _activeEntity = null;
            _lastSpawnedEfk = null;
            _lastSpawnedCharGuid = Guid.Empty;
            _blueprintBaseline = null;
            _lastSyncedPlayerLevel = -1;
            _playerWasStealthed = false;
            _aiUpdateErrorLogged = false;
            _retreatActive = false;
            _retreatMoveIssuedThisTurn = false;
            _inDoctorConversation = false;
            _injectedDoctorHubNodes.Clear();
            _suppressDeathGearDrop = false;
            _context = null;
            _config = null;
        }

        // =====================================================================
        // State Persistence Helpers
        // =====================================================================

        private static bool IsRecruited(UnderrailCompanionApi api) { return api.GetGlobalBool(KeyRecruited, false); }
        private static void SetRecruited(UnderrailCompanionApi api, bool val) { api.SetGlobalBool(KeyRecruited, val); }
        private static bool IsFollowing(UnderrailCompanionApi api) { return api.GetGlobalBool(KeyFollowing, false); }
        private static void SetFollowing(UnderrailCompanionApi api, bool val)
        {
            api.SetGlobalBool(KeyFollowing, val);
            _playerWasStealthed = false;
        }
        private static bool IsPassive(UnderrailCompanionApi api) { return api.GetGlobalBool(KeyPassive, false); }
        private static void SetPassive(UnderrailCompanionApi api, bool val) { api.SetGlobalBool(KeyPassive, val); }
        private static bool IsDowned(UnderrailCompanionApi api) { return api.GetGlobalBool(KeyDowned, false); }
        private static void SetDowned(UnderrailCompanionApi api, bool val) { api.SetGlobalBool(KeyDowned, val); }

        private static float GetSavedHpRatio(UnderrailCompanionApi api)
        {
            float r = api.GetGlobalFloat(KeyHpRatio, 1.0f);
            if (r <= 0f || r > 1.0f) return 1.0f;
            return r;
        }

        private static object GetCharacterFromEntity(UnderrailGameApi gameApi, UnderrailCompanionApi api, object entity)
        {
            if (entity == null) return null;
            object amc = api.GetAmcAspect(entity);
            return gameApi.GetCharacterFromAspect(amc);
        }

        private static void SaveCurrentHpRatio(UnderrailGameApi gameApi, UnderrailCompanionApi api, object entity)
        {
            object efk = GetCharacterFromEntity(gameApi, api, entity);
            if (efk == null || gameApi.IsCharacterDead(efk)) return;

            float cur, max;
            api.GetHealth(efk, out cur, out max);
            if (max > 0f && cur > 0f)
            {
                float ratio = Math.Max(0.01f, Math.Min(1.0f, cur / max));
                api.SetGlobalFloat(KeyHpRatio, ratio);
            }
        }

        private static void SaveWaitLocation(UnderrailCompanionApi api, string zoneName, string areaName, float x, float y, float z)
        {
            api.SetGlobalString(KeyWaitZone, zoneName ?? string.Empty);
            api.SetGlobalString(KeyWaitArea, areaName ?? string.Empty);
            api.SetGlobalFloat(KeyWaitX, x);
            api.SetGlobalFloat(KeyWaitY, y);
            api.SetGlobalFloat(KeyWaitZ, z);
        }

        private static void ClearWaitLocation(UnderrailCompanionApi api)
        {
            api.RemoveGlobalProperty(KeyWaitZone);
            api.RemoveGlobalProperty(KeyWaitArea);
            api.RemoveGlobalProperty(KeyWaitX);
            api.RemoveGlobalProperty(KeyWaitY);
            api.RemoveGlobalProperty(KeyWaitZ);
        }

        private static void SaveCompanionEquipmentAndInventory(UnderrailCompanionApi api, UnderrailHumanCompanionApi hc, object efk)
        {
            if (api == null || hc == null || efk == null) return;
            try
            {
                Dictionary<string, object> slots = hc.CaptureEquipmentSlots(efk);
                for (int i = 0; i < EquipSlotKeys.Length; i++)
                {
                    string key = EquipSlotKeys[i];
                    string propKey = KeyEquipPrefix + key;
                    object item;
                    if (slots.TryGetValue(key, out item) && item != null)
                    {
                        api.SetGlobalObject(propKey, item);
                    }
                    else
                    {
                        api.RemoveGlobalProperty(propKey);
                    }
                }

                object invSnapshot = hc.SnapshotInventory(efk);
                api.SetGlobalObject(KeyInventory, invSnapshot);
                api.SetGlobalBool(KeyGearInitialized, true);
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Warn("Failed to save companion equipment/inventory: " + ex.Message);
            }
        }

        private static void ClearSavedCompanionGear(UnderrailCompanionApi api)
        {
            for (int i = 0; i < EquipSlotKeys.Length; i++)
            {
                api.RemoveGlobalProperty(KeyEquipPrefix + EquipSlotKeys[i]);
            }
            api.RemoveGlobalProperty(KeyInventory);
        }

        private static bool NeedsStarterGear(UnderrailCompanionApi api, UnderrailHumanCompanionApi hc)
        {
            if (!api.GetGlobalBool(KeyGearInitialized, false)) return true;
            // A pre-recruitment save may already contain the previous default outfit.
            // Never reset a recruited companion's gear, including deliberately empty slots.
            if (IsRecruited(api) || _config.StarterWeaponPath != UnderrailHumanCompanionApi.Hawker5mm
                || _config.StarterArmorPath != UnderrailHumanCompanionApi.RathoundLeatherArmor) return false;
            // v1.17.3 already marked the 30-round kit as updated. Only migrate it to the new default.
            if (api.GetGlobalBool(KeyStarterGearUpdated, false))
            {
                var items = _config.StarterInventoryItems;
                if (items == null || items.Count != 1 || items[0] == null
                    || items[0].ItemPath != UnderrailHumanCompanionApi.Standard5mm
                    || items[0].Count != GunslingerAllyConfig.DefaultAmmoCount) return false;
            }
            foreach (string slot in EquipSlotKeys)
            {
                if (slot != "armor" && slot != "weapon0" && api.GetGlobalObject(KeyEquipPrefix + slot) != null) return false;
            }
            object weapon = api.GetGlobalObject(KeyEquipPrefix + "weapon0");
            object inventory = api.GetGlobalObject(KeyInventory);
            string armor = hc.GetItemDisplayName(api.GetGlobalObject(KeyEquipPrefix + "armor"));
            return (armor == "Shirt & Pants" && hc.GetItemDisplayName(weapon) == "Bieretta 99"
                    && hc.HasOriginalStarterSupplies(inventory))
                || (armor == "Rathound Leather Armor" && hc.HasDefaultHawkerSupplies(weapon, inventory));
        }

        private static void RestoreOrInitializeEquipment(UnderrailCompanionApi api, UnderrailHumanCompanionApi hc, object efk)
        {
            if (api == null || hc == null || efk == null) return;

            if (NeedsStarterGear(api, hc))
            {
                var starterSlots = new Dictionary<string, object>();
                object wep = null;
                if (!string.IsNullOrEmpty(_config.StarterWeaponPath))
                {
                    wep = hc.CreateItem(_config.StarterWeaponPath, 1);
                    if (wep != null) starterSlots["weapon0"] = wep;
                }
                if (!string.IsNullOrEmpty(_config.StarterArmorPath))
                {
                    object armor = hc.CreateItem(_config.StarterArmorPath, 1);
                    if (armor != null) starterSlots["armor"] = armor;
                }
                var supplies = new List<object>();
                if (_config.StarterInventoryItems != null)
                {
                    for (int i = 0; i < _config.StarterInventoryItems.Count; i++)
                    {
                        StarterItemEntry entry = _config.StarterInventoryItems[i];
                        if (entry == null || string.IsNullOrEmpty(entry.ItemPath)) continue;
                        int count = entry.Count;
                        if (string.Equals(_config.StarterWeaponPath, UnderrailHumanCompanionApi.Hawker5mm, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(entry.ItemPath, UnderrailHumanCompanionApi.Standard5mm, StringComparison.OrdinalIgnoreCase))
                        {
                            count -= hc.LoadHawkerMagazine(wep, count);
                        }
                        if (count <= 0) continue;
                        object item = hc.CreateItem(entry.ItemPath, count);
                        if (item != null) supplies.Add(item);
                    }
                }

                hc.ClearAllEquipmentAndInventory(efk);
                hc.ApplyEquipmentSlots(efk, starterSlots);
                foreach (object item in supplies) hc.AddItemToInventory(efk, item);
                SaveCompanionEquipmentAndInventory(api, hc, efk);
                api.SetGlobalBool(KeyStarterGearUpdated, true);
                return;
            }

            hc.ClearAllEquipmentAndInventory(efk);
            var savedSlots = new Dictionary<string, object>();
            for (int i = 0; i < EquipSlotKeys.Length; i++)
            {
                string key = EquipSlotKeys[i];
                object item = api.GetGlobalObject(KeyEquipPrefix + key);
                if (item != null) savedSlots[key] = item;
            }
            hc.ApplyEquipmentSlots(efk, savedSlots);

            object savedInv = api.GetGlobalObject(KeyInventory);
            if (savedInv != null)
            {
                hc.RestoreInventory(efk, savedInv);
            }
        }

        private static bool IsGauntletZone(string zoneName)
        {
            if (string.IsNullOrEmpty(zoneName)) return false;
            if (zoneName.Equals("cc_enterGauntlet", StringComparison.OrdinalIgnoreCase)) return true;
            if (zoneName.Equals("cc_gfin", StringComparison.OrdinalIgnoreCase)) return true;
            if (zoneName.Length == 5 &&
                zoneName.StartsWith("cc_g", StringComparison.OrdinalIgnoreCase) &&
                zoneName[4] >= '1' && zoneName[4] <= '8')
            {
                return true;
            }
            return false;
        }

        private static bool IsOurCompanionEntity(UnderrailCompanionApi api, object entity)
        {
            if (entity == null) return false;
            return api.GetEntityGuid(entity) == CompanionEntityGuid;
        }

        private static bool IsOurCompanionCharacter(UnderrailGameApi gameApi, UnderrailCompanionApi api, object efk)
        {
            if (efk == null) return false;
            if (_lastSpawnedEfk != null && ReferenceEquals(efk, _lastSpawnedEfk)) return true;
            if (_activeEntity != null)
            {
                object activeEfk = GetCharacterFromEntity(gameApi, api, _activeEntity);
                if (ReferenceEquals(efk, activeEfk)) return true;
            }
            if (_lastSpawnedCharGuid != Guid.Empty && api.GetCharacterGuid(efk) == _lastSpawnedCharGuid)
            {
                return true;
            }
            return false;
        }

        private static void PostLog(string message, byte r = 135, byte g = 215, byte b = 255)
        {
            if (_config != null && _config.ShowCombatLogMessages && _context != null && _context.GameApi != null)
            {
                _context.GameApi.PostCombatLog(message, r, g, b);
            }
        }

        // =====================================================================
        // Single-Active-Companion Automatic Swap Callback
        // =====================================================================

        private static void OnDismissedForAnotherCompanion(string newCompanionName)
        {
            try
            {
                if (_context == null || _config == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                if (api == null || !api.IsInitialized) return;

                if (!IsRecruited(api) || !IsFollowing(api)) return;

                hc.CloseCompanionEquipmentWindow();
                _retreatActive = false;
                _retreatMoveIssuedThisTurn = false;

                object current = FindCompanionInCurrentZone(api);
                if (current != null)
                {
                    SaveCurrentHpRatio(gameApi, api, current);
                    object amc = api.GetAmcAspect(current);
                    object efk = gameApi.GetCharacterFromAspect(amc);
                    if (efk != null && api.IsCharacterInStealth(efk))
                    {
                        api.TrySetCharacterStealth(current, amc, efk, false);
                    }
                    SaveCompanionEquipmentAndInventory(api, hc, efk);
                }

                SetFollowing(api, false);
                ClearWaitLocation(api);

                string curZone = api.GetCurrentZoneName();
                if (current != null)
                {
                    if (string.Equals(curZone, _config.HomeZone, StringComparison.OrdinalIgnoreCase))
                    {
                        ConfigureCompanionBehavior(api, hc, current, false);
                    }
                    else
                    {
                        api.DespawnEntity(current);
                        _activeEntity = null;
                    }
                }

                string msg = string.Format(
                    "{0} headed back to {1} to make room for {2}.",
                    _config.CompanionName,
                    _config.HomeDescription,
                    string.IsNullOrEmpty(newCompanionName) ? "your new companion" : newCompanionName);
                PostLog(msg, 220, 210, 140);
                _context.Logger.Info(msg);
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnDismissedForAnotherCompanion: " + ex);
            }
        }

        // =====================================================================
        // Zone / Load / Save Lifecycle
        // =====================================================================

        private static void OnLoadGamePostfix()
        {
            try
            {
                if (_context == null || _config == null) return;
                _context.GameApi.HumanCompanion.CloseCompanionEquipmentWindow();
                _activeEntity = null;
                _lastSyncedPlayerLevel = -1;
                _playerWasStealthed = false;
                _retreatActive = false;
                _retreatMoveIssuedThisTurn = false;
                HandleZoneReady("LoadGame");
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnLoadGamePostfix: " + ex);
            }
        }

        private static void OnZoneEnterPostfix()
        {
            try
            {
                if (_context == null || _config == null) return;
                _playerWasStealthed = false;
                _retreatActive = false;
                _retreatMoveIssuedThisTurn = false;
                HandleZoneReady("ZoneEnter");
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnZoneEnterPostfix: " + ex);
            }
        }

        // The Arena cutscene moves the player between two areas of the same zone.
        private static bool OnAreaTransitionPrefix(object __0, object __1)
        {
            try
            {
                if (_context == null || __0 == null || __1 == null) return true;
                UnderrailCompanionApi api = _context.GameApi.Companion;
                if (!IsArenaRing(api, __1) || !string.Equals(api.GetCurrentZoneName(), ArenaZoneName, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (IsOurCompanionEntity(api, __0)) return false;
                if (ReferenceEquals(__0, api.GetPlayerEntity()) && IsRecruited(api) && IsFollowing(api) && !IsDowned(api))
                {
                    WaitAtArenaReception(api, FindCompanionInCurrentZone(api));
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnAreaTransitionPrefix: " + ex);
            }
            return true;
        }

        private static bool IsArenaRing(UnderrailCompanionApi api, object area)
        {
            return area != null && string.Equals(api.GetEntityName(area), ArenaZoneName, StringComparison.OrdinalIgnoreCase);
        }

        private static void WaitAtArenaReception(UnderrailCompanionApi api, object companion)
        {
            object zone = api.GetCurrentZone();
            object area, pos;
            float x, y, z;
            if (api.FindWaypoint(zone, LanistaWaypoint, out area, out pos))
            {
                api.ReadVector3(pos, out x, out y, out z);
                x += 4f;
            }
            else
            {
                // Use the original map coordinates if the waypoint is unavailable during load.
                area = api.FindAreaByName(zone, ArenaReceptionArea);
                x = 14f;
                y = 13f;
                z = 0f;
            }

            UnderrailHumanCompanionApi hc = _context.GameApi.HumanCompanion;
            hc.CloseCompanionEquipmentWindow();
            SetFollowing(api, false);
            api.ClearActiveCompanionIf(CompanionId);
            SaveWaitLocation(api, ArenaZoneName, ArenaReceptionArea, x, y, z);
            if (companion != null)
            {
                ConfigureCompanionBehavior(api, hc, companion, false);
                api.MoveCharacterToArea(companion, area, api.CreateVector3(x, y, z));
            }
            PostLog(_config.CompanionName + " will wait near the Lanista until you return from the Arena.", 240, 210, 120);
        }

        private static void WaitAtGauntletReception(UnderrailCompanionApi api)
        {
            SetFollowing(api, false);
            api.ClearActiveCompanionIf(CompanionId);
            if (_hasLastGauntletReceptionPos && !string.IsNullOrEmpty(_lastGauntletReceptionArea))
            {
                SaveWaitLocation(api, GauntletReceptionZoneName, _lastGauntletReceptionArea,
                    _lastGauntletReceptionX, _lastGauntletReceptionY, _lastGauntletReceptionZ);
            }
            else
            {
                SaveWaitLocation(api, GauntletReceptionZoneName, string.Empty, -1f, -1f, 0f);
            }
            PostLog(_config.CompanionName + " cannot enter the Gauntlet and will wait for you at the Gauntlet reception.", 240, 210, 120);
        }

        private static void OnZoneExitPrefix(bool __0)
        {
            try
            {
                if (_context == null || _config == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                if (api == null || !api.IsInitialized) return;

                if (__0)
                {
                    hc.CloseCompanionEquipmentWindow();
                }

                string curZoneName = api.GetCurrentZoneName();
                object current = FindCompanionInCurrentZone(api);

                // Cache reception position when leaving cc13 in case next zone is a Gauntlet map
                if (__0) _hasLastGauntletReceptionPos = false;
                if (__0 && string.Equals(curZoneName, GauntletReceptionZoneName, StringComparison.OrdinalIgnoreCase))
                {
                    object anchor = current ?? api.GetPlayerEntity();
                    object anchorArea = anchor != null ? api.GetEntityArea(anchor) : null;
                    object anchorPos = anchor != null ? api.GetEntityPosition(anchor) : null;
                    if (anchorArea != null && anchorPos != null)
                    {
                        float rx, ry, rz;
                        api.ReadVector3(anchorPos, out rx, out ry, out rz);
                        _lastGauntletReceptionArea = api.GetEntityName(anchorArea);
                        _lastGauntletReceptionX = rx;
                        _lastGauntletReceptionY = ry;
                        _lastGauntletReceptionZ = rz;
                        _hasLastGauntletReceptionPos = true;
                    }
                }

                if (current == null)
                {
                    if (__0) _activeEntity = null;
                    return;
                }

                bool recruited = IsRecruited(api);
                bool following = IsFollowing(api);

                if (recruited)
                {
                    SaveCurrentHpRatio(gameApi, api, current);
                    object efk = GetCharacterFromEntity(gameApi, api, current);
                    SaveCompanionEquipmentAndInventory(api, hc, efk);
                }

                // Only despawn on actual zone transition (__0 == true), NOT during in-zone Save/Quicksave (__0 == false)
                if (__0 && (!recruited || following))
                {
                    api.DespawnEntity(current);
                    _activeEntity = null;
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnZoneExitPrefix: " + ex);
            }
        }

        private static void OnSaveGamePrefix()
        {
            try
            {
                if (_context == null || _config == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                if (api == null || !api.IsInitialized) return;

                object current = FindCompanionInCurrentZone(api);
                if (current != null && IsRecruited(api))
                {
                    SaveCurrentHpRatio(gameApi, api, current);
                    object efk = GetCharacterFromEntity(gameApi, api, current);
                    SaveCompanionEquipmentAndInventory(api, hc, efk);
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Warn("Error in OnSaveGamePrefix: " + ex.Message);
            }
        }

        private static void HandleZoneReady(string trigger)
        {
            UnderrailGameApi gameApi = _context.GameApi;
            UnderrailCompanionApi api = gameApi.Companion;
            UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
            if (api == null || !api.IsInitialized || hc == null || !hc.IsInitialized) return;

            string zoneName = api.GetCurrentZoneName();
            if (string.IsNullOrEmpty(zoneName)) return;

            bool recruited = IsRecruited(api);
            bool following = IsFollowing(api);
            bool downed = IsDowned(api);

            // Older saves store the former module ID as the active companion.
            if (string.Equals(api.GetActiveCompanionId(), "HumanCompanion", StringComparison.OrdinalIgnoreCase))
            {
                api.SetGlobalString(UnderrailCompanionApi.ActiveCompanionPropertyKey, CompanionId);
            }

            // Enforce single-active-companion invariant across saves
            if (recruited && following && !downed)
            {
                string activeId = api.GetActiveCompanionId();
                if (!string.IsNullOrEmpty(activeId) && !string.Equals(activeId, CompanionId, StringComparison.OrdinalIgnoreCase))
                {
                    following = false;
                    SetFollowing(api, false);
                    ClearWaitLocation(api);
                    _context.Logger.Info(string.Format(
                        "Companion '{0}' is currently active; keeping '{1}' stationed at {2}.",
                        activeId, _config.CompanionName, _config.HomeZone));
                }
                else if (string.IsNullOrEmpty(activeId))
                {
                    api.SetGlobalString(UnderrailCompanionApi.ActiveCompanionPropertyKey, CompanionId);
                }
            }

            bool atHome = string.Equals(zoneName, _config.HomeZone, StringComparison.OrdinalIgnoreCase);
            string waitZone = api.GetGlobalString(KeyWaitZone, string.Empty);
            object existing = FindCompanionInCurrentZone(api);
            if (IsGauntletZone(zoneName))
            {
                // Also handle older saves with a companion already inside the competition.
                if (existing != null)
                {
                    if (recruited && !downed)
                    {
                        SaveCurrentHpRatio(gameApi, api, existing);
                        SaveCompanionEquipmentAndInventory(api, hc, GetCharacterFromEntity(gameApi, api, existing));
                    }
                    api.DespawnEntity(existing);
                    _activeEntity = null;
                }
                if (recruited && !downed && (following || IsGauntletZone(waitZone)))
                {
                    WaitAtGauntletReception(api);
                }
                return;
            }

            if (recruited && !downed && string.Equals(zoneName, ArenaZoneName, StringComparison.OrdinalIgnoreCase))
            {
                object player = api.GetPlayerEntity();
                bool invalidWait = !following && string.Equals(waitZone, ArenaZoneName, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(api.GetGlobalString(KeyWaitArea), ArenaReceptionArea, StringComparison.OrdinalIgnoreCase);
                if ((following && player != null && IsArenaRing(api, api.GetEntityArea(player))) ||
                    (existing != null && IsArenaRing(api, api.GetEntityArea(existing))) || invalidWait)
                {
                    WaitAtArenaReception(api, existing);
                    following = false;
                    waitZone = ArenaZoneName;
                }
            }

            if (existing != null)
            {
                // A save can still contain a stationary copy at the previous home.
                bool staleHome = !atHome && (!recruited || (!following && string.IsNullOrEmpty(waitZone)));
                if (staleHome || downed || (recruited && following && api.IsPlayerInVehicle()))
                {
                    api.DespawnEntity(existing);
                    _activeEntity = null;
                }
                else
                {
                    _activeEntity = existing;
                    ConfigureExistingCompanion(gameApi, api, hc, existing, recruited, following);
                    return;
                }
            }

            if (downed) return;

            // Unrecruited companions wait at home even if the dog is active.
            if (!recruited)
            {
                if (atHome)
                {
                    SpawnCompanionAtHome(gameApi, api, hc, false);
                }
                return;
            }

            // Recruited & Following
            if (following)
            {
                if (api.IsPlayerInVehicle())
                {
                    return;
                }

                SpawnCompanionNearPlayer(gameApi, api, hc, true);
                return;
            }

            // Recruited & Waiting
            if (string.IsNullOrEmpty(waitZone))
            {
                if (atHome)
                {
                    SpawnCompanionAtHome(gameApi, api, hc, true);
                }
            }
            else if (string.Equals(zoneName, waitZone, StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(waitZone, GauntletReceptionZoneName, StringComparison.OrdinalIgnoreCase) &&
                    string.IsNullOrEmpty(api.GetGlobalString(KeyWaitArea, string.Empty)))
                {
                    SpawnCompanionNearPlayer(gameApi, api, hc, false);
                }
                else
                {
                    SpawnCompanionAtWaitPoint(gameApi, api, hc);
                }
            }
        }

        private static object FindCompanionInCurrentZone(UnderrailCompanionApi api)
        {
            object zone = api.GetCurrentZone();
            if (zone == null) return null;
            List<object> list = api.FindEntitiesByGuid(zone, CompanionEntityGuid);
            object found = list.Count > 0 ? list[0] : null;
            if (found != null)
            {
                _activeEntity = found;
            }
            else if (_activeEntity != null)
            {
                object area = api.GetEntityArea(_activeEntity);
                if (area == null) _activeEntity = null;
            }
            return found;
        }

        // =====================================================================
        // Spawning & Configuration
        // =====================================================================

        private static bool FindHomeSpot(UnderrailCompanionApi api, object zone, out object area, out object pos)
        {
            if (string.Equals(_config.HomeZone, GunslingerAllyConfig.CantinaZone, StringComparison.OrdinalIgnoreCase))
            {
                // The waypoint remains available even if Vencel has moved or died.
                if (api.FindWaypoint(zone, VencelWaypoint, out area, out pos))
                {
                    float x, y, z;
                    api.ReadVector3(pos, out x, out y, out z);
                    pos = api.CreateVector3(x + 1f, y, z);
                    return true;
                }
                _context.Logger.Warn("Missing waypoint '" + VencelWaypoint + "'; using the zone fallback.");
            }

            if (api.FindWaypoint(zone, "start", out area, out pos)) return true;

            object player = api.GetPlayerEntity();
            if (player != null)
            {
                area = api.GetEntityArea(player);
                pos = api.GetEntityPosition(player);
            }
            return area != null && pos != null;
        }

        private static void SpawnCompanionAtHome(UnderrailGameApi gameApi, UnderrailCompanionApi api, UnderrailHumanCompanionApi hc, bool recruited)
        {
            object zone = api.GetCurrentZone();
            if (zone == null) return;

            object area, pos;
            if (!FindHomeSpot(api, zone, out area, out pos))
            {
                _context.Logger.Error("No valid companion spawn position in " + _config.HomeZone);
                return;
            }

            object entity = api.InstantiateBlueprint(_config.BlueprintPath, CompanionEntityGuid);
            if (entity == null)
            {
                _context.Logger.Error("Failed to instantiate human companion blueprint: " + _config.BlueprintPath);
                return;
            }

            ConfigureFreshCompanion(gameApi, api, hc, entity, recruited, false);
            api.PlaceEntityInArea(area, entity, pos);
            _activeEntity = entity;
            _context.Logger.Info(string.Format("Spawned '{0}' in '{1}' at {2}.",
                recruited ? _config.CompanionName : _config.UnrecruitedName, _config.HomeZone, api.GetEntityPosition(entity)));
        }

        private static void SpawnCompanionNearPlayer(UnderrailGameApi gameApi, UnderrailCompanionApi api, UnderrailHumanCompanionApi hc, bool following)
        {
            object player = api.GetPlayerEntity();
            if (player == null) return;
            object area = api.GetEntityArea(player);
            object playerPos = api.GetEntityPosition(player);
            if (area == null || playerPos == null) return;

            object entity = api.InstantiateBlueprint(_config.BlueprintPath, CompanionEntityGuid);
            if (entity == null) return;

            ConfigureFreshCompanion(gameApi, api, hc, entity, true, following);
            api.PlaceEntityInArea(area, entity, playerPos);
            _activeEntity = entity;
        }

        private static void SpawnCompanionAtWaitPoint(UnderrailGameApi gameApi, UnderrailCompanionApi api, UnderrailHumanCompanionApi hc)
        {
            object zone = api.GetCurrentZone();
            if (zone == null) return;

            string waitAreaName = api.GetGlobalString(KeyWaitArea, null);
            float wx = api.GetGlobalFloat(KeyWaitX, -1f);
            float wy = api.GetGlobalFloat(KeyWaitY, -1f);
            float wz = api.GetGlobalFloat(KeyWaitZ, 0f);

            object area = api.FindAreaByName(zone, waitAreaName);
            object pos = null;
            if (area != null && wx >= 0f && wy >= 0f)
            {
                pos = api.CreateVector3(wx, wy, wz);
            }
            if (area == null || pos == null)
            {
                // Never fall back to the player's position inside the ring.
                if (string.Equals(api.GetCurrentZoneName(), ArenaZoneName, StringComparison.OrdinalIgnoreCase)) return;
                object player = api.GetPlayerEntity();
                if (player == null) return;
                area = api.GetEntityArea(player);
                pos = api.GetEntityPosition(player);
            }
            if (area == null || pos == null) return;

            object entity = api.InstantiateBlueprint(_config.BlueprintPath, CompanionEntityGuid);
            if (entity == null) return;

            ConfigureFreshCompanion(gameApi, api, hc, entity, true, false);
            api.PlaceEntityInArea(area, entity, pos);
            _activeEntity = entity;
        }

        private static void ConfigureFreshCompanion(
            UnderrailGameApi gameApi,
            UnderrailCompanionApi api,
            UnderrailHumanCompanionApi hc,
            object entity,
            bool recruited,
            bool following)
        {
            hc.RemoveBlueprintOverrides(entity);
            string displayName = recruited ? _config.CompanionName : _config.UnrecruitedName;
            api.SetEntityName(entity, displayName);

            object amc = api.GetAmcAspect(entity);
            object efk = gameApi.GetCharacterFromAspect(amc);
            if (efk != null)
            {
                if (_blueprintBaseline == null)
                {
                    _blueprintBaseline = api.CaptureBaseStatsSnapshot(efk);
                }

                api.SetCharacterName(efk, displayName);
                api.SetCharacterFaction(efk, recruited ? gameApi.PlayerFactionId : SgsFriendlyFactionId, 0);
                api.SetCharacterPersonalRelation(efk, gameApi.PlayerFactionId, 3);
                api.SetCharacterFlag(efk, UnderrailGameApi.VanillaIgnorePlayerFriendlyFireFlag, true);
                api.SetCompanionPassive(entity, efk, !recruited || IsPassive(api));

                _lastSpawnedEfk = efk;
                _lastSpawnedCharGuid = api.GetCharacterGuid(efk);

                // Equipment & inventory first, then stats/feats/visuals
                RestoreOrInitializeEquipment(api, hc, efk);

                int targetLevel = ComputeTargetLevel(api);
                float hpRatio = _config.HealOnZoneTransition ? 1.0f : GetSavedHpRatio(api);
                ApplyStatsAndFeats(api, hc, efk, targetLevel, hpRatio);
                if (recruited && _config.MatchPlayerStealth)
                {
                    api.EnsureStealthAbility(efk);
                }
                _lastSyncedPlayerLevel = api.GetPlayerLevel();
            }

            // Player-style dynamic modular visuals (armor/weapon/gender sprites!)
            hc.SetHumanVisualModel(amc, _config.IsFemale(), _portraitId);

            // Wire native dialogue & speech aspects
            api.AttachDialogAspect(entity, GunslingerAllyDialogBuilder.DialogModelName, GunslingerAllyDialogBuilder.ActorId);
            api.EnsureSpeechAspect(entity);

            // Configure humanoid AI & FollowTarget
            ConfigureCompanionBehavior(api, hc, entity, recruited && following);
        }

        private static void ConfigureExistingCompanion(
            UnderrailGameApi gameApi,
            UnderrailCompanionApi api,
            UnderrailHumanCompanionApi hc,
            object entity,
            bool recruited,
            bool following)
        {
            bool hadBlueprintOverrides = hc.RemoveBlueprintOverrides(entity);
            string displayName = recruited ? _config.CompanionName : _config.UnrecruitedName;
            api.SetEntityName(entity, displayName);

            object amc = api.GetAmcAspect(entity);
            object efk = gameApi.GetCharacterFromAspect(amc);
            if (efk != null)
            {
                if (_blueprintBaseline == null)
                {
                    _blueprintBaseline = api.CaptureBaseStatsSnapshot(efk);
                }

                api.SetCharacterName(efk, displayName);
                api.SetCharacterFaction(efk, recruited ? gameApi.PlayerFactionId : SgsFriendlyFactionId, 0);
                api.SetCharacterPersonalRelation(efk, gameApi.PlayerFactionId, 3);
                api.SetCharacterFlag(efk, UnderrailGameApi.VanillaIgnorePlayerFriendlyFireFlag, true);
                api.SetCompanionPassive(entity, efk, !recruited || IsPassive(api));

                _lastSpawnedEfk = efk;
                _lastSpawnedCharGuid = api.GetCharacterGuid(efk);

                // Older saves can contain a soldier whose area activation just replaced the saved gear.
                if ((!recruited && NeedsStarterGear(api, hc))
                    || (hadBlueprintOverrides && api.GetGlobalObject(KeyInventory) != null))
                {
                    RestoreOrInitializeEquipment(api, hc, efk);
                }

                int targetLevel = ComputeTargetLevel(api);
                float cur, max;
                api.GetHealth(efk, out cur, out max);
                float hpRatio = (max > 0f && cur > 0f) ? Math.Max(0.01f, Math.Min(1.0f, cur / max)) : 1.0f;
                ApplyStatsAndFeats(api, hc, efk, targetLevel, hpRatio);
                if (recruited && _config.MatchPlayerStealth)
                {
                    api.EnsureStealthAbility(efk);
                }
                _lastSyncedPlayerLevel = api.GetPlayerLevel();
            }

            hc.SetHumanVisualModel(amc, _config.IsFemale(), _portraitId);
            api.AttachDialogAspect(entity, GunslingerAllyDialogBuilder.DialogModelName, GunslingerAllyDialogBuilder.ActorId);
            api.EnsureSpeechAspect(entity);
            ConfigureCompanionBehavior(api, hc, entity, recruited && following);
        }

        private static void ConfigureCompanionBehavior(UnderrailCompanionApi api, UnderrailHumanCompanionApi hc, object entity, bool shouldFollow)
        {
            object bm6 = api.GetAiAspect(entity);
            if (bm6 == null) return;

            hc.ConfigureHumanCombatAi(bm6, _config.KiteDistance, true);

            object props = api.GetAiProperties(bm6);
            if (props != null)
            {
                // The soldier AI otherwise tries EnterStealth as soon as recruitment grants the ability.
                api.SetProperty(props, "DisableAutoStealth", true);
                api.SetProperty(props, AiPropFollowDistance, _config.FollowDistance);
                if (shouldFollow)
                {
                    api.SetProperty(props, AiPropFollowTarget, "player");
                }
                else
                {
                    api.RemoveProperty(props, AiPropFollowTarget);
                }
            }

            api.InjectFollowTargetBehavior(bm6, FollowTargetPriority, FollowTargetMargin);
        }

        private static int ComputeTargetLevel(UnderrailCompanionApi api)
        {
            int baseLvl = _config.BaseLevel < 1 ? 1 : _config.BaseLevel;
            if (!_config.ScaleWithPlayerLevel) return baseLvl;
            int playerLvl = api.GetPlayerLevel();
            return Math.Max(baseLvl, playerLvl);
        }

        private static CompanionStatsSpec BuildStatsSpec()
        {
            var skillOverrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var scalingSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_config.BaseSkills != null)
            {
                for (int i = 0; i < _config.BaseSkills.Count; i++)
                {
                    HumanSkillEntry entry = _config.BaseSkills[i];
                    if (entry == null || string.IsNullOrEmpty(entry.Skill)) continue;
                    skillOverrides[entry.Skill] = Math.Max(0, entry.BaseValue);
                    if (entry.ScalePerLevel) scalingSkills.Add(entry.Skill);
                }
            }

            return new CompanionStatsSpec
            {
                BaseLevel = _config.BaseLevel,
                BaseHealth = _config.BaseHealth,
                SkillPointsPerLevel = _config.SkillPointsPerLevel,
                EnableAbilityPointProgression = _config.EnableAbilityPointProgression,
                AbilityPointOrder = _config.AbilityPointOrder != null
                    ? new List<string>(_config.AbilityPointOrder)
                    : GunslingerAllyConfig.CreateDefaultAbilityPointOrder(),
                HealthMultiplier = _config.HealthMultiplier,
                AbilityOverrides = _config.BaseAbilities != null ? _config.BaseAbilities.ToOverrideDictionary() : null,
                SkillOverrides = skillOverrides,
                ScalingSkills = scalingSkills,
                ZeroUnlistedSkills = true
            };
        }

        private static void ApplyStatsAndFeats(
            UnderrailCompanionApi api,
            UnderrailHumanCompanionApi hc,
            object efk,
            int targetLevel,
            float hpRatio)
        {
            if (efk == null || _blueprintBaseline == null) return;

            // Apply level, abilities, skills, and player-style MaxHP
            CompanionStatsSpec spec = BuildStatsSpec();
            api.ApplyCompanionStats(efk, _blueprintBaseline, spec, targetLevel, hpRatio);

            // Grant all archetype feats unlocked up to targetLevel
            if (_config.LevelFeats != null)
            {
                var unlockedFeats = new List<string>();
                for (int i = 0; i < _config.LevelFeats.Count; i++)
                {
                    LevelFeatEntry entry = _config.LevelFeats[i];
                    if (entry != null && entry.Level <= targetLevel && !string.IsNullOrEmpty(entry.Feat))
                    {
                        unlockedFeats.Add(entry.Feat);
                    }
                }
                hc.SyncCharacterFeats(efk, unlockedFeats);
            }

            hc.RecalculateCharacter(efk);
            // Preserve hpRatio cleanly after feat/equipment recalculation (OnRecalcHealthPrefix enforces BaseHealth)
            api.SetHealthRatio(efk, hpRatio);
        }

        // =====================================================================
        // Harmony Hooks: AI, Smooth Following, Stealth Sync, Combat Retreat
        // =====================================================================

        private static void OnAiCreateBehaviorPostfix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return;
                UnderrailCompanionApi api = _context.GameApi.Companion;
                object entity = api.GetEntityFromAi(__instance);
                if (!IsOurCompanionEntity(api, entity)) return;

                object efk = GetCharacterFromEntity(_context.GameApi, api, entity);
                api.SyncPassiveBehavior(__instance, efk);
                api.InjectFollowTargetBehavior(__instance, FollowTargetPriority, FollowTargetMargin);
            }
            catch { }
        }

        private static void OnFollowTargetStartActionPostfix(object __instance, object __result)
        {
            try
            {
                if (_context == null || _config == null || __instance == null || __result == null) return;
                UnderrailCompanionApi api = _context.GameApi.Companion;
                object entity = api.GetEntityFromBehavior(__instance);
                if (IsOurCompanionEntity(api, entity))
                {
                    api.SetMoveActionMaxRepaths(__result, 0);
                }
            }
            catch { }
        }

        private static void OnAiUpdateTickPostfix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                object entity = api.GetEntityFromAi(__instance);
                if (!IsOurCompanionEntity(api, entity)) return;
                if (!IsRecruited(api)) return;

                object amc = api.GetAmcAspect(entity);
                object efk = gameApi.GetCharacterFromAspect(amc);
                if (efk == null || gameApi.IsCharacterDead(efk)) return;

                // Level-up sync when player levels up
                if (_config.ScaleWithPlayerLevel)
                {
                    int playerLvl = api.GetPlayerLevel();
                    if (playerLvl > 0 && playerLvl != _lastSyncedPlayerLevel)
                    {
                        _lastSyncedPlayerLevel = playerLvl;
                        int targetLvl = ComputeTargetLevel(api);
                        float cur, max;
                        api.GetHealth(efk, out cur, out max);
                        float ratio = (max > 0f && cur > 0f) ? Math.Max(0.01f, Math.Min(1.0f, cur / max)) : 1.0f;
                        ApplyStatsAndFeats(api, hc, efk, targetLvl, ratio);
                        PostLog(string.Format("{0} reached Level {1}!", _config.CompanionName, targetLvl), 160, 235, 160);
                    }
                }

                // Keep stealth changes from locking equipment while the player is managing gear.
                if (_config.MatchPlayerStealth && hc.ActiveCompanionWindow == null && IsFollowing(api)
                    && api.HasStealthApi && !gameApi.IsInCombat() && !api.IsCharacterInCombat(efk))
                {
                    bool playerStealthed = api.IsPlayerInStealth();
                    // A failed or interrupted action must not suppress the next synchronization attempt.
                    bool entering = playerStealthed && !_playerWasStealthed;
                    _playerWasStealthed = playerStealthed;
                    if (api.IsCharacterInStealth(efk) != playerStealthed)
                    {
                        api.TrySetCharacterStealth(entity, amc, efk, playerStealthed, entering);
                    }
                }
            }
            catch (Exception ex)
            {
                if (_context != null && !_aiUpdateErrorLogged)
                {
                    _aiUpdateErrorLogged = true;
                    _context.Logger.Error("Failed to synchronize companion level or stealth.", ex);
                }
            }
        }

        // efk::k() rebuilds a6 from Strength before gear bonuses and the native encumbrance check.
        private static void OnRecalcCarryWeightPostfix(object __instance, ref int ___a6)
        {
            if (_config == null || !ReferenceEquals(__instance, _lastSpawnedEfk)) return;
            ___a6 = Math.Max(1, ___a6 - _config.CarryWeightReduction);
        }

        private static bool OnRecalcHealthPrefix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || _config.BaseHealth <= 0 || __instance == null) return true;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                if (api == null || !api.IsInitialized) return true;

                object ownerEfk = api.GetCharacterFromCombatStats(__instance);
                if (!IsOurCompanionCharacter(gameApi, api, ownerEfk)) return true;

                if (api.RecalculateHealthWithPlayerFormula(__instance, _config.BaseHealth, _config.HealthMultiplier))
                {
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static void OnStartCombatPrefix()
        {
            try
            {
                if (_context == null || _config == null) return;
                _context.GameApi.HumanCompanion.CloseCompanionEquipmentWindow();
                if (!_context.GameApi.IsInCombat())
                {
                    _retreatActive = false;
                    _retreatMoveIssuedThisTurn = false;
                }
            }
            catch { }
        }

        private static void OnEndCombatPostfix()
        {
            try
            {
                _retreatActive = false;
                _retreatMoveIssuedThisTurn = false;
                if (_context == null || _config == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                object current = FindCompanionInCurrentZone(api);
                if (current != null && IsRecruited(api))
                {
                    SaveCurrentHpRatio(gameApi, api, current);
                    object efk = GetCharacterFromEntity(gameApi, api, current);
                    SaveCompanionEquipmentAndInventory(api, hc, efk);
                }
            }
            catch { }
        }

        private static void OnPlayfieldKeyDownPostfix(object __instance, object __1)
        {
            try
            {
                if (_context == null || _config == null || __1 == null || string.IsNullOrEmpty(_config.RetreatHotkey)) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                if (!api.HasHotkeyApi || !gameApi.IsInCombat()) return;
                if (api.IsHotkeyInputBlocked(__instance)) return;

                string pressedKey;
                bool hasModifiers;
                if (!api.TryReadKeyEvent(__1, out pressedKey, out hasModifiers) || hasModifiers) return;
                if (!string.Equals(pressedKey, _config.RetreatHotkey.Trim(), StringComparison.OrdinalIgnoreCase)) return;

                if (!IsRecruited(api) || !IsFollowing(api) || IsDowned(api)) return;

                object comp = FindCompanionInCurrentZone(api);
                if (comp == null) return;
                object efk = GetCharacterFromEntity(gameApi, api, comp);
                if (efk == null || gameApi.IsCharacterDead(efk)) return;

                _retreatActive = !_retreatActive;
                _retreatMoveIssuedThisTurn = false;
                if (_retreatActive)
                {
                    object bm6 = api.GetAiAspect(comp);
                    api.ResetCombatTactic(bm6);
                    api.NotifyRecall(comp);

                    if (!string.IsNullOrEmpty(_config.RetreatPlayerBark))
                    {
                        object player = api.GetPlayerEntity();
                        if (player != null)
                        {
                            api.EnsureSpeechAspect(player);
                            object playerAmc = api.GetAmcAspect(player);
                            string line = _config.RetreatPlayerBark.Replace("{0}", _config.CompanionName);
                            if (playerAmc != null) gameApi.SpeakOverhead(playerAmc, line, true);
                        }
                    }
                    PostLog(_config.CompanionName + " is falling back to your side!", 240, 220, 120);
                }
                else
                {
                    PostLog(_config.CompanionName + " is resuming normal combat.", 150, 230, 160);
                }
            }
            catch { }
        }

        private static bool OnAiCombatUpdatePrefix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return true;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                if (!api.HasCombatRetreatApi || (!_retreatActive && !api.IsPassiveCompanionAi(__instance))) return true;

                object entity = api.GetEntityFromAi(__instance);
                if (!IsOurCompanionEntity(api, entity)) return true;

                object efk = GetCharacterFromEntity(gameApi, api, entity);
                if (efk == null || gameApi.IsCharacterDead(efk)) return true;
                if (api.IsCharacterFeared(efk) || api.IsCharacterIncapacitated(efk)) return true;

                object combatant;
                bool isTurnActive;
                if (!api.IsCharactersCombatTurn(efk, out combatant, out isTurnActive))
                {
                    _retreatMoveIssuedThisTurn = false;
                    return true;
                }
                if (!isTurnActive) return false;

                // Hold fire on passive turns, but still allow an explicit retreat order.
                api.ResetCombatTactic(__instance);
                if (_retreatActive && api.IsEntityExecutingAction(entity)) return false;

                if (!_retreatActive || _retreatMoveIssuedThisTurn)
                {
                    api.EndCombatTurn(combatant);
                    _retreatMoveIssuedThisTurn = false;
                    return false;
                }

                object player = api.GetPlayerEntity();
                object playerArea = player != null ? api.GetEntityArea(player) : null;
                object compArea = api.GetEntityArea(entity);
                object playerPos = player != null ? api.GetEntityPosition(player) : null;
                object compPos = api.GetEntityPosition(entity);

                if (player == null || playerArea == null || !ReferenceEquals(playerArea, compArea) ||
                    playerPos == null || compPos == null)
                {
                    api.EndCombatTurn(combatant);
                    return false;
                }

                float px, py, pz, cx, cy, cz;
                api.ReadVector3(playerPos, out px, out py, out pz);
                api.ReadVector3(compPos, out cx, out cy, out cz);
                float dist = (float)Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));

                if (dist > 2.2f)
                {
                    if (api.TryIssueCombatMoveNear(entity, playerArea, playerPos))
                    {
                        _retreatMoveIssuedThisTurn = true;
                        return false;
                    }
                }

                api.EndCombatTurn(combatant);
                _retreatMoveIssuedThisTurn = false;
                return false;
            }
            catch
            {
                return true;
            }
        }

        // =====================================================================
        // Vehicles (Jet Ski)
        // =====================================================================

        private static void OnMountVehiclePostfix(object __instance)
        {
            try
            {
                if (_context == null || _config == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                if (api == null || !IsRecruited(api) || !IsFollowing(api)) return;

                object player = api.GetPlayerEntity();
                if (player == null) return;
                object playerAmc = api.GetAmcAspect(player);
                if (!ReferenceEquals(__instance, playerAmc)) return;
                if (!api.IsPlayerInVehicle()) return;

                hc.CloseCompanionEquipmentWindow();
                object comp = FindCompanionInCurrentZone(api);
                if (comp != null)
                {
                    SaveCurrentHpRatio(gameApi, api, comp);
                    object efk = GetCharacterFromEntity(gameApi, api, comp);
                    SaveCompanionEquipmentAndInventory(api, hc, efk);
                    api.DespawnEntity(comp);
                    _activeEntity = null;
                }
            }
            catch { }
        }

        private static void OnDisembarkVehiclePostfix()
        {
            try
            {
                if (_context == null || _config == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                if (api == null || !IsRecruited(api) || !IsFollowing(api) || IsDowned(api)) return;
                if (api.IsPlayerInVehicle()) return;

                object existing = FindCompanionInCurrentZone(api);
                if (existing == null)
                {
                    HandleZoneReady("Disembark");
                }
            }
            catch { }
        }

        // =====================================================================
        // Death, Loot Protection & False Game-Over Guard
        // =====================================================================

        private static bool OnPlayerDeathEventPrefix(object __0)
        {
            try
            {
                if (_context == null || _config == null || __0 == null) return true;
                UnderrailCompanionApi api = _context.GameApi.Companion;
                if (api != null && api.IsNonPlayerDeathInPlayerFaction(__0))
                {
                    _context.Logger.Info("Suppressed false player-death Game Over trigger for companion in 'player' faction.");
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static void OnCharacterDiePostfix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                if (!IsOurCompanionCharacter(gameApi, api, __instance)) return;

                hc.CloseCompanionEquipmentWindow();
                _retreatActive = false;
                _retreatMoveIssuedThisTurn = false;

                if (!_config.DropGearOnDeath)
                {
                    // Preserve latest gear/ammo safely in save properties for doctor revival!
                    SaveCompanionEquipmentAndInventory(api, hc, __instance);
                }

                SetDowned(api, true);
                api.SetGlobalFloat(KeyHpRatio, 1.0f);
                _suppressDeathGearDrop = !_config.DropGearOnDeath;

                string msg = _config.DropGearOnDeath
                    ? _config.CompanionName + " has fallen in combat! Recover their gear and visit any doctor to revive them."
                    : _config.CompanionName + " has fallen in combat! Their gear is safe — visit any doctor to revive them.";
                PostLog(msg, 255, 110, 110);
                _context.Logger.Info("Human companion '" + _config.CompanionName + "' fell in combat.");
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnCharacterDiePostfix: " + ex);
            }
        }

        private static void OnGenerateDeathLootPostfix(object __0, IList __result)
        {
            try
            {
                if (_context == null || _config == null || __0 == null || __result == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                if (!IsOurCompanionCharacter(gameApi, api, __0)) return;

                // Always suppress vanilla blueprint drops (no farming!)
                __result.Clear();

                if (_config.DropGearOnDeath && !_suppressDeathGearDrop)
                {
                    int moved = hc.MoveAllCompanionGearAndInventoryToList(__0, __result);
                    ClearSavedCompanionGear(api);
                    _context.Logger.Info(string.Format("Companion '{0}' dropped {1} personal item(s) on death.", _config.CompanionName, moved));
                }
                else
                {
                    _context.Logger.Info(string.Format("Companion '{0}' gear preserved safely for doctor revival (corpse loot suppressed).", _config.CompanionName));
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnGenerateDeathLootPostfix: " + ex);
            }
        }

        // =====================================================================
        // Equipment Window UI & Archetype Restriction Hooks
        // =====================================================================

        private static void OnEvhUpdateTitlePostfix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return;
                UnderrailHumanCompanionApi hc = _context.GameApi.HumanCompanion;
                if (hc.IsCompanionEquipmentWindow(__instance))
                {
                    hc.UpdateCompanionWindowTitle(__instance, _config.CompanionName + "'s Gear");
                }
            }
            catch { }
        }

        private static bool OnEvhItemMouseClickPrefix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return true;
                UnderrailHumanCompanionApi hc = _context.GameApi.HumanCompanion;
                if (hc.IsCompanionEquipmentWindow(__instance))
                {
                    // Prevent right-click "Use/Consume" from applying to the player; drag-and-drop & shift-click remain active.
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool OnOpenPlayerInventoryPrefix(object __instance)
        {
            if (_context == null) return true;
            UnderrailHumanCompanionApi hc = _context.GameApi.HumanCompanion;
            if (hc.ActiveCompanionWindow == null) return true;

            // The normal open path first closes conflicting windows, including inventory.
            if (!hc.OpenPairedPlayerInventory(__instance))
            {
                _context.Logger.Warn("Could not reopen the player inventory alongside companion gear.");
            }
            return false;
        }

        private static bool OnEscapeWindowPrefix(object __instance)
        {
            if (_context == null) return true;
            UnderrailHumanCompanionApi hc = _context.GameApi.HumanCompanion;
            if (hc.ActiveCompanionWindow == null || hc.IsPlayerInventoryOpen(__instance)) return true;

            // With only companion gear left, Escape would otherwise open the pause menu.
            hc.CloseCompanionEquipmentWindow();
            return false;
        }

        private static void OnCloseConflictingWindowsPostfix(object __instance)
        {
            if (_context == null) return;
            UnderrailHumanCompanionApi hc = _context.GameApi.HumanCompanion;
            if (hc.ActiveCompanionWindow != null && !hc.IsPlayerInventoryOpen(__instance))
                hc.CloseCompanionEquipmentWindow();
        }

        private static bool OnItemTransferPrefix(object __0, object __1, object __2, ref bool __result)
        {
            try
            {
                if (_context == null || _config == null || __1 == null || __2 == null) return true;
                UnderrailHumanCompanionApi hc = _context.GameApi.HumanCompanion;
                if (hc == null || hc.ActiveCompanionWindow == null) return true;

                CompanionGearSlotKind dstKind = hc.ClassifySlotInCompanionWindow(__1);
                if (dstKind == CompanionGearSlotKind.None) return true;

                // Enforce archetype weapon restrictions
                if (dstKind == CompanionGearSlotKind.Weapon && hc.IsWeaponItem(__2))
                {
                    if (_config.AllowedWeaponSubtypes != null && _config.AllowedWeaponSubtypes.Count > 0)
                    {
                        string subtype = hc.GetWeaponSubtypeName(__2);
                        bool allowed = false;
                        if (!string.IsNullOrEmpty(subtype))
                        {
                            for (int i = 0; i < _config.AllowedWeaponSubtypes.Count; i++)
                            {
                                if (string.Equals(_config.AllowedWeaponSubtypes[i], subtype, StringComparison.OrdinalIgnoreCase))
                                {
                                    allowed = true;
                                    break;
                                }
                            }
                        }

                        if (!allowed)
                        {
                            string itemName = hc.GetItemDisplayName(__2);
                            PostLog(string.Format(
                                "{0} ({1}) cannot equip '{2}' — only Pistols are allowed for this archetype.",
                                _config.CompanionName, _config.Archetype, itemName), 255, 160, 90);
                            __result = false;
                            return false;
                        }
                    }
                }

                // Enforce archetype armor penalty restriction
                if (dstKind == CompanionGearSlotKind.Armor && hc.IsArmorItem(__2))
                {
                    int penalty = hc.GetArmorPenaltyPercent(__2);
                    if (penalty > _config.MaxArmorPenaltyPercent)
                    {
                        string itemName = hc.GetItemDisplayName(__2);
                        PostLog(string.Format(
                            "{0} ({1}) cannot wear '{2}' (Armor Penalty {3}% exceeds max {4}%).",
                            _config.CompanionName, _config.Archetype, itemName, penalty, _config.MaxArmorPenaltyPercent), 255, 160, 90);
                        __result = false;
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Warn("Error in OnItemTransferPrefix: " + ex.Message);
            }
            return true;
        }

        private static void OnItemTransferPostfix(object __0, object __1, bool __result)
        {
            try
            {
                if (!__result || _context == null || _config == null) return;
                UnderrailCompanionApi api = _context.GameApi.Companion;
                UnderrailHumanCompanionApi hc = _context.GameApi.HumanCompanion;
                if (hc == null || hc.ActiveCompanionWindow == null) return;

                CompanionGearSlotKind srcKind = hc.ClassifySlotInCompanionWindow(__0);
                CompanionGearSlotKind dstKind = hc.ClassifySlotInCompanionWindow(__1);
                if (srcKind == CompanionGearSlotKind.None && dstKind == CompanionGearSlotKind.None) return;

                object comp = FindCompanionInCurrentZone(api);
                if (comp == null) return;
                object amc = api.GetAmcAspect(comp);
                object efk = _context.GameApi.GetCharacterFromAspect(amc);
                if (efk == null) return;

                hc.SelectPrimaryWeapon(efk);
                hc.RecalculateCharacter(efk);
                hc.RefreshCharacterVisuals(amc);
                hc.UpdateCompanionWindowTitle(hc.ActiveCompanionWindow, _config.CompanionName + "'s Gear");
                SaveCompanionEquipmentAndInventory(api, hc, efk);
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Warn("Error in OnItemTransferPostfix: " + ex.Message);
            }
        }

        // =====================================================================
        // Dialogues & Universal Quest-Safe Doctor Revival
        // =====================================================================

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
            try
            {
                if (_context == null || _config == null) return true;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                if (api == null || !api.IsInitialized) return true;

                if (string.Equals(__0, GunslingerAllyDialogBuilder.DialogModelName, StringComparison.Ordinal) ||
                    IsOurCompanionEntity(api, __2))
                {
                    object dialog = BuildLiveCompanionDialog(gameApi, api, __2);
                    if (dialog != null)
                    {
                        _inDoctorConversation = false;
                        object ret = api.StartDialogByModelMethod.Invoke(__instance, new object[]
                        {
                            dialog, __1, __2, __3, __4, __5, __6, __7, __8, __9
                        });
                        __result = ret is bool && (bool)ret;
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnStartDialogByNamePrefix: " + ex);
            }
            return true;
        }

        private static void OnStartDialogByModelPrefix(object __0, object __2)
        {
            try
            {
                if (_context == null || _config == null || __0 == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                if (api == null || !api.IsInitialized) return;

                GunslingerAllyDialogBuilder.RemoveInjectedDoctorChoices(api, _injectedDoctorHubNodes);
                _injectedDoctorHubNodes.Clear();
                _inDoctorConversation = false;

                if (!IsRecruited(api)) return;
                if (IsOurCompanionEntity(api, __2)) return;

                bool downed = IsDowned(api);
                bool injured = !downed && IsCompanionInjured(gameApi, api);
                if (!downed && !injured) return;

                if (GunslingerAllyDialogBuilder.IsDoctorConversation(api, __0, null, __2))
                {
                    _inDoctorConversation = true;
                }
            }
            catch { }
        }

        private static void OnDialogNodeGetResponsesPrefix(object __instance)
        {
            try
            {
                if (!_inDoctorConversation || _context == null || _config == null || __instance == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                if (api == null || !api.IsInitialized || !IsRecruited(api)) return;

                bool downed = IsDowned(api);
                bool injured = !downed && IsCompanionInjured(gameApi, api);
                if (!downed && !injured) return;

                if (GunslingerAllyDialogBuilder.IsDoctorServiceHubNode(api, __instance))
                {
                    if (GunslingerAllyDialogBuilder.InjectChoiceIntoServiceNode(api, __instance, _config, downed))
                    {
                        _injectedDoctorHubNodes.Add(__instance);
                    }
                }
            }
            catch { }
        }

        private static void OnDialogExecuteActionsPostfix(object __instance)
        {
            try
            {
                if (_context == null || _config == null || __instance == null) return;
                UnderrailGameApi gameApi = _context.GameApi;
                UnderrailCompanionApi api = gameApi.Companion;
                UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
                if (api == null || !api.IsInitialized) return;

                string tag = api.GetChoiceTag(__instance) as string;
                if (string.IsNullOrEmpty(tag)) return;

                if (tag == GunslingerAllyDialogBuilder.TagRecruit)
                {
                    HandleRecruit(gameApi, api, hc);
                }
                else if (tag == GunslingerAllyDialogBuilder.TagOpenGear)
                {
                    HandleOpenGear(gameApi, api, hc);
                }
                else if (tag == GunslingerAllyDialogBuilder.TagFollow)
                {
                    HandleSetFollowing(api, hc, true);
                }
                else if (tag == GunslingerAllyDialogBuilder.TagWait)
                {
                    HandleSetFollowing(api, hc, false);
                }
                else if (tag == GunslingerAllyDialogBuilder.TagSwitchPlaces)
                {
                    HandleSwitchPlaces(gameApi, api);
                }
                else if (tag == GunslingerAllyDialogBuilder.TagPassive)
                {
                    HandleSetPassive(gameApi, api, true);
                }
                else if (tag == GunslingerAllyDialogBuilder.TagAggressive)
                {
                    HandleSetPassive(gameApi, api, false);
                }
                else if (tag == GunslingerAllyDialogBuilder.TagDismissHome)
                {
                    HandleDismissHome(gameApi, api, hc);
                }
                else if (tag == GunslingerAllyDialogBuilder.TagDoctorHeal)
                {
                    HandleDoctorReviveOrHeal(gameApi, api, hc);
                }
            }
            catch (Exception ex)
            {
                if (_context != null) _context.Logger.Error("Error in OnDialogExecuteActionsPostfix: " + ex);
            }
        }

        private static object BuildLiveCompanionDialog(UnderrailGameApi gameApi, UnderrailCompanionApi api, object speakerEntity)
        {
            UnderrailHumanCompanionApi hc = gameApi.HumanCompanion;
            object comp = speakerEntity ?? FindCompanionInCurrentZone(api);
            object efk = GetCharacterFromEntity(gameApi, api, comp);

            bool recruited = IsRecruited(api);
            bool following = IsFollowing(api);
            bool passive = IsPassive(api);

            int lvl = efk != null ? api.GetCharacterLevel(efk) : _config.BaseLevel;
            int curHp = 0;
            int maxHp = 0;

            string weaponName = null;
            string abilitiesSummary = null;
            string skillsSummary = null;
            string featsSummary = null;

            if (efk != null)
            {
                // Keep level synced before displaying the sheet
                int desiredLvl = ComputeTargetLevel(api);
                if (_blueprintBaseline != null && api.GetCharacterLevel(efk) != desiredLvl)
                {
                    float cHp, mHp;
                    api.GetHealth(efk, out cHp, out mHp);
                    float ratio = mHp > 0f ? (cHp / mHp) : 1f;
                    ApplyStatsAndFeats(api, hc, efk, desiredLvl, ratio);
                }

                lvl = api.GetCharacterLevel(efk);
                float cf, mf;
                api.GetHealth(efk, out cf, out mf);
                curHp = (int)Math.Round(cf);
                maxHp = (int)Math.Round(mf);

                object activeWep = hc.GetActiveWeapon(efk);
                if (activeWep != null) weaponName = hc.GetItemDisplayName(activeWep);

                var skillNames = new List<string>();
                if (_config.BaseSkills != null)
                {
                    for (int i = 0; i < _config.BaseSkills.Count; i++)
                    {
                        if (_config.BaseSkills[i] != null && !string.IsNullOrEmpty(_config.BaseSkills[i].Skill))
                        {
                            skillNames.Add(_config.BaseSkills[i].Skill);
                        }
                    }
                }
                api.GetCharacterStatsSummary(efk, skillNames, out abilitiesSummary, out skillsSummary);

                List<string> feats = hc.GetCharacterFeatNames(efk);
                featsSummary = feats.Count > 0 ? string.Join(", ", feats.ToArray()) : "None";
            }

            string activeId = api.GetActiveCompanionId();
            bool anotherActive = !string.IsNullOrEmpty(activeId) && !string.Equals(activeId, CompanionId, StringComparison.OrdinalIgnoreCase);

            return GunslingerAllyDialogBuilder.BuildCompanionDialog(
                api,
                _config,
                recruited,
                following,
                passive,
                lvl,
                curHp,
                maxHp,
                weaponName,
                abilitiesSummary,
                skillsSummary,
                featsSummary,
                hc.HasEquipmentUiApi && efk != null,
                anotherActive);
        }

        private static bool IsCompanionInjured(UnderrailGameApi gameApi, UnderrailCompanionApi api)
        {
            object comp = FindCompanionInCurrentZone(api);
            if (comp != null)
            {
                object efk = GetCharacterFromEntity(gameApi, api, comp);
                if (efk != null)
                {
                    float cur, max;
                    api.GetHealth(efk, out cur, out max);
                    return max > 0f && cur < max - 0.5f;
                }
            }
            return GetSavedHpRatio(api) < 0.99f;
        }

        private static void HandleRecruit(UnderrailGameApi gameApi, UnderrailCompanionApi api, UnderrailHumanCompanionApi hc)
        {
            // Enforce single active companion: auto-dismiss DogCompanion if currently active
            api.NotifyCompanionActivated(CompanionId, _config.CompanionName);

            SetRecruited(api, true);
            SetFollowing(api, true);
            SetPassive(api, false);
            SetDowned(api, false);
            ClearWaitLocation(api);

            object comp = FindCompanionInCurrentZone(api);
            if (comp != null)
            {
                ConfigureExistingCompanion(gameApi, api, hc, comp, true, true);
                object efk = GetCharacterFromEntity(gameApi, api, comp);
                SaveCompanionEquipmentAndInventory(api, hc, efk);
            }

            PostLog(string.Format("{0} ({1}) has joined you!", _config.CompanionName, _config.Archetype), 130, 235, 160);
            _context.Logger.Info("Recruited human companion '" + _config.CompanionName + "'.");
        }

        private static void HandleOpenGear(UnderrailGameApi gameApi, UnderrailCompanionApi api, UnderrailHumanCompanionApi hc)
        {
            object comp = FindCompanionInCurrentZone(api);
            if (comp == null) return;
            object efk = GetCharacterFromEntity(gameApi, api, comp);
            if (efk == null) return;

            if (!hc.OpenCompanionEquipmentWindow(efk, _config.CompanionName + "'s Gear"))
            {
                PostLog("Could not open " + _config.CompanionName + "'s equipment window.", 255, 160, 90);
            }
        }

        private static void HandleSwitchPlaces(UnderrailGameApi gameApi, UnderrailCompanionApi api)
        {
            if (!IsRecruited(api) || IsDowned(api)) return;
            object companion = FindCompanionInCurrentZone(api);
            if (!api.TrySwitchPlacesWithPlayer(gameApi, companion))
            {
                PostLog("You can't switch places with " + _config.CompanionName + " right now.", 240, 210, 120);
                return;
            }
            if (!IsFollowing(api)) SaveWaitPosition(api, companion);
        }

        private static void SaveWaitPosition(UnderrailCompanionApi api, object companion)
        {
            float x, y, z;
            api.ReadVector3(api.GetEntityPosition(companion), out x, out y, out z);
            SaveWaitLocation(api, api.GetCurrentZoneName(), api.GetEntityName(api.GetEntityArea(companion)), x, y, z);
        }

        private static void HandleSetFollowing(UnderrailCompanionApi api, UnderrailHumanCompanionApi hc, bool follow)
        {
            if (follow)
            {
                api.NotifyCompanionActivated(CompanionId, _config.CompanionName);
                ClearWaitLocation(api);
            }
            else
            {
                api.ClearActiveCompanionIf(CompanionId);
                object comp = FindCompanionInCurrentZone(api);
                if (comp != null) SaveWaitPosition(api, comp);
            }

            SetFollowing(api, follow);
            object entity = FindCompanionInCurrentZone(api);
            if (entity != null)
            {
                ConfigureCompanionBehavior(api, hc, entity, follow);
            }
            PostLog(follow
                ? _config.CompanionName + " is now following you."
                : _config.CompanionName + " will wait here.", 180, 220, 255);
        }

        private static void HandleSetPassive(UnderrailGameApi gameApi, UnderrailCompanionApi api, bool passive)
        {
            SetPassive(api, passive);
            object comp = FindCompanionInCurrentZone(api);
            if (comp != null)
            {
                object efk = GetCharacterFromEntity(gameApi, api, comp);
                if (efk != null) api.SetCompanionPassive(comp, efk, passive);
            }
            PostLog(passive
                ? _config.CompanionName + " switched to Passive mode."
                : _config.CompanionName + " switched to Aggressive mode.", 210, 210, 150);
        }

        private static void HandleDismissHome(UnderrailGameApi gameApi, UnderrailCompanionApi api, UnderrailHumanCompanionApi hc)
        {
            hc.CloseCompanionEquipmentWindow();
            api.ClearActiveCompanionIf(CompanionId);
            SetFollowing(api, false);
            ClearWaitLocation(api);

            object comp = FindCompanionInCurrentZone(api);
            if (comp != null)
            {
                SaveCurrentHpRatio(gameApi, api, comp);
                object efk = GetCharacterFromEntity(gameApi, api, comp);
                SaveCompanionEquipmentAndInventory(api, hc, efk);

                if (string.Equals(api.GetCurrentZoneName(), _config.HomeZone, StringComparison.OrdinalIgnoreCase))
                {
                    ConfigureCompanionBehavior(api, hc, comp, false);
                }
                else
                {
                    api.DespawnEntity(comp);
                    _activeEntity = null;
                }
            }
            PostLog(_config.CompanionName + " returned to " + _config.HomeDescription + ".", 210, 210, 150);
        }

        private static void HandleDoctorReviveOrHeal(UnderrailGameApi gameApi, UnderrailCompanionApi api, UnderrailHumanCompanionApi hc)
        {
            _inDoctorConversation = false;
            GunslingerAllyDialogBuilder.RemoveInjectedDoctorChoices(api, _injectedDoctorHubNodes);
            _injectedDoctorHubNodes.Clear();

            bool wasDowned = IsDowned(api);
            SetDowned(api, false);
            api.SetGlobalFloat(KeyHpRatio, 1.0f);

            object comp = FindCompanionInCurrentZone(api);
            if (comp != null)
            {
                object efk = GetCharacterFromEntity(gameApi, api, comp);
                if (efk != null)
                {
                    if (gameApi.IsCharacterDead(efk))
                    {
                        api.DespawnEntity(comp);
                        _activeEntity = null;
                        comp = null;
                    }
                    else
                    {
                        api.HealCharacterFull(efk);
                    }
                }
            }

            if (wasDowned && comp == null)
            {
                api.NotifyCompanionActivated(CompanionId, _config.CompanionName);
                SetFollowing(api, true);
                ClearWaitLocation(api);
                HandleZoneReady("Revive");
            }

            PostLog(wasDowned
                ? _config.CompanionName + " has been revived at full health!"
                : _config.CompanionName + " has been healed to full health!", 130, 240, 160);
        }
    }
}
