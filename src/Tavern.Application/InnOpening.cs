using System;
using System.Collections.Immutable;
using System.Linq;
using Tavern.Core.Town;

namespace Tavern.Application;

internal static class InnOpening
{
    // Trial dates. The titles of the calls are short labels for the keeper's history.
    private sealed record Scene(int EarliestTick, string Suffix, string Title, string Text)
    {
        public KeeperEvent At(int tick) => KeeperInbox.Entry(tick, "inn:" + Suffix, Title, Text, true);
    }

    private static readonly Scene[] Scenes =
    [
        new(0, "inheritance", "The inheritance", """
            A great-uncle she barely knew has left Elsbeth Leitner an inn in Sterzing. The roof of The Three Flames leaks. Her best friend Juliana Schlosser, the maid, holds up a sheet worn through in the middle.

            Juliana — I can see you grinning through this one, Elsbeth. I’ve folded it twice.
            Elsbeth — Look at the bookings! With a summer like this we can mend the roof and buy new linen.
            Juliana — Wait. Those little crosses mean they’ve paid. Every last one of them.
            Elsbeth — Then where’s the money?
            Juliana — Other page. Your great-uncle spent it.
            Elsbeth — Are those people downstairs still set on going underground?
            Juliana — They’d go this minute if they had the gear.
            Elsbeth — I could help outfit them for a share of what they bring back. Just the one trip.
            Juliana — You’re going down there?
            Elsbeth — I’m staying here. Fold it again. Can you still see me?
            """),
        new(5, "raber", "Vigil Raber", """
            Vigil Raber — Good day, neighbour. Vigil Raber. I’ve brought you a receipt.
            Elsbeth — “Use of the hall for rehearsals. Paid in full.” Of course it is.
            Vigil Raber — See the sign over your door? I painted it. Mended the benches in the hall, too.
            Elsbeth — The hall’s yours, then. What do I get out of it?
            Vigil Raber — A roomful of thirsty players. With luck, half the street will come in to tell us how to do it better.
            Elsbeth — They pay for their ale in coin.
            Vigil Raber — Quite right. You’ve got a sign.
            """),
        new(13, "paracelsus", "Paracelsus", """
            Paracelsus — I’ve come back to Sterzing to ask a woman a question. Have you still got the guest register for 1534?
            Elsbeth — The plague year. What was her name?
            Paracelsus — She said, “He asked for his boots before he asked for water.”
            Elsbeth — Doctor, I need her name.
            Paracelsus — Six years, and I can still hear how she said “before”. I’ve forgotten her name.
            Elsbeth — Was she staying here?
            Paracelsus — I think so.
            Elsbeth — Sit by the window. If I can find the book, we’ll go through it together.
            """),
        new(18, "play-one", "The Judge’s Donkey", """
            Vigil Raber’s players put a donkey on trial for braying during a sermon. When the judge demanded the names of its accomplices, the donkey turned and looked straight at the choir.
            """),
        new(34, "play-two", "A Bed for Mary", """
            In Vigil Raber’s play, Joseph went from door to door asking for a bed for Mary. At the third refusal, a woman in the crowd called out, “She can have mine.”
            """),
    ];

    public static KeeperEvent Welcome => Scenes[0].At(0);

    public static bool IsScene(KeeperEvent entry) => entry.Id.StartsWith($"{entry.Tick}:inn:", StringComparison.Ordinal);

    public static bool Complete(KeeperEvent scene) =>
        !scene.AwaitingAcknowledgement && scene.Id.EndsWith(":inn:" + Scenes[^1].Suffix, StringComparison.Ordinal);

    // The last delivered scene is the cursor. Legacy games and the world news
    // preview have no welcome, so neither loading nor advancing can opt them in.
    public static void Schedule(ImmutableArray<KeeperEvent>.Builder events, int tick)
    {
        var last = events.LastOrDefault(IsScene);
        if (last == null || last.AwaitingAcknowledgement) return;
        int previous = Array.FindIndex(Scenes, scene => last.Id.EndsWith(":" + scene.Suffix, StringComparison.Ordinal));
        if (previous >= 0 && previous + 1 < Scenes.Length && tick >= Scenes[previous + 1].EarliestTick)
            events.Add(Scenes[previous + 1].At(tick));
    }
}
