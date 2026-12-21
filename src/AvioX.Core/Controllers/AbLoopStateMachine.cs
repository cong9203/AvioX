namespace AvioX.Core.Controllers;

public enum AbLoopPhase
{
    Off = 0,
    PointASet = 1,
    Active = 2
}

public readonly record struct AbLoopTransition(
    AbLoopPhase Phase,
    double? PointASeconds,
    double? PointBSeconds,
    string StatusMessage);

public sealed class AbLoopStateMachine
{
    public const double MinimumLoopSpanSeconds = 0.1;

    public AbLoopPhase Phase { get; private set; } = AbLoopPhase.Off;

    public double? PointASeconds { get; private set; }

    public double? PointBSeconds { get; private set; }

    public AbLoopTransition Cycle(double currentSeconds)
    {
        double clamped = double.IsNaN(currentSeconds) || double.IsInfinity(currentSeconds)
            ? 0.0
            : Math.Max(0.0, currentSeconds);

        switch (Phase)
        {
            case AbLoopPhase.Off:
                Phase = AbLoopPhase.PointASet;
                PointASeconds = clamped;
                PointBSeconds = null;
                return new AbLoopTransition(Phase, PointASeconds, PointBSeconds, "Loop A set");

            case AbLoopPhase.PointASet:
                double pointA = PointASeconds ?? 0.0;
                if (Math.Abs(clamped - pointA) < MinimumLoopSpanSeconds)
                {
                    PointASeconds = clamped;
                    PointBSeconds = null;
                    return new AbLoopTransition(Phase, PointASeconds, PointBSeconds, "Loop A set");
                }

                if (clamped < pointA)
                {
                    PointASeconds = clamped;
                    PointBSeconds = pointA;
                }
                else
                {
                    PointASeconds = pointA;
                    PointBSeconds = clamped;
                }

                Phase = AbLoopPhase.Active;
                return new AbLoopTransition(Phase, PointASeconds, PointBSeconds, "Loop A–B active");

            default:
                Reset();
                return new AbLoopTransition(Phase, PointASeconds, PointBSeconds, "Loop cleared");
        }
    }

    public void Reset()
    {
        Phase = AbLoopPhase.Off;
        PointASeconds = null;
        PointBSeconds = null;
    }
}
