using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tavern.Core.Simulation;
using Tavern.Core.Town;

namespace Tavern.Application;

public abstract record TownCommand(int ExpectedTick);
public sealed record Pass(int ExpectedTick) : TownCommand(ExpectedTick);
public sealed record Offer(int ExpectedTick, string ApplicantId, OfferTerms Terms) : TownCommand(ExpectedTick);

public sealed record ApplicantView(Adventurer Person, OfferTerms? LastRefusedTerms);
public sealed record HireView(Adventurer Person, OfferTerms AgreedTerms);
public sealed record TavernView(TownClock Time, ImmutableArray<ApplicantView> Applicants,
    ImmutableArray<HireView> Roster, ImmutableArray<Item> Stock);
public enum TownOutcome { Rejected, Passed, Refused, Hired }
public sealed record CommandResult(TownOutcome Outcome, string? Error, TavernView View)
{
    public bool Committed => Outcome != TownOutcome.Rejected;
}

public sealed class GameSession
{
    private volatile TownState state;
    private readonly string? savePath;
    private readonly SemaphoreSlim commitGate = new(1, 1);
    private Task<CompletedWatch> openWatch;

    private GameSession(TownState state, string? savePath)
    {
        this.state = state;
        this.savePath = savePath;
        openWatch = BeginWatch(state);
    }

    // Fixture seed 1555 gives the first applicant's first offer an acceptance roll of 10.
    public static GameSession New(string? savePath = null, ulong seed = 1555)
    {
        var initial = TownState.New(seed);
        if (savePath != null)
        {
            savePath = Path.GetFullPath(savePath);
            BoundaryFile.Write(savePath, initial);
        }
        return new GameSession(initial, savePath);
    }

    public static GameSession Load(string path)
    {
        path = Path.GetFullPath(path);
        return new(BoundaryFile.Read(path), path);
    }

    // Export the committed boundary, including from an in-memory session.
    public async Task SaveCopyAsync(string path)
    {
        await commitGate.WaitAsync().ConfigureAwait(false);
        try { BoundaryFile.Write(path, state); }
        finally { commitGate.Release(); }
    }

    public TavernView GetView() => Project(state);

    private static TavernView Project(TownState current)
    {
        var applicants = TownFixtures.Applicants.Where(a => !current.IsHired(a.Id)).Select(a =>
            new ApplicantView(a, current.Negotiations.TryGetValue(a.Id, out var offer) ? offer.Terms : null));
        var roster = TownFixtures.Applicants.Where(a => current.IsHired(a.Id)).Select(a =>
            new HireView(a, current.Negotiations[a.Id].Terms));
        return new(new TownClock(current.Tick), applicants.ToImmutableArray(), roster.ToImmutableArray(), TownFixtures.Supplies);
    }

    // Drafts belong to the caller. A preview never reserves stock, spends time or dispatches the party.
    public PartyPreview PreviewParty(PartyDraft draft) => PartyPreparation.Preview(state, draft);

    private static Task<CompletedWatch> BeginWatch(TownState opening) =>
        Task.FromResult(new CompletedWatch(opening.Tick));

    public string? Validate(TownCommand command) => Validate(command, state);

    private static string? Validate(TownCommand command, TownState current)
    {
        if (command is null || command.ExpectedTick != current.Tick)
            return "This action does not belong to the current watch.";
        if (current.Tick == int.MaxValue) return "The campaign clock is at its limit.";
        return command switch
        {
            Pass => null,
            Offer offer => Hiring.Check(current, offer.ApplicantId, offer.Terms),
            _ => "Unknown town action."
        };
    }

    public async Task<CommandResult> CommitAsync(TownCommand command)
    {
        await commitGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var current = state;
            var error = Validate(command, current);
            if (error != null) return new(TownOutcome.Rejected, error, Project(current));

            var staged = current;
            var outcome = TownOutcome.Passed;
            if (command is Offer offer)
            {
                staged = Hiring.MakeOffer(current, offer.ApplicantId, offer.Terms);
                outcome = staged.IsHired(offer.ApplicantId) ? TownOutcome.Hired : TownOutcome.Refused;
            }

            var completed = await openWatch.ConfigureAwait(false);
            var next = completed.CloseAfterPlayerAction(staged);
            if (savePath != null) BoundaryFile.Write(savePath, next);
            state = next;
            openWatch = BeginWatch(next);
            return new(outcome, null, Project(next));
        }
        finally
        {
            commitGate.Release();
        }
    }
}
