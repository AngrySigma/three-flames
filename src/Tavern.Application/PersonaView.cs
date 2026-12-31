using System.Collections.Immutable;

namespace Tavern.Application;

public sealed record TalkTo(int ExpectedTick, string MemberId) : TownCommand(ExpectedTick);
public sealed record SpendWatchTogether(int ExpectedTick, string MemberId) : TownCommand(ExpectedTick);

public sealed record PersonaView(string MemberId, string Name, int Level, bool CanTalk,
    bool CanSpendWatch, string Benefit);
public sealed record PersonaLineView(string Speaker, string Name, string Text);
public sealed record PersonaSceneView(string Id, string Type, string Trigger, string Status, int Tick,
    string Effect, ImmutableArray<PersonaLineView> Lines);
