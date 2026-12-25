using System;
using System.Collections.Generic;
using Tavern.Core.Simulation;

namespace Tavern.Core.Expeditions;

public enum EncounterReaction { Hostile, Unfriendly, Indifferent, Talkative, Helpful }

// Each override names the opening stage for that attitude. Omitted bands keep
// the ordinary stage, so e.g. a wary animal can still offer several responses.
public sealed record DungeonReactions(int Modifier = 0, string? Hostile = null, string? Unfriendly = null,
    string? Indifferent = null, string? Talkative = null, string? Helpful = null)
{
    internal bool IsValid(HashSet<string> stages)
    {
        if (Modifier is < -12 or > 12) return false;
        bool any = false;
        foreach (var id in new[] { Hostile, Unfriendly, Indifferent, Talkative, Helpful })
        {
            if (id == null) continue;
            if (!stages.Contains(id)) return false;
            any = true;
        }
        return any;
    }

    public string? Stage(EncounterReaction reaction) => reaction switch
    {
        EncounterReaction.Hostile => Hostile,
        EncounterReaction.Unfriendly => Unfriendly,
        EncounterReaction.Indifferent => Indifferent,
        EncounterReaction.Talkative => Talkative,
        EncounterReaction.Helpful => Helpful,
        _ => throw new ArgumentOutOfRangeException(nameof(reaction))
    };
}

public sealed record DungeonContact(string Kind, DungeonReactions? Reactions = null, string? DarkStage = null,
    string? Group = null)
{
    // A delve resolves in one pass. Keep contact and attitude rolls independent
    // of route selection, wandering tickets and combat dice, including on replay.
    internal static Dice Stream(Dice expedition) => new(expedition.State ^ 0x434F4E54414354UL);

    public static readonly DungeonContact Creature = new("creature");
    public static readonly DungeonContact Regular = new("regular");
    public static readonly DungeonContact Hazard = new("hazard");

    internal bool IsValid(HashSet<string> stages, string? stage) =>
        Kind is "regular" or "creature" or "hazard" &&
        (Group == null || DungeonSite.ValidId(Group)) &&
        (Kind != "hazard" || stage != null) &&
        (Reactions == null || Kind == "creature" && stage != null && Reactions.IsValid(stages)) &&
        (DarkStage == null || Kind == "hazard" && stages.Contains(DarkStage));

    public bool Meets(bool lit, ref Dice dice) => lit || dice.Roll(6) <= (Kind switch
    {
        "regular" => 3,
        "creature" or "hazard" => 5,
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    });

    public static EncounterReaction Reaction(int roll, bool lit, int modifier = 0) =>
        (roll + modifier - (lit ? 0 : 2)) switch
        {
            <= 2 => EncounterReaction.Hostile,
            <= 5 => EncounterReaction.Unfriendly,
            <= 8 => EncounterReaction.Indifferent,
            <= 11 => EncounterReaction.Talkative,
            _ => EncounterReaction.Helpful
        };

    internal static EncounterReaction RollReaction(bool lit, int modifier, ref Dice dice) =>
        Reaction(dice.Roll(6) + dice.Roll(6), lit, modifier);

    public string Opening(string stage, bool lit, ref Dice dice)
    {
        if (!lit && DarkStage != null) return DarkStage;
        if (Reactions == null) return stage;
        return Reactions.Stage(RollReaction(lit, Reactions.Modifier, ref dice)) ?? stage;
    }
}
