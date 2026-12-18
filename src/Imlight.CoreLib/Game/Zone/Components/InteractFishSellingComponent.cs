/*
 * Imlight
 * Copyright (C) 2026 Niduus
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
 *
 * ========================================================================
 * INTERACT FISH SELLING
 * ========================================================================
 *
 * PURPOSE:
 * Gives Lucky Hookline, and every shop vendor while [Fishing] SellFishAtAllShops is on (off by default), the game's "Sell Fish" option
 * (FishSellingOption). Picking it opens the game's fish seller window; FishingService answers the window's basket
 * request and its Sell button (MSG_SELLFISHREQUEST).
 * Lucky Hookline also offers "Catch of the Day" (FishCatchOfTheDayOption), "Fishing Tournament" (FishTournamentOption)
 * and the tournament leaderboard (FishTournamentLeaderboardOption), which open the game's own windows for them
 * (Game/Fishing/FishingDays and FishTournaments).
 */

using System.Collections.Generic;
using System.Linq;
using Akka.Actor;
using Imcodec.MessageLayer.Generated;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;
using Imlight.CoreLib.Game.Fishing;
using Imlight.CoreLib.Game.Services;
using Imlight.CoreLib.Game.WizBang;
using Imlight.CoreLib.Game.Zone.Core;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Zone.Components;

internal sealed class InteractFishSellingComponent(ZoneEntity entity) : ZoneEntityComponent(entity), IServiceComponent, IComponentFactory {

    public string ServiceName     => "FishSellingService";
    public string NpcIcon         => null;
    public string NpcNameKey      => null;
    public string NpcTextKey      => null;
    public WizBangs WizBang       => WizBangs.SellFish;
    public string StateName       => "Shop";
    public string InteractWizBang => "Registrar";
    public string DisplayKey      => "GUI_SellFish";

    public static bool ShouldAttachToEntity(CoreTemplate template)
        => FishingSettings.Enabled
        && template is GameObjectTemplate goTemplate
        && goTemplate.m_behaviors.Any(x => x is NPCBehaviorTemplate)
        && (IsFishingNpc(goTemplate) || (FishingSettings.SellAtShops && InteractVendorComponent.ShouldAttachToEntity(goTemplate)));

    /// <summary>Lucky Hookline, the fisherman in the Commons (and at the party room).</summary>
    internal static bool IsFishingNpc(GameObjectTemplate template)
        => InteractTrainerComponent.TestTrainerKindOf(template) == InteractTrainerComponent.TestTrainerKind.Fishing;

    /// <summary>Whether this NPC offers fish selling to a wizard right now: always beside a trainer's spell list, never inside it.</summary>
    internal static bool Offers(ZoneEntity entity, Wizard wizard)
        => wizard is not null && entity.GetComponentOfType<InteractFishSellingComponent>() is not null;

    public IEnumerable<ServiceOptionBase> GetServiceOptions(Wizard wizard) {
        if (InteractTrainerComponent.IsShowingSpellOptions(Entity, wizard)) {
            return [];
        }

        var options = new List<ServiceOptionBase> {
            new FishSellingOption {
                m_displayKey = DisplayKey,
                m_iconKey = "SellFish",
                m_serviceName = ServiceName,
            },
        };

        // The day's fish and the week's tournament are told by the fisherman, not by every shop that buys fish.
        if (Entity.Template is GameObjectTemplate template && IsFishingNpc(template)) {
            if (FishingDays.CatchOfTheDayOn) {
                options.Add(new FishCatchOfTheDayOption { m_displayKey = "Fishing_00000194", m_iconKey = "SellFish", m_serviceName = ServiceName });
            }

            if (FishingDays.TournamentsOn) {
                options.Add(new FishTournamentOption { m_displayKey = "Fishing_00000202", m_iconKey = "SellFish", m_serviceName = ServiceName });
                options.Add(new FishTournamentLeaderboardOption { m_displayKey = "Fishing_00000206", m_iconKey = "GuildAchievements", m_serviceName = ServiceName });
            }
        }

        return options;
    }

    public void OnServiceInteraction(IActorRef playerActor, Wizard playerCharacter, CoreObject playerObject, uint serviceOptionIndex) {
        if (playerCharacter is null) {
            return;
        }

        // Only the window that was picked opens. A click that no longer names one of these choices (the menu the game
        // showed was older than this one, or the trainer's spell list was up) opened the fish seller every time, so a
        // pick of Catch of the Day or the tournament could land in Sell Fish (issue #1782). It gets the menu back instead.
        var options = GetServiceOptions(playerCharacter).ToList();
        if (serviceOptionIndex >= options.Count) {
            Logger.Warning("Fish selling: {0} picked choice {1} of {2} at {3}; showing the menu again.",
                Logger.Args(playerCharacter.CharId, serviceOptionIndex, options.Count,
                    Entity.Info?.m_zoneTag is { Length: > 0 } tag ? tag : Entity.ActiveGameObject.m_debugName.ToString()));
            Entity.GetComponentOfType<InteractServiceMementoComponent>()?.ShowServiceOptions(playerActor);

            return;
        }

        var picked = options[(int) serviceOptionIndex];
        var npc = Entity.ActiveGameObject.m_globalID.Full;
        switch (picked) {
            case FishCatchOfTheDayOption:
                playerActor.Tell(new WIZARDHOUSING_50_PROTOCOL.MSG_CATCHOFTHEDAYOPEN {
                    GlobalID = npc,
                    FishTemplateID = FishingDays.CatchOfTheDay,
                    CatchOfTheDayBonus = (uint) FishingDays.BonusToday(playerCharacter.FishingBehavior),
                });

                return;
            case FishTournamentOption: {
                var (fish, whoppers) = FishTournaments.FishOf(FishingDays.WeekEnd());
                playerActor.Tell(new WIZARDHOUSING_50_PROTOCOL.MSG_FISHTOURNAMENTOPEN {
                    GlobalID = npc,
                    FishTemplateID = fish,
                    FishSizeTarget = whoppers ? 1u : 0u,
                });

                return;
            }
            case FishTournamentLeaderboardOption:
                playerActor.Tell(new WIZARDHOUSING_50_PROTOCOL.MSG_FISHTOURNAMENTLEADERBOARDOPEN {
                    ThisWeeksExpireTime = FishingDays.WeekEnd(),
                    LastWeeksExpireTime = FishingDays.WeekEnd(1),
                });

                return;
            case not FishSellingOption:
                return;
        }

        // The seller window prices the Catch of the Day itself: three times, plus the bonus it is sent.
        playerActor.Tell(new WIZARDHOUSING_50_PROTOCOL.MSG_SELLFISHOPEN {
            GlobalID = npc,
            FishTemplateID = FishingDays.CatchOfTheDay,
            CatchOfTheDayBonus = (uint) FishingDays.BonusToday(playerCharacter.FishingBehavior),
        });
        // The window lists the basket the game was last sent, so it gets the basket as it is now.
        playerActor.Tell(FishingService.BasketMessage(playerCharacter));
    }

}
