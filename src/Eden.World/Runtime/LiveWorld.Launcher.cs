using Eden.World.Runtime.Economy;
using Eden.World.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Eden.World.Runtime;

internal sealed partial class LiveWorld
{
    // Only the final file replacement shares this gate with launcher writes.
    private readonly object _checkpointInstallGate = new();
    private readonly Queue<(long PrecedingGeneration, EconomyCheckpoint Changes)> _durableLauncherChanges = new();

    internal void PersistLauncherChanges(EconomyCheckpoint changes)
    {
        if (changes.Count == 0)
        {
            return;
        }
        if (
            !HasPersistenceOwnership
            || changes.Sequences.Any(sequence => sequence.Name != "WorldAccount")
            || changes.Tables.Any(table =>
                table.Table is not ("WorldAccount" or "LauncherCredential" or "LauncherSession" or "LauncherRefresh")
            )
        )
        {
            throw new InvalidOperationException(
                "Only launcher authentication and account creation can commit directly to the saved world."
            );
        }

        lock (_checkpointInstallGate)
        {
            long generation = Interlocked.Read(ref _generation);
            ApplyLauncherChanges(_path, [changes]);
            _durableLauncherChanges.Enqueue((generation, changes));
        }
    }

    private void SaveCheckpointFile(WorldSnapshot snapshot)
    {
        bool capturedOnDisk = _persist is null && snapshot.CaptureFile is not null;
        string staging = capturedOnDisk ? snapshot.CaptureFile! : WorldScratchFiles.StagingPath(_path);
        try
        {
            if (capturedOnDisk)
            {
                snapshot.Database.Close();
            }
            else
            {
                (_persist ?? WriteCheckpointFile)(snapshot.Database, staging);
            }
            FlushCheckpointFile(staging);

            lock (_checkpointInstallGate)
            {
                // A successful authentication commit is already durable in the old file.
                // Preserve it when an earlier snapshot replaces that file.
                var missing = _durableLauncherChanges
                    .Where(commit => commit.PrecedingGeneration >= snapshot.Generation)
                    .Select(commit => commit.Changes)
                    .ToArray();
                if (missing.Length != 0)
                {
                    ApplyLauncherChanges(staging, missing);
                }
                InstallCheckpointFile(staging, _path);
                _durableLauncherChanges.Clear();
            }
        }
        finally
        {
            if (!capturedOnDisk)
            {
                WorldScratchFiles.Delete(staging);
            }
        }
    }

    private static void ApplyLauncherChanges(string path, IReadOnlyList<EconomyCheckpoint> commits)
    {
        using var disk = WorldConnections.FileConnection(path, SqliteOpenMode.ReadWrite);
        using WorldDbContext world = new(disk);
        world.Database.OpenConnection();
        world.Database.ExecuteSqlRaw("PRAGMA synchronous=FULL");
        using var transaction = world.Database.BeginTransaction();
        foreach (var commit in commits)
        {
            commit.Apply(world);
        }
        transaction.Commit();
    }
}
