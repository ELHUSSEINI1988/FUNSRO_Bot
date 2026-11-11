using System;
using System.IO;
using System.Linq;
using System.Globalization;
using FunSro.Core.Components;
using FunSro.Core.Objects;

namespace InstanceProbe;
internal static class RecordedWalkProbe
{
    public static int Run(string[] args)
    {
        var source = new Position(float.Parse(args[1], CultureInfo.InvariantCulture), float.Parse(args[2], CultureInfo.InvariantCulture));
        var lines = File.ReadAllLines(args[0]);
        if (!WalkRoutePlan.TryValidate(lines, source, out var points, out var error)) throw new Exception(error);
        var previous = source; double length = 0;
        foreach(var point in points)
        {
            var distance = previous.DistanceTo(point); length += distance;
            Console.WriteLine(FormattableString.Invariant($"WAYPOINT {point.X:0.0},{point.Y:0.0}; distance={distance:0.00}"));
            previous = point;
        }
        Console.WriteLine(FormattableString.Invariant($"RECORDED_WALK_PREFLIGHT_PASS points={points.Count}; length={length:0.00}; end={points.Last().X:0.0},{points.Last().Y:0.0}; parse/gaps only, no execution"));
        return 0;
    }
}
