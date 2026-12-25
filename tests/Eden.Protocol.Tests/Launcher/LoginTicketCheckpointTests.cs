using System.Collections.Concurrent;
using Eden.Infrastructure.Diagnostics;
using Eden.Protocol.Tests.Persistence;
using Eden.Server.Launcher;
using Eden.World.Runtime;
using Eden.World.Storage;

namespace Eden.Protocol.Tests.Launcher;

public sealed class LoginTicketCheckpointTests
{
    private const string Password = "checkpoint ticket password";

    [Fact]
    public async Task ConcurrentTicketsDoNotWaitForAnUnrelatedCheckpoint()
    {
        using TestWorld world = new();
        CheckpointClock clock = new(new TestClock());
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        bool pause = false;
        using LiveWorld live = new(
            new(world.Path),
            clock,
            _ => { },
            (snapshot, path) =>
            {
                if (pause)
                {
                    entered.Set();
                    Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
                }
                LiveWorld.PersistSnapshot(snapshot, path);
            }
        );
        LauncherStore store = new(new(world.Path), clock);
        store.Initialize();
        var account = store.Register(new("Concurrent tickets", Password));
        var session = store.SignIn(new("Concurrent tickets", Password, true));
        string initial = (await store.IssueTicketAsync(session.AccessToken)).Ticket;
        live.ObjectsChanged();
        pause = true;
        Task saving = live.FlushAsync();
        Task<long?[]>? logins = null;
        ConcurrentBag<PerformanceSample> samples = [];
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            logins = Task.WhenAll(
                Enumerable
                    .Range(0, 4)
                    .Select(_ =>
                        Task.Run(async () =>
                        {
                            using var metrics = SessionPerformance.Capture("ticket", samples.Add);
                            string ticket = (await store.IssueTicketAsync(session.AccessToken)).Ticket;
                            return await store.ConsumeTicketAsync(ticket);
                        })
                    )
            );
            Assert.All(await logins.WaitAsync(TimeSpan.FromSeconds(2)), id => Assert.Equal(account.AccountId, id));
            Assert.Equal(account.AccountId, await store.ConsumeTicketAsync(initial).WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Null(await store.ConsumeTicketAsync(initial));
            Assert.False(saving.IsCompleted);
            Assert.Equal(4, samples.Count);
            Assert.All(
                samples,
                sample =>
                {
                    Assert.Equal(0, sample.Commands);
                    Assert.Equal(0, sample.Connections);
                    Assert.Equal(0, sample.Fittings);
                }
            );
        }
        finally
        {
            pause = false;
            release.Set();
            await saving;
            if (logins is not null)
            {
                await logins;
            }
        }
        await live.FlushAsync();
        Assert.Null(live.LastSaveFailure);
    }

    [Fact]
    public async Task AuthenticationWritesSurviveAnOlderCheckpointWithoutWaitingForIt()
    {
        using TestWorld world = new();
        var database = new WorldDatabase(world.Path);
        CheckpointClock clock = new(new TestClock());
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        bool pause = false;
        using LiveWorld live = new(
            database,
            clock,
            _ => { },
            (snapshot, path) =>
            {
                if (pause)
                {
                    entered.Set();
                    Assert.True(release.Wait(TimeSpan.FromSeconds(15)));
                }
                LiveWorld.PersistSnapshot(snapshot, path);
            }
        );
        LauncherStore store = new(database, clock);
        var existingAccount = store.Register(new("Existing account", Password));
        var existingSession = store.SignIn(new(existingAccount.UserName, Password, true));
        await live.FlushAsync();
        live.ObjectsChanged();
        pause = true;
        Task saving = live.FlushAsync();
        Task<(SessionReply Initial, SessionReply Rotated)>? authentication = null;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            authentication = Task.Run(() =>
            {
                var rotated = store.Refresh(existingSession.RefreshToken!);
                var added = store.Register(new("New account", Password));
                return (store.SignIn(new(added.UserName, Password, true)), rotated);
            });
            var (initial, rotated) = await authentication.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.False(saving.IsCompleted);
            AssertSavedAuthentication("before-install.sqlite", initial, rotated);
        }
        finally
        {
            pause = false;
            release.Set();
            await saving;
            if (authentication is not null)
            {
                await authentication;
            }
        }

        // Read the installed snapshot through a fresh owner. Its original view
        // predated both the new account and the refresh rotation.
        var (savedInitial, savedRotated) = await authentication!;
        AssertSavedAuthentication("after-install.sqlite", savedInitial, savedRotated);
        Assert.Null(live.LastSaveFailure);

        void AssertSavedAuthentication(string name, SessionReply initial, SessionReply rotated)
        {
            string path = Path.Combine(Path.GetDirectoryName(world.Path)!, name);
            File.Copy(world.Path, path);
            var restoredDatabase = new WorldDatabase(path);
            using LiveWorld restored = new(restoredDatabase, clock, _ => { });
            LauncherStore reopened = new(restoredDatabase, clock);
            reopened.AuthorizeAccess(initial.AccessToken);
            reopened.AuthorizeAccess(rotated.AccessToken);
            Assert.Equal(initial.AccountId, reopened.Refresh(initial.RefreshToken!).AccountId);
            Assert.Throws<LauncherException>(() => reopened.Refresh(existingSession.RefreshToken!));
            Assert.Throws<LauncherException>(() => reopened.AuthorizeAccess(rotated.AccessToken));
        }
    }

    [Fact]
    public void FailedAuthenticationWriteLeavesTheResidentRefreshUsable()
    {
        using TestWorld world = new(liveWorld: true);
        LauncherStore store = new(new(world.Path), new TestClock());
        var account = store.Register(new("Retry account", Password));
        var session = store.SignIn(new(account.UserName, Password, true));
        using (var disk = WorldConnections.FileConnection(world.Path))
        {
            disk.Open();
            using var command = disk.CreateCommand();
            command.CommandText = """
                CREATE TRIGGER FailRefresh BEFORE UPDATE ON LauncherRefresh
                BEGIN SELECT RAISE(ABORT, 'Simulated durable refresh failure'); END;
                """;
            command.ExecuteNonQuery();
        }
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => store.Refresh(session.RefreshToken!));
        store.AuthorizeAccess(session.AccessToken);

        using (var disk = WorldConnections.FileConnection(world.Path))
        {
            disk.Open();
            using var command = disk.CreateCommand();
            command.CommandText = "DROP TRIGGER FailRefresh";
            command.ExecuteNonQuery();
        }
        var renewed = store.Refresh(session.RefreshToken!);
        store.AuthorizeAccess(renewed.AccessToken);
        Assert.Throws<LauncherException>(() => store.AuthorizeAccess(session.AccessToken));
    }

    [Fact]
    public async Task RestoringACheckpointCannotReplayConsumedOrUnusedTicketsButKeepsRememberedSignIn()
    {
        using TestWorld world = new();
        CheckpointClock clock = new(new TestClock());
        var database = new WorldDatabase(world.Path);
        using LiveWorld live = new(database, clock, _ => { });
        LauncherStore store = new(database, clock);
        store.Initialize();
        var account = store.Register(new("Restart tickets", Password));
        var session = store.SignIn(new("Restart tickets", Password, true));
        string used = (await store.IssueTicketAsync(session.AccessToken)).Ticket;
        string unused = (await store.IssueTicketAsync(session.AccessToken)).Ticket;
        await live.FlushAsync();
        string restoredPath = Path.Combine(Path.GetDirectoryName(world.Path)!, "restored.sqlite");
        File.Copy(world.Path, restoredPath);
        Assert.Equal(account.AccountId, await store.ConsumeTicketAsync(used));

        var restoredDatabase = new WorldDatabase(restoredPath);
        using LiveWorld restored = new(restoredDatabase, clock, _ => { });
        LauncherStore reopened = new(restoredDatabase, clock);
        reopened.Initialize();
        Assert.Null(await reopened.ConsumeTicketAsync(used));
        Assert.Null(await reopened.ConsumeTicketAsync(unused));
        Assert.Null(await reopened.ConsumeTicketAsync("eden3.invalid"));
        var refreshed = reopened.Refresh(session.RefreshToken!);
        Assert.Equal(account.AccountId, refreshed.AccountId);
        string current = (await reopened.IssueTicketAsync(refreshed.AccessToken)).Ticket;
        var attempts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => reopened.ConsumeTicketAsync(current))));
        Assert.Single(attempts, id => id == account.AccountId);
        Assert.Equal(3, attempts.Count(id => id is null));
        Assert.Null(await store.ConsumeTicketAsync(current));
        Assert.Equal(account.AccountId, await store.ConsumeTicketAsync(unused));
    }
}
