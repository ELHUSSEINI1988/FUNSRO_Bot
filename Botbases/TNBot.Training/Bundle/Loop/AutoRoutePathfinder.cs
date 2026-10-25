using System;
using System.Collections.Generic;
using System.Globalization;
using TNBot.Core.Objects;
using TNBot.NavMeshApi;

namespace TNBot.Training.Bundle.Loop;

/// <summary>
///     Builds a walkable route between two outdoor positions using the client NavMesh (A* over a 10m grid).
/// </summary>
internal static class AutoRoutePathfinder
{
    private const float GridSize = 10f;
    private const float MaximumMoveStep = 85f;
    private const float SearchMargin = 350f;
    private const int MaximumExpandedNodes = 160000;

    private static readonly (int X, int Y, float Cost)[] Neighbours =
    {
        (1, 0, 1f),
        (-1, 0, 1f),
        (0, 1, 1f),
        (0, -1, 1f),
        (1, 1, 1.414214f),
        (1, -1, 1.414214f),
        (-1, 1, 1.414214f),
        (-1, -1, 1.414214f),
    };

    /// <summary>
    ///     Tries to build a route from <paramref name="source" /> to <paramref name="destination" />.
    /// </summary>
    public static bool TryBuild(Position source, Position destination, out List<Position> route, out string error)
    {
        route = null;
        error = null;

        if (source.Region.IsDungeon || destination.Region.IsDungeon)
        {
            error = "Tự tìm đường hiện chỉ hỗ trợ bản đồ ngoài trời.";
            return false;
        }

        if (!TryResolve(source, out source) || !TryResolve(destination, out destination))
        {
            error = "Điểm bắt đầu hoặc điểm luyện không nằm trên NavMesh của client.";
            return false;
        }

        if (HasLineOfSight(source, destination))
        {
            route = SplitStraightLine(source, destination);
            return true;
        }

        var startNode = GridNode.FromPosition(source);
        var goalNode = GridNode.FromPosition(destination);

        var minX = (int)MathF.Floor((MathF.Min(source.X, destination.X) - SearchMargin) / GridSize);
        var maxX = (int)MathF.Ceiling((MathF.Max(source.X, destination.X) + SearchMargin) / GridSize);
        var minY = (int)MathF.Floor((MathF.Min(source.Y, destination.Y) - SearchMargin) / GridSize);
        var maxY = (int)MathF.Ceiling((MathF.Max(source.Y, destination.Y) + SearchMargin) / GridSize);

        var open = new PriorityQueue<GridNode, float>();
        var costs = new Dictionary<GridNode, float> { [startNode] = 0f };
        var parents = new Dictionary<GridNode, GridNode>();
        var positions = new Dictionary<GridNode, Position> { [startNode] = source };
        var closed = new HashSet<GridNode>();

        open.Enqueue(startNode, Heuristic(startNode, goalNode));

        var found = false;
        var finalNode = default(GridNode);

        while (open.Count > 0 && closed.Count < MaximumExpandedNodes)
        {
            var current = open.Dequeue();
            if (!closed.Add(current))
                continue;

            var currentPosition = positions[current];

            if (current.DistanceSquared(goalNode) <= 2 && HasLineOfSight(currentPosition, destination))
            {
                finalNode = current;
                found = true;
                break;
            }

            foreach (var (dx, dy, cost) in Neighbours)
            {
                var neighbour = new GridNode(current.X + dx, current.Y + dy);
                if (neighbour.X < minX || neighbour.X > maxX || neighbour.Y < minY || neighbour.Y > maxY)
                    continue;

                if (closed.Contains(neighbour))
                    continue;

                if (!positions.TryGetValue(neighbour, out var neighbourPosition))
                {
                    if (!TryResolve(new Position(neighbour.X * GridSize, neighbour.Y * GridSize), out neighbourPosition))
                        continue;

                    positions[neighbour] = neighbourPosition;
                }

                if (!HasLineOfSight(currentPosition, neighbourPosition))
                    continue;

                var newCost = costs[current] + cost;
                if (costs.TryGetValue(neighbour, out var existingCost) && newCost >= existingCost)
                    continue;

                costs[neighbour] = newCost;
                parents[neighbour] = current;
                open.Enqueue(neighbour, newCost + Heuristic(neighbour, goalNode));
            }
        }

        if (found)
        {
            var reversed = new List<Position> { destination, positions[finalNode] };

            var node = finalNode;
            while (parents.TryGetValue(node, out var parent))
            {
                node = parent;
                reversed.Add(positions[node]);
            }

            reversed.Reverse();
            route = Smooth(reversed);

            return route.Count > 0;
        }

        if (AutoRouteGraphPathfinder.TryBuild(source, destination, out route, out var graphError))
            return true;

        error =
            closed.Count >= MaximumExpandedNodes
                ? "Vùng tìm đường quá lớn; đã dừng để tránh làm treo bot."
                : "Không tìm thấy lối đi hợp lệ trên NavMesh của client." + (graphError == null ? string.Empty : " " + graphError);

        return false;
    }

    /// <summary>
    ///     Formats a position as an TNBot <c>move</c> command.
    /// </summary>
    public static string ToMoveCommand(Position position)
    {
        return string.Join(
            " ",
            "move",
            position.XOffset.ToString("0.###", CultureInfo.InvariantCulture),
            position.YOffset.ToString("0.###", CultureInfo.InvariantCulture),
            position.ZOffset.ToString("0.###", CultureInfo.InvariantCulture),
            position.Region.X.ToString(CultureInfo.InvariantCulture),
            position.Region.Y.ToString(CultureInfo.InvariantCulture)
        );
    }

    private static List<Position> Smooth(IReadOnlyList<Position> raw)
    {
        var result = new List<Position>();
        var index = 0;

        while (index < raw.Count - 1)
        {
            var next = index + 1;
            var candidate = next + 1;

            while (candidate < raw.Count && raw[index].DistanceTo(raw[candidate]) <= MaximumMoveStep)
            {
                if (HasLineOfSight(raw[index], raw[candidate]))
                    next = candidate;

                candidate++;
            }

            result.Add(raw[next]);
            index = next;
        }

        return result;
    }

    private static List<Position> SplitStraightLine(Position source, Position destination)
    {
        var distance = source.DistanceTo(destination);
        var steps = Math.Max(1, (int)Math.Ceiling(distance / MaximumMoveStep));
        var result = new List<Position>(steps);

        for (var i = 1; i <= steps; i++)
        {
            var ratio = (float)i / steps;
            var point = new Position(
                source.X + (destination.X - source.X) * ratio,
                source.Y + (destination.Y - source.Y) * ratio
            );

            if (TryResolve(point, out var resolved))
                result.Add(resolved);
        }

        return result;
    }

    private static bool TryResolve(Position input, out Position resolved)
    {
        resolved = input;

        if (!input.TryGetNavMeshTransform(out var transform))
            return false;

        resolved = new Position(
            (Region)(ushort)transform.Region,
            transform.Offset.X,
            transform.Offset.Z,
            transform.Offset.Y
        );

        return true;
    }

    private static bool HasLineOfSight(Position source, Position destination)
    {
        return source.TryGetNavMeshTransform(out var sourceTransform)
            && destination.TryGetNavMeshTransform(out var destinationTransform)
            && NavMeshManager.Raycast(sourceTransform, destinationTransform, NavMeshRaycastType.Move);
    }

    private static float Heuristic(GridNode left, GridNode right)
    {
        var dx = Math.Abs(left.X - right.X);
        var dy = Math.Abs(left.Y - right.Y);

        return Math.Max(dx, dy) + 0.414214f * Math.Min(dx, dy);
    }

    private readonly record struct GridNode(int X, int Y)
    {
        public static GridNode FromPosition(Position position)
        {
            return new GridNode(
                (int)MathF.Round(position.X / GridSize),
                (int)MathF.Round(position.Y / GridSize)
            );
        }

        public int DistanceSquared(GridNode other)
        {
            var dx = X - other.X;
            var dy = Y - other.Y;

            return dx * dx + dy * dy;
        }
    }
}
