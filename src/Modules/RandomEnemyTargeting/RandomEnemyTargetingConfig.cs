using System.Runtime.Serialization;

namespace RandomEnemyTargeting
{
    [DataContract]
    public sealed class RandomEnemyTargetingConfig
    {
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
        /// When false, enemies randomize their initial target on their first turn in combat (overriding
        /// real-time first-sight locking) and stick to it until that target dies or becomes unreachable.
        /// </summary>
        [DataMember(Order = 3)]
        public bool ReevaluateEachTurn { get; set; }

        /// <summary>
        /// Percentage chance (0 to 100, default 100) on turns 2+ that an enemy re-rolls its target
        /// at the start of its turn when ReevaluateEachTurn is true.
        /// At 100, the enemy picks uniformly at random among all eligible targets every turn.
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
        /// When true, logs each randomized enemy target choice and candidate pool to modloader.log.
        /// </summary>
        [DataMember(Order = 7)]
        public bool DebugLogTargetChoices { get; set; }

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
            ReevaluateChancePercent = 100;
            MaxTargetDistance = 0.0f;
            RespectScriptedTargets = true;
            DebugLogTargetChoices = false;
        }

        public void Clamp()
        {
            if (ReevaluateChancePercent < 0) ReevaluateChancePercent = 0;
            if (ReevaluateChancePercent > 100) ReevaluateChancePercent = 100;
            if (MaxTargetDistance < 0f) MaxTargetDistance = 0f;
        }

        public static RandomEnemyTargetingConfig CreateDefault()
        {
            return new RandomEnemyTargetingConfig();
        }
    }
}
