using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tavern.Core.Expeditions;
using Tavern.Core.Town;
using Xunit;

namespace Tavern.Application.Tests;

public sealed class DesktopSavesTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("desktop-saves-");
    private string Town => Path.Combine(folder.FullName, "town.json");
    private string Snapshots => Path.Combine(folder.FullName, "snapshots");
    private string FileOf(DesktopSave save) => Path.Combine(Snapshots, save.Id + ".json");
    public void Dispose() => folder.Delete(true);

    [Fact]
    public async Task OriginalTownContinuesAndSwitchesKeepOutgoingProgressAndIndependentSnapshots()
    {
        GameSession.NewBundledCampaign(Town);
        using var store = new DesktopSaves(folder.FullName);
        var game = store.Continue();
        Assert.Equal(0, store.Current()!.Time!.Value.Tick);
        Assert.True((await game.CommitAsync(new GatherRumours(0))).Committed);
        var before = File.ReadAllBytes(Town);
        var manual = await store.SaveSnapshotAsync(game);
        Assert.Equal(DateTimeKind.Local, manual.SavedLocal.Kind);
        Assert.Equal(game.GetView().Time, manual.Time);
        Assert.Equal(before, File.ReadAllBytes(Town));
        var bytes = File.ReadAllBytes(FileOf(manual));
        Assert.True((await game.CommitAsync(new Pass(1))).Committed);
        Assert.Throws<InvalidOperationException>(() => store.LoadSnapshot(manual.Id));
        Assert.Throws<InvalidOperationException>(() => store.NewGame());
        Assert.Single(store.ListSnapshots());
        var restored = store.LoadSnapshot(manual.Id, true);
        Assert.Equal(1, restored.GetView().Time.Tick);
        Assert.Equal(2, GameSession.Load(Town + ".bak").GetView().Time.Tick);
        var outgoing = Assert.Single(store.ListSnapshots(), item => item.Id != manual.Id);
        Assert.Equal(2, outgoing.Time!.Value.Tick);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveSnapshotAsync(game));
        await game.CommitAsync(new Pass(2)); // stale callback
        Assert.Equal(1, store.Current()!.Time!.Value.Tick);
        Assert.True((await restored.CommitAsync(new Pass(1))).Committed);
        Assert.Equal(2, store.Current()!.Time!.Value.Tick);
        Assert.Equal(bytes, File.ReadAllBytes(FileOf(manual)));
        Assert.Equal(0, store.NewGame(true).GetView().Time.Tick);
        Assert.Equal(2, GameSession.Load(Town + ".bak").GetView().Time.Tick);
        Assert.Equal(3, store.ListSnapshots().Count);
        Assert.Equal(2, store.LoadSnapshot(outgoing.Id, true).GetView().Time.Tick);
        store.Dispose();
        using var relaunched = new DesktopSaves(folder.FullName);
        Assert.Equal(2, relaunched.Continue().GetView().Time.Tick);
        Assert.Equal(4, relaunched.ListSnapshots().Count);
    }

    [Fact]
    public async Task LoadIntoEmptyFolderWithExistingSnapshots()
    {
        DesktopSave first, second;
        using (var original = new DesktopSaves(folder.FullName))
        {
            var game = original.NewGame();
            first = await original.SaveSnapshotAsync(game);
            Assert.True((await game.CommitAsync(new Pass(0))).Committed);
            second = await original.SaveSnapshotAsync(game);
        }
        File.Move(Town, Town + ".away");
        File.Move(Town + ".bak", Town + ".away.bak");
        File.SetLastWriteTime(FileOf(first), DateTime.Now.AddDays(-1));
        using var store = new DesktopSaves(folder.FullName);
        Assert.Null(store.Current());
        Assert.Equal(new[] { second.Id, first.Id }, store.ListSnapshots().Select(save => save.Id));
        Assert.Equal(1, store.LoadSnapshot(second.Id).GetView().Time.Tick);
        Assert.Equal(1, GameSession.Load(Town).GetView().Time.Tick);
        Assert.Equal(2, store.ListSnapshots().Count);
    }

    [Fact]
    public async Task DamagedOrMissingSnapshotNeverDisplacesTheActiveTown()
    {
        using var store = new DesktopSaves(folder.FullName);
        Assert.Null(store.Current());
        Assert.Empty(store.ListSnapshots());
        Assert.Throws<IOException>(() => new DesktopSaves(folder.FullName));
        Assert.Throws<InvalidOperationException>(() => store.Continue());
        Assert.False(File.Exists(Town));
        var game = store.NewGame();
        var manual = await store.SaveSnapshotAsync(game);
        var before = File.ReadAllBytes(Town);
        File.WriteAllText(FileOf(manual), "{");
        Assert.NotNull(Assert.Single(store.ListSnapshots()).Error);
        Assert.Throws<InvalidDataException>(() => store.LoadSnapshot(manual.Id, true));
        Assert.Throws<InvalidDataException>(() => store.LoadSnapshot("../town", true));
        Assert.Throws<FileNotFoundException>(() => store.LoadSnapshot(Guid.NewGuid().ToString("N"), true));
        Assert.Equal(before, File.ReadAllBytes(Town));
        Assert.False(File.Exists(Town + ".bak"));
        Assert.Single(store.ListSnapshots());
        Assert.True((await game.CommitAsync(new Pass(0))).Committed);
        Assert.Equal(1, store.Current()!.Time!.Value.Tick);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("{}")]
    public async Task PreserveBrokenOrBackupOnlyTownEvenOnConfirmedReplacement(string? damaged)
    {
        using var store = new DesktopSaves(folder.FullName);
        var manual = await store.SaveSnapshotAsync(store.NewGame());
        File.Move(Town, Town + ".bak");
        if (damaged != null) File.WriteAllText(Town, damaged);
        var backup = File.ReadAllBytes(Town + ".bak");
        Assert.NotNull(store.Current()!.Error);
        Assert.Null(store.Current()!.Time);
        Assert.Throws<InvalidDataException>(() => store.Continue());
        Assert.Throws<InvalidDataException>(() => store.NewGame(true));
        Assert.Throws<InvalidDataException>(() => store.LoadSnapshot(manual.Id, true));
        Assert.Equal(backup, File.ReadAllBytes(Town + ".bak"));
        Assert.Equal(damaged, File.Exists(Town) ? File.ReadAllText(Town) : null);
        Assert.Single(store.ListSnapshots());
    }

    [Fact]
    public async Task FailedArchiveLeavesTheActiveAutosaveConnected()
    {
        using var store = new DesktopSaves(folder.FullName);
        var game = store.NewGame();
        var before = File.ReadAllBytes(Town);
        File.WriteAllText(Snapshots, "blocked");
        Assert.ThrowsAny<IOException>(() => store.NewGame(true));
        Assert.Equal(before, File.ReadAllBytes(Town));
        Assert.True((await game.CommitAsync(new Pass(0))).Committed);
        Assert.Equal(1, store.Current()!.Time!.Value.Tick);
    }

    [Fact]
    public async Task PendingReportStaysPausedAndCanBeReadAfterRestoring()
    {
        var game = ScriptedCrew.FundedCampaign(Town);
        async Task Act(TownCommand command) =>
            Assert.True((await game.CommitAsync(command with { Confirmed = true })).Committed);
        await Act(new StartRecruitment(0));
        foreach (var a in game.GetView().Applicants.Where(a => a.Person.Level == 1).Take(4))
            await Act(new Offer(0, a.Person.Id, OfferTerms.Improved));
        await Act(new FinishRecruitment(0));
        await Act(new StartExpeditionPreparation(1));
        var party = new PartyDraft([.. game.GetView().Roster.Select(h => h.Person.Id)], ["lantern", "lamp-oil"]);
        await Act(new Dispatch(1, party, "thuins-old-quarry", ExpeditionOrder.Explore));
        for (int tick = 2; tick < 8; tick++) await Act(new Pass(tick));
        using var store = new DesktopSaves(folder.FullName);
        game = store.Continue();
        await game.AcknowledgeDailyAccountsAsync(2);
        await Act(new AnswerIntroduction(8, game.GetView().Visitor!.Id, false));
        var report = game.GetView().BlockingNotice!.Id;
        Assert.Contains(":report:", report);
        var saved = await store.SaveSnapshotAsync(game);
        await game.AcknowledgeNoticeAsync(report);
        game = store.LoadSnapshot(saved.Id, true);
        Assert.Equal(report, game.GetView().BlockingNotice!.Id);
        Assert.Equal(8, game.GetView().Time.Tick);
        Assert.NotEqual(report, (await game.AcknowledgeNoticeAsync(report)).BlockingNotice?.Id);
        Assert.NotEqual(report, GameSession.Load(Town).GetView().BlockingNotice?.Id);
    }
}
