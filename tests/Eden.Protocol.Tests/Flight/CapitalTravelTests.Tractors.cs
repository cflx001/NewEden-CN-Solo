using Eden.Data.World.Flight;
using Eden.Data.World.Inventory;
using Eden.Data.World.Loot;
using Eden.Gameplay.Combat;
using Eden.Gameplay.Flight;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Loot;
using Eden.Protocol.Docking;
using Eden.Protocol.Flight;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;
using Eden.World.Flight;
using Eden.World.Loot;
using Eden.World.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Eden.Protocol.Tests.Flight;

public sealed partial class CapitalTravelTests
{
    [Theory]
    [InlineData(MobileTractorRules.Standard, 1000)]
    [InlineData(MobileTractorRules.Packrat, 1250)]
    [InlineData(MobileTractorRules.Magpie, 1500)]
    [InlineData(MobileTractorRules.Sanguine, 1000)]
    [InlineData(MobileTractorRules.Consortium, 2000)]
    public void TractorDeploysOneFromShipAndMovesNearestLegalWreckAtCatalogSpeed(int type, int speed)
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        long pilot = client.Pilot.PilotId;
        long ship = client.Pilot.ShipId;
        long stack = f.Grant(pilot, ship, InventoryFlag.Cargo, type, 2);
        long unit = DropMobile(client, stack, type == MobileTractorRules.Consortium);
        var location = Assert.Single(f.Travel.Deployables(Jan));
        Assert.Equal(type, location.TypeId);
        Assert.False(location.CynoDeployable!.Active);
        Assert.Equal(1, f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(stack)!.Quantity));
        long other = f.Grant(
            pilot,
            ship,
            InventoryFlag.Cargo,
            type == MobileTractorRules.Magpie ? MobileTractorRules.Standard : MobileTractorRules.Magpie,
            1
        );
        Assert.IsType<PilotCallResult.Failure>(client.Call("ship", "Drop", new List<object?> { new object?[] { other, 1L } }, null, false));
        Assert.Equal(1, f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(other)!.Quantity));
        var origin = location.Position;
        long target = TractorWreck(f, origin, 22_000, pilot);
        long second = TractorWreck(f, origin, 23_000, pilot);
        long denied = TractorWreck(f, origin, 3_000, 90000002);
        double Distance(long id) => f.Live.Economy.Inspect(w => w.Set<WorldWreck>().Find(id)!.X - origin.X);
        AdvanceUnit(f, 9);
        Assert.Equal(22_000, Distance(target), 2);
        AdvanceUnit(f, 1);
        Assert.True(Assert.Single(f.Travel.Deployables(Jan)).CynoDeployable!.Active);
        AdvanceUnit(f, 5);
        AdvanceUnit(f, 0);
        Assert.Equal(22_000 - speed * 5, Distance(target), 2);
        Assert.Equal(23_000, Distance(second), 2);
        Assert.Equal(3_000, Distance(denied), 2);
        Assert.True(f.Travel.IsTractorUnit(unit));
    }

    [Theory]
    [InlineData(60003760)]
    [InlineData(2000000000933)]
    public async Task DockingNotificationsBracketExactlyOneSessionChange(long location)
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        var context = client.Context;
        context.Flight.NotificationsBeforeFlight.Add(new DockingAccepted(location));
        List<string> order = [];
        var output = new PilotSessionOutput(
            context,
            1000001,
            51,
            _ =>
            {
                order.Add("packet");
                return Task.CompletedTask;
            },
            order.Add
        );
        await output.AnnounceTransitionAsync(context.Pilot);
        Assert.Equal(["Notify OnDockingAccepted.", "packet", "packet", "Notify OnDockingFinished.", "packet"], order.Take(5));
        Assert.Empty(context.Flight.NotificationsBeforeFlight.OfType<DockingAccepted>());
    }

    [Fact]
    public void UnitAdvertisesMovingBallAndBeamThenStopsAtPickupRange()
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        long pilot = client.Pilot.PilotId;
        long unit = DropMobile(client, f.Grant(pilot, client.Pilot.ShipId, InventoryFlag.Cargo, MobileTractorRules.Standard, 1));
        var origin = Assert.Single(f.Travel.Deployables(Jan)).Position;
        long wreck = TractorWreck(f, origin, 5000, pilot);
        var wrecks = f.Db.Services.GetRequiredService<IWrecks>();
        WreckContact Current() => wrecks.List(Jan, f.Clock.Now).Single(w => w.Id == wreck);
        var idle = Current();
        Assert.Null(idle.Tractor);
        AdvanceUnit(f, 10);
        var moving = Current();
        Assert.Equal(unit, moving.Tractor!.UnitId);
        var snapshot = Ballpark.AddWrecks([moving], 1).State;
        Assert.Equal((byte)NavigationMode.Goto, snapshot[13]);
        Assert.Equal(1000f, BitConverter.ToSingle(snapshot, 68));
        Assert.Equal(-1000, BitConverter.ToDouble(snapshot, 72));
        Assert.Equal(moving.Tractor.Destination.X, BitConverter.ToDouble(snapshot, snapshot.Length - 24));
        Assert.Equal(-1000, moving.Tractor.Velocity.X, 3);
        List<DestinyCommand> commands = [];
        FlightScene.UpdateTractor(idle, moving, commands.Add);
        Assert.Contains(
            commands,
            c => c is DestinyCommand.TimedSpecialEffect { Start: true, Duration: > 1000, Graphic: "effects.TractorBeam" }
        );
        Assert.Contains(commands, c => c is DestinyCommand.GotoPoint);
        Assert.Contains(commands, c => c is DestinyCommand.SetBallVelocity { X: -1000 });
        commands.Clear();
        AdvanceUnit(f, 1);
        var next = Current();
        Assert.Equal(4000, next.Position.X - origin.X, 2);
        FlightScene.UpdateTractor(moving, next, commands.Add);
        Assert.Empty(commands);
        AdvanceUnit(f, 4);
        var arrived = Current();
        Assert.Null(arrived.Tractor);
        Assert.Equal(moving.Tractor.Destination.X, arrived.Position.X, 2);
        FlightScene.UpdateTractor(next, arrived, commands.Add);
        Assert.Contains(commands, c => c is DestinyCommand.SpecialEffect { Start: false });
        Assert.Contains(commands, c => c is DestinyCommand.Stop);
        Assert.Contains(commands, c => c is DestinyCommand.SetBallVelocity { X: 0 });
    }

    [Fact]
    public void TractorCoalescesLootAndSupportsOnlyInBayNativeStackOperations()
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        long pilot = client.Pilot.PilotId;
        long ship = client.Pilot.ShipId;
        long unit = DropMobile(client, f.Grant(pilot, ship, InventoryFlag.Cargo, MobileTractorRules.Standard, 1));
        var origin = Assert.Single(f.Travel.Deployables(Jan)).Position;
        long wreck = TractorWreck(f, origin, 500, pilot);
        f.Grant(pilot, wreck, InventoryFlag.None, Cargo, 4);
        f.Grant(pilot, TractorWreck(f, origin, 700, pilot), InventoryFlag.None, Cargo, 6);
        AdvanceUnit(f, 10);
        var wrecks = f.Db.Services.GetRequiredService<IWrecks>();
        IReadOnlyList<InventoryItem> Items() => wrecks.Read(pilot, unit, f.Clock.Now).Items;
        long retained = Assert.Single(Items()).Id;
        Assert.Equal(10, Assert.Single(Items()).Quantity);
        long source = f.Grant(pilot, unit, InventoryFlag.Cargo, Cargo, 7);
        long other = f.Grant(pilot, unit, InventoryFlag.Cargo, MobileTractorRules.Magpie, 1);
        var bind = Assert.IsType<PilotCallResult.Success>(client.Call("invbroker", "GetInventoryFromId", unit, 0L));
        string service = client.Context.ResolveReference(Assert.IsType<BlueObjectReference>(bind.Reply.ToBlue()).Id)!;
        PilotCallResult Merge(long id, long from) =>
            client.Call(service, "MultiMerge", new List<object?> { new object?[] { id, retained, 3L } }, from);
        Assert.Throws<InvalidDataException>(() => f.Travel.StackTractor(pilot + 1, unit, null));
        Assert.IsType<PilotCallResult.Failure>(Merge(source, ship));
        Assert.IsType<PilotCallResult.Failure>(Merge(other, unit));
        Assert.IsType<PilotCallResult.Success>(Merge(source, unit));
        Assert.Equal(13, Items().Single(i => i.Id == retained).Quantity);
        Assert.IsType<PilotCallResult.Success>(client.Call(service, "StackAll", (long)InventoryFlag.Cargo));
        Assert.Equal(2, Items().Count);
        Assert.Equal(17, Items().Single(i => i.Id == retained).Quantity);
        Assert.Equal(1, Items().Single(i => i.Id == other).Quantity);
    }

    [Fact]
    public async Task TractorLootSurvivesRestartAndNativeTakeScoopAndExpiryConserveItems()
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        long pilot = client.Pilot.PilotId;
        long ship = client.Pilot.ShipId;
        long stack = f.Grant(pilot, ship, InventoryFlag.Cargo, MobileTractorRules.Consortium, 2);
        long unit = DropMobile(client, stack);
        var origin = Assert.Single(f.Travel.Deployables(Jan)).Position;
        long wreck = TractorWreck(f, origin, 10_000, pilot);
        long loot = f.Grant(pilot, wreck, InventoryFlag.None, Cargo, 10);
        var wrecks = f.Db.Services.GetRequiredService<IWrecks>();
        Assert.Throws<InvalidDataException>(() => wrecks.Read(pilot, unit, f.Clock.Now));
        AdvanceUnit(f, 15);
        Assert.Throws<InvalidDataException>(() => wrecks.Read(90000002, unit, f.Clock.Now));
        Assert.Throws<InvalidDataException>(() => f.Travel.ScoopTractor(90000002, ship, unit, InventoryFlag.Cargo));
        Assert.Equal(loot, Assert.Single(wrecks.Read(pilot, unit, f.Clock.Now).Items).Id);
        await f.Live.FlushAsync();
        f.Reopen(restart: true);
        Assert.True(f.Travel.IsTractorUnit(unit));
        Assert.Equal(27000, wrecks.Read(pilot, unit, f.Clock.Now).Capacity);
        var bind = Assert.IsType<PilotCallResult.Success>(client.Call("invbroker", "GetInventoryFromId", unit, 0L));
        string service = client.Context.ResolveReference(Assert.IsType<BlueObjectReference>(bind.Reply.ToBlue()).Id)!;
        Assert.IsType<PilotCallResult.Success>(client.Call(service, "List", (long)InventoryFlag.Cargo));
        Assert.IsType<PilotCallResult.Success>(client.Call(service, "GetCapacity"));
        Assert.IsType<PilotCallResult.Failure>(client.Call(service, "Add", stack, ship));
        var result = client.CallWithKeywords("@ship", "Add", new() { ["flag"] = 5L, ["qty"] = 4L }, loot, unit);
        Assert.IsType<PilotCallResult.Success>(result);
        Assert.Equal(6, Assert.Single(wrecks.Read(pilot, unit, f.Clock.Now).Items).Quantity);
        Assert.Equal(f.Clock.Now + TimeSpan.FromDays(2).Ticks, Assert.Single(f.Travel.Deployables(Jan)).CynoDeployable!.ExpiresAt);
        Assert.Same(PilotCallResult.None, client.Call("ship", "Scoop", unit));
        Assert.False(f.Travel.IsTractorUnit(unit));
        Assert.Equal(ship, f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(unit)!.LocationId));
        long can = f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(loot)!.LocationId);
        Assert.True(JetcanRules.IsJetcan(can));
        Assert.Equal(6, Assert.Single(wrecks.Read(pilot, can, f.Clock.Now).Items).Quantity);
        Assert.Throws<InvalidDataException>(() => f.Travel.ScoopTractor(pilot, ship, unit, InventoryFlag.Cargo));
        long next = DropMobile(client, stack);
        AdvanceUnit(f, 10);
        Assert.Equal(6, Assert.Single(wrecks.Read(pilot, next, f.Clock.Now).Items).Quantity);
        Assert.Null(f.Live.Economy.Inspect(w => w.Set<SavedJetcan>().Find(can)));
        AdvanceUnit(f, 172800);
        Assert.False(f.Travel.IsTractorUnit(next));
        Assert.Null(f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(loot)));
    }

    [Fact]
    public void TractorRespectsCapacityDistanceAndOwnershipOnEveryOperation()
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        long pilot = client.Pilot.PilotId;
        long ship = client.Pilot.ShipId;
        long stack = f.Grant(pilot, ship, InventoryFlag.Cargo, MobileTractorRules.Standard, 1);
        long unit = DropMobile(client, stack);
        var origin = Assert.Single(f.Travel.Deployables(Jan)).Position;
        long wreck = TractorWreck(f, origin, 1_000, pilot);
        long loot = f.Grant(pilot, wreck, InventoryFlag.None, Cargo, 28);
        using (var action = f.Live.Economy.Begin(TransactionParticipants.None))
        {
            action.Set<OwnedItem>().Find(loot)!.VolumeOverride = 1000;
            action.Commit();
        }
        AdvanceUnit(f, 10);
        var wrecks = f.Db.Services.GetRequiredService<IWrecks>();
        var portion = Assert.Single(wrecks.Read(pilot, unit, f.Clock.Now).Items);
        Assert.Equal(27, portion.Quantity);
        Assert.Equal(1, f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(loot)!.Quantity));
        AdvanceUnit(f, 5);
        Assert.Equal(27, Assert.Single(wrecks.Read(pilot, unit, f.Clock.Now).Items).Quantity);
        f.Db.Store.SetPosition(ship, origin + new SpacePosition(50000, 0, 0), Jan);
        Assert.Throws<InvalidDataException>(() => wrecks.Read(pilot, unit, f.Clock.Now));
        Assert.Throws<InvalidDataException>(() => f.Travel.StackTractor(pilot, unit, null));
        Assert.Throws<InvalidDataException>(() => wrecks.Take(pilot, ship, unit, [portion.Id], null, f.Clock.Now));
        Assert.Throws<InvalidDataException>(() => f.Travel.ScoopTractor(pilot, ship, unit, InventoryFlag.Cargo));
        Assert.True(f.Travel.IsTractorUnit(unit));
    }

    [Theory]
    [InlineData(MobileUtilityRules.JumpUnit, 60)]
    [InlineData(MobileUtilityRules.LongLifeJumpUnit, 5)]
    public async Task MobileJumpRequiresActivationAndCompletesOnceAfterSpooling(int type, int activation)
    {
        using Fixture f = new();
        _ = f.PrepareDeployables();
        using var client = f.Select(1000002);
        long stack = f.Grant(client.Pilot.PilotId, client.Pilot.ShipId, InventoryFlag.Cargo, type, 1);
        long unit = DropMobile(client, stack);
        PilotCallResult Jump() => client.Call("beyonce", "CallComponentFromClient", unit, "microJumpDriver", "StartMicroJumpDriveForShip");
        Assert.IsType<PilotCallResult.Failure>(Jump());
        f.Clock.Seconds += activation;
        await client.TickAsync();
        var origin = client.Pilot.Position!;
        Assert.Same(PilotCallResult.None, Jump());
        Assert.True(client.Context.Flight.MicroJumpSpooling);
        Assert.IsType<PilotCallResult.Failure>(Jump());
        f.Clock.Seconds += 11;
        await client.TickAsync();
        Assert.True(client.Context.Flight.MicroJumpSpooling);
        f.Clock.Seconds += 1;
        await client.TickAsync();
        Assert.False(client.Context.Flight.MicroJumpSpooling);
        Assert.Equal(100000, origin.DistanceTo(client.Pilot.Position!), 2);
        Assert.IsType<PilotCallResult.Failure>(Jump());
    }

    [Fact]
    public async Task MobileJumpCancelsIfUnitIsDestroyedDuringSpool()
    {
        using Fixture f = new();
        _ = f.PrepareDeployables();
        using var client = f.Select(1000002);
        long stack = f.Grant(client.Pilot.PilotId, client.Pilot.ShipId, InventoryFlag.Cargo, MobileUtilityRules.JumpUnit, 1);
        long unit = DropMobile(client, stack);
        f.Clock.Seconds += 60;
        await client.TickAsync();
        var origin = client.Pilot.Position!;
        Assert.Same(
            PilotCallResult.None,
            client.Call("beyonce", "CallComponentFromClient", unit, "microJumpDriver", "StartMicroJumpDriveForShip")
        );
        using (var world = f.Live.Economy.Begin(TransactionParticipants.None))
        {
            world.Remove(world.Set<SavedCynoDeployable>().Find(unit)!);
            world.Commit();
        }
        f.Clock.Seconds += 12;
        await client.TickAsync();
        Assert.False(client.Context.Flight.MicroJumpSpooling);
        Assert.Equal(origin, client.Pilot.Position);
    }

    [Fact]
    public void MobileScanInhibitorConcealsNearbyShipsButRemainsVisibleFromOutsideUntilDecay()
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        long stack = f.Grant(client.Pilot.PilotId, client.Pilot.ShipId, InventoryFlag.Cargo, MobileUtilityRules.ScanInhibitor, 1);
        Assert.IsType<PilotCallResult.Failure>(client.Call("ship", "Drop", new List<object?> { new object?[] { stack, 1L } }, null, false));
        f.Train(client.Pilot.PilotId, (11584, 3));
        long unit = DropMobile(client, stack);
        var outside = f.Db.Store.FindPilot(1000002)!;
        var scan = f.Db.Services.GetRequiredService<Eden.Gameplay.Information.IPilotInformation>();
        long[] Scan(long pilot) => scan.Directional(pilot, Math.Tau, 1000000, new(1, 0, 0), f.Clock.Now).Select(row => row.Id).ToArray();
        Assert.Contains(client.Pilot.ShipId, Scan(outside.PilotId));
        f.Clock.Seconds += 60;
        Assert.Empty(Scan(client.Pilot.PilotId));
        var result = Scan(outside.PilotId);
        Assert.Contains(unit, result);
        Assert.DoesNotContain(client.Pilot.ShipId, result);
        f.Clock.Seconds += 3600;
        Assert.DoesNotContain(unit, Scan(outside.PilotId));
        Assert.Contains(client.Pilot.ShipId, Scan(outside.PilotId));
    }

    [Fact]
    public void TractorDamageUsesMobileTargetsWithoutInterdictionAndLeavesNoOrphanCargo()
    {
        using Fixture f = new(armed: true);
        _ = f.PrepareDeployables();
        using var client = f.Select(1000002);
        long pilot = client.Pilot.PilotId;
        long ship = client.Pilot.ShipId;
        long unit = DropMobile(client, f.Grant(pilot, ship, InventoryFlag.Cargo, MobileTractorRules.Consortium, 1));
        var origin = Assert.Single(f.Travel.Deployables(Jan)).Position;
        long wreck = TractorWreck(f, origin, 500, pilot);
        long loot = f.Grant(pilot, wreck, InventoryFlag.None, Cargo, 10);
        AdvanceUnit(f, 10);
        using (var action = f.Live.Economy.Begin(new(systems: [Jan])))
        {
            Assert.Equal(unit, action.Set<OwnedItem>().Find(loot)!.LocationId);
            var saved = Assert.Single(PilotCapitalTravelStore.MobileDamageTargets(action, Jan, f.Clock.Now));
            Assert.Equal(unit, PilotCapitalTravelStore.MobileDamageTarget(action, unit, Jan, f.Clock.Now)!.Id);
            Assert.Empty(PilotCapitalTravelStore.AnchoredDisruptors(action, Jan, f.Clock.Now));
            saved.Shield = saved.Armor = 0;
            saved.Structure = 0.01;
            saved.DamagedAt = f.Clock.Now;
            action.Commit();
        }
        var combat = f.Db.Services.GetRequiredService<IPilotCombat>();
        Assert.True(combat.Fire(pilot, f.Gun!.Value, unit, SpacePosition.Zero, f.Clock.Now, 0.1, WeaponActivation.Laser).Destroyed);
        Assert.False(f.Travel.IsTractorUnit(unit));
        if (f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(loot)) is { } drop)
        {
            Assert.True(JetcanRules.IsJetcan(drop.LocationId));
            Assert.NotNull(f.Live.Economy.Inspect(w => w.Set<SavedJetcan>().Find(drop.LocationId)));
            Assert.Equal(10, drop.Quantity);
        }
    }

    [Fact]
    public void TractorMixedDropFailsAtomicallyAndUnitsCannotDoublePullOrDuplicate()
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        long pilot = client.Pilot.PilotId;
        long ship = client.Pilot.ShipId;
        long stack = f.Grant(pilot, ship, InventoryFlag.Cargo, MobileTractorRules.Standard, 2);
        long invalid = f.Grant(pilot, ship, InventoryFlag.Cargo, Cargo, 1);
        Assert.IsType<PilotCallResult.Failure>(client.Call("ship", "Drop", new List<object?> { stack, invalid }, null, false));
        Assert.Empty(f.Travel.Deployables(Jan));
        Assert.Equal(2, f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(stack)!.Quantity));
        long unit = DropMobile(client, stack);
        var origin = Assert.Single(f.Travel.Deployables(Jan)).Position;
        f.Db.Store.SetPosition(ship, origin + new SpacePosition(0, 12000, 0), Jan);
        f.Travel.Deploy(pilot, ship, [stack], new(1, 0, 0), null);
        Assert.Equal(2, f.Travel.Deployables(Jan).Count);
        long wreck = TractorWreck(f, origin, 9_000, pilot);
        long loot = f.Grant(pilot, wreck, InventoryFlag.None, Cargo, 10);
        AdvanceUnit(f, 15);
        Assert.Equal(4_000, f.Live.Economy.Inspect(w => w.Set<WorldWreck>().Find(wreck)!.X - origin.X), 2);
        AdvanceUnit(f, 5);
        Assert.Equal(unit, f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(loot)!.LocationId));
    }

    [Theory]
    [InlineData(InventoryFlag.FleetHangar)]
    [InlineData(InventoryFlag.InfrastructureHold)]
    public void MobileDeploymentChecksActiveShipAndNativeLaunchHoldsEvenForExistingTypes(InventoryFlag hold)
    {
        using Fixture f = new();
        _ = f.PrepareDeployables();
        using var client = f.Select(1000002);
        long pilot = client.Pilot.PilotId;
        long ship = client.Pilot.ShipId;
        long invalid = f.Grant(pilot, ship, InventoryFlag.DroneBay, CapitalTravelRules.MobileInhibitor, 1);
        long other = f.Grant(pilot, f.FreighterId, hold, CapitalTravelRules.MobileInhibitor, 1);
        foreach (long id in new[] { invalid, other })
        {
            Assert.IsType<PilotCallResult.Failure>(client.Call("ship", "Drop", new List<object?> { id }, null, false));
            Assert.Equal(1, f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(id)!.Quantity));
        }
        long stack = f.Grant(pilot, ship, hold, CapitalTravelRules.MobileInhibitor, 1);
        Assert.Equal(DropMobile(client, stack), Assert.Single(f.Travel.Deployables(Jan)).Id);
    }

    [Theory]
    [InlineData(MobileTractorRules.Consortium)]
    [InlineData(MobileTractorRules.Standard)]
    public void ScoopedTractorPrimesAnUnnamedLocationWithoutExposingOtherCargo(int type)
    {
        using Fixture f = new();
        using var client = TractorPilot(f);
        long pilot = client.Pilot.PilotId;
        long ship = client.Pilot.ShipId;
        long stack = f.Grant(pilot, ship, InventoryFlag.Cargo, type, 2);
        long unit = DropMobile(client, stack);
        Assert.Same(PilotCallResult.None, client.Call("ship", "Scoop", unit));
        var requested = new HashSet<long> { stack, unit };
        var assets = f.Db.Services.GetRequiredService<IPilotAssets>();
        Assert.Empty(assets.StationItemNames(90000002, requested));
        var result = Assert.IsType<PilotCallResult.Success>(
            client.Call("config", "GetMultiLocationsEx", new List<object?> { unit, stack })
        );
        var table = Assert.IsType<LocationTable>(result.Reply);
        var row = Assert.Single(table.Locations);
        Assert.Equal(unit, row.Id);
        Assert.Null(row.Name);
        Assert.Null(row.SystemId);
        Assert.Equal(1, f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(stack)!.Quantity));
        Assert.True(f.Live.Economy.Inspect(w => w.Set<OwnedItem>().Find(unit)!.Singleton));
    }

    private static Client TractorPilot(Fixture f)
    {
        f.Db.Store.SetPosition(f.FreighterId, s_station + new SpacePosition(-250_000, 0, 0), Jan);
        return f.Select(1000001);
    }

    private static long DropMobile(Client client, long stack, bool drag = false)
    {
        object?[] args = [new List<object?> { new object?[] { stack, 1L } }, drag ? client.Pilot.PilotId : null, false];
        object?[] bind = [new object?[] { (long)Jan, 5L }, new object?[] { "Drop", args }];
        var result = Assert.IsType<PilotCallResult.Success>(client.Call("ship", "MachoBindObject", bind));
        var reply = Assert.IsType<BoundPilotReply>(result.Reply);
        Assert.Equal("ship", client.Context.ResolveReference(reply.Reference.Id));
        var dict = Assert.IsType<Dictionary<long, object?>>(BlueMarshal.Decode(BlueMarshal.Encode(reply.Reply)));
        return Assert.IsType<long>(Assert.Single(Assert.IsType<List<object?>>(dict[stack])));
    }

    private static void AdvanceUnit(Fixture f, int seconds)
    {
        f.Clock.Seconds += seconds;
        f.Db.Services.GetRequiredService<PilotCapitalTravelStore>().AdvanceTractors(f.Clock.Now);
    }

    private static long TractorWreck(Fixture f, SpacePosition origin, double distance, long pilot)
    {
        using var action = f.Live.Economy.Begin(TransactionParticipants.None);
        long id = WreckDefinitions.FirstWreckId + action.Next("WorldWreck", 0);
        action.Add(
            new Eden.Data.World.Combat.ShipLoss
            {
                ShipId = id,
                PilotId = pilot,
                SystemId = Jan,
                TypeId = Rhea,
                Time = f.Clock.Now,
            }
        );
        action.Add(
            new WorldWreck
            {
                Id = id,
                ShipId = id,
                SystemId = Jan,
                OwnerId = pilot,
                CorporationId = 0,
                TypeId = JetcanRules.TypeId,
                Name = "Tractor test",
                CreatedAt = f.Clock.Now,
                ExpiresAt = f.Clock.Now + JetcanRules.Lifetime,
                X = origin.X + distance,
                Y = origin.Y,
                Z = origin.Z,
            }
        );
        action.Commit();
        return id;
    }
}
