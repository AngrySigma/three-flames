namespace Tavern.Core.Simulation;

// SplitMix64 with rejection sampling. Each subsystem owns its saved stream.
public struct Dice(ulong state)
{
    public ulong State { get; private set; } = state;

    public int Roll(int faces) => (int)Roll((long)faces);

    public long Roll(long faces)
    {
        if (faces <= 0) throw new System.ArgumentOutOfRangeException(nameof(faces));
        ulong sides = (ulong)faces, value;
        do
        {
            ulong z = State = unchecked(State + 0x9E3779B97F4A7C15UL);
            z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
            z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
            value = z ^ (z >> 31);
        } while (value < unchecked(0UL - sides) % sides);
        return (long)(value % sides) + 1;
    }

    public int ThreeD6() => Roll(6) + Roll(6) + Roll(6);
}
