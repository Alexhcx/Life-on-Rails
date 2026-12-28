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

namespace GunslingerAlly
{
    internal static class GunslingerAllyDialogBuilder
    {
        public const string DialogModelName = "mod_human_companion";
        public const string ActorId = "mod_human_companion_actor";

        public const string TagRecruit = "mod_hc_recruit";
        public const string TagOpenGear = "mod_hc_open_gear";
        public const string TagFollow = "mod_hc_follow";
        public const string TagWait = "mod_hc_wait";
        public const string TagSwitchPlaces = "mod_hc_switch_places";
        public const string TagPassive = "mod_hc_passive";
        public const string TagAggressive = "mod_hc_aggressive";
        public const string TagDismissHome = "mod_hc_dismiss_home";
        public const string TagDoctorHeal = "mod_hc_doctor_heal";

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

        public static object BuildCompanionDialog(
            UnderrailCompanionApi api,
            GunslingerAllyConfig config,
            bool recruited,
            bool following,
            bool passive,
            int level,
            int curHp,
            int maxHp,
            string equippedWeaponName,
            string abilitiesSummary,
            string skillsSummary,
            string featsSummary,
            bool canOpenGearUi,
            bool anotherCompanionActive)
        {
            object playerActor;
            object npcActor;
            object dialog = api.CreateDialogModel(out playerActor, out npcActor, ActorId);

            if (!recruited)
            {
                string swapNote = anotherCompanionActive
                    ? "\r\n\r\n[Note: Bringing " + config.CompanionName + " along will send your current companion back to your quarters on SGS Level 5.]"
                    : string.Empty;

                string restrictions = DescribeRestrictions(config);
                string intro = string.Format(
                    "So, you are the new recruit? My name is {0}. I am a scout here at the SGS and I have been assigned to lend you a hand. Well, shall we go??" +
                    "\r\n\r\n[Archetype: {1} | {2}]{3}",
                    config.CompanionName,
                    config.Archetype,
                    restrictions,
                    swapNote);

                object root = api.CreateDialogNode(intro, npcActor, playerActor);
                api.SetDialogRoot(dialog, root);

                object recruitReply = api.CreateDialogNode(
                    "You've got yourself a partner. Let's check our gear and move out.",
                    npcActor, playerActor);
                api.AddResponseChoice(recruitReply, "Welcome aboard, " + config.CompanionName + ".", null, null);
                api.AddResponseChoice(root, "Let's go.", TagRecruit, recruitReply);

                api.AddResponseChoice(root, "Maybe later.", null, null);
                return dialog;
            }

            string modeText = (following ? "Following" : "Waiting") + ", " + (passive ? "Passive" : "Aggressive");
            string weaponText = string.IsNullOrEmpty(equippedWeaponName) ? "Unarmed" : equippedWeaponName;
            string statusLine = string.Format(
                "Ready when you are. What's the call?\n\n" +
                "[{0} ({1}) | Level {2} | HP: {3}/{4} | Weapon: {5} | Mode: {6}]",
                config.CompanionName, config.Archetype, level, curHp, maxHp, weaponText, modeText);

            if (!string.IsNullOrEmpty(abilitiesSummary))
            {
                statusLine += "\r\n[" + abilitiesSummary + "]";
            }
            if (!string.IsNullOrEmpty(skillsSummary))
            {
                statusLine += "\r\n[" + skillsSummary + "]";
            }
            if (!string.IsNullOrEmpty(featsSummary))
            {
                statusLine += "\r\n[Feats: " + featsSummary + "]";
            }
            statusLine += "\r\n[" + DescribeRestrictions(config) + "]";

            object recruitedRoot = api.CreateDialogNode(statusLine, npcActor, playerActor);
            api.SetDialogRoot(dialog, recruitedRoot);

            if (canOpenGearUi)
            {
                api.AddResponseChoice(recruitedRoot, "Let's check your equipment and inventory.", TagOpenGear, null);
            }

            if (api.HasSwitchPlaces)
            {
                api.AddResponseChoice(recruitedRoot, "Switch places with me.", TagSwitchPlaces, null);
            }

            if (following)
            {
                object waitReply = api.CreateDialogNode(
                    "\"Copy that. I'll hold position right here.\"",
                    npcActor, playerActor);
                api.AddResponseChoice(waitReply, "Stay sharp.", null, null);
                api.AddResponseChoice(recruitedRoot, "Wait right here.", TagWait, waitReply);
            }
            else
            {
                string followText = anotherCompanionActive
                    ? "Follow me. (Sends your current companion back to SGS Level 5.)"
                    : "Follow me.";
                object followReply = api.CreateDialogNode(
                    "\"Right behind you. Lead the way.\"",
                    npcActor, playerActor);
                api.AddResponseChoice(followReply, "Let's move.", null, null);
                api.AddResponseChoice(recruitedRoot, followText, TagFollow, followReply);
            }

            if (passive)
            {
                object aggroReply = api.CreateDialogNode(
                    "\"Weapons free. Anything hostile gets dropped.\"",
                    npcActor, playerActor);
                api.AddResponseChoice(aggroReply, "Good.", null, null);
                api.AddResponseChoice(recruitedRoot, "Engage enemies freely (Aggressive mode).", TagAggressive, aggroReply);
            }
            else
            {
                object passiveReply = api.CreateDialogNode(
                    "\"Understood — holding fire and staying low.\"",
                    npcActor, playerActor);
                api.AddResponseChoice(passiveReply, "Good.", null, null);
                api.AddResponseChoice(recruitedRoot, "Hold fire and stay out of fights (Passive mode).", TagPassive, passiveReply);
            }

            object dismissReply = api.CreateDialogNode(
                "\"Alright, I'll head back to " + config.HomeDescription + " and keep my gear ready if you need me.\"",
                npcActor, playerActor);
            api.AddResponseChoice(dismissReply, "See you at base.", null, null);
            api.AddResponseChoice(recruitedRoot, "Head back to " + config.HomeDescription + " for now.", TagDismissHome, dismissReply);

            api.AddResponseChoice(recruitedRoot, "Nothing right now. Let's keep moving.", null, null);

            return dialog;
        }

        private static string DescribeRestrictions(GunslingerAllyConfig config)
        {
            string weaponPart = (config.AllowedWeaponSubtypes != null && config.AllowedWeaponSubtypes.Count > 0)
                ? "Weapons: Pistols only"
                : "Weapons: Any";
            string armorPart = config.MaxArmorPenaltyPercent < 100
                ? string.Format("Max Armor Penalty: {0}%", config.MaxArmorPenaltyPercent)
                : "Armor: Any";
            return weaponPart + " | " + armorPart;
        }

        public static bool IsDoctorConversation(UnderrailCompanionApi api, object dialogModel, string dialogName, object speakerEntity)
        {
            if (dialogModel != null && DialogHasHealNode(api, dialogModel))
            {
                return true;
            }

            string resolvedDlgName = dialogName ?? (dialogModel != null ? api.GetDialogName(dialogModel) : null);
            if (!string.IsNullOrEmpty(resolvedDlgName) && MatchesDoctorKeyword(resolvedDlgName))
            {
                return true;
            }

            if (speakerEntity != null)
            {
                string entityName = api.GetEntityName(speakerEntity);
                if (!string.IsNullOrEmpty(entityName) && MatchesDoctorKeyword(entityName))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool MatchesDoctorKeyword(string text)
        {
            for (int i = 0; i < DoctorNameKeywords.Length; i++)
            {
                if (text.IndexOf(DoctorNameKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool DialogHasHealNode(UnderrailCompanionApi api, object dialogModel)
        {
            var visited = new HashSet<object>();
            var queue = new Queue<object>();
            object root = api.GetDialogRoot(dialogModel);
            if (root != null)
            {
                visited.Add(root);
                queue.Enqueue(root);
            }

            while (queue.Count > 0)
            {
                object node = queue.Dequeue();
                if (api.NodeHasHealAction(node)) return true;

                IList responses = api.GetNodeResponses(node);
                if (responses != null)
                {
                    for (int i = 0; i < responses.Count; i++)
                    {
                        object resp = responses[i];
                        if (resp == null) continue;
                        if (api.NodeHasHealAction(resp)) return true;
                        string respText = api.GetNodeEnglishText(resp);
                        if (!string.IsNullOrEmpty(respText) && MatchesAnyKeyword(respText, DoctorHealChoiceKeywords))
                        {
                            return true;
                        }
                        if (visited.Add(resp)) queue.Enqueue(resp);
                    }
                }

                IList nexts = api.GetNodeChildren(node);
                if (nexts != null)
                {
                    for (int i = 0; i < nexts.Count; i++)
                    {
                        object nxt = nexts[i];
                        if (nxt != null && visited.Add(nxt)) queue.Enqueue(nxt);
                    }
                }
            }

            return false;
        }

        public static bool IsDoctorServiceHubNode(UnderrailCompanionApi api, object node)
        {
            if (node == null) return false;
            IList responses = api.GetNodeResponses(node);
            if (responses == null || responses.Count == 0) return false;

            for (int i = 0; i < responses.Count; i++)
            {
                object resp = responses[i];
                if (resp == null) continue;
                if (api.NodeHasHealAction(resp) || api.NodeHasTradeAction(resp)) return true;

                string text = api.GetNodeEnglishText(resp);
                if (!string.IsNullOrEmpty(text) && MatchesAnyKeyword(text, DoctorHealChoiceKeywords))
                {
                    return true;
                }

                IList nexts = api.GetNodeChildren(resp);
                if (nexts != null)
                {
                    for (int j = 0; j < nexts.Count; j++)
                    {
                        object nxt = nexts[j];
                        if (nxt != null && (api.NodeHasHealAction(nxt) || api.NodeHasTradeAction(nxt)))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        public static bool IsInjectedDoctorChoice(UnderrailCompanionApi api, object respNode)
        {
            return string.Equals(api.GetChoiceTag(respNode) as string, TagDoctorHeal, StringComparison.Ordinal);
        }

        public static void RemoveInjectedDoctorChoices(UnderrailCompanionApi api, IEnumerable<object> hubNodes)
        {
            if (api == null || hubNodes == null) return;
            foreach (object hub in hubNodes)
            {
                if (hub == null) continue;
                IList responses = api.GetNodeResponses(hub);
                if (responses == null) continue;
                for (int i = responses.Count - 1; i >= 0; i--)
                {
                    if (IsInjectedDoctorChoice(api, responses[i]))
                    {
                        responses.RemoveAt(i);
                    }
                }
            }
        }

        public static bool InjectChoiceIntoServiceNode(
            UnderrailCompanionApi api,
            object hubNode,
            GunslingerAllyConfig config,
            bool companionIsDowned)
        {
            if (hubNode == null) return false;
            IList responses = api.GetNodeResponses(hubNode);
            if (responses == null) return false;

            for (int i = 0; i < responses.Count; i++)
            {
                if (IsInjectedDoctorChoice(api, responses[i]))
                {
                    return false;
                }
            }

            object speakerActor = api.GetNodeSpeaker(hubNode);
            object listenerActor = api.GetNodeListener(hubNode);
            if (speakerActor == null || listenerActor == null) return false;

            string replyText = companionIsDowned
                ? "The doctor quickly stabilizes " + config.CompanionName + " with fresh stims and patches their wounds. Within moments, " + config.CompanionName + " is back on their feet and ready for action."
                : "The doctor tends to " + config.CompanionName + "'s injuries with practiced efficiency. \"Good as new. Try not to let them take any more direct hits.\"";

            object healReply = api.CreateDialogNode(replyText, speakerActor, listenerActor);
            api.AddResponseChoice(healReply, "Actually, I wanted to ask you something else.", null, hubNode);
            api.AddResponseChoice(healReply, "Thank you, doctor.", null, null);

            string choiceLine = string.IsNullOrEmpty(config.DoctorHealDialogLine)
                ? "My companion is hurt! Can you treat them?"
                : config.DoctorHealDialogLine;
            if (companionIsDowned)
            {
                choiceLine += " [Revive " + config.CompanionName + "]";
            }
            else
            {
                choiceLine += " [Heal " + config.CompanionName + "]";
            }

            int insertIdx = FindDoctorChoiceInsertIndex(api, responses);
            api.InsertResponseChoice(hubNode, insertIdx, choiceLine, TagDoctorHeal, healReply);
            return true;
        }

        private static int FindDoctorChoiceInsertIndex(UnderrailCompanionApi api, IList responses)
        {
            if (responses == null || responses.Count == 0) return 0;

            for (int i = 0; i < responses.Count; i++)
            {
                object resp = responses[i];
                if (resp == null) continue;
                if (api.NodeHasHealAction(resp)) return i + 1;
                string text = api.GetNodeEnglishText(resp);
                if (!string.IsNullOrEmpty(text) && MatchesAnyKeyword(text, DoctorHealChoiceKeywords))
                {
                    return i + 1;
                }
                IList nexts = api.GetNodeChildren(resp);
                if (nexts != null)
                {
                    for (int j = 0; j < nexts.Count; j++)
                    {
                        if (nexts[j] != null && api.NodeHasHealAction(nexts[j]))
                        {
                            return i + 1;
                        }
                    }
                }
            }

            int lastIdx = responses.Count - 1;
            string lastText = api.GetNodeEnglishText(responses[lastIdx]);
            if (!string.IsNullOrEmpty(lastText) && MatchesAnyKeyword(lastText, ExitChoiceKeywords))
            {
                return lastIdx;
            }

            return responses.Count;
        }

        private static bool MatchesAnyKeyword(string text, string[] keywords)
        {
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
