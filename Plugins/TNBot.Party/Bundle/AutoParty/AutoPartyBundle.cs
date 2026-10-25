using System;
using System.Collections.Generic;
using System.Linq;
using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Event;
using TNBot.Core.Objects.Party;
using TNBot.Core.Objects.Spawn;
using TNBot.Party.Bundle.PartyMatching.Objects;

namespace TNBot.Party.Bundle.AutoParty;

internal class AutoPartyBundle
{
    /// <summary>
    ///     Last tick for checking party members
    /// </summary>
    private int _lastPartyListingCacheTick;

    /// <summary>
    ///     Last tick for checking party members
    /// </summary>
    private int _lastTick;

    /// <summary>
    ///     Party entiries cache
    /// </summary>
    private List<PartyEntry> _partyEntriesCache;

    /// <summary>
    ///     Initialize this instance
    /// </summary>
    public AutoPartyBundle()
    {
        EventManager.SubscribeEvent("OnTick", OnTick);
    }

    /// <summary>
    ///     Gets or sets the configuration.
    /// </summary>
    /// <value>
    ///     The configuration.
    /// </value>
    public AutoPartyConfig Config { get; set; }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        Config = new AutoPartyConfig
        {
            PlayerList = PlayerConfig.GetArray<string>("TNBot.Party.AutoPartyList"),
            InviteAll = PlayerConfig.Get<bool>("TNBot.Party.InviteAll"),
            AcceptAll = PlayerConfig.Get<bool>("TNBot.Party.AcceptAll"),
            AcceptFromList = PlayerConfig.Get<bool>("TNBot.Party.AcceptList"),
            InviteFromList = PlayerConfig.Get<bool>("TNBot.Party.InviteList"),
            OnlyAtTrainingPlace = PlayerConfig.Get<bool>("TNBot.Party.AtTrainingPlace"),
            ExperienceAutoShare = PlayerConfig.Get<bool>("TNBot.Party.EXPAutoShare", true),
            ItemAutoShare = PlayerConfig.Get<bool>("TNBot.Party.ItemAutoShare", true),
            AllowInvitations = PlayerConfig.Get<bool>("TNBot.Party.AllowInvitations", true),
            AcceptIfBotIsStopped = PlayerConfig.Get<bool>("TNBot.Party.AcceptIfBotStopped"),
            LeaveIfMasterNot = PlayerConfig.Get<bool>("TNBot.Party.LeaveIfMasterNot"),
            LeaveIfMasterNotName = PlayerConfig.Get<string>("TNBot.Party.LeaveIfMasterNotName"),
            CenterPosition = Kernel.Bot.Botbase.Area.Position,
            AutoJoinByName = PlayerConfig.Get("TNBot.Party.AutoJoin.ByName", false),
            AutoJoinByTitle = PlayerConfig.Get("TNBot.Party.AutoJoin.ByTitle", false),
            AutoJoinByNameContent = PlayerConfig.Get("TNBot.Party.AutoJoin.Name", string.Empty),
            AutoJoinByTitleContent = PlayerConfig.Get("TNBot.Party.AutoJoin.Title", string.Empty),
            AlwaysFollowThePartyMaster = PlayerConfig.Get("TNBot.Party.AlwaysFollowPartyMaster", false),
        };

        if (!Game.Party.IsInParty)
            Game.Party.Settings = new PartySettings(
                Config.ExperienceAutoShare,
                Config.ItemAutoShare,
                Config.AllowInvitations
            );
    }

    public void OnTick()
    {
        if (!Game.Ready)
            return;

        var elapsed = Kernel.TickCount - _lastTick;
        if (elapsed > 5000)
        {
            CheckForAutoPartyJoin();
            CheckForPlayers();

            _lastTick = Kernel.TickCount;
        }
    }

    /// <summary>
    ///     Checks for auto party join by condition
    /// </summary>
    private void CheckForAutoPartyJoin()
    {
        if (Game.Party.IsInParty || Config == null)
            return;

        if (!Config.AutoJoinByName && !Config.AutoJoinByTitle)
            return;

        var elapsed = Kernel.TickCount - _lastPartyListingCacheTick;

        // every one minute
        if (elapsed >= 60000)
        {
            _partyEntriesCache = new List<PartyEntry>(64);

            byte page = 0;
            while (true)
            {
                var currentPage = Container.PartyMatching.RequestPartyList(page);

                _partyEntriesCache.AddRange(currentPage.Parties);

                if (currentPage.Page == currentPage.PageCount - 1)
                    break;

                page++;
            }

            _lastPartyListingCacheTick = Kernel.TickCount;
        }

        if (Config.AutoJoinByName)
        {
            var partyEntry = _partyEntriesCache.Find(p => p.Leader == Config.AutoJoinByNameContent);
            if (partyEntry == null)
                return;

            if (Container.PartyMatching.Join(partyEntry.Id))
                return;
        }

        if (Config.AutoJoinByTitle)
        {
            var partyEntry = _partyEntriesCache.Find(p =>
                p.Title.Contains(Config.AutoJoinByTitleContent, StringComparison.CurrentCultureIgnoreCase)
            );
            if (partyEntry == null)
                return;

            Container.PartyMatching.Join(partyEntry.Id);
        }
    }

    /// <summary>
    ///     Checks for players that can be invited.
    /// </summary>
    public void CheckForPlayers()
    {
        if (
            Game.Party.IsInParty
            && !Game.Party.IsLeader
            && Config.LeaveIfMasterNot
            && !string.IsNullOrWhiteSpace(Config.LeaveIfMasterNotName)
        )
            if (Config.LeaveIfMasterNotName != Game.Party.Leader.Name)
                Game.Party.Leave();

        // Don't try to invite if we can't invite
        if (!Game.Party.CanInvite)
            return;

        // Don't invite if both InviteAll and InviteFromList are disabled
        if (!Config.InviteAll && !Config.InviteFromList)
            return;

        var limit = 8;
        if (!Game.Party.Settings.ExperienceAutoShare && !Game.Party.Settings.ItemAutoShare)
            limit = 4;

        // Only check party member count if already in a party
        if (Game.Party.IsInParty && Game.Party.Members?.Count >= limit)
            return;

        if (Config.OnlyAtTrainingPlace && Game.Player.Movement.Source.DistanceTo(Config.CenterPosition) > 50)
            return;

        if (!SpawnManager.TryGetEntities<SpawnedPlayer>(out var players))
            return;

        foreach (var player in players)
        {
            // Skip if player is already in our party
            if (Game.Party.IsInParty && Game.Party.GetMemberByName(player.Name) != null)
                continue;

            // Skip ourselves
            if (player.Name == Game.Player.Name)
                continue;

            if (Config.InviteAll)
            {
                Game.Party.Invite(player.UniqueId);
                continue;
            }

            if (Config.InviteFromList && Config.PlayerList.Contains(player.Name))
                Game.Party.Invite(player.UniqueId);
        }
    }
}
