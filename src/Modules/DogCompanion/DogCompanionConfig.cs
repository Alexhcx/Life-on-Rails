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

namespace DogCompanion
{
    [DataContract]
    public sealed class DogBaseAbilitiesConfig
    {
        // -1 means use the vanilla dog blueprint's base ability value.
        [DataMember(Order = 1)] public int Strength { get; set; }
        [DataMember(Order = 2)] public int Dexterity { get; set; }
        [DataMember(Order = 3)] public int Agility { get; set; }
        [DataMember(Order = 4)] public int Constitution { get; set; }
        [DataMember(Order = 5)] public int Perception { get; set; }
        [DataMember(Order = 6)] public int Will { get; set; }
        [DataMember(Order = 7)] public int Intelligence { get; set; }

        public DogBaseAbilitiesConfig()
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
            Strength = 7;
            Dexterity = 8;
            Agility = 10;
            Constitution = 6;
            Perception = 3;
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
    public sealed class DogBaseSkillsConfig
    {
        // -1 means use the vanilla dog blueprint's base skill value.
        [DataMember(Order = 1)] public int Melee { get; set; }
        [DataMember(Order = 2)] public int Dodge { get; set; }
        [DataMember(Order = 3)] public int Evasion { get; set; }
        [DataMember(Order = 4)] public int Stealth { get; set; }

        public DogBaseSkillsConfig()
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
            Melee = 5;
            Dodge = 10;
            Evasion = 10;
            Stealth = 8;
        }

        public Dictionary<string, int> ToOverrideDictionary()
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (Melee >= 0) dict["Melee"] = Melee;
            if (Dodge >= 0) dict["Dodge"] = Dodge;
            if (Evasion >= 0) dict["Evasion"] = Evasion;
            if (Stealth >= 0) dict["Stealth"] = Stealth;
            return dict;
        }
    }

    [DataContract]
    public sealed class DogCompanionConfig
    {
        /// <summary>
        /// Name given to the dog once recruited by the player.
        /// </summary>
        [DataMember(Order = 1)]
        public string DogName { get; set; }

        /// <summary>
        /// Name displayed before the player recruits the dog outside their quarters on SGS Level 5.
        /// </summary>
        [DataMember(Order = 2)]
        public string UnrecruitedName { get; set; }

        /// <summary>
        /// Underrail entity blueprint path for the companion creature.
        /// Default: "locale\\creatures\\dog" (standard dog).
        /// </summary>
        [DataMember(Order = 3)]
        public string BlueprintPath { get; set; }

        /// <summary>
        /// Target distance in tiles that the dog tries to keep from the player when following.
        /// </summary>
        [DataMember(Order = 4)]
        public float FollowDistance { get; set; }

        /// <summary>
        /// When true, automatically levels the dog to match the player's level (including on existing saves).
        /// </summary>
        [DataMember(Order = 5)]
        public bool ScaleWithPlayerLevel { get; set; }

        /// <summary>
        /// Starting/base level of the dog companion (default 1 instead of the enemy dog's vanilla level 4).
        /// </summary>
        [DataMember(Order = 6)]
        public int BaseLevel { get; set; }

        /// <summary>
        /// Base health before Constitution bonus and player-style per-level health scaling (default 30, matching the player).
        /// Formula: (BaseHealth + CON * 4 + Level * (4 + 1.2 * CON)) * PlayerDifficultyHealthModifier * HealthMultiplier.
        /// Set to -1 to fall back to Underrail's vanilla NPC creature health formula.
        /// </summary>
        [DataMember(Order = 7)]
        public int BaseHealth { get; set; }

        /// <summary>
        /// Combat skill points (Melee, Dodge, Evasion, Stealth) gained per level above BaseLevel.
        /// </summary>
        [DataMember(Order = 8)]
        public int SkillPointsPerLevel { get; set; }

        /// <summary>
        /// When true, grants +1 base ability point every 4 levels up to level 24 (levels 4, 8, 12, 16, 20, 24),
        /// matching Underrail's standard player progression and distributing points in AbilityPointOrder.
        /// Set to false to disable ability point gains on level up.
        /// </summary>
        [DataMember(Order = 9)]
        public bool EnableAbilityPointProgression { get; set; }

        /// <summary>
        /// Order in which the +1 ability points earned at levels 4, 8, 12, 16, 20, and 24 are distributed
        /// when EnableAbilityPointProgression is true.
        /// Default: ["Agility", "Agility", "Dexterity", "Dexterity", "Constitution", "Strength"].
        /// </summary>
        [DataMember(Order = 10)]
        public List<string> AbilityPointOrder { get; set; }

        /// <summary>
        /// Multiplier applied to the dog's recalculated MaxHP (default 1.0).
        /// </summary>
        [DataMember(Order = 11)]
        public float HealthMultiplier { get; set; }

        /// <summary>
        /// Optional overrides for the dog's Level-1 base abilities (-1 keeps the vanilla blueprint value).
        /// </summary>
        [DataMember(Order = 12)]
        public DogBaseAbilitiesConfig BaseAbilities { get; set; }

        /// <summary>
        /// Optional overrides for the dog's Level-1 base skills (-1 keeps the vanilla blueprint value).
        /// </summary>
        [DataMember(Order = 13)]
        public DogBaseSkillsConfig BaseSkills { get; set; }

        /// <summary>
        /// When true, restores the dog to full HP on zone transitions. Default is false so doctors remain meaningful.
        /// </summary>
        [DataMember(Order = 14)]
        public bool HealOnZoneTransition { get; set; }

        /// <summary>
        /// When true, posts status notifications to Underrail's in-game combat log.
        /// </summary>
        [DataMember(Order = 15)]
        public bool ShowCombatLogMessages { get; set; }

        /// <summary>
        /// Dialogue option injected into doctors when the dog is injured or downed.
        /// </summary>
        [DataMember(Order = 16)]
        public string DoctorHealDialogLine { get; set; }

        /// <summary>
        /// When true, the dog automatically enters and exits native Stealth Mode when the player toggles stealth
        /// (using the dog's own Stealth skill, without inheriting the player's Stealth skill).
        /// </summary>
        [DataMember(Order = 17)]
        public bool MatchPlayerStealth { get; set; }

        /// <summary>
        /// When true, triggers Panic Mode when the dog drops to or below PanicHealthPercent HP in combat,
        /// applying Underrail's native Fear status so the dog flees from danger.
        /// </summary>
        [DataMember(Order = 18)]
        public bool EnablePanicMode { get; set; }

        /// <summary>
        /// HP percentage threshold (1 to 99) at which Panic Mode triggers during combat (default 25%).
        /// </summary>
        [DataMember(Order = 19)]
        public int PanicHealthPercent { get; set; }

        /// <summary>
        /// Number of combat turns the Fear status lasts when Panic Mode triggers (default 2).
        /// </summary>
        [DataMember(Order = 20)]
        public int PanicFearDurationTurns { get; set; }

        /// <summary>
        /// Configurable keyboard key (XNA Keys name, e.g. "K", "J", "U", "F6") that works only in combat
        /// to recall the dog back beside the player and keep him close (leave empty to disable).
        /// </summary>
        [DataMember(Order = 21)]
        public string RetreatHotkey { get; set; }

        /// <summary>
        /// Overhead line spoken by the player when triggering the combat retreat hotkey.
        /// Use {0} for the dog's name (default: "Get back, {0}!"). Leave empty to disable the overhead comment.
        /// </summary>
        [DataMember(Order = 22)]
        public string RetreatPlayerBark { get; set; }

        /// <summary>
        /// When true, enables a persistent loot pack on the dog accessible through his dialogue menu.
        /// </summary>
        [DataMember(Order = 23)]
        public bool EnableDogPack { get; set; }

        /// <summary>
        /// Maximum total item weight the dog can carry in his pack (default 20.0; set 0 for unlimited).
        /// </summary>
        [DataMember(Order = 24)]
        public float MaxCarryWeight { get; set; }

        public DogCompanionConfig()
        {
            ApplyDefaults();
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            ApplyDefaults();
        }

        [OnDeserialized]
        private void OnDeserialized(StreamingContext context)
        {
            EnsureNestedDefaults();
        }

        private void ApplyDefaults()
        {
            DogName = "Rex";
            UnrecruitedName = "Stray Dog";
            BlueprintPath = @"locale\creatures\dog";
            FollowDistance = 2.5f;
            ScaleWithPlayerLevel = true;
            BaseLevel = 1;
            BaseHealth = 30;
            SkillPointsPerLevel = 5;
            EnableAbilityPointProgression = true;
            AbilityPointOrder = CreateDefaultAbilityPointOrder();
            HealthMultiplier = 1.0f;
            BaseAbilities = new DogBaseAbilitiesConfig();
            BaseSkills = new DogBaseSkillsConfig();
            HealOnZoneTransition = false;
            ShowCombatLogMessages = true;
            DoctorHealDialogLine = "My dog is hurt! Can you heal him?";
            MatchPlayerStealth = true;
            EnablePanicMode = true;
            PanicHealthPercent = 25;
            PanicFearDurationTurns = 2;
            RetreatHotkey = "K";
            RetreatPlayerBark = "Get back, {0}!";
            EnableDogPack = true;
            MaxCarryWeight = 20.0f;
        }

        public void EnsureNestedDefaults()
        {
            if (BaseLevel < 1) BaseLevel = 1;
            if (BaseHealth == 0) BaseHealth = 30;
            if (SkillPointsPerLevel < 0) SkillPointsPerLevel = 0;
            if (AbilityPointOrder == null) AbilityPointOrder = CreateDefaultAbilityPointOrder();
            if (HealthMultiplier <= 0f) HealthMultiplier = 1.0f;
            if (PanicHealthPercent < 1) PanicHealthPercent = 1;
            if (PanicHealthPercent > 99) PanicHealthPercent = 99;
            if (PanicFearDurationTurns < 1) PanicFearDurationTurns = 1;
            if (RetreatHotkey == null) RetreatHotkey = "K";
            if (RetreatPlayerBark == null) RetreatPlayerBark = "Get back, {0}!";
            if (MaxCarryWeight < 0f) MaxCarryWeight = 0f;
            if (BaseAbilities == null) BaseAbilities = new DogBaseAbilitiesConfig();
            if (BaseSkills == null) BaseSkills = new DogBaseSkillsConfig();
        }

        private static List<string> CreateDefaultAbilityPointOrder()
        {
            return new List<string>
            {
                "Agility",
                "Agility",
                "Dexterity",
                "Dexterity",
                "Constitution",
                "Strength"
            };
        }

        public static DogCompanionConfig CreateDefault()
        {
            return new DogCompanionConfig();
        }
    }
}
