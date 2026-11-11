using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Objects;

namespace FunSro.Training.Bundle.Loop;

internal static class AutomaticRouteStore
{
    public static bool TryPrepare(Position source, Position destination, out List<Position> route, out string file, out string error)
    {
        route = null; file = null; error = null;
        if (!AutoRoutePathfinder.TryBuild(source, destination, out route, out error)) return false;
        // Revalidate on every generation/load: cached or graph data never overrides current collisions.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant(
            $"{source.X:R},{source.Y:R}->{destination.X:R},{destination.Y:R}|{GlobalConfig.Get<string>("FunSro.SilkroadDirectory")}"))))[..16];
        var character = new string((Game.Player?.Name ?? "Offline").Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        var directory = Path.Combine(Kernel.UserPath, "AutomaticRoutes", character.Length == 0 ? "Character" : character);
        try
        {
            Directory.CreateDirectory(directory);
            file = Path.Combine(directory, "NavMesh-" + key + ".rbs");
            if (File.Exists(file) && WalkRoutePlan.TryValidate(File.ReadAllLines(file), source, out var cached, out _)
                && AutoRoutePathfinder.Validate(source, destination, cached, out _)) { route = cached; return true; }
            File.WriteAllLines(file + ".tmp", route.Select(AutoRoutePathfinder.ToMoveCommand));
            File.Move(file + ".tmp", file, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { error = "Cannot save verified route: " + ex.GetType().Name; return false; }
    }
}
