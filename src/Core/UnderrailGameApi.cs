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
    /// Underrail's internal faction relation enum (obfuscated type `h`).
    /// </summary>
    public enum FactionRelation
    {
        Hostile = 0,
        Unfriendly = 1,
        Neutral = 2,
        Friendly = 3,
        Allied = 4
    }

    /// <summary>
    /// Centralized reflection bridge to Underrail's obfuscated .NET types and methods.
    /// Keeps obfuscated metadata names/tokens isolated in one place for all modules.
    /// </summary>
    public sealed class UnderrailGameApi
    {
        public const long VanillaIgnorePlayerFriendlyFireFlag = 524288L;

        public Assembly GameAssembly { get; private set; }
        public Module GameModule { get; private set; }
        public bool IsInitialized { get; private set; }
        public string PlayerFactionId { get; private set; }
        public UnderrailCompanionApi Companion { get; private set; }
        public UnderrailXpApi Xp { get; private set; }
        public UnderrailAiApi Ai { get; private set; }
        public UnderrailHumanCompanionApi HumanCompanion { get; private set; }

        // Hook targets exposed to modules
        public MethodInfo RegisterHostilityMethod { get; private set; }  // awq::a(amc, amc, bool, bool, object, bool, bool, bool, bool)
        public MethodInfo StartCombatMethod { get; private set; }        // crp::ahn(amc, bool)
        public MethodInfo EndCombatMethod { get; private set; }          // crp::ahr()
        public MethodInfo CharacterDieMethod { get; private set; }       // efk::a(cwt, cru, bool)

        // Reflected helpers
        private MethodInfo _getGameServiceMethod;   // bpo::GetService<cnk>()
        private MethodInfo _getCombatServiceMethod; // bpo::GetService<d02>()
        private MethodInfo _getWorldStateMethod;    // cnk::aqu() -> cyt
        private MethodInfo _getFactionMgrMethod;    // cyt::ac() -> oj
        private MethodInfo _isInCombatMethod;       // d02::ahg() -> bool

        private MethodInfo _amcGetCharMethod;       // amc::aa() -> efk
        private MethodInfo _amcBreakStealthMethod;  // amc::u()
        private MethodInfo _efkGetNameMethod;       // efk::get_Name()
        private MethodInfo _efkGetGuidMethod;       // efk::be()
        private MethodInfo _efkGetFactionMethod;    // efk::bm()
        private MethodInfo _efkGetCharIdMethod;     // efk::ab()
        private MethodInfo _efkIsDeadMethod;        // efk::p()
        private MethodInfo _efkIsPassiveMethod;     // efk::bb()
        private MethodInfo _efkGetRelationMethod;   // efk::a(oj, string) -> h
        private MethodInfo _efkHasFlagMethod;       // efk::c(d8o) -> bool
        private MethodInfo _efkBecomeHostileMethod; // efk::a(oj, string, string, object, bool)
        private Type _charFlagEnumType;             // d8o

        private FieldInfo _attackAttackerField;     // cwt::i (ap9)
        private FieldInfo _attackerFactionField;    // ap9::b (string)

        // Combat log posting
        private ConstructorInfo _combatLogCtor;     // vr::.ctor(ap9, ap9, string, Color?, coh)
        private MethodInfo _postEventMethod;        // a7v::a(dli)
        private Type _xnaColorType;
        private ConstructorInfo _xnaColorRgbCtor;
        private bool _xnaColorCtorUsesInt;

        // Overhead NPC speech / bark API
        private MethodInfo _amcGetEntityMethod;     // Aspect<c5x>::a8() -> c5x
        private FieldInfo _entitySpeechAccessorFld; // c5x::u (QuickAspectAccessor<c0s>)
        private FieldInfo _speechAccessorValueFld;  // QuickAspectAccessor<c0s>::b -> c0s
        private MethodInfo _speechSpeakMethod;      // c0s::a(string, bool, Color?, Color?)
        private MethodInfo _speechBusyMethod;       // c0s::h() -> speaking or queued

        private readonly ModLogger _logger;

        public UnderrailGameApi(Assembly gameAssembly, ModLogger logger)
        {
            GameAssembly = gameAssembly;
            GameModule = gameAssembly.ManifestModule;
            _logger = logger;
            PlayerFactionId = "player";

            ResolveSymbols();
            Companion = new UnderrailCompanionApi(gameAssembly, logger.CreateScoped("CompanionApi"));
            Xp = new UnderrailXpApi(gameAssembly, logger.CreateScoped("XpApi"));
            Ai = new UnderrailAiApi(this, gameAssembly, logger.CreateScoped("AiApi"));
            HumanCompanion = new UnderrailHumanCompanionApi(this, gameAssembly, logger.CreateScoped("HumanCompanionApi"));
        }

        private void ResolveSymbols()
        {
            try
            {
                const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

                Type bpoType = ResolveType("bpo");
                Type cnkType = ResolveType("cnk");
                Type cytType = ResolveType("cyt");
                Type ojType = ResolveType("oj");
                Type d02Type = ResolveType("d02");
                Type crpType = ResolveType("crp");
                Type amcType = ResolveType("amc");
                Type efkType = ResolveType("efk");
                Type awqType = ResolveType("awq");
                Type cwtType = ResolveType("cwt");
                Type cruType = ResolveType("cru");
                Type ap9Type = ResolveType("ap9");
                Type aspType = ResolveType("asp");
                Type d8oType = ResolveType("d8o");
                Type vrType = ResolveType("vr");
                Type a7vType = ResolveType("a7v");
                Type dliType = ResolveType("dli");

                _charFlagEnumType = d8oType;

                // Player faction string constant (asp::a = "player")
                if (aspType != null)
                {
                    FieldInfo playerFld = aspType.GetField("a", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (playerFld != null && playerFld.FieldType == typeof(string))
                    {
                        string val = playerFld.GetValue(null) as string;
                        if (!string.IsNullOrEmpty(val))
                        {
                            PlayerFactionId = val;
                        }
                    }
                }

                // Service locator bpo::GetService<T>()
                MethodInfo genericGetService = null;
                foreach (MethodInfo mi in bpoType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name == "GetService" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 0)
                    {
                        genericGetService = mi;
                        break;
                    }
                }
                if (genericGetService == null) throw new MissingMethodException("bpo::GetService<T>()");

                _getGameServiceMethod = genericGetService.MakeGenericMethod(cnkType);
                _getCombatServiceMethod = genericGetService.MakeGenericMethod(d02Type);
                _getWorldStateMethod = cnkType.GetMethod("aqu", Any, null, Type.EmptyTypes, null);
                _getFactionMgrMethod = cytType.GetMethod("ac", Any, null, Type.EmptyTypes, null);
                _isInCombatMethod = d02Type.GetMethod("ahg", Any, null, Type.EmptyTypes, null);

                // Character aspect & character data
                _amcGetCharMethod = amcType.GetMethod("aa", Any, null, Type.EmptyTypes, null);
                _amcBreakStealthMethod = amcType.GetMethod("u", Any, null, Type.EmptyTypes, null);
                _efkGetNameMethod = efkType.GetMethod("get_Name", Any, null, Type.EmptyTypes, null);
                _efkGetGuidMethod = efkType.GetMethod("be", Any, null, Type.EmptyTypes, null);
                _efkGetFactionMethod = efkType.GetMethod("bm", Any, null, Type.EmptyTypes, null);
                _efkGetCharIdMethod = efkType.GetMethod("ab", Any, null, Type.EmptyTypes, null);
                _efkIsDeadMethod = efkType.GetMethod("p", Any, null, Type.EmptyTypes, null);
                _efkIsPassiveMethod = efkType.GetMethod("bb", Any, null, Type.EmptyTypes, null);
                _efkGetRelationMethod = efkType.GetMethod("a", Any, null, new[] { ojType, typeof(string) }, null);
                _efkHasFlagMethod = efkType.GetMethod("c", Any, null, new[] { d8oType }, null);
                _efkBecomeHostileMethod = efkType.GetMethod("a", Any, null, new[] { ojType, typeof(string), typeof(string), typeof(object), typeof(bool) }, null);

                // Hook target methods
                RegisterHostilityMethod = awqType.GetMethod("a", Any, null, new[]
                {
                    amcType, amcType,
                    typeof(bool), typeof(bool),
                    typeof(object),
                    typeof(bool), typeof(bool), typeof(bool), typeof(bool)
                }, null);

                StartCombatMethod = crpType.GetMethod("ahn", Any, null, new[] { amcType, typeof(bool) }, null);
                EndCombatMethod = crpType.GetMethod("ahr", Any, null, Type.EmptyTypes, null);
                CharacterDieMethod = efkType.GetMethod("a", Any, null, new[] { cwtType, cruType, typeof(bool) }, null);

                // Attack / killer fields
                _attackAttackerField = cwtType.GetField("i", Any);
                _attackerFactionField = ap9Type.GetField("b", Any);

                // In-game combat log (optional — never fail initialization if UI signature differs)
                ResolveCombatLog(vrType, a7vType, dliType, Any);

                // Overhead NPC speech / barks (optional — never fail initialization if signature differs)
                ResolveOverheadSpeech(amcType, Any);

                ValidateRequired("RegisterHostilityMethod", RegisterHostilityMethod);
                ValidateRequired("StartCombatMethod", StartCombatMethod);
                ValidateRequired("EndCombatMethod", EndCombatMethod);
                ValidateRequired("CharacterDieMethod", CharacterDieMethod);
                ValidateRequired("_amcGetCharMethod", _amcGetCharMethod);
                ValidateRequired("_efkGetRelationMethod", _efkGetRelationMethod);

                IsInitialized = true;
                _logger.Info("UnderrailGameApi initialized successfully. PlayerFactionId='" + PlayerFactionId + "'.");
            }
            catch (Exception ex)
            {
                IsInitialized = false;
                _logger.Error("Failed to resolve symbols from underrail.exe (game version/obfuscation may have changed).", ex);
            }
        }

        private void ResolveCombatLog(Type vrType, Type a7vType, Type dliType, BindingFlags any)
        {
            if (vrType == null || a7vType == null || dliType == null) return;
            try
            {
                foreach (ConstructorInfo ci in vrType.GetConstructors(any))
                {
                    ParameterInfo[] ps = ci.GetParameters();
                    if (ps.Length == 5 && ps[2].ParameterType == typeof(string))
                    {
                        _combatLogCtor = ci;
                        _xnaColorType = Nullable.GetUnderlyingType(ps[3].ParameterType);
                        if (_xnaColorType != null)
                        {
                            _xnaColorRgbCtor = _xnaColorType.GetConstructor(new[] { typeof(int), typeof(int), typeof(int) });
                            if (_xnaColorRgbCtor != null)
                            {
                                _xnaColorCtorUsesInt = true;
                            }
                            else
                            {
                                _xnaColorRgbCtor = _xnaColorType.GetConstructor(new[] { typeof(byte), typeof(byte), typeof(byte) });
                                _xnaColorCtorUsesInt = false;
                            }
                        }
                        break;
                    }
                }
                _postEventMethod = a7vType.GetMethod("a", any, null, new[] { dliType }, null);
            }
            catch (Exception ex)
            {
                _logger.Warn("In-game combat log unavailable: " + ex.Message);
            }
        }

        private void ResolveOverheadSpeech(Type amcType, BindingFlags any)
        {
            try
            {
                Type c5xType = GameAssembly.GetType("c5x", false);
                Type c0sType = GameAssembly.GetType("c0s", false);
                if (amcType == null || c5xType == null || c0sType == null) return;

                _amcGetEntityMethod = amcType.GetMethod("a8", any | BindingFlags.FlattenHierarchy, null, Type.EmptyTypes, null);
                _entitySpeechAccessorFld = c5xType.GetField("u", any);
                if (_entitySpeechAccessorFld != null)
                {
                    _speechAccessorValueFld = _entitySpeechAccessorFld.FieldType.GetField("b", any);
                }

                _speechBusyMethod = c0sType.GetMethod("h", any, null, Type.EmptyTypes, null);
                foreach (MethodInfo mi in c0sType.GetMethods(any))
                {
                    if (mi.Name != "a") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length == 4 &&
                        ps[0].ParameterType == typeof(string) &&
                        ps[1].ParameterType == typeof(bool))
                    {
                        _speechSpeakMethod = mi;
                        break;
                    }
                }

                if (_amcGetEntityMethod != null &&
                    _entitySpeechAccessorFld != null &&
                    _speechAccessorValueFld != null &&
                    _speechSpeakMethod != null)
                {
                    _logger.Info("Overhead NPC speech API resolved successfully.");
                }
                else
                {
                    _logger.Warn("Overhead NPC speech API partially unavailable; NPC barks will be skipped.");
                }
            }
            catch (Exception ex)
            {
                _logger.Warn("Overhead NPC speech API unavailable: " + ex.Message);
            }
        }

        private Type ResolveType(string name)
        {
            Type t = GameAssembly.GetType(name, false);
            if (t == null) throw new TypeLoadException("Type not found in underrail.exe: " + name);
            return t;
        }

        private static void ValidateRequired(string label, object value)
        {
            if (value == null) throw new MissingMemberException("Required symbol not found: " + label);
        }

        public bool IsInCombat()
        {
            try
            {
                object combatMgr = _getCombatServiceMethod.Invoke(null, null);
                if (combatMgr == null) return false;
                return (bool)_isInCombatMethod.Invoke(combatMgr, null);
            }
            catch
            {
                return false;
            }
        }

        public object GetFactionManager()
        {
            try
            {
                object gameSvc = _getGameServiceMethod.Invoke(null, null);
                if (gameSvc == null) return null;
                object worldState = _getWorldStateMethod.Invoke(gameSvc, null);
                if (worldState == null) return null;
                return _getFactionMgrMethod.Invoke(worldState, null);
            }
            catch
            {
                return null;
            }
        }

        public object GetCharacterFromAspect(object amc)
        {
            if (amc == null) return null;
            return _amcGetCharMethod.Invoke(amc, null);
        }

        public void BreakStealth(object amc)
        {
            if (amc == null || _amcBreakStealthMethod == null) return;
            _amcBreakStealthMethod.Invoke(amc, null);
        }

        public string GetCharacterName(object efk)
        {
            if (efk == null || _efkGetNameMethod == null) return "Ally";
            string name = _efkGetNameMethod.Invoke(efk, null) as string;
            return string.IsNullOrEmpty(name) ? "Ally" : name;
        }

        public Guid GetCharacterGuid(object efk)
        {
            if (efk == null || _efkGetGuidMethod == null) return Guid.Empty;
            return (Guid)_efkGetGuidMethod.Invoke(efk, null);
        }

        public string GetCharacterFactionId(object efk)
        {
            if (efk == null || _efkGetFactionMethod == null) return null;
            return _efkGetFactionMethod.Invoke(efk, null) as string;
        }

        public string GetCharacterId(object efk)
        {
            if (efk == null || _efkGetCharIdMethod == null) return null;
            return _efkGetCharIdMethod.Invoke(efk, null) as string;
        }

        public bool IsCharacterDead(object efk)
        {
            if (efk == null || _efkIsDeadMethod == null) return false;
            return (bool)_efkIsDeadMethod.Invoke(efk, null);
        }

        public bool IsCharacterPassive(object efk)
        {
            if (efk == null || _efkIsPassiveMethod == null) return false;
            return (bool)_efkIsPassiveMethod.Invoke(efk, null);
        }

        public bool HasCharacterFlag(object efk, long flagBits)
        {
            if (efk == null || _efkHasFlagMethod == null || _charFlagEnumType == null) return false;
            object enumVal = Enum.ToObject(_charFlagEnumType, flagBits);
            return (bool)_efkHasFlagMethod.Invoke(efk, new[] { enumVal });
        }

        public FactionRelation GetRelationToFaction(object efk, string targetFactionId)
        {
            if (efk == null || string.IsNullOrEmpty(targetFactionId)) return FactionRelation.Neutral;
            object factionMgr = GetFactionManager();
            object raw = _efkGetRelationMethod.Invoke(efk, new object[] { factionMgr, targetFactionId });
            return (FactionRelation)Convert.ToInt32(raw);
        }

        public string GetAttackerFactionFromAttackData(object cwt)
        {
            if (cwt == null || _attackAttackerField == null || _attackerFactionField == null) return null;
            object ap9 = _attackAttackerField.GetValue(cwt);
            if (ap9 == null) return null;
            return _attackerFactionField.GetValue(ap9) as string;
        }

        public void ForceCharacterHostileToPlayer(object efk)
        {
            if (efk == null || _efkBecomeHostileMethod == null) return;
            object factionMgr = GetFactionManager();
            _efkBecomeHostileMethod.Invoke(efk, new object[] { factionMgr, PlayerFactionId, null, null, true });
        }

        public bool SpeakOverhead(object amc, string text, bool interruptCurrent = true)
        {
            if (amc == null || string.IsNullOrEmpty(text)) return false;
            if (_amcGetEntityMethod == null ||
                _entitySpeechAccessorFld == null ||
                _speechAccessorValueFld == null ||
                _speechSpeakMethod == null)
            {
                return false;
            }

            try
            {
                object entity = _amcGetEntityMethod.Invoke(amc, null);
                if (entity == null) return false;

                object accessor = _entitySpeechAccessorFld.GetValue(entity);
                if (accessor == null) return false;

                object speechAspect = _speechAccessorValueFld.GetValue(accessor);
                if (speechAspect == null) return false;

                // The native non-interrupting call still queues a line when it returns false.
                // Skip busy speakers so delayed combat callouts cannot accumulate.
                if (!interruptCurrent && _speechBusyMethod != null &&
                    (bool)_speechBusyMethod.Invoke(speechAspect, null)) return false;
                object result = _speechSpeakMethod.Invoke(speechAspect, new object[] { text, interruptCurrent, null, null });
                return result is bool && (bool)result;
            }
            catch (Exception ex)
            {
                _logger.Warn("Failed to display overhead NPC bark: " + ex.Message);
                return false;
            }
        }

        public void PostCombatLog(string message, byte r, byte g, byte b)
        {
            if (string.IsNullOrEmpty(message) || _combatLogCtor == null || _postEventMethod == null) return;
            try
            {
                object colorObj = null;
                if (_xnaColorRgbCtor != null)
                {
                    colorObj = _xnaColorCtorUsesInt
                        ? _xnaColorRgbCtor.Invoke(new object[] { (int)r, (int)g, (int)b })
                        : _xnaColorRgbCtor.Invoke(new object[] { r, g, b });
                }
                object evt = _combatLogCtor.Invoke(new object[] { null, null, message, colorObj, null });
                _postEventMethod.Invoke(null, new[] { evt });
            }
            catch (Exception ex)
            {
                _logger.Warn("Failed to post message to in-game combat log: " + ex.Message);
            }
        }
    }
}
