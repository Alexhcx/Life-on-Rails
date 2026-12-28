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
using System.Runtime.Serialization;
using UnderrailModFramework;

namespace RandomEnemyTargeting
{
    [DataContract]
    public class ArchetypeOverrides
    {
        // A missing value inherits the global setting. Explicit false and zero are valid overrides.
        [DataMember(Order = 1, EmitDefaultValue = false)] public bool? PreferVisibleTargets { get; set; }
        [DataMember(Order = 2, EmitDefaultValue = false)] public bool? ReevaluateEachTurn { get; set; }
        [DataMember(Order = 3, EmitDefaultValue = false)] public int? ReevaluateChancePercent { get; set; }
        [DataMember(Order = 4, EmitDefaultValue = false)] public float? MaxTargetDistance { get; set; }

        internal virtual void Clamp()
        {
            if (ReevaluateChancePercent.HasValue)
                ReevaluateChancePercent = Math.Max(0, Math.Min(100, ReevaluateChancePercent.Value));
            if (MaxTargetDistance < 0f) MaxTargetDistance = 0f;
        }
    }

    [DataContract]
    public abstract class WeightedOverrides : ArchetypeOverrides
    {
        [DataMember(Order = 5)] public float MissingHealthWeight { get; set; }
        [DataMember(Order = 6)] public float VulnerableWeight { get; set; }

        protected WeightedOverrides() { SetDefaults(); }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context) { SetDefaults(); }

        private void SetDefaults()
        {
            MissingHealthWeight = 2f;
            VulnerableWeight = 1f;
        }

        internal override void Clamp()
        {
            base.Clamp();
            if (!(MissingHealthWeight >= 0f) || float.IsInfinity(MissingHealthWeight)) MissingHealthWeight = 0f;
            if (!(VulnerableWeight >= 0f) || float.IsInfinity(VulnerableWeight)) VulnerableWeight = 0f;
        }
    }

    [DataContract]
    public sealed class MeleeOverrides : WeightedOverrides { }

    [DataContract]
    public sealed class PsiOverrides : WeightedOverrides { }

    [DataContract]
    public sealed class RangedOverrides : WeightedOverrides
    {
        [DataMember(Order = 7)] public int MinEnemyDistance { get; set; }

        public RangedOverrides() { MinEnemyDistance = 4; }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context) { MinEnemyDistance = 4; }

        internal override void Clamp()
        {
            base.Clamp();
            MinEnemyDistance = Math.Max(0, MinEnemyDistance);
        }
    }

    internal struct TargetingRules
    {
        public bool PreferVisibleTargets;
        public bool ReevaluateEachTurn;
        public int ReevaluateChancePercent;
        public float MaxTargetDistance;
        public WeightedOverrides Weights;
    }

    [DataContract]
    public sealed class RandomEnemyTargetingConfig
    {
        private static readonly ArchetypeOverrides NoOverrides = new ArchetypeOverrides();

        /// <summary>
        /// When true (default), only enemies hostile to the player choose targets randomly.
        /// Friendly NPCs and companions keep Underrail's vanilla closest-target AI.
        /// When false, all AI combatants (enemies and allies) choose targets randomly.
        /// </summary>
        [DataMember(Order = 1)]
        public bool OnlyHostileToPlayer { get; set; }

        /// <summary>
        /// When true (default), enemies choose randomly among currently visible targets (in line of sight) first,
        /// only falling back to out-of-sight detected targets if no hostile target is visible.
        /// When false, all detected hostile targets are equally eligible regardless of current line of sight
        /// (stationary turrets still require line of sight).
        /// </summary>
        [DataMember(Order = 2)]
        public bool PreferVisibleTargets { get; set; }

        /// <summary>
        /// When true (default), enemies can re-roll a random target at the start of each of their turns
        /// according to ReevaluateChancePercent, preventing permanent tunnel-vision on one target.
        /// When false, only the first turn gets an extra check. Native re-selections can still occur.
        /// </summary>
        [DataMember(Order = 3)]
        public bool ReevaluateEachTurn { get; set; }

        /// <summary>
        /// Percentage chance (0 to 100, default 75) on turns 2+ that an enemy re-rolls its target
        /// at the start of its turn when ReevaluateEachTurn is true.
        /// At 100, the enemy requests a new selection every turn.
        /// </summary>
        [DataMember(Order = 4)]
        public int ReevaluateChancePercent { get; set; }

        /// <summary>
        /// Optional maximum tile distance for random target selection (0 = no distance limit, default 0).
        /// If > 0, enemies pick randomly among eligible targets within this distance first, falling back
        /// to farther targets only if none are within range.
        /// </summary>
        [DataMember(Order = 5)]
        public float MaxTargetDistance { get; set; }

        /// <summary>
        /// When true (default), honors Underrail's scripted FixedEnemy and PreferredEnemy AI overrides
        /// so quest duels, boss mechanics, and taunts behave normally.
        /// </summary>
        [DataMember(Order = 6)]
        public bool RespectScriptedTargets { get; set; }

        /// <summary>
        /// Log the attacker's archetype, target and candidate pool to both combat and loader logs.
        /// </summary>
        [DataMember(Order = 7)]
        public bool DebugLogTargetChoices { get; set; }

        [DataMember(Order = 8)] public MeleeOverrides Melee { get; set; }
        [DataMember(Order = 9)] public RangedOverrides Ranged { get; set; }
        [DataMember(Order = 10)] public PsiOverrides Psi { get; set; }

        public RandomEnemyTargetingConfig()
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
            OnlyHostileToPlayer = true;
            PreferVisibleTargets = true;
            ReevaluateEachTurn = true;
            ReevaluateChancePercent = 75;
            MaxTargetDistance = 0.0f;
            RespectScriptedTargets = true;
            DebugLogTargetChoices = false;
            Melee = new MeleeOverrides();
            Ranged = new RangedOverrides();
            Psi = new PsiOverrides();
        }

        public void Clamp()
        {
            if (ReevaluateChancePercent < 0) ReevaluateChancePercent = 0;
            if (ReevaluateChancePercent > 100) ReevaluateChancePercent = 100;
            if (MaxTargetDistance < 0f) MaxTargetDistance = 0f;
            if (Melee == null) Melee = new MeleeOverrides();
            if (Ranged == null) Ranged = new RangedOverrides();
            if (Psi == null) Psi = new PsiOverrides();
            Melee.Clamp();
            Ranged.Clamp();
            Psi.Clamp();
            // Keep custom radii from older configs. An explicit melee zero means unlimited.
            if (!Melee.MaxTargetDistance.HasValue && MaxTargetDistance == 0f)
                Melee.MaxTargetDistance = 5f;
        }

        internal TargetingRules GetRules(AiCombatArchetype archetype)
        {
            ArchetypeOverrides profile;
            switch (archetype)
            {
                case AiCombatArchetype.Melee: profile = Melee; break;
                case AiCombatArchetype.Ranged: profile = Ranged; break;
                case AiCombatArchetype.Psi: profile = Psi; break;
                default: profile = NoOverrides; break;
            }
            return new TargetingRules
            {
                PreferVisibleTargets = profile.PreferVisibleTargets ?? PreferVisibleTargets,
                ReevaluateEachTurn = profile.ReevaluateEachTurn ?? ReevaluateEachTurn,
                ReevaluateChancePercent = profile.ReevaluateChancePercent ?? ReevaluateChancePercent,
                MaxTargetDistance = profile.MaxTargetDistance ?? (profile == Ranged ? 0f : MaxTargetDistance),
                Weights = profile as WeightedOverrides
            };
        }

        public static RandomEnemyTargetingConfig CreateDefault()
        {
            return new RandomEnemyTargetingConfig();
        }
    }
}
