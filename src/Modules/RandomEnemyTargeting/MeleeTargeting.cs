using System;
using System.Collections.Generic;
using UnderrailModFramework;

namespace RandomEnemyTargeting
{
    internal static class MeleeTargeting
    {
        // Internal effect IDs; both kinds of trap display as "Trapped".
        private static readonly HashSet<string> VulnerableEffects = new HashSet<string>(StringComparer.Ordinal)
        {
            "trapped", "hopperTrapped", "offBalance"
        };

        public static double GetWeight(UnderrailGameApi game, AiTargetCandidate candidate, MeleeOverrides rules)
        {
            // Perception memory can contain targets the attacker can no longer see.
            if (!candidate.IsVisible || game.Companion == null || !game.Companion.IsInitialized) return 1d;
            object character = game.GetCharacterFromAspect(candidate.TargetAmc);
            if (character == null) return 1d;

            double weight = 1d;
            if (rules.MissingHealthWeight > 0f)
            {
                float current, maximum;
                game.Companion.GetHealth(character, out current, out maximum);
                if (current > 0f && current < maximum)
                    weight += rules.MissingHealthWeight * (1d - current / (double)maximum);
            }

            // Stunned and Incapacitated are native flags. Multiple effects grant one bonus.
            if (rules.VulnerableWeight > 0f &&
                (game.Companion.IsCharacterIncapacitated(character) ||
                 game.Companion.HasAnyActiveStatusEffect(character, VulnerableEffects)))
                weight += rules.VulnerableWeight;

            return weight;
        }

        public static int Roll(double[] weights, double randomFraction)
        {
            double total = 0d;
            for (int i = 0; i < weights.Length; i++) total += weights[i];
            double roll = randomFraction * total;
            for (int i = 0; i < weights.Length - 1; i++)
            {
                if (roll < weights[i]) return i;
                roll -= weights[i];
            }
            return weights.Length - 1;
        }
    }
}
