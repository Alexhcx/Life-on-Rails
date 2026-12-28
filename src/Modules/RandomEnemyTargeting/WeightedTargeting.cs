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
using UnderrailModFramework;

namespace RandomEnemyTargeting
{
    internal static class WeightedTargeting
    {
        // Internal effect IDs; both kinds of trap display as "Trapped".
        private static readonly HashSet<string> VulnerableEffects = new HashSet<string>(StringComparer.Ordinal)
        {
            "trapped", "hopperTrapped", "offBalance"
        };

        private static readonly HashSet<string> PsiVulnerableEffects = new HashSet<string>(VulnerableEffects, StringComparer.Ordinal)
        {
            "frozen", "shortCircuited", "chilled", "fear"
        };

        public static double GetWeight(UnderrailGameApi game, AiTargetCandidate candidate, WeightedOverrides rules)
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
            var effects = rules is PsiOverrides ? PsiVulnerableEffects : VulnerableEffects;
            if (rules.VulnerableWeight > 0f &&
                (game.Companion.IsCharacterIncapacitated(character) ||
                 game.Companion.HasAnyActiveStatusEffect(character, effects)))
                weight += rules.VulnerableWeight;

            return weight;
        }

        public static void ApplyHitChances(double[] weights, double?[] chances)
        {
            // Unseen targets and unavailable previews get no accuracy advantage or penalty.
            double sum = 0d;
            int known = 0;
            foreach (double? chance in chances)
            {
                if (!chance.HasValue) continue;
                sum += chance.Value;
                known++;
            }
            // If nobody is in range, let the AI pick a target to approach.
            if (sum <= 0d) return;
            for (int i = 0; i < weights.Length; i++)
                weights[i] *= chances[i] ?? (sum / known);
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
