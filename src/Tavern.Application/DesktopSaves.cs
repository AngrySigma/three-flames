using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Tavern.Core.Simulation;

namespace Tavern.Application;

public sealed record DesktopSave(string Id, TownClock? Time, DateTime SavedLocal, string? Error);

// One desktop window owns the autosave. The menu serializes its actions.
public sealed class DesktopSaves : IDisposable
{
    private const string BackupOnly = "Only the backup remains. Restore town.json.bak to town.json to continue.";
    private readonly string town;
    private readonly string snapshots;
    private readonly FileStream townLock;
    private GameSession? active;
    private bool disposed;

    public DesktopSaves(string absoluteFolder)
    {
        if (!Path.IsPathFullyQualified(absoluteFolder))
            throw new ArgumentException("Use an absolute save folder.", nameof(absoluteFolder));
        Directory.CreateDirectory(absoluteFolder);
        town = Path.Combine(absoluteFolder, "town.json");
        snapshots = Path.Combine(absoluteFolder, "snapshots");
        townLock = File.Open(town + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }

    public DesktopSave? Current()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Exists(town)) return Describe(town, "town");
        return Exists(town + ".bak")
            ? new("town", null, File.GetLastWriteTime(town + ".bak"), BackupOnly)
            : null;
    }

    public IReadOnlyList<DesktopSave> ListSnapshots()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!Exists(snapshots)) return [];
        return Directory.EnumerateFiles(snapshots, "*.json")
            .Where(path => ValidId(Path.GetFileNameWithoutExtension(path)))
            .Select(path => Describe(path, Path.GetFileNameWithoutExtension(path)))
            .OrderByDescending(save => save.SavedLocal).ThenBy(save => save.Id, StringComparer.Ordinal).ToArray();
    }

    public GameSession Continue()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!HasTown()) throw new InvalidOperationException("There is no town to continue.");
        var (state, confirmed) = Read(town);
        return active ??= GameSession.FromSave(state, town, confirmed);
    }

    public GameSession NewGame(bool confirmReplacement = false, ulong seed = 4) =>
        Switch(confirmReplacement, () => GameSession.NewBundledCampaign(town, seed));

    public async Task<DesktopSave> SaveSnapshotAsync(GameSession session)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (active == null || active != session) throw new InvalidOperationException("This town is no longer active.");
        string path = NewSnapshot();
        await session.SaveCopyAsync(path, replaceExisting: false).ConfigureAwait(false);
        var saved = Describe(path, Path.GetFileNameWithoutExtension(path));
        if (saved.Error != null) throw new InvalidDataException(saved.Error);
        return saved;
    }

    public GameSession LoadSnapshot(string id, bool confirmReplacement = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!ValidId(id)) throw new InvalidDataException("Invalid saved game selection.");
        var (state, confirmed) = Read(Path.Combine(snapshots, id + ".json"));
        return Switch(confirmReplacement, () =>
        {
            var next = GameSession.FromSave(state, town, confirmed);
            BoundaryFile.Write(town, state, confirmed);
            return next;
        });
    }

    private GameSession Switch(bool confirmed, Func<GameSession> create)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        void Replace()
        {
            if (HasTown())
            {
                if (!confirmed) throw new InvalidOperationException("Confirm replacement of the current town first.");
                var outgoing = Read(town);
                BoundaryFile.Write(NewSnapshot(), outgoing.State, outgoing.Confirmed, replaceExisting: false);
            }
            active = create();
        }
        if (active == null) Replace();
        else active.ReleaseAutosave(Replace);
        return active!;
    }

    private bool HasTown()
    {
        if (Exists(town)) return true;
        if (Exists(town + ".bak")) throw new InvalidDataException(BackupOnly);
        if (active != null) throw new IOException("The current town file is missing.");
        return false;
    }

    private string NewSnapshot()
    {
        Directory.CreateDirectory(snapshots);
        return Path.Combine(snapshots, Guid.NewGuid().ToString("N") + ".json");
    }

    private static bool ValidId(string id) => Guid.TryParseExact(id, "N", out var guid) && guid.ToString("N") == id;

    // File.Exists also returns false for access errors. Never treat those as an empty slot.
    private static bool Exists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
    }

    private static DesktopSave Describe(string path, string id)
    {
        var date = File.GetLastWriteTime(path);
        try { return new(id, new TownClock(Read(path).State.Tick), date, null); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return new(id, null, date, ex.Message);
        }
    }

    private static (TownState State, bool Confirmed) Read(string path)
    {
        try { return (BoundaryFile.Read(path, out bool confirmed), confirmed); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or
            FormatException or OverflowException or NullReferenceException or KeyNotFoundException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("This town save is damaged and cannot be loaded.", ex);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        active?.ReleaseAutosave();
        townLock.Dispose();
        disposed = true;
    }
}
