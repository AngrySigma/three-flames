using System.Linq;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Application;

public static partial class JournalProse
{
    private static string Line(Observation observation, int departure, int ordinal, Labels labels, bool lastBearerDeath)
    {
        if (observation.WanderingCue is { } cue) return cue;
        uint occurrence = Occurrence(departure, ordinal);
        string Choose(params string[] variants) => variants[occurrence % (uint)variants.Length];

        string? person = labels.Person(observation.Actor);
        string actor = person ?? "One of us";
        if (observation.DungeonText is { } dungeon) return dungeon.Replace("{actor}", actor)
            .Replace("{person}", labels.Person(observation.Subject) ?? "one of the missing");
        if (observation.RoadWitness is { } road)
            return road.Report.Replace("{lead}", actor);
        if (observation.Action is { } action && JournalSentences.ByAction.TryGetValue(action, out var variants))
            return Choose(variants).Replace("[Name]", actor).Replace("[name]", person ?? "one of us");
        if (observation.Action == "RakedTallyScrape")
            return (observation.Subject == null ? null :
                PlaytestEconomy.SupplyKind(observation.Subject)) switch
            {
                "lantern" => "We angled the lantern’s light across the scrape beneath the shelf.",
                "torch" => "We angled the torchlight across the scrape beneath the shelf.",
                _ => "We angled our light across the scrape beneath the shelf."
            };

        string? place = Place(observation.Location, labels.Site);
        string? placeBefore = null;
        if (observation.Action == "MappedPassage" && labels.Site?.SurveyedPassages.FirstOrDefault(p =>
            p.Id == observation.Subject && (p.From == observation.Location || p.To == observation.Location)) is { } passage)
        {
            placeBefore = Place(passage.To == observation.Location ? passage.From : passage.To, labels.Site);
        }

        string? companion = observation.Action is "RecoveredJournal" or "PickedUpCasualty" or "Rescued" or "FreedCaptive"
            ? labels.Person(observation.Subject) : null;
        string? otherDeparture = observation.Action is "DispatchedToSearch" or "RecoveredJournal"
            ? labels.Departure(observation.Value) : null;
        string? find = observation.Action is "PackedCoins" or "ExpeditionGoalBlocked" or "ExpeditionGoalCompleted" or "RecoveredSmallSiteTreasure"
            ? labels.Find(observation) : null;
        string? supply = observation.Action is "Used" or "Dropped" ? Supply(observation.Subject) : null;
        int? value = observation.Value;
        string? distance = value is > 0 ? Distance(value.Value) : null;
        string? destination = labels.Destination;
        string partyOrPerson = person ?? "We";

        return observation.Action switch
        {
            "Dispatched" => destination == null ? Choose("We set out from town.", "We left town.") :
                Choose($"We set out from town for {destination}.", $"From town, we set out for {destination}."),
            "DispatchedToSearch" => otherDeparture == null ? "We set out to look for a missing expedition." :
                Choose($"We were looking for the party that left on {otherDeparture}.", $"Our search was for the party that left on {otherDeparture}."),
            "TravelOut" => destination == null ? Choose("We went on along the road.", "The road took us farther from town.") :
                Choose($"We took the road toward {destination}.", $"Along the road, we made for {destination}.", $"Our road took us toward {destination}."),
            "ReachedEntrance" => labels.Quarry
                ? Choose("At the end of the approach, we reached the quarry mouth.", "The approach brought us to the quarry mouth.")
                : "At the end of the approach, we reached the entrance.",
            "Entered" => destination == null ? "We went inside." :
                Choose($"We went into {destination}.", $"At the entrance to {destination}, we went in."),
            "ReturnedToEntrance" when value is >= 0 =>
                $"After {value} {(value == 1 ? "turn" : "turns")} below, we reached the entrance again.",
            "ReturnedToEntrance" => Choose("We made it back to the entrance.", "Once again, we were at the entrance."),
            "CrossedEntrance" when observation.Location == "spillway" => $"{partyOrPerson} got out through the spillway.",
            "CrossedEntrance" when labels.Quarry && person != null => $"{person} came out of the quarry.",
            "CrossedEntrance" when labels.Quarry => Choose("We stepped outside.", "We came out of the quarry."),
            "CrossedEntrance" => $"{partyOrPerson} stepped outside.",
            "Rested" when place == "the quarry entrance" => Choose("We stopped to rest.", "Before going on, we took a rest.",
                "By the quarry entrance, we stopped to rest."),
            "Rested" => Choose("We stopped to rest.", "Before going on, we took a rest."),
            "FoundOldKiln" when person != null => Choose($"{person} found the old kiln.", $"{person} came upon an old kiln."),
            "FoundOldKiln" => "We came upon an old kiln.",
            "RejoinedRoad" => person == null ? "We rejoined the road." :
                Choose($"{person} got back to the road.", $"{person} reached the road again."),
            "Returned" => labels.Town == null ? Choose("We came back to town.", "Our journey ended back in town.") :
                Choose("We came back to town.", "Our journey ended back in town.", $"Our journey ended in {labels.Town}."),
            "RecoveredJournal" when person != null && companion != null => $"{person} picked up the journal last carried by {companion}.",
            "RecoveredJournal" when otherDeparture != null => $"We recovered the journal of the party that left on {otherDeparture}.",
            "RecoveredJournal" => "We recovered an expedition journal.",

            "ReachedRoom" => place == null ? "We reached the next part of the quarry." :
                Choose($"We reached {place}.", $"Our route took us to {place}.", $"Next came {place}."),
            "MappedPassage" when place != null && placeBefore != null => Choose(
                $"The passage from {placeBefore} to {place} went on our map.",
                $"On our map, we drew the way from {placeBefore} to {place}."),
            "MappedPassage" => "The passage went on our map.",
            "RestedInDungeon" => Choose("We stopped to rest.", "Before going on, we took a rest."),
            "LitLantern" when Supply(observation.Subject) == "a flask of lamp oil" =>
                "We poured a flask of oil into the lantern and lit it.",
            "RefuelLantern" => "We refilled the lantern with another flask of oil.",
            "LitLantern" when labels.Site is { } site && site.Approach.To == observation.Location =>
                Choose("At the quarry mouth, we lit the lantern.", "We got the lantern lit."),
            "LitLantern" => "We lit the lantern.",
            "LitTorch" => person == null ? "We lit a torch." : Choose($"{person} lit a torch.", $"{person} put a torch to flame."),
            "Used" when supply == "a torch" => $"{partyOrPerson} lit a torch.",
            "Used" when supply == null => $"{partyOrPerson} used one of our supplies.",
            "Used" => $"{partyOrPerson} used {supply}.",
            "Dropped" => supply == null ? $"{actor} dropped some gear." :
                Choose($"{actor} dropped {supply}.", $"{actor} let {supply} fall."),
            "TurnedBack" => place == null ? Choose("We turned back.", "We decided to go back.") :
                Choose("We turned back.", "We decided to go back.", $"We turned back at {place}."),
            "ExaminedGallery" => observation.Mapped ? "We took a closer look at the gallery." : "We stopped to examine the gallery.",
            "SeekingMap" => Choose("We looked for a place we could find on our map.", "We tried to get our bearings."),

            "SawQuarryMouse" when place == "the loading bay" =>
                Choose("We saw a mouse.", "A mouse caught our eye.", "In the loading bay, we saw a mouse."),
            "SawQuarryMouse" => Choose("We saw a mouse.", "A mouse caught our eye."),
            "MetBayDog" => distance == null ? Choose("We came upon a dog in the loading bay.", "There was a dog in the bay.") :
                Choose($"In the loading bay, we spotted a dog {distance} away.", $"A dog was {distance} from us."),
            "DogSurprisedParty" => distance == null ? Choose(
                "The dog caught us by surprise in the loading bay.", "In the bay, the dog took us by surprise.") :
                $"The dog surprised us in the loading bay at {distance}.",
            "DogBite" => person == null ? "The dog bit one of us." :
                Choose($"{person} took a bite from the dog.", $"The dog bit {person}."),
            "ExposedStash" => value is >= 0 ?
                Choose($"The tally stash held {MoneyText.FromSechser(value.Value)}.", $"We uncovered the tally stash and found {MoneyText.FromSechser(value.Value)} inside.") :
                "We uncovered the tally stash.",
            "PackedCoins" => PackedCoins(partyOrPerson, find, value),
            "ExpeditionGoalBlocked" => find == null ? "We couldn’t complete the aim of the expedition." : $"We couldn’t recover {find}.",
            "ExpeditionGoalCompleted" => find == null ? "We got what we came for." : $"Recovering {find} was what we came for.",

            "WolfBite" => Choose($"The wolf bit {person ?? "one of us"}.", $"{actor} took a bite from the wolf."),
            "WolfSlain" => person == null ? "We killed the wolf." :
                Choose($"{person} killed the wolf.", $"{person} struck the last blow against the wolf."),
            "RecoveredHoard" => Choose($"{partyOrPerson} took the hoard.", $"{partyOrPerson} gathered up the hoard."),
            "RecoveredSmallSiteTreasure" => find == null ? $"{partyOrPerson} recovered some treasure." :
                Choose($"{partyOrPerson} took {find}.", $"{partyOrPerson} gathered up {find}."),

            "FledAtRoundStart" => person == null ? "One of us ran." : Choose($"{person} fled.", $"{person} turned and ran."),
            "PickedUpCasualty" => companion == null ? $"{actor} picked up one of the injured." : Choose(
                $"{actor} picked up {companion} to carry them.", $"{actor} lifted {companion} to carry them out."),
            "RunningPace" when distance != null => $"{partyOrPerson} ran at {distance} per turn.",
            "RunningPace" => Choose($"{partyOrPerson} ran.", $"{partyOrPerson} broke into a run."),
            "RanThrough" => Choose($"{partyOrPerson} ran through the gallery.", $"{partyOrPerson} took the gallery at a run."),
            "GainedGround" => Choose($"{partyOrPerson} gained ground on the wolf.", $"{partyOrPerson} got a little farther ahead of the wolf."),
            "WolfFollowed" => Choose($"The wolf kept after {person ?? "us"}.", $"The wolf followed {person ?? "us"}."),
            "DungeonChaseEnded" => person == null ? Choose("We got clear of pursuit.", "The chase ended outside.") :
                $"{person} got clear of pursuit.",
            "EncounteredCaptors" => observation.Mapped && observation.Location == QuarrySurrender.Site
                ? Choose("We came upon a group in the holding room.", "In the holding room, we came upon a group.")
                : "We came upon a group below.",
            "SurrenderTerms" when Nonblank(observation.Subject) is { } terms => $"They called out their terms. “{EndSentence(terms.Trim())}”",
            "SurrenderTerms" => Choose("We were told to surrender.", "We heard the demand to surrender."),
            "Captured" => Choose("They took us captive.", "We were taken captive."),
            "Rescued" when companion != null && person != null =>
                Choose($"{companion} freed {person}.", $"{person} was freed by {companion}."),
            "Rescued" => $"{actor} was freed.",
            "FreedCaptive" when companion != null && person != null =>
                Choose($"{person} freed {companion}.", $"{person} got {companion} out of captivity."),
            "FreedCaptive" => $"{partyOrPerson} freed {companion ?? "one of the captives"}.",
            "Died" when lastBearerDeath => $"{actor} died.",
            "Died" when place != null => $"{actor} died at {place}.",
            "Died" => $"{actor} died.",
            _ => "An entry for this watch is unavailable."
        };
    }

    private static string Distance(int feet) => $"{feet} {(feet == 1 ? "foot" : "feet")}";

    private static string EndSentence(string words) => words[^1] is '.' or '!' or '?' ? words : words + ".";

    private static string PackedCoins(string carrier, string? find, int? value) => (find, value) switch
    {
        ("the hauler’s pay pouch", >= 0) => $"{carrier} packed the hauler’s pay pouch, with {MoneyText.FromSechser(value.Value)} in it.",
        ("the tally stash", >= 0) => $"{carrier} packed {MoneyText.FromSechser(value.Value)} from the tally stash.",
        (_, >= 0) => $"{carrier} packed {MoneyText.FromSechser(value.Value)} in coins.",
        ("the hauler’s pay pouch", _) => $"{carrier} packed the pay pouch.",
        ("the tally stash", _) => $"{carrier} packed the coins from the stash.",
        _ => $"{carrier} packed the coins."
    };
}
