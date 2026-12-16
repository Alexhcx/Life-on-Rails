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
        public const string TagPassive = "mod_dog_passive";
        public const string TagAggressive = "mod_dog_aggressive";
        public const string TagPet = "mod_dog_pet";
        public const string TagDismissSgs = "mod_dog_dismiss_sgs";
        public const string TagDoctorHeal = "mod_dog_doctor_heal";

        private static readonly string[] DoctorNameKeywords =
        {
            "pasquale", "mordre", "oliver", "formedicator", "doctor", "medic", "healer", "clinic", "_doc", "doc_"
        };

        private static readonly string[] DoctorHealChoiceKeywords =
        {
            "heal me", "patch me up", "fix me up", "medical attention",
            "tend to my", "need healing", "i'm hurt", "i am hurt",
            "can you heal", "treat my wounds", "medical treatment"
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
            string skillsSummary)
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
            string statusLine = string.Format(
                "{0} looks up at you attentively, waiting for your signal.\r\n\r\n[Level {1} | HP: {2}/{3} | Mode: {4}]",
                config.DogName, level, curHp, maxHp, modeText);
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
        /// Inspects any NPC dialogue model; cleans previous injections and, if the NPC is a doctor
        /// and the dog is downed or injured, injects "My dog is hurt! Can you heal him?".
        /// </summary>
        public static bool TryPrepareDoctorDialog(
            UnderrailCompanionApi api,
            DogCompanionConfig config,
            object dialogModel,
            object targetEntity,
            bool shouldOfferHeal,
            bool dogIsDowned)
        {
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
            var hubCandidates = new List<object>();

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

                    bool nodeHasHealChoice = false;
                    for (int i = 0; i < responses.Count; i++)
                    {
                        object resp = responses[i];
                        if (resp == null) continue;
                        if (api.NodeHasHealAction(resp))
                        {
                            hasHealAction = true;
                            nodeHasHealChoice = true;
                        }

                        string txt = api.GetNodeEnglishText(resp);
                        if (ContainsAnyKeyword(txt, DoctorHealChoiceKeywords))
                        {
                            hasHealChoiceText = true;
                            nodeHasHealChoice = true;
                        }

                        if (!visited.Contains(resp))
                        {
                            visited.Add(resp);
                            queue.Enqueue(resp);
                        }
                    }

                    if (nodeHasHealChoice)
                    {
                        hubCandidates.Add(cur);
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

            if (!shouldOfferHeal)
            {
                return false;
            }

            string dialogName = api.GetDialogName(dialogModel) ?? string.Empty;
            string targetName = targetEntity != null ? (api.GetEntityName(targetEntity) ?? string.Empty) : string.Empty;
            bool nameLooksLikeDoctor =
                ContainsAnyKeyword(dialogName, DoctorNameKeywords) ||
                ContainsAnyKeyword(targetName, DoctorNameKeywords);

            if (!hasHealAction && !hasHealChoiceText && !nameLooksLikeDoctor)
            {
                return false;
            }

            // Also include top-level greeting ad7 nodes (root itself or direct children of root)
            AddInitialGreetingNodes(api, root, hubCandidates);

            if (hubCandidates.Count == 0)
            {
                // Fallback: first ad7 node that has at least 1 response choice
                for (int i = 0; i < allNodes.Count; i++)
                {
                    IList resps = api.GetNodeResponses(allNodes[i]);
                    if (resps != null && resps.Count > 0)
                    {
                        hubCandidates.Add(allNodes[i]);
                        break;
                    }
                }
            }

            if (hubCandidates.Count == 0)
            {
                return false;
            }

            string line = string.IsNullOrEmpty(config.DoctorHealDialogLine)
                ? "My dog is hurt! Can you heal him?"
                : config.DoctorHealDialogLine;

            string doctorReplyText = dogIsDowned
                ? "Bring the poor guy over here... Easy now. There — patched him up, stabilized him, and got him back on his paws. Try to keep him out of the crossfire next time."
                : "Hold still, boy... Just a quick stitch and a dose of hypo. There you go — good as new!";

            var injectedSet = new HashSet<object>();
            int injectedCount = 0;

            for (int i = 0; i < hubCandidates.Count; i++)
            {
                object hub = hubCandidates[i];
                if (hub == null || injectedSet.Contains(hub)) continue;
                injectedSet.Add(hub);

                object speaker = api.GetNodeSpeaker(hub);
                object listener = api.GetNodeListener(hub);
                object replyNode = api.CreateDialogNode(doctorReplyText, speaker, listener);
                api.AddResponseChoice(replyNode, "Thank you, doctor.", null, null);
                api.AddResponseChoice(hub, line, TagDoctorHeal, replyNode);
                injectedCount++;
            }

            return injectedCount > 0;
        }

        private static void AddInitialGreetingNodes(UnderrailCompanionApi api, object root, List<object> targets)
        {
            if (api.IsDialogNode(root))
            {
                IList r = api.GetNodeResponses(root);
                if (r != null && r.Count > 0 && !targets.Contains(root))
                {
                    targets.Add(root);
                }
                return;
            }

            IList children = api.GetNodeChildren(root);
            if (children == null) return;
            for (int i = 0; i < children.Count; i++)
            {
                object ch = children[i];
                if (api.IsDialogNode(ch))
                {
                    IList r = api.GetNodeResponses(ch);
                    if (r != null && r.Count > 0 && !targets.Contains(ch))
                    {
                        targets.Add(ch);
                    }
                }
            }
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
