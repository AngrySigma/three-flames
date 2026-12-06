using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Tavern.Application;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;

namespace Tavern.Terminal;

internal static class Program
{
    private static async Task Main()
    {
        var game = GameSession.New();
        var draft = new PartyDraft([], []);
        Console.WriteLine("THE THREE FLAMES — STERZING");
        while (true)
        {
            var view = game.GetView();
            Console.WriteLine($"\nDay {view.Time.DayIndex + 1} / {view.Time.Watch} (tick {view.Time.Tick})");
            Console.WriteLine("1. Inspect town\n2. Search and bargain (one watch)\n3. Prepare party\n4. Pass one watch\n5. Save town to file\n6. Load town from file\n0. Quit");
            var choice = ReadChoice(6);
            try
            {
                switch (choice)
                {
                    case 1:
                        Inspect(view);
                        break;
                    case 2:
                        await Recruit(game);
                        break;
                    case 3:
                        draft = Prepare(game, view, draft);
                        break;
                    case 4:
                        await Commit(game, new Pass(view.Time.Tick));
                        break;
                    case 5:
                        if (ReadPath() is string savePath)
                        {
                            if (File.Exists(savePath))
                            {
                                Console.WriteLine("1. Replace this save\n0. Cancel");
                                if (ReadChoice(1) == 0) break;
                            }
                            await game.SaveCopyAsync(savePath);
                            Console.WriteLine("Saved a copy of the current town.");
                        }
                        break;
                    case 6:
                        if (ReadPath() is string loadPath)
                        {
                            game = GameSession.Load(loadPath);
                            draft = new([], []);
                            Console.WriteLine("Town loaded. Committed watches will autosave to this file.");
                        }
                        break;
                    default:
                        return;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                    or JsonException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine(choice == 6 ? "Could not load this town. Check the file and save version."
                    : "Could not write the town save. Check the file path and permissions.");
            }
        }
    }

    private static int ReadChoice(int last)
    {
        while (true)
        {
            Console.Write("> ");
            string? line = Console.ReadLine();
            if (line == null) return 0;
            if (int.TryParse(line, out int choice) && choice >= 0 && choice <= last)
                return choice;
            Console.WriteLine($"Choose a number from 0 to {last}.");
        }
    }

    private static string? ReadPath()
    {
        Console.Write("Town save path (blank to cancel)> ");
        string? path = Console.ReadLine()?.Trim();
        return string.IsNullOrEmpty(path) ? null : path;
    }

    private static string Items(IEnumerable<Item> items) =>
        string.Join(", ", items.Select(item => item.Name).DefaultIfEmpty("none"));

    private static string SkillName(SpecialistSkill skill) => skill switch
    {
        SpecialistSkill.SneakAttack => "Sneak Attack",
        SpecialistSkill.SleightOfHand => "Sleight of Hand",
        _ => skill.ToString()
    };

    private static string Describe(Adventurer person)
    {
        string description = $"{person.Name} — level {person.Level} {person.Class}, {person.Role}, equipped with {Items(person.Equipped)}";
        if (person.SkillIncreases.IsEmpty) return description;

        var increases = person.SkillIncreases.Select(pair => $"{SkillName(pair.Key)} +{pair.Value}");
        return $"{description}. Skill increases — {string.Join(", ", increases)}";
    }

    private static string Describe(ApplicantView applicant) =>
        Describe(applicant.Person) + (applicant.LastRefusedTerms is { } terms ? $" (refused {terms})" : "");

    private static void Inspect(TavernView view)
    {
        Console.WriteLine($"Applicants ({view.Applicants.Length})");
        foreach (var applicant in view.Applicants) Console.WriteLine($"  {Describe(applicant)}");
        Console.WriteLine($"Hired roster ({view.Roster.Length})");
        var grants = view.Library.SelectMany(entry => entry.Reports)
            .SelectMany(report => report.Settlement.Awards)
            .Where(award => award.ResearchSubject != null)
            .ToLookup(award => award.Id, award => award.ResearchSubject);
        foreach (var hire in view.Roster)
        {
            Console.WriteLine($"  {Describe(hire.Person)} ({hire.AgreedTerms} terms, {hire.Status})");
            if (!hire.Person.Spellbook.IsEmpty)
                Console.WriteLine($"    Spells in book — {string.Join(", ", hire.Person.Spellbook)}");
            foreach (var subject in grants[hire.Person.Id])
                Console.WriteLine($"    Research subject granted — {subject}");
            foreach (var period in hire.Research)
            {
                string status = period.Status switch
                {
                    ResearchStatus.InProgress => "in progress",
                    ResearchStatus.TooShort => "period too short",
                    ResearchStatus.Interrupted => "interrupted",
                    ResearchStatus.Learned => "learned",
                    _ => period.Status.ToString()
                };
                string end = period.EndTick is int tick ? $", ended at tick {tick}" : "";
                Console.WriteLine($"    {period.Subject} — {status}, {period.CommittedDays} days starting at tick {period.StartTick}{end}");
            }
        }
        Console.WriteLine($"Town supplies — {Items(view.Stock)}");
        Console.WriteLine($"Research library value — {view.ResearchLibrarySilver} silver");
    }

    private static async Task Recruit(GameSession game)
    {
        int tick = game.GetView().Time.Tick;
        if (game.GetView().Recruitment != RecruitmentPhase.Bargaining)
            await Commit(game, new StartRecruitment(tick));
        while (game.GetView().Recruitment == RecruitmentPhase.Bargaining)
        {
            Console.WriteLine("1. Bargain with an applicant\n0. Finish the search");
            if (ReadChoice(1) == 0)
            {
                await Commit(game, new FinishRecruitment(tick));
                return;
            }
            if (ChooseOffer(game.GetView()) is Offer offer) await Commit(game, offer);
        }
    }

    private static Offer? ChooseOffer(TavernView view)
    {
        if (view.Applicants.IsEmpty)
        {
            Console.WriteLine("There are no applicants in town.");
            return null;
        }
        Console.WriteLine("Choose an applicant");
        for (int i = 0; i < view.Applicants.Length; i++)
            Console.WriteLine($"{i + 1}. {Describe(view.Applicants[i])}");
        Console.WriteLine("0. Back");
        int applicant = ReadChoice(view.Applicants.Length);
        if (applicant == 0) return null;
        Console.WriteLine("1. Offer standard terms\n2. Offer improved terms\n0. Back");
        var id = view.Applicants[applicant - 1].Person.Id;
        return ReadChoice(2) switch
        {
            1 => new Offer(view.Time.Tick, id, OfferTerms.Standard),
            2 => new Offer(view.Time.Tick, id, OfferTerms.Improved),
            _ => null
        };
    }

    private static async Task Commit(GameSession game, TownCommand command)
    {
        var result = await game.CommitAsync(command);
        Console.WriteLine(result.Outcome switch
        {
            TownOutcome.SearchStarted => "The applicants are ready to bargain.",
            TownOutcome.SearchFinished => "Search finished. One watch passed.",
            TownOutcome.Passed => "Watch passed.",
            TownOutcome.Refused => "Offer refused.",
            TownOutcome.Hired => "Applicant hired.",
            _ => result.Error
        });
    }

    private static PartyDraft Prepare(GameSession game, TavernView view, PartyDraft draft)
    {
        var available = view.Roster.Where(h => h.Status == Whereabouts.InTown && h.Condition is { Mobile: true }).ToImmutableArray();
        if (available.IsEmpty)
        {
            Console.WriteLine("No mobile hire is available in town.");
            return draft;
        }
        while (true)
        {
            Console.WriteLine("\nParty draft — choose a number to add or remove a member or supply.");
            for (int i = 0; i < available.Length; i++)
            {
                var member = available[i].Person;
                ShowOption(i + 1, member.Name, draft.MemberIds.Contains(member.Id));
            }
            for (int i = 0; i < view.Stock.Length; i++)
            {
                var item = view.Stock[i];
                ShowOption(available.Length + i + 1, item.Name, draft.SupplyIds.Contains(item.Id));
            }
            Console.WriteLine("0. Back to town");
            var preview = game.PreviewParty(draft);
            if (preview.Party is { } party)
            {
                Console.WriteLine($"Party pace — {party.FeetPerTurn} feet per exploration turn");
                for (int i = 0; i < party.Formation.Length; i++)
                {
                    var carrier = party.Formation[i];
                    Console.WriteLine($"{i + 1} in formation — {carrier.Member.Name}, equipped with {Items(carrier.Member.Equipped)}");
                    Console.WriteLine($"  Supplies — {Items(carrier.Supplies)}. Load {carrier.LoadPoints}, pace {carrier.FeetPerTurn} feet per turn.");
                }
                foreach (var warning in preview.ResearchInterruptions)
                {
                    var wizard = available.First(hire => hire.Person.Id == warning.WizardId).Person;
                    Console.WriteLine($"Dispatching {wizard.Name} would interrupt research on {warning.Subject} and cost {ResearchTime(warning.WatchesLost)} of work.");
                }
            }
            else Console.WriteLine(preview.Error);

            int choice = ReadChoice(available.Length + view.Stock.Length);
            if (choice == 0) return draft;
            if (choice <= available.Length)
                draft = draft with { MemberIds = Toggle(draft.MemberIds, available[choice - 1].Person.Id) };
            else
                draft = draft with { SupplyIds = Toggle(draft.SupplyIds, view.Stock[choice - available.Length - 1].Id) };
        }
    }

    private static string ResearchTime(int watches)
    {
        string watchCount = watches == 1 ? "1 watch" : $"{watches} watches";
        const int watchesPerDay = 4;
        if (watches < watchesPerDay) return watchCount;

        decimal days = (decimal)watches / watchesPerDay;
        string dayCount = days == 1 ? "1 day" : $"{days:0.##} days";
        return $"{dayCount} ({watchCount})";
    }

    private static void ShowOption(int number, string name, bool selected) =>
        Console.WriteLine($"{number}. [{(selected ? "x" : " ")}] {name}");

    private static ImmutableArray<string> Toggle(ImmutableArray<string> selected, string id) =>
        selected.Contains(id) ? selected.Remove(id) : selected.Add(id);
}
