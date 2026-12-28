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

using System.Collections.Generic;
using System.Runtime.Serialization;

namespace AlliesFriendlyFire
{
    [DataContract]
    public sealed class AlliesFriendlyFireConfig
    {
        /// <summary>
        /// Number of hits on the same ally before they turn hostile.
        /// Example: 3 = hits 1 and 2 are tolerated with warnings; hit 3 triggers hostility.
        /// (Value 1 matches vanilla game behavior.)
        /// </summary>
        [DataMember(Order = 1)]
        public int HitsToTurnHostile { get; set; }

        /// <summary>
        /// When true, friendly-fire tolerance applies only during turn-based combat.
        /// Outside combat, attacking allies triggers immediate hostility (vanilla behavior).
        /// </summary>
        [DataMember(Order = 2)]
        public bool OnlyInCombat { get; set; }

        /// <summary>
        /// When true, resets all per-NPC friendly-fire hit counters when combat ends.
        /// </summary>
        [DataMember(Order = 3)]
        public bool ResetOnCombatEnd { get; set; }

        /// <summary>
        /// When true, killing an ally triggers immediate hostility even below the hit limit.
        /// </summary>
        [DataMember(Order = 4)]
        public bool HostileOnKill { get; set; }

        /// <summary>
        /// Minimum relation level required for an NPC to be treated as an ally:
        /// 2 = Neutral, 3 = Friendly, 4 = Allied. Default: 3 (Friendly and Allied).
        /// </summary>
        [DataMember(Order = 5)]
        public int MinRelationLevel { get; set; }

        /// <summary>
        /// Cooldown window in milliseconds to group multiple pellets/ticks from the same attack
        /// (e.g., burst fire or shotgun) on the same ally into a single hit. Use 0 to disable.
        /// </summary>
        [DataMember(Order = 6)]
        public int MultiHitCooldownMs { get; set; }

        /// <summary>
        /// When true, posts colored warnings to Underrail's in-game combat log.
        /// </summary>
        [DataMember(Order = 7)]
        public bool ShowCombatLogWarnings { get; set; }

        /// <summary>
        /// When true, allies shout a random overhead bark when hit by friendly fire.
        /// </summary>
        [DataMember(Order = 8)]
        public bool ShowAllyBarks { get; set; }

        /// <summary>
        /// Pool of random overhead barks allies can say when hit by the player.
        /// </summary>
        [DataMember(Order = 9)]
        public List<string> AllyHitBarks { get; set; }

        /// <summary>
        /// Optional list of faction IDs excluded from this module (keeps vanilla behavior).
        /// </summary>
        [DataMember(Order = 10)]
        public List<string> ExcludedFactionIds { get; set; }

        public AlliesFriendlyFireConfig()
        {
            ApplyDefaults();
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            ApplyDefaults();
            // Leave lists null during deserialization so we can distinguish omitted fields from empty arrays
            AllyHitBarks = null;
            ExcludedFactionIds = null;
        }

        private void ApplyDefaults()
        {
            HitsToTurnHostile = 3;
            OnlyInCombat = true;
            ResetOnCombatEnd = true;
            HostileOnKill = true;
            MinRelationLevel = 3;
            MultiHitCooldownMs = 150;
            ShowCombatLogWarnings = true;
            ShowAllyBarks = true;
            AllyHitBarks = CreateDefaultBarks();
            ExcludedFactionIds = new List<string>();
        }

        public static List<string> CreateDefaultBarks()
        {
            return new List<string>
            {
                "Hey!",
                "Stop!",
                "Are you blind!?",
                "I will kill you next time!",
                "Clown!",
                "Dumbass!!"
            };
        }

        public bool EnsureUpgraded()
        {
            bool changed = false;
            if (AllyHitBarks == null)
            {
                AllyHitBarks = CreateDefaultBarks();
                changed = true;
            }
            if (ExcludedFactionIds == null)
            {
                ExcludedFactionIds = new List<string>();
                changed = true;
            }
            return changed;
        }

        public static AlliesFriendlyFireConfig CreateDefault()
        {
            return new AlliesFriendlyFireConfig();
        }
    }
}
