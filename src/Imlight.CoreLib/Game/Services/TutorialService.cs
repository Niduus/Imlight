/*
 * Imlight
 * Copyright (C) 2025 Revive101
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Akka.Actor;
using Imcodec.CoreObject;
using Imcodec.MessageLayer.Generated;
using Imcodec.ObjectProperty;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;
using Imlight.CoreLib.Game.Results;
using Imlight.CoreLib.Shared.Character;
using Imlight.CoreLib.Shared.Items;
using Imlight.CoreLib.Shared.Networking;
using Imlight.CoreLib.Shared.Resources;
using Imlight.CoreLib.Shared.Packets;
using Imlight.CoreLib.WizardData.Collections;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Services;

internal sealed class TutorialService(SessionActor sessionActor) : MessageService(sessionActor) {

    private const string TUTORIAL_QUEST_NAME = "WC-TUT-C05-001";
    private const string TUTORIAL_INTRO_QUEST_NAME = "Tutorial_Intro";
    private const string TUTORIAL_INTRO_GOAL_NAME = "OnlyGoal";
    private const uint TUTORIAL_NAME_STRING_ID = 600062081;
    private const string TUTORIAL_EXTERIOR_ZONE_NAME_CONTENTS = "Tutorial_Exterior";
    private const string TUTORIAL_INTERIOR_ZONE_NAME_CONTENTS = "Tutorial_Interior";
    private const string TUTORIAL_HEALTH_REFILL_QUEST = "WC-TUT-C09-014";
    private const string TUTORIAL_MANA_REFILL_QUEST = "WC-TUT-C09-016";
    private const ulong AMBROSE_TEMPLATE_ID = 39394;
    private const ulong WALKING_AMBROSE_TEMPLATE_ID = 114120;
    private const double WALKING_AMBROSE_DESPAWN_SECONDS = 7.5;

    private static readonly Dictionary<string, string> s_goalEventPosts = new() {
        ["Despawn Malistaire"] = "DespawnM",
        ["Despawn Ambrose Inside"] = "DespawnAmbrose",
    };
    private static readonly string[] s_controlQuests = [
        "WC-TUT-C05-001", "WC-TUT-C08-001", "WC-TUT-C03-001", "WC-TUT-C03-002",
        "WC-TUT-C09-014", "WC-TUT-C09-016",
    ];
    private const uint INVENTORY_ADD_SERIALIZATION_FLAGS =
        (uint) (PropertyFlags.Prop_Transmit | PropertyFlags.Prop_AuthorityTransmit);
    private static readonly CoreObjectSerializer s_configureItemSerializer
        = new(behaviors: SerializerFlags.None);

    private readonly ObjectSerializer _serializer = new(
        Versionable: false,
        Behaviors: SerializerFlags.None
    );
    private readonly TutorialInfo _tutorialInfo = new() {
        m_tutorialNameID = TUTORIAL_NAME_STRING_ID,
        m_tutorialStage = 0,
    };

    internal static bool IsTutorialZone(string zoneName)
        => zoneName.Contains(TUTORIAL_EXTERIOR_ZONE_NAME_CONTENTS)
            || zoneName.Contains(TUTORIAL_INTERIOR_ZONE_NAME_CONTENTS);

    internal static Props Props(SessionActor parentActor)
        => Akka.Actor.Props.Create(() => new TutorialService(parentActor));

    // Echo the persisted stage back (recovery after a disconnect/relog): the in-memory stage starts at 0
    // for every new session, which would restart the client's tutorial script from the beginning.
    private void SeedTutorialStage(Wizard wizard) {
        if (wizard is not null && wizard.TutorialStage > _tutorialInfo.m_tutorialStage) {
            _tutorialInfo.m_tutorialStage = wizard.TutorialStage;
        }
    }

    private void PersistTutorialStage(Wizard wizard, int value) {
        if (wizard is null || wizard.TutorialStage == value) {
            return;
        }

        wizard.TutorialStage = value;
        WizardCollection.UpdateCharacterTutorialStage(wizard);
    }

    private void SendTutorialInfo() {
        if (!_serializer.Serialize(_tutorialInfo,
                                   PropertyFlags.Prop_Transmit | PropertyFlags.Prop_AuthorityTransmit,
                                   out var tutorialInfoBuffer)) {
            Logger.Error("Failed to serialize tutorial info");

            return;
        }

        var tutorialMsg = new GAME_5_PROTOCOL.MSG_TUTORIALS() {
            GlobalID = 1,
            Remove = 0,
            TutorialInfo = tutorialInfoBuffer
        };
        // Sent twice per retail captures: the client drops the first delivery on some attach paths.
        SendToSocket(tutorialMsg);
        SendToSocket(tutorialMsg);
    }

    internal sealed record SendSeededTutorialInfo;

    [MessageHandler(typeof(SendSeededTutorialInfo))]
    private void ReceiveSendSeededTutorialInfo() {
        var wizard = GetActiveWizard();
        if (wizard is null || !IsTutorialZone(wizard.Zone)) {
            return;
        }

        SeedTutorialStage(wizard);
        SendTutorialInfo();
    }

    [MessageHandler(typeof(GAME_5_PROTOCOL.MSG_ATTACH))]
    private void ReceivePostAttach(GAME_5_PROTOCOL.MSG_ATTACH msg) {
        // The wizard registers while AttachService handles MSG_ATTACH, so it is usually not available here yet.
        // Sending the unseeded stage 0 now would make the client script enter the tutorial from the beginning
        // (it acts on the first MSG_TUTORIALS it gets), and sending only at AttachComplete is too late on the
        // exterior attach (the client drops it while the zone is still loading, so the outside beats never run
        // and the script starts inside the tower instead). Send the seeded stage a beat later, once registered;
        // AttachComplete sends it again as before.
        var wizard = GetActiveWizard();
        if (wizard is null) {
            Context.System.Scheduler.ScheduleTellOnce(TimeSpan.FromMilliseconds(400), Self, new SendSeededTutorialInfo(), Self);

            return;
        }

        SeedTutorialStage(wizard);
        if (!IsTutorialZone(msg.ZoneName.ToString())) {
            return;
        }

        SendTutorialInfo();

        // We don't want to give the player the tutorial quest. The client's lua script handles that.
    }

    [MessageHandler(typeof(SERVICE_101_PROTOCOL.MSG_ATTACHCOMPLETE))]
    private void ReceiveAttachComplete(SERVICE_101_PROTOCOL.MSG_ATTACHCOMPLETE message) {
        var wizard = GetActiveWizard();
        if (wizard is null) {
            return;
        }

        // The starter kit lands on the first completed attach: in the tutorial zones, or on first
        // login anywhere when the tutorial is disabled. MSG_ATTACH is too early (AttachService
        // registers the wizard while handling it), so the grant cannot run there.
        if (IsTutorialZone(wizard.Zone) || ConfigurationManager.Settings["Character.TutorialDisabled"].AsBool()) {
            GrantStarterKitIfNeeded(wizard);
        }

        if (IsTutorialZone(wizard.Zone)) {
            // The duel draws from the equipped deck. A script that fast-forwards past the ConfigurePlayer beat
            // (recovery after a disconnect) never equips it, leaving the battle deck null; the empty-slot guards
            // make this a no-op once equipped. Gear cards stay out of the tutorial battle deck (CombatDuelSubCircle).
            EquipFirstStarterItem(wizard, EquipmentSlotType.Deck);
        }

        if (!IsTutorialZone(wizard.Zone)) {
            return;
        }

        SeedTutorialStage(wizard);
        SendTutorialInfo();
    }

    [MessageHandler(typeof(GAME_5_PROTOCOL.MSG_SERVERTUTORIALCOMMAND))]
    private void ReceiveServerTutorialCommand(GAME_5_PROTOCOL.MSG_SERVERTUTORIALCOMMAND msg) {
        // The tutorial is a client-side lua script (Root.wad Scripts/Tutorials) that drives every beat through
        // commands: add/remove quest, complete goal, post event, advance stage. The server executes, never directs.

        var wizard = GetActiveWizard();
        if (wizard is null) {
            Logger.Warning("Dropping tutorial command: wizard is not loaded yet.");

            return;
        }

        // Only allow tutorial commands inside the tutorial zones, and only before the tutorial quest is complete.
        if (!IsTutorialZone(wizard.Zone)) {
            return;
        }

        // Recovery: a wizard who disconnected after the control quest completed (e.g. mid-finale, at the
        // Malistaire meeting) relogs into the tutorial zone; the script still needs its terminal beats
        // (Teleport out, Skip) and stage tracking to finish cleanly, so those pass even though the quest is done.
        // The duel's round-1 grant goal ("player damage 1") must also pass while the tutorial intro is still
        // unfinished: C05-001 can complete (quest safety, or a previous session) before the duel, and blocking
        // the grant left the tutorial hand empty.
        string goalToComplete = msg.GoalToComplete;
        var tutorialFinished = wizard.HasCompletedQuest(TUTORIAL_QUEST_NAME)
            && wizard.HasCompletedQuest(TUTORIAL_INTRO_QUEST_NAME);
        if (tutorialFinished
            && goalToComplete is not ("Teleport" or "SkipTutorialGoal")
            && msg.Action != "Stage") {
            return;
        }

        var playerObj = GetActiveGameObject();

        // The fields are not mutually exclusive: the client packs QuestToAdd + GoalToComplete into one message.
        // Add must run first so the goal has an instance to resolve against.
        var commandSuccess = true;

        if (msg.QuestToAdd != string.Empty) {
            commandSuccess &= HandleCommandAddQuest(wizard, msg.QuestToAdd);

            // The C09-014/016 levers are ADD->REMOVE with no goal ever completed, so the health/mana refill
            // happens here on ADD.
            if (msg.QuestToAdd == TUTORIAL_HEALTH_REFILL_QUEST) {
                RefillHealth(wizard);
            }
            else if (msg.QuestToAdd == TUTORIAL_MANA_REFILL_QUEST) {
                RefillMana(wizard);
            }
        }
        if (msg.GoalToComplete != string.Empty) {
            commandSuccess &= HandleCommandCompleteGoal(wizard, playerObj, msg.GoalToComplete);
        }
        if (msg.QuestToRemove != string.Empty) {
            commandSuccess &= HandleCommandRemoveQuest(wizard, msg.QuestToRemove);
        }
        if (msg.EventToPost != string.Empty) {
            commandSuccess &= HandleCommandPostEvent(msg.EventToPost);
        }
        if (msg.Action != string.Empty) {
            commandSuccess &= HandleCommandAction(msg.Action, msg.Value);
        }

        if (!commandSuccess) {
            Logger.Error("Failed to process tutorial command:"
                + "QuestToAdd='{0}' "
                + "QuestToRemove='{1}' "
                + "GoalToComplete='{2}' "
                + "EventToPost='{3}' "
                + "ActionToPerform='{4}' ",
                Logger.Args(
                    msg.QuestToAdd,
                    msg.QuestToRemove,
                    msg.GoalToComplete,
                    msg.EventToPost,
                    msg.Action
                ));
        }
        else {
            Logger.Debug("Processed tutorial command successfully:"
                + "QuestToAdd='{0}', "
                + "QuestToRemove='{1}' "
                + "GoalToComplete='{2}' "
                + "EventToPost='{3}' "
                + "ActionToPerform='{4}' ",
                Logger.Args(
                    msg.QuestToAdd,
                    msg.QuestToRemove,
                    msg.GoalToComplete,
                    msg.EventToPost,
                    msg.Action
                ));
        }

        return;
    }

    private bool HandleCommandAction(string action, int value) {
        // Stage advances are client-driven; remember the stage so the next MSG_TUTORIALS (sent on zone attach)
        // echoes it back, otherwise the client restarts the tutorial from stage 0 after a zone reload.
        if (action == "Stage") {
            _tutorialInfo.m_tutorialStage = value;
            PersistTutorialStage(GetActiveWizard(), value);
            Logger.Information("Tutorial stage advanced to {0}", Logger.Args(value));

            return true;
        }

        Logger.Debug("Unknown tutorial action '{0}' (value {1}), ignoring.", Logger.Args(action, value));

        return true;
    }

    private static bool HandleCommandAddQuest(Wizard wizard, string questName) {
        // The client re-adds quests it already holds (add/remove flickers); re-adds are idempotent.
        if (wizard.QuestBehavior.CurrentQuestInstances.Any(q => q.QuestName == questName)) {
            return true;
        }

        var questTemplate = QuestTemplateCollection.GetQuestByName(questName);
        if (questTemplate == null) {
            Logger.Error("Tutorial quest template not found for '{0}'", Logger.Args(questName));

            return false;
        }

        var qInstance = new QuestInstance(questTemplate, wizard.CharId);

        return wizard.AddQuest(qInstance);
    }

    private bool HandleCommandRemoveQuest(Wizard wizard, string questName) {
        RemoveQuestAndClearFromJournal(wizard, questName);

        // Removing an absent quest is a harmless no-op.
        return true;
    }

    private void RemoveQuestAndClearFromJournal(Wizard wizard, string questName) {
        var instance = wizard.QuestBehavior.CurrentQuestInstances.FirstOrDefault(q => q.QuestName == questName);
        var questId = instance?.ID ?? 0;
        wizard.RemoveQuest(questName);

        if (questId != 0) {
            QuestService.ForgetHelperQuest(wizard.CharId, questId);
            SendToSocket(new QUEST_MESSAGES_52_PROTOCOL.MSG_REMOVEQUEST {
                QuestID = questId,
            });
        }
    }

    private bool HandleCommandCompleteGoal(Wizard wizard,
                                           CoreObject playerObj,
                                           string goalName) {
        // Skip: the client fires this when the player presses the Skip button. Mark the tutorial done, clear
        // the control quests so none leak into the normal world, and move the player to the headmaster's office.
        if (goalName == "SkipTutorialGoal") {
            _tutorialInfo.m_tutorialStage = 99;
            PersistTutorialStage(wizard, 99);
            RemoveControlQuests(wizard);
            CompleteTutorialIntro(wizard, playerObj);
            EquipStarterWandAndDeck(wizard);
            Teleport(ConfigurationManager.Settings["Character.StartingZone"]);

            return true;
        }

        // Teleport: the finale (stage 8) fires this then blocks on OnTeleported; the server must move the
        // player out of the tutorial interior. The intro's school spell lives in OnlyGoal's results, which
        // this beat never completes on its own - run it here (as the Skip path does) or the wizard finishes
        // the tutorial without their school's first spell (Thunder Snake for Storm, and so on).
        if (goalName == "Teleport") {
            RemoveControlQuests(wizard);
            CompleteTutorialIntro(wizard, playerObj);
            EquipStarterWandAndDeck(wizard);
            Teleport(ConfigurationManager.Settings["Character.StartingZone"]);

            return true;
        }

        // ConfigurePlayer: right after firing this the client blocks on OnItemAddedToInventory waiting for an
        // inventory item. C08-001's goals are not active, so the goal lookup below would never unblock it.
        if (goalName == "ConfigurePlayer") {
            SendConfigurePlayerInventoryAdd(wizard);

            return true;
        }

        // Transplant Player: a cinematic-only beat with no template goal. The client expects the server to
        // reposition the player in-zone to the vantage point facing Ambrose's walk.
        if (goalName == "Transplant Player") {
            InZoneTeleport(wizard, 51.59f, -194.80f, 0.02f, 2.77f);

            return true;
        }

        // Walk Ambrose: despawn the stationary Ambrose now so he and the walking one never overlap, then fall
        // through to the normal goal path that posts WalkAmbrose (the client spawns the walking Ambrose).
        if (goalName == "Walk Ambrose") {
            DespawnTutorialObject(AMBROSE_TEMPLATE_ID, 0);
            DespawnTutorialObject(WALKING_AMBROSE_TEMPLATE_ID, WALKING_AMBROSE_DESPAWN_SECONDS);
        }

        // Trigger Wand Effect: the wand glare beat. The starter wand and deck were granted at character
        // creation, so only the glare event is needed.
        if (goalName == "Trigger Wand Effect") {
            HandleCommandPostEvent("WandFX");

            return true;
        }

        // End-of-tutorial trigger beats: post the zone event the interior trigger listens for.
        if (s_goalEventPosts.TryGetValue(goalName, out var eventName)) {
            HandleCommandPostEvent(eventName);

            return true;
        }

        // Tutorial_Intro may never have been added as an instance (the script completes OnlyGoal directly);
        // CompleteTutorialIntro adds it if missing and runs the school-spell grant.
        if (goalName == TUTORIAL_INTRO_GOAL_NAME) {
            var learned = CompleteTutorialIntro(wizard, playerObj);
            if (learned) {
                EquipStarterWandAndDeck(wizard);
            }

            return learned;
        }

        // We need to find the quest that contains this goal.
        // We can search the player for quest/goal instances, as they do carry a name.
        var allWizardQuestInstances = wizard.QuestBehavior.CurrentQuestInstances;
        var goalInstance = allWizardQuestInstances
            .SelectMany(q => q.GoalProgress, (quest, goal) => new { quest, goal })
            .FirstOrDefault(x => x.goal.GoalName == goalName);

        if (goalInstance != null) {
            // We can remove it from the Wizard, but we need to post the completion events as well.
            var removeSuccess = wizard.CompleteQuestGoal(goalInstance.quest.QuestName, goalName);

            // We need the actual goal instance template to get the completion results.
            var questTemplate = QuestTemplateCollection.GetQuestByName(goalInstance.quest.QuestName);
            if (questTemplate == null) {
                Logger.Error("Tutorial quest template not found");

                return false;
            }

            // Find the goal template within the quest template.
            var goalTemplate = questTemplate.m_goals
                .FirstOrDefault(g => g.m_goalName == goalName);
            if (goalTemplate == null) {
                Logger.Error("Tutorial goal template not found");

                return false;
            }

            // The pip goals carry their count in the goal's tally counter: the pip result types have no
            // fields, so the template's m_tallyCounter.m_count is the data source.
            if (goalName.Equals("Give 3 pips to player", StringComparison.OrdinalIgnoreCase)
                || goalName.Equals("give 4 pips to player", StringComparison.OrdinalIgnoreCase)) {
                var pipCount = goalTemplate.m_tallyCounter?.m_count ?? 0;
                if (pipCount > 0) {
                    SessionActor.ActorRef.Tell(new TUTORIAL_108_PROTOCOL.MSG_TUTORIALGRANTPIPS { Count = pipCount });
                }
            }

            ResultDispatcher.ExecuteResults(
                actorContext: Context,
                results: goalTemplate.m_completeResults,
                playerRef: SessionActor.ActorRef,
                playerObj: playerObj,
                questName: goalInstance.quest.QuestName,
                goalName: goalInstance.goal.GoalName,
                zoneActor: SessionActor.GetZoneActor()
            );

            // The intro quest is the shared finale for the tutorial and the skip flow;
            // the starter wand and deck must be equipped in both.
            if (goalInstance.quest.QuestName == TUTORIAL_INTRO_QUEST_NAME) {
                EquipStarterWandAndDeck(wizard);
                FinishTutorialIntroQuest(wizard);
            }

            return removeSuccess;
        }

        // Client-only cinematic beats (e.g. "StopRain") have no template goal; acknowledge them as no-op successes.
        Logger.Debug("Tutorial goal '{0}' not found on any active quest (client-only beat, ignoring).",
            Logger.Args(goalName));

        return true;
    }

    private bool HandleCommandPostEvent(string eventName) {
        ZoneBroadcastNoPlayers(new ZONE_102_PROTOCOL.MSG_POSTEVENT {
            EventName = eventName,
            PlayerActor = SessionActor.ActorRef
        });

        return true;
    }

    private void RefillHealth(Wizard wizard) {
        var full = wizard.GameStats.m_baseHitpoints;
        var clientMax = wizard.GameStats.GetClientTypeAlternative().m_baseHitpoints;
        wizard.UpdateHealth(full);
        SendToSocket(new WIZARD_12_PROTOCOL.MSG_UPDATEHEALTH {
            CharacterID = wizard.GameObjectID,
            NewHealth = full,
            NewHealthMax = clientMax,
        });
    }

    private void RefillMana(Wizard wizard) {
        var full = wizard.GameStats.m_baseMana;
        var clientMax = wizard.GameStats.GetClientTypeAlternative().m_baseMana;
        wizard.UpdateMana(full);
        SendToSocket(new WIZARD_12_PROTOCOL.MSG_UPDATEMANA {
            Mana = full,
            MaxMana = clientMax,
        });
    }

    private void RemoveControlQuests(Wizard wizard) {
        foreach (var questName in s_controlQuests) {
            RemoveQuestAndClearFromJournal(wizard, questName);
        }
    }

    private bool CompleteTutorialIntro(Wizard wizard, CoreObject playerObj) {
        // Already done (the script's OnlyGoal beat ran before the Teleport beat): the school spell and refills are
        // given once only.
        if (wizard.HasCompletedQuest(TUTORIAL_INTRO_QUEST_NAME)) {
            return true;
        }

        // Skippers never run the client's end-of-tutorial flow, so complete Tutorial_Intro here:
        // OnlyGoal's results are the school spell (ResLearnSpell, school-gated) plus the refills.
        if (!wizard.QuestBehavior.CurrentQuestInstances.Any(q => q.QuestName == TUTORIAL_INTRO_QUEST_NAME)) {
            var introTemplate = QuestTemplateCollection.GetQuestByName(TUTORIAL_INTRO_QUEST_NAME);
            if (introTemplate is null) {
                Logger.Error("Tutorial intro quest template not found for '{0}'", Logger.Args(TUTORIAL_INTRO_QUEST_NAME));

                return false;
            }

            wizard.AddQuest(new QuestInstance(introTemplate, wizard.CharId));
        }

        var instance = wizard.QuestBehavior.CurrentQuestInstances
            .FirstOrDefault(q => q.QuestName == TUTORIAL_INTRO_QUEST_NAME);
        var goalInstance = instance?.GoalProgress.FirstOrDefault(g => g.GoalName == TUTORIAL_INTRO_GOAL_NAME);
        if (goalInstance is null) {
            return false;
        }

        var removeSuccess = wizard.CompleteQuestGoal(TUTORIAL_INTRO_QUEST_NAME, TUTORIAL_INTRO_GOAL_NAME);

        var questTemplate = QuestTemplateCollection.GetQuestByName(TUTORIAL_INTRO_QUEST_NAME);
        var goalTemplate = questTemplate?.m_goals.FirstOrDefault(g => g.m_goalName == TUTORIAL_INTRO_GOAL_NAME);
        if (goalTemplate is null) {
            return false;
        }

        ResultDispatcher.ExecuteResults(
            actorContext: Context,
            results: goalTemplate.m_completeResults,
            playerRef: SessionActor.ActorRef,
            playerObj: playerObj,
            questName: TUTORIAL_INTRO_QUEST_NAME,
            goalName: TUTORIAL_INTRO_GOAL_NAME,
            zoneActor: SessionActor.GetZoneActor()
        );
        FinishTutorialIntroQuest(wizard);

        return removeSuccess;
    }

    /// <summary>
    /// Tutorial_Intro has one goal and no goal logic, so nothing completed the quest itself: it stayed among
    /// the current quests after the tutorial and showed in the quest book as a blank card. Complete it once
    /// its goal is done.
    /// </summary>
    private static void FinishTutorialIntroQuest(Wizard wizard) {
        var instance = wizard.QuestBehavior.CurrentQuestInstances
            .FirstOrDefault(q => q.QuestName == TUTORIAL_INTRO_QUEST_NAME);
        if (instance is not null && instance.GoalProgress.All(g => g.IsGoalCompleted())) {
            wizard.CompleteQuest(TUTORIAL_INTRO_QUEST_NAME);
        }
    }

    private void EquipStarterWandAndDeck(Wizard wizard) {
        // The starter kit is config-driven, so resolve the wand and deck by slot rather
        // than template ID; equip only the first instance of each.
        EquipFirstStarterItem(wizard, EquipmentSlotType.Weapon);
        EquipFirstStarterItem(wizard, EquipmentSlotType.Deck);
    }

    private void EquipFirstStarterItem(Wizard wizard, EquipmentSlotType slotType) {
        var item = wizard.InventoryBehavior.Items.FirstOrDefault(item => {
            var template = ItemHelper.GetItemTemplate(item);
            if (template is null) {
                return false;
            }

            return ItemHelper.GetItemSlot(template)?.SlotType == slotType;
        });
        if (item is null || wizard.EquipmentBehavior.HasItemEquipped(item.m_globalID)
            || wizard.EquipmentBehavior.GetItemInSlot(slotType) is not null) {
            return;
        }

        EquipStarterItem(wizard, item, slotType);
    }

    private void EquipStarterItem(Wizard wizard, WizClientObjectItem item, EquipmentSlotType slotType) {
        // Move the item into its slot; this also informs the spellbook for decks and
        // persists the change.
        if (!wizard.InventoryToEquipmentTransfer(item.m_globalID, out var equipEffects, out _)) {
            Logger.Warning("Starter equip failed for item {0} on {1}.",
                Logger.Args(item.m_globalID.Full, wizard.PlayerNameBehavior.GetWizardName()));

            return;
        }

        // The client never asked for this equip, so confirm it explicitly.
        SendEquipItem(item, slotType.ToString());
        SendAddEffects(equipEffects);
    }

    private void SendEquipItem(WizClientObjectItem item, string slotName) {
        SendToSocket(new GAME_5_PROTOCOL.MSG_EQUIPITEM {
            ItemID = item.m_globalID,
            SlotName = slotName,
            IsEquip = 1,
        });

        var pubItem = ItemHelper.GetPublicItem(item);
        if (!s_configureItemSerializer.Serialize(pubItem, 1, out var serializedPubItem)) {
            Logger.Error("Failed to serialize starter item {0} for equip broadcast.",
                Logger.Args(item.m_globalID.Full));

            return;
        }

        var gameObject = GetActiveGameObject();
        if (gameObject is not null) {
            ZoneBroadcast(new GAME_5_PROTOCOL.MSG_EQUIPMENTBEHAVIOR_PUBLICEQUIPITEM {
                GlobalID = gameObject.m_globalID,
                SerializedInfo = serializedPubItem,
            }, false);
        }
    }

    private void SendAddEffects(List<GameEffectBase> effects) {
        if (effects is null || effects.Count == 0) {
            return;
        }

        var gameObjectId = GetActiveGameObject()?.m_globalID ?? 0;
        var flags = PropertyFlags.Prop_Transmit | PropertyFlags.Prop_AuthorityTransmit;
        foreach (var effect in effects) {
            if (!s_configureItemSerializer.Serialize(effect, flags, out var serializedEffect)) {
                Logger.Error("Failed to serialize starter item effect {0}.",
                    Logger.Args(effect.m_effectNameID));

                continue;
            }

            SendToSocket(new GAME_5_PROTOCOL.MSG_ADDEFFECT {
                GameObjectID = gameObjectId,
                EffectData = serializedEffect,
            });
        }
    }

    private void InZoneTeleport(Wizard wizard, float x, float y, float z, float yaw) {
        var teleport = new GAME_5_PROTOCOL.MSG_SERVERTELEPORT {
            Direction = (byte) Math.Round(yaw / Math.PI / 2 * 250),
            LocationX = (ushort) (short) Math.Round(x / 4),
            LocationY = (ushort) (short) Math.Round(y / 4),
            LocationZ = (ushort) (short) Math.Round(z / 4),
            MobileID = wizard.GameObject.m_nMobileID,
        };
        TellOtherServices(new ZONE_102_PROTOCOL.MSG_ZONEBROADCAST {
            Sender = SessionActor.ActorRef,
            Message = teleport,
            Selfless = false,
        });
    }

    private void DespawnTutorialObject(ulong templateId, double delaySeconds) {
        var zoneActor = SessionActor.GetZoneActor();
        if (zoneActor is null) {
            Logger.Warning("Cannot despawn tutorial object {0}: no zone actor.", Logger.Args(templateId));

            return;
        }

        var despawnMsg = new ZONE_102_PROTOCOL.MSG_ZONEBROADCAST {
            Messages = [new ZONE_102_PROTOCOL.MSG_REMOVEOBJECT {
                TemplateID = templateId,
            }],
            Targets = ZoneBroadcastTarget.Objects | ZoneBroadcastTarget.Paths,
        };

        if (delaySeconds <= 0) {
            zoneActor.Tell(despawnMsg, SessionActor.ActorRef);
        }
        else {
            Context.System.Scheduler.ScheduleTellOnce(TimeSpan.FromSeconds(delaySeconds), zoneActor, despawnMsg,
                SessionActor.ActorRef);
        }
    }

    private void GrantStarterKitIfNeeded(Wizard wizard) {
        if (wizard is null || wizard.InventoryBehavior.Items.Count > 0) {
            return;
        }

        var templateIds = ConfigurationManager.Settings["Character.DefaultItems"].AsList()
            .Select(id => ulong.TryParse(id, out var parsed) ? parsed : 0)
            .Where(id => id > 0)
            .ToArray();
        var adeptIds = AdeptStarterGear.TemplateIdsFor(wizard.MagicSchoolBehavior.MagicSchool);
        if (adeptIds.Length > 0) {
            // The game puts the kit's wand on by itself when the tutorial ends, which took the Adept wand off, so
            // the kit's wands stay out.
            templateIds = templateIds.Where(id => !IsWeapon(id)).ToArray();
        }

        if (templateIds.Length == 0 && adeptIds.Length == 0) {
            return;
        }

        // Character creation fills the base pools before the first starter gear is equipped.
        // Preserve their full state through this one grant, without healing an existing
        // injured wizard or a wizard returning to the tutorial.
        var healthWasFull = wizard.GameStats.m_currentHitpoints >= wizard.GameStats.m_baseHitpoints;
        var manaWasFull = wizard.GameStats.m_currentMana >= wizard.GameStats.m_baseMana;
        var grantedItems = templateIds.Length > 0 ? wizard.GrantStarterItems(templateIds) : [];
        // A batch of its own: the kit already fills most of the 16 items RavenDB saves at once.
        var adeptItems = new List<WizClientObjectItem>();
        if (adeptIds.Length > 0) {
            try {
                adeptItems = wizard.GrantStarterItems(adeptIds, withDefaultPet: false);
                grantedItems.AddRange(adeptItems);
            }
            catch (Exception ex) {
                Logger.Error("Could not give {0} the Adept starter gear: {1}",
                    Logger.Args(wizard.PlayerNameBehavior.GetWizardName(), ex.Message));
            }
        }

        Randomization.Randomizer.PutStartingSpellsInDeck(wizard, grantedItems);
        FillAdeptDeck(wizard, adeptItems, grantedItems);
        Logger.Information("Granted starter kit ({0} items) to {1}.",
            Logger.Args(grantedItems.Count, wizard.PlayerNameBehavior.GetWizardName()));

        // The attach payload (which carries the inventory) was already sent by the time this
        // runs, so push each item to the client explicitly or the kit stays invisible this session.
        foreach (var item in grantedItems) {
            SendInventoryAdd(wizard, item);
        }

        // In the tutorial the deck goes on right away: the scripted duel draws from the equipped deck, and with
        // nothing equipped the battle deck comes up null (no cards to cast). Gear cards stay out of the tutorial
        // battle deck (CombatDuelSubCircle), so they never crowd out the cards the script hands out.
        if (IsTutorialZone(wizard.Zone)) {
            EquipFirstStarterItem(wizard, EquipmentSlotType.Deck);
        }

        // The Adept set and Ghulture go on right away. The starter wand and deck equipped at the end of the tutorial
        // only fill an empty slot, so the Adept wand and deck stay on.
        foreach (var item in adeptItems) {
            try {
                var template = ItemHelper.GetItemTemplate(item);
                var slotType = template is null ? null : ItemHelper.GetItemSlot(template)?.SlotType;
                if (slotType is not null) {
                    EquipStarterItem(wizard, item, slotType.Value);
                }
            }
            catch (Exception ex) {
                Logger.Error("Could not put Adept starter item {0} on {1}: {2}",
                    Logger.Args(item.m_templateID, wizard.PlayerNameBehavior.GetWizardName(), ex.Message));
            }
        }

        if (grantedItems.Count > 0) {
            if (healthWasFull && wizard.GameStats.m_currentHitpoints < wizard.GameStats.m_baseHitpoints) {
                RefillHealth(wizard);
            }
            if (manaWasFull && wizard.GameStats.m_currentMana < wizard.GameStats.m_baseMana) {
                RefillMana(wizard);
            }
        }

        if (adeptItems.Count > 0) {
            // Off the mount indoors, like equipping one by hand.
            TellOtherServices(new ZONE_102_PROTOCOL.MSG_ENFORCEINTERIORMOUNT());
        }
    }

    private static bool IsWeapon(ulong templateId) {
        try {
            return CoreObjectFactory.GetCoreTemplate(templateId) is WizItemTemplate template
                   && ItemHelper.GetItemSlot(template)?.SlotType == EquipmentSlotType.Weapon;
        }
        catch (InvalidOperationException) {
            return false;
        }
    }

    /// <summary>
    /// The Adept deck comes empty, so it takes the starter deck's spells and every spell the wizard knows; it is the
    /// deck worn from the start.
    /// </summary>
    private static void FillAdeptDeck(Wizard wizard, List<WizClientObjectItem> adeptItems,
                                      List<WizClientObjectItem> grantedItems) {
        var adeptDeck = adeptItems.FirstOrDefault(item => CoreObjectFactory.FindBehaviorInstance<DeckBehavior>(item, out _));
        if (adeptDeck is null || !CoreObjectFactory.FindBehaviorInstance<DeckBehavior>(adeptDeck, out var adeptBehavior)) {
            return;
        }

        try {
            var spellIds = new List<uint>();
            foreach (var item in grantedItems) {
                if (item != adeptDeck && CoreObjectFactory.FindBehaviorInstance<DeckBehavior>(item, out var deck)) {
                    spellIds.AddRange((deck.m_spellList ?? []).Select(entry => entry.m_templateID));
                }
            }

            foreach (var id in spellIds.Distinct().ToArray()) {
                if (CoreObjectFactory.GetCoreTemplate(id) is SpellTemplate { m_Treasure: false }
                        && !wizard.SpellbookBehavior.LearnedSpellTemplateIds.Contains(id)
                        && Imlight.CoreLib.Game.Spells.SpellFactory.GetSpell(id) is { } spell) {
                    wizard.LearnSpell(spell);
                }
            }

            var inDeck = (adeptBehavior.m_spellList ?? []).Select(entry => entry.m_templateID).ToHashSet();
            foreach (var id in spellIds.Concat(wizard.SpellbookBehavior.LearnedSpellTemplateIds.ToArray())) {
                if (CoreObjectFactory.GetCoreTemplate(id) is SpellTemplate { m_Treasure: false } && inDeck.Add(id)) {
                    wizard.AddSpellToDeck(id, adeptDeck.m_globalID);
                }
            }
        }
        catch (Exception ex) {
            Logger.Error("Could not put the starting spells in {0}'s Adept deck: {1}",
                Logger.Args(wizard.PlayerNameBehavior.GetWizardName(), ex.Message));
        }
    }

    private void SendInventoryAdd(Wizard wizard, WizClientObjectItem item) {
        if (!s_configureItemSerializer.Serialize(item, INVENTORY_ADD_SERIALIZATION_FLAGS, out var serializedItem)) {
            Logger.Error("Failed to serialize starter kit item {0} for inventory-add.",
                Logger.Args(item.m_globalID.Full));

            return;
        }

        SendToSocket(new GAME_5_PROTOCOL.MSG_INVENTORYBEHAVIOR_ADDITEM {
            GlobalID = wizard.GameObjectID,
            SerializedItem = serializedItem,
        });
    }

    private void SendConfigurePlayerInventoryAdd(Wizard wizard) {
        // The script blocks on OnItemAddedToInventory for the deck it is about to equip; re-add the deck
        // specifically. (The kit's first item is a QA hat, which never unblocks it, and the duel then starts
        // with no deck equipped.) Equipping it server-side too keeps the battle deck right even if the script's
        // own equip never fires; the empty-slot guard makes a double equip a no-op.
        var sent = false;
        foreach (var item in wizard.InventoryBehavior.Items) {
            var template = ItemHelper.GetItemTemplate(item);
            if (ItemHelper.GetItemSlot(template)?.SlotType == EquipmentSlotType.Deck) {
                SendInventoryAdd(wizard, item);
                sent = true;
            }
        }

        if (!sent) {
            var kitItem = wizard.InventoryBehavior.Items.FirstOrDefault();
            if (kitItem is null) {
                Logger.Warning("ConfigurePlayer: no inventory item to re-add; the client may stay blocked.");

                return;
            }

            SendInventoryAdd(wizard, kitItem);
        }

        EquipFirstStarterItem(wizard, EquipmentSlotType.Deck);
    }

}