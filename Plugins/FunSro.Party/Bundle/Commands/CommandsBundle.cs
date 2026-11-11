using FunSro.Core;
using FunSro.Core.Event;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Cos;
using FunSro.Core.Objects.Spawn;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FunSro.Party.Bundle.Commands;

internal class CommandsBundle
{
    /// <summary>
    ///     Gets or sets the configuration.
    /// </summary>
    /// <value>
    ///     The configuration.
    /// </value>
    public CommandsConfig Config { get; set; }

    /// <summary>
    /// Stores the mapping of command names to their associated actions.
    /// </summary>
    /// <remarks>Each entry in the dictionary associates a string command identifier with an executable
    /// action. This collection is intended for internal use to manage available commands within the bundle.</remarks>
    private readonly Dictionary<string, Action<SpawnedPlayer, string>> _commands;

    /// <summary>
    /// Initializes a new instance of the CommandsBundle class with a predefined set of command actions.
    /// </summary>
    /// <remarks>This constructor sets up the internal command dictionary using case-insensitive string
    /// comparison. The available commands include "trace" and "sitdown", each mapped to their respective action
    /// handlers.</remarks>
    internal CommandsBundle()
    {
        _commands = new(StringComparer.InvariantCultureIgnoreCase);
        _commands["trace"] = SendTraceRequest;
        _commands["sitdown"] = SendSitdownRequest;
        _commands["start"] = (p, m) => { Kernel.Bot.Start(); };
        _commands["stop"] = (p, m) => { Kernel.Bot.Stop(); };
        _commands["town"] = ReturnTown;
        _commands["radius"] = SetBotRadius;
        _commands["area"] = SetBotArea;
    }

    /// <summary>
    /// Returns the specified player to their home town using a return scroll.
    /// </summary>
    /// <param name="player">The player to be returned to their home town.</param>
    /// <param name="arg2">An additional argument for the return operation. The specific usage depends on the command context.</param>
    private void ReturnTown(SpawnedPlayer player, string arg2)
    {
        try
        {
            Log.Notify("[Return] reason=PartyCommand.");
            Game.Player.UseReturnScroll();
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
    }

    /// <summary>
    /// Sets the bot's operating radius for the specified player if the provided radius value is valid.
    /// </summary>
    /// <remarks>If the radius value cannot be parsed to a positive floating-point number, the bot radius is
    /// not updated.</remarks>
    /// <param name="player">The player for whom the bot radius is being set.</param>
    /// <param name="radius">A string representation of the desired radius. Must be a positive floating-point value.</param>
    private void SetBotRadius(SpawnedPlayer player, string radius)
    {
        if (!float.TryParse(radius, out var r) || r <= 0)
            return;

        PlayerConfig.Set("FunSro.Area.Radius", r);
    }

    /// <summary>
    /// Sets the operational area for the specified bot player using the provided coordinates.
    /// </summary>
    /// <param name="player">The bot player whose area is to be set.</param>
    /// <param name="coods">A string representing the coordinates that define the bot's area. The format and validity requirements for this string depend on the implementation.</param>
    /// Usage: area x,y,r
    private void SetBotArea(SpawnedPlayer player, string coods)
    {
        try
        {
            var parts = coods.Split(',');
            if (parts.Length != 3)
                return;

            if (float.TryParse(parts[0], out var x) && float.TryParse(parts[1], out var y) && float.TryParse(parts[2], out var radius))
            {
                var pos = new Position(x, y);

                PlayerConfig.Set("FunSro.Area.Region", pos.Region);
                PlayerConfig.Set("FunSro.Area.X", pos.XOffset);
                PlayerConfig.Set("FunSro.Area.Y", pos.YOffset);
                PlayerConfig.Set("FunSro.Area.Radius", radius);

                EventManager.FireEvent("OnSetTrainingArea");
            }
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
    }

    /// <summary>
    ///     Handle the bundle
    /// </summary>
    public void Handle(SpawnedPlayer player, string message)
    {
        try
        {
            if (player == null || Config == null || Config.PlayerList == null)
                return;

            var shouldExecute = (Config.ListenFromList && Config.PlayerList.Contains(player.Name)) ||
                                (Config.ListenOnlyMaster && Game.Party.IsInParty);

            if (!shouldExecute)
                return;

            foreach (var command in _commands)
                if (StringComparer.InvariantCultureIgnoreCase.Equals(message, command.Key))
                    command.Value?.Invoke(player, message);
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
    }

    /// <summary>
    /// Send trace request by speficied uniqueId
    /// </summary>
    /// <param name="uniqueId">The unique id</param>
    private void SendTraceRequest(SpawnedPlayer player, string message)
    {
        var packet = new Packet(0x7074);
        packet.WriteByte(1);
        packet.WriteByte(3);
        packet.WriteByte(1);
        packet.WriteUInt(player.UniqueId);

        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Send trace request by speficied uniqueId
    /// </summary>
    private void SendSitdownRequest(SpawnedPlayer player, string message)
    {
        var packet = new Packet(0x704F);
        packet.WriteByte(4);
        //packet.WriteUInt();

        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        Config = new CommandsConfig
        {
            PlayerList = PlayerConfig.GetArray<string>("FunSro.Party.Commands.PlayersList"),
            ListenFromList = PlayerConfig.Get<bool>("FunSro.Party.Commands.ListenOnlyList"),
            ListenOnlyMaster = PlayerConfig.Get<bool>("FunSro.Party.Commands.ListenFromMaster"),
        };
    }
}
