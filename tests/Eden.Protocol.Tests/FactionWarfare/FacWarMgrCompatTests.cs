using Eden.Data.World.Characters;
using Eden.Data.World.Corporations;
using Eden.Data.World.FactionWarfare;
using Eden.Gameplay.FactionWarfare;
using Eden.Protocol.Flight;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;
using Eden.Protocol.Tests.PilotSessions;
using Eden.World.Runtime;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Eden.Protocol.Tests.FactionWarfare;

public sealed class FacWarMgrCompatTests
{
    private const int SystemId = 30000142;
    private const int CaldariMilitiaCorp = 1000180;

    [Fact]
    public void SolarSystemLoyaltyPointsDefaultsToZero()
    {
        TestClock clock = new();
        using TestWorld fixture = new(clock: clock, liveWorld: true);
        var pilot = fixture.Store.FindPilot(1000001)!;
        using var scope = fixture.Services.CreateScope();
        var router = scope.ServiceProvider.GetRequiredService<PilotCallRouter>();
        using PilotCallContext context = new(
            1000001,
            pilot.Account,
            [pilot],
            scope.ServiceProvider.GetRequiredService<FlightSessionFactory>().Create,
            42,
            SignedSettings.Empty
        );
        context.Select(pilot);

        var reply = Call(router, context, "facWarMgr", "GetSolarSystemLPs", [SystemId]);
        var success = Assert.IsType<PilotCallResult.Success>(reply);
        var decoded = Assert.IsType<long>(BlueMarshal.Decode(BlueMarshal.Encode(success.Reply)));
        Assert.Equal(0L, decoded);

        var exReply = Call(router, context, "facWarMgr", "GetSolarSystemLPsEx", [SystemId]);
        var exSuccess = Assert.IsType<PilotCallResult.Success>(exReply);
        var exDecoded = Assert.IsType<long>(BlueMarshal.Decode(BlueMarshal.Encode(exSuccess.Reply)));
        Assert.Equal(0L, exDecoded);
    }

    [Fact]
    public void DonateLoyaltyPointsTransfersCorpBalanceToSystemPool()
    {
        TestClock clock = new();
        using TestWorld fixture = new(clock: clock, liveWorld: true);
        CorporationAdministrationTests.CreateAndJoin(fixture);
        var live = fixture.Services.GetRequiredService<LiveWorld>();
        var pilot = fixture.Store.FindPilot(1000001)!;

        // Set standing with Caldari militia and directly enlist in the database.
        using (var action = live.Economy.Begin(TransactionParticipants.None))
        {
            var row = action.Set<SavedNpcStanding>().Find(pilot.PilotId, (long)MilitiaFaction.Caldari);
            row ??= action.Add(new SavedNpcStanding { PilotId = pilot.PilotId, SourceId = (int)MilitiaFaction.Caldari }).Entity;
            row.Value = 0;
            var enlistment =
                action.Set<SavedMilitiaEnlistment>().Find(pilot.PilotId)
                ?? action.Add(new SavedMilitiaEnlistment { PilotId = pilot.PilotId }).Entity;
            enlistment.DirectFaction = MilitiaFaction.Caldari;
            enlistment.DirectCooldownUntil = 0;
            enlistment.DirectEnlistmentStartedAt = clock.Now;
            action.Commit();
        }

        // Give the pilot's corporation a militia LP balance.
        using (var action = live.Economy.Begin(TransactionParticipants.None))
        {
            action
                .Set<SavedCorporationLoyaltyBalance>()
                .Add(
                    new()
                    {
                        CorporationId = pilot.CorpId,
                        IssuerCorporationId = CaldariMilitiaCorp,
                        Points = 500,
                    }
                );
            action.Commit();
        }

        using var scope = fixture.Services.CreateScope();
        var router = scope.ServiceProvider.GetRequiredService<PilotCallRouter>();
        using PilotCallContext context = new(
            1000001,
            pilot.Account,
            [pilot],
            scope.ServiceProvider.GetRequiredService<FlightSessionFactory>().Create,
            42,
            SignedSettings.Empty
        );
        context.Select(pilot);

        var reply = Call(router, context, "facWarMgr", "DonateLPsToSolarSystem", [50L, 50L]);
        var success = Assert.IsType<PilotCallResult.Success>(reply);
        Assert.Same(PilotCallResult.None, success);

        // System pool increased by the toIhub amount.
        var pool = scope.ServiceProvider.GetRequiredService<IMilitiaLoyaltyPool>();
        Assert.Equal(50, pool.ReadSystemLoyaltyPoints(SystemId));

        // Corp balance decreased by the donated amount.
        using (var check = live.Economy.Begin(TransactionParticipants.None))
        {
            var balance = check.Set<SavedCorporationLoyaltyBalance>().Find((int)pilot.CorpId, CaldariMilitiaCorp);
            Assert.Equal(450, balance?.Points);
        }
    }

    [Fact]
    public void DonateLoyaltyPointsRejectsInsufficientBalance()
    {
        TestClock clock = new();
        using TestWorld fixture = new(clock: clock, liveWorld: true);
        CorporationAdministrationTests.CreateAndJoin(fixture);
        var live = fixture.Services.GetRequiredService<LiveWorld>();
        var pilot = fixture.Store.FindPilot(1000001)!;

        // Set standing with Caldari militia and directly enlist in the database.
        using (var action = live.Economy.Begin(TransactionParticipants.None))
        {
            var row = action.Set<SavedNpcStanding>().Find(pilot.PilotId, (long)MilitiaFaction.Caldari);
            row ??= action.Add(new SavedNpcStanding { PilotId = pilot.PilotId, SourceId = (int)MilitiaFaction.Caldari }).Entity;
            row.Value = 0;
            var enlistment =
                action.Set<SavedMilitiaEnlistment>().Find(pilot.PilotId)
                ?? action.Add(new SavedMilitiaEnlistment { PilotId = pilot.PilotId }).Entity;
            enlistment.DirectFaction = MilitiaFaction.Caldari;
            enlistment.DirectCooldownUntil = 0;
            enlistment.DirectEnlistmentStartedAt = clock.Now;
            action.Commit();
        }

        // Give the pilot's corporation a small militia LP balance (less than the donation amount).
        using (var action = live.Economy.Begin(TransactionParticipants.None))
        {
            action
                .Set<SavedCorporationLoyaltyBalance>()
                .Add(
                    new()
                    {
                        CorporationId = pilot.CorpId,
                        IssuerCorporationId = CaldariMilitiaCorp,
                        Points = 10,
                    }
                );
            action.Commit();
        }

        using var scope = fixture.Services.CreateScope();
        var router = scope.ServiceProvider.GetRequiredService<PilotCallRouter>();
        using PilotCallContext context = new(
            1000001,
            pilot.Account,
            [pilot],
            scope.ServiceProvider.GetRequiredService<FlightSessionFactory>().Create,
            42,
            SignedSettings.Empty
        );
        context.Select(pilot);

        var reply = Call(router, context, "facWarMgr", "DonateLPsToSolarSystem", [50L, 10L]);
        var failure = Assert.IsType<PilotCallResult.Failure>(reply);
        Assert.Contains("does not have that many loyalty points", failure.Message);
    }

    [Fact]
    public void ControlBunkerReturnsNoneWhenNoHub()
    {
        TestClock clock = new();
        using TestWorld fixture = new(clock: clock, liveWorld: true);
        var pilot = fixture.Store.FindPilot(1000001)!;
        using var scope = fixture.Services.CreateScope();
        var router = scope.ServiceProvider.GetRequiredService<PilotCallRouter>();
        using PilotCallContext context = new(
            1000001,
            pilot.Account,
            [pilot],
            scope.ServiceProvider.GetRequiredService<FlightSessionFactory>().Create,
            42,
            SignedSettings.Empty
        );
        context.Select(pilot);

        // No hub exists in the system yet.
        var reply = Call(router, context, "facWarMgr", "GetControlBunkerIDInSystem", []);
        Assert.Same(PilotCallResult.None, reply);
    }

    [Fact]
    public void RefreshCorpsReturnsNone()
    {
        TestClock clock = new();
        using TestWorld fixture = new(clock: clock, liveWorld: true);
        var pilot = fixture.Store.FindPilot(1000001)!;
        using var scope = fixture.Services.CreateScope();
        var router = scope.ServiceProvider.GetRequiredService<PilotCallRouter>();
        using PilotCallContext context = new(
            1000001,
            pilot.Account,
            [pilot],
            scope.ServiceProvider.GetRequiredService<FlightSessionFactory>().Create,
            42,
            SignedSettings.Empty
        );
        context.Select(pilot);

        var reply = Call(router, context, "facWarMgr", "RefreshCorps", []);
        Assert.Same(PilotCallResult.None, reply);
    }

    private static PilotCallResult Call(PilotCallRouter router, PilotCallContext context, string service, string method, object?[] args)
    {
        return router.Call(context, service, method, BlueMarshal.Decode(BlueMarshal.Encode(args)), _ => { });
    }
}
