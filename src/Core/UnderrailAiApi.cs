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

namespace UnderrailModFramework
{
    public enum AiCombatArchetype
    {
        Unknown,
        Melee,
        Ranged,
        Psi
    }

    /// <summary>
    /// Represents a single valid hostile target candidate gathered from an AI's combat perception memory.
    /// </summary>
    public sealed class AiTargetCandidate
    {
        public object TargetAmc { get; set; }
        public Guid TargetGuid { get; set; }
        public string TargetName { get; set; }
        public bool IsVisible { get; set; }
        public bool IsDeprioritized { get; set; }
        public bool IsStasisDeprioritized { get; set; }
        public double Distance { get; set; }
    }

    /// <summary>
    /// Snapshot of eligible combat target candidates and vanilla override flags for an AI tactic.
    /// </summary>
    public sealed class AiTargetEvaluation
    {
        public object AttackerAmc { get; set; }
        public object AttackerEfk { get; set; }
        public object AiAspect { get; set; }
        public object AiProps { get; set; }
        internal object TacticProps { get; set; }
        public Guid AttackerGuid { get; set; }
        public string AttackerName { get; set; }
        public bool HasFixedEnemy { get; set; }
        public bool HasPreferredEnemy { get; set; }
        public int VisibleEnemyCount { get; set; }
        public List<AiTargetCandidate> Candidates { get; private set; }

        public AiTargetEvaluation()
        {
            Candidates = new List<AiTargetCandidate>();
        }
    }

    /// <summary>
    /// Centralized reflection bridge for Underrail's turn-based AI target selection and turn-start lifecycle.
    /// Isolates obfuscated AI classes (bq1, cf4, bm6, e1k, bzv, blk, abg) from modules.
    /// </summary>
    public sealed partial class UnderrailAiApi
    {
        public bool IsInitialized { get; private set; }

        // Harmony hook target methods
        public MethodInfo SelectTargetExecuteMethod { get; private set; }  // bq1::f7() -> abg
        public MethodInfo ShouldClearTargetMethod { get; private set; }    // cf4::a() -> bool
        public MethodInfo CombatTurnStartMethod { get; private set; }      // bm6::u() -> bool (called every turn from crp::f())

        private readonly UnderrailGameApi _gameApi;
        private readonly Assembly _gameAsm;
        private readonly ModLogger _logger;

        // PropertyCollection helpers
        private MethodInfo _propsHasPropMethod;     // PropertyCollection::HasProperty(string)
        private MethodInfo _propsGetItemMethod;     // PropertyCollection::get_Item(string)

        // Tactic & node helpers (abg, bq1, e1k, bm6, bzv, blk)
        private MethodInfo _abgGetTacticMethod;     // abg::b() -> e1k
        private FieldInfo _bq1FailNodeField;        // bq1::a (abg)
        private FieldInfo _bq1SuccessNodeField;     // bq1::b (abg)
        private MethodInfo _e1kGetAiMethod;         // e1k::c() -> bm6
        private MethodInfo _e1kGetCharAspectMethod; // e1k::g() -> amc
        private MethodInfo _e1kGetPropsMethod;      // e1k::d() -> PropertyCollection
        private MethodInfo _e1kCanMoveOverrideMeth; // e1k::vz() -> bool

        private MethodInfo _bm6GetPropsMethod;      // bm6::y6() -> PropertyCollection
        private MethodInfo _bm6GetEntityMethod;     // Aspect<c5x>::a8() -> c5x
        private MethodInfo _amcGetEntityMethod;     // Aspect<c5x>::a8() -> c5x

        private ConstructorInfo _bzvCtor;           // bzv::.ctor(PropertyCollection)
        private MethodInfo _bzvGetVisibleCountMeth; // bzv::f() -> int
        private MethodInfo _bzvGetNeighboursMethod; // bzv::a() -> Dictionary<Guid, blk>
        private MethodInfo _bzvGetPrimaryTargetMeth;// bzv::g() -> amc
        private MethodInfo _bzvSetPrimaryTargetMeth;// bzv::a(amc)
        private MethodInfo _bzvResetTargetMetaMeth; // bzv::h()

        private MethodInfo _blkGetTargetAmcMethod;  // blk::e() -> amc
        private MethodInfo _blkGetDetectStateMeth;  // blk::a() -> erl
        private MethodInfo _blkIsVisibleMethod;     // blk::b() -> bool
        private MethodInfo _erlGetDetectLevelMeth;  // erl::f() -> cem (3 = Detected)

        // Entity / character state helpers (c5x, cae, efk, cbg, aw1)
        private MethodInfo _entityGetGuidMethod;    // cae::qe() -> Guid
        private FieldInfo _entityCharAccessorFld;   // c5x::h (QuickAspectAccessor<amc>)
        private FieldInfo _entityMoveAccessorFld;   // c5x::k (QuickAspectAccessor<ale>)
        private FieldInfo _entityAiAccessorFld;     // c5x::t (QuickAspectAccessor<bm6>)
        private FieldInfo _amcAccessorValFld;       // QuickAspectAccessor<amc>::b
        private FieldInfo _aleAccessorValFld;       // QuickAspectAccessor<ale>::b
        private FieldInfo _bm6AccessorValFld;       // QuickAspectAccessor<bm6>::b

        private MethodInfo _efkGetVehicleMethod;    // efk::an() -> bcx
        private MethodInfo _efkGetStatusMethod;     // efk::ai() -> cbg
        private FieldInfo _cbgStasisField;          // cbg::k (CSS:T)
        private MethodInfo _efkHasAnyFlagMethod;    // efk::b(d8o) -> bool
        private object _stasisCheckFlagEnumVal;     // (d8o)7L
        private MethodInfo _distanceMethod;         // aw1::b(b0b, b0b) -> double

        // Optional combat style accessors. Target selection also works without them.
        private MethodInfo _getPsiAbilities, _getAbilityCount, _getCombatStats;
        private MethodInfo _getActiveWeapon, _getWeaponDefinition, _isMeleeWeapon;
        private bool _reportedArchetypeError;

        // Vanilla string keys
        private string _keyFixedEnemy = "FixedEnemy";
        private string _keyPreferredEnemy = "PreferredEnemy";
        private string _keyUnpreferredEnemies = "UnpreferredEnemies";
        private string _keyIsDoppelganger = "IsDoppelganger";
        private string _factionPlayerNativeAlly = "playerNativeAlly";
        private string _factionRagers = "ragers";

        public UnderrailAiApi(UnderrailGameApi gameApi, Assembly gameAssembly, ModLogger logger)
        {
            _gameApi = gameApi;
            _gameAsm = gameAssembly;
            _logger = logger;
            ResolveSymbols();
        }

        private Type ReqType(string name)
        {
            Type t = _gameAsm.GetType(name, false);
            if (t == null) throw new TypeLoadException("Type not found in underrail.exe: " + name);
            return t;
        }

        private static void Req(string label, object obj)
        {
            if (obj == null) throw new MissingMemberException("Required symbol not found: " + label);
        }

        private void ResolveSymbols()
        {
            try
            {
                const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
                const BindingFlags AnyFlat = Any | BindingFlags.FlattenHierarchy;

                Type bq1Type = ReqType("bq1");
                Type cf4Type = ReqType("cf4");
                Type abgType = ReqType("abg");
                Type e1kType = ReqType("e1k");
                Type bm6Type = ReqType("bm6");
                Type bzvType = ReqType("bzv");
                Type blkType = ReqType("blk");
                Type erlType = ReqType("erl");
                Type amcType = ReqType("amc");
                Type efkType = ReqType("efk");
                Type cbgType = ReqType("cbg");
                Type c5xType = ReqType("c5x");
                Type b0bType = ReqType("b0b");
                Type caeType = ReqType("cae");
                Type aw1Type = ReqType("aw1");
                Type d8oType = ReqType("d8o");
                Type propColType = ReqType("Ouroboros.Common.Data.PropertyCollection");

                // Hook targets
                SelectTargetExecuteMethod = bq1Type.GetMethod("f7", Any, null, Type.EmptyTypes, null);
                ShouldClearTargetMethod = cf4Type.GetMethod("a", Any, null, Type.EmptyTypes, null);
                CombatTurnStartMethod = bm6Type.GetMethod("u", Any, null, Type.EmptyTypes, null);

                // PropertyCollection
                _propsHasPropMethod = propColType.GetMethod("HasProperty", Any, null, new[] { typeof(string) }, null);
                _propsGetItemMethod = propColType.GetMethod("get_Item", Any, null, new[] { typeof(string) }, null);

                // Node / Tactic / AI
                _abgGetTacticMethod = abgType.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _bq1FailNodeField = bq1Type.GetField("a", Any);
                _bq1SuccessNodeField = bq1Type.GetField("b", Any);

                _e1kGetAiMethod = e1kType.GetMethod("c", Any, null, Type.EmptyTypes, null);
                _e1kGetCharAspectMethod = e1kType.GetMethod("g", Any, null, Type.EmptyTypes, null);
                _e1kGetPropsMethod = e1kType.GetMethod("d", Any, null, Type.EmptyTypes, null);
                _e1kCanMoveOverrideMeth = e1kType.GetMethod("vz", Any, null, Type.EmptyTypes, null);

                _bm6GetPropsMethod = bm6Type.GetMethod("y6", Any, null, Type.EmptyTypes, null);
                _bm6GetEntityMethod = bm6Type.GetMethod("a8", AnyFlat, null, Type.EmptyTypes, null);
                _amcGetEntityMethod = amcType.GetMethod("a8", AnyFlat, null, Type.EmptyTypes, null);

                // bzv (Combat perception memory)
                _bzvCtor = bzvType.GetConstructor(Any, null, new[] { propColType }, null);
                _bzvGetVisibleCountMeth = bzvType.GetMethod("f", Any, null, Type.EmptyTypes, null);
                _bzvGetNeighboursMethod = bzvType.GetMethod("a", Any, null, Type.EmptyTypes, null);
                _bzvGetPrimaryTargetMeth = bzvType.GetMethod("g", Any, null, Type.EmptyTypes, null);
                _bzvSetPrimaryTargetMeth = bzvType.GetMethod("a", Any, null, new[] { amcType }, null);
                _bzvResetTargetMetaMeth = bzvType.GetMethod("h", Any, null, Type.EmptyTypes, null);

                // blk / erl
                _blkGetTargetAmcMethod = blkType.GetMethod("e", Any, null, Type.EmptyTypes, null);
                _blkGetDetectStateMeth = blkType.GetMethod("a", Any, null, Type.EmptyTypes, null);
                _blkIsVisibleMethod = blkType.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _erlGetDetectLevelMeth = erlType.GetMethod("f", Any, null, Type.EmptyTypes, null);

                // Entity / Character state
                _entityGetGuidMethod = caeType.GetMethod("qe", AnyFlat, null, Type.EmptyTypes, null);
                _entityCharAccessorFld = c5xType.GetField("h", Any);
                _entityMoveAccessorFld = c5xType.GetField("k", Any);
                _entityAiAccessorFld = c5xType.GetField("t", Any);

                if (_entityCharAccessorFld != null) _amcAccessorValFld = _entityCharAccessorFld.FieldType.GetField("b", Any);
                if (_entityMoveAccessorFld != null) _aleAccessorValFld = _entityMoveAccessorFld.FieldType.GetField("b", Any);
                if (_entityAiAccessorFld != null) _bm6AccessorValFld = _entityAiAccessorFld.FieldType.GetField("b", Any);

                _efkGetVehicleMethod = efkType.GetMethod("an", Any, null, Type.EmptyTypes, null);
                _efkGetStatusMethod = efkType.GetMethod("ai", Any, null, Type.EmptyTypes, null);
                _cbgStasisField = cbgType.GetField("k", Any);
                _efkHasAnyFlagMethod = efkType.GetMethod("b", Any, null, new[] { d8oType }, null);
                _stasisCheckFlagEnumVal = Enum.ToObject(d8oType, 7L);
                _distanceMethod = aw1Type.GetMethod("b", Any, null, new[] { b0bType, b0bType }, null);

                // Optional string constant resolution from ddq & asp
                Type ddqType = _gameAsm.GetType("ddq", false);
                if (ddqType != null)
                {
                    ReadStaticString(ddqType, "a3", ref _keyFixedEnemy);
                    ReadStaticString(ddqType, "a4", ref _keyPreferredEnemy);
                    ReadStaticString(ddqType, "a5", ref _keyUnpreferredEnemies);
                    ReadStaticString(ddqType, "a6", ref _keyIsDoppelganger);
                }

                Type aspType = _gameAsm.GetType("asp", false);
                if (aspType != null)
                {
                    ReadStaticString(aspType, "c", ref _factionPlayerNativeAlly);
                    ReadStaticString(aspType, "e", ref _factionRagers);
                }

                Req("bq1::f7()", SelectTargetExecuteMethod);
                Req("cf4::a()", ShouldClearTargetMethod);
                Req("bm6::u()", CombatTurnStartMethod);
                Req("PropertyCollection::HasProperty", _propsHasPropMethod);
                Req("PropertyCollection::get_Item", _propsGetItemMethod);
                Req("abg::b()", _abgGetTacticMethod);
                Req("bq1::a", _bq1FailNodeField);
                Req("bq1::b", _bq1SuccessNodeField);
                Req("e1k::c()", _e1kGetAiMethod);
                Req("e1k::g()", _e1kGetCharAspectMethod);
                Req("e1k::d()", _e1kGetPropsMethod);
                Req("e1k::vz()", _e1kCanMoveOverrideMeth);
                Req("bm6::y6()", _bm6GetPropsMethod);
                Req("bm6::a8()", _bm6GetEntityMethod);
                Req("amc::a8()", _amcGetEntityMethod);
                Req("bzv::.ctor", _bzvCtor);
                Req("bzv::f()", _bzvGetVisibleCountMeth);
                Req("bzv::a()", _bzvGetNeighboursMethod);
                Req("bzv::g()", _bzvGetPrimaryTargetMeth);
                Req("bzv::a(amc)", _bzvSetPrimaryTargetMeth);
                Req("bzv::h()", _bzvResetTargetMetaMeth);
                Req("blk::e()", _blkGetTargetAmcMethod);
                Req("blk::a()", _blkGetDetectStateMeth);
                Req("blk::b()", _blkIsVisibleMethod);
                Req("erl::f()", _erlGetDetectLevelMeth);
                Req("cae::qe()", _entityGetGuidMethod);
                Req("c5x::h", _entityCharAccessorFld);
                Req("c5x::k", _entityMoveAccessorFld);
                Req("c5x::t", _entityAiAccessorFld);
                Req("QuickAspectAccessor<amc>::b", _amcAccessorValFld);
                Req("QuickAspectAccessor<ale>::b", _aleAccessorValFld);
                Req("QuickAspectAccessor<bm6>::b", _bm6AccessorValFld);
                Req("efk::an()", _efkGetVehicleMethod);
                Req("efk::ai()", _efkGetStatusMethod);
                Req("cbg::k", _cbgStasisField);
                Req("efk::b(d8o)", _efkHasAnyFlagMethod);
                Req("aw1::b(b0b, b0b)", _distanceMethod);

                ResolveArchetypeMethods(efkType, Any);
                ResolveRangedMethods();
                IsInitialized = true;
                _logger.Info("UnderrailAiApi initialized successfully.");
            }
            catch (Exception ex)
            {
                IsInitialized = false;
                _logger.Error("Failed to initialize UnderrailAiApi: " + ex);
            }
        }

        private void ResolveArchetypeMethods(Type efk, BindingFlags flags)
        {
            try
            {
                _getPsiAbilities = efk.GetMethod("ad", flags, null, Type.EmptyTypes, null);
                _getAbilityCount = ReqType("cyr").GetMethod("a", flags, null, Type.EmptyTypes, null);
                _getCombatStats = efk.GetMethod("u", flags, null, Type.EmptyTypes, null);
                _getActiveWeapon = ReqType("dcu").GetMethod("u", flags, null, Type.EmptyTypes, null);
                _getWeaponDefinition = ReqType("cd1").GetMethod("fu", flags, null, Type.EmptyTypes, null);
                _isMeleeWeapon = ReqType("euf").GetMethod("b", flags, null, new[] { ReqType("bke") }, null);
                if (_getPsiAbilities == null || _getAbilityCount == null || _getCombatStats == null ||
                    _getActiveWeapon == null || _getWeaponDefinition == null || _isMeleeWeapon == null)
                    throw new MissingMemberException("Missing psi or weapon accessor.");
            }
            catch (Exception ex)
            {
                _isMeleeWeapon = null;
                _logger.Warn("Combat archetypes unavailable; using global targeting rules. " + ex.Message);
            }
        }

        public AiCombatArchetype GetCombatArchetype(object efk)
        {
            if (efk == null || _isMeleeWeapon == null) return AiCombatArchetype.Unknown;
            try
            {
                // The Psi capability list excludes ordinary attacks, gear and untrained psi potential.
                object psi = _getPsiAbilities.Invoke(efk, null);
                if (psi != null && (int)_getAbilityCount.Invoke(psi, null) > 0)
                    return AiCombatArchetype.Psi;

                // dcu.u() also supplies natural attacks and unarmed defaults. The native
                // range check works for creature weapons without a WeaponSubtype.
                object stats = _getCombatStats.Invoke(efk, null);
                object weapon = stats != null ? _getActiveWeapon.Invoke(stats, null) : null;
                object definition = weapon != null ? _getWeaponDefinition.Invoke(weapon, null) : null;
                if (definition == null) return AiCombatArchetype.Unknown;
                return (bool)_isMeleeWeapon.Invoke(null, new[] { definition })
                    ? AiCombatArchetype.Melee : AiCombatArchetype.Ranged;
            }
            catch (Exception ex)
            {
                if (!_reportedArchetypeError)
                {
                    _reportedArchetypeError = true;
                    _logger.Warn("Could not classify attacker; using global targeting rules. " + ex.GetBaseException().Message);
                }
                return AiCombatArchetype.Unknown;
            }
        }

        private static void ReadStaticString(Type type, string fieldName, ref string target)
        {
            FieldInfo fi = type.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (fi != null && fi.FieldType == typeof(string))
            {
                string val = fi.GetValue(null) as string;
                if (!string.IsNullOrEmpty(val)) target = val;
            }
        }

        private object GetProperty(object propCollection, string key)
        {
            if (propCollection == null || string.IsNullOrEmpty(key)) return null;
            if (!(bool)_propsHasPropMethod.Invoke(propCollection, new object[] { key })) return null;
            return _propsGetItemMethod.Invoke(propCollection, new object[] { key });
        }

        private bool GetBoolProperty(object propCollection, string key, bool defaultValue)
        {
            object raw = GetProperty(propCollection, key);
            if (raw is bool) return (bool)raw;
            return defaultValue;
        }

        private Guid? GetGuidProperty(object propCollection, string key)
        {
            object raw = GetProperty(propCollection, key);
            if (raw is Guid) return (Guid)raw;
            return null;
        }

        public object GetTacticFromNode(object abgNode)
        {
            return abgNode != null ? _abgGetTacticMethod.Invoke(abgNode, null) : null;
        }

        public Guid GetAttackerGuidFromNode(object abgNode)
        {
            if (abgNode == null) return Guid.Empty;
            object tactic = _abgGetTacticMethod.Invoke(abgNode, null);
            if (tactic == null) return Guid.Empty;
            object amc = _e1kGetCharAspectMethod.Invoke(tactic, null);
            if (amc == null) return Guid.Empty;
            object entity = _amcGetEntityMethod.Invoke(amc, null);
            return GetEntityGuid(entity);
        }

        public object GetSelectTargetSuccessNode(object bq1Node)
        {
            return bq1Node != null ? _bq1SuccessNodeField.GetValue(bq1Node) : null;
        }

        public object GetSelectTargetFailNode(object bq1Node)
        {
            return bq1Node != null ? _bq1FailNodeField.GetValue(bq1Node) : null;
        }

        public object GetEntityFromAi(object bm6)
        {
            return bm6 != null ? _bm6GetEntityMethod.Invoke(bm6, null) : null;
        }

        public object GetCharacterAspectFromEntity(object c5x)
        {
            if (c5x == null) return null;
            object acc = _entityCharAccessorFld.GetValue(c5x);
            return acc != null ? _amcAccessorValFld.GetValue(acc) : null;
        }

        public Guid GetEntityGuid(object c5x)
        {
            if (c5x == null) return Guid.Empty;
            return (Guid)_entityGetGuidMethod.Invoke(c5x, null);
        }

        public object GetCurrentPrimaryTarget(object bm6Props)
        {
            if (bm6Props == null) return null;
            object bzv = _bzvCtor.Invoke(new object[] { bm6Props });
            return _bzvGetPrimaryTargetMeth.Invoke(bzv, null);
        }

        // Read existing perception only. bzv.a() would create a missing neighbour table.
        private bool CanSee(object properties, Guid id, object target)
        {
            var neighbours = GetProperty(properties, "Neighbours") as IDictionary;
            object entry = neighbours == null ? null : neighbours[id];
            if (entry == null || _blkGetTargetAmcMethod.Invoke(entry, null) != target ||
                !(bool)_blkIsVisibleMethod.Invoke(entry, null)) return false;
            object detection = _blkGetDetectStateMeth.Invoke(entry, null);
            return detection != null && Convert.ToInt32(_erlGetDetectLevelMeth.Invoke(detection, null)) == 3;
        }

        public object GetVisiblePrimaryTarget(object follower)
        {
            if (!IsInitialized || follower == null) return null;
            var c = _gameApi.Companion;
            object properties = c.GetAiProperties(c.GetAiAspect(follower));
            object target = GetCurrentPrimaryTarget(properties);
            if (!IsSharedTarget(follower, target)) return null;
            object character = _gameApi.GetCharacterFromAspect(target);
            return character != null && !_gameApi.IsCharacterDead(character) &&
                !_gameApi.IsCharacterPassive(character) && IsCharacterAspectHostileToPlayer(target) ? target : null;
        }

        public bool IsSharedTarget(object follower, object target)
        {
            if (!IsInitialized || follower == null || target == null) return false;
            var c = _gameApi.Companion;
            object entity = _amcGetEntityMethod.Invoke(target, null);
            object player = c.GetPlayerEntity();
            object area = c.GetEntityArea(entity);
            if (area == null || c.GetEntityArea(player) != area || c.GetEntityArea(follower) != area ||
                entity == player || entity == follower) return false;
            Guid id = GetEntityGuid(entity);
            return id != Guid.Empty && CanSee(c.GetAiProperties(c.GetAiAspect(follower)), id, target) &&
                CanSee(c.GetAiProperties(c.GetAiAspect(player)), id, target);
        }

        public Guid GetCurrentPrimaryTargetGuid(object bm6Props)
        {
            object targetAmc = GetCurrentPrimaryTarget(bm6Props);
            if (targetAmc == null) return Guid.Empty;
            object targetEntity = _amcGetEntityMethod.Invoke(targetAmc, null);
            return GetEntityGuid(targetEntity);
        }

        public void SetPrimaryTarget(object bm6Props, object targetAmc)
        {
            if (bm6Props == null) return;
            object bzv = _bzvCtor.Invoke(new object[] { bm6Props });
            _bzvResetTargetMetaMeth.Invoke(bzv, null);
            _bzvSetPrimaryTargetMeth.Invoke(bzv, new object[] { targetAmc });
        }

        public bool IsAiHostileToPlayer(object bm6)
        {
            if (bm6 == null) return false;
            object entity = GetEntityFromAi(bm6);
            object amc = GetCharacterAspectFromEntity(entity);
            return IsCharacterAspectHostileToPlayer(amc);
        }

        public bool IsCharacterAspectHostileToPlayer(object amc)
        {
            if (amc == null) return false;
            object efk = _gameApi.GetCharacterFromAspect(amc);
            if (efk == null) return false;

            string faction = _gameApi.GetCharacterFactionId(efk);
            if (string.Equals(faction, _gameApi.PlayerFactionId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.Equals(faction, _factionRagers, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return _gameApi.GetRelationToFaction(efk, _gameApi.PlayerFactionId) == FactionRelation.Hostile;
        }

        /// <summary>
        /// Evaluates all valid combat targets for a tactic node (bq1 or cf4) using Underrail's exact
        /// validity filters (detected, alive, non-passive, hostile, turret LoS, non-doppelganger)
        /// while exposing visibility, stasis, deprioritization, and distance for random selection.
        /// </summary>
        public AiTargetEvaluation EvaluateTargetsForNode(object abgNode)
        {
            if (!IsInitialized || abgNode == null) return null;

            object tactic = _abgGetTacticMethod.Invoke(abgNode, null);
            if (tactic == null) return null;

            object bm6 = _e1kGetAiMethod.Invoke(tactic, null);
            object attackerAmc = _e1kGetCharAspectMethod.Invoke(tactic, null);
            if (bm6 == null || attackerAmc == null) return null;

            object attackerEntity = _amcGetEntityMethod.Invoke(attackerAmc, null);
            object attackerEfk = _gameApi.GetCharacterFromAspect(attackerAmc);
            if (attackerEntity == null || attackerEfk == null) return null;

            object bm6Props = _bm6GetPropsMethod.Invoke(bm6, null);
            object tacticProps = _e1kGetPropsMethod.Invoke(tactic, null);
            if (bm6Props == null) return null;

            AiTargetEvaluation eval = new AiTargetEvaluation
            {
                AttackerAmc = attackerAmc,
                AttackerEfk = attackerEfk,
                AiAspect = bm6,
                AiProps = bm6Props,
                TacticProps = tacticProps,
                AttackerGuid = GetEntityGuid(attackerEntity),
                AttackerName = _gameApi.GetCharacterName(attackerEfk)
            };

            Guid? fixedEnemy = GetGuidProperty(bm6Props, _keyFixedEnemy);
            eval.HasFixedEnemy = fixedEnemy.HasValue && fixedEnemy.Value != Guid.Empty;

            Guid? preferredEnemy = GetGuidProperty(bm6Props, _keyPreferredEnemy);
            List<Guid> unpreferredEnemies = GetProperty(bm6Props, _keyUnpreferredEnemies) as List<Guid>;

            bool forceFieldKillingMode = GetBoolProperty(tacticProps, "forceFieldKillingMode", false);
            bool attackerChecksStasis = (bool)_efkHasAnyFlagMethod.Invoke(attackerEfk, new[] { _stasisCheckFlagEnumVal });
            bool attackerHasVehicle = _efkGetVehicleMethod.Invoke(attackerEfk, null) != null;

            string attackerFaction = _gameApi.GetCharacterFactionId(attackerEfk);
            bool attackerIsRager = string.Equals(attackerFaction, _factionRagers, StringComparison.Ordinal);

            // Immobile/turret check: no movement aspect (ale) AND tactic.vz() == false
            object moveAcc = _entityMoveAccessorFld.GetValue(attackerEntity);
            bool hasMoveAspect = moveAcc != null && _aleAccessorValFld.GetValue(moveAcc) != null;
            bool canMoveOverride = (bool)_e1kCanMoveOverrideMeth.Invoke(tactic, null);
            bool requireLineOfSight = !hasMoveAspect && !canMoveOverride;

            object bzv = _bzvCtor.Invoke(new object[] { bm6Props });
            int visibleEnemyCount = (int)_bzvGetVisibleCountMeth.Invoke(bzv, null);
            eval.VisibleEnemyCount = visibleEnemyCount;
            if (visibleEnemyCount <= 0)
            {
                return eval;
            }

            IDictionary neighbours = _bzvGetNeighboursMethod.Invoke(bzv, null) as IDictionary;
            if (neighbours == null) return eval;

            foreach (object blk in neighbours.Values)
            {
                if (blk == null) continue;

                object targetAmc = _blkGetTargetAmcMethod.Invoke(blk, null);
                if (targetAmc == null) continue;

                object targetEntity = _amcGetEntityMethod.Invoke(targetAmc, null);
                if (targetEntity == null) continue;

                // Must be fully detected (cem == 3)
                object erl = _blkGetDetectStateMeth.Invoke(blk, null);
                if (erl == null) continue;
                int detectLevel = Convert.ToInt32(_erlGetDetectLevelMeth.Invoke(erl, null));
                if (detectLevel != 3) continue;

                object targetEfk = _gameApi.GetCharacterFromAspect(targetAmc);
                if (targetEfk == null) continue;

                // Passive is a separate flag from temporary combat effects such as Incapacitated.
                if (_gameApi.IsCharacterDead(targetEfk)) continue;
                if (_gameApi.IsCharacterPassive(targetEfk)) continue;

                // Must be hostile (or attacker belongs to ragers faction)
                string targetFaction = _gameApi.GetCharacterFactionId(targetEfk);
                if (!attackerIsRager && _gameApi.GetRelationToFaction(attackerEfk, targetFaction) != FactionRelation.Hostile)
                {
                    continue;
                }

                bool isVisible = (bool)_blkIsVisibleMethod.Invoke(blk, null);
                if (requireLineOfSight && !isVisible) continue;

                Guid targetGuid = GetEntityGuid(targetEntity);
                if (preferredEnemy.HasValue && preferredEnemy.Value == targetGuid)
                {
                    eval.HasPreferredEnemy = true;
                }

                // Skip doppelgangers, matching vanilla bq1::f7()
                object targetAiAcc = _entityAiAccessorFld.GetValue(targetEntity);
                object targetBm6 = targetAiAcc != null ? _bm6AccessorValFld.GetValue(targetAiAcc) : null;
                if (targetBm6 != null)
                {
                    object targetAiProps = _bm6GetPropsMethod.Invoke(targetBm6, null);
                    if (GetBoolProperty(targetAiProps, _keyIsDoppelganger, false))
                    {
                        continue;
                    }
                }

                bool isDeprioritized = unpreferredEnemies != null && unpreferredEnemies.Contains(targetGuid);
                if (!isDeprioritized)
                {
                    bool targetHasVehicle = _efkGetVehicleMethod.Invoke(targetEfk, null) != null;
                    if (targetHasVehicle && !attackerHasVehicle)
                    {
                        isDeprioritized = true;
                    }
                }
                if (!isDeprioritized && !forceFieldKillingMode &&
                    string.Equals(targetFaction, _factionPlayerNativeAlly, StringComparison.Ordinal))
                {
                    isDeprioritized = true;
                }

                bool targetInStasis = false;
                object statusObj = _efkGetStatusMethod.Invoke(targetEfk, null);
                if (statusObj != null)
                {
                    targetInStasis = (bool)_cbgStasisField.GetValue(statusObj);
                }
                bool isStasisDeprioritized = attackerChecksStasis && targetInStasis;

                double distance = (double)_distanceMethod.Invoke(null, new object[] { targetEntity, attackerEntity });

                eval.Candidates.Add(new AiTargetCandidate
                {
                    TargetAmc = targetAmc,
                    TargetGuid = targetGuid,
                    TargetName = _gameApi.GetCharacterName(targetEfk),
                    IsVisible = isVisible,
                    IsDeprioritized = isDeprioritized,
                    IsStasisDeprioritized = isStasisDeprioritized,
                    Distance = distance
                });
            }

            return eval;
        }
    }
}
