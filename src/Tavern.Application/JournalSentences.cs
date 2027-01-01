using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tavern.Core.Content;

namespace Tavern.Application;

// Conditional copy that depends on witnessed fields lives with the renderer.
internal static class JournalSentences
{
    internal static readonly Dictionary<string, string[]> ByAction = Load();

    private static Dictionary<string, string[]> Load()
    {
        // These are observation IDs. Authors may regroup the pools across files.
        var missing = new HashSet<string>(StringComparer.Ordinal)
        {
            "RegainedMobility", "TravelHome", "ReachedFork", "ReadSplitBlockMarker",
            "TurnedBackInDarkness", "TurnedHome", "ContinuedHome", "AdvancedInGallery",
            "LostRoute", "WaitedAtFork", "ReachedBlindEnd", "ReconnectedWithMap",
            "HeardDogWarning", "SawBaySigns", "ChoseBay", "ChoseRecess",
            "HeardQuarryMouse",
            "CastLight", "BayDogAsleep", "SleepFailed", "WolfAsleep",
            "CastWolfMissile", "CastKnock", "CastMagicMissile",
            "StruckBayDog", "OfferedBayDogFood", "BayDogDistracted", "BayDogRefused",
            "DogBroke", "DogSlain", "WithdrewFromBayDog", "DogPursuitEnded",
            "FoundBayClear", "FoundTrayEmpty", "FoundPayPouch", "FoundExposedStash",
            "FoundStashEmpty", "SawTallyScrape", "SearchedTallyRecess",
            "WolfAmbush", "WolfWounded", "WolfBroke", "BiteAvoided",
            "HeldGround", "HeardArchersAhead", "HeardMeleePatrolAhead", "SawGoblinBows",
            "SawGoblinSpears", "WithdrewBehindShield", "WithdrewBehindStone", "BrokeContact",
            "ReadiedShield", "PackedShield", "FoundSword", "DeclinedFoundSword",
            "PackedFoundSword", "EquippedFoundSword", "RepackedSword", "EquippedIssuedSword",
            "FoundDoorOpen", "FoundStuckDoor", "LubricatedDoor", "BashedDoor",
            "SurprisedRoomOccupants", "OpenedDoor", "DoorStayedShut", "OccupantsYielded",
            "DiscoveredChamber",
            "MetWanderingScouts", "FoundWaysideMarker", "LookedForCompanion", "WanderingScoutsPassed",
            "CoordinatedBreakaway", "CoveredWithdrawal", "WithdrewUnderCover", "HeldRearGuard",
            "RunnersCleared", "RearGuardBreakaway", "CoverFailed", "RejoinedFugitives",
            "Surrendered", "SearchedHoldingRoom", "FoundHoldingRoomEmpty",
            "WolfWithdrew", "PartyFlightAtRoundStart", "KeptShieldReadied", "KeptShieldPacked",
            "KeptSwordReadied",
        };
        var pools = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var assembly = typeof(JournalSentences).Assembly;
        foreach (var path in GameData.Files("journal", assembly))
        {
            var book = GameData.Read<Dictionary<string, string[]>>(path, assembly);
            if (book.Count == 0) throw new InvalidDataException($"Empty content/{path}.");
            foreach (var (action, variants) in book)
            {
                if (!pools.TryAdd(action, variants))
                    throw new InvalidDataException($"Duplicate action {action} in content/{path}.");
                if (!missing.Remove(action))
                    throw new InvalidDataException($"Unknown action {action} in content/{path}.");
                if (variants is not { Length: > 0 } || variants.Any(InvalidLine) ||
                    variants.Distinct(StringComparer.Ordinal).Count() != variants.Length)
                    throw new InvalidDataException($"content/{path} {action} needs distinct nonblank lines with only [Name] or [name] substitutions.");
            }
        }
        if (missing.Count > 0)
            throw new InvalidDataException($"Missing content/journal actions {string.Join(", ", missing)}.");
        return pools;
    }

    private static bool InvalidLine(string line) => string.IsNullOrWhiteSpace(line) ||
        line.Replace("[Name]", "").Replace("[name]", "").IndexOfAny(['[', ']', '\r', '\n']) >= 0;
}
