using AvioX.Core.Controllers;
using Xunit;

namespace AvioX.Tests;

public sealed class AbLoopStateMachineTests
{
    [Fact]
    public void CyclesOffToAToABToOff()
    {
        AbLoopStateMachine machine = new();
        Assert.Equal(AbLoopPhase.Off, machine.Phase);

        AbLoopTransition first = machine.Cycle(12.5);
        Assert.Equal(AbLoopPhase.PointASet, first.Phase);
        Assert.Equal(12.5, first.PointASeconds);
        Assert.Null(first.PointBSeconds);
        Assert.Equal("Loop A set", first.StatusMessage);

        AbLoopTransition second = machine.Cycle(30.0);
        Assert.Equal(AbLoopPhase.Active, second.Phase);
        Assert.Equal(12.5, second.PointASeconds);
        Assert.Equal(30.0, second.PointBSeconds);
        Assert.Equal("Loop A–B active", second.StatusMessage);

        AbLoopTransition third = machine.Cycle(20.0);
        Assert.Equal(AbLoopPhase.Off, third.Phase);
        Assert.Null(third.PointASeconds);
        Assert.Null(third.PointBSeconds);
        Assert.Equal("Loop cleared", third.StatusMessage);
    }

    [Fact]
    public void SwapsEndpointsWhenPointBIsBeforePointA()
    {
        AbLoopStateMachine machine = new();
        _ = machine.Cycle(45.0);

        AbLoopTransition second = machine.Cycle(15.0);
        Assert.Equal(AbLoopPhase.Active, second.Phase);
        Assert.Equal(15.0, second.PointASeconds);
        Assert.Equal(45.0, second.PointBSeconds);
    }

    [Fact]
    public void GuardsNearZeroSpanAndResetClearsState()
    {
        AbLoopStateMachine machine = new();
        _ = machine.Cycle(10.0);

        AbLoopTransition samePoint = machine.Cycle(10.02);
        Assert.Equal(AbLoopPhase.PointASet, samePoint.Phase);
        Assert.Null(samePoint.PointBSeconds);

        machine.Reset();
        Assert.Equal(AbLoopPhase.Off, machine.Phase);
        Assert.Null(machine.PointASeconds);
        Assert.Null(machine.PointBSeconds);
    }
}
