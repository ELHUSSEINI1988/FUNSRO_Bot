using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using FunSro.Core.Objects;

namespace FunSro.Training.Bundle.Loop;

/// <summary>
///     Fallback pathfinder that walks a pre-baked navigation graph shipped under
///     <c>Data/AutoRoute/Navigation/*.dat</c> (zlib compressed, see <see cref="RouteGraph.Parse" />).
/// </summary>
internal static class AutoRouteGraphPathfinder
{
    private const string GraphDirectory = "Data/AutoRoute/Navigation";
    private const double MaximumEndpointDistance = 100.0;
    private const double MaximumMoveStep = 70.0;
    private const int MaximumNodes = 200000;

    private static readonly object Sync = new();

    private static List<RouteGraph> _graphs;

    /// <summary>
    ///     Tries to build a route using the navigation graph fallback.
    /// </summary>
    public static bool TryBuild(Position source, Position destination, out List<Position> route, out string error)
    {
        route = null;
        error = null;

        try
        {
            EnsureLoaded();
        }
        catch (Exception ex)
        {
            error = FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRouteGraphPathfinder.31599cf75b", "Cannot read fallback navigation data: ") + ex.Message;
            return false;
        }

        if (_graphs.Count == 0)
        { error = "Route graph unavailable: Data/AutoRoute/Navigation/*.dat is absent or empty."; return false; }

        foreach (var graph in _graphs.Where(graph => graph.Contains(source) && graph.Contains(destination)))
        {
            if (
                !graph.TryFindNearest(source, out var startIndex, out var startDistance)
                || !graph.TryFindNearest(destination, out var goalIndex, out var goalDistance)
                || startDistance > MaximumEndpointDistance
                || goalDistance > MaximumEndpointDistance
                || !TryFindRoute(graph, startIndex, goalIndex, out var nodeRoute)
            )
                continue;

            var points = nodeRoute.Select(index => graph.Nodes[index].ToPosition()).ToList();
            if (points.Count == 0)
                continue;

            if (points[^1].DistanceTo(destination) > 1.0)
                points.Add(destination);

            route = Smooth(points);
            if (route.Count > 0)
                return true;
        }

        error = FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRouteGraphPathfinder.b286a2ad07", "No suitable fallback route.");
        return false;
    }

    private static bool TryFindRoute(RouteGraph graph, int start, int goal, out List<int> route)
    {
        route = null;

        var open = new PriorityQueue<int, float>();
        var costs = new Dictionary<int, float> { [start] = 0f };
        var parents = new Dictionary<int, int>();
        var closed = new HashSet<int>();

        open.Enqueue(start, graph.Distance(start, goal));

        while (open.Count > 0 && closed.Count < MaximumNodes)
        {
            var current = open.Dequeue();
            if (!closed.Add(current))
                continue;

            if (current == goal)
                break;

            foreach (var neighbour in graph.Edges[current])
            {
                if (closed.Contains(neighbour))
                    continue;

                var newCost = costs[current] + graph.Distance(current, neighbour);
                if (costs.TryGetValue(neighbour, out var existingCost) && newCost >= existingCost)
                    continue;

                costs[neighbour] = newCost;
                parents[neighbour] = current;
                open.Enqueue(neighbour, newCost + graph.Distance(neighbour, goal));
            }
        }

        if (!closed.Contains(goal))
            return false;

        route = new List<int> { goal };
        var node = goal;

        while (parents.TryGetValue(node, out var parent))
        {
            node = parent;
            route.Add(node);
        }

        route.Reverse();

        return route.Count > 0;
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
                if (CanMoveDirectly(raw[index], raw[candidate]))
                    next = candidate;

                candidate++;
            }

            result.Add(raw[next]);
            index = next;
        }

        return result;
    }

    private static bool CanMoveDirectly(Position source, Position destination)
    {
        return source.TryGetNavMeshTransform(out var sourceTransform)
            && destination.TryGetNavMeshTransform(out var destinationTransform)
            && NavMeshApi.NavMeshManager.Raycast(
                sourceTransform,
                destinationTransform,
                NavMeshApi.NavMeshRaycastType.Move
            );
    }

    private static void EnsureLoaded()
    {
        if (_graphs != null)
            return;

        lock (Sync)
        {
            if (_graphs != null)
                return;

            var graphs = new List<RouteGraph>();
            var directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, GraphDirectory);

            if (Directory.Exists(directory))
            {
                foreach (var file in Directory.GetFiles(directory, "*.dat"))
                    graphs.Add(RouteGraph.Parse(File.ReadAllBytes(file)));
            }

            _graphs = graphs;
        }
    }

    private sealed class RouteGraph
    {
        public RouteNode[] Nodes { get; private set; }

        public List<int>[] Edges { get; private set; }

        private float MinX { get; set; }

        private float MaxX { get; set; }

        private float MinY { get; set; }

        private float MaxY { get; set; }

        public bool Contains(Position position)
        {
            return position.X >= MinX - MaximumEndpointDistance
                && position.X <= MaxX + MaximumEndpointDistance
                && position.Y >= MinY - MaximumEndpointDistance
                && position.Y <= MaxY + MaximumEndpointDistance;
        }

        public bool TryFindNearest(Position position, out int index, out double distance)
        {
            index = -1;
            var best = double.MaxValue;

            for (var i = 0; i < Nodes.Length; i++)
            {
                var dx = position.X - Nodes[i].X;
                var dy = position.Y - Nodes[i].Y;
                var squared = (double)dx * dx + (double)dy * dy;

                if (squared >= best)
                    continue;

                best = squared;
                index = i;
            }

            distance = index < 0 ? double.MaxValue : Math.Sqrt(best);
            return index >= 0;
        }

        public float Distance(int left, int right)
        {
            var dx = Nodes[left].X - Nodes[right].X;
            var dy = Nodes[left].Y - Nodes[right].Y;

            return MathF.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        ///     Parses a zlib-compressed navigation graph:
        ///     int32 nodeCount, nodeCount x (float x, float y, int16 z, uint16 padding),
        ///     then per node a byte edgeCount and edgeCount x int32 neighbour indices.
        /// </summary>
        public static RouteGraph Parse(byte[] packed)
        {
            using var compressed = new MemoryStream(packed, false);
            using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
            using var decompressed = new MemoryStream();
            zlib.CopyTo(decompressed);

            var raw = decompressed.ToArray();

            using var stream = new MemoryStream(raw, false);
            using var reader = new BinaryReader(stream);

            var nodeCount = reader.ReadInt32();
            if (nodeCount < 1 || nodeCount > MaximumNodes || raw.Length < 4L + nodeCount * 12L)
                throw new InvalidDataException(FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRouteGraphPathfinder.8f4e1a3ecd", "Invalid navigation node count."));

            var nodes = new RouteNode[nodeCount];
            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minY = float.MaxValue;
            var maxY = float.MinValue;

            for (var i = 0; i < nodeCount; i++)
            {
                var node = new RouteNode(reader.ReadSingle(), reader.ReadSingle(), reader.ReadInt16());
                reader.ReadUInt16();

                nodes[i] = node;
                minX = Math.Min(minX, node.X);
                maxX = Math.Max(maxX, node.X);
                minY = Math.Min(minY, node.Y);
                maxY = Math.Max(maxY, node.Y);
            }

            var edges = Enumerable.Range(0, nodeCount).Select(_ => new List<int>(6)).ToArray();

            for (var i = 0; i < nodeCount; i++)
            {
                if (stream.Position >= stream.Length)
                    throw new InvalidDataException(FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRouteGraphPathfinder.8b74c1c8b2", "Missing navigation links."));

                var edgeCount = reader.ReadByte();
                if (edgeCount > 32 || stream.Position + edgeCount * 4L > stream.Length)
                    throw new InvalidDataException(FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRouteGraphPathfinder.d87827af6d", "Invalid node link count."));

                for (var edge = 0; edge < edgeCount; edge++)
                {
                    var neighbour = reader.ReadInt32();
                    if (neighbour < 0 || neighbour >= nodeCount)
                        throw new InvalidDataException(FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRouteGraphPathfinder.97317b2a68", "Navigation index outside graph."));

                    if (!edges[i].Contains(neighbour))
                        edges[i].Add(neighbour);

                    if (!edges[neighbour].Contains(i))
                        edges[neighbour].Add(i);
                }
            }

            if (stream.Position != stream.Length)
                throw new InvalidDataException(FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRouteGraphPathfinder.a2e6eb6d72", "Unexpected trailing navigation data."));

            return new RouteGraph
            {
                Nodes = nodes,
                Edges = edges,
                MinX = minX,
                MaxX = maxX,
                MinY = minY,
                MaxY = maxY,
            };
        }
    }

    private readonly record struct RouteNode(float X, float Y, short Z)
    {
        public Position ToPosition()
        {
            return new Position(X, Y) { ZOffset = Z };
        }
    }
}
