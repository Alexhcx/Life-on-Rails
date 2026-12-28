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
using System.Collections;
using System.Collections.Generic;
using UnderrailModFramework;

namespace DogCompanion
{
    internal static class DogCompanionDialogBuilder
    {
        public const string DogDialogModelName = "mod_dog_companion";
        public const string DogActorId = "mod_dog_companion_actor";

        public const string TagRecruit = "mod_dog_recruit";
        public const string TagFollow = "mod_dog_follow";
        public const string TagWait = "mod_dog_wait";
        public const string TagSwitchPlaces = "mod_dog_switch_places";
        public const string TagPassive = "mod_dog_passive";
        public const string TagAggressive = "mod_dog_aggressive";
        public const string TagPet = "mod_dog_pet";
        public const string TagDismissSgs = "mod_dog_dismiss_sgs";
        public const string TagDoctorHeal = "mod_dog_doctor_heal";
        public const string TagOpenPack = "mod_dog_open_pack";

        private static readonly string[] DoctorNameKeywords =
        {
            "pasquale", "mordre", "oliver", "formedicator", "doctor", "medic", "healer", "clinic", "_doc", "doc_"
        };

        private static readonly string[] DoctorHealChoiceKeywords =
        {
            "heal me", "patch me up", "fix me up", "medical attention",
            "tend to my", "need healing", "i'm hurt", "i am hurt",
            "can you heal", "treat my wounds", "medical treatment",
            "need a doctor", "i'm injured", "i am injured", "medical help"
        };

        private static readonly string[] ExitChoiceKeywords =
        {
            "goodbye", "bye", "never mind", "nevermind", "leave",
            "see you", "i'll be going", "i should go", "got to go",
            "gotta go", "that's all", "nothing right now", "farewell", "later"
        };

        public static object BuildDogDialog(
            UnderrailCompanionApi api,
            DogCompanionConfig config,
            bool recruited,
            bool following,
            bool passive,
            int level,
            int curHp,
            int maxHp,
            string abilitiesSummary,
            string skillsSummary,
            bool showPackOption,
            double packCurrentWeight,
            float packMaxWeight)
        {
            object playerActor;
            object dogActor;
            object dialog = api.CreateDialogModel(out playerActor, out dogActor, DogActorId);

            if (!recruited)
            {
                string intro =
                    "A sturdy, alert stray dog sits right outside your quarters, watching you with bright, loyal eyes and thumping its tail against the metal floor.";
                object root = api.CreateDialogNode(intro, dogActor, playerActor);
                api.SetDialogRoot(dialog, root);

                object recruitReply = api.CreateDialogNode(
                    "*Woof!* The dog springs to its paws eagerly, circling your legs before falling in right beside you.",
                    dogActor, playerActor);
                api.AddResponseChoice(recruitReply, "Let's go, " + config.DogName + ".", null, null);
                api.AddResponseChoice(root, "Come with me, boy. Let's go.", TagRecruit, recruitReply);

                object petReply = api.CreateDialogNode(
                    "*The dog leans happily into your hand, tail wagging furiously.*",
                    dogActor, playerActor);
                api.AddResponseChoice(petReply, "Good boy.", null, null);
                api.AddResponseChoice(root, "[Pet the dog] Good boy.", TagPet, petReply);

                api.AddResponseChoice(root, "Stay here for now.", null, null);
                return dialog;
            }

            string modeText = (following ? "Following" : "Waiting") + ", " + (passive ? "Passive" : "Aggressive");
            string packSummary = string.Empty;
            if (showPackOption)
            {
                packSummary = packMaxWeight > 0f
                    ? string.Format(System.Globalization.CultureInfo.InvariantCulture, " | Pack: {0:0.0}/{1:0.0}", packCurrentWeight, packMaxWeight)
                    : string.Format(System.Globalization.CultureInfo.InvariantCulture, " | Pack: {0:0.0}", packCurrentWeight);
            }
            string statusLine = string.Format(
                "{0} looks up at you attentively, waiting for your signal.\r\n\r\n[Level {1} | HP: {2}/{3}{4} | Mode: {5}]",
                config.DogName, level, curHp, maxHp, packSummary, modeText);
            if (!string.IsNullOrEmpty(abilitiesSummary))
            {
                statusLine += "\r\n[" + abilitiesSummary + "]";
            }
            if (!string.IsNullOrEmpty(skillsSummary))
            {
                statusLine += "\r\n[" + skillsSummary + "]";
            }

            object recruitedRoot = api.CreateDialogNode(statusLine, dogActor, playerActor);
            api.SetDialogRoot(dialog, recruitedRoot);

            if (showPackOption)
            {
                string packChoiceText = packMaxWeight > 0f
                    ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "Open your pack ({0:0.0}/{1:0.0} wt).", packCurrentWeight, packMaxWeight)
                    : string.Format(System.Globalization.CultureInfo.InvariantCulture, "Open your pack ({0:0.0} wt).", packCurrentWeight);
                api.AddResponseChoice(recruitedRoot, packChoiceText, TagOpenPack, null);
            }

            if (api.HasSwitchPlaces)
            {
                api.AddResponseChoice(recruitedRoot, "Switch places with me.", TagSwitchPlaces, null);
            }

            if (following)
            {
                object waitReply = api.CreateDialogNode(
                    "*Woof.* " + config.DogName + " settles down on the spot, keeping watch.",
                    dogActor, playerActor);
                api.AddResponseChoice(waitReply, "Good. Stay right here.", null, null);
                api.AddResponseChoice(recruitedRoot, "Wait right here.", TagWait, waitReply);
            }
            else
            {
                object followReply = api.CreateDialogNode(
                    "*Woof!* " + config.DogName + " immediately hops up, ready to follow your lead.",
                    dogActor, playerActor);
                api.AddResponseChoice(followReply, "Let's move.", null, null);
                api.AddResponseChoice(recruitedRoot, "Follow me.", TagFollow, followReply);
            }

            if (passive)
            {
                object aggroReply = api.CreateDialogNode(
                    "*Grrr... Woof!* " + config.DogName + " bares his teeth, ready to lunge at any threat.",
                    dogActor, playerActor);
                api.AddResponseChoice(aggroReply, "Good boy.", null, null);
                api.AddResponseChoice(recruitedRoot, "Attack enemies freely (Aggressive mode).", TagAggressive, aggroReply);
            }
            else
            {
                object passiveReply = api.CreateDialogNode(
                    "*Soft whine.* " + config.DogName + " lowers his ears and stays calm at your side.",
                    dogActor, playerActor);
                api.AddResponseChoice(passiveReply, "Easy, boy.", null, null);
                api.AddResponseChoice(recruitedRoot, "Stay out of fights (Passive mode).", TagPassive, passiveReply);
            }

            object goodBoyReply = api.CreateDialogNode(
                "*Woof! " + config.DogName + " wags his tail enthusiastically as you scratch behind his ears.*",
                dogActor, playerActor);
            api.AddResponseChoice(goodBoyReply, "Who's a good boy?", null, null);
            api.AddResponseChoice(recruitedRoot, "[Pet him] Good boy!", TagPet, goodBoyReply);

            object dismissReply = api.CreateDialogNode(
                "*Soft bark.* " + config.DogName + " gives your hand a quick nudge before trotting off toward South Gate Station.",
                dogActor, playerActor);
            api.AddResponseChoice(dismissReply, "See you back at my quarters.", null, null);
            api.AddResponseChoice(recruitedRoot, "Head back to my quarters at SGS Level 5.", TagDismissSgs, dismissReply);

            api.AddResponseChoice(recruitedRoot, "Never mind. Let's go.", null, null);
            return dialog;
        }

        /// <summary>
        /// Inspects any NPC dialogue model; cleans previous injections, determines whether the NPC is a doctor,
        /// and if shouldOfferHeal is true, injects "My dog is hurt! Can you heal him?" ONLY into doctor service-hub
        /// nodes (nodes offering medical healing or trading), preserving first-time intros and quest story dialogues.
        /// </summary>
        public static bool TryPrepareDoctorDialog(
            UnderrailCompanionApi api,
            DogCompanionConfig config,
            object dialogModel,
            object targetEntity,
            bool shouldOfferHeal,
            bool dogIsDowned,
            out bool isDoctor,
            out bool hasServiceHubs,
            HashSet<object> injectedReplyNodes,
            HashSet<object> injectedHubNodes)
        {
            isDoctor = false;
            hasServiceHubs = false;
            if (dialogModel == null) return false;
            object root = api.GetDialogRoot(dialogModel);
            if (root == null) return false;

            // Collect all reachable nodes and remove any previously injected doctor-heal choices
            var allNodes = new List<object>();
            var visited = new HashSet<object>();
            var queue = new Queue<object>();
            queue.Enqueue(root);
            visited.Add(root);

            bool hasHealAction = false;
            bool hasHealChoiceText = false;
            var serviceHubCandidates = new List<object>();

            while (queue.Count > 0)
            {
                object cur = queue.Dequeue();
                allNodes.Add(cur);

                if (api.NodeHasHealAction(cur))
                {
                    hasHealAction = true;
                }

                IList responses = api.GetNodeResponses(cur);
                if (responses != null)
                {
                    // Remove stale injections first
                    for (int i = responses.Count - 1; i >= 0; i--)
                    {
                        if (string.Equals(api.GetChoiceTag(responses[i]) as string, TagDoctorHeal, StringComparison.Ordinal))
                        {
                            responses.RemoveAt(i);
                        }
                    }

                    bool nodeHasServiceChoice = false;
                    for (int i = 0; i < responses.Count; i++)
                    {
                        object resp = responses[i];
                        if (resp == null) continue;

                        if (ResponseIsHealService(api, resp))
                        {
                            hasHealAction = true;
                            nodeHasServiceChoice = true;
                        }
                        else if (ResponseIsHealText(api, resp))
                        {
                            hasHealChoiceText = true;
                            nodeHasServiceChoice = true;
                        }
                        else if (ResponseIsTradeService(api, resp))
                        {
                            nodeHasServiceChoice = true;
                        }

                        if (!visited.Contains(resp))
                        {
                            visited.Add(resp);
                            queue.Enqueue(resp);
                        }
                    }

                    if (nodeHasServiceChoice && api.IsDialogNode(cur))
                    {
                        serviceHubCandidates.Add(cur);
                    }
                }

                IList children = api.GetNodeChildren(cur);
                if (children != null)
                {
                    for (int i = 0; i < children.Count; i++)
                    {
                        object ch = children[i];
                        if (ch != null && !visited.Contains(ch))
                        {
                            visited.Add(ch);
                            queue.Enqueue(ch);
                        }
                    }
                }
            }

            string dialogName = api.GetDialogName(dialogModel) ?? string.Empty;
            string targetName = targetEntity != null ? (api.GetEntityName(targetEntity) ?? string.Empty) : string.Empty;
            bool nameLooksLikeDoctor =
                ContainsAnyKeyword(dialogName, DoctorNameKeywords) ||
                ContainsAnyKeyword(targetName, DoctorNameKeywords);

            isDoctor = hasHealAction || hasHealChoiceText || nameLooksLikeDoctor;
            hasServiceHubs = serviceHubCandidates.Count > 0;

            if (!shouldOfferHeal || !isDoctor)
            {
                return false;
            }

            // Prefer actual doctor service-hub nodes (containing Heal or Trade options) so first-time
            // introductions and linear quest story dialogues are never interrupted or overridden.
            var targetsToInject = serviceHubCandidates;
            if (targetsToInject.Count == 0)
            {
                targetsToInject = new List<object>();
                for (int i = 0; i < allNodes.Count; i++)
                {
                    if (IsFallbackExitHubNode(api, allNodes[i]))
                    {
                        targetsToInject.Add(allNodes[i]);
                    }
                }
            }

            int injectedCount = 0;
            for (int i = 0; i < targetsToInject.Count; i++)
            {
                if (TryInjectChoiceIntoDoctorNode(api, config, targetsToInject[i], dogIsDowned, injectedReplyNodes, injectedHubNodes))
                {
                    injectedCount++;
                }
            }

            return injectedCount > 0;
        }

        /// <summary>
        /// Returns true if an ad7 node is a doctor's service hub (offers healing or trading),
        /// distinguishing regular doctor menus from first-time intros and linear quest story nodes.
        /// </summary>
        public static bool IsDoctorServiceHubNode(UnderrailCompanionApi api, object ad7)
        {
            if (ad7 == null || !api.IsDialogNode(ad7)) return false;
            IList responses = api.GetNodeResponses(ad7);
            if (responses == null || responses.Count == 0) return false;

            for (int i = 0; i < responses.Count; i++)
            {
                object resp = responses[i];
                if (resp == null) continue;
                if (ResponseIsHealService(api, resp) || ResponseIsHealText(api, resp) || ResponseIsTradeService(api, resp))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Fallback hub check used only when a name-matched doctor has no Heal or Trade actions anywhere in their dialogue tree.
        /// Requires >= 2 responses and a pure exit/farewell option (no child nodes) so single-choice quest intros are still skipped.
        /// </summary>
        public static bool IsFallbackExitHubNode(UnderrailCompanionApi api, object ad7)
        {
            if (ad7 == null || !api.IsDialogNode(ad7)) return false;
            IList responses = api.GetNodeResponses(ad7);
            if (responses == null || responses.Count < 2) return false;

            for (int i = 0; i < responses.Count; i++)
            {
                object resp = responses[i];
                if (resp == null) continue;
                IList children = api.GetNodeChildren(resp);
                if (children != null && children.Count > 0) continue;
                string txt = api.GetNodeEnglishText(resp);
                if (ContainsAnyKeyword(txt, ExitChoiceKeywords))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Injects the doctor healing/revival choice neatly alongside the doctor's medical/trade services
        /// (never above quest lines at index 0) and allows returning cleanly to the hub or ending the conversation.
        /// </summary>
        public static bool TryInjectChoiceIntoDoctorNode(
            UnderrailCompanionApi api,
            DogCompanionConfig config,
            object hubAd7,
            bool dogIsDowned,
            HashSet<object> injectedReplyNodes,
            HashSet<object> injectedHubNodes)
        {
            if (hubAd7 == null || !api.IsDialogNode(hubAd7)) return false;
            if (injectedReplyNodes != null && injectedReplyNodes.Contains(hubAd7)) return false;

            IList responses = api.GetNodeResponses(hubAd7);
            if (responses == null) return false;

            for (int i = 0; i < responses.Count; i++)
            {
                if (string.Equals(api.GetChoiceTag(responses[i]) as string, TagDoctorHeal, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            // Place right after the doctor's own Heal/Trade choice, or right before the exit choice,
            // keeping quest dialogue options at the top in their native order.
            int insertIndex = FindBestServiceInsertIndex(api, responses);

            string line = string.IsNullOrEmpty(config.DoctorHealDialogLine)
                ? "My dog is hurt! Can you heal him?"
                : config.DoctorHealDialogLine;

            string doctorReplyText = dogIsDowned
                ? "Bring the poor guy over here... Easy now. There — patched him up, stabilized him, and got him back on his paws. Try to keep him out of the crossfire next time."
                : "Hold still, boy... Just a quick stitch and a dose of hypo. There you go — good as new!";

            object speaker = api.GetNodeSpeaker(hubAd7);
            object listener = api.GetNodeListener(hubAd7);
            object replyNode = api.CreateDialogNode(doctorReplyText, speaker, listener);
            api.AddResponseChoice(replyNode, "Thank you, doctor. Let's talk about something else.", null, hubAd7);
            api.AddResponseChoice(replyNode, "Thank you, doctor. Goodbye.", null, null);
            api.InsertResponseChoice(hubAd7, insertIndex, line, TagDoctorHeal, replyNode);

            if (injectedReplyNodes != null) injectedReplyNodes.Add(replyNode);
            if (injectedHubNodes != null) injectedHubNodes.Add(hubAd7);
            return true;
        }

        private static int FindBestServiceInsertIndex(UnderrailCompanionApi api, IList responses)
        {
            if (responses == null || responses.Count == 0) return 0;

            int lastServiceIdx = -1;
            for (int i = 0; i < responses.Count; i++)
            {
                object resp = responses[i];
                if (resp == null) continue;
                if (ResponseIsHealService(api, resp) || ResponseIsHealText(api, resp) || ResponseIsTradeService(api, resp))
                {
                    lastServiceIdx = i;
                }
            }

            if (lastServiceIdx >= 0)
            {
                return lastServiceIdx + 1;
            }

            // Otherwise insert right before a trailing pure-exit choice (e.g. "Goodbye." / "Never mind.")
            object last = responses[responses.Count - 1];
            if (last != null)
            {
                IList lastChildren = api.GetNodeChildren(last);
                if (lastChildren == null || lastChildren.Count == 0)
                {
                    return responses.Count - 1;
                }
            }

            return responses.Count;
        }

        public static void RemoveInjectedDoctorChoices(UnderrailCompanionApi api, HashSet<object> hubNodes)
        {
            if (api == null || hubNodes == null || hubNodes.Count == 0) return;
            foreach (object hub in hubNodes)
            {
                IList responses = api.GetNodeResponses(hub);
                if (responses == null) continue;
                for (int i = responses.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(api.GetChoiceTag(responses[i]) as string, TagDoctorHeal, StringComparison.Ordinal))
                    {
                        responses.RemoveAt(i);
                    }
                }
            }
        }

        private static bool ResponseIsHealService(UnderrailCompanionApi api, object resp)
        {
            return api.NodeHasHealAction(resp) || SubtreeHasHealAction(api, resp, 3);
        }

        private static bool ResponseIsHealText(UnderrailCompanionApi api, object resp)
        {
            return ContainsAnyKeyword(api.GetNodeEnglishText(resp), DoctorHealChoiceKeywords);
        }

        private static bool ResponseIsTradeService(UnderrailCompanionApi api, object resp)
        {
            return api.NodeHasTradeAction(resp) || SubtreeHasTradeAction(api, resp, 2);
        }

        private static bool SubtreeHasHealAction(UnderrailCompanionApi api, object node, int maxDepth)
        {
            if (node == null || maxDepth <= 0) return false;
            IList children = api.GetNodeChildren(node);
            if (children != null)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    object ch = children[i];
                    if (ch == null) continue;
                    if (api.NodeHasHealAction(ch)) return true;
                    if (maxDepth > 1 && SubtreeHasHealAction(api, ch, maxDepth - 1)) return true;
                }
            }
            // Also check one level of sub-responses (e.g., "Patch me up" -> "That'll be 50 charons" -> "Pay 50" [b6e(eop)])
            if (maxDepth > 1)
            {
                IList subResponses = api.GetNodeResponses(node);
                if (subResponses != null)
                {
                    for (int i = 0; i < subResponses.Count; i++)
                    {
                        object sr = subResponses[i];
                        if (sr == null) continue;
                        if (api.NodeHasHealAction(sr)) return true;
                        if (SubtreeHasHealAction(api, sr, maxDepth - 1)) return true;
                    }
                }
            }
            return false;
        }

        private static bool SubtreeHasTradeAction(UnderrailCompanionApi api, object node, int maxDepth)
        {
            if (node == null || maxDepth <= 0) return false;
            IList children = api.GetNodeChildren(node);
            if (children == null) return false;
            for (int i = 0; i < children.Count; i++)
            {
                object ch = children[i];
                if (ch == null) continue;
                if (api.NodeHasTradeAction(ch)) return true;
                if (maxDepth > 1 && SubtreeHasTradeAction(api, ch, maxDepth - 1)) return true;
            }
            return false;
        }

        private static bool ContainsAnyKeyword(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
