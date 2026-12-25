using Eden.Data.World.Sovereignty;
using Eden.Gameplay.Alliances;
using Eden.Gameplay.Corporations;
using Eden.Protocol.Alliances;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;
using Eden.Protocol.Tests.Fixtures;
using Eden.Protocol.Tests.PilotSessions;
using Eden.World.Runtime;
using Eden.World.Storage;
using Microsoft.Extensions.DependencyInjection;
using static Eden.Protocol.Tests.Alliances.AllianceCreationTests;

namespace Eden.Protocol.Tests.Alliances;

public sealed class AllianceReplyTests
{
    [Fact]
    public void AllianceReplyHasEighteenColumnsIncludingPrimeTimeAndCapital()
    {
        using TestWorld world = new(liveWorld: true);
        Corporation(world);
        int alliance = world.Services.GetRequiredService<IAlliances>().Create(Ceo, Details()).Alliance.Id;

        using CorporationTestClient client = new(world, 1000001);
        var reply = Assert.IsType<AllianceReply>(
            Assert.IsType<PilotCallResult.Success>(client.CallService("allianceRegistry", "GetAlliancePublicInfo", [(long)alliance])).Reply
        );

        var constructor = Assert.IsType<BlueConstructor>(reply.ToBlue());
        var descriptor = Assert.IsType<BlueConstructor>(constructor.Arguments[0]!);
        var columns = (object?[])descriptor.Arguments[0]!;
        var values = (object?[])constructor.Arguments[1]!;

        Assert.Equal(18, columns.Length);
        Assert.Equal(18, values.Length);

        // Original columns unchanged.
        Assert.Equal("allianceID", (string)((object?[])columns[0]!)[0]!);
        Assert.Equal("deleted", (string)((object?[])columns[13]!)[0]!);
        Assert.False(Assert.IsType<bool>(values[13])); // deleted is false for a live alliance

        // New columns appended after deleted, matching Space-Offline ALLIANCE_COLUMNS.
        Assert.Equal("currentCapital", (string)((object?[])columns[14]!)[0]!);
        Assert.Equal((long)BlueColumnType.Int32, (long)((object?[])columns[14]!)[1]!);
        Assert.Null(values[14]); // No sovereignty capital yet.

        Assert.Equal("currentPrimeHour", (string)((object?[])columns[15]!)[0]!);
        Assert.Equal((long)BlueColumnType.Int32, (long)((object?[])columns[15]!)[1]!);
        Assert.Equal(18, Assert.IsType<int>(values[15])); // SovereigntyWarfareRules.DefaultPrimeHour

        Assert.Equal("newPrimeHour", (string)((object?[])columns[16]!)[0]!);
        Assert.Equal((long)BlueColumnType.Int32, (long)((object?[])columns[16]!)[1]!);
        Assert.Null(values[16]);

        Assert.Equal("newPrimeHourValidAfter", (string)((object?[])columns[17]!)[0]!);
        Assert.Equal((long)BlueColumnType.FileTime, (long)((object?[])columns[17]!)[1]!);
        Assert.Null(values[17]);
    }

    [Fact]
    public void AllianceReplySurfacesRealPrimeTimeAndCapital()
    {
        using TestWorld world = new(liveWorld: true);
        Corporation(world);
        int alliance = world.Services.GetRequiredService<IAlliances>().Create(Ceo, Details()).Alliance.Id;

        long now = world.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime.ToFileTimeUtc();
        {
            using var action = world.Services.GetRequiredService<LiveWorld>().Economy.Begin(TransactionParticipants.None);
            action
                .Set<SavedSovereigntyPrime>()
                .Add(
                    new SavedSovereigntyPrime
                    {
                        AllianceId = alliance,
                        CurrentHour = 10,
                        NewHour = 14,
                        ValidAfter = now + TimeSpan.TicksPerDay,
                    }
                );
            action
                .Set<SavedSovereigntyCapital>()
                .Add(
                    new SavedSovereigntyCapital
                    {
                        AllianceId = alliance,
                        CurrentSystemId = 30000142,
                        CurrentSince = 0,
                    }
                );
            action.Commit();
        }

        using CorporationTestClient client = new(world, 1000001);
        var reply = Assert.IsType<AllianceReply>(
            Assert.IsType<PilotCallResult.Success>(client.CallService("allianceRegistry", "GetAlliancePublicInfo", [(long)alliance])).Reply
        );

        var constructor = Assert.IsType<BlueConstructor>(reply.ToBlue());
        var values = (object?[])constructor.Arguments[1]!;

        Assert.Equal(30000142, Assert.IsType<int>(values[14])); // currentCapital
        Assert.Equal(10, Assert.IsType<int>(values[15])); // currentPrimeHour
        Assert.Equal(14, Assert.IsType<int>(values[16])); // newPrimeHour
        Assert.Equal(now + TimeSpan.TicksPerDay, Assert.IsType<long>(values[17])); // newPrimeHourValidAfter
    }

    [Fact]
    public void GetRankedAlliancesIncludesExtendedColumns()
    {
        using TestWorld world = new(liveWorld: true);
        Corporation(world);
        int alliance = world.Services.GetRequiredService<IAlliances>().Create(Ceo, Details()).Alliance.Id;

        long now = world.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime.ToFileTimeUtc();
        {
            using var action = world.Services.GetRequiredService<LiveWorld>().Economy.Begin(TransactionParticipants.None);
            action
                .Set<SavedSovereigntyPrime>()
                .Add(
                    new SavedSovereigntyPrime
                    {
                        AllianceId = alliance,
                        CurrentHour = 6,
                        NewHour = null,
                        ValidAfter = null,
                    }
                );
            action
                .Set<SavedSovereigntyCapital>()
                .Add(
                    new SavedSovereigntyCapital
                    {
                        AllianceId = alliance,
                        CurrentSystemId = 30003995,
                        CurrentSince = 0,
                    }
                );
            action.Commit();
        }

        using CorporationTestClient client = new(world, 1000001);
        var rankings = Assert.IsType<AllianceRankingsReply>(
            Assert.IsType<PilotCallResult.Success>(client.CallService("allianceRegistry", "GetRankedAlliances", [0L])).Reply
        );

        var allianceReply = Assert.Single(rankings.Alliances);
        var constructor = Assert.IsType<BlueConstructor>(allianceReply.ToBlue());
        var values = (object?[])constructor.Arguments[1]!;

        Assert.Equal(6, Assert.IsType<int>(values[15])); // currentPrimeHour
        Assert.Equal(30003995, Assert.IsType<int>(values[14])); // currentCapital
    }
}
