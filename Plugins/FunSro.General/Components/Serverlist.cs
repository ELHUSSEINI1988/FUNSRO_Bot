using System;
using System.Collections.Generic;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Event;
using FunSro.General.Models;

namespace FunSro.General.Components;

public static class Serverlist
{
    /// <summary>
    ///     Gets or sets the servers.
    /// </summary>
    /// <value>
    ///     The servers.
    /// </value>
    public static List<Server> Servers { get; set; }

    // <summary>
    /// Gets or sets the joining server.
    /// </summary>
    /// <value>
    ///     The server.
    /// </value>
    public static Server Joining { get; set; }

    /// <summary>
    ///     Replaces the known server list and raises <c>OnServerStatusUpdated</c> so the UI can refresh.
    /// </summary>
    /// <param name="servers">The servers reported by the gateway.</param>
    internal static void Update(IReadOnlyCollection<Server> servers)
    {
        Servers = servers?.ToList() ?? new List<Server>();

        var firstServer = Servers.FirstOrDefault();
        if (firstServer == null)
            return;

        EventManager.FireEvent(
            "OnServerStatusUpdated",
            firstServer.Name,
            firstServer.CurrentCapacity,
            firstServer.MaxCapacity,
            firstServer.Status,
            firstServer.Status ? "Online" : "Maintenance",
            DateTime.Now
        );
    }

    /// <summary>
    ///     Reports the server list as offline (gateway unreachable).
    /// </summary>
    internal static void ReportOffline()
    {
        EventManager.FireEvent(
            "OnServerStatusUpdated",
            GetCurrentServerName(),
            (ushort)0,
            (ushort)0,
            false,
            "Offline",
            DateTime.Now
        );
    }

    /// <summary>
    ///     Gets the name of the division currently selected in the client data.
    /// </summary>
    private static string GetCurrentServerName()
    {
        var divisions = Game.ReferenceManager?.DivisionInfo?.Divisions;
        if (divisions == null || divisions.Count == 0)
            return "Server";

        var divisionIndex = GlobalConfig.Get<int>("FunSro.DivisionIndex");
        if (divisionIndex < 0 || divisionIndex >= divisions.Count)
            divisionIndex = 0;

        var name = divisions[divisionIndex].Name;
        return string.IsNullOrWhiteSpace(name) ? "Server" : name;
    }

    /// <summary>
    ///     Gets the server by its name
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns></returns>
    public static Server GetServerByName(string name)
    {
        return string.IsNullOrWhiteSpace(name) ? null : Servers?.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Set joining the server by shard id
    /// </summary>
    /// <param name="shardId">The shard id</param>
    internal static void SetJoining(ushort shardId)
    {
        Joining = Servers.FirstOrDefault(p => p.Id == shardId);
    }
}
