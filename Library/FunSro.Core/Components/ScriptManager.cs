using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using FunSro.Core.Components.Scripting;
using FunSro.Core.Event;
using FunSro.Core.Objects;
using FunSro.Core.Network;

namespace FunSro.Core.Components;

public class ScriptManager
{
    /// <summary>
    ///     Gets the initial directory
    /// </summary>
    public static string InitialDirectory => Path.Combine(Kernel.BasePath, "Data", "Scripts");

    /// <summary>
    ///     Gets or sets the file.
    /// </summary>
    /// <value>
    ///     The file.
    /// </value>
    public static string File { get; set; }

    /// <summary>
    ///     Gets or sets the commands.
    /// </summary>
    /// <value>
    ///     The commands.
    /// </value>
    public static string[] Commands { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="ScriptManager" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public static bool Running { get; set; }

    /// <summary>
    ///     Gets the command handlers.
    /// </summary>
    /// <value>The command handlers.</value>
    public static List<IScriptCommand> CommandHandlers { get; private set; }

    /// <summary>
    ///     Gets the index of the current line.
    /// </summary>
    /// <value>
    ///     The index of the current line.
    /// </value>
    public static int CurrentLineIndex { get; private set; }

    /// <summary>
    ///     Gets or sets the argument separator.
    ///     Modify this value in case of custom script syntax support
    /// </summary>
    /// <value>
    ///     The argument separator.
    /// </value>
    public static char ArgumentSeparator { get; set; } = ' ';

    public static bool Paused { get; private set; }
    private static int _executionLease;
    private static long _generation;
    internal static long ExecutionGeneration => Volatile.Read(ref _generation);
    private static CancellationTokenSource _cancellation = new();
    public static CancellationToken Cancellation => _cancellation.Token;
    public static bool LastRunSucceeded { get; private set; }
    public static string LastMovementFailure { get; internal set; }
    public sealed record CorrectedWalk(Player Player, object Connection, CancellationTokenSource Run, WaypointPositions.Sample Accepted,
        WaypointPositions.Sample Stopped);
    public static CorrectedWalk LastCorrectedWalk { get; internal set; }
    public static bool RequireConfirmedWaypoints { get; private set; }
    public static bool ExperimentalMovementCompatibility { get; private set; }
    public static bool ValidatedRoute { get; private set; }
    internal static bool WorldWalkOnFoot { get; private set; }
    private static long _compatibilityDeadline;
    public static bool CompatibilityExpired => ExperimentalMovementCompatibility && Environment.TickCount64 >= _compatibilityDeadline;

    // Explicit test-only entry point. Existing recorder/Training callers remain unchanged.
    public static void RunCompatibilityTrial() => RunScript(false, true, false, true);

    public static void Initialize()
    {
        CommandHandlers = new List<IScriptCommand>(10);

        var type = typeof(IScriptCommand);
        var types = AppDomain
            .CurrentDomain.GetAssemblies()
            .SelectMany(s => s.GetTypes())
            .Where(p => type.IsAssignableFrom(p) && !p.IsInterface)
            .ToArray();

        foreach (var handler in types)
        {
            var instance = (IScriptCommand)Activator.CreateInstance(handler);

            CommandHandlers.Add(instance);
        }
    }

    /// <summary>
    ///     Loads the specified file.
    /// </summary>
    /// <param name="file">The file.</param>
    public static void Load(string file)
    {
        if (Volatile.Read(ref _executionLease) != 0) { Log.Warn("[Script] Load refused while a command is active."); return; }
        LastRunSucceeded = false;
        LastMovementFailure = null;
        if (!System.IO.File.Exists(file))
        {
            Commands = null; File = null;
            Log.Notify($"Cannot load file [{file}] (File does not exist)!");
            return;
        }

        Running = false;
        LastRunSucceeded = false;
        File = file;
        try { Commands = System.IO.File.ReadAllLines(file); }
        catch (IOException ex) { Commands = null; File = null; Log.Warn("[Script] File unavailable: " + ex.GetType().Name); return; }
        catch (UnauthorizedAccessException) { Commands = null; File = null; Log.Warn("[Script] File access denied."); return; }

        EventManager.FireEvent("OnLoadScript");
    }

    /// <summary>
    ///     Loads the specified commands.
    /// </summary>
    /// <param name="commands">The commands.</param>
    public static void Load(string[] commands)
    {
        if (Volatile.Read(ref _executionLease) != 0) { Log.Warn("[Script] Load refused while a command is active."); return; }
        LastRunSucceeded = false;
        LastMovementFailure = null;
        Commands = commands?.ToArray();
        EventManager.FireEvent("OnLoadScript");
    }

    /// <summary>
    ///     Pauses the command execution.
    /// </summary>
    public static void Pause()
    {
        Paused = true;

        EventManager.FireEvent("OnPauseScript");
    }

    /// <summary>
    ///     Runs this instance.
    /// </summary>
    public static void RunScript(bool useNearbyWaypoint = true, bool ignoreBotRunning = false)
        => RunScript(useNearbyWaypoint, ignoreBotRunning, false);

    public static void RunScript(bool useNearbyWaypoint, bool ignoreBotRunning, bool requireConfirmedWaypoints)
        => RunScript(useNearbyWaypoint, ignoreBotRunning, requireConfirmedWaypoints, false);

    public static void RunScript(bool useNearbyWaypoint, bool ignoreBotRunning, bool requireConfirmedWaypoints,
        Func<Position, CancellationToken, bool?> recoverObstacle, bool requireServerArrival = false)
        => RunScript(useNearbyWaypoint, ignoreBotRunning, requireConfirmedWaypoints, false, recoverObstacle, requireServerArrival);

    internal static Func<Position, CancellationToken, bool?> RecoverObstacle { get; private set; }
    internal static bool RequireServerArrival { get; private set; }
    internal static bool TownConnectorStep { get; private set; }

    private sealed record TownProgress(string Script, string Hash, Player Player, Server Connection,
        ushort Region, long StartSampleSequence, Position Position, string[] Commands, int ConnectorLength, int NextCommand, bool ServiceUnconfirmed,
        bool Completed);

    private static TownProgress _townProgress;

    public static bool HasTownCheckpoint(string path)
    {
        var progress = Volatile.Read(ref _townProgress);
        var player = Game.Player;
        if (progress == null || player == null
            || !string.Equals(progress.Script, path, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(progress.Player.Name, player.Name, StringComparison.Ordinal))
            return false;

        if (!progress.Completed) return true;
        var sample = WaypointPositions.Read(player, Kernel.Proxy);
        return ReferenceEquals(progress.Player, player) && ReferenceEquals(progress.Connection, Kernel.Proxy?.Server)
            && !(sample is { Origin: "CharacterSpawnSource" } && sample.Sequence > progress.StartSampleSequence);
    }

    public static void RunTownScript(int connectorLength)
    {
        var path = File;
        if (path == null)
        {
            RunScript(false, false, false, false, townConnectorLength: connectorLength, townScript: true);
            return;
        }

        var player = Game.Player;
        var connection = Kernel.Proxy?.Server;
        LastRunSucceeded = false;
        if (player == null || connection?.IsConnected != true || connection.IsClosing || Commands == null
            || Kernel.Bot?.Running != true)
            return;

        string hash;
        using (var script = System.IO.File.OpenRead(path))
            hash = Convert.ToHexString(SHA256.HashData(script));

        var progress = Volatile.Read(ref _townProgress);
        if (HasTownCheckpoint(path) && progress != null)
        {
            if (!ReferenceEquals(progress.Player, player) || !ReferenceEquals(progress.Connection, connection)
                || progress.Hash != hash || progress.Region != player.Position.Region.Id || progress.ServiceUnconfirmed
                || player.Movement.Moving || player.InAction || player.Teleportation != null
                || PacketManager.HasPendingAction(connection) || ItemUseEvidence.HasPending(connection))
            {
                LastRunSucceeded = false;
                Log.Warn("[Return] Town checkpoint needs reconciliation; previous services will not be replayed.");
                return;
            }

            if (progress.Completed)
            {
                LastRunSucceeded = true;
                return;
            }

            var sample = WaypointPositions.Read(player, Kernel.Proxy);
            var destination = WaypointPositions.ReadDestination(player, Kernel.Proxy);
            var attempt = WaypointPositions.ReadMove(player, Kernel.Proxy, connection);
            if (sample == null || !ReferenceEquals(sample.Session, Kernel.Proxy)
                || sample.Position.Region.Id != progress.Region || sample.Position.DistanceTo(player.Position) > .25
                || sample.Position.DistanceTo(progress.Position) > .25
                || sample.Position.WorldId != progress.Position.WorldId || sample.Position.LayerId != progress.Position.LayerId
                || Math.Abs(sample.Position.ZOffset - progress.Position.ZOffset) > 1
                || (attempt != null && sample.Sequence <= attempt.Baseline)
                || !(sample.Origin == "CharacterSpawnSource" && destination == null
                    || WaypointPositions.CanRecover(sample, Kernel.Proxy, Environment.TickCount64, true, true, destination)))
            {
                LastRunSucceeded = false;
                Log.Warn("[Return] Town checkpoint needs a trusted stationary position.");
                return;
            }

            Log.Notify($"[Return] Resuming town script at command {progress.NextCommand + 1}.");
        }
        else
        {
            progress = new(path, hash, player, connection, player.Position.Region.Id,
                WaypointPositions.Read(player, Kernel.Proxy)?.Sequence ?? 0,
                player.Position, Commands.ToArray(), connectorLength, 0, false, false);
        }

        RunScript(false, false, false, false, townConnectorLength: progress.ConnectorLength,
            townScript: true, townProgress: progress);
    }

    public static void RunValidatedWorldWalk() => RunValidatedWorldWalk(false);

    public static void RunValidatedWorldWalk(bool onFoot)
    {
        LastRunSucceeded = false;
        if (Commands == null || Game.Player == null) return;
        if (!WalkRoutePlan.TryValidate(Commands, Game.Player.Position, out _, out var error))
        {
            Log.Warn("[Walk] World walking preflight failed: " + error);
            return;
        }

        RunScriptCore(false, false, false, false, townScript: true, worldWalkOnFoot: onFoot);
    }

    /// <summary>
    ///     Per-command evidence mode for a script run. Kept as a pure function so the exact
    ///     production rule can be regression-tested without a live game.
    ///
    ///     A locally generated TownConnector prefix is an ordinary walking leg of a validated
    ///     town route, not an NPC transaction. It must NOT demand packet-derived arrival
    ///     samples that ordinary walking does not produce: doing so stranded the 08:01
    ///     Alexandria departure on a same-region connector leg as PositionEvidenceUnavailable.
    ///     Connector legs remain protected by NavMesh preflight, matched B021 destination
    ///     acceptance, the bounded progress window and Manual Stop ownership (ValidatedRoute
    ///     is still true for the whole town run). Only service commands need an explicit
    ///     server receipt, because their completion cannot be inferred from movement state.
    /// </summary>
    internal static void ResolveCommandEvidenceMode(bool runRequiresConfirmedWaypoints,
        bool runRequiresServerArrival, bool townScript, bool isServiceCommand,
        out bool requireConfirmedWaypoints, out bool requireServerArrival)
    {
        requireConfirmedWaypoints = runRequiresConfirmedWaypoints || (townScript && isServiceCommand);
        requireServerArrival = runRequiresServerArrival || (townScript && isServiceCommand);
    }

    private static void RunScript(bool useNearbyWaypoint, bool ignoreBotRunning, bool requireConfirmedWaypoints,
        bool compatibility, Func<Position, CancellationToken, bool?> recoverObstacle = null, bool requireServerArrival = false,
        int townConnectorLength = 0, bool townScript = false, TownProgress townProgress = null)
        => RunScriptCore(useNearbyWaypoint, ignoreBotRunning, requireConfirmedWaypoints, compatibility,
            recoverObstacle, requireServerArrival, townConnectorLength, townScript, townProgress);

    private static void RunScriptCore(bool useNearbyWaypoint, bool ignoreBotRunning, bool requireConfirmedWaypoints,
        bool compatibility, Func<Position, CancellationToken, bool?> recoverObstacle = null, bool requireServerArrival = false,
        int townConnectorLength = 0, bool townScript = false, TownProgress townProgress = null,
        bool worldWalkOnFoot = false)
    {
        if (Commands == null || Commands.Length == 0)
        {
            LogScriptMessage("No script loaded.", 0, LogLevel.Warning);

            return;
        }

        if (Interlocked.CompareExchange(ref _executionLease, 1, 0) != 0) return;
        var generation = Interlocked.Increment(ref _generation);
        var error = false;
        LastRunSucceeded = false;
        LastMovementFailure = null;
        LastCorrectedWalk = null;
        try
        {
            _cancellation.Dispose(); _cancellation = new CancellationTokenSource();
            var commands = townProgress?.Commands ?? Commands?.ToArray() ?? Array.Empty<string>();
            if (compatibility)
            {
                if (!Game.Ready || Game.Player == null || Kernel.Bot.Running || Game.Player.HasActiveVehicle
                    || Game.Player.Movement.Moving || !ValidateCompatibilityTrial(commands, Game.Player.Position))
                { error = true; Log.Warn("[Walk] Compatibility trial preflight refused; no movement sent."); return; }
                _compatibilityDeadline = Environment.TickCount64 + 45000;
            }
            ExperimentalMovementCompatibility = compatibility;
            if (requireConfirmedWaypoints && !WalkRoutePlan.TryValidate(commands, Game.Player.Position, out _, out var routeError))
            { error = true; Log.Warn("[Walk] Preflight failed: " + routeError + "; no movement sent."); return; }
            ValidatedRoute = requireConfirmedWaypoints || townScript;
            WorldWalkOnFoot = worldWalkOnFoot;
            // Every run starts with clean move-command state (teleport dismount flag / foot-only mode).
            FunSro.Core.Components.Scripting.Commands.MoveScriptCommand.ResetScriptState();
            Running = true; Paused = false;
            RequireConfirmedWaypoints = requireConfirmedWaypoints;
            RecoverObstacle = requireConfirmedWaypoints ? recoverObstacle : null;
            RequireServerArrival = requireServerArrival;
            CurrentLineIndex = townProgress?.NextCommand
                ?? (useNearbyWaypoint && Game.Player != null ? FindNearestMoveCommandLine() : 0);
            for (; CurrentLineIndex < commands.Length; CurrentLineIndex++)
            {
                if (generation != Volatile.Read(ref _generation) || !Running || Paused || !Game.Ready
                    || (!Kernel.Bot.Running && !ignoreBotRunning)) { error = true; break; }
                var line = commands[CurrentLineIndex].Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("//") || line.StartsWith("#")) continue;
                var arguments = line.Split(new[] { ArgumentSeparator, '\t' }, StringSplitOptions.RemoveEmptyEntries);
                var handler = CommandHandlers?.FirstOrDefault(h => h.Name == arguments[0]);
                if (handler == null || handler.IsBusy) { error = true; LogScriptMessage("Missing or busy command handler.", DisplayLineNumber(CurrentLineIndex), LogLevel.Warning); break; }
                TownConnectorStep = CurrentLineIndex < townConnectorLength;
                var isServiceCommand = handler.Name is "buy" or "store" or "repair" or "teleport" or "sell" or "npc";
                ResolveCommandEvidenceMode(requireConfirmedWaypoints, requireServerArrival, townScript,
                    isServiceCommand, out var commandConfirmed, out var commandServerArrival);
                RequireConfirmedWaypoints = commandConfirmed;
                RequireServerArrival = commandServerArrival;
                EventManager.FireEvent("OnScriptStartExecuteCommand", handler, CurrentLineIndex);
                if (townProgress != null)
                    Volatile.Write(ref _townProgress, townProgress with
                        { NextCommand = CurrentLineIndex, ServiceUnconfirmed = isServiceCommand, Position = Game.Player.Position });
                var success = handler.Execute(arguments.Skip(1).ToArray());
                if (townProgress != null && success && generation == Volatile.Read(ref _generation))
                    Volatile.Write(ref _townProgress, townProgress with
                        { NextCommand = CurrentLineIndex + 1, Position = Game.Player.Position });
                EventManager.FireEvent("OnScriptFinishExecuteCommand", handler, success, CurrentLineIndex);
                if (!success) { error = true; LogScriptMessage("Command failed; route halted.", DisplayLineNumber(CurrentLineIndex), LogLevel.Warning); break; }
            }
            if (townProgress != null && !error && generation == Volatile.Read(ref _generation))
                Volatile.Write(ref _townProgress, townProgress with { NextCommand = commands.Length, Completed = true });
        }
        catch (Exception ex) { error = true; Log.Warn("[Script] Execution failed: " + ex.GetType().Name); }
        finally
        {
            if (generation == Volatile.Read(ref _generation) && !Paused)
            { Stop(error || compatibility); LastRunSucceeded = !error && !compatibility; }
            if (compatibility) Log.Warn("[Walk] Compatibility trial ended; estimated steps are NOT confirmed route arrival; Training not resumed.");
            ExperimentalMovementCompatibility = false;
            RequireConfirmedWaypoints = false;
            ValidatedRoute = false;
            WorldWalkOnFoot = false;
            RecoverObstacle = null;
            RequireServerArrival = false;
            TownConnectorStep = false;
            Interlocked.Exchange(ref _executionLease, 0);
        }
    }

    public static bool ValidateCompatibilityTrial(string[] commands, Position start)
    {
        if (commands == null || commands.Length < 1 || commands.Length > 5) return false;
        double total = 0;
        var previous = start;
        try
        {
            foreach (var command in commands)
            {
                var fields = command.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length != 6 || fields[0] != "move") return false;
                if (!float.TryParse(fields[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
                    || !float.TryParse(fields[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
                    || !float.TryParse(fields[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z)
                    || !byte.TryParse(fields[4], out var sx) || !byte.TryParse(fields[5], out var sy)) return false;
                var point = new Position(sx, sy, x, y, z);
                var distance = previous.DistanceTo(point);
                if (point.Region.IsDungeon || previous.Region.IsDungeon
                    || Math.Abs(point.Region.X - previous.Region.X) + Math.Abs(point.Region.Y - previous.Region.Y) > 1
                    || !float.IsFinite(point.ZOffset)
                    || !double.IsFinite(distance) || distance < .5 || distance > 20) return false;
                total += distance; previous = point;
            }
            return total <= 60;
        }
        catch (FormatException) { return false; }
        catch (OverflowException) { return false; }
    }

    /// <summary>
    ///     Stops this instance.
    /// </summary>
    public static void Stop(bool error = false)
    {
        Interlocked.Increment(ref _generation);
        _cancellation.Cancel();
        LastRunSucceeded = false;
        Running = false;
        Commands = null;
        File = null;

        foreach (var handler in CommandHandlers ?? Enumerable.Empty<IScriptCommand>())
            handler.Stop();

        EventManager.FireEvent("OnFinishScript", error);
    }

    /// <summary>
    ///     A convenience function that returns all positions in the walk script.
    ///     Warning: This method is not extendable at the moment, that means that there can not be
    ///     a custom implementation of the "move" command. The move command currently always needs to have the arguments
    ///     XOffset, YOffset, ZOffset, XSector, YSector.
    /// </summary>
    /// <returns></returns>
    public static List<Position> GetWalkScript()
    {
        var walkCommands = Commands.Where(c => c.Trim().StartsWith("move"));

        return walkCommands
            .Select(command => command.Split(ArgumentSeparator).Skip(1).ToArray())
            .Select(ParsePosition)
            .ToList();
    }

    /// <summary>
    ///     Parses the position from the given arguments.
    /// </summary>
    /// <param name="args">The arguments.</param>
    /// <returns></returns>
    private static Position ParsePosition(string[] args)
    {
        if (args == null || args.Length != 5) return default;
        if (
            !float.TryParse(args[0], out var xOffset)
            || !float.TryParse(args[1], out var yOffset)
            || !float.TryParse(args[2], out var zOffset)
            || !byte.TryParse(args[3], out var xSector)
            || !byte.TryParse(args[4], out var ySector)
        )
            return default; //Invalid format

        return new Position(xSector, ySector, xOffset, yOffset, zOffset);
    }

    /// <summary>
    ///     Logs the script message.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="line">The line.</param>
    /// <param name="level">The level.</param>
    /// <param name="command">The command.</param>
    internal static int DisplayLineNumber(int zeroBasedLine) => zeroBasedLine + 1;

    private static void LogScriptMessage(
        string message,
        int line,
        LogLevel level = LogLevel.Notify,
        string command = null
    )
    {
        if (command == null)
            command = "<none>";

        Log.Append(level, $"[Script] {message} (command={command}; line={line})");
    }

    /// <summary>
    ///     Finds the nearest walk command line.
    /// </summary>
    /// <returns></returns>
    private static int FindNearestMoveCommandLine()
    {
        var playerPos = Game.Player.Movement.Source;

        var line = -1;
        var moveCommands = new Dictionary<int, Position>();

        foreach (var command in Commands)
        {
            line++;

            if (
                command.Trim().StartsWith("//")
                || command.Trim().StartsWith("#")
                || !command.StartsWith("move")
                || string.IsNullOrWhiteSpace(command)
            )
                continue;

            var args = command.Split(ArgumentSeparator).Skip(1).ToArray();
            var curPos = ParsePosition(args);
            var distance = curPos.DistanceToPlayer();

            if (distance < 100 && !playerPos.HasCollisionBetween(curPos))
                moveCommands.Add(line, curPos);
        }

        return moveCommands.Count == 0 ? 0 : moveCommands.MinBy(c => c.Value.DistanceToPlayer()).Key;
    }
}
