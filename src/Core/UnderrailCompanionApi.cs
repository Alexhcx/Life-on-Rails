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
using System.Runtime.CompilerServices;

namespace UnderrailModFramework
{
    /// <summary>
    /// Raw baseline stats captured from a freshly instantiated blueprint before any mod scaling or overrides.
    /// </summary>
    public sealed class CompanionStatsSnapshot
    {
        public int BlueprintLevel { get; set; }
        public float HealthModifier { get; set; }
        public Dictionary<string, int> Abilities { get; private set; }
        public Dictionary<string, int> Skills { get; private set; }

        public CompanionStatsSnapshot()
        {
            BlueprintLevel = 1;
            HealthModifier = 1.0f;
            Abilities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Skills = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// User-configurable base stat rules and per-level growth applied to a companion character.
    /// </summary>
    public sealed class CompanionStatsSpec
    {
        public int BaseLevel { get; set; }
        public int BaseHealth { get; set; }
        public int SkillPointsPerLevel { get; set; }
        public bool EnableAbilityPointProgression { get; set; }
        public List<string> AbilityPointOrder { get; set; }
        public float HealthMultiplier { get; set; }
        public Dictionary<string, int> AbilityOverrides { get; set; }
        public Dictionary<string, int> SkillOverrides { get; set; }
        /// <summary>
        /// Optional set of skill names that grow by SkillPointsPerLevel each level.
        /// When null, defaults to { Melee, Dodge, Evasion, Stealth } for backward compatibility.
        /// </summary>
        public HashSet<string> ScalingSkills { get; set; }
        /// <summary>
        /// When true and SkillOverrides is provided, skills not present in SkillOverrides are zeroed
        /// instead of keeping the vanilla blueprint's values.
        /// </summary>
        public bool ZeroUnlistedSkills { get; set; }

        public CompanionStatsSpec()
        {
            BaseLevel = 1;
            BaseHealth = -1;
            SkillPointsPerLevel = 5;
            EnableAbilityPointProgression = true;
            AbilityPointOrder = new List<string>
            {
                "Agility", "Agility", "Dexterity", "Dexterity", "Constitution", "Strength"
            };
            HealthMultiplier = 1.0f;
        }
    }

    /// <summary>
    /// Reflection bridge for spawning/despawning companions, zone transitions,
    /// Heavy Duty-style FollowTarget AI injection, character level scaling,
    /// and native in-memory Underrail dialogues.
    /// </summary>
    public sealed partial class UnderrailCompanionApi
    {
        public bool IsInitialized { get; private set; }
        public bool HasSwitchPlaces { get { return _switchPlacesMethod != null; } }

        // Harmony hook target methods
        public MethodInfo ZoneEnterMethod { get; private set; }            // d6f::ars()
        public MethodInfo AreaTransitionMethod { get; private set; }       // a0l::a(c5x, aud, Vector3, HorizontalDirection?, bool)
        public MethodInfo ZoneExitMethod { get; private set; }             // d6f::arr(bool)
        public MethodInfo LoadGameMethod { get; private set; }             // d6f::ari(string, bool)
        public MethodInfo AiCreateBehaviorMethod { get; private set; }     // bm6::h()
        public MethodInfo AiUpdateTickMethod { get; private set; }         // bm6::a(TimeSpan, TimeSpan)
        public MethodInfo AiCombatUpdateMethod { get; private set; }       // bm6::b(eds)
        public MethodInfo PlayfieldKeyDownMethod { get; private set; }     // dka::a(object, ane)
        public MethodInfo MountVehicleMethod { get; private set; }         // amc::a(bcx)
        public MethodInfo DisembarkVehicleMethod { get; private set; }     // egp+a::ym(b0b, b0b, Dictionary<string,object>)
        public MethodInfo DismountDreadnoughtMethod { get; private set; }  // ef8+a::ym(b0b, b0b, Dictionary<string,object>)
        public MethodInfo PlayerDeathEventHandlerMethod { get; private set; } // dgz::cr(f8)
        public MethodInfo RecalcHealthMethod { get; private set; }         // nw::h()
        public MethodInfo DogSitOrBarkCondMethod { get; private set; }     // eqf::e(TimeSpan, double)
        public MethodInfo DogStandOrScratchCondMethod { get; private set; }// eqf::b(TimeSpan, double)
        public MethodInfo FollowTargetStartActionMethod { get; private set; } // aqs::ru(TimeSpan, double)
        public MethodInfo StartDialogByNameMethod { get; private set; }    // dka::amu(...)
        public MethodInfo StartDialogByModelMethod { get; private set; }   // dka::amv(...)
        public MethodInfo DialogExecuteActionsMethod { get; private set; } // dzc::b(bq8, bq8)
        public MethodInfo DialogNodeGetResponsesMethod { get; private set; } // ad7::a(bq8, bq8)
        public MethodInfo ItemTransferMethod { get; private set; }         // c69::a(ebk, ebk, coh, bool)
        public MethodInfo GenerateDeathLootMethod { get; private set; }    // asy::a(efk) -> List<coh>

        // Core types
        private Type _c5xType;
        private Type _b0bType;
        private Type _audType;
        private Type _j7Type;
        private Type _bn5Type;
        private Type _c0sType;
        private Type _bm6Type;
        private Type _pdType;
        private Type _aqsType;
        private Type _c96Type;
        private Type _c2nType;
        private Type _d8oType;
        private Type _hRelationType;
        private Type _vector3Type;
        private Type _azmType;
        private Type _ax8Type;
        private Type _ad7Type;
        private Type _atrType;
        private Type _d55Type;
        private Type _dzcType;
        private Type _eopType; // HealPlayer locale script (cze, wrapped inside b6e::a)
        private Type _d5uType; // HealCharacter locale script (cze, wrapped inside b6e::a)
        private Type _b6eType; // RunScript dialog action (esc) containing cze field 'a'
        private FieldInfo _b6eScriptField;
        private Type _b0nType; // StartTrade dialog action (esc)

        // Services & World
        private MethodInfo _getGameServiceMethod;      // bpo::GetService<cnk>()
        private MethodInfo _getPlayfieldServiceMethod; // bpo::GetService<d6j>()
        private MethodInfo _getWorldStateMethod;       // cnk::aqu() -> cyt
        private MethodInfo _getCurrentZoneMethod;      // cnk::aqw() -> c1a
        private MethodInfo _worldGetZoneRefMethod;     // cyt::c() -> c2w
        private MethodInfo _zoneRefGetNameMethod;      // c2w::b() -> string
        private MethodInfo _worldGetPropsMethod;       // cyt::r() -> PropertyCollection
        private MethodInfo _worldGetPlayerCharMethod;  // cyt::v() -> au2
        private MethodInfo _playerCharGetEntityMethod; // au2::b() -> b0b

        // PropertyCollection
        private MethodInfo _propsGetItemMethod;
        private MethodInfo _propsSetItemMethod;
        private MethodInfo _propsHasPropMethod;
        private MethodInfo _propsRemovePropMethod;

        // Zone / Area / Waypoint / Blueprint / Placement
        private MethodInfo _zoneGetAreasMethod;        // c1a::j() -> List<aud>
        private MethodInfo _zoneGetAreaByNameMethod;   // c1a::n(string) -> aud
        private MethodInfo _zoneGetWaypointMethod;     // c1a::g(string) -> csd
        private MethodInfo _zoneGetWaypointsMethod;    // c1a::q() -> ReadOnlyCollection<csd>
        private MethodInfo _wpGetNameMethod;           // csd::y8() -> string
        private MethodInfo _wpGetAreaMethod;           // csd::c() -> aud
        private MethodInfo _wpGetPosMethod;            // csd::g() -> Vector3
        private MethodInfo _areaGetEntitiesMethod;     // aud::d() -> List<b0b>
        private MethodInfo _areaAddEntityMethod;       // aud::a(b0b)
        private MethodInfo _entityDespawnMethod;       // b0b::an()
        private MethodInfo _entityGetGuidMethod;       // cae::qe() -> Guid
        private MethodInfo _entityGetNameMethod;       // cae::y8() -> string
        private MethodInfo _entitySetNameMethod;       // cae::q(string)
        private MethodInfo _entityGetPosMethod;        // b0b::acr() -> Vector3
        private MethodInfo _entitySetPosMethod;        // b0b::acs(Vector3)
        private MethodInfo _switchPlacesMethod;        // bw4::m(c5x, c5x, Dictionary<string,object>)
        private MethodInfo _entityGetAreaMethod;       // b0b::ag() -> aud
        private MethodInfo _entitySetAspectJ7Method;   // b0b::SetAspect<j7>(j7)
        private MethodInfo _entitySetAspectC0sMethod;  // b0b::SetAspect<c0s>(c0s)
        private MethodInfo _entityGetAspectAmcMethod;  // b0b::GetAspect<amc>()
        private MethodInfo _entityGetAspectBm6Method;  // b0b::GetAspect<bm6>()
        private MethodInfo _entityGetAspectJ7Method;   // b0b::GetAspect<j7>()
        private MethodInfo _entityGetAspectC0sMethod;  // b0b::GetAspect<c0s>()

        private MethodInfo _playfieldGetBpLibMethod;   // d6j::dv() -> b2e
        private MethodInfo _bpLibLoadMethod;           // b2e::a(string) -> c5k
        private MethodInfo _bpInstantiateMethod;       // c5k::a(Guid?, bool) -> b0b
        private MethodInfo _findFreeTileMethod;        // a0l::a(aud, Vector3, c5x, Nullable<l9>)

        // Vector3
        private FieldInfo _vec3X;
        private FieldInfo _vec3Y;
        private FieldInfo _vec3Z;
        private ConstructorInfo _vec3Ctor;

        // Character / Stats / Health
        private FieldInfo _efkNameField;               // efk::d
        private FieldInfo _efkLevelField;              // efk::f
        private FieldInfo _efkPassiveField;            // efk::g
        private MethodInfo _efkSetFactionMethod;       // efk::e(string)
        private MethodInfo _efkSetPersonalRelMethod;   // efk::a(string, h)
        private MethodInfo _efkSetHostilityScopeMethod;// efk::a(c2n)
        private MethodInfo _efkGetFlagsMethod;         // efk::al() -> d8o
        private MethodInfo _efkSetFlagsMethod;         // efk::d(d8o)
        private MethodInfo _efkGetCombatStatsMethod;   // efk::a6() -> nw
        private MethodInfo _efkGetBaseAbilitiesMethod; // efk::get_BaseAbilities() -> bn2
        private FieldInfo _efkSkillsField;             // efk::o (ech)
        private MethodInfo _bn2GetListMethod;          // bn2::b() -> List<to>
        private MethodInfo _echGetListMethod;          // ech::d() -> List<csn>
        private MethodInfo _statGetBaseMethod;         // Stat<int>::f() -> int
        private MethodInfo _statSetBaseMethod;         // Stat<int>::a(int)
        private MethodInfo _statGetModMethod;          // Stat<int>::g() -> int
        private MethodInfo _statSetModMethod;          // Stat<int>::b(int)
        private MethodInfo _toGetNameMethod;           // to::d() -> string
        private MethodInfo _csnGetNameMethod;          // csn::fh() -> string
        private MethodInfo _csnRecalcMethod;           // csn::a(efk, Nullable<int>)
        private FieldInfo _nwHealthVarField;           // nw::m (IBoundVariable<float>)
        private FieldInfo _nwRegenRateField;           // nw::n (float)
        private FieldInfo _nwHealthModField;           // nw::o (float)
        private FieldInfo _nwFixedHealthField;         // nw::p (Nullable<int>)
        private FieldInfo _nwTempHealthMultField;      // nw::q (double)
        private FieldInfo _nwTempHealthFlatField;      // nw::r (int)
        private MethodInfo _nwRecalcHealthMethod;      // nw::h()
        private MethodInfo _dzzGetOwnerMethod;         // dzz::a1() -> efk
        private MethodInfo _efkIsDeadMethod;           // efk::p() -> bool
        private MethodInfo _eufGetDifficultyMethod;    // euf::b() -> GameDifficultySettings
        private FieldInfo _difficultyPlayerHealthModField; // GameDifficultySettings::PlayerHealthModifier
        private float _healthPerLevel = 4f;            // aiy::a1
        private float _healthPerCon = 4f;              // aiy::a2
        private float _healthPerConPerLevel = 1.2f;    // aiy::a3
        private MethodInfo _bvGetMaxMethod;            // IBoundVariable<float>::zm()
        private MethodInfo _bvSetMaxMethod;            // IBoundVariable<float>::zn(float)
        private MethodInfo _bvGetCurMethod;            // IBoundVariable<float>::zo()
        private MethodInfo _bvSetCurMethod;            // IBoundVariable<float>::zp(float)

        // AI / FollowTarget / Dog Pose
        private FieldInfo _bm6BehaviorField;           // bm6::b (el7)
        private MethodInfo _bm6GetPropsMethod;         // bm6::y6() -> PropertyCollection
        private MethodInfo _pdGetChildrenMethod;       // pd::g() -> List<c96>
        private MethodInfo _pdAddChildMethod;          // pd::a(c96)
        private FieldInfo _pdActiveChild;              // pd::b, including restored behavior paths
        private MethodInfo _abortBehavior;             // c96::ack()
        private ConstructorInfo _aqsCtor;              // aqs::.ctor(string)
        private FieldInfo _aqsMarginField;             // aqs::b (float)
        private FieldInfo _c96PriorityField;           // c96::c (float)
        private MethodInfo _c96GetNameMethod;          // c96::j() -> string
        private MethodInfo _c96GetAiMethod;            // c96::lu() -> bm6
        private MethodInfo _bm6GetEntityMethod;        // Aspect<c5x>::a8()
        private FieldInfo _amcIdleStateField;          // amc::ap (Nullable<CharacterState>)
        private FieldInfo _amcIdleFrameField;          // amc::aq (Nullable<int>)
        private Type _characterStateEnumType;          // TimelapseVertigo.Playfield.Locale.CharacterState
        private MethodInfo _entityGetAspectNyMethod;   // b0b::GetAspect<ny>()
        private ConstructorInfo _e4tCtor;              // e4t::.ctor(amc, CharacterState, int, int, int?, int)
        private MethodInfo _nyEnqueueMethod;           // ny::a(cst, atp, bool, bool)
        private Type _atpEnumType;
        private MethodInfo _em1SetMaxRepathsMethod;    // em1::c(int) -> em1::g
        private Type _em1Type;

        // Stealth sync API (efk::ai -> cbg::g, efk::ap, efk::bi -> cyr, efk::bd -> c40, e5b, dgk, eru, ecf, bl6, cp)
        public bool HasStealthApi { get; private set; }
        private MethodInfo _efkGetStatusFlagsMethod;   // efk::ai() -> cbg
        private FieldInfo _cbgIsStealthedField;        // cbg::g (bool)
        private MethodInfo _efkIsInCombatMethod;       // efk::ap() -> bool
        private MethodInfo _efkGetAbilitiesMethod;     // efk::bi() -> cyr
        private MethodInfo _cyrHasAbilityTypeMethod;   // cyr::a(Type) -> bool
        private MethodInfo _cyrAddAbilityMethod;       // cyr::b(c3n) -> bool
        private MethodInfo _efkGetCooldownsMethod;     // efk::bd() -> c40
        private MethodInfo _c40RemoveCooldownMethod;   // c40::a(string) -> bool
        private Type _e5bType;                         // Stealth toggle ability (e5b)
        private FieldInfo _e5bCooldownKeyField;        // e5b::d (static string)
        private MethodInfo _dgkGetStealthAbilityMethod;// dgk::Get<e5b>()
        private ConstructorInfo _entityAspectRefAmcCtor;// EntityAspectReference<amc, amc>::.ctor(amc)
        private ConstructorInfo _eruCtor;              // eru::.ctor(EntityAspectReference<amc, amc>)
        private MethodInfo _ecfCreateInvocationMethod; // ecf::a(c3n, TypedObjectReference<efk>, object) -> av
        private Type _bl6Type;                         // bl6 (toggle ability invocation)
        private MethodInfo _avCanExecuteMethod;        // av::yw() -> bool
        private MethodInfo _cpExecuteAbilityMethod;    // cp::a(bl6, c5x, bool) -> aty

        // Fear (Panic Mode), Combat Retreat AI, Hotkey, and Vehicle API
        public bool HasFearApi { get; private set; }
        public bool HasCombatRetreatApi { get; private set; }
        public bool HasHotkeyApi { get; private set; }
        public bool HasVehicleApi { get; private set; }
        private MethodInfo _efkGetVehicleMethod;       // efk::an() -> bcx
        private MethodInfo _efkGetGuidMethod;          // efk::be() -> Guid
        private MethodInfo _aeqGetVictimMethod;        // aeq::h() -> ap9
        private FieldInfo _ap9FactionField;            // ap9::b (string)
        private FieldInfo _ap9GuidField;               // ap9::d (Guid)
        private FieldInfo _cbgIsFearedField;           // cbg::i (bool)
        private FieldInfo _cbgIsStunnedField;          // cbg::a (bool)
        private FieldInfo _cbgIsIncapacitatedField;    // cbg::c (bool)
        private MethodInfo _efkGetStatusMgrMethod;     // efk::a7() -> br5
        private MethodInfo _br5AddStatusMethod;        // br5::a(els, bool, bool, bool) -> ea4
        private MethodInfo _br5GetEffectsMethod;       // br5::d() -> List<els>
        private MethodInfo _elsGetIdMethod;            // els::l() -> string
        private MethodInfo _elsGetStateMethod;         // els::h() -> StatusEffectState
        private ConstructorInfo _axoFearCtor;          // axo::.ctor(int, object)
        private FieldInfo _turnDurationMsField;        // d0u::b (static int)

        private MethodInfo _getCombatServiceMethod;    // bpo::GetService<d02>()
        private MethodInfo _d02GetCombatantMethod;     // d02::ahu(efk) -> d4n
        private MethodInfo _d02GetActiveCombatantMethod;// d02::ahe() -> d4n
        private MethodInfo _d02GetTurnStateMethod;     // d02::ahi() -> bh3 (1 = active)
        private MethodInfo _d4nEndTurnMethod;          // d4n::f()
        private MethodInfo _nyGetCurrentActionMethod;  // ny::a() -> bgn
        private FieldInfo _nyActionsDictField;         // ny::a (Dictionary<ActionReference<cst>, atp>)
        private FieldInfo _bm6TacticField;             // bm6::c (ckn)
        private MethodInfo _cknAbortMethod;            // ckn::avf()
        private MethodInfo _entityGetAspectAleMethod;  // b0b::GetAspect<ale>()
        private MethodInfo _aleMoveToTileMethod;       // ale::a(ak1, double, int, int, bool) -> djk
        private MethodInfo _audGetTileAtMethod;        // aud::a(int, int) -> ak1

        private FieldInfo _aneKeyField;                // ane::a (Keys)
        private FieldInfo _aneModifiersField;          // ane::b (List<Keys>)
        private MethodInfo _dkaIsInputBlockedMethod;   // dka::alg() -> bool
        private FieldInfo _dkaSubInterfaceField;       // dka::g (e26)
        private MethodInfo _subInterfaceIsOpenMethod;  // LocaleSubInterfaceController::j() -> bool

        // Companion Loot Pack Container UI & Weight Limit API (ps/dka, aiq, ece, c15, dcw, b3w, dkk, coh, bk3, c69)
        public bool HasContainerPackApi { get; private set; }
        private MethodInfo _getUiServiceMethod;        // bpo::GetService<ps>() -> dka
        private MethodInfo _dkaCloseOverlaysMethod;    // dka::d()
        private MethodInfo _dkaOpenInventoryMethod;    // dka::alv()
        private FieldInfo _dkaContainerCtrlField;      // dka::e (aiq)
        private MethodInfo _containerCtrlIsOpenMethod; // LocaleSubInterfaceController<c15,ece>::j() -> bool
        private MethodInfo _containerCtrlCloseMethod;  // LocaleSubInterfaceController<c15,ece>::ad()
        private MethodInfo _containerCtrlOpenMethod;   // LocaleSubInterfaceController<c15,ece>::a(ece)
        private MethodInfo _containerCtrlGetWindowMethod; // LocaleSubInterfaceController<c15,ece>::h() -> c15
        private MethodInfo _containerCtrlGetOwnerMethod;  // aiq::a() -> object
        private ConstructorInfo _eceCtor;              // ece::.ctor(string, c5x, dbi, csy, bool, object)
        private MethodInfo _c15SetTitleMethod;         // euz::g(string)
        private Type _dcwType;                         // dcw (Inventory)
        private ConstructorInfo _dcwCtor;              // dcw::.ctor()
        private MethodInfo _dcwGetTotalWeightMethod;   // dcw::a() -> double
        private MethodInfo _dcwGetItemsMethod;         // dcw::z2() -> List<coh>
        private MethodInfo _dcwClearMethod;            // dcw::z7()
        private MethodInfo _efkGetInventoryMethod;     // efk::m() -> dcw
        private Type _b3wType;                         // b3w (InventoryGridControl)
        private MethodInfo _b3wGetInventoryMethod;     // b3w::x() -> dbi
        private Type _dkkType;                         // dkk (InventorySlotControl)
        private MethodInfo _dkkGetInventoryMethod;     // dkk::d() -> dbi
        private MethodInfo _ebkGetCurrentItemMethod;   // ebk::yx() -> coh
        private MethodInfo _cohGetWeightMethod;        // coh::f() -> double
        private MethodInfo _cohGetStackCountMethod;    // coh::agg() -> int
        private MethodInfo _cohGetTemplateMethod;      // coh::agj() -> bk3
        private MethodInfo _bk3GetUnitWeightMethod;    // bk3::a4() -> double
        private MethodInfo _bk3GetMaxStackMethod;      // bk3::be() -> int
        private MethodInfo _c69CanStackMethod;         // c69::a(coh, coh) -> bool

        // Dialog aspect & DialogModel
        private ConstructorInfo _bn5Ctor;              // bn5::.ctor(c5x)
        private MethodInfo _bn5SetDialogNameMethod;    // bn5::b(string)
        private MethodInfo _bn5SetActorIdMethod;       // bn5::a(string)
        private MethodInfo _bn5SetFlagBMethod;         // bn5::b(bool)
        private MethodInfo _bn5SetFlagAMethod;         // bn5::a(bool)
        private ConstructorInfo _c0sCtor;              // c0s::.ctor(c5x)

        private ConstructorInfo _azmCtor;
        private MethodInfo _azmGetNameMethod;          // azm::e()
        private MethodInfo _azmGetRootMethod;          // azm::b() -> d55
        private MethodInfo _azmSetRootMethod;          // azm::a(d55)
        private MethodInfo _azmGetActorsMethod;        // azm::a() -> List<ax8>
        private ConstructorInfo _ax8Ctor;              // ax8::.ctor(string)
        private ConstructorInfo _ad7Ctor;
        private MethodInfo _ad7GetResponsesMethod;     // ad7::a() -> Collection<atr>
        private MethodInfo _ad7GetSpeakerMethod;       // ad7::b() -> ax8
        private MethodInfo _ad7SetSpeakerMethod;       // ad7::b(ax8)
        private MethodInfo _ad7GetListenerMethod;      // ad7::c() -> ax8
        private MethodInfo _ad7SetListenerMethod;      // ad7::a(ax8)
        private ConstructorInfo _atrCtor;
        private MethodInfo _atrGetTagMethod;           // atr::c() -> object
        private MethodInfo _atrSetTagMethod;           // atr::a(object)
        private MethodInfo _d55GetChildrenMethod;      // d55::k() -> Collection<d55>
        private MethodInfo _dzcGetTextsMethod;         // dzc::f() -> Dictionary<string,string>
        private MethodInfo _dzcGetActionsMethod;       // dzc::e() -> Collection<esc>

        private readonly Assembly _gameAsm;
        private readonly ModLogger _logger;

        public UnderrailCompanionApi(Assembly gameAsm, ModLogger logger)
        {
            _gameAsm = gameAsm;
            _logger = logger;
            ResolveSymbols();
        }

        private void ResolveSymbols()
        {
            try
            {
                const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
                const BindingFlags AnyFlat = Any | BindingFlags.FlattenHierarchy;

                Type bpoType = ReqType("bpo");
                Type cnkType = ReqType("cnk");
                Type d6fType = ReqType("d6f");
                Type d6jType = ReqType("d6j");
                Type b2eType = ReqType("b2e");
                Type c5kType = ReqType("c5k");
                Type cytType = ReqType("cyt");
                Type c2wType = ReqType("c2w");
                Type au2Type = ReqType("au2");
                Type c1aType = ReqType("c1a");
                Type csdType = ReqType("csd");
                Type caeType = ReqType("cae");
                Type amcType = ReqType("amc");
                Type efkType = ReqType("efk");
                Type nwType = ReqType("nw");
                Type bn2Type = ReqType("bn2");
                Type echType = ReqType("ech");
                Type toType = ReqType("to");
                Type csnType = ReqType("csn");
                Type a0lType = ReqType("a0l");
                Type dkaType = ReqType("dka");
                Type propColType = ReqType("Ouroboros.Common.Data.PropertyCollection");

                _c5xType = ReqType("c5x");
                _b0bType = ReqType("b0b");
                _audType = ReqType("aud");
                _j7Type = ReqType("j7");
                _bn5Type = ReqType("bn5");
                _c0sType = ReqType("c0s");
                _bm6Type = ReqType("bm6");
                _pdType = ReqType("pd");
                _aqsType = ReqType("aqs");
                _c96Type = ReqType("c96");
                _c2nType = ReqType("c2n");
                _d8oType = ReqType("d8o");
                _hRelationType = ReqType("h");
                _azmType = ReqType("azm");
                _ax8Type = ReqType("ax8");
                _ad7Type = ReqType("ad7");
                _atrType = ReqType("atr");
                _d55Type = ReqType("d55");
                _dzcType = ReqType("dzc");
                _eopType = _gameAsm.GetType("eop", false);
                _d5uType = _gameAsm.GetType("d5u", false);
                _b6eType = _gameAsm.GetType("b6e", false);
                if (_b6eType != null)
                {
                    _b6eScriptField = _b6eType.GetField("a", Any);
                }
                _b0nType = _gameAsm.GetType("b0n", false);

                // Hook targets
                ZoneEnterMethod = d6fType.GetMethod("ars", Any, null, Type.EmptyTypes, null);
                ZoneExitMethod = d6fType.GetMethod("arr", Any, null, new[] { typeof(bool) }, null);
                LoadGameMethod = d6fType.GetMethod("ari", Any, null, new[] { typeof(string), typeof(bool) }, null);
                AiCreateBehaviorMethod = _bm6Type.GetMethod("h", Any, null, Type.EmptyTypes, null);
                AiUpdateTickMethod = _bm6Type.GetMethod("a", Any, null, new[] { typeof(TimeSpan), typeof(TimeSpan) }, null);
                Type edsType = _gameAsm.GetType("eds", false);
                if (edsType != null)
                {
                    AiCombatUpdateMethod = _bm6Type.GetMethod("b", Any, null, new[] { edsType }, null);
                }
                Type aneType = _gameAsm.GetType("ane", false);
                if (aneType != null)
                {
                    PlayfieldKeyDownMethod = dkaType.GetMethod("a", Any, null, new[] { typeof(object), aneType }, null);
                }
                Type eqfType = _gameAsm.GetType("eqf", false);
                if (eqfType != null)
                {
                    DogSitOrBarkCondMethod = eqfType.GetMethod("e", Any, null, new[] { typeof(TimeSpan), typeof(double) }, null);
                    DogStandOrScratchCondMethod = eqfType.GetMethod("b", Any, null, new[] { typeof(TimeSpan), typeof(double) }, null);
                }
                FollowTargetStartActionMethod = _aqsType.GetMethod("ru", Any, null, new[] { typeof(TimeSpan), typeof(double) }, null);
                _em1Type = _gameAsm.GetType("em1", false);
                if (_em1Type != null)
                {
                    _em1SetMaxRepathsMethod = _em1Type.GetMethod("c", Any, null, new[] { typeof(int) }, null);
                }
                foreach (MethodInfo mi in dkaType.GetMethods(Any))
                {
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length == 10)
                    {
                        if (mi.Name == "amu" && ps[0].ParameterType == typeof(string)) StartDialogByNameMethod = mi;
                        else if (mi.Name == "amv" && ps[0].ParameterType == _azmType) StartDialogByModelMethod = mi;
                    }
                }
                foreach (MethodInfo mi in _dzcType.GetMethods(Any))
                {
                    if (mi.Name == "b" && mi.GetParameters().Length == 2 && mi.ReturnType == typeof(void))
                    {
                        DialogExecuteActionsMethod = mi;
                        break;
                    }
                }
                Type bq8Type = _gameAsm.GetType("bq8", false);
                if (bq8Type != null)
                {
                    DialogNodeGetResponsesMethod = _ad7Type.GetMethod("a", Any, null, new[] { bq8Type, bq8Type }, null);
                }

                // Services
                MethodInfo genericGetService = null;
                foreach (MethodInfo mi in bpoType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name == "GetService" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 0)
                    {
                        genericGetService = mi;
                        break;
                    }
                }
                _getGameServiceMethod = genericGetService.MakeGenericMethod(cnkType);
                _getPlayfieldServiceMethod = genericGetService.MakeGenericMethod(d6jType);
                _getWorldStateMethod = cnkType.GetMethod("aqu", Any, null, Type.EmptyTypes, null);
                _getCurrentZoneMethod = cnkType.GetMethod("aqw", Any, null, Type.EmptyTypes, null);
                _worldGetZoneRefMethod = cytType.GetMethod("c", Any, null, Type.EmptyTypes, null);
                _zoneRefGetNameMethod = c2wType.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _worldGetPropsMethod = cytType.GetMethod("r", Any, null, Type.EmptyTypes, null);
                _worldGetPlayerCharMethod = cytType.GetMethod("v", Any, null, Type.EmptyTypes, null);
                _playerCharGetEntityMethod = au2Type.GetMethod("b", Any, null, Type.EmptyTypes, null);

                // PropertyCollection
                _propsGetItemMethod = propColType.GetMethod("get_Item", Any, null, new[] { typeof(string) }, null);
                _propsSetItemMethod = propColType.GetMethod("set_Item", Any, null, new[] { typeof(string), typeof(object) }, null);
                _propsHasPropMethod = propColType.GetMethod("HasProperty", Any, null, new[] { typeof(string) }, null);
                _propsRemovePropMethod = propColType.GetMethod("RemoveProperty", Any, null, new[] { typeof(string) }, null);

                // Zone / Area / Entity
                _zoneGetAreasMethod = c1aType.GetMethod("j", Any, null, Type.EmptyTypes, null);
                _zoneGetAreaByNameMethod = c1aType.GetMethod("n", Any, null, new[] { typeof(string) }, null);
                _zoneGetWaypointMethod = c1aType.GetMethod("g", Any, null, new[] { typeof(string) }, null);
                _zoneGetWaypointsMethod = c1aType.GetMethod("q", Any, null, Type.EmptyTypes, null);
                _wpGetNameMethod = csdType.GetMethod("y8", AnyFlat, null, Type.EmptyTypes, null);
                _wpGetAreaMethod = csdType.GetMethod("c", Any, null, Type.EmptyTypes, null);
                _wpGetPosMethod = csdType.GetMethod("g", Any, null, Type.EmptyTypes, null);
                _areaGetEntitiesMethod = _audType.GetMethod("d", Any, null, Type.EmptyTypes, null);
                _areaAddEntityMethod = _audType.GetMethod("a", Any, null, new[] { _b0bType }, null);
                _entityDespawnMethod = _b0bType.GetMethod("an", Any, null, Type.EmptyTypes, null);
                _entityGetGuidMethod = caeType.GetMethod("qe", Any, null, Type.EmptyTypes, null);
                _entityGetNameMethod = caeType.GetMethod("y8", Any, null, Type.EmptyTypes, null);
                _entitySetNameMethod = caeType.GetMethod("q", Any, null, new[] { typeof(string) }, null);
                _entityGetPosMethod = _b0bType.GetMethod("acr", Any, null, Type.EmptyTypes, null);
                _vector3Type = _entityGetPosMethod.ReturnType;
                Type direction = ReqType("Ouroboros.Playfield.Space.HorizontalDirection");
                AreaTransitionMethod = a0lType.GetMethod("a", Any, null, new[] {
                    _c5xType, _audType, _vector3Type, typeof(Nullable<>).MakeGenericType(direction), typeof(bool)
                }, null);
                _vec3X = _vector3Type.GetField("X");
                _vec3Y = _vector3Type.GetField("Y");
                _vec3Z = _vector3Type.GetField("Z");
                _vec3Ctor = _vector3Type.GetConstructor(new[] { typeof(float), typeof(float), typeof(float) });
                _entitySetPosMethod = _b0bType.GetMethod("acs", Any, null, new[] { _vector3Type }, null);
                _entityGetAreaMethod = _b0bType.GetMethod("ag", Any, null, Type.EmptyTypes, null);

                Type gunslingerScripts = _gameAsm.GetType("bw4", false);
                if (gunslingerScripts != null)
                {
                    _switchPlacesMethod = gunslingerScripts.GetMethod("m", Any, null,
                        new[] { _c5xType, _c5xType, typeof(Dictionary<string, object>) }, null);
                }
                if (!HasSwitchPlaces) _logger.Warn("Native Switch Places action unavailable; hiding the dialogue option.");

                MethodInfo setAspectGen = null;
                MethodInfo getAspectGen = null;
                foreach (MethodInfo mi in _b0bType.GetMethods(Any))
                {
                    if (mi.Name == "SetAspect" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 1) setAspectGen = mi;
                    if (mi.Name == "GetAspect" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 0) getAspectGen = mi;
                }
                _entitySetAspectJ7Method = setAspectGen.MakeGenericMethod(_j7Type);
                _entitySetAspectC0sMethod = setAspectGen.MakeGenericMethod(_c0sType);
                _entityGetAspectAmcMethod = getAspectGen.MakeGenericMethod(amcType);
                _entityGetAspectBm6Method = getAspectGen.MakeGenericMethod(_bm6Type);
                _entityGetAspectJ7Method = getAspectGen.MakeGenericMethod(_j7Type);
                _entityGetAspectC0sMethod = getAspectGen.MakeGenericMethod(_c0sType);
                Type nyType = _gameAsm.GetType("ny", false);
                Type e4tType = _gameAsm.GetType("e4t", false);
                if (nyType != null)
                {
                    _entityGetAspectNyMethod = getAspectGen.MakeGenericMethod(nyType);
                    foreach (MethodInfo mi in nyType.GetMethods(Any))
                    {
                        if (mi.Name == "a" && mi.GetParameters().Length == 4)
                        {
                            ParameterInfo[] ps = mi.GetParameters();
                            if (ps[2].ParameterType == typeof(bool) && ps[3].ParameterType == typeof(bool))
                            {
                                _nyEnqueueMethod = mi;
                                _atpEnumType = ps[1].ParameterType;
                                break;
                            }
                        }
                    }
                }

                // Blueprint & tile placement
                _playfieldGetBpLibMethod = d6jType.GetMethod("dv", Any, null, Type.EmptyTypes, null);
                _bpLibLoadMethod = b2eType.GetMethod("a", Any, null, new[] { typeof(string) }, null);
                _bpInstantiateMethod = c5kType.GetMethod("a", Any, null, new[] { typeof(Guid?), typeof(bool) }, null);
                foreach (MethodInfo mi in a0lType.GetMethods(Any))
                {
                    if (mi.Name == "a" && mi.ReturnType == _vector3Type)
                    {
                        ParameterInfo[] ps = mi.GetParameters();
                        if (ps.Length == 4 && ps[0].ParameterType == _audType && ps[1].ParameterType == _vector3Type && ps[2].ParameterType == _c5xType)
                        {
                            _findFreeTileMethod = mi;
                            break;
                        }
                    }
                }

                // Character / Stats / Health
                _efkNameField = efkType.GetField("d", Any);
                _efkLevelField = efkType.GetField("f", Any);
                _efkPassiveField = efkType.GetField("g", Any);
                _efkSetFactionMethod = efkType.GetMethod("e", Any, null, new[] { typeof(string) }, null);
                _efkSetPersonalRelMethod = efkType.GetMethod("a", Any, null, new[] { typeof(string), _hRelationType }, null);
                _efkSetHostilityScopeMethod = efkType.GetMethod("a", Any, null, new[] { _c2nType }, null);
                _efkGetFlagsMethod = efkType.GetMethod("al", Any, null, Type.EmptyTypes, null);
                _efkSetFlagsMethod = efkType.GetMethod("d", Any, null, new[] { _d8oType }, null);
                _efkGetCombatStatsMethod = efkType.GetMethod("a6", Any, null, Type.EmptyTypes, null);
                _efkGetBaseAbilitiesMethod = efkType.GetMethod("get_BaseAbilities", Any, null, Type.EmptyTypes, null);
                _efkSkillsField = efkType.GetField("o", Any);
                _bn2GetListMethod = bn2Type.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _echGetListMethod = echType.GetMethod("d", Any, null, Type.EmptyTypes, null);
                _toGetNameMethod = toType.GetMethod("d", Any, null, Type.EmptyTypes, null);
                _csnGetNameMethod = csnType.GetMethod("fh", Any, null, Type.EmptyTypes, null);
                _csnRecalcMethod = csnType.GetMethod("a", Any, null, new[] { efkType, typeof(int?) }, null);

                Type statIntType = toType.BaseType;
                _statGetBaseMethod = statIntType.GetMethod("f", Any, null, Type.EmptyTypes, null);
                _statSetBaseMethod = statIntType.GetMethod("a", Any, null, new[] { typeof(int) }, null);
                _statGetModMethod = statIntType.GetMethod("g", Any, null, Type.EmptyTypes, null);
                _statSetModMethod = statIntType.GetMethod("b", Any, null, new[] { typeof(int) }, null);

                _nwHealthVarField = nwType.GetField("m", Any);
                _nwRegenRateField = nwType.GetField("n", Any);
                _nwHealthModField = nwType.GetField("o", Any);
                _nwFixedHealthField = nwType.GetField("p", Any);
                _nwTempHealthMultField = nwType.GetField("q", Any);
                _nwTempHealthFlatField = nwType.GetField("r", Any);
                _nwRecalcHealthMethod = nwType.GetMethod("h", Any, null, Type.EmptyTypes, null);
                RecalcHealthMethod = _nwRecalcHealthMethod;
                if (nwType.BaseType != null)
                {
                    _dzzGetOwnerMethod = nwType.BaseType.GetMethod("a1", Any, null, Type.EmptyTypes, null);
                }
                _efkIsDeadMethod = efkType.GetMethod("p", Any, null, Type.EmptyTypes, null);

                Type eufType = _gameAsm.GetType("euf", false);
                if (eufType != null)
                {
                    _eufGetDifficultyMethod = eufType.GetMethod("b", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
                    if (_eufGetDifficultyMethod != null && _eufGetDifficultyMethod.ReturnType != null)
                    {
                        _difficultyPlayerHealthModField = _eufGetDifficultyMethod.ReturnType.GetField("PlayerHealthModifier", Any);
                    }
                }

                Type aiyType = _gameAsm.GetType("aiy", false);
                if (aiyType != null)
                {
                    BindingFlags staticAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                    FieldInfo a1Field = aiyType.GetField("a1", staticAny);
                    FieldInfo a2Field = aiyType.GetField("a2", staticAny);
                    FieldInfo a3Field = aiyType.GetField("a3", staticAny);
                    if (a1Field != null && a1Field.FieldType == typeof(float)) _healthPerLevel = (float)a1Field.GetValue(null);
                    if (a2Field != null && a2Field.FieldType == typeof(float)) _healthPerCon = (float)a2Field.GetValue(null);
                    if (a3Field != null && a3Field.FieldType == typeof(float)) _healthPerConPerLevel = (float)a3Field.GetValue(null);
                }

                Type bvFloatType = _nwHealthVarField.FieldType;
                _bvGetMaxMethod = bvFloatType.GetMethod("zm", Any, null, Type.EmptyTypes, null);
                _bvSetMaxMethod = bvFloatType.GetMethod("zn", Any, null, new[] { typeof(float) }, null);
                _bvGetCurMethod = bvFloatType.GetMethod("zo", Any, null, Type.EmptyTypes, null);
                _bvSetCurMethod = bvFloatType.GetMethod("zp", Any, null, new[] { typeof(float) }, null);

                // AI / FollowTarget
                _bm6BehaviorField = _bm6Type.GetField("b", Any);
                _bm6GetPropsMethod = _bm6Type.GetMethod("y6", Any, null, Type.EmptyTypes, null);
                _bm6GetEntityMethod = _bm6Type.GetMethod("a8", AnyFlat, null, Type.EmptyTypes, null);
                _pdGetChildrenMethod = _pdType.GetMethod("g", Any, null, Type.EmptyTypes, null);
                _pdAddChildMethod = _pdType.GetMethod("a", Any, null, new[] { _c96Type }, null);
                _pdActiveChild = _pdType.GetField("b", Any);
                _abortBehavior = _c96Type.GetMethod("ack", Any, null, Type.EmptyTypes, null);
                _aqsCtor = _aqsType.GetConstructor(Any, null, new[] { typeof(string) }, null);
                _aqsMarginField = _aqsType.GetField("b", Any);
                _c96PriorityField = _c96Type.GetField("c", Any);
                _c96GetNameMethod = _c96Type.GetMethod("j", Any, null, Type.EmptyTypes, null);
                _c96GetAiMethod = _c96Type.GetMethod("lu", AnyFlat, null, Type.EmptyTypes, null);
                _amcIdleStateField = amcType.GetField("ap", Any);
                _amcIdleFrameField = amcType.GetField("aq", Any);
                if (_amcIdleStateField != null)
                {
                    _characterStateEnumType = Nullable.GetUnderlyingType(_amcIdleStateField.FieldType);
                }
                if (e4tType != null && _characterStateEnumType != null)
                {
                    _e4tCtor = e4tType.GetConstructor(Any, null, new[]
                    {
                        amcType, _characterStateEnumType, typeof(int), typeof(int), typeof(int?), typeof(int)
                    }, null);
                }

                // Stealth sync, survival, vehicle, and container pack APIs
                ResolveStealthSymbols(efkType, amcType, Any);
                ResolveFearRetreatAndHotkeySymbols(bpoType, efkType, amcType, dkaType, genericGetService, Any, AnyFlat);
                ResolveContainerPackSymbols(dkaType, efkType, genericGetService, Any, AnyFlat);

                // Dialog aspect & DialogModel
                _bn5Ctor = _bn5Type.GetConstructor(Any, null, new[] { _c5xType }, null);
                _bn5SetDialogNameMethod = _bn5Type.GetMethod("b", Any, null, new[] { typeof(string) }, null);
                _bn5SetActorIdMethod = _bn5Type.GetMethod("a", Any, null, new[] { typeof(string) }, null);
                _bn5SetFlagBMethod = _bn5Type.GetMethod("b", Any, null, new[] { typeof(bool) }, null);
                _bn5SetFlagAMethod = _bn5Type.GetMethod("a", Any, null, new[] { typeof(bool) }, null);
                _c0sCtor = _c0sType.GetConstructor(Any, null, new[] { _c5xType }, null);

                _azmCtor = _azmType.GetConstructor(Any, null, Type.EmptyTypes, null);
                _azmGetNameMethod = _azmType.GetMethod("e", Any, null, Type.EmptyTypes, null);
                _azmGetRootMethod = _azmType.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _azmSetRootMethod = _azmType.GetMethod("a", Any, null, new[] { _d55Type }, null);
                _azmGetActorsMethod = _azmType.GetMethod("a", Any, null, Type.EmptyTypes, null);
                _ax8Ctor = _ax8Type.GetConstructor(Any, null, new[] { typeof(string) }, null);
                _ad7Ctor = _ad7Type.GetConstructor(Any, null, Type.EmptyTypes, null);
                _ad7GetResponsesMethod = _ad7Type.GetMethod("a", Any, null, Type.EmptyTypes, null);
                _ad7GetSpeakerMethod = _ad7Type.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _ad7SetSpeakerMethod = _ad7Type.GetMethod("b", Any, null, new[] { _ax8Type }, null);
                _ad7GetListenerMethod = _ad7Type.GetMethod("c", Any, null, Type.EmptyTypes, null);
                _ad7SetListenerMethod = _ad7Type.GetMethod("a", Any, null, new[] { _ax8Type }, null);
                _atrCtor = _atrType.GetConstructor(Any, null, Type.EmptyTypes, null);
                _atrGetTagMethod = _atrType.GetMethod("c", Any, null, Type.EmptyTypes, null);
                _atrSetTagMethod = _atrType.GetMethod("a", Any, null, new[] { typeof(object) }, null);
                _d55GetChildrenMethod = _d55Type.GetMethod("k", Any, null, Type.EmptyTypes, null);
                _dzcGetTextsMethod = _dzcType.GetMethod("f", Any, null, Type.EmptyTypes, null);
                _dzcGetActionsMethod = _dzcType.GetMethod("e", Any, null, Type.EmptyTypes, null);

                Require("ZoneEnterMethod", ZoneEnterMethod);
                Require("AreaTransitionMethod", AreaTransitionMethod);
                Require("ZoneExitMethod", ZoneExitMethod);
                Require("LoadGameMethod", LoadGameMethod);
                Require("AiCreateBehaviorMethod", AiCreateBehaviorMethod);
                Require("StartDialogByNameMethod", StartDialogByNameMethod);
                Require("StartDialogByModelMethod", StartDialogByModelMethod);
                Require("DialogExecuteActionsMethod", DialogExecuteActionsMethod);
                Require("_findFreeTileMethod", _findFreeTileMethod);
                Require("_aqsCtor", _aqsCtor);
                Require("_bn5Ctor", _bn5Ctor);

                IsInitialized = true;
                _logger.Info("UnderrailCompanionApi initialized successfully.");
            }
            catch (Exception ex)
            {
                IsInitialized = false;
                _logger.Error("Failed to initialize UnderrailCompanionApi.", ex);
            }
        }

        private Type ReqType(string name)
        {
            Type t = _gameAsm.GetType(name, false);
            if (t == null) throw new TypeLoadException("Type not found in underrail.exe: " + name);
            return t;
        }

        private static void Require(string name, object val)
        {
            if (val == null) throw new MissingMemberException("Required companion API symbol not found: " + name);
        }

        // --- World & Save-Persistent Property Helpers ---

        public object GetWorldState()
        {
            object svc = _getGameServiceMethod.Invoke(null, null);
            return svc != null ? _getWorldStateMethod.Invoke(svc, null) : null;
        }

        public object GetCurrentZone()
        {
            object svc = _getGameServiceMethod.Invoke(null, null);
            return svc != null ? _getCurrentZoneMethod.Invoke(svc, null) : null;
        }

        public string GetCurrentZoneName()
        {
            object world = GetWorldState();
            if (world != null)
            {
                object zoneRef = _worldGetZoneRefMethod.Invoke(world, null);
                string refName = zoneRef != null ? _zoneRefGetNameMethod.Invoke(zoneRef, null) as string : null;
                if (!string.IsNullOrEmpty(refName)) return refName;
            }
            object zone = GetCurrentZone();
            return zone != null ? GetEntityName(zone) : null;
        }

        public object GetGlobalProperties()
        {
            object world = GetWorldState();
            return world != null ? _worldGetPropsMethod.Invoke(world, null) : null;
        }

        public object GetProperty(object propCollection, string key)
        {
            if (propCollection == null || string.IsNullOrEmpty(key)) return null;
            if (!(bool)_propsHasPropMethod.Invoke(propCollection, new object[] { key })) return null;
            return _propsGetItemMethod.Invoke(propCollection, new object[] { key });
        }

        public void SetProperty(object propCollection, string key, object value)
        {
            if (propCollection == null || string.IsNullOrEmpty(key)) return;
            _propsSetItemMethod.Invoke(propCollection, new object[] { key, value });
        }

        public void RemoveProperty(object propCollection, string key)
        {
            if (propCollection == null || string.IsNullOrEmpty(key)) return;
            _propsRemovePropMethod.Invoke(propCollection, new object[] { key });
        }

        public bool GetGlobalBool(string key, bool defaultValue = false)
        {
            object val = GetProperty(GetGlobalProperties(), key);
            return val is bool ? (bool)val : defaultValue;
        }

        public void SetGlobalBool(string key, bool value)
        {
            SetProperty(GetGlobalProperties(), key, value);
        }

        public string GetGlobalString(string key, string defaultValue = null)
        {
            object val = GetProperty(GetGlobalProperties(), key);
            return val as string ?? defaultValue;
        }

        public void SetGlobalString(string key, string value)
        {
            SetProperty(GetGlobalProperties(), key, value ?? string.Empty);
        }

        public float GetGlobalFloat(string key, float defaultValue = 0f)
        {
            object val = GetProperty(GetGlobalProperties(), key);
            if (val is float) return (float)val;
            if (val is double) return (float)(double)val;
            if (val is int) return (int)val;
            return defaultValue;
        }

        public void SetGlobalFloat(string key, float value)
        {
            SetProperty(GetGlobalProperties(), key, value);
        }

        public object GetGlobalObject(string key)
        {
            return GetProperty(GetGlobalProperties(), key);
        }

        public void SetGlobalObject(string key, object value)
        {
            SetProperty(GetGlobalProperties(), key, value);
        }

        public void RemoveGlobalProperty(string key)
        {
            RemoveProperty(GetGlobalProperties(), key);
        }

        // --- Player & Entity Helpers ---

        public object GetPlayerEntity()
        {
            object world = GetWorldState();
            if (world == null) return null;
            object playerChar = _worldGetPlayerCharMethod.Invoke(world, null);
            return playerChar != null ? _playerCharGetEntityMethod.Invoke(playerChar, null) : null;
        }

        public int GetPlayerLevel()
        {
            object world = GetWorldState();
            if (world == null) return 1;
            object playerChar = _worldGetPlayerCharMethod.Invoke(world, null);
            if (playerChar == null) return 1;
            int lvl = (int)_efkLevelField.GetValue(playerChar);
            return lvl < 1 ? 1 : lvl;
        }

        public Guid GetEntityGuid(object entity)
        {
            if (entity == null) return Guid.Empty;
            return (Guid)_entityGetGuidMethod.Invoke(entity, null);
        }

        public string GetEntityName(object entity)
        {
            if (entity == null) return null;
            return _entityGetNameMethod.Invoke(entity, null) as string;
        }

        public void SetEntityName(object entity, string name)
        {
            if (entity == null || string.IsNullOrEmpty(name)) return;
            _entitySetNameMethod.Invoke(entity, new object[] { name });
        }

        public object GetEntityArea(object entity)
        {
            return entity != null ? _entityGetAreaMethod.Invoke(entity, null) : null;
        }

        public object GetEntityPosition(object entity)
        {
            return entity != null ? _entityGetPosMethod.Invoke(entity, null) : null;
        }

        public void ReadVector3(object vec3, out float x, out float y, out float z)
        {
            x = (float)_vec3X.GetValue(vec3);
            y = (float)_vec3Y.GetValue(vec3);
            z = (float)_vec3Z.GetValue(vec3);
        }

        public object CreateVector3(float x, float y, float z)
        {
            return _vec3Ctor.Invoke(new object[] { x, y, z });
        }

        public object GetAmcAspect(object entity)
        {
            return entity != null ? _entityGetAspectAmcMethod.Invoke(entity, null) : null;
        }

        public object GetAiAspect(object entity)
        {
            return entity != null ? _entityGetAspectBm6Method.Invoke(entity, null) : null;
        }

        public object GetAiProperties(object bm6)
        {
            return bm6 != null ? _bm6GetPropsMethod.Invoke(bm6, null) : null;
        }

        public object GetEntityFromAi(object bm6)
        {
            return bm6 != null ? _bm6GetEntityMethod.Invoke(bm6, null) : null;
        }

        public void SetMoveActionMaxRepaths(object moveAction, int maxRepaths)
        {
            if (moveAction == null || _em1Type == null || _em1SetMaxRepathsMethod == null) return;
            if (_em1Type.IsInstanceOfType(moveAction))
            {
                _em1SetMaxRepathsMethod.Invoke(moveAction, new object[] { maxRepaths });
            }
        }

        public object GetEntityFromBehavior(object behaviorNode)
        {
            if (behaviorNode == null || _c96GetAiMethod == null) return null;
            object bm6 = _c96GetAiMethod.Invoke(behaviorNode, null);
            return GetEntityFromAi(bm6);
        }

        // --- Stealth Sync Helpers ---

        private void ResolveStealthSymbols(Type efkType, Type amcType, BindingFlags any)
        {
            try
            {
                _efkGetStatusFlagsMethod = efkType.GetMethod("ai", any, null, Type.EmptyTypes, null);
                _efkIsInCombatMethod = efkType.GetMethod("ap", any, null, Type.EmptyTypes, null);
                _efkGetAbilitiesMethod = efkType.GetMethod("bi", any, null, Type.EmptyTypes, null);
                _efkGetCooldownsMethod = efkType.GetMethod("bd", any, null, Type.EmptyTypes, null);

                Type cbgType = _gameAsm.GetType("cbg", false);
                Type cyrType = _gameAsm.GetType("cyr", false);
                Type c40Type = _gameAsm.GetType("c40", false);
                Type c3nType = _gameAsm.GetType("c3n", false);
                Type dgkType = _gameAsm.GetType("dgk", false);
                Type eruType = _gameAsm.GetType("eru", false);
                Type ecfType = _gameAsm.GetType("ecf", false);
                Type avType = _gameAsm.GetType("av", false);
                Type cpType = _gameAsm.GetType("cp", false);
                _e5bType = _gameAsm.GetType("e5b", false);
                _bl6Type = _gameAsm.GetType("bl6", false);

                if (cbgType != null) _cbgIsStealthedField = cbgType.GetField("g", any);
                if (cyrType != null && c3nType != null)
                {
                    _cyrHasAbilityTypeMethod = cyrType.GetMethod("a", any, null, new[] { typeof(Type) }, null);
                    _cyrAddAbilityMethod = cyrType.GetMethod("b", any, null, new[] { c3nType }, null);
                }
                if (c40Type != null) _c40RemoveCooldownMethod = c40Type.GetMethod("a", any, null, new[] { typeof(string) }, null);
                if (_e5bType != null) _e5bCooldownKeyField = _e5bType.GetField("d", any);

                if (dgkType != null && _e5bType != null)
                {
                    foreach (MethodInfo mi in dgkType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    {
                        if (mi.Name == "Get" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 0)
                        {
                            _dgkGetStealthAbilityMethod = mi.MakeGenericMethod(_e5bType);
                            break;
                        }
                    }
                }

                if (eruType != null)
                {
                    foreach (ConstructorInfo ci in eruType.GetConstructors(any))
                    {
                        ParameterInfo[] ps = ci.GetParameters();
                        if (ps.Length == 1 && ps[0].ParameterType.IsGenericType)
                        {
                            _eruCtor = ci;
                            _entityAspectRefAmcCtor = ps[0].ParameterType.GetConstructor(any, null, new[] { amcType }, null);
                            break;
                        }
                    }
                }

                if (ecfType != null && c3nType != null)
                {
                    foreach (MethodInfo mi in ecfType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    {
                        if (mi.Name == "a")
                        {
                            ParameterInfo[] ps = mi.GetParameters();
                            if (ps.Length == 3 && ps[0].ParameterType == c3nType && ps[2].ParameterType == typeof(object))
                            {
                                _ecfCreateInvocationMethod = mi;
                                break;
                            }
                        }
                    }
                }

                if (avType != null) _avCanExecuteMethod = avType.GetMethod("yw", any, null, Type.EmptyTypes, null);
                if (cpType != null && _bl6Type != null)
                {
                    _cpExecuteAbilityMethod = cpType.GetMethod("a", any, null, new[] { _bl6Type, _c5xType, typeof(bool) }, null);
                }

                HasStealthApi =
                    AiUpdateTickMethod != null &&
                    _efkGetStatusFlagsMethod != null &&
                    _cbgIsStealthedField != null &&
                    _efkIsInCombatMethod != null &&
                    _efkGetAbilitiesMethod != null &&
                    _cyrHasAbilityTypeMethod != null &&
                    _cyrAddAbilityMethod != null &&
                    _e5bType != null &&
                    _dgkGetStealthAbilityMethod != null &&
                    _entityAspectRefAmcCtor != null &&
                    _eruCtor != null &&
                    _ecfCreateInvocationMethod != null &&
                    _bl6Type != null &&
                    _avCanExecuteMethod != null &&
                    _cpExecuteAbilityMethod != null;

                if (HasStealthApi)
                {
                    _logger.Info("Companion stealth sync API resolved successfully.");
                }
                else
                {
                    _logger.Warn("Companion stealth sync API could not resolve all symbols; stealth matching will be inactive.");
                }
            }
            catch (Exception ex)
            {
                HasStealthApi = false;
                _logger.Warn("Failed to resolve companion stealth sync API: " + ex.Message);
            }
        }

        public bool IsPlayerInStealth()
        {
            if (!HasStealthApi) return false;
            object world = GetWorldState();
            if (world == null) return false;
            object playerChar = _worldGetPlayerCharMethod.Invoke(world, null);
            return IsCharacterInStealth(playerChar);
        }

        public bool IsCharacterInStealth(object efk)
        {
            if (!HasStealthApi || efk == null) return false;
            object statusFlags = _efkGetStatusFlagsMethod.Invoke(efk, null);
            return statusFlags != null && (bool)_cbgIsStealthedField.GetValue(statusFlags);
        }

        public bool IsCharacterInCombat(object efk)
        {
            if (!HasStealthApi || efk == null) return false;
            return (bool)_efkIsInCombatMethod.Invoke(efk, null);
        }

        public bool EnsureStealthAbility(object efk)
        {
            if (!HasStealthApi || efk == null) return false;
            object abilities = _efkGetAbilitiesMethod.Invoke(efk, null);
            if (abilities == null) return false;

            if ((bool)_cyrHasAbilityTypeMethod.Invoke(abilities, new object[] { _e5bType }))
            {
                return true;
            }

            object stealthAbility = _dgkGetStealthAbilityMethod.Invoke(null, null);
            if (stealthAbility == null) return false;
            _cyrAddAbilityMethod.Invoke(abilities, new object[] { stealthAbility });
            return true;
        }

        /// <summary>
        /// Enters or exits Underrail's native Stealth Mode (e5b / dmy) on a companion character,
        /// producing the exact native stealth mechanics and pulsing dark translucent sprite effect (dvj).
        /// </summary>
        public bool TrySetCharacterStealth(object entity, object amc, object efk, bool enterStealth)
        {
            return TrySetCharacterStealth(entity, amc, efk, enterStealth, true);
        }

        public bool TrySetCharacterStealth(object entity, object amc, object efk, bool enterStealth, bool clearCooldown)
        {
            if (!HasStealthApi || entity == null || amc == null || efk == null) return false;

            bool current = IsCharacterInStealth(efk);
            if (current == enterStealth) return true;

            if (!EnsureStealthAbility(efk)) return false;

            // Match ah9::y on a new player toggle. Retries can respect the native cooldown after detection.
            if (enterStealth && clearCooldown && _efkGetCooldownsMethod != null && _c40RemoveCooldownMethod != null && _e5bCooldownKeyField != null)
            {
                object cooldowns = _efkGetCooldownsMethod.Invoke(efk, null);
                string cdKey = _e5bCooldownKeyField.GetValue(null) as string;
                if (cooldowns != null && !string.IsNullOrEmpty(cdKey))
                {
                    _c40RemoveCooldownMethod.Invoke(cooldowns, new object[] { cdKey });
                }
            }

            object stealthAbility = _dgkGetStealthAbilityMethod.Invoke(null, null);
            if (stealthAbility == null) return false;

            object aspectRef = _entityAspectRefAmcCtor.Invoke(new object[] { amc });
            object invokerRef = _eruCtor.Invoke(new object[] { aspectRef });
            object invocation = _ecfCreateInvocationMethod.Invoke(null, new object[] { stealthAbility, invokerRef, null });
            if (invocation == null || !_bl6Type.IsInstanceOfType(invocation)) return false;

            bool canExec = (bool)_avCanExecuteMethod.Invoke(invocation, null);
            if (!canExec) return false;

            object action = _cpExecuteAbilityMethod.Invoke(null, new object[] { invocation, entity, false });
            return action != null;
        }

        // --- Fear (Panic Mode), Combat Retreat AI, and Hotkey Helpers ---

        private void ResolveFearRetreatAndHotkeySymbols(
            Type bpoType,
            Type efkType,
            Type amcType,
            Type dkaType,
            MethodInfo genericGetService,
            BindingFlags any,
            BindingFlags anyFlat)
        {
            try
            {
                // 1. Fear status (axo) & status flags (cbg)
                Type cbgType = _gameAsm.GetType("cbg", false);
                Type br5Type = _gameAsm.GetType("br5", false);
                Type elsType = _gameAsm.GetType("els", false);
                Type axoType = _gameAsm.GetType("axo", false);
                Type d0uType = _gameAsm.GetType("d0u", false);

                if (cbgType != null)
                {
                    _cbgIsFearedField = cbgType.GetField("i", any);
                    _cbgIsStunnedField = cbgType.GetField("a", any);
                    _cbgIsIncapacitatedField = cbgType.GetField("c", any);
                }
                _efkGetStatusMgrMethod = efkType.GetMethod("a7", any, null, Type.EmptyTypes, null);
                if (br5Type != null && elsType != null)
                {
                    _br5AddStatusMethod = br5Type.GetMethod("a", any, null, new[] { elsType, typeof(bool), typeof(bool), typeof(bool) }, null);
                    _br5GetEffectsMethod = br5Type.GetMethod("d", any, null, Type.EmptyTypes, null);
                    _elsGetIdMethod = elsType.GetMethod("l", any, null, Type.EmptyTypes, null);
                    _elsGetStateMethod = elsType.GetMethod("h", any, null, Type.EmptyTypes, null);
                }
                if (axoType != null)
                {
                    _axoFearCtor = axoType.GetConstructor(any, null, new[] { typeof(int), typeof(object) }, null);
                }
                if (d0uType != null)
                {
                    _turnDurationMsField = d0uType.GetField("b", any);
                }

                HasFearApi =
                    _efkGetStatusMgrMethod != null &&
                    _br5AddStatusMethod != null &&
                    _axoFearCtor != null &&
                    _turnDurationMsField != null;

                // 2. Combat retreat AI (d02, d4n, ny, ale, ak1, aud)
                Type d02Type = _gameAsm.GetType("d02", false);
                Type d4nType = _gameAsm.GetType("d4n", false);
                Type nyType = _gameAsm.GetType("ny", false);
                Type aleType = _gameAsm.GetType("ale", false);
                Type ak1Type = _gameAsm.GetType("ak1", false);

                if (d02Type != null && genericGetService != null)
                {
                    _getCombatServiceMethod = genericGetService.MakeGenericMethod(d02Type);
                    _d02GetCombatantMethod = d02Type.GetMethod("ahu", any, null, new[] { efkType }, null);
                    _d02GetActiveCombatantMethod = d02Type.GetMethod("ahe", any, null, Type.EmptyTypes, null);
                    _d02GetTurnStateMethod = d02Type.GetMethod("ahi", any, null, Type.EmptyTypes, null);
                }
                if (d4nType != null)
                {
                    _d4nEndTurnMethod = d4nType.GetMethod("f", any, null, Type.EmptyTypes, null);
                }
                if (nyType != null)
                {
                    _nyGetCurrentActionMethod = nyType.GetMethod("a", any, null, Type.EmptyTypes, null);
                    _nyActionsDictField = nyType.GetField("a", any);
                }
                if (_bm6Type != null)
                {
                    _bm6TacticField = _bm6Type.GetField("c", any);
                    if (_bm6TacticField != null && _bm6TacticField.FieldType != null)
                    {
                        _cknAbortMethod = _bm6TacticField.FieldType.GetMethod("avf", any, null, Type.EmptyTypes, null);
                    }
                }
                if (aleType != null && ak1Type != null)
                {
                    MethodInfo genericGetAspect = null;
                    foreach (MethodInfo mi in _b0bType.GetMethods(anyFlat))
                    {
                        if (mi.Name == "GetAspect" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 0)
                        {
                            genericGetAspect = mi;
                            break;
                        }
                    }
                    if (genericGetAspect != null)
                    {
                        _entityGetAspectAleMethod = genericGetAspect.MakeGenericMethod(aleType);
                    }
                    _aleMoveToTileMethod = aleType.GetMethod("a", any, null, new[] { ak1Type, typeof(double), typeof(int), typeof(int), typeof(bool) }, null);
                }
                if (_audType != null)
                {
                    _audGetTileAtMethod = _audType.GetMethod("a", any, null, new[] { typeof(int), typeof(int) }, null);
                }

                HasCombatRetreatApi =
                    AiCombatUpdateMethod != null &&
                    _getCombatServiceMethod != null &&
                    _d02GetCombatantMethod != null &&
                    _d02GetActiveCombatantMethod != null &&
                    _d02GetTurnStateMethod != null &&
                    _d4nEndTurnMethod != null &&
                    _entityGetAspectNyMethod != null &&
                    _nyGetCurrentActionMethod != null &&
                    _entityGetAspectAleMethod != null &&
                    _aleMoveToTileMethod != null &&
                    _audGetTileAtMethod != null;

                // 3. Playfield Hotkey API (dka::a(object, ane))
                Type aneType = _gameAsm.GetType("ane", false);
                if (aneType != null)
                {
                    _aneKeyField = aneType.GetField("a", any);
                    _aneModifiersField = aneType.GetField("b", any);
                }
                if (dkaType != null)
                {
                    _dkaIsInputBlockedMethod = dkaType.GetMethod("alg", any, null, Type.EmptyTypes, null);
                    _dkaSubInterfaceField = dkaType.GetField("g", any);
                    if (_dkaSubInterfaceField != null)
                    {
                        _subInterfaceIsOpenMethod = _dkaSubInterfaceField.FieldType.GetMethod("j", anyFlat, null, Type.EmptyTypes, null);
                    }
                }

                HasHotkeyApi =
                    PlayfieldKeyDownMethod != null &&
                    _aneKeyField != null;

                // 4. Vehicle / Jet Ski mount & dismount API (efk::an -> bcx, amc::a(bcx), egp+a::ym, ef8+a::ym)
                Type bcxType = _gameAsm.GetType("bcx", false);
                Type egpNestedType = _gameAsm.GetType("egp+a", false);
                Type ef8NestedType = _gameAsm.GetType("ef8+a", false);
                _efkGetVehicleMethod = efkType.GetMethod("an", any, null, Type.EmptyTypes, null);
                if (bcxType != null && amcType != null)
                {
                    MountVehicleMethod = amcType.GetMethod("a", any, null, new[] { bcxType }, null);
                }
                if (egpNestedType != null)
                {
                    DisembarkVehicleMethod = egpNestedType.GetMethod("ym", any, null, new[] { _b0bType, _b0bType, typeof(Dictionary<string, object>) }, null);
                }
                if (ef8NestedType != null)
                {
                    DismountDreadnoughtMethod = ef8NestedType.GetMethod("ym", any, null, new[] { _b0bType, _b0bType, typeof(Dictionary<string, object>) }, null);
                }

                HasVehicleApi =
                    _efkGetVehicleMethod != null &&
                    MountVehicleMethod != null &&
                    DisembarkVehicleMethod != null;

                // 5. Player-death event handler guard (dgz::cr(f8) triggers Game Over on ANY death in "player" faction)
                Type dgzType = _gameAsm.GetType("dgz", false);
                Type f8Type = _gameAsm.GetType("f8", false);
                Type aeqType = _gameAsm.GetType("aeq", false);
                Type ap9Type = _gameAsm.GetType("ap9", false);
                _efkGetGuidMethod = efkType.GetMethod("be", any, null, Type.EmptyTypes, null);
                if (dgzType != null && f8Type != null)
                {
                    PlayerDeathEventHandlerMethod = dgzType.GetMethod("cr", any, null, new[] { f8Type }, null);
                }
                if (aeqType != null)
                {
                    _aeqGetVictimMethod = aeqType.GetMethod("h", anyFlat, null, Type.EmptyTypes, null);
                }
                if (ap9Type != null)
                {
                    _ap9FactionField = ap9Type.GetField("b", any);
                    _ap9GuidField = ap9Type.GetField("d", any);
                }

                _logger.Info(string.Format(
                    "Companion survival APIs resolved: Fear={0}, CombatRetreat={1}, Hotkey={2}, Vehicle={3}, PlayerDeathGuard={4}.",
                    HasFearApi, HasCombatRetreatApi, HasHotkeyApi, HasVehicleApi,
                    PlayerDeathEventHandlerMethod != null && _efkGetGuidMethod != null && _aeqGetVictimMethod != null && _ap9GuidField != null));
            }
            catch (Exception ex)
            {
                _logger.Warn("Failed to resolve companion survival APIs: " + ex.Message);
            }
        }

        private void ResolveContainerPackSymbols(
            Type dkaType,
            Type efkType,
            MethodInfo genericGetService,
            BindingFlags any,
            BindingFlags anyFlat)
        {
            try
            {
                Type psType = _gameAsm.GetType("ps", false);
                Type eceType = _gameAsm.GetType("ece", false);
                Type c15Type = _gameAsm.GetType("c15", false);
                Type dbiType = _gameAsm.GetType("dbi", false);
                Type csyType = _gameAsm.GetType("csy", false);
                Type ebkType = _gameAsm.GetType("ebk", false);
                Type cohType = _gameAsm.GetType("coh", false);
                Type bk3Type = _gameAsm.GetType("bk3", false);
                Type c69Type = _gameAsm.GetType("c69", false);
                _dcwType = _gameAsm.GetType("dcw", false);
                _b3wType = _gameAsm.GetType("b3w", false);
                _dkkType = _gameAsm.GetType("dkk", false);

                if (psType != null && genericGetService != null)
                {
                    _getUiServiceMethod = genericGetService.MakeGenericMethod(psType);
                }

                if (dkaType != null)
                {
                    _dkaCloseOverlaysMethod = dkaType.GetMethod("d", any, null, Type.EmptyTypes, null);
                    _dkaOpenInventoryMethod = dkaType.GetMethod("alv", any, null, Type.EmptyTypes, null);
                    _dkaContainerCtrlField = dkaType.GetField("e", any);
                    if (_dkaContainerCtrlField != null && _dkaContainerCtrlField.FieldType != null && eceType != null)
                    {
                        Type aiqType = _dkaContainerCtrlField.FieldType;
                        _containerCtrlGetOwnerMethod = aiqType.GetMethod("a", any, null, Type.EmptyTypes, null);
                        _containerCtrlIsOpenMethod = aiqType.GetMethod("j", anyFlat, null, Type.EmptyTypes, null);
                        _containerCtrlCloseMethod = aiqType.GetMethod("ad", anyFlat, null, Type.EmptyTypes, null);
                        _containerCtrlOpenMethod = aiqType.GetMethod("a", anyFlat, null, new[] { eceType }, null);
                        _containerCtrlGetWindowMethod = aiqType.GetMethod("h", anyFlat, null, Type.EmptyTypes, null);
                    }
                }

                if (eceType != null && _c5xType != null && dbiType != null && csyType != null)
                {
                    _eceCtor = eceType.GetConstructor(any, null, new[]
                    {
                        typeof(string), _c5xType, dbiType, csyType, typeof(bool), typeof(object)
                    }, null);
                }

                if (c15Type != null)
                {
                    _c15SetTitleMethod = c15Type.GetMethod("g", anyFlat, null, new[] { typeof(string) }, null);
                }

                if (_dcwType != null)
                {
                    _dcwCtor = _dcwType.GetConstructor(any, null, Type.EmptyTypes, null);
                    _dcwGetTotalWeightMethod = _dcwType.GetMethod("a", any, null, Type.EmptyTypes, null);
                    _dcwGetItemsMethod = _dcwType.GetMethod("z2", any, null, Type.EmptyTypes, null);
                    _dcwClearMethod = _dcwType.GetMethod("z7", any, null, Type.EmptyTypes, null);
                }

                if (efkType != null)
                {
                    _efkGetInventoryMethod = efkType.GetMethod("m", any, null, Type.EmptyTypes, null);
                    Type asyType = _gameAsm.GetType("asy", false);
                    if (asyType != null)
                    {
                        GenerateDeathLootMethod = asyType.GetMethod("a", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { efkType }, null);
                    }
                }

                if (_b3wType != null)
                {
                    _b3wGetInventoryMethod = _b3wType.GetMethod("x", any, null, Type.EmptyTypes, null);
                }

                if (_dkkType != null)
                {
                    _dkkGetInventoryMethod = _dkkType.GetMethod("d", any, null, Type.EmptyTypes, null);
                }

                if (ebkType != null)
                {
                    _ebkGetCurrentItemMethod = ebkType.GetMethod("yx", any, null, Type.EmptyTypes, null);
                }

                if (cohType != null)
                {
                    _cohGetWeightMethod = cohType.GetMethod("f", any, null, Type.EmptyTypes, null);
                    _cohGetStackCountMethod = cohType.GetMethod("agg", any, null, Type.EmptyTypes, null);
                    _cohGetTemplateMethod = cohType.GetMethod("agj", any, null, Type.EmptyTypes, null);
                }

                if (bk3Type != null)
                {
                    _bk3GetUnitWeightMethod = bk3Type.GetMethod("a4", any, null, Type.EmptyTypes, null);
                    _bk3GetMaxStackMethod = bk3Type.GetMethod("be", any, null, Type.EmptyTypes, null);
                }

                if (c69Type != null && ebkType != null && cohType != null)
                {
                    ItemTransferMethod = c69Type.GetMethod("a", any, null, new[] { ebkType, ebkType, cohType, typeof(bool) }, null);
                    _c69CanStackMethod = c69Type.GetMethod("a", any, null, new[] { cohType, cohType }, null);
                }

                HasContainerPackApi =
                    _getUiServiceMethod != null &&
                    _dkaCloseOverlaysMethod != null &&
                    _dkaContainerCtrlField != null &&
                    _containerCtrlIsOpenMethod != null &&
                    _containerCtrlCloseMethod != null &&
                    _containerCtrlOpenMethod != null &&
                    _eceCtor != null &&
                    _dcwType != null &&
                    _dcwCtor != null &&
                    _dcwGetTotalWeightMethod != null &&
                    _b3wGetInventoryMethod != null &&
                    _dkkGetInventoryMethod != null &&
                    _cohGetWeightMethod != null &&
                    ItemTransferMethod != null;

                _logger.Info("Companion container pack API resolved: HasContainerPackApi=" + HasContainerPackApi);
            }
            catch (Exception ex)
            {
                HasContainerPackApi = false;
                _logger.Warn("Failed to resolve companion container pack API: " + ex.Message);
            }
        }

        public object GetOrCreateGlobalInventory(string propertyKey)
        {
            if (!HasContainerPackApi || string.IsNullOrEmpty(propertyKey)) return null;
            object props = GetGlobalProperties();
            if (props == null) return null;

            object existing = GetProperty(props, propertyKey);
            if (existing != null && _dcwType.IsInstanceOfType(existing))
            {
                return existing;
            }

            object created = _dcwCtor.Invoke(null);
            if (created != null)
            {
                SetProperty(props, propertyKey, created);
            }
            return created;
        }

        public object GetGlobalInventoryIfExists(string propertyKey)
        {
            if (!HasContainerPackApi || string.IsNullOrEmpty(propertyKey)) return null;
            object props = GetGlobalProperties();
            if (props == null) return null;

            object existing = GetProperty(props, propertyKey);
            return (existing != null && _dcwType.IsInstanceOfType(existing)) ? existing : null;
        }

        public double GetInventoryWeight(object dcw)
        {
            if (dcw == null || _dcwGetTotalWeightMethod == null) return 0.0;
            return (double)_dcwGetTotalWeightMethod.Invoke(dcw, null);
        }

        public int GetInventoryItemCount(object dcw)
        {
            if (dcw == null || _dcwGetItemsMethod == null) return 0;
            IList items = _dcwGetItemsMethod.Invoke(dcw, null) as IList;
            return items != null ? items.Count : 0;
        }

        public Guid GetCharacterGuid(object efk)
        {
            if (efk == null || _efkGetGuidMethod == null) return Guid.Empty;
            return (Guid)_efkGetGuidMethod.Invoke(efk, null);
        }

        public object GetCharacterInventory(object efk)
        {
            if (efk == null || _efkGetInventoryMethod == null) return null;
            return _efkGetInventoryMethod.Invoke(efk, null);
        }

        public int ClearInventory(object dcw)
        {
            if (dcw == null || _dcwClearMethod == null) return 0;
            int count = GetInventoryItemCount(dcw);
            if (count > 0)
            {
                _dcwClearMethod.Invoke(dcw, null);
            }
            return count;
        }

        public int MoveInventoryItemsToList(object dcw, IList targetList)
        {
            if (dcw == null || targetList == null || _dcwGetItemsMethod == null || _dcwClearMethod == null) return 0;
            IList items = _dcwGetItemsMethod.Invoke(dcw, null) as IList;
            if (items == null || items.Count == 0) return 0;

            int moved = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null)
                {
                    targetList.Add(items[i]);
                    moved++;
                }
            }

            if (moved > 0)
            {
                _dcwClearMethod.Invoke(dcw, null);
            }
            return moved;
        }

        public object GetInventoryFromSlotOrPanel(object ebk)
        {
            if (ebk == null) return null;
            if (_b3wType != null && _b3wType.IsInstanceOfType(ebk) && _b3wGetInventoryMethod != null)
            {
                return _b3wGetInventoryMethod.Invoke(ebk, null);
            }
            if (_dkkType != null && _dkkType.IsInstanceOfType(ebk) && _dkkGetInventoryMethod != null)
            {
                return _dkkGetInventoryMethod.Invoke(ebk, null);
            }
            return null;
        }

        public double GetItemWeight(object coh)
        {
            if (coh == null || _cohGetWeightMethod == null) return 0.0;
            return (double)_cohGetWeightMethod.Invoke(coh, null);
        }

        public string GetItemDisplayName(object coh)
        {
            if (coh == null) return "item";
            string s = coh.ToString();
            return string.IsNullOrEmpty(s) ? "item" : s;
        }

        /// <summary>
        /// Computes the exact net weight added to dst's container when movingItem is transferred into dst,
        /// accurately handling partial stack merges and slot swaps.
        /// </summary>
        public double ComputeTransferNetWeightDelta(object dstEbk, object movingItem)
        {
            if (movingItem == null) return 0.0;
            double movingWeight = GetItemWeight(movingItem);
            if (dstEbk == null || _ebkGetCurrentItemMethod == null) return movingWeight;

            object existingItem = _ebkGetCurrentItemMethod.Invoke(dstEbk, null);
            if (existingItem == null) return movingWeight;

            // Check if c69::a will merge stacks instead of swapping
            if (_c69CanStackMethod != null && _cohGetStackCountMethod != null &&
                _cohGetTemplateMethod != null && _bk3GetMaxStackMethod != null && _bk3GetUnitWeightMethod != null)
            {
                bool canStack = (bool)_c69CanStackMethod.Invoke(null, new object[] { movingItem, existingItem });
                if (canStack)
                {
                    int existingCount = (int)_cohGetStackCountMethod.Invoke(existingItem, null);
                    object template = _cohGetTemplateMethod.Invoke(existingItem, null);
                    if (template != null)
                    {
                        int maxStack = (int)_bk3GetMaxStackMethod.Invoke(template, null);
                        if (existingCount < maxStack)
                        {
                            int movingCount = (int)_cohGetStackCountMethod.Invoke(movingItem, null);
                            int transferCount = Math.Min(movingCount, maxStack - existingCount);
                            double unitWeight = (double)_bk3GetUnitWeightMethod.Invoke(template, null);
                            return unitWeight * transferCount;
                        }
                    }
                }
            }

            // Otherwise c69::a will swap movingItem with existingItem
            double existingWeight = GetItemWeight(existingItem);
            return movingWeight - existingWeight;
        }

        public bool OpenContainerPackUi(object dcw, string title, object ownerToken)
        {
            if (!HasContainerPackApi || dcw == null) return false;
            object dka = _getUiServiceMethod.Invoke(null, null);
            object player = GetPlayerEntity();
            if (dka == null || player == null) return false;

            object containerCtrl = _dkaContainerCtrlField.GetValue(dka);
            if (containerCtrl == null) return false;

            if ((bool)_containerCtrlIsOpenMethod.Invoke(containerCtrl, null))
            {
                _containerCtrlCloseMethod.Invoke(containerCtrl, null);
            }

            // Close dialog/other overlays cleanly, open player inventory on the right, and open the container on the left
            _dkaCloseOverlaysMethod.Invoke(dka, null);
            if (_dkaOpenInventoryMethod != null)
            {
                _dkaOpenInventoryMethod.Invoke(dka, null);
            }

            object ece = _eceCtor.Invoke(new object[]
            {
                title ?? "Pack", player, dcw, null, false, ownerToken
            });
            _containerCtrlOpenMethod.Invoke(containerCtrl, new object[] { ece });
            return true;
        }

        public void UpdateOpenContainerTitle(object expectedOwnerToken, string newTitle)
        {
            if (!HasContainerPackApi || _containerCtrlGetWindowMethod == null || _c15SetTitleMethod == null) return;
            try
            {
                object dka = _getUiServiceMethod.Invoke(null, null);
                if (dka == null) return;
                object containerCtrl = _dkaContainerCtrlField.GetValue(dka);
                if (containerCtrl == null || !(bool)_containerCtrlIsOpenMethod.Invoke(containerCtrl, null)) return;

                if (expectedOwnerToken != null && _containerCtrlGetOwnerMethod != null)
                {
                    object currentOwner = _containerCtrlGetOwnerMethod.Invoke(containerCtrl, null);
                    if (!ReferenceEquals(currentOwner, expectedOwnerToken)) return;
                }

                object c15Window = _containerCtrlGetWindowMethod.Invoke(containerCtrl, null);
                if (c15Window != null)
                {
                    _c15SetTitleMethod.Invoke(c15Window, new object[] { newTitle ?? "Pack" });
                }
            }
            catch
            {
                // Cosmetic title refresh failure should never affect gameplay.
            }
        }

        public bool IsCharacterFeared(object efk)
        {
            if (efk == null || _efkGetStatusFlagsMethod == null || _cbgIsFearedField == null) return false;
            object statusFlags = _efkGetStatusFlagsMethod.Invoke(efk, null);
            return statusFlags != null && (bool)_cbgIsFearedField.GetValue(statusFlags);
        }

        public bool IsCharacterIncapacitated(object efk)
        {
            if (efk == null || _efkGetStatusFlagsMethod == null) return false;
            object statusFlags = _efkGetStatusFlagsMethod.Invoke(efk, null);
            if (statusFlags == null) return false;
            bool stunned = _cbgIsStunnedField != null && (bool)_cbgIsStunnedField.GetValue(statusFlags);
            bool incap = _cbgIsIncapacitatedField != null && (bool)_cbgIsIncapacitatedField.GetValue(statusFlags);
            return stunned || incap;
        }

        public bool HasAnyActiveStatusEffect(object efk, ISet<string> effectIds)
        {
            if (efk == null || effectIds == null || _efkGetStatusMgrMethod == null ||
                _br5GetEffectsMethod == null || _elsGetIdMethod == null || _elsGetStateMethod == null)
                return false;
            object manager = _efkGetStatusMgrMethod.Invoke(efk, null);
            if (manager == null) return false;
            var effects = _br5GetEffectsMethod.Invoke(manager, null) as IList;
            if (effects == null) return false;
            for (int i = 0; i < effects.Count; i++)
            {
                object effect = effects[i];
                if (effect != null && effectIds.Contains((string)_elsGetIdMethod.Invoke(effect, null)) &&
                    Convert.ToInt32(_elsGetStateMethod.Invoke(effect, null)) == 1) // Executing
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Applies Underrail's native Fear status effect (axo) for the specified number of combat turns.
        /// </summary>
        public bool ApplyFearStatus(object efk, int durationTurns, object fearSourceOrNull = null)
        {
            if (!HasFearApi || efk == null || durationTurns <= 0) return false;
            object statusMgr = _efkGetStatusMgrMethod.Invoke(efk, null);
            if (statusMgr == null) return false;

            int turnMs = (int)_turnDurationMsField.GetValue(null);
            if (turnMs <= 0) turnMs = 5000;
            int totalMs = durationTurns * turnMs;

            object fearStatus = _axoFearCtor.Invoke(new object[] { totalMs, fearSourceOrNull });
            if (fearStatus == null) return false;

            _br5AddStatusMethod.Invoke(statusMgr, new object[] { fearStatus, false, false, false });
            return true;
        }

        public bool IsCharactersCombatTurn(object efk, out object combatant, out bool isTurnActive)
        {
            combatant = null;
            isTurnActive = false;
            if (!HasCombatRetreatApi || efk == null) return false;

            object combatService = _getCombatServiceMethod.Invoke(null, null);
            if (combatService == null) return false;

            object myCombatant = _d02GetCombatantMethod.Invoke(combatService, new object[] { efk });
            if (myCombatant == null) return false;

            object activeCombatant = _d02GetActiveCombatantMethod.Invoke(combatService, null);
            if (!ReferenceEquals(myCombatant, activeCombatant)) return false;

            object turnState = _d02GetTurnStateMethod.Invoke(combatService, null);
            isTurnActive = turnState != null && Convert.ToInt32(turnState) == 1;
            combatant = myCombatant;
            return true;
        }

        public bool IsCharactersActiveCombatTurn(object efk, out object combatant)
        {
            bool isTurnActive;
            if (IsCharactersCombatTurn(efk, out combatant, out isTurnActive) && isTurnActive)
            {
                return true;
            }
            combatant = null;
            return false;
        }

        public void ResetCombatTactic(object bm6)
        {
            if (bm6 == null || _bm6TacticField == null || _cknAbortMethod == null) return;
            try
            {
                object tactic = _bm6TacticField.GetValue(bm6);
                if (tactic != null)
                {
                    _cknAbortMethod.Invoke(tactic, null);
                }
            }
            catch
            {
                // Non-critical: retreat prefix still overrides bm6::b(eds).
            }
        }

        public bool IsEntityExecutingAction(object entity)
        {
            if (entity == null || _entityGetAspectNyMethod == null || _nyGetCurrentActionMethod == null) return false;
            object ny = _entityGetAspectNyMethod.Invoke(entity, null);
            if (ny == null) return false;
            if (_nyGetCurrentActionMethod.Invoke(ny, null) != null) return true;
            if (_nyActionsDictField != null)
            {
                ICollection queued = _nyActionsDictField.GetValue(ny) as ICollection;
                if (queued != null && queued.Count > 0) return true;
            }
            return false;
        }

        public void EndCombatTurn(object combatant)
        {
            if (combatant == null || _d4nEndTurnMethod == null) return;
            _d4nEndTurnMethod.Invoke(combatant, null);
        }

        /// <summary>
        /// Issues Underrail's native turn-based combat movement (ale::a) toward a free tile next to targetPos.
        /// </summary>
        public bool TryIssueCombatMoveNear(object moverEntity, object area, object targetPos)
        {
            if (!HasCombatRetreatApi || moverEntity == null || area == null || targetPos == null) return false;

            object ale = _entityGetAspectAleMethod.Invoke(moverEntity, null);
            if (ale == null) return false;

            object freePos = _findFreeTileMethod.Invoke(null, new object[] { area, targetPos, moverEntity, null });
            if (freePos == null) freePos = targetPos;

            float x, y, z;
            ReadVector3(freePos, out x, out y, out z);
            object tile = _audGetTileAtMethod.Invoke(area, new object[] { (int)x, (int)y });
            if (tile == null) return false;

            return TryIssueCombatMove(ale, tile);
        }

        internal bool TryIssueCombatMove(object ale, object tile)
        {
            object moveAction = _aleMoveToTileMethod.Invoke(ale, new object[] { tile, 0.0, 1, 0, true });
            return moveAction != null;
        }

        public bool IsHotkeyInputBlocked(object dkaInstance)
        {
            if (dkaInstance == null) return false;
            try
            {
                if (_dkaSubInterfaceField != null && _subInterfaceIsOpenMethod != null)
                {
                    object sub = _dkaSubInterfaceField.GetValue(dkaInstance);
                    if (sub != null && (bool)_subInterfaceIsOpenMethod.Invoke(sub, null))
                    {
                        return true;
                    }
                }
                if (_dkaIsInputBlockedMethod != null && (bool)_dkaIsInputBlockedMethod.Invoke(dkaInstance, null))
                {
                    return true;
                }
            }
            catch { }
            return false;
        }

        public bool TryReadKeyEvent(object aneArgs, out string keyName, out bool hasModifiers)
        {
            keyName = null;
            hasModifiers = false;
            if (!HasHotkeyApi || aneArgs == null) return false;

            object keyObj = _aneKeyField.GetValue(aneArgs);
            if (keyObj == null) return false;
            keyName = keyObj.ToString();

            if (_aneModifiersField != null)
            {
                IList pressed = _aneModifiersField.GetValue(aneArgs) as IList;
                if (pressed != null)
                {
                    for (int i = 0; i < pressed.Count; i++)
                    {
                        string k = pressed[i] != null ? pressed[i].ToString() : null;
                        if (string.Equals(k, "LeftControl", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(k, "RightControl", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(k, "LeftAlt", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(k, "RightAlt", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(k, "LeftShift", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(k, "RightShift", StringComparison.OrdinalIgnoreCase))
                        {
                            hasModifiers = true;
                            break;
                        }
                    }
                }
            }
            return !string.IsNullOrEmpty(keyName);
        }

        public bool IsCharacterInVehicle(object efk)
        {
            if (efk == null || _efkGetVehicleMethod == null) return false;
            return _efkGetVehicleMethod.Invoke(efk, null) != null;
        }

        public bool IsPlayerInVehicle()
        {
            if (_efkGetVehicleMethod == null) return false;
            object world = GetWorldState();
            if (world == null) return false;
            object playerChar = _worldGetPlayerCharMethod.Invoke(world, null);
            return IsCharacterInVehicle(playerChar);
        }

        /// <summary>
        /// Checks whether an f8 CharacterDied event belongs to a non-player character in the "player" faction
        /// (such as a recruited companion). Vanilla dgz::cr(f8) only compares FactionId == "player",
        /// which would falsely trigger player death / Game Over when a companion dies.
        /// </summary>
        public bool IsNonPlayerDeathInPlayerFaction(object f8Event)
        {
            if (f8Event == null || _aeqGetVictimMethod == null || _ap9FactionField == null || _ap9GuidField == null || _efkGetGuidMethod == null)
            {
                return false;
            }

            object victim = _aeqGetVictimMethod.Invoke(f8Event, null);
            if (victim == null) return false;

            string victimFaction = _ap9FactionField.GetValue(victim) as string;
            if (!string.Equals(victimFaction, "player", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            object world = GetWorldState();
            if (world == null) return false;
            object playerChar = _worldGetPlayerCharMethod.Invoke(world, null);
            if (playerChar == null) return false;

            Guid victimGuid = (Guid)_ap9GuidField.GetValue(victim);
            Guid playerGuid = (Guid)_efkGetGuidMethod.Invoke(playerChar, null);
            return victimGuid != playerGuid;
        }

        /// <summary>
        /// Sets or clears Underrail's native dog sitting idle pose (amc::ap = CharacterState(103), amc::aq = 5),
        /// and optionally queues the native sit-down (103) or stand-up (104) transition animation.
        /// </summary>
        public void SetDogSittingPose(object entity, bool sitting, bool playTransitionAnim = false)
        {
            if (entity == null || _amcIdleStateField == null || _amcIdleFrameField == null) return;
            object amc = GetAmcAspect(entity);
            if (amc == null) return;

            bool wasSitting = _amcIdleStateField.GetValue(amc) != null;

            if (sitting)
            {
                if (_characterStateEnumType != null)
                {
                    _amcIdleStateField.SetValue(amc, Enum.ToObject(_characterStateEnumType, 103));
                }
                _amcIdleFrameField.SetValue(amc, (int?)5);
            }
            else
            {
                _amcIdleStateField.SetValue(amc, null);
                _amcIdleFrameField.SetValue(amc, null);
            }

            if (playTransitionAnim && wasSitting != sitting &&
                _e4tCtor != null && _entityGetAspectNyMethod != null && _nyEnqueueMethod != null &&
                _characterStateEnumType != null && _atpEnumType != null)
            {
                try
                {
                    object ny = _entityGetAspectNyMethod.Invoke(entity, null);
                    if (ny != null)
                    {
                        int stateCode = sitting ? 103 : 104;
                        object animAction = _e4tCtor.Invoke(new object[]
                        {
                            amc, Enum.ToObject(_characterStateEnumType, stateCode), 100, 0, null, 1
                        });
                        _nyEnqueueMethod.Invoke(ny, new object[]
                        {
                            animAction, Enum.ToObject(_atpEnumType, 0), true, false
                        });
                    }
                }
                catch
                {
                    // Pose fields are already updated; animation playback is purely visual.
                }
            }
        }

        public bool FindWaypoint(object zone, string waypointName, out object area, out object position)
        {
            area = null;
            position = null;
            if (zone == null || string.IsNullOrEmpty(waypointName)) return false;
            object wp = _zoneGetWaypointMethod.Invoke(zone, new object[] { waypointName });
            if (wp == null && _zoneGetWaypointsMethod != null && _wpGetNameMethod != null)
            {
                IEnumerable wps = _zoneGetWaypointsMethod.Invoke(zone, null) as IEnumerable;
                if (wps != null)
                {
                    foreach (object candidate in wps)
                    {
                        string name = _wpGetNameMethod.Invoke(candidate, null) as string;
                        if (string.Equals(name, waypointName, StringComparison.OrdinalIgnoreCase))
                        {
                            wp = candidate;
                            break;
                        }
                    }
                }
            }
            if (wp == null) return false;
            area = _wpGetAreaMethod.Invoke(wp, null);
            position = _wpGetPosMethod.Invoke(wp, null);
            return area != null && position != null;
        }

        public List<string> ListWaypointNames(object zone)
        {
            var names = new List<string>();
            if (zone == null || _zoneGetWaypointsMethod == null || _wpGetNameMethod == null) return names;
            IEnumerable wps = _zoneGetWaypointsMethod.Invoke(zone, null) as IEnumerable;
            if (wps == null) return names;
            foreach (object wp in wps)
            {
                string n = _wpGetNameMethod.Invoke(wp, null) as string;
                if (!string.IsNullOrEmpty(n)) names.Add(n);
            }
            return names;
        }

        public object FindNearestDoorPosition(object area, object fromPos, float maxDistance)
        {
            if (area == null || fromPos == null) return null;
            IEnumerable ents = _areaGetEntitiesMethod.Invoke(area, null) as IEnumerable;
            if (ents == null) return null;

            float fx, fy, fz;
            ReadVector3(fromPos, out fx, out fy, out fz);

            object bestPos = null;
            float bestDistSq = maxDistance * maxDistance;

            foreach (object e in ents)
            {
                if (e == null) continue;
                string name = GetEntityName(e);
                if (string.IsNullOrEmpty(name) || name.IndexOf("door", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                object pos = GetEntityPosition(e);
                if (pos == null) continue;
                float ex, ey, ez;
                ReadVector3(pos, out ex, out ey, out ez);
                float dx = ex - fx;
                float dy = ey - fy;
                float distSq = dx * dx + dy * dy;
                if (distSq > 0.25f && distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestPos = pos;
                }
            }
            return bestPos;
        }

        public object FindAreaByName(object zone, string areaName)
        {
            if (zone == null || string.IsNullOrEmpty(areaName)) return null;
            return _zoneGetAreaByNameMethod.Invoke(zone, new object[] { areaName });
        }

        public List<object> FindEntitiesByGuid(object zone, Guid guid)
        {
            var matches = new List<object>();
            if (zone == null || guid == Guid.Empty) return matches;
            IEnumerable areas = _zoneGetAreasMethod.Invoke(zone, null) as IEnumerable;
            if (areas == null) return matches;

            foreach (object area in areas)
            {
                IEnumerable ents = _areaGetEntitiesMethod.Invoke(area, null) as IEnumerable;
                if (ents == null) continue;
                var snapshot = new List<object>();
                foreach (object e in ents) snapshot.Add(e);
                foreach (object e in snapshot)
                {
                    if (GetEntityGuid(e) == guid)
                    {
                        matches.Add(e);
                    }
                }
            }
            return matches;
        }

        public object InstantiateBlueprint(string blueprintPath, Guid entityGuid)
        {
            object pfSvc = _getPlayfieldServiceMethod.Invoke(null, null);
            if (pfSvc == null) return null;
            object bpLib = _playfieldGetBpLibMethod.Invoke(pfSvc, null);
            if (bpLib == null) return null;
            object bp = _bpLibLoadMethod.Invoke(bpLib, new object[] { blueprintPath });
            if (bp == null) return null;
            return _bpInstantiateMethod.Invoke(bp, new object[] { (Guid?)entityGuid, true });
        }

        public object FindNearestFreeTile(object area, object desiredPos, object entity)
        {
            if (area == null || desiredPos == null || entity == null) return desiredPos;
            try
            {
                return _findFreeTileMethod.Invoke(null, new object[] { area, desiredPos, entity, null });
            }
            catch
            {
                return desiredPos;
            }
        }

        public bool TrySwitchPlacesWithPlayer(UnderrailGameApi gameApi, object companion)
        {
            if (!HasSwitchPlaces || gameApi.IsInCombat() || IsPlayerInVehicle()) return false;
            object player = GetPlayerEntity();
            if (!_c5xType.IsInstanceOfType(player) || !_c5xType.IsInstanceOfType(companion) ||
                ReferenceEquals(player, companion)) return false;

            object area = GetEntityArea(player);
            if (area == null || !ReferenceEquals(area, GetEntityArea(companion))) return false;
            object character = gameApi.GetCharacterFromAspect(GetAmcAspect(companion));
            if (character == null || gameApi.IsCharacterDead(character) || IsCharacterInCombat(character) ||
                IsCharacterIncapacitated(character) || IsCharacterInVehicle(character)) return false;

            // Heavy Duty's XPHWGJSP exchanges both occupied tiles and refreshes both entities.
            object script = Activator.CreateInstance(_switchPlacesMethod.DeclaringType);
            _switchPlacesMethod.Invoke(script, new object[] { player, companion, null });
            return true;
        }

        // Move a live character, cancelling queued movement and resolving the nearest free tile.
        public void MoveCharacterToArea(object entity, object area, object desiredPos)
        {
            AreaTransitionMethod.Invoke(null, new object[] { entity, area, desiredPos, null, true });
        }

        public void PlaceEntityInArea(object area, object entity, object desiredPos)
        {
            if (area == null || entity == null || desiredPos == null) return;
            object freePos = FindNearestFreeTile(area, desiredPos, entity);
            _entitySetPosMethod.Invoke(entity, new object[] { freePos });
            _areaAddEntityMethod.Invoke(area, new object[] { entity });
        }

        public void DespawnEntity(object entity)
        {
            if (entity == null) return;
            _entityDespawnMethod.Invoke(entity, null);
        }

        // --- Character Customization, Scaling, AI, & Aspects ---

        public void SetCharacterName(object efk, string name)
        {
            if (efk == null || string.IsNullOrEmpty(name)) return;
            _efkNameField.SetValue(efk, name);
        }

        public int GetCharacterLevel(object efk)
        {
            if (efk == null) return 1;
            return (int)_efkLevelField.GetValue(efk);
        }

        public void SetCharacterFaction(object efk, string factionId, int hostilityScope)
        {
            if (efk == null || string.IsNullOrEmpty(factionId)) return;
            _efkSetFactionMethod.Invoke(efk, new object[] { factionId });
            object scopeEnum = Enum.ToObject(_c2nType, hostilityScope);
            _efkSetHostilityScopeMethod.Invoke(efk, new object[] { scopeEnum });
        }

        /// <summary>
        /// Sets an explicit personal relation override on efk::an (0=Hostile, 1=Unfriendly, 2=Neutral, 3=Friendly, 4=Allied).
        /// Needed because the "player" faction has no self-entry in the faction matrix and defaults to Neutral (2).
        /// </summary>
        public void SetCharacterPersonalRelation(object efk, string factionId, int relationLevel)
        {
            if (efk == null || string.IsNullOrEmpty(factionId) || _efkSetPersonalRelMethod == null) return;
            object relEnum = Enum.ToObject(_hRelationType, relationLevel);
            _efkSetPersonalRelMethod.Invoke(efk, new object[] { factionId, relEnum });
        }

        public void SetCharacterFlag(object efk, long flagBits, bool enabled)
        {
            if (efk == null) return;
            long current = Convert.ToInt64(_efkGetFlagsMethod.Invoke(efk, null));
            long next = enabled ? (current | flagBits) : (current & ~flagBits);
            _efkSetFlagsMethod.Invoke(efk, new object[] { Enum.ToObject(_d8oType, next) });
        }

        public void SetCharacterPassive(object efk, bool passive)
        {
            if (efk == null) return;
            _efkPassiveField.SetValue(efk, passive);
        }

        public void SetCompanionPassive(object entity, object efk, bool passive)
        {
            SetCharacterPassive(efk, passive);
            SyncPassiveBehavior(GetAiAspect(entity), efk);
        }

        // Keep the suspended node with its own AI instance, never across despawns or saves.
        private readonly ConditionalWeakTable<object, PassiveState> _passiveAi =
            new ConditionalWeakTable<object, PassiveState>();

        private sealed class PassiveState
        {
            public object Root;
            public object Combat;
            public int Index;
        }

        // The passive flag filters targets, but both dog and soldier AI can still
        // select CombatNearEnemies in real time. Suspend only that branch, keeping
        // the original node and its position for the next switch to Aggressive.
        public void SyncPassiveBehavior(object ai, object efk)
        {
            if (ai == null || efk == null) return;
            bool passive = (bool)_efkPassiveField.GetValue(efk);
            object root = _bm6BehaviorField.GetValue(ai);
            PassiveState state;
            if (_passiveAi.TryGetValue(ai, out state))
            {
                if (passive && ReferenceEquals(state.Root, root)) return;
                _passiveAi.Remove(ai);
                if (!passive && state.Combat != null && ReferenceEquals(state.Root, root))
                {
                    IList nodes = (IList)_pdGetChildrenMethod.Invoke(root, null);
                    nodes.Insert(Math.Min(state.Index, nodes.Count), state.Combat);
                }
            }
            if (!passive) return;

            state = new PassiveState { Root = root };
            _passiveAi.Add(ai, state);
            if (!_pdType.IsInstanceOfType(root)) return;
            if (_c96GetNameMethod == null || _pdActiveChild == null || _abortBehavior == null)
            {
                _logger.Warn("Cannot suspend real-time companion attacks: missing behavior API.");
                return;
            }
            IList children = (IList)_pdGetChildrenMethod.Invoke(root, null);
            for (int i = 0; i < children.Count; i++)
            {
                object node = children[i];
                if (!string.Equals(_c96GetNameMethod.Invoke(node, null) as string,
                    "CombatNearEnemies", StringComparison.Ordinal)) continue;
                state.Combat = node;
                state.Index = i;
                children.RemoveAt(i);
                // The game ticks the active child before reconsidering priorities.
                // Abort a restored/in-flight auto-attack without cancelling FollowTarget.
                if (ReferenceEquals(_pdActiveChild.GetValue(root), node))
                {
                    _pdActiveChild.SetValue(root, null);
                    _abortBehavior.Invoke(node, null);
                }
                return;
            }
        }

        public bool IsPassiveCompanionAi(object ai)
        {
            PassiveState state;
            return ai != null && _passiveAi.TryGetValue(ai, out state);
        }

        public void GetHealth(object efk, out float currentHp, out float maxHp)
        {
            currentHp = 0f;
            maxHp = 1f;
            if (efk == null) return;
            object nw = _efkGetCombatStatsMethod.Invoke(efk, null);
            if (nw == null) return;
            object bv = _nwHealthVarField.GetValue(nw);
            if (bv == null) return;
            currentHp = (float)_bvGetCurMethod.Invoke(bv, null);
            maxHp = (float)_bvGetMaxMethod.Invoke(bv, null);
        }

        public void HealCharacterFull(object efk)
        {
            if (efk == null) return;
            object nw = _efkGetCombatStatsMethod.Invoke(efk, null);
            if (nw == null) return;
            object bv = _nwHealthVarField.GetValue(nw);
            if (bv == null) return;
            float maxHp = (float)_bvGetMaxMethod.Invoke(bv, null);
            if (maxHp > 0f)
            {
                _bvSetCurMethod.Invoke(bv, new object[] { maxHp });
            }
        }

        public void SetHealthRatio(object efk, float ratio)
        {
            if (efk == null) return;
            if (ratio < 0.05f) ratio = 0.05f;
            if (ratio > 1f) ratio = 1f;
            object nw = _efkGetCombatStatsMethod.Invoke(efk, null);
            if (nw == null) return;
            object bv = _nwHealthVarField.GetValue(nw);
            if (bv == null) return;
            float maxHp = (float)_bvGetMaxMethod.Invoke(bv, null);
            if (maxHp > 0f)
            {
                float targetHp = (float)Math.Max(1.0, Math.Round(maxHp * ratio));
                _bvSetCurMethod.Invoke(bv, new object[] { targetHp });
            }
        }

        /// <summary>
        /// Captures the raw vanilla blueprint abilities, skills, and health modifier from a freshly instantiated character.
        /// </summary>
        public CompanionStatsSnapshot CaptureBaseStatsSnapshot(object efk)
        {
            var snap = new CompanionStatsSnapshot();
            if (efk == null) return snap;

            snap.BlueprintLevel = (int)_efkLevelField.GetValue(efk);

            object abilities = _efkGetBaseAbilitiesMethod.Invoke(efk, null);
            IEnumerable abList = abilities != null ? _bn2GetListMethod.Invoke(abilities, null) as IEnumerable : null;
            if (abList != null)
            {
                foreach (object ab in abList)
                {
                    string abName = _toGetNameMethod.Invoke(ab, null) as string;
                    if (!string.IsNullOrEmpty(abName))
                    {
                        snap.Abilities[abName] = (int)_statGetBaseMethod.Invoke(ab, null);
                    }
                }
            }

            object skills = _efkSkillsField.GetValue(efk);
            IEnumerable skList = skills != null ? _echGetListMethod.Invoke(skills, null) as IEnumerable : null;
            if (skList != null)
            {
                foreach (object sk in skList)
                {
                    string skName = _csnGetNameMethod.Invoke(sk, null) as string;
                    if (!string.IsNullOrEmpty(skName))
                    {
                        snap.Skills[skName] = (int)_statGetBaseMethod.Invoke(sk, null);
                    }
                }
            }

            object nw = _efkGetCombatStatsMethod.Invoke(efk, null);
            if (nw != null && _nwHealthModField != null)
            {
                float hm = (float)_nwHealthModField.GetValue(nw);
                snap.HealthModifier = hm > 0f ? hm : 1f;
            }
            else
            {
                snap.HealthModifier = 1f;
            }

            return snap;
        }

        /// <summary>
        /// Deterministically applies level, base abilities, base skills (scaled from vanilla enemy dog or overridden),
        /// per-level growth, native skill synergy recalculation, and native MaxHP recalculation.
        /// Works cleanly both when scaling DOWN (e.g. vanilla dog lvl 4 -> lvl 1) and scaling UP to match player level.
        /// </summary>
        public void ApplyCompanionStats(
            object efk,
            CompanionStatsSnapshot baseline,
            CompanionStatsSpec spec,
            int targetLevel,
            float hpRatioToRestore)
        {
            if (efk == null || baseline == null || spec == null) return;

            int baseLevel = spec.BaseLevel < 1 ? 1 : spec.BaseLevel;
            if (targetLevel < 1) targetLevel = 1;
            int delta = Math.Max(0, targetLevel - baseLevel);

            _efkLevelField.SetValue(efk, targetLevel);

            // Underrail player progression rule: +1 ability point every 4 levels up to level 24
            // (levels 4, 8, 12, 16, 20, 24 -> up to 6 points), distributed in AbilityPointOrder.
            var abilityBonuses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (spec.EnableAbilityPointProgression && spec.AbilityPointOrder != null && spec.AbilityPointOrder.Count > 0)
            {
                int cappedLevel = Math.Min(targetLevel, 24);
                int pointsEarned = cappedLevel / 4;
                int pointsToApply = Math.Min(pointsEarned, spec.AbilityPointOrder.Count);
                for (int i = 0; i < pointsToApply; i++)
                {
                    string canonical = NormalizeAbilityName(spec.AbilityPointOrder[i]);
                    if (!string.IsNullOrEmpty(canonical))
                    {
                        int cur;
                        abilityBonuses.TryGetValue(canonical, out cur);
                        abilityBonuses[canonical] = cur + 1;
                    }
                }
            }

            object abilities = _efkGetBaseAbilitiesMethod.Invoke(efk, null);
            IEnumerable abList = abilities != null ? _bn2GetListMethod.Invoke(abilities, null) as IEnumerable : null;
            if (abList != null)
            {
                foreach (object ab in abList)
                {
                    string abName = _toGetNameMethod.Invoke(ab, null) as string ?? string.Empty;
                    int rawBase;
                    if (!baseline.Abilities.TryGetValue(abName, out rawBase))
                    {
                        rawBase = (int)_statGetBaseMethod.Invoke(ab, null);
                    }

                    int configuredBase = rawBase;
                    int overrideVal;
                    if (spec.AbilityOverrides != null &&
                        spec.AbilityOverrides.TryGetValue(abName, out overrideVal) &&
                        overrideVal >= 1)
                    {
                        configuredBase = overrideVal;
                    }

                    int bonus;
                    abilityBonuses.TryGetValue(abName, out bonus);

                    int finalVal = configuredBase + bonus;
                    if (finalVal < 1) finalVal = 1;

                    _statSetBaseMethod.Invoke(ab, new object[] { finalVal });
                    _statSetModMethod.Invoke(ab, new object[] { finalVal });
                }
            }

            int skillBonus = delta * Math.Max(0, spec.SkillPointsPerLevel);

            object skills = _efkSkillsField.GetValue(efk);
            IEnumerable skList = skills != null ? _echGetListMethod.Invoke(skills, null) as IEnumerable : null;
            if (skList != null)
            {
                foreach (object sk in skList)
                {
                    string skName = _csnGetNameMethod.Invoke(sk, null) as string ?? string.Empty;
                    int rawBase;
                    if (!baseline.Skills.TryGetValue(skName, out rawBase))
                    {
                        rawBase = (int)_statGetBaseMethod.Invoke(sk, null);
                    }

                    int baseSkillAtLvl1;
                    int overrideVal;
                    if (spec.SkillOverrides != null &&
                        spec.SkillOverrides.TryGetValue(skName, out overrideVal) &&
                        overrideVal >= 0)
                    {
                        baseSkillAtLvl1 = overrideVal;
                    }
                    else if (spec.ZeroUnlistedSkills && spec.SkillOverrides != null)
                    {
                        baseSkillAtLvl1 = 0;
                    }
                    else
                    {
                        baseSkillAtLvl1 = rawBase;
                    }

                    bool isScalingSkill;
                    if (spec.ScalingSkills != null)
                    {
                        isScalingSkill = spec.ScalingSkills.Contains(skName);
                    }
                    else
                    {
                        isScalingSkill =
                            skName.Equals("Melee", StringComparison.OrdinalIgnoreCase) ||
                            skName.Equals("Dodge", StringComparison.OrdinalIgnoreCase) ||
                            skName.Equals("Evasion", StringComparison.OrdinalIgnoreCase) ||
                            skName.Equals("Stealth", StringComparison.OrdinalIgnoreCase);
                    }

                    int finalBase = isScalingSkill ? (baseSkillAtLvl1 + skillBonus) : baseSkillAtLvl1;
                    if (finalBase < 0) finalBase = 0;

                    _statSetBaseMethod.Invoke(sk, new object[] { finalBase });
                    _statSetModMethod.Invoke(sk, new object[] { finalBase });
                    if (_csnRecalcMethod != null)
                    {
                        try
                        {
                            _csnRecalcMethod.Invoke(sk, new object[] { efk, null });
                        }
                        catch
                        {
                            // Fallback already set modified = finalBase above.
                        }
                    }
                }
            }

            object nw = _efkGetCombatStatsMethod.Invoke(efk, null);
            if (nw != null)
            {
                // Clear any hardcoded enemy MaxHP override so Level + CON formula always drives MaxHP
                if (_nwFixedHealthField != null)
                {
                    _nwFixedHealthField.SetValue(nw, null);
                }

                if (spec.BaseHealth > 0 && RecalculateHealthWithPlayerFormula(nw, spec.BaseHealth, spec.HealthMultiplier))
                {
                    // Applied configurable BaseHealth + CON bonus + native player level-up health scaling.
                }
                else
                {
                    if (_nwHealthModField != null)
                    {
                        float hm = spec.HealthMultiplier > 0f ? spec.HealthMultiplier : 1f;
                        _nwHealthModField.SetValue(nw, baseline.HealthModifier * hm);
                    }
                    _nwRecalcHealthMethod.Invoke(nw, null);
                }
            }

            SetHealthRatio(efk, hpRatioToRestore);
        }

        public object GetCharacterFromCombatStats(object nw)
        {
            if (nw == null || _dzzGetOwnerMethod == null) return null;
            return _dzzGetOwnerMethod.Invoke(nw, null);
        }

        public float GetPlayerDifficultyHealthModifier()
        {
            if (_eufGetDifficultyMethod == null || _difficultyPlayerHealthModField == null) return 1.0f;
            try
            {
                object diff = _eufGetDifficultyMethod.Invoke(null, null);
                if (diff != null)
                {
                    float mod = (float)_difficultyPlayerHealthModField.GetValue(diff);
                    if (mod > 0f) return mod;
                }
            }
            catch
            {
                // Fall back to 1.0f if difficulty service is not yet available.
            }
            return 1.0f;
        }

        public int GetEffectiveAbilityValue(object efk, string abilityName, int fallback)
        {
            if (efk == null || string.IsNullOrEmpty(abilityName)) return fallback;
            object abilities = _efkGetBaseAbilitiesMethod.Invoke(efk, null);
            IEnumerable abList = abilities != null ? _bn2GetListMethod.Invoke(abilities, null) as IEnumerable : null;
            if (abList != null)
            {
                foreach (object ab in abList)
                {
                    string name = _toGetNameMethod.Invoke(ab, null) as string;
                    if (!string.IsNullOrEmpty(name) && name.Equals(abilityName, StringComparison.OrdinalIgnoreCase))
                    {
                        return (int)_statGetModMethod.Invoke(ab, null);
                    }
                }
            }
            return fallback;
        }

        /// <summary>
        /// Recalculates a companion's MaxHP using Underrail's native player MaxHP formula from nw::h():
        ///   raw = (baseHealth + CON * 4 + Level * (4 + 1.2 * CON)) * PlayerDifficultyHealthModifier * healthMultiplier
        ///   maxHp = Math.Max(1, (int)(raw * nw.q) + nw.r)
        /// Preserves current HP ratio and honors active temporary MaxHP buffs/debuffs (nw.q / nw.r) without NPC rounding-to-10.
        /// </summary>
        public bool RecalculateHealthWithPlayerFormula(object nw, int baseHealth, float healthMultiplier)
        {
            if (nw == null || baseHealth <= 0 || _nwHealthVarField == null || _bvGetMaxMethod == null ||
                _bvSetMaxMethod == null || _bvGetCurMethod == null || _bvSetCurMethod == null || _dzzGetOwnerMethod == null)
            {
                return false;
            }

            object efk = _dzzGetOwnerMethod.Invoke(nw, null);
            if (efk == null) return false;

            object bv = _nwHealthVarField.GetValue(nw);
            if (bv == null) return false;

            float oldMax = (float)_bvGetMaxMethod.Invoke(bv, null);
            float oldCur = (float)_bvGetCurMethod.Invoke(bv, null);
            bool isDead = _efkIsDeadMethod != null && (bool)_efkIsDeadMethod.Invoke(efk, null);
            bool wasDead = isDead || oldCur <= 0f;
            float hpRatio = oldMax > 0f ? (oldCur / oldMax) : 1f;

            int effectiveCon = GetEffectiveAbilityValue(efk, "Constitution", 5);
            int level = GetCharacterLevel(efk);
            if (level < 1) level = 1;

            float playerDiffMod = GetPlayerDifficultyHealthModifier();
            float customMult = healthMultiplier > 0f ? healthMultiplier : 1f;
            float totalMod = playerDiffMod * customMult;

            if (_nwHealthModField != null)
            {
                _nwHealthModField.SetValue(nw, totalMod);
            }

            float rawHp = (baseHealth + effectiveCon * _healthPerCon + level * (_healthPerLevel + _healthPerConPerLevel * effectiveCon)) * totalMod;

            double tempMult = 1.0;
            if (_nwTempHealthMultField != null)
            {
                double qVal = (double)_nwTempHealthMultField.GetValue(nw);
                if (qVal > 0.0) tempMult = qVal;
            }

            int tempFlat = 0;
            if (_nwTempHealthFlatField != null)
            {
                tempFlat = (int)_nwTempHealthFlatField.GetValue(nw);
            }

            float newMax = Math.Max(1f, (float)((int)((double)rawHp * tempMult) + tempFlat));
            _bvSetMaxMethod.Invoke(bv, new object[] { newMax });

            if (newMax != oldMax)
            {
                float scaledCur = (float)(int)(hpRatio * newMax);
                _bvSetCurMethod.Invoke(bv, new object[] { scaledCur });
            }

            if (!wasDead)
            {
                float curNow = (float)_bvGetCurMethod.Invoke(bv, null);
                if (curNow <= 0f)
                {
                    _bvSetCurMethod.Invoke(bv, new object[] { 1f });
                }
            }

            if (_nwRegenRateField != null)
            {
                _nwRegenRateField.SetValue(nw, 2f);
            }

            return true;
        }

        public void GetCharacterStatsSummary(object efk, out string abilitiesLine, out string skillsLine)
        {
            abilitiesLine = string.Empty;
            skillsLine = string.Empty;
            if (efk == null) return;

            var abBaseMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var abEffMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            object abilities = _efkGetBaseAbilitiesMethod.Invoke(efk, null);
            IEnumerable abList = abilities != null ? _bn2GetListMethod.Invoke(abilities, null) as IEnumerable : null;
            if (abList != null)
            {
                foreach (object ab in abList)
                {
                    string name = _toGetNameMethod.Invoke(ab, null) as string;
                    if (!string.IsNullOrEmpty(name))
                    {
                        abBaseMap[name] = (int)_statGetBaseMethod.Invoke(ab, null);
                        abEffMap[name] = (int)_statGetModMethod.Invoke(ab, null);
                    }
                }
            }

            var skBaseMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var skEffMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            object skills = _efkSkillsField.GetValue(efk);
            IEnumerable skList = skills != null ? _echGetListMethod.Invoke(skills, null) as IEnumerable : null;
            if (skList != null)
            {
                foreach (object sk in skList)
                {
                    string name = _csnGetNameMethod.Invoke(sk, null) as string;
                    if (!string.IsNullOrEmpty(name))
                    {
                        skBaseMap[name] = (int)_statGetBaseMethod.Invoke(sk, null);
                        skEffMap[name] = (int)_statGetModMethod.Invoke(sk, null);
                    }
                }
            }

            abilitiesLine = string.Format("{0} | {1} | {2} | {3} | {4} | {5} | {6}",
                FormatAbilityStat("STR", "Strength", abBaseMap, abEffMap),
                FormatAbilityStat("DEX", "Dexterity", abBaseMap, abEffMap),
                FormatAbilityStat("AGI", "Agility", abBaseMap, abEffMap),
                FormatAbilityStat("CON", "Constitution", abBaseMap, abEffMap),
                FormatAbilityStat("PER", "Perception", abBaseMap, abEffMap),
                FormatAbilityStat("WIL", "Will", abBaseMap, abEffMap),
                FormatAbilityStat("INT", "Intelligence", abBaseMap, abEffMap));

            skillsLine = string.Format("{0} | {1} | {2} | {3}",
                FormatSkillStat("Melee", "Melee", skBaseMap, skEffMap),
                FormatSkillStat("Dodge", "Dodge", skBaseMap, skEffMap),
                FormatSkillStat("Evasion", "Evasion", skBaseMap, skEffMap),
                FormatSkillStat("Stealth", "Stealth", skBaseMap, skEffMap));
        }

        public void GetCharacterStatsSummary(object efk, IList<string> skillNames, out string abilitiesLine, out string skillsLine)
        {
            abilitiesLine = string.Empty;
            skillsLine = string.Empty;
            if (efk == null) return;

            var abBaseMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var abEffMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            object abilities = _efkGetBaseAbilitiesMethod.Invoke(efk, null);
            IEnumerable abList = abilities != null ? _bn2GetListMethod.Invoke(abilities, null) as IEnumerable : null;
            if (abList != null)
            {
                foreach (object ab in abList)
                {
                    string name = _toGetNameMethod.Invoke(ab, null) as string;
                    if (!string.IsNullOrEmpty(name))
                    {
                        abBaseMap[name] = (int)_statGetBaseMethod.Invoke(ab, null);
                        abEffMap[name] = (int)_statGetModMethod.Invoke(ab, null);
                    }
                }
            }

            var skBaseMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var skEffMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            object skills = _efkSkillsField.GetValue(efk);
            IEnumerable skList = skills != null ? _echGetListMethod.Invoke(skills, null) as IEnumerable : null;
            if (skList != null)
            {
                foreach (object sk in skList)
                {
                    string name = _csnGetNameMethod.Invoke(sk, null) as string;
                    if (!string.IsNullOrEmpty(name))
                    {
                        skBaseMap[name] = (int)_statGetBaseMethod.Invoke(sk, null);
                        skEffMap[name] = (int)_statGetModMethod.Invoke(sk, null);
                    }
                }
            }

            abilitiesLine = string.Format("{0} | {1} | {2} | {3} | {4} | {5} | {6}",
                FormatAbilityStat("STR", "Strength", abBaseMap, abEffMap),
                FormatAbilityStat("DEX", "Dexterity", abBaseMap, abEffMap),
                FormatAbilityStat("AGI", "Agility", abBaseMap, abEffMap),
                FormatAbilityStat("CON", "Constitution", abBaseMap, abEffMap),
                FormatAbilityStat("PER", "Perception", abBaseMap, abEffMap),
                FormatAbilityStat("WIL", "Will", abBaseMap, abEffMap),
                FormatAbilityStat("INT", "Intelligence", abBaseMap, abEffMap));

            var parts = new List<string>();
            if (skillNames != null)
            {
                for (int i = 0; i < skillNames.Count; i++)
                {
                    string skName = skillNames[i];
                    if (string.IsNullOrEmpty(skName)) continue;
                    parts.Add(FormatSkillStat(skName, skName, skBaseMap, skEffMap));
                }
            }
            skillsLine = string.Join(" | ", parts.ToArray());
        }

        private static string FormatAbilityStat(string label, string key, Dictionary<string, int> baseMap, Dictionary<string, int> effMap)
        {
            int b, e;
            baseMap.TryGetValue(key, out b);
            effMap.TryGetValue(key, out e);
            return b == e
                ? string.Format("{0} {1}", label, b)
                : string.Format("{0} {1} ({2})", label, b, e);
        }

        private static string FormatSkillStat(string label, string key, Dictionary<string, int> baseMap, Dictionary<string, int> effMap)
        {
            int b, e;
            baseMap.TryGetValue(key, out b);
            effMap.TryGetValue(key, out e);
            return string.Format("{0} {1} ({2})", label, b, e);
        }

        /// <summary>
        /// Legacy helper kept for compatibility; scales a character up to targetLevel.
        /// </summary>
        public void ScaleCharacterToLevel(object efk, int targetLevel, float hpRatioToRestore)
        {
            if (efk == null) return;
            CompanionStatsSnapshot snap = CaptureBaseStatsSnapshot(efk);
            var spec = new CompanionStatsSpec
            {
                BaseLevel = snap.BlueprintLevel > 0 ? snap.BlueprintLevel : 1,
                SkillPointsPerLevel = 5,
                EnableAbilityPointProgression = true,
                HealthMultiplier = 1.0f
            };
            ApplyCompanionStats(efk, snap, spec, targetLevel, hpRatioToRestore);
        }

        private static string NormalizeAbilityName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.Trim();
            if (s.Equals("Strength", StringComparison.OrdinalIgnoreCase) || s.Equals("STR", StringComparison.OrdinalIgnoreCase)) return "Strength";
            if (s.Equals("Dexterity", StringComparison.OrdinalIgnoreCase) || s.Equals("DEX", StringComparison.OrdinalIgnoreCase)) return "Dexterity";
            if (s.Equals("Agility", StringComparison.OrdinalIgnoreCase) || s.Equals("AGI", StringComparison.OrdinalIgnoreCase)) return "Agility";
            if (s.Equals("Constitution", StringComparison.OrdinalIgnoreCase) || s.Equals("CON", StringComparison.OrdinalIgnoreCase)) return "Constitution";
            if (s.Equals("Perception", StringComparison.OrdinalIgnoreCase) || s.Equals("PER", StringComparison.OrdinalIgnoreCase)) return "Perception";
            if (s.Equals("Will", StringComparison.OrdinalIgnoreCase) || s.Equals("WIL", StringComparison.OrdinalIgnoreCase)) return "Will";
            if (s.Equals("Intelligence", StringComparison.OrdinalIgnoreCase) || s.Equals("INT", StringComparison.OrdinalIgnoreCase)) return "Intelligence";
            return s;
        }

        public void AttachDialogAspect(object entity, string dialogModelName, string actorId)
        {
            if (entity == null) return;
            object existing = _entityGetAspectJ7Method.Invoke(entity, null);
            object bn5 = (existing != null && _bn5Type.IsInstanceOfType(existing))
                ? existing
                : _bn5Ctor.Invoke(new object[] { entity });

            _bn5SetDialogNameMethod.Invoke(bn5, new object[] { dialogModelName });
            _bn5SetActorIdMethod.Invoke(bn5, new object[] { actorId });
            _bn5SetFlagBMethod.Invoke(bn5, new object[] { false });
            _bn5SetFlagAMethod.Invoke(bn5, new object[] { false });

            if (!ReferenceEquals(existing, bn5))
            {
                _entitySetAspectJ7Method.Invoke(entity, new object[] { bn5 });
            }
        }

        public void EnsureSpeechAspect(object entity)
        {
            if (entity == null) return;
            object existing = _entityGetAspectC0sMethod.Invoke(entity, null);
            if (existing == null)
            {
                object speech = _c0sCtor.Invoke(new object[] { entity });
                _entitySetAspectC0sMethod.Invoke(entity, new object[] { speech });
            }
        }

        /// <summary>
        /// Injects Heavy Duty's native FollowTarget (aqs) behavior node into any creature's AI tree (pd),
        /// tunes its priority/hysteresis above dog Standing/Sitting (0.60f) and below CombatNearEnemies (1.0f),
        /// and optionally strips IdleMovement so the companion stays obediently near the player instead of wandering off.
        /// </summary>
        public bool InjectFollowTargetBehavior(object bm6, float priority = 0.85f, float margin = 0.5f, bool stripIdleWander = true)
        {
            if (bm6 == null) return false;
            object behavior = _bm6BehaviorField.GetValue(bm6);
            if (behavior == null || !_pdType.IsInstanceOfType(behavior)) return false;

            if (stripIdleWander)
            {
                StripIdleMovementNodes(behavior);
            }

            IList children = _pdGetChildrenMethod.Invoke(behavior, null) as IList;
            if (children != null)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    object node = children[i];
                    if (_aqsType.IsInstanceOfType(node))
                    {
                        _c96PriorityField.SetValue(node, priority);
                        if (_aqsMarginField != null) _aqsMarginField.SetValue(node, margin);
                        return true;
                    }
                }
            }

            object followNode = _aqsCtor.Invoke(new object[] { "FollowTarget" });
            _c96PriorityField.SetValue(followNode, priority);
            if (_aqsMarginField != null) _aqsMarginField.SetValue(followNode, margin);
            _pdAddChildMethod.Invoke(behavior, new object[] { followNode });
            return true;
        }

        private void StripIdleMovementNodes(object pdNode)
        {
            if (pdNode == null || !_pdType.IsInstanceOfType(pdNode) || _c96GetNameMethod == null) return;
            IList children = _pdGetChildrenMethod.Invoke(pdNode, null) as IList;
            if (children == null) return;

            for (int i = children.Count - 1; i >= 0; i--)
            {
                object child = children[i];
                if (child == null) continue;
                string name = _c96GetNameMethod.Invoke(child, null) as string;
                if (string.Equals(name, "IdleMovement", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "IdleMoveToTile", StringComparison.OrdinalIgnoreCase))
                {
                    children.RemoveAt(i);
                    continue;
                }
                if (_pdType.IsInstanceOfType(child))
                {
                    StripIdleMovementNodes(child);
                }
            }
        }

        // --- Native In-Memory DialogModel (azm) Helpers ---

        public object CreateDialogModel(out object playerActor, out object npcActor, string npcActorId)
        {
            object dialog = _azmCtor.Invoke(null);
            playerActor = _ax8Ctor.Invoke(new object[] { "player" });
            npcActor = _ax8Ctor.Invoke(new object[] { npcActorId });
            IList actors = (IList)_azmGetActorsMethod.Invoke(dialog, null);
            actors.Add(playerActor);
            actors.Add(npcActor);
            return dialog;
        }

        public void SetDialogRoot(object dialog, object rootNode)
        {
            _azmSetRootMethod.Invoke(dialog, new object[] { rootNode });
        }

        public object GetDialogRoot(object dialog)
        {
            return dialog != null ? _azmGetRootMethod.Invoke(dialog, null) : null;
        }

        public string GetDialogName(object dialog)
        {
            return dialog != null ? _azmGetNameMethod.Invoke(dialog, null) as string : null;
        }

        public object CreateDialogNode(string englishText, object speakerActor, object listenerActor)
        {
            object node = _ad7Ctor.Invoke(null);
            IDictionary texts = (IDictionary)_dzcGetTextsMethod.Invoke(node, null);
            texts["English"] = englishText;
            if (speakerActor != null) _ad7SetSpeakerMethod.Invoke(node, new object[] { speakerActor });
            if (listenerActor != null) _ad7SetListenerMethod.Invoke(node, new object[] { listenerActor });
            return node;
        }

        public object AddResponseChoice(object parentAd7, string englishText, object tag, object nextNode)
        {
            return InsertResponseChoice(parentAd7, -1, englishText, tag, nextNode);
        }

        public object InsertResponseChoice(object parentAd7, int index, string englishText, object tag, object nextNode)
        {
            object choice = _atrCtor.Invoke(null);
            IDictionary texts = (IDictionary)_dzcGetTextsMethod.Invoke(choice, null);
            texts["English"] = englishText;
            if (parentAd7 != null && _dzcType.IsInstanceOfType(parentAd7))
            {
                IDictionary parentTexts = _dzcGetTextsMethod.Invoke(parentAd7, null) as IDictionary;
                if (parentTexts != null)
                {
                    foreach (object langKey in parentTexts.Keys)
                    {
                        string k = langKey as string;
                        if (!string.IsNullOrEmpty(k) && !texts.Contains(k))
                        {
                            texts[k] = englishText;
                        }
                    }
                }
            }
            if (tag != null) _atrSetTagMethod.Invoke(choice, new object[] { tag });
            if (nextNode != null)
            {
                IList children = (IList)_d55GetChildrenMethod.Invoke(choice, null);
                children.Add(nextNode);
            }
            IList responses = (IList)_ad7GetResponsesMethod.Invoke(parentAd7, null);
            if (index >= 0 && index <= responses.Count)
            {
                responses.Insert(index, choice);
            }
            else
            {
                responses.Add(choice);
            }
            return choice;
        }

        public bool IsDialogNode(object node) { return node != null && _ad7Type.IsInstanceOfType(node); }
        public bool IsResponseChoice(object node) { return node != null && _atrType.IsInstanceOfType(node); }

        public object GetChoiceTag(object atr)
        {
            return (atr != null && _atrType.IsInstanceOfType(atr)) ? _atrGetTagMethod.Invoke(atr, null) : null;
        }

        public IList GetNodeResponses(object ad7)
        {
            return (ad7 != null && _ad7Type.IsInstanceOfType(ad7)) ? _ad7GetResponsesMethod.Invoke(ad7, null) as IList : null;
        }

        public IList GetNodeChildren(object d55)
        {
            return (d55 != null && _d55Type.IsInstanceOfType(d55)) ? _d55GetChildrenMethod.Invoke(d55, null) as IList : null;
        }

        public object GetNodeSpeaker(object ad7)
        {
            return (ad7 != null && _ad7Type.IsInstanceOfType(ad7)) ? _ad7GetSpeakerMethod.Invoke(ad7, null) : null;
        }

        public object GetNodeListener(object ad7)
        {
            return (ad7 != null && _ad7Type.IsInstanceOfType(ad7)) ? _ad7GetListenerMethod.Invoke(ad7, null) : null;
        }

        public string GetNodeEnglishText(object dzc)
        {
            if (dzc == null || !_dzcType.IsInstanceOfType(dzc)) return null;
            IDictionary texts = _dzcGetTextsMethod.Invoke(dzc, null) as IDictionary;
            if (texts != null && texts.Contains("English"))
            {
                return texts["English"] as string;
            }
            return null;
        }

        public bool NodeHasHealAction(object dzc)
        {
            if (dzc == null || !_dzcType.IsInstanceOfType(dzc)) return false;
            IEnumerable actions = _dzcGetActionsMethod.Invoke(dzc, null) as IEnumerable;
            if (actions == null) return false;
            foreach (object act in actions)
            {
                if (act == null) continue;
                if ((_eopType != null && _eopType.IsInstanceOfType(act)) ||
                    (_d5uType != null && _d5uType.IsInstanceOfType(act)))
                {
                    return true;
                }
                if (_b6eType != null && _b6eScriptField != null && _b6eType.IsInstanceOfType(act))
                {
                    object script = _b6eScriptField.GetValue(act);
                    if (script != null &&
                        ((_eopType != null && _eopType.IsInstanceOfType(script)) ||
                         (_d5uType != null && _d5uType.IsInstanceOfType(script))))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public bool NodeHasTradeAction(object dzc)
        {
            if (dzc == null || !_dzcType.IsInstanceOfType(dzc) || _b0nType == null) return false;
            IEnumerable actions = _dzcGetActionsMethod.Invoke(dzc, null) as IEnumerable;
            if (actions == null) return false;
            foreach (object act in actions)
            {
                if (act != null && _b0nType.IsInstanceOfType(act))
                {
                    return true;
                }
            }
            return false;
        }

        // =====================================================================
        // Shared Single-Active-Companion Coordinator
        // =====================================================================

        public const string ActiveCompanionPropertyKey = "mod_active_companion";

        private readonly Dictionary<string, Action<string>> _companionControllers =
            new Dictionary<string, Action<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Func<object>> _followerProviders =
            new Dictionary<string, Func<object>>(StringComparer.OrdinalIgnoreCase);

        public void RegisterCompanionController(string moduleId, Action<string> onDismissForSwitch)
        {
            RegisterCompanionController(moduleId, onDismissForSwitch, null);
        }

        public void RegisterCompanionController(string moduleId, Action<string> onDismissForSwitch, Func<object> getFollower)
        {
            if (string.IsNullOrEmpty(moduleId) || onDismissForSwitch == null) return;
            _companionControllers[moduleId] = onDismissForSwitch;
            _followerProviders[moduleId] = getFollower;
        }

        public void UnregisterCompanionController(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) return;
            _companionControllers.Remove(moduleId);
            _followerProviders.Remove(moduleId);
            _waitingProviders.Remove(moduleId);
            _recallProviders.Remove(moduleId);
        }

        // Ask the owning module for its live instance without scanning every entity on each HUD update.
        public object GetActiveCompanionEntity()
        {
            if (_followerProviders.Count == 0) return null;
            Func<object> getFollower;
            if (!_followerProviders.TryGetValue(GetActiveCompanionId(), out getFollower) || getFollower == null)
                return null;

            object entity = getFollower();
            object area = GetEntityArea(entity);
            if (area == null || IsPlayerInVehicle()) return null;
            object player = GetPlayerEntity();
            return !ReferenceEquals(player, entity) && ReferenceEquals(area, GetEntityArea(player)) ? entity : null;
        }

        public string GetActiveCompanionId()
        {
            return GetGlobalString(ActiveCompanionPropertyKey, string.Empty);
        }

        public void ClearActiveCompanionIf(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) return;
            string current = GetGlobalString(ActiveCompanionPropertyKey, string.Empty);
            if (string.Equals(current, moduleId, StringComparison.OrdinalIgnoreCase))
            {
                SetGlobalString(ActiveCompanionPropertyKey, string.Empty);
            }
        }

        /// <summary>
        /// Enforces the single-active-companion rule: marks moduleId as the active companion in save-game state
        /// and asks any other registered companion module to dismiss its companion back to home base.
        /// </summary>
        public void NotifyCompanionActivated(string moduleId, string activatingCompanionName)
        {
            if (string.IsNullOrEmpty(moduleId)) return;
            SetGlobalString(ActiveCompanionPropertyKey, moduleId);

            List<KeyValuePair<string, Action<string>>> others = new List<KeyValuePair<string, Action<string>>>();
            foreach (KeyValuePair<string, Action<string>> kv in _companionControllers)
            {
                if (!string.Equals(kv.Key, moduleId, StringComparison.OrdinalIgnoreCase))
                {
                    others.Add(kv);
                }
            }

            for (int i = 0; i < others.Count; i++)
            {
                try
                {
                    others[i].Value(activatingCompanionName);
                }
                catch (Exception ex)
                {
                    _logger.Warn("Error while dismissing companion '" + others[i].Key + "' during swap: " + ex.Message);
                }
            }
        }
    }
}
