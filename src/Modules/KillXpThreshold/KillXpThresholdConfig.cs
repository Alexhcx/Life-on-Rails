using System.Runtime.Serialization;

namespace KillXpThreshold
{
    [DataContract]
    public sealed class KillXpThresholdConfig
    {
        /// <summary>
        /// Minimum percentage (0 to 100) of an enemy's Max HP that the player must deal
        /// to receive Classic kill XP when any NPC or companion (including the dog) lands the killing blow.
        /// Default: 25%.
        /// </summary>
        [DataMember(Order = 1)]
        public float MinPlayerDamagePercent { get; set; }

        /// <summary>
        /// When false (default), the player always earns XP when landing the killing blow themselves,
        /// and MinPlayerDamagePercent applies to kills by NPCs and companions (including the dog).
        /// When true, MinPlayerDamagePercent is enforced even if the player lands the killing blow.
        /// </summary>
        [DataMember(Order = 2)]
        public bool RequireMinDamageOnPlayerKillingBlow { get; set; }

        /// <summary>
        /// When true, posts combat log messages when assisted kill XP is granted or denied due to insufficient damage.
        /// </summary>
        [DataMember(Order = 3)]
        public bool ShowCombatLogMessages { get; set; }

        public KillXpThresholdConfig()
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
            MinPlayerDamagePercent = 25.0f;
            RequireMinDamageOnPlayerKillingBlow = false;
            ShowCombatLogMessages = true;
        }

        public void Clamp()
        {
            if (MinPlayerDamagePercent < 0f) MinPlayerDamagePercent = 0f;
            if (MinPlayerDamagePercent > 100f) MinPlayerDamagePercent = 100f;
        }

        public static KillXpThresholdConfig CreateDefault()
        {
            return new KillXpThresholdConfig();
        }
    }
}
