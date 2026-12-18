using System;
using System.Reflection;
using FunSro.Core.Components;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Objects;
using Xunit;

namespace FunSro.Tests;

public sealed class NavMeshPreflightDiagnosticsTests
{
    [Theory]
    [InlineData(false, true, false, false, "SourceTransformUnavailable")]
    [InlineData(true, false, false, false, "TargetTransformUnavailable")]
    [InlineData(true, true, false, true, "RaycastCollision")]
    [InlineData(true, true, false, false, "RaycastRejectedWithoutHit")]
    [InlineData(true, true, true, false, "None")]
    public void FailureReasonSeparatesTransformResolutionFromRaycast(
        bool sourceResolved, bool targetResolved, bool raycastReached, bool hasHit, string expected)
    {
        var result = InvokeStatic(
            "FunSro.Core.Components.Scripting.Commands.MoveScriptCommand",
            "NavMeshPreflightFailureReason",
            sourceResolved, targetResolved, raycastReached, hasHit);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(33, 34)]
    public void ScriptLogLineNumberUsesOneBasedIndex(int zeroBasedLine, int expected)
    {
        var result = InvokeStatic(typeof(ScriptManager), "DisplayLineNumber", zeroBasedLine);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void TeleportApproachUsesPhysicalNpcPositionWhenArrivalIsTooFarAway()
    {
        var region = new Region(23687);
        var npcPosition = new Position(region, 1000, 1000, 0);
        var arrival = new Position(region, 1000, 1230, 0);
        var approach = (Position)InvokeStatic(typeof(RefTeleport), "CalculateApproachPosition", arrival, npcPosition);
        var noPhysicalData = (Position)InvokeStatic(typeof(RefTeleport), "CalculateApproachPosition", arrival, null);

        Assert.InRange(approach.DistanceTo(npcPosition), 3.99, 4.01);
        Assert.Equal(arrival.Region.Id, approach.Region.Id);
        Assert.Equal(arrival, noPhysicalData);
    }

    private static object InvokeStatic(string typeName, string methodName, params object[] arguments)
    {
        var type = typeof(ScriptManager).Assembly.GetType(typeName, throwOnError: true);
        return InvokeStatic(type, methodName, arguments);
    }

    private static object InvokeStatic(Type type, string methodName, params object[] arguments)
    {
        var method = type.GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        return method.Invoke(null, arguments);
    }
}
