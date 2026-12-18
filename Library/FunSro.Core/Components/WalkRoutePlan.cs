using System;
using System.Collections.Generic;
using System.Globalization;
using FunSro.Core.Objects;

namespace FunSro.Core.Components;

public static class WalkRoutePlan
{
    // Conservative preflight for a walking-only recorded route. No command is executed here.
    public static bool TryValidate(string[] lines, Position source, out List<Position> points, out string error)
    {
        points = new(); error = null;
        if (lines == null || lines.Length == 0 || lines.Length > 10000) { error = "MissingOrOversizedScript"; return false; }
        var previous = source;
        foreach (var raw in lines)
        {
            var line = raw?.Trim() ?? "";
            if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("#")) continue;
            if (!TryReadMove(line, out var point, out error)) return false;
            var distance = point.DistanceTo(previous);
            if (!double.IsFinite(distance) || distance > 100 || previous.Region.IsDungeon != point.Region.IsDungeon)
            { error = "WaypointGapOrWrongStart"; return false; }
            points.Add(point); previous = point;
        }
        if (points.Count == 0) { error = "NoWaypoints"; return false; }
        return true;
    }

    public static bool TryReadMove(string line, out Position point) => TryReadMove(line, out point, out _);

    private static bool TryReadMove(string line, out Position point, out string error)
    {
        point = default;
        var args = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (args.Length != 6 || args[0] != "move") { error = "UnsupportedWalkCommand"; return false; }
        if (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            || !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            || !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
            || !byte.TryParse(args[4], out var sx) || !byte.TryParse(args[5], out var sy)
            || !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
        { error = "InvalidCoordinates"; return false; }
        point = new Position(sx, sy, x, y, z);
        error = null;
        return true;
    }
}
