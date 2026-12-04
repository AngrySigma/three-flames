namespace Tavern.Core.Simulation;

public enum Watch { Morning, Afternoon, Evening, Night }

public readonly record struct TownClock(int Tick)
{
    public int DayIndex => Tick / 4;
    public Watch Watch => (Watch)(Tick % 4);
}

// The town fixture has no autonomous activity. Its completed result carries only
// the opening tick. Apply future ordered effects to the staged player state here.
public sealed record CompletedWatch(int OpeningTick)
{
    public TownState CloseAfterPlayerAction(TownState staged)
    {
        if (staged.Tick != OpeningTick)
            throw new System.InvalidOperationException("Autonomous results belong to a different watch.");
        return staged with { Tick = checked(OpeningTick + 1) };
    }
}
