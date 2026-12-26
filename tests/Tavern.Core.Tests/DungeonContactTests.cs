using Tavern.Core.Expeditions;
using Tavern.Core.Simulation;
using Xunit;

namespace Tavern.Core.Tests;

public sealed class DungeonContactTests
{
    [Theory]
    [InlineData("ktt-cloakroom", 4, 3)]
    [InlineData("ktt-baths", 1, 2)]
    [InlineData("ktt-laundry", 1, 5)]
    public void SpecialAlwaysFitsAndCannotRepeatTheBell(string room, int odd, int even)
    {
        for (int face = 1; face <= 6; face++)
        {
            Assert.Equal(face % 2 == 0 ? even : odd, DungeonFurnishing.RoomSpecial(room, face, []));
            if (odd == 1) Assert.Equal(even, DungeonFurnishing.RoomSpecial(room, face, [1]));
        }
    }

    [Theory]
    [InlineData("regular", 3)]
    [InlineData("creature", 5)]
    [InlineData("hazard", 5)]
    public void ContactIsOneDieOnlyInDarkness(string kind, int threshold)
    {
        var contact = new DungeonContact(kind);
        var dice = new Dice(499);
        var reference = dice;
        var seen = new bool[6];
        for (int i = 0; i < 80; i++)
        {
            Assert.True(contact.Meets(true, ref dice));
            Assert.Equal(reference.State, dice.State);
            int face = reference.Roll(6);
            seen[face - 1] = true;
            Assert.Equal(face <= threshold, contact.Meets(false, ref dice));
            Assert.Equal(reference.State, dice.State);
        }
        Assert.All(seen, face => Assert.True(face));
    }

    [Fact]
    public void DarkPenaltyStacksWithEncounterModifierAndKeepsConversationPossible()
    {
        for (int roll = 2; roll <= 12; roll++)
        {
            Assert.Equal(DungeonContact.Reaction(roll, true, -2), DungeonContact.Reaction(roll, false));
            Assert.Equal(DungeonContact.Reaction(roll, true, -4), DungeonContact.Reaction(roll, false, -2));
        }
        Assert.Equal(EncounterReaction.Hostile, DungeonContact.Reaction(4, false));
        Assert.Equal(EncounterReaction.Unfriendly, DungeonContact.Reaction(5, false));
        Assert.Equal(EncounterReaction.Indifferent, DungeonContact.Reaction(8, false));
        Assert.Equal(EncounterReaction.Talkative, DungeonContact.Reaction(11, false));
        Assert.Equal(EncounterReaction.Helpful, DungeonContact.Reaction(12, false, 2));
    }

    [Fact]
    public void OnlyUncertainMeetingsRollTwoDiceForTheirOpening()
    {
        var dice = new Dice(0);
        var reference = dice;
        var pit = new DungeonContact("hazard", DarkStage: "fall");
        Assert.Equal("avoid", pit.Opening("avoid", true, ref dice));
        Assert.Equal("fall", pit.Opening("avoid", false, ref dice));
        Assert.Equal("fight", DungeonContact.Creature.Opening("fight", false, ref dice));
        Assert.Equal(reference.State, dice.State);

        var stranger = new DungeonContact("creature", new DungeonReactions(Hostile: "attack", Talkative: "talk"));
        bool talked = false, fought = false, passed = false;
        for (int i = 0; i < 100; i++)
        {
            int roll = reference.Roll(6) + reference.Roll(6);
            string stage = stranger.Opening("pass", false, ref dice);
            Assert.Equal(reference.State, dice.State);
            Assert.Equal(roll <= 4 ? "attack" : roll >= 11 ? "talk" : "pass", stage);
            talked |= stage == "talk";
            fought |= stage == "attack";
            passed |= stage == "pass";
        }
        Assert.True(talked && fought && passed);
    }
}
