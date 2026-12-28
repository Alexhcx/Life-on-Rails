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
using System.Runtime.Serialization;

namespace AdvancedTatics
{
    [DataContract]
    public sealed class TacticsConfig
    {
        [DataMember(Order = 1)] public bool Enabled = true;
        [DataMember(Order = 2)] public bool EnableAbilityDistribution = true;
        [DataMember(Order = 3)] public MinimumAbilities MinimumAbilitiesByLevel = new MinimumAbilities();
        [DataMember(Order = 4)] public int RapidFireMaxDistance = 6;
        [DataMember(Order = 5)] public bool LogRapidFireDecisions;
        [DataMember(Order = 6)] public bool EnableCombos = true;
        [DataMember(Order = 7)] public bool LogComboDecisions;
        [DataMember(Order = 8)] public string LogTacticalDecisions = "Essential";
        [DataMember(Order = 9)] public bool EnableCombatBarks = true;
        [DataMember(Order = 10)] public int CombatBarkChancePercent = 35;
        [DataMember(Order = 11)] public int CombatBarkCooldownTurns = 2;

        [OnDeserializing]
        private void Defaults(StreamingContext context)
        {
            Enabled = EnableAbilityDistribution = EnableCombos = true;
            RapidFireMaxDistance = 6;
            LogTacticalDecisions = "Essential";
            EnableCombatBarks = true;
            CombatBarkChancePercent = 35;
            CombatBarkCooldownTurns = 2;
        }
    }

    [DataContract]
    public sealed class MinimumAbilities
    {
        [DataMember(Name = "10", Order = 1)] public int Level10 = 1;
        [DataMember(Name = "15", Order = 2)] public int Level15 = 2;
        [DataMember(Name = "20", Order = 3)] public int Level20 = 3;
        [DataMember(Name = "25", Order = 4)] public int Level25 = 4;
        [DataMember(Name = "30", Order = 5)] public int Level30 = 5;

        [OnDeserializing]
        private void Defaults(StreamingContext context)
        {
            Level10 = 1; Level15 = 2; Level20 = 3; Level25 = 4; Level30 = 5;
        }

        internal int At(int level)
        {
            int min = level >= 30 ? Level30 : level >= 25 ? Level25 : level >= 20 ? Level20 :
                      level >= 15 ? Level15 : level >= 10 ? Level10 : 0;
            return Math.Max(0, Math.Min(5, min));
        }
    }

    internal sealed class WeaponProfile
    {
        internal readonly string[] Attacks;
        internal readonly string[] Tactics;
        internal bool UsesRapidFire { get { return Attacks[0] == "RapidFire"; } }
        internal bool UsesBurst { get { return this == Smg || this == Rifle; } }
        internal bool UsesRangedShots { get { return UsesRapidFire || this == Precision || this == Crossbow; } }
        internal bool SupportsCombos
        {
            get { return this == Pistol || this == Precision || this == Hammer || this == Fists ||
                         this == Sword || this == Blade; }
        }

        private WeaponProfile(string[] attacks, params string[] tactics)
        {
            Attacks = attacks;
            Tactics = tactics;
        }

        internal static readonly WeaponProfile Pistol = new WeaponProfile(
            new[] { "RapidFire", "AimedShot", "KneecapShot", "Execute" }, "Sprint", "UncannyDodge");
        private static readonly WeaponProfile Smg = new WeaponProfile(
            new[] { "RapidFire", "KneecapShot", "AimedShot" }, "Sprint", "LastStand");
        private static readonly WeaponProfile Rifle = new WeaponProfile(
            new[] { "RapidFire", "AimedShot", "DirtyKick" }, "Sprint", "LastStand");
        internal static readonly WeaponProfile Precision = new WeaponProfile(
            new[] { "AimedShot", "DirtyKick" }, "Sprint", "UncannyDodge", "LastStand");
        private static readonly WeaponProfile Crossbow = new WeaponProfile(
            new[] { "AimedShot", "KneecapShot", "DirtyKick" }, "Sprint", "UncannyDodge");
        internal static readonly WeaponProfile Hammer = new WeaponProfile(
            new[] { "Pummel", "SuperSlam", "ExposeWeakness" }, "Sprint", "Yell");
        internal static readonly WeaponProfile Blade = new WeaponProfile(
            new[] { "CripplingStrike", "ExposeWeakness", "DirtyKick" }, "Sprint", "UncannyDodge");
        internal static readonly WeaponProfile Sword = new WeaponProfile(
            new[] { "Flurry", "Decapitate", "ExposeWeakness" }, "Sprint", "UncannyDodge");
        private static readonly WeaponProfile Spear = new WeaponProfile(
            new[] { "Impale", "ExposeWeakness", "DirtyKick" }, "Fend", "Sprint");
        internal static readonly WeaponProfile Fists = new WeaponProfile(
            new[] { "HeavyPunch", "CripplingStrike", "ExposeWeakness" }, "Sprint", "UncannyDodge");

        internal static WeaponProfile ForWeapon(string subtype)
        {
            switch (subtype)
            {
                case "Pistol_5": case "Pistol_762": case "Pistol_9": case "Pistol_44": return Pistol;
                case "Smg_5": case "Smg_762": case "Smg_86": return Smg;
                case "AssaultRifle_762": case "AssaultRifle_86": case "AssaultRifle_9": return Rifle;
                case "Sniper_762": case "Sniper_86": case "Sniper_127": return Precision;
                case "Crossbow": return Crossbow;
                case "Sledgehammer": return Hammer;
                case "Knife": case "Dagger": case "SerratedKnife": return Blade;
                case "Sword": case "Machete_Straight": case "Machete_Curved": return Sword;
                case "Spear": return Spear;
                case "Glove_Leather": case "Glove_Metal": case "Glove_Boxing": case "Unarmed": return Fists;
                default: return null;
            }
        }

        // Count original actions in both lists. Only Rapid Fire may exceed the total floor.
        internal List<string> Additions(int minimum, int attacks, int tactics, HashSet<Type> known,
                                        Dictionary<string, Type> types)
        {
            var result = new List<string>();
            if (UsesRapidFire && !known.Contains(types["RapidFire"]))
            {
                result.Add("RapidFire");
                attacks++;
            }
            int remaining = minimum - attacks - tactics;
            int desiredAttacks = (minimum + 1) / 2;
            int desiredTactics = minimum / 2;
            while (remaining > 0)
            {
                bool preferAttack = attacks < desiredAttacks || tactics >= desiredTactics;
                bool addedAttack = preferAttack;
                if (!AddNext(preferAttack ? Attacks : Tactics, result, known, types))
                {
                    if (!AddNext(preferAttack ? Tactics : Attacks, result, known, types)) break;
                    addedAttack = !preferAttack;
                }
                if (addedAttack) attacks++;
                else tactics++;
                remaining--;
            }
            return result;
        }

        private static bool AddNext(string[] choices, List<string> result, HashSet<Type> known,
                                    Dictionary<string, Type> types)
        {
            foreach (string choice in choices)
                if (!known.Contains(types[choice]) && !result.Contains(choice))
                {
                    result.Add(choice);
                    return true;
                }
            return false;
        }
    }
}
