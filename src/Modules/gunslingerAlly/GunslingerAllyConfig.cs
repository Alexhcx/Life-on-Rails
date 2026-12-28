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
using UnderrailModFramework;

namespace GunslingerAlly
{
    [DataContract]
    public sealed class HumanAbilitiesConfig
    {
        [DataMember(Order = 1)] public int Strength { get; set; }
        [DataMember(Order = 2)] public int Dexterity { get; set; }
        [DataMember(Order = 3)] public int Agility { get; set; }
        [DataMember(Order = 4)] public int Constitution { get; set; }
        [DataMember(Order = 5)] public int Perception { get; set; }
        [DataMember(Order = 6)] public int Will { get; set; }
        [DataMember(Order = 7)] public int Intelligence { get; set; }

        public HumanAbilitiesConfig()
        {
            ApplyDefaults();
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            ApplyDefaults();
        }

        private void ApplyDefaults()
        {
            // Curated 40-point Level-1 Gunslinger build (matches Underrail player creation budget)
            Strength = 5;
            Dexterity = 9;
            Agility = 7;
            Constitution = 5;
            Perception = 8;
            Will = 3;
            Intelligence = 3;
        }

        public Dictionary<string, int> ToOverrideDictionary()
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (Strength >= 1) dict["Strength"] = Strength;
            if (Dexterity >= 1) dict["Dexterity"] = Dexterity;
            if (Agility >= 1) dict["Agility"] = Agility;
            if (Constitution >= 1) dict["Constitution"] = Constitution;
            if (Perception >= 1) dict["Perception"] = Perception;
            if (Will >= 1) dict["Will"] = Will;
            if (Intelligence >= 1) dict["Intelligence"] = Intelligence;
            return dict;
        }
    }

    [DataContract]
    public sealed class HumanSkillEntry
    {
        [DataMember(Order = 1)] public string Skill { get; set; }
        [DataMember(Order = 2)] public int BaseValue { get; set; }
        [DataMember(Order = 3)] public bool ScalePerLevel { get; set; }

        public HumanSkillEntry() { }

        public HumanSkillEntry(string skill, int baseValue, bool scalePerLevel)
        {
            Skill = skill;
            BaseValue = baseValue;
            ScalePerLevel = scalePerLevel;
        }
    }

    [DataContract]
    public sealed class LevelFeatEntry
    {
        [DataMember(Order = 1)] public int Level { get; set; }
        [DataMember(Order = 2)] public string Feat { get; set; }

        public LevelFeatEntry() { }

        public LevelFeatEntry(int level, string feat)
        {
            Level = level;
            Feat = feat;
        }
    }

    [DataContract]
    public sealed class StarterItemEntry
    {
        [DataMember(Order = 1)] public string ItemPath { get; set; }
        [DataMember(Order = 2)] public int Count { get; set; }

        public StarterItemEntry()
        {
            Count = 1;
        }

        public StarterItemEntry(string itemPath, int count = 1)
        {
            ItemPath = itemPath;
            Count = count < 1 ? 1 : count;
        }
    }

    [DataContract]
    public sealed class GunslingerAllyConfig
    {
        internal const string CantinaZone = "StationAlpha-Level3";
        internal const int DefaultAmmoCount = 50;
        internal string HomeDescription
        {
            get
            {
                return string.Equals(HomeZone, CantinaZone, StringComparison.OrdinalIgnoreCase)
                    ? "the SGS Level 3 cantina" : HomeZone;
            }
        }

        [DataMember(Order = 1)] public string CompanionName { get; set; }
        [DataMember(Order = 2)] public string UnrecruitedName { get; set; }
        [DataMember(Order = 3)] public string Archetype { get; set; }
        [DataMember(Order = 4)] public string Gender { get; set; }
        [DataMember(Order = 4)] public string Portrait { get; set; }
        [DataMember(Order = 5)] public string BlueprintPath { get; set; }
        [DataMember(Order = 6)] public string HomeZone { get; set; }
        [DataMember(Order = 7)] public float FollowDistance { get; set; }
        [DataMember(Order = 8)] public int KiteDistance { get; set; }
        [DataMember(Order = 9)] public bool ScaleWithPlayerLevel { get; set; }
        [DataMember(Order = 10)] public int BaseLevel { get; set; }
        [DataMember(Order = 11)] public int BaseHealth { get; set; }
        [DataMember(Order = 12)] public int SkillPointsPerLevel { get; set; }
        [DataMember(Order = 13)] public bool EnableAbilityPointProgression { get; set; }
        [DataMember(Order = 14)] public List<string> AbilityPointOrder { get; set; }
        [DataMember(Order = 15)] public float HealthMultiplier { get; set; }
        [DataMember(Order = 16)] public HumanAbilitiesConfig BaseAbilities { get; set; }
        [DataMember(Order = 17)] public List<HumanSkillEntry> BaseSkills { get; set; }
        [DataMember(Order = 18)] public List<LevelFeatEntry> LevelFeats { get; set; }
        [DataMember(Order = 19)] public List<string> AllowedWeaponSubtypes { get; set; }
        [DataMember(Order = 20)] public int MaxArmorPenaltyPercent { get; set; }
        [DataMember(Order = 21)] public string StarterWeaponPath { get; set; }
        [DataMember(Order = 22)] public string StarterArmorPath { get; set; }
        [DataMember(Order = 23)] public List<StarterItemEntry> StarterInventoryItems { get; set; }
        [DataMember(Order = 24)] public bool MatchPlayerStealth { get; set; }
        [DataMember(Order = 25)] public bool HealOnZoneTransition { get; set; }
        [DataMember(Order = 26)] public bool DropGearOnDeath { get; set; }
        [DataMember(Order = 27)] public bool ShowCombatLogMessages { get; set; }
        [DataMember(Order = 28)] public string DoctorHealDialogLine { get; set; }
        [DataMember(Order = 29)] public string RetreatHotkey { get; set; }
        [DataMember(Order = 30)] public string RetreatPlayerBark { get; set; }
        [DataMember(Order = 31)] public int CarryWeightReduction { get; set; }

        public GunslingerAllyConfig()
        {
            ApplyDefaults();
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            ApplyDefaults();
        }

        private void ApplyDefaults()
        {
            CompanionName = "Vance";
            UnrecruitedName = "SGS Gunslinger";
            Archetype = "Gunslinger";
            Gender = "Male";
            Portrait = string.Empty;
            BlueprintPath = @"locale\creatures\generichumans\sgsoldier1";
            HomeZone = CantinaZone;
            FollowDistance = 2.5f;
            KiteDistance = 4;
            ScaleWithPlayerLevel = true;
            BaseLevel = 1;
            BaseHealth = 30;
            SkillPointsPerLevel = 5;
            EnableAbilityPointProgression = true;
            AbilityPointOrder = CreateDefaultAbilityPointOrder();
            HealthMultiplier = 1.0f;
            BaseAbilities = new HumanAbilitiesConfig();
            BaseSkills = CreateDefaultSkills();
            LevelFeats = CreateDefaultGunslingerFeats();
            AllowedWeaponSubtypes = CreateDefaultPistolSubtypes();
            MaxArmorPenaltyPercent = 35;
            StarterWeaponPath = UnderrailHumanCompanionApi.Hawker5mm;
            StarterArmorPath = UnderrailHumanCompanionApi.RathoundLeatherArmor;
            StarterInventoryItems = CreateDefaultStarterInventory();
            MatchPlayerStealth = true;
            HealOnZoneTransition = false;
            DropGearOnDeath = false;
            ShowCombatLogMessages = true;
            DoctorHealDialogLine = "My companion is hurt! Can you treat them?";
            RetreatHotkey = "K";
            RetreatPlayerBark = "Fall back, {0}!";
            CarryWeightReduction = 100;
        }

        public void EnsureDefaults()
        {
            if (string.IsNullOrEmpty(CompanionName)) CompanionName = "Vance";
            if (string.IsNullOrEmpty(UnrecruitedName)) UnrecruitedName = "SGS Gunslinger";
            if (string.IsNullOrEmpty(Archetype)) Archetype = "Gunslinger";
            if (string.IsNullOrEmpty(Gender)) Gender = "Male";
            if (string.IsNullOrEmpty(BlueprintPath)) BlueprintPath = @"locale\creatures\generichumans\sgsoldier1";
            if (string.IsNullOrEmpty(HomeZone)) HomeZone = CantinaZone;
            if (FollowDistance < 1.0f) FollowDistance = 1.0f;
            if (KiteDistance < 0) KiteDistance = 0;
            if (CarryWeightReduction < 0) CarryWeightReduction = 0;
            if (BaseLevel < 1) BaseLevel = 1;
            if (SkillPointsPerLevel < 0) SkillPointsPerLevel = 0;
            if (HealthMultiplier <= 0f) HealthMultiplier = 1.0f;
            if (MaxArmorPenaltyPercent < 0) MaxArmorPenaltyPercent = 0;
            if (MaxArmorPenaltyPercent > 100) MaxArmorPenaltyPercent = 100;
            if (BaseAbilities == null) BaseAbilities = new HumanAbilitiesConfig();
            if (AbilityPointOrder == null) AbilityPointOrder = CreateDefaultAbilityPointOrder();
            if (BaseSkills == null) BaseSkills = CreateDefaultSkills();
            if (LevelFeats == null) LevelFeats = CreateDefaultGunslingerFeats();
            if (AllowedWeaponSubtypes == null) AllowedWeaponSubtypes = CreateDefaultPistolSubtypes();
            if (StarterInventoryItems == null) StarterInventoryItems = CreateDefaultStarterInventory();
            if (string.IsNullOrEmpty(DoctorHealDialogLine)) DoctorHealDialogLine = "My companion is hurt! Can you treat them?";
        }

        public bool IsFemale()
        {
            return string.Equals(Gender, "Female", StringComparison.OrdinalIgnoreCase);
        }

        public static List<string> CreateDefaultAbilityPointOrder()
        {
            return new List<string>
            {
                "Dexterity",
                "Dexterity",
                "Perception",
                "Perception",
                "Agility",
                "Dexterity"
            };
        }

        public static List<HumanSkillEntry> CreateDefaultSkills()
        {
            return new List<HumanSkillEntry>
            {
                new HumanSkillEntry("Guns", 10, true),
                new HumanSkillEntry("Dodge", 10, true),
                new HumanSkillEntry("Evasion", 10, true),
                new HumanSkillEntry("Stealth", 5, true),
                new HumanSkillEntry("Throwing", 5, true)
            };
        }

        public static List<LevelFeatEntry> CreateDefaultGunslingerFeats()
        {
            return new List<LevelFeatEntry>
            {
                new LevelFeatEntry(1, "Aimed Shot"),
                new LevelFeatEntry(1, "Gunslinger"),
                new LevelFeatEntry(2, "Nimble"),
                new LevelFeatEntry(4, "Kneecap Shot"),
                new LevelFeatEntry(6, "Point Shot"),
                new LevelFeatEntry(8, "Recklessness"),
                new LevelFeatEntry(10, "Rapid Fire"),
                new LevelFeatEntry(12, "Steadfast Aim"),
                new LevelFeatEntry(14, "Sharpshooter"),
                new LevelFeatEntry(16, "Quick Pockets"),
                new LevelFeatEntry(18, "Sprint"),
                new LevelFeatEntry(20, "Critical Power"),
                new LevelFeatEntry(22, "Execute"),
                new LevelFeatEntry(24, "Uncanny Dodge")
            };
        }

        public static List<string> CreateDefaultPistolSubtypes()
        {
            return new List<string>
            {
                "Pistol_5",
                "Pistol_762",
                "Pistol_9",
                "Pistol_44",
                "Pistol_Laser",
                "Pistol_Plasma",
                "Pistol_Acid_Blob",
                "Pistol_Cryo_Blob",
                "Pistol_Indendiary_Blob",
                "Pistol_Electro",
                "Pistol_Sonic"
            };
        }

        public static List<StarterItemEntry> CreateDefaultStarterInventory()
        {
            return new List<StarterItemEntry>
            {
                new StarterItemEntry(UnderrailHumanCompanionApi.Standard5mm, DefaultAmmoCount)
            };
        }

        public static GunslingerAllyConfig CreateDefault()
        {
            return new GunslingerAllyConfig();
        }
    }
}
