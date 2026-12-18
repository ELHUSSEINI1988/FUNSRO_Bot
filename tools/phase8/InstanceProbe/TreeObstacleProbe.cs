using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Numerics;
using FunSro.Core;
using FunSro.Core.Objects;
using FunSro.NavMeshApi;
using FunSro.NavMeshApi.Mathematics;

namespace InstanceProbe;

internal static class TreeObstacleProbe
{
    public static int Run(string build, string output)
    {
        Kernel.EnableCollisionDetection = true;
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var planner = assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder", true);
        var tryBuildLocal = planner.GetMethod("TryBuildLocal", BindingFlags.Static | BindingFlags.NonPublic);
        var tryBuildObstacleDetour = planner.GetMethod("TryBuildObstacleDetour", BindingFlags.Static | BindingFlags.NonPublic);
        var checkEnvelope = planner.GetMethod("CheckObservedEnvelope", BindingFlags.Static | BindingFlags.NonPublic);
        var tryResolveEndpoint = planner.GetMethod("TryResolveEndpoint", BindingFlags.Static | BindingFlags.NonPublic);

        var targetRegion = (ushort)20316;
        var targetInstances = new[] { 37890, 16385 }; // ArabianF_tree02_02, ArabianF_tree05_04

        Directory.CreateDirectory(output);

        if (!NavMeshManager.TryGetNavMeshTerrain((RID)targetRegion, out var terrain))
        {
            Console.WriteLine($"FAIL: Region {targetRegion} navmesh not found");
            return 1;
        }

        Console.WriteLine($"Region {targetRegion}: {terrain.Cells.Count} cells, {terrain.Instances.Count} instances");

        var results = new List<object>();

        foreach (var instanceId in targetInstances)
        {
            var instance = terrain.Instances.FirstOrDefault(i => i.ID == instanceId);
            if (instance == null)
            {
                Console.WriteLine($"FAIL: Instance {instanceId} not found in region {targetRegion}");
                results.Add(new { instanceId, found = false });
                continue;
            }

            Console.WriteLine($"Found INS {instanceId}: {instance.NavMeshObj?.Name} at LocalPosition={instance.LocalPosition}, Yaw={instance.Yaw}, Region={instance.Region}");
            Console.WriteLine($"  WorldUID={instance.WorldUID}, IsBig={instance.IsBig}, IsStruct={instance.IsStruct}");

            var obj = instance.NavMeshObj;
            if (obj == null)
            {
                Console.WriteLine($"  No NavMeshObj!");
                continue;
            }

            Console.WriteLine($"  NavMeshObj: {obj.Name}, {obj.Edges.Count} edges, {obj.GlobalEdges.Count} global, {obj.InternalEdges.Count} internal");
            
            var edges = new List<object>();
            foreach (var edge in obj.Edges)
            {
                var worldMin = Vector3.Transform(edge.Line.Min, instance.LocalToWorld);
                var worldMax = Vector3.Transform(edge.Line.Max, instance.LocalToWorld);
                edges.Add(new
                {
                    index = edge.Index,
                    type = edge.GetType().Name,
                    flag = edge.Flag.ToString(),
                    isBlocked = edge.IsBlocked,
                    isRailing = edge.IsRailing,
                    hasNeighbour = edge.HasNeighbour,
                    isGlobalLinker = edge.IsGlobalLinker,
                    worldMin = new { x = worldMin.X, y = worldMin.Y, z = worldMin.Z },
                    worldMax = new { x = worldMax.X, y = worldMax.Y, z = worldMax.Z },
                    length = Vector3.Distance(worldMin, worldMax)
                });
            }

            var bbox = obj.BoundingBox;
            var worldBboxMin = Vector3.Transform(new Vector3(bbox.Min.X, 0, bbox.Min.Z), instance.LocalToWorld);
            var worldBboxMax = Vector3.Transform(new Vector3(bbox.Max.X, 0, bbox.Max.Z), instance.LocalToWorld);

            results.Add(new
            {
                instanceId,
                found = true,
                name = obj.Name,
                localPosition = new { x = instance.LocalPosition.X, y = instance.LocalPosition.Y, z = instance.LocalPosition.Z },
                yaw = instance.Yaw,
                worldUID = instance.WorldUID,
                isBig = instance.IsBig,
                isStruct = instance.IsStruct,
                bbox = new
                {
                    localMin = new { x = bbox.Min.X, y = bbox.Min.Y, z = bbox.Min.Z },
                    localMax = new { x = bbox.Max.X, y = bbox.Max.Y, z = bbox.Max.Z },
                    worldMin = new { x = worldBboxMin.X, y = worldBboxMin.Y, z = worldBboxMin.Z },
                    worldMax = new { x = worldBboxMax.X, y = worldBboxMax.Y, z = worldBboxMax.Z }
                },
                edges = edges
            });
        }

        // Test obstacle detour around each tree from multiple angles
        var testPositions = new[]
        {
            // Positions around the tree at various distances and angles
            new { name = "North", offset = new { x = 0, y = -10 } },
            new { name = "South", offset = new { x = 0, y = 10 } },
            new { name = "East", offset = new { x = 10, y = 0 } },
            new { name = "West", offset = new { x = -10, y = 0 } },
            new { name = "NE", offset = new { x = 7, y = -7 } },
            new { name = "NW", offset = new { x = -7, y = -7 } },
            new { name = "SE", offset = new { x = 7, y = 7 } },
            new { name = "SW", offset = new { x = -7, y = 7 } },
        };

        foreach (var instanceId in targetInstances)
        {
            var instance = terrain.Instances.FirstOrDefault(i => i.ID == instanceId);
            if (instance == null) continue;

            var treePos = new Position(
                instance.LocalPosition.X,
                instance.LocalPosition.Z // Z is Y in world coords
            ) { ZOffset = instance.LocalPosition.Y };

            foreach (var testPos in testPositions)
            {
                var start = new Position(
                    treePos.X + testPos.offset.x,
                    treePos.Y + testPos.offset.y
                ) { ZOffset = treePos.ZOffset };

                var goal = new Position(
                    treePos.X - testPos.offset.x,
                    treePos.Y - testPos.offset.y
                ) { ZOffset = treePos.ZOffset };

                object[] detourArgs = { start, goal, CancellationToken.None, null, null };
                bool detourResult = (bool)tryBuildObstacleDetour.Invoke(null, detourArgs);
                var steps = (List<Position>)detourArgs[3];
                var plan = (string)detourArgs[4];

                object[] localArgs = { start, goal, null, null, false, 10f };
                bool localResult = (bool)tryBuildLocal.Invoke(null, localArgs);
                var localRoute = (List<Position>)localArgs[2];
                var localError = (string)localArgs[3];

                Console.WriteLine($"  {testPos.name}: detour={detourResult} ({plan}), local={localResult} ({localError})");

                results.Add(new
                {
                    instanceId,
                    testPosition = testPos.name,
                    start = new { x = start.X, y = start.Y },
                    goal = new { x = goal.X, y = goal.Y },
                    detour = new { success = detourResult, plan, steps = steps?.Count ?? 0 },
                    local = new { success = localResult, error = localError, steps = localRoute?.Count ?? 0 }
                });
            }
        }

        var json = JsonSerializer.Serialize(new { region = targetRegion, instances = results }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(output, "tree-obstacle-analysis.json"), json);

        Console.WriteLine($"Analysis complete. Output: {Path.Combine(output, "tree-obstacle-analysis.json")}");
        return 0;
    }
}