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
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace UnderrailModFramework
{
    public enum CompanionGearSlotKind
    {
        None = 0,
        Inventory = 1,
        Weapon = 2,
        Armor = 3,
        Headgear = 4,
        Belt = 5,
        Boots = 6,
        Shield = 7,
        QuickSlot = 8
    }

    /// <summary>
    /// Centralized reflection bridge for human companions:
    /// dynamic player-style modular visuals (armor/weapon/gender sprites),
    /// humanoid combat AI configuration (esk / humanSoldier),
    /// equipment slots (acd / c1e), item creation (ez2), feat management (ck / an2),
    /// and native side-by-side Paperdoll + Inventory UI (evh / ci3).
    /// </summary>
    public sealed class UnderrailHumanCompanionApi
    {
        public const string Hawker5mm = @"Crafted\Hawker5mm";
        public const string RathoundLeatherArmor = @"Crafted\RathoundLeatherArmor";
        public const string Standard5mm = @"Ammo\Caliber_5_Std";

        public bool IsInitialized { get; private set; }
        public bool HasEquipmentUiApi { get; private set; }

        // Harmony hook targets
        public MethodInfo EvhUpdateTitleMethod { get; private set; }       // evh::b()
        public MethodInfo EvhItemMouseClickMethod { get; private set; }    // evh::d(object, b25)
        public MethodInfo OpenPlayerInventoryMethod { get; private set; }  // dka::alv()
        public MethodInfo ClosePlayerInventoryMethod { get; private set; } // dka::alw()
        public MethodInfo CloseConflictingWindowsMethod { get; private set; } // dka::c()
        public MethodInfo EscapeWindowMethod { get; private set; }         // dka::e()
        public MethodInfo SaveGameMethod { get; private set; }             // d6f::arg(string, bool, bool)
        public MethodInfo RecalcCarryWeightMethod { get; private set; }   // efk::k()

        private readonly UnderrailGameApi _gameApi;
        private readonly Assembly _gameAsm;
        private readonly ModLogger _logger;

        private MethodInfo _removeBlueprintUpdate;
        private MethodInfo _removeItemGenerator;

        // Visuals (amc, efk)
        private FieldInfo _amcSpriteModelField;        // amc::j (string: "player" / "player_female")
        private MethodInfo _amcRefreshVisualsMethod;   // amc::s()
        private MethodInfo _amcRefreshPortraitMethod;  // amc::a5() updates the cached portrait
        private MethodInfo _efkSetPortraitMethod;      // efk::d(string)
        private FieldInfo _efkGenderField;             // efk::e (Gender enum)
        private Type _genderEnumType;

        // Humanoid AI (bm6, PropertyCollection)
        private FieldInfo _bm6BehaviorNameField;       // bm6::g (string)
        private FieldInfo _bm6TacticNameField;         // bm6::h (string)
        private FieldInfo _bm6TacticPropsField;        // bm6::i (PropertyCollection)
        private FieldInfo _bm6ActiveTacticField;       // bm6::c (ckn)
        private MethodInfo _propsSetItemMethod;        // PropertyCollection::set_Item(string, object)

        // Equipment & Inventory (efk, acd, c1e, dcu, dcw, coh, cd1, c8d, ez2, euf)
        private MethodInfo _efkGetEquipMethod;         // efk::w() -> acd
        private MethodInfo _efkGetInvMethod;           // efk::m() -> dcw
        private MethodInfo _efkGetCombatStatsMethod;   // efk::u() -> dcu
        private MethodInfo _efkGetFeatsMethod;         // efk::aj() -> an2
        private MethodInfo _efkRecalcAllMethod;        // efk::bl()
        private FieldInfo _efkCurrentWeightField;      // efk::bc (double)
        private MethodInfo _efkGetMaxWeightMethod;     // efk::ah() -> int

        private MethodInfo _acdGetHeadSlotMethod;      // acd::g() -> ItemSlot<k7>
        private MethodInfo _acdGetArmorSlotMethod;     // acd::l() -> ItemSlot<c8d>
        private MethodInfo _acdGetBeltSlotMethod;      // acd::e() -> ItemSlot<cjh>
        private MethodInfo _acdGetBootsSlotMethod;     // acd::f() -> ItemSlot<a12>
        private MethodInfo _acdGetShieldSlotMethod;    // acd::h() -> ItemSlot<cgd>
        private MethodInfo _acdGetWeaponsDictMethod;   // acd::j() -> Dictionary<WeaponKey, ItemSlot<cd1>>
        private MethodInfo _acdGetQuickSlotsMethod;    // acd::d() -> ItemSlot<coh>[]

        private MethodInfo _slotGetItemMethod;         // c1e::pk() -> coh
        private MethodInfo _slotSetItemMethod;         // c1e::pl(coh)
        private MethodInfo _slotGetItemTypeMethod;     // c1e::pj() -> Type

        private Type _weaponKeyEnumType;
        private MethodInfo _dcuGetActiveWeaponMethod;  // dcu::u() -> cd1
        private MethodInfo _dcuSetActiveWeaponKeyMeth; // dcu::a(WeaponKey)

        private ConstructorInfo _dcwCtor;              // dcw::.ctor()
        private MethodInfo _dcwGetItemsMethod;         // dcw::z2() -> List<coh>
        private MethodInfo _dcwAddItemMethod;          // dcw::z3(coh, bool)
        private MethodInfo _dcwClearMethod;            // dcw::z7()

        private MethodInfo _createItemMethod;          // ez2::a(string) -> coh
        private MethodInfo _cohGetCountMethod;         // coh::agg() -> int
        private MethodInfo _cohSetCountMethod;         // coh::agh(int)
        private MethodInfo _cohGetDefMethod;           // coh::agj() -> bk3
        private MethodInfo _bk3GetNameMethod;          // bk3::az() -> string
        private MethodInfo _createComponentMethod;     // y8::a(string, int?)
        private MethodInfo _craftPistolMethod;         // ezh::by(efk, Dictionary<string, coh>, out string)
        private MethodInfo _craftLeatherMethod;        // d82::by(efk, Dictionary<string, coh>, out string)
        private MethodInfo _getMagazineMethod;         // cd1::b()
        private MethodInfo _getMagazineSizeMethod;     // bke::f()
        private object _standard5mmAmmoType;

        private Type _cd1Type;                         // Weapon item instance
        private Type _c8dType;                         // Armor suit item instance
        private Type _k7Type;                          // Headgear item instance
        private Type _cjhType;                         // Belt item instance
        private Type _a12Type;                         // Boots item instance
        private Type _cgdType;                         // Shield/utility emitter item instance
        private MethodInfo _cd1GetDefMethod;           // cd1::fu() -> bke
        private MethodInfo _eufGetWeaponSubtypeMethod; // euf::d(bke) -> Nullable<WeaponSubtype>
        private MethodInfo _c8dGetDefMethod;           // c8d::fu() -> c43
        private MethodInfo _eyaGetArmorPenaltyMethod;  // eya::h() -> double

        // Feats (ck, ai8, an2, ctu)
        private FieldInfo _ckFeatDictField;            // ck::a (Dictionary<string, ai8>)
        private MethodInfo _ai8GetNameMethod;          // ai8::f() -> string
        private MethodInfo _an2HasFeatMethod;          // an2::c(Type) -> bool
        private MethodInfo _an2AddFeatMethod;          // an2::d(Type) -> bool
        private MethodInfo _an2RemoveFeatMethod;       // an2::b(Type) -> bool
        private MethodInfo _an2GetListMethod;          // an2::b() -> List<ctu>
        private MethodInfo _ctuResolveMethod;          // TypedObjectReference<ai8>::ao() -> ai8

        // Native Equipment & Inventory Window (evh, ci3, dka, amm, euz)
        private MethodInfo _getUiServiceMethod;        // bpo::GetService<ps>() -> dka
        private MethodInfo _dkaCloseOverlaysMethod;    // dka::d()
        private MethodInfo _dkaGetRootUiMethod;        // dka::ac() -> ci3
        private FieldInfo _playerInventoryController;  // dka::h (b59)
        private MethodInfo _inventoryOpenMethod;       // b59::a(object, bool, bool)
        private MethodInfo _inventoryIsOpenMethod;     // b59::j()
        private ConstructorInfo _evhCtor;              // evh::.ctor(efk)
        private FieldInfo _evhOwnerCharField;          // evh::k (efk)
        private FieldInfo _evhGearPanelField;          // evh::b (bts)
        private FieldInfo _evhInvGridField;            // evh::a (b3w)
        private MethodInfo _euzAddChildMethod;         // euz::aox(euz)
        private MethodInfo _euzRemoveChildMethod;      // euz::g(euz)
        private MethodInfo _euzGetParentMethod;        // euz::ag() -> euz
        private MethodInfo _euzIsActiveMethod;         // euz::au() -> bool
        private MethodInfo _euzSetPosMethod;           // euz::g(Point)
        private MethodInfo _euzGetSizeMethod;          // euz::a3() -> esj
        private MethodInfo _euzSetTitleMethod;         // euz::g(string)
        private MethodInfo _euzGetTagMethod;           // euz::bk() -> string
        private MethodInfo _ammCloseMethod;            // amm::z()
        private FieldInfo _esjWidthField;              // esj::c (int)
        private FieldInfo _esjHeightField;             // esj::d (int)
        private ConstructorInfo _pointCtor;            // XNA Point(int, int)

        private object _activeCompanionWindow;
        private object _activeCompanionWindowOwnerEfk;

        public object ActiveCompanionWindow
        {
            get
            {
                // Closing the companion window directly bypasses the player inventory close hook.
                if (_activeCompanionWindow != null && _euzIsActiveMethod != null &&
                    !(bool)_euzIsActiveMethod.Invoke(_activeCompanionWindow, null))
                {
                    _activeCompanionWindow = null;
                    _activeCompanionWindowOwnerEfk = null;
                }
                return _activeCompanionWindow;
            }
        }
        public object ActiveCompanionWindowOwnerEfk { get { return _activeCompanionWindowOwnerEfk; } }

        public UnderrailHumanCompanionApi(UnderrailGameApi gameApi, Assembly gameAssembly, ModLogger logger)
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

                Type amcType = ReqType("amc");
                Type efkType = ReqType("efk");
                Type bm6Type = ReqType("bm6");
                Type acdType = ReqType("acd");
                Type c1eType = ReqType("c1e");
                Type dcuType = ReqType("dcu");
                Type dcwType = ReqType("dcw");
                Type cohType = ReqType("coh");
                Type bk3Type = ReqType("bk3");
                Type ez2Type = ReqType("ez2");
                Type eufType = ReqType("euf");
                Type bkeType = ReqType("bke");
                Type eyaType = ReqType("eya");
                Type ckType = ReqType("ck");
                Type ai8Type = ReqType("ai8");
                Type an2Type = ReqType("an2");
                Type ctuType = ReqType("ctu");
                Type d6fType = ReqType("d6f");
                Type propColType = ReqType("Ouroboros.Common.Data.PropertyCollection");

                _genderEnumType = ReqType("TimelapseVertigo.Rules.Characters.Gender");
                _weaponKeyEnumType = ReqType("TimelapseVertigo.Rules.Characters.WeaponKey");

                _cd1Type = ReqType("cd1");
                _c8dType = ReqType("c8d");
                _k7Type = ReqType("k7");
                _cjhType = ReqType("cjh");
                _a12Type = ReqType("a12");
                _cgdType = ReqType("cgd");

                MethodInfo removeAspect = ReqType("b0b").GetMethod("RemoveAspect", Any, null, Type.EmptyTypes, null);
                Req("b0b::RemoveAspect<T>()", removeAspect);
                _removeBlueprintUpdate = removeAspect.MakeGenericMethod(ReqType("a6p"));
                _removeItemGenerator = removeAspect.MakeGenericMethod(ReqType("ery"));

                // Visuals
                _amcSpriteModelField = amcType.GetField("j", Any);
                _amcRefreshVisualsMethod = amcType.GetMethod("s", Any, null, Type.EmptyTypes, null);
                _amcRefreshPortraitMethod = amcType.GetMethod("a5", Any, null, Type.EmptyTypes, null);
                _efkSetPortraitMethod = efkType.GetMethod("d", Any, null, new[] { typeof(string) }, null);
                _efkGenderField = efkType.GetField("e", Any);

                // AI
                _bm6BehaviorNameField = bm6Type.GetField("g", Any);
                _bm6TacticNameField = bm6Type.GetField("h", Any);
                _bm6TacticPropsField = bm6Type.GetField("i", Any);
                _bm6ActiveTacticField = bm6Type.GetField("c", Any);
                _propsSetItemMethod = propColType.GetMethod("set_Item", Any, null, new[] { typeof(string), typeof(object) }, null);

                // Equipment & inventory
                _efkGetEquipMethod = efkType.GetMethod("w", Any, null, Type.EmptyTypes, null);
                _efkGetInvMethod = efkType.GetMethod("m", Any, null, Type.EmptyTypes, null);
                _efkGetCombatStatsMethod = efkType.GetMethod("u", Any, null, Type.EmptyTypes, null);
                _efkGetFeatsMethod = efkType.GetMethod("aj", Any, null, Type.EmptyTypes, null);
                _efkRecalcAllMethod = efkType.GetMethod("bl", Any, null, Type.EmptyTypes, null);
                RecalcCarryWeightMethod = efkType.GetMethod("k", Any, null, Type.EmptyTypes, null);
                _efkCurrentWeightField = efkType.GetField("bc", Any);
                _efkGetMaxWeightMethod = efkType.GetMethod("ah", Any, null, Type.EmptyTypes, null);

                _acdGetHeadSlotMethod = acdType.GetMethod("g", Any, null, Type.EmptyTypes, null);
                _acdGetArmorSlotMethod = acdType.GetMethod("l", Any, null, Type.EmptyTypes, null);
                _acdGetBeltSlotMethod = acdType.GetMethod("e", Any, null, Type.EmptyTypes, null);
                _acdGetBootsSlotMethod = acdType.GetMethod("f", Any, null, Type.EmptyTypes, null);
                _acdGetShieldSlotMethod = acdType.GetMethod("h", Any, null, Type.EmptyTypes, null);
                _acdGetWeaponsDictMethod = acdType.GetMethod("j", Any, null, Type.EmptyTypes, null);
                _acdGetQuickSlotsMethod = acdType.GetMethod("d", Any, null, Type.EmptyTypes, null);

                _slotGetItemMethod = c1eType.GetMethod("pk", Any, null, Type.EmptyTypes, null);
                _slotSetItemMethod = c1eType.GetMethod("pl", Any, null, new[] { cohType }, null);
                _slotGetItemTypeMethod = c1eType.GetMethod("pj", Any, null, Type.EmptyTypes, null);

                _dcuGetActiveWeaponMethod = dcuType.GetMethod("u", Any, null, Type.EmptyTypes, null);
                _dcuSetActiveWeaponKeyMeth = dcuType.GetMethod("a", Any, null, new[] { _weaponKeyEnumType }, null);

                _dcwCtor = dcwType.GetConstructor(Any, null, Type.EmptyTypes, null);
                _dcwGetItemsMethod = dcwType.GetMethod("z2", Any, null, Type.EmptyTypes, null);
                _dcwAddItemMethod = dcwType.GetMethod("z3", Any, null, new[] { cohType, typeof(bool) }, null);
                _dcwClearMethod = dcwType.GetMethod("z7", Any, null, Type.EmptyTypes, null);

                _createItemMethod = ez2Type.GetMethod("a", Any, null, new[] { typeof(string) }, null);
                _cohGetCountMethod = cohType.GetMethod("agg", AnyFlat, null, Type.EmptyTypes, null);
                _cohSetCountMethod = cohType.GetMethod("agh", AnyFlat, null, new[] { typeof(int) }, null);
                _cohGetDefMethod = cohType.GetMethod("agj", AnyFlat, null, Type.EmptyTypes, null);
                _bk3GetNameMethod = bk3Type.GetMethod("az", AnyFlat, null, Type.EmptyTypes, null);
                _createComponentMethod = ReqType("y8").GetMethod("a", Any, null, new[] { typeof(string), typeof(int?) }, null);
                Type partsType = typeof(Dictionary<,>).MakeGenericType(typeof(string), cohType);
                Type[] recipeArgs = { efkType, partsType, typeof(string).MakeByRefType() };
                _craftPistolMethod = ReqType("ezh").GetMethod("by", Any, null, recipeArgs, null);
                _craftLeatherMethod = ReqType("d82").GetMethod("by", Any, null, recipeArgs, null);
                _getMagazineMethod = _cd1Type.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _getMagazineSizeMethod = bkeType.GetMethod("f", Any, null, Type.EmptyTypes, null);
                _standard5mmAmmoType = Enum.Parse(ReqType("TimelapseVertigo.Rules.Items.AmmoType"), "Caliber_5_Std");

                _cd1GetDefMethod = _cd1Type.GetMethod("fu", AnyFlat, null, Type.EmptyTypes, null);
                _eufGetWeaponSubtypeMethod = eufType.GetMethod("d", Any, null, new[] { bkeType }, null);
                _c8dGetDefMethod = _c8dType.GetMethod("fu", AnyFlat, null, Type.EmptyTypes, null);
                _eyaGetArmorPenaltyMethod = eyaType.GetMethod("h", AnyFlat, null, Type.EmptyTypes, null);

                // Feats
                _ckFeatDictField = ckType.GetField("a", Any);
                _ai8GetNameMethod = ai8Type.GetMethod("f", AnyFlat, null, Type.EmptyTypes, null);
                _an2HasFeatMethod = an2Type.GetMethod("c", Any, null, new[] { typeof(Type) }, null);
                _an2AddFeatMethod = an2Type.GetMethod("d", Any, null, new[] { typeof(Type) }, null);
                _an2RemoveFeatMethod = an2Type.GetMethod("b", Any, null, new[] { typeof(Type) }, null);
                _an2GetListMethod = an2Type.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _ctuResolveMethod = ctuType.GetMethod("ao", AnyFlat, null, Type.EmptyTypes, null);

                // SaveGame hook
                SaveGameMethod = d6fType.GetMethod("arg", Any, null, new[] { typeof(string), typeof(bool), typeof(bool) }, null);

                Req("amc::j", _amcSpriteModelField);
                Req("amc::s()", _amcRefreshVisualsMethod);
                Req("amc::a5()", _amcRefreshPortraitMethod);
                Req("efk::d(string)", _efkSetPortraitMethod);
                Req("efk::e", _efkGenderField);
                Req("bm6::g", _bm6BehaviorNameField);
                Req("bm6::h", _bm6TacticNameField);
                Req("bm6::i", _bm6TacticPropsField);
                Req("efk::w()", _efkGetEquipMethod);
                Req("efk::m()", _efkGetInvMethod);
                Req("efk::k()", RecalcCarryWeightMethod);
                Req("efk::aj()", _efkGetFeatsMethod);
                Req("dcw::.ctor()", _dcwCtor);
                Req("dcw::z2()", _dcwGetItemsMethod);
                Req("dcw::z3(coh, bool)", _dcwAddItemMethod);
                Req("dcw::z7()", _dcwClearMethod);
                Req("acd::g()", _acdGetHeadSlotMethod);
                Req("acd::l()", _acdGetArmorSlotMethod);
                Req("acd::e()", _acdGetBeltSlotMethod);
                Req("acd::f()", _acdGetBootsSlotMethod);
                Req("acd::h()", _acdGetShieldSlotMethod);
                Req("acd::j()", _acdGetWeaponsDictMethod);
                Req("acd::d()", _acdGetQuickSlotsMethod);
                Req("c1e::pk()", _slotGetItemMethod);
                Req("c1e::pl(coh)", _slotSetItemMethod);
                Req("ez2::a(string)", _createItemMethod);
                Req("coh::agg()", _cohGetCountMethod);
                Req("coh::agh(int)", _cohSetCountMethod);
                Req("y8::a(string, int?)", _createComponentMethod);
                Req("ezh::by", _craftPistolMethod);
                Req("d82::by", _craftLeatherMethod);
                Req("cd1::b()", _getMagazineMethod);
                Req("cd1::fu()", _cd1GetDefMethod);
                Req("bke::f()", _getMagazineSizeMethod);
                Req("euf::d(bke)", _eufGetWeaponSubtypeMethod);
                Req("eya::h()", _eyaGetArmorPenaltyMethod);
                Req("ck::a", _ckFeatDictField);
                Req("an2::d(Type)", _an2AddFeatMethod);

                ResolveEquipmentUiSymbols(efkType, Any, AnyFlat);

                IsInitialized = true;
                _logger.Info("UnderrailHumanCompanionApi initialized successfully. HasEquipmentUiApi=" + HasEquipmentUiApi);
            }
            catch (Exception ex)
            {
                IsInitialized = false;
                _logger.Error("Failed to initialize UnderrailHumanCompanionApi: " + ex);
            }
        }

        private void ResolveEquipmentUiSymbols(Type efkType, BindingFlags any, BindingFlags anyFlat)
        {
            try
            {
                Type bpoType = _gameAsm.GetType("bpo", false);
                Type uiServiceType = _gameAsm.GetType("ps", false);
                Type dkaType = _gameAsm.GetType("dka", false);
                Type evhType = _gameAsm.GetType("evh", false);
                Type ammType = _gameAsm.GetType("amm", false);
                Type euzType = _gameAsm.GetType("euz", false);
                Type b25Type = _gameAsm.GetType("b25", false);
                Type esjType = _gameAsm.GetType("esj", false);

                if (bpoType == null || uiServiceType == null || dkaType == null || evhType == null ||
                    !uiServiceType.IsAssignableFrom(dkaType) ||
                    ammType == null || euzType == null || esjType == null)
                {
                    return;
                }

                foreach (MethodInfo m in bpoType.GetMethods(any))
                {
                    if (m.Name == "GetService" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)
                    {
                        _getUiServiceMethod = m.MakeGenericMethod(uiServiceType);
                        break;
                    }
                }

                _dkaGetRootUiMethod = dkaType.GetMethod("ac", any, null, Type.EmptyTypes, null);
                _dkaCloseOverlaysMethod = dkaType.GetMethod("d", any, null, Type.EmptyTypes, null);
                OpenPlayerInventoryMethod = dkaType.GetMethod("alv", any, null, Type.EmptyTypes, null);
                ClosePlayerInventoryMethod = dkaType.GetMethod("alw", any, null, Type.EmptyTypes, null);
                CloseConflictingWindowsMethod = dkaType.GetMethod("c", any, null, Type.EmptyTypes, null);
                EscapeWindowMethod = dkaType.GetMethod("e", any, null, Type.EmptyTypes, null);
                _playerInventoryController = dkaType.GetField("h", any);
                if (_playerInventoryController != null)
                {
                    Type controller = _playerInventoryController.FieldType;
                    _inventoryOpenMethod = controller.GetMethod("a", anyFlat, null,
                        new[] { typeof(object), typeof(bool), typeof(bool) }, null);
                    _inventoryIsOpenMethod = controller.GetMethod("j", anyFlat, null, Type.EmptyTypes, null);
                }

                _evhCtor = evhType.GetConstructor(any, null, new[] { efkType }, null);
                _evhOwnerCharField = evhType.GetField("k", any);
                _evhGearPanelField = evhType.GetField("b", any);
                _evhInvGridField = evhType.GetField("a", any);
                EvhUpdateTitleMethod = evhType.GetMethod("b", any, null, Type.EmptyTypes, null);
                if (b25Type != null)
                {
                    EvhItemMouseClickMethod = evhType.GetMethod("d", any, null, new[] { typeof(object), b25Type }, null);
                }

                _euzAddChildMethod = euzType.GetMethod("aox", anyFlat, null, new[] { euzType }, null);
                _euzRemoveChildMethod = euzType.GetMethod("g", anyFlat, null, new[] { euzType }, null);
                _euzGetParentMethod = euzType.GetMethod("ag", anyFlat, null, Type.EmptyTypes, null);
                _euzIsActiveMethod = euzType.GetMethod("au", anyFlat, null, Type.EmptyTypes, null);
                _euzGetSizeMethod = euzType.GetMethod("a3", anyFlat, null, Type.EmptyTypes, null);
                _euzSetTitleMethod = euzType.GetMethod("g", anyFlat, null, new[] { typeof(string) }, null);
                _euzGetTagMethod = euzType.GetMethod("bk", anyFlat, null, Type.EmptyTypes, null);
                _ammCloseMethod = ammType.GetMethod("z", anyFlat, null, Type.EmptyTypes, null);

                _esjWidthField = esjType.GetField("c", any);
                _esjHeightField = esjType.GetField("d", any);

                foreach (MethodInfo m in euzType.GetMethods(anyFlat))
                {
                    if (m.Name == "g")
                    {
                        ParameterInfo[] ps = m.GetParameters();
                        if (ps.Length == 1 && ps[0].ParameterType.FullName == "Microsoft.Xna.Framework.Point")
                        {
                            _euzSetPosMethod = m;
                            _pointCtor = ps[0].ParameterType.GetConstructor(new[] { typeof(int), typeof(int) });
                            break;
                        }
                    }
                }

                HasEquipmentUiApi =
                    _getUiServiceMethod != null &&
                    _dkaCloseOverlaysMethod != null &&
                    _dkaGetRootUiMethod != null &&
                    OpenPlayerInventoryMethod != null &&
                    CloseConflictingWindowsMethod != null &&
                    EscapeWindowMethod != null &&
                    _inventoryOpenMethod != null &&
                    _inventoryIsOpenMethod != null &&
                    _euzIsActiveMethod != null &&
                    _evhCtor != null &&
                    _evhOwnerCharField != null &&
                    _euzAddChildMethod != null &&
                    _euzRemoveChildMethod != null &&
                    _euzGetSizeMethod != null &&
                    _esjHeightField != null &&
                    _euzGetParentMethod != null &&
                    _euzSetPosMethod != null &&
                    _euzSetTitleMethod != null &&
                    _ammCloseMethod != null &&
                    _pointCtor != null;
            }
            catch (Exception ex)
            {
                HasEquipmentUiApi = false;
                _logger.Warn("Equipment UI API partially unavailable: " + ex.Message);
            }
        }

        // =====================================================================
        // Visuals & Humanoid AI
        // =====================================================================

        // On area activation a6p reapplies the soldier definition and ery rolls random
        // equipment. Remove both from this instance before placement, leaving the blueprint intact.
        public bool RemoveBlueprintOverrides(object entity)
        {
            bool autoUpdate = (bool)_removeBlueprintUpdate.Invoke(entity, null);
            bool randomGear = (bool)_removeItemGenerator.Invoke(entity, null);
            return autoUpdate || randomGear;
        }

        private static string DefaultPortraitId(bool isFemale)
        {
            return isFemale ? "cmn_f1" : "drifter";
        }

        public string ResolvePortraitId(string gameDirectory, string portrait, bool isFemale)
        {
            if (string.IsNullOrWhiteSpace(portrait)) return DefaultPortraitId(isFemale);

            // Underrail indexes built-in portraits by the base name of each *_l texture.
            string id = portrait.Trim().ToLowerInvariant();
            if (Regex.IsMatch(id, "^[a-z0-9_]+$"))
            {
                string root = Path.Combine(gameDirectory, "data", "portraits");
                foreach (string folder in new[] { "male", "female", "genderless" })
                {
                    if (File.Exists(Path.Combine(root, folder, id + "_l.xnb"))) return id;
                }
            }

            string fallback = DefaultPortraitId(isFemale);
            _logger.Warn("Unknown portrait ID '" + id + "'; using '" + fallback + "'.");
            return fallback;
        }

        public void SetHumanVisualModel(object amc, bool isFemale)
        {
            SetHumanVisualModel(amc, isFemale, DefaultPortraitId(isFemale));
        }

        public void SetHumanVisualModel(object amc, bool isFemale, string portraitId)
        {
            if (amc == null) return;
            object efk = _gameApi.GetCharacterFromAspect(amc);
            if (efk != null)
            {
                object genderVal = Enum.ToObject(_genderEnumType, isFemale ? 1 : 0);
                _efkGenderField.SetValue(efk, genderVal);
                // Without an explicit portrait the game uses the sprite key ("player") as a face.
                _efkSetPortraitMethod.Invoke(efk, new object[] { portraitId });
                _amcRefreshPortraitMethod.Invoke(amc, null);
            }
            _amcSpriteModelField.SetValue(amc, isFemale ? "player_female" : "player");
            _amcRefreshVisualsMethod.Invoke(amc, null);
        }

        public void RefreshCharacterVisuals(object amc)
        {
            if (amc == null) return;
            _amcRefreshVisualsMethod.Invoke(amc, null);
        }

        public void RecalculateCharacter(object efk)
        {
            if (efk == null || _efkRecalcAllMethod == null) return;
            _efkRecalcAllMethod.Invoke(efk, null);
        }

        public void ConfigureHumanCombatAi(object bm6, int kiteDistance, bool switchesToBetterWeapon)
        {
            if (bm6 == null) return;
            _bm6BehaviorNameField.SetValue(bm6, "soldierPatrol");
            _bm6TacticNameField.SetValue(bm6, "humanSoldier");
            object tacticProps = _bm6TacticPropsField.GetValue(bm6);
            if (tacticProps != null)
            {
                _propsSetItemMethod.Invoke(tacticProps, new object[] { "Civilian", false });
                _propsSetItemMethod.Invoke(tacticProps, new object[] { "KiteDistance", Math.Max(0, kiteDistance) });
                _propsSetItemMethod.Invoke(tacticProps, new object[] { "SwitchesToBetterWeapon", switchesToBetterWeapon });
            }
            if (_bm6ActiveTacticField != null)
            {
                _bm6ActiveTacticField.SetValue(bm6, null);
            }
        }

        // =====================================================================
        // Equipment Slots, Inventory, & Item Inspection
        // =====================================================================

        // These two items have no library entry. Use the native recipes with fixed starter
        // quality and no crafter so player feats cannot change the results.
        private object CraftStarterItem(MethodInfo recipe, int quality, Dictionary<string, string> components)
        {
            IDictionary parts = (IDictionary)Activator.CreateInstance(recipe.GetParameters()[1].ParameterType);
            foreach (var part in components)
            {
                object component = _createComponentMethod.Invoke(null, new object[] { part.Value, quality });
                if (component == null) throw new InvalidOperationException("Missing component: " + part.Value);
                parts.Add(part.Key, component);
            }
            object[] args = { null, parts, null };
            object result = recipe.Invoke(Activator.CreateInstance(recipe.DeclaringType, true), args);
            if (result == null) throw new InvalidOperationException("Starter recipe failed: " + args[2]);
            return result;
        }

        public int LoadHawkerMagazine(object weapon, int availableRounds)
        {
            if (availableRounds <= 0 || GetWeaponSubtypeName(weapon) != "Pistol_5") return 0;
            IList magazine = (IList)_getMagazineMethod.Invoke(weapon, null);
            object definition = _cd1GetDefMethod.Invoke(weapon, null);
            int capacity = (int)_getMagazineSizeMethod.Invoke(definition, null);
            int count = Math.Min(availableRounds, Math.Max(0, capacity - magazine.Count));
            for (int i = 0; i < count; i++) magazine.Add(_standard5mmAmmoType);
            return count;
        }

        public object CreateItem(string relativePath, int stackCount = 1)
        {
            if (string.IsNullOrEmpty(relativePath) || _createItemMethod == null) return null;
            if (string.Equals(relativePath, Hawker5mm, StringComparison.OrdinalIgnoreCase))
            {
                return CraftStarterItem(_craftPistolMethod, 1, new Dictionary<string, string>
                {
                    { "frame", @"Weapons\PistolFrame1" }, { "barrel", @"Weapons\Barrel5" }
                });
            }
            if (string.Equals(relativePath, RathoundLeatherArmor, StringComparison.OrdinalIgnoreCase))
            {
                return CraftStarterItem(_craftLeatherMethod, 20, new Dictionary<string, string>
                {
                    { "leather", @"Leather\RathoundLeather" }
                });
            }
            try
            {
                object coh = _createItemMethod.Invoke(null, new object[] { relativePath });
                if (coh != null && stackCount > 1 && _cohSetCountMethod != null)
                {
                    _cohSetCountMethod.Invoke(coh, new object[] { stackCount });
                }
                return coh;
            }
            catch (Exception ex)
            {
                _logger.Warn("Failed to create item '" + relativePath + "': " + ex.Message);
                return null;
            }
        }

        public string GetItemDisplayName(object coh)
        {
            if (coh == null) return string.Empty;
            try
            {
                object def = _cohGetDefMethod != null ? _cohGetDefMethod.Invoke(coh, null) : null;
                if (def != null && _bk3GetNameMethod != null)
                {
                    string name = _bk3GetNameMethod.Invoke(def, null) as string;
                    if (!string.IsNullOrEmpty(name)) return name;
                }
                return coh.ToString();
            }
            catch
            {
                return "Item";
            }
        }

        public bool IsWeaponItem(object coh)
        {
            return coh != null && _cd1Type.IsInstanceOfType(coh);
        }

        public bool IsArmorItem(object coh)
        {
            return coh != null && _c8dType.IsInstanceOfType(coh);
        }

        public string GetWeaponSubtypeName(object coh)
        {
            if (!IsWeaponItem(coh)) return null;
            try
            {
                object bke = _cd1GetDefMethod.Invoke(coh, null);
                if (bke == null) return null;
                object sub = _eufGetWeaponSubtypeMethod.Invoke(null, new[] { bke });
                return sub != null ? sub.ToString() : null;
            }
            catch
            {
                return null;
            }
        }

        public int GetArmorPenaltyPercent(object coh)
        {
            if (!IsArmorItem(coh)) return 0;
            try
            {
                object c43 = _c8dGetDefMethod.Invoke(coh, null);
                if (c43 == null) return 0;
                double raw = (double)_eyaGetArmorPenaltyMethod.Invoke(c43, null);
                return (int)Math.Round(raw * 100.0);
            }
            catch
            {
                return 0;
            }
        }

        public object GetActiveWeapon(object efk)
        {
            if (efk == null || _efkGetCombatStatsMethod == null || _dcuGetActiveWeaponMethod == null) return null;
            object dcu = _efkGetCombatStatsMethod.Invoke(efk, null);
            return dcu != null ? _dcuGetActiveWeaponMethod.Invoke(dcu, null) : null;
        }

        public void SelectPrimaryWeapon(object efk)
        {
            if (efk == null || _efkGetCombatStatsMethod == null || _dcuSetActiveWeaponKeyMeth == null) return;
            object dcu = _efkGetCombatStatsMethod.Invoke(efk, null);
            if (dcu != null)
            {
                object primaryKey = Enum.ToObject(_weaponKeyEnumType, 0);
                _dcuSetActiveWeaponKeyMeth.Invoke(dcu, new[] { primaryKey });
            }
        }

        public Dictionary<string, object> CaptureEquipmentSlots(object efk)
        {
            var map = new Dictionary<string, object>();
            if (efk == null) return map;
            object acd = _efkGetEquipMethod.Invoke(efk, null);
            if (acd == null) return map;

            CaptureSlot(map, "head", _acdGetHeadSlotMethod.Invoke(acd, null));
            CaptureSlot(map, "armor", _acdGetArmorSlotMethod.Invoke(acd, null));
            CaptureSlot(map, "belt", _acdGetBeltSlotMethod.Invoke(acd, null));
            CaptureSlot(map, "boots", _acdGetBootsSlotMethod.Invoke(acd, null));
            CaptureSlot(map, "shield", _acdGetShieldSlotMethod.Invoke(acd, null));

            IDictionary weapons = _acdGetWeaponsDictMethod.Invoke(acd, null) as IDictionary;
            if (weapons != null)
            {
                object k0 = Enum.ToObject(_weaponKeyEnumType, 0);
                object k1 = Enum.ToObject(_weaponKeyEnumType, 1);
                if (weapons.Contains(k0)) CaptureSlot(map, "weapon0", weapons[k0]);
                if (weapons.Contains(k1)) CaptureSlot(map, "weapon1", weapons[k1]);
            }

            Array quickSlots = _acdGetQuickSlotsMethod.Invoke(acd, null) as Array;
            if (quickSlots != null)
            {
                for (int i = 0; i < quickSlots.Length; i++)
                {
                    CaptureSlot(map, "quick" + i.ToString(CultureInfo.InvariantCulture), quickSlots.GetValue(i));
                }
            }

            return map;
        }

        private void CaptureSlot(Dictionary<string, object> map, string key, object slot)
        {
            if (slot == null) return;
            object item = _slotGetItemMethod.Invoke(slot, null);
            if (item != null) map[key] = item;
        }

        public void ClearAllEquipmentAndInventory(object efk)
        {
            if (efk == null) return;
            object acd = _efkGetEquipMethod.Invoke(efk, null);
            if (acd != null)
            {
                SetSlotSafe(_acdGetHeadSlotMethod.Invoke(acd, null), null);
                SetSlotSafe(_acdGetArmorSlotMethod.Invoke(acd, null), null);
                SetSlotSafe(_acdGetBeltSlotMethod.Invoke(acd, null), null);
                SetSlotSafe(_acdGetBootsSlotMethod.Invoke(acd, null), null);
                SetSlotSafe(_acdGetShieldSlotMethod.Invoke(acd, null), null);

                IDictionary weapons = _acdGetWeaponsDictMethod.Invoke(acd, null) as IDictionary;
                if (weapons != null)
                {
                    object k0 = Enum.ToObject(_weaponKeyEnumType, 0);
                    object k1 = Enum.ToObject(_weaponKeyEnumType, 1);
                    if (weapons.Contains(k0)) SetSlotSafe(weapons[k0], null);
                    if (weapons.Contains(k1)) SetSlotSafe(weapons[k1], null);
                }

                Array quickSlots = _acdGetQuickSlotsMethod.Invoke(acd, null) as Array;
                if (quickSlots != null)
                {
                    for (int i = 0; i < quickSlots.Length; i++)
                    {
                        SetSlotSafe(quickSlots.GetValue(i), null);
                    }
                }
            }

            object inv = _efkGetInvMethod.Invoke(efk, null);
            if (inv != null)
            {
                _dcwClearMethod.Invoke(inv, null);
            }
        }

        public void ApplyEquipmentSlots(object efk, Dictionary<string, object> map)
        {
            if (efk == null || map == null) return;
            object acd = _efkGetEquipMethod.Invoke(efk, null);
            if (acd == null) return;

            object item;
            if (map.TryGetValue("head", out item)) SetSlotSafe(_acdGetHeadSlotMethod.Invoke(acd, null), item);
            if (map.TryGetValue("armor", out item)) SetSlotSafe(_acdGetArmorSlotMethod.Invoke(acd, null), item);
            if (map.TryGetValue("belt", out item)) SetSlotSafe(_acdGetBeltSlotMethod.Invoke(acd, null), item);
            if (map.TryGetValue("boots", out item)) SetSlotSafe(_acdGetBootsSlotMethod.Invoke(acd, null), item);
            if (map.TryGetValue("shield", out item)) SetSlotSafe(_acdGetShieldSlotMethod.Invoke(acd, null), item);

            IDictionary weapons = _acdGetWeaponsDictMethod.Invoke(acd, null) as IDictionary;
            if (weapons != null)
            {
                object k0 = Enum.ToObject(_weaponKeyEnumType, 0);
                object k1 = Enum.ToObject(_weaponKeyEnumType, 1);
                if (map.TryGetValue("weapon0", out item) && weapons.Contains(k0)) SetSlotSafe(weapons[k0], item);
                if (map.TryGetValue("weapon1", out item) && weapons.Contains(k1)) SetSlotSafe(weapons[k1], item);
            }

            Array quickSlots = _acdGetQuickSlotsMethod.Invoke(acd, null) as Array;
            if (quickSlots != null)
            {
                for (int i = 0; i < quickSlots.Length; i++)
                {
                    if (map.TryGetValue("quick" + i.ToString(CultureInfo.InvariantCulture), out item))
                    {
                        SetSlotSafe(quickSlots.GetValue(i), item);
                    }
                }
            }

            SelectPrimaryWeapon(efk);
        }

        private void SetSlotSafe(object slot, object coh)
        {
            if (slot == null) return;
            try
            {
                _slotSetItemMethod.Invoke(slot, new[] { coh });
            }
            catch (Exception ex)
            {
                _logger.Warn("Failed to assign equipment slot: " + ex.Message);
            }
        }

        /// <summary>
        /// Copies all inventory items from efk.m() into a fresh standalone dcw container suitable for save persistence.
        /// </summary>
        public object SnapshotInventory(object efk)
        {
            object snapshot = _dcwCtor.Invoke(null);
            if (efk == null) return snapshot;
            object inv = _efkGetInvMethod.Invoke(efk, null);
            if (inv == null) return snapshot;
            IList items = _dcwGetItemsMethod.Invoke(inv, null) as IList;
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] != null)
                    {
                        _dcwAddItemMethod.Invoke(snapshot, new object[] { items[i], false });
                    }
                }
            }
            return snapshot;
        }

        public void RestoreInventory(object efk, object savedDcw)
        {
            if (efk == null || savedDcw == null) return;
            object inv = _efkGetInvMethod.Invoke(efk, null);
            if (inv == null) return;
            _dcwClearMethod.Invoke(inv, null);
            IList items = _dcwGetItemsMethod.Invoke(savedDcw, null) as IList;
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] != null)
                    {
                        _dcwAddItemMethod.Invoke(inv, new object[] { items[i], false });
                    }
                }
            }
        }

        public bool HasDefaultHawkerSupplies(object weapon, object savedDcw)
        {
            if (!IsWeaponItem(weapon) || GetItemDisplayName(weapon) != "5mm Hawker" || savedDcw == null) return false;
            IList magazine = (IList)_getMagazineMethod.Invoke(weapon, null);
            if (magazine == null || magazine.Count != 20) return false;
            foreach (object round in magazine)
            {
                if (!_standard5mmAmmoType.Equals(round)) return false;
            }
            IList items = (IList)_dcwGetItemsMethod.Invoke(savedDcw, null);
            return items != null && items.Count == 1 && GetItemDisplayName(items[0]) == "5mm Standard Round"
                && (int)_cohGetCountMethod.Invoke(items[0], null) == 10;
        }

        public bool HasOriginalStarterSupplies(object savedDcw)
        {
            if (savedDcw == null) return false;
            IList items = (IList)_dcwGetItemsMethod.Invoke(savedDcw, null);
            if (items == null || items.Count != 2) return false;
            bool ammo = false, medicine = false;
            foreach (object item in items)
            {
                if (item == null) return false;
                int count = (int)_cohGetCountMethod.Invoke(item, null);
                if (count == 30 && GetItemDisplayName(item) == "9mm Standard Round") ammo = true;
                if (count == 2 && GetItemDisplayName(item) == "Health Hypo") medicine = true;
            }
            return ammo && medicine;
        }

        public void AddItemToInventory(object efk, object coh)
        {
            if (efk == null || coh == null) return;
            object inv = _efkGetInvMethod.Invoke(efk, null);
            if (inv != null)
            {
                _dcwAddItemMethod.Invoke(inv, new object[] { coh, true });
            }
        }

        public int MoveAllCompanionGearAndInventoryToList(object efk, IList targetList)
        {
            if (efk == null || targetList == null) return 0;
            int moved = 0;
            Dictionary<string, object> eq = CaptureEquipmentSlots(efk);
            foreach (object item in eq.Values)
            {
                if (item != null)
                {
                    targetList.Add(item);
                    moved++;
                }
            }
            object inv = _efkGetInvMethod.Invoke(efk, null);
            if (inv != null)
            {
                IList items = _dcwGetItemsMethod.Invoke(inv, null) as IList;
                if (items != null)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (items[i] != null)
                        {
                            targetList.Add(items[i]);
                            moved++;
                        }
                    }
                }
            }
            ClearAllEquipmentAndInventory(efk);
            return moved;
        }

        // =====================================================================
        // Feats / Perks
        // =====================================================================

        public void SyncCharacterFeats(object efk, IEnumerable<string> desiredFeatNames)
        {
            if (efk == null || desiredFeatNames == null) return;
            object an2 = _efkGetFeatsMethod.Invoke(efk, null);
            if (an2 == null) return;

            IDictionary allFeats = _ckFeatDictField.GetValue(null) as IDictionary;
            if (allFeats == null) return;

            var byNameOrKey = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry de in allFeats)
            {
                string key = de.Key as string;
                object ai8 = de.Value;
                if (ai8 == null) continue;
                Type featType = ai8.GetType();
                if (!string.IsNullOrEmpty(key) && !byNameOrKey.ContainsKey(key))
                {
                    byNameOrKey[key] = featType;
                }
                string displayName = _ai8GetNameMethod.Invoke(ai8, null) as string;
                if (!string.IsNullOrEmpty(displayName) && !byNameOrKey.ContainsKey(displayName))
                {
                    byNameOrKey[displayName] = featType;
                }
            }

            foreach (string rawName in desiredFeatNames)
            {
                if (string.IsNullOrEmpty(rawName)) continue;
                string trimmed = rawName.Trim();
                Type featType;
                if (!byNameOrKey.TryGetValue(trimmed, out featType))
                {
                    _logger.Warn("Unknown feat name/key in companion config: '" + trimmed + "'");
                    continue;
                }

                bool alreadyHas = (bool)_an2HasFeatMethod.Invoke(an2, new object[] { featType });
                if (!alreadyHas)
                {
                    _an2AddFeatMethod.Invoke(an2, new object[] { featType });
                }
            }
        }

        public List<string> GetCharacterFeatNames(object efk)
        {
            var result = new List<string>();
            if (efk == null) return result;
            object an2 = _efkGetFeatsMethod.Invoke(efk, null);
            if (an2 == null) return result;
            IEnumerable list = _an2GetListMethod.Invoke(an2, null) as IEnumerable;
            if (list == null) return result;

            foreach (object ctu in list)
            {
                if (ctu == null) continue;
                object ai8 = _ctuResolveMethod.Invoke(ctu, null);
                if (ai8 == null) continue;
                string name = _ai8GetNameMethod.Invoke(ai8, null) as string;
                if (!string.IsNullOrEmpty(name)) result.Add(name);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        // =====================================================================
        // Native Side-by-Side Equipment & Inventory UI (evh + ci3)
        // =====================================================================

        public bool IsPlayerInventoryOpen(object ui)
        {
            if (!HasEquipmentUiApi || ui == null) return false;
            object controller = _playerInventoryController.GetValue(ui);
            return controller != null && (bool)_inventoryIsOpenMethod.Invoke(controller, null);
        }

        public bool OpenPairedPlayerInventory(object ui)
        {
            if (!HasEquipmentUiApi || ui == null) return false;
            object controller = _playerInventoryController.GetValue(ui);
            if (controller == null) return false;
            if ((bool)_inventoryIsOpenMethod.Invoke(controller, null)) return true;

            // Like dka::amw, open the paired inventory even if the dialogue still disables
            // the HUD button. Keep the inventory sound since we have no second controller.
            try
            {
                _inventoryOpenMethod.Invoke(controller, new object[] { null, true, false });
                return (bool)_inventoryIsOpenMethod.Invoke(controller, null);
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to open the player's inventory alongside companion gear: " + ex);
                return false;
            }
        }

        public bool OpenCompanionEquipmentWindow(object companionEfk, string customTitlePrefix)
        {
            if (!HasEquipmentUiApi || companionEfk == null) return false;
            try
            {
                CloseCompanionEquipmentWindow();

                object dka = _getUiServiceMethod.Invoke(null, null);
                if (!_dkaGetRootUiMethod.DeclaringType.IsInstanceOfType(dka)) return false;

                object ci3 = _dkaGetRootUiMethod.Invoke(dka, null);
                if (ci3 == null) return false;

                _dkaCloseOverlaysMethod.Invoke(dka, null);
                if (!OpenPairedPlayerInventory(dka))
                {
                    _logger.Warn("Player inventory did not open; skipping the companion equipment window.");
                    return false;
                }

                object evh = _evhCtor.Invoke(new[] { companionEfk });
                if (evh == null) return false;

                // Position companion's evh cleanly on the left side (X=10, Y=150 or centered vertically)
                int yPos = 150;
                object rootSize = _euzGetSizeMethod.Invoke(ci3, null);
                object winSize = _euzGetSizeMethod.Invoke(evh, null);
                if (rootSize != null && winSize != null)
                {
                    int rootH = (int)_esjHeightField.GetValue(rootSize);
                    int winH = (int)_esjHeightField.GetValue(winSize);
                    if (yPos + winH > rootH)
                    {
                        yPos = Math.Max(10, (rootH - winH) / 2);
                    }
                }
                object pt = _pointCtor.Invoke(new object[] { 10, yPos });
                _euzSetPosMethod.Invoke(evh, new[] { pt });

                if (!(bool)_euzAddChildMethod.Invoke(ci3, new[] { evh })) return false;
                _activeCompanionWindow = evh;
                _activeCompanionWindowOwnerEfk = companionEfk;

                UpdateCompanionWindowTitle(evh, customTitlePrefix);
                return true;
            }
            catch (Exception ex)
            {
                _logger.Error("Failed to open companion equipment window: " + ex);
                _activeCompanionWindow = null;
                _activeCompanionWindowOwnerEfk = null;
                return false;
            }
        }

        public void CloseCompanionEquipmentWindow()
        {
            object win = _activeCompanionWindow;
            _activeCompanionWindow = null;
            _activeCompanionWindowOwnerEfk = null;
            if (win == null) return;
            try
            {
                _ammCloseMethod.Invoke(win, null);
            }
            catch
            {
                try
                {
                    object parent = _euzGetParentMethod.Invoke(win, null);
                    if (parent != null) _euzRemoveChildMethod.Invoke(parent, new[] { win });
                }
                catch { }
            }
        }

        public bool IsCompanionEquipmentWindow(object evhInstance)
        {
            return evhInstance != null && ReferenceEquals(evhInstance, _activeCompanionWindow);
        }

        public void UpdateCompanionWindowTitle(object evhInstance, string titlePrefix)
        {
            if (evhInstance == null || _evhOwnerCharField == null) return;
            try
            {
                object efk = _evhOwnerCharField.GetValue(evhInstance);
                if (efk == null) return;
                double curWeight = _efkCurrentWeightField != null ? (double)_efkCurrentWeightField.GetValue(efk) : 0.0;
                int maxWeight = _efkGetMaxWeightMethod != null ? (int)_efkGetMaxWeightMethod.Invoke(efk, null) : 0;
                string title = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} - {1:0.#}/{2}",
                    string.IsNullOrEmpty(titlePrefix) ? "Companion Gear" : titlePrefix,
                    curWeight,
                    maxWeight);
                _euzSetTitleMethod.Invoke(evhInstance, new object[] { title });
            }
            catch { }
        }

        /// <summary>
        /// Walks the UI parent chain of a drag/drop slot (ebk) to check if it belongs to the active
        /// companion's evh window, and classifies which gear/inventory slot it represents.
        /// </summary>
        public CompanionGearSlotKind ClassifySlotInCompanionWindow(object ebkSlot)
        {
            if (ebkSlot == null || _activeCompanionWindow == null || _euzGetParentMethod == null)
            {
                return CompanionGearSlotKind.None;
            }

            try
            {
                object cur = ebkSlot;
                bool insideCompanionWindow = false;
                for (int depth = 0; depth < 16 && cur != null; depth++)
                {
                    if (ReferenceEquals(cur, _activeCompanionWindow))
                    {
                        insideCompanionWindow = true;
                        break;
                    }
                    cur = _euzGetParentMethod.Invoke(cur, null);
                }

                if (!insideCompanionWindow) return CompanionGearSlotKind.None;

                string tag = _euzGetTagMethod != null ? (_euzGetTagMethod.Invoke(ebkSlot, null) as string) : null;
                if (string.Equals(tag, "weaponSlot", StringComparison.Ordinal)) return CompanionGearSlotKind.Weapon;
                if (string.Equals(tag, "armorSuitSlot", StringComparison.Ordinal)) return CompanionGearSlotKind.Armor;
                if (string.Equals(tag, "quickSlot", StringComparison.Ordinal)) return CompanionGearSlotKind.QuickSlot;

                // Check generic ItemSlot<T> type on PlayerGearItemSlotControl<T>
                Type slotCtrlType = ebkSlot.GetType();
                if (slotCtrlType.IsGenericType)
                {
                    Type[] gargs = slotCtrlType.GetGenericArguments();
                    if (gargs.Length == 1)
                    {
                        Type t = gargs[0];
                        if (t == _cd1Type) return CompanionGearSlotKind.Weapon;
                        if (t == _c8dType) return CompanionGearSlotKind.Armor;
                        if (t == _k7Type) return CompanionGearSlotKind.Headgear;
                        if (t == _cjhType) return CompanionGearSlotKind.Belt;
                        if (t == _a12Type) return CompanionGearSlotKind.Boots;
                        if (t == _cgdType) return CompanionGearSlotKind.Shield;
                    }
                }

                return CompanionGearSlotKind.Inventory;
            }
            catch
            {
                return CompanionGearSlotKind.None;
            }
        }
    }
}
