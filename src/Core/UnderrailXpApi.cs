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
using System.Reflection;

namespace UnderrailModFramework
{
    /// <summary>
    /// Reflection bridge for Underrail's damage application (nw::a), kill XP evaluation (amc::a),
    /// Classic/Oddity XP system checks, and native experience awarding (amc::a(int, string)).
    /// </summary>
    public sealed class UnderrailXpApi
    {
        public bool IsInitialized { get; private set; }

        // Harmony hook target methods
        public MethodInfo TakeDamageMethod { get; private set; }      // nw::a(cwt)
        public MethodInfo AspectDeathMethod { get; private set; }     // amc::a(cwt, bool)
        public MethodInfo AwardExperienceMethod { get; private set; } // amc::a(int, string)

        private Type _e3qType;

        // World / player lookup
        private MethodInfo _getGameServiceMethod;      // bpo::GetService<cnk>()
        private MethodInfo _getWorldStateMethod;       // cnk::aqu() -> cyt
        private MethodInfo _worldGetPlayerCharMethod;  // cyt::v() -> au2 (inherits e3q : efk)
        private MethodInfo _playerCharGetEntityMethod; // au2::b() -> b0b
        private MethodInfo _entityGetAspectAmcMethod;  // b0b::GetAspect<amc>()
        private MethodInfo _e3qGetExpSystemMethod;     // e3q::e() -> ExperienceSystem (0 = Classic, 1 = Oddity)

        // Combat stats / HP
        private MethodInfo _dzzGetCharMethod;          // dzz::a1() -> efk
        private FieldInfo _nwHealthVarField;           // nw::m (IBoundVariable<float>)
        private MethodInfo _bvGetMaxMethod;            // IBoundVariable<float>::zm()
        private MethodInfo _bvGetCurMethod;            // IBoundVariable<float>::zo()
        private MethodInfo _efkGetCombatStatsMethod;   // efk::a6() -> nw
        private MethodInfo _efkGetGuidMethod;          // efk::be() -> Guid
        private MethodInfo _efkGetLevelMethod;         // efk::q() -> int

        // Attack source (cwt -> ap9)
        private FieldInfo _cwtAttackerField;           // cwt::i (ap9)
        private FieldInfo _ap9GuidField;               // ap9::d (Guid)
        private FieldInfo _ap9FactionField;            // ap9::b (string)
        private FieldInfo _ap9DoppelgangerField;       // ap9::j (bool)

        // Native kill XP formula (mirrors amc::a(cwt, bool) IL_023F..02B5)
        private MethodInfo _amcGetCharMethod;          // amc::aa() -> efk
        private MethodInfo _amcGetCustomXpMethod;      // amc::ap() -> int?
        private MethodInfo _amcGetXpMultMethod;        // amc::ak() -> float
        private MethodInfo _c2hGetBaseXpMethod;        // c2h::e(efk) -> int
        private MethodInfo _c2hGetPlayerXpCapMethod;   // c2h::b(e3q) -> int
        private MethodInfo _c2hScaleXpMethod;          // c2h::a(int, double, double) -> int
        private FieldInfo _aiyMaxXpLevelField;         // aiy::bf (static int)

        private readonly Assembly _gameAsm;
        private readonly ModLogger _logger;

        public UnderrailXpApi(Assembly gameAsm, ModLogger logger)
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
                Type cytType = ReqType("cyt");
                Type au2Type = ReqType("au2");
                _e3qType = ReqType("e3q");
                Type b0bType = ReqType("b0b");
                Type amcType = ReqType("amc");
                Type efkType = ReqType("efk");
                Type dzzType = ReqType("dzz");
                Type nwType = ReqType("nw");
                Type cwtType = ReqType("cwt");
                Type ap9Type = ReqType("ap9");
                Type c2hType = ReqType("c2h");
                Type aiyType = ReqType("aiy");

                // Hook targets
                TakeDamageMethod = nwType.GetMethod("a", Any, null, new[] { cwtType }, null);
                AspectDeathMethod = amcType.GetMethod("a", Any, null, new[] { cwtType, typeof(bool) }, null);
                AwardExperienceMethod = amcType.GetMethod("a", Any, null, new[] { typeof(int), typeof(string) }, null);

                // World / player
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
                _getWorldStateMethod = cnkType.GetMethod("aqu", Any, null, Type.EmptyTypes, null);
                _worldGetPlayerCharMethod = cytType.GetMethod("v", Any, null, Type.EmptyTypes, null);
                _playerCharGetEntityMethod = au2Type.GetMethod("b", Any, null, Type.EmptyTypes, null);
                _e3qGetExpSystemMethod = _e3qType.GetMethod("e", Any, null, Type.EmptyTypes, null);

                foreach (MethodInfo mi in b0bType.GetMethods(Any))
                {
                    if (mi.Name == "GetAspect" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 0)
                    {
                        _entityGetAspectAmcMethod = mi.MakeGenericMethod(amcType);
                        break;
                    }
                }

                // Combat stats & HP
                _dzzGetCharMethod = dzzType.GetMethod("a1", AnyFlat, null, Type.EmptyTypes, null);
                _nwHealthVarField = nwType.GetField("m", Any);
                Type bvType = _nwHealthVarField.FieldType;
                _bvGetMaxMethod = bvType.GetMethod("zm", Any, null, Type.EmptyTypes, null);
                _bvGetCurMethod = bvType.GetMethod("zo", Any, null, Type.EmptyTypes, null);
                _efkGetCombatStatsMethod = efkType.GetMethod("a6", Any, null, Type.EmptyTypes, null);
                _efkGetGuidMethod = efkType.GetMethod("be", Any, null, Type.EmptyTypes, null);
                _efkGetLevelMethod = efkType.GetMethod("q", Any, null, Type.EmptyTypes, null);

                // Attack source
                _cwtAttackerField = cwtType.GetField("i", Any);
                _ap9GuidField = ap9Type.GetField("d", Any);
                _ap9FactionField = ap9Type.GetField("b", Any);
                _ap9DoppelgangerField = ap9Type.GetField("j", Any);

                // Native kill XP formula
                _amcGetCharMethod = amcType.GetMethod("aa", Any, null, Type.EmptyTypes, null);
                _amcGetCustomXpMethod = amcType.GetMethod("ap", Any, null, Type.EmptyTypes, null);
                _amcGetXpMultMethod = amcType.GetMethod("ak", Any, null, Type.EmptyTypes, null);
                _c2hGetBaseXpMethod = c2hType.GetMethod("e", Any, null, new[] { efkType }, null);
                _c2hGetPlayerXpCapMethod = c2hType.GetMethod("b", Any, null, new[] { _e3qType }, null);
                _c2hScaleXpMethod = c2hType.GetMethod("a", Any, null, new[] { typeof(int), typeof(double), typeof(double) }, null);
                _aiyMaxXpLevelField = aiyType.GetField("bf", Any);

                Require("TakeDamageMethod", TakeDamageMethod);
                Require("AspectDeathMethod", AspectDeathMethod);
                Require("AwardExperienceMethod", AwardExperienceMethod);
                Require("_dzzGetCharMethod", _dzzGetCharMethod);
                Require("_c2hGetBaseXpMethod", _c2hGetBaseXpMethod);
                Require("_c2hScaleXpMethod", _c2hScaleXpMethod);

                IsInitialized = true;
                _logger.Info("UnderrailXpApi initialized successfully.");
            }
            catch (Exception ex)
            {
                IsInitialized = false;
                _logger.Error("Failed to initialize UnderrailXpApi.", ex);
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
            if (val == null) throw new MissingMemberException("Required XP API symbol not found: " + name);
        }

        public object GetPlayerCharacter()
        {
            object svc = _getGameServiceMethod.Invoke(null, null);
            if (svc == null) return null;
            object world = _getWorldStateMethod.Invoke(svc, null);
            return world != null ? _worldGetPlayerCharMethod.Invoke(world, null) : null;
        }

        public object GetPlayerAspect()
        {
            object playerChar = GetPlayerCharacter();
            if (playerChar == null) return null;
            object playerEntity = _playerCharGetEntityMethod.Invoke(playerChar, null);
            return playerEntity != null ? _entityGetAspectAmcMethod.Invoke(playerEntity, null) : null;
        }

        public Guid GetPlayerCharacterGuid()
        {
            object playerChar = GetPlayerCharacter();
            return playerChar != null ? (Guid)_efkGetGuidMethod.Invoke(playerChar, null) : Guid.Empty;
        }

        public bool IsPlayerCharacter(object efk)
        {
            return efk != null && _e3qType.IsInstanceOfType(efk);
        }

        public bool IsClassicExperienceSystem()
        {
            object playerChar = GetPlayerCharacter();
            if (playerChar == null) return false;
            object expSys = _e3qGetExpSystemMethod.Invoke(playerChar, null);
            return expSys != null && Convert.ToInt32(expSys) == 0;
        }

        public object GetCharacterFromCombatStats(object nw)
        {
            return nw != null ? _dzzGetCharMethod.Invoke(nw, null) : null;
        }

        public void GetHealthFromCombatStats(object nw, out float curHp, out float maxHp)
        {
            curHp = 0f;
            maxHp = 0f;
            if (nw == null) return;
            object bv = _nwHealthVarField.GetValue(nw);
            if (bv == null) return;
            curHp = (float)_bvGetCurMethod.Invoke(bv, null);
            maxHp = (float)_bvGetMaxMethod.Invoke(bv, null);
        }

        public float GetCharacterMaxHp(object efk)
        {
            if (efk == null) return 0f;
            object nw = _efkGetCombatStatsMethod.Invoke(efk, null);
            float curHp, maxHp;
            GetHealthFromCombatStats(nw, out curHp, out maxHp);
            return maxHp;
        }

        public bool ReadAttackSource(object cwt, out Guid attackerGuid, out string attackerFaction, out bool isPlayerDoppelganger)
        {
            attackerGuid = Guid.Empty;
            attackerFaction = null;
            isPlayerDoppelganger = false;
            if (cwt == null) return false;

            object ap9 = _cwtAttackerField.GetValue(cwt);
            if (ap9 == null) return false;

            attackerGuid = (Guid)_ap9GuidField.GetValue(ap9);
            attackerFaction = _ap9FactionField.GetValue(ap9) as string;
            isPlayerDoppelganger = (bool)_ap9DoppelgangerField.GetValue(ap9);
            return true;
        }

        /// <summary>
        /// Computes Underrail's exact native Classic-mode kill XP for the given victim character aspect (amc).
        /// </summary>
        public int CalculateNativeKillXp(object victimAmc)
        {
            if (victimAmc == null || !IsClassicExperienceSystem()) return 0;

            object playerChar = GetPlayerCharacter();
            if (playerChar == null) return 0;

            object victimEfk = _amcGetCharMethod.Invoke(victimAmc, null);
            if (victimEfk == null || IsPlayerCharacter(victimEfk)) return 0;

            int? customXp = _amcGetCustomXpMethod.Invoke(victimAmc, null) as int?;
            int baseXp = customXp.HasValue
                ? customXp.Value
                : (int)_c2hGetBaseXpMethod.Invoke(null, new object[] { victimEfk });

            float xpMult = (float)_amcGetXpMultMethod.Invoke(victimAmc, null);
            int scaledBase = Convert.ToInt32((float)baseXp * xpMult);
            if (scaledBase <= 0) return 0;

            int maxCap = (int)_aiyMaxXpLevelField.GetValue(null);
            int playerCap = (int)_c2hGetPlayerXpCapMethod.Invoke(null, new object[] { playerChar });
            int effectiveCap = Math.Min(maxCap, playerCap);
            int victimLevel = (int)_efkGetLevelMethod.Invoke(victimEfk, null);

            int finalXp = (int)_c2hScaleXpMethod.Invoke(null, new object[] { scaledBase, (double)victimLevel, (double)effectiveCap });
            return finalXp > 0 ? finalXp : 0;
        }

        /// <summary>
        /// Awards XP using Underrail's native amc::a(int, string), which applies Intelligence bonus,
        /// posts the native XP combat log entry, and triggers Level Up VFX/SFX when crossing a level threshold.
        /// </summary>
        public bool AwardPlayerExperience(int xp, string reason = null)
        {
            if (xp <= 0) return false;
            object playerAmc = GetPlayerAspect();
            if (playerAmc == null) return false;
            AwardExperienceMethod.Invoke(playerAmc, new object[] { xp, reason });
            return true;
        }
    }
}
