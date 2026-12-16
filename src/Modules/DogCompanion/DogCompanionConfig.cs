using System.Runtime.Serialization;

namespace DogCompanion
{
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
        /// When true, automatically scales the dog's level, abilities, skills, and HP with the player's level.
        /// </summary>
        [DataMember(Order = 5)]
        public bool ScaleWithPlayerLevel { get; set; }

        /// <summary>
        /// When true, restores the dog to full HP on zone transitions. Default is false so doctors remain meaningful.
        /// </summary>
        [DataMember(Order = 6)]
        public bool HealOnZoneTransition { get; set; }

        /// <summary>
        /// When true, posts status notifications to Underrail's in-game combat log.
        /// </summary>
        [DataMember(Order = 7)]
        public bool ShowCombatLogMessages { get; set; }

        /// <summary>
        /// Dialogue option injected into doctors when the dog is injured or downed.
        /// </summary>
        [DataMember(Order = 8)]
        public string DoctorHealDialogLine { get; set; }

        public DogCompanionConfig()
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
            DogName = "Rex";
            UnrecruitedName = "Stray Dog";
            BlueprintPath = @"locale\creatures\dog";
            FollowDistance = 2.5f;
            ScaleWithPlayerLevel = true;
            HealOnZoneTransition = false;
            ShowCombatLogMessages = true;
            DoctorHealDialogLine = "My dog is hurt! Can you heal him?";
        }

        public static DogCompanionConfig CreateDefault()
        {
            return new DogCompanionConfig();
        }
    }
}
