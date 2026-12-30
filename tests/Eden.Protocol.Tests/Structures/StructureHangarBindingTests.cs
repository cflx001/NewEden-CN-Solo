using Eden.Gameplay.AccessGroups;
using Eden.Gameplay.Corporations;
using Eden.Gameplay.Docking;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Structures;
using Eden.Protocol.Docking;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;
using Eden.Protocol.Tests.Persistence;
using Eden.Protocol.Tests.PilotSessions;
using Microsoft.Extensions.DependencyInjection;
using Fixture = Eden.Protocol.Tests.Structures.StructureTests.Fixture;

namespace Eden.Protocol.Tests.Structures;

public sealed class StructureHangarBindingTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void CachedHangarFitsModulesAcrossControlChanges(bool hangarFirst, bool bindBeforeControl)
    {
        using var f = StructureAttackTests.Prepare();
        long structure = f.Online(40340).Id;
        long launcher = f.Item(47298, 2);
        long cloning = f.Item(35894);
        long fuel = f.Item(4051, 5000);
        f.Db.Services.GetRequiredService<IStationDocking>().Dock(f.PilotId, f.ShipId, structure);
        using CorporationTestClient client = new(f.Db, 1000001);
        if (!bindBeforeControl)
        {
            Call(client, "structureControl", "TakeControl", [structure]);
        }
        // Build 3662168 caches either reply under (structureID, None). Do not ask for a second binding before fitting.
        var first = Bind(client, hangarFirst);
        string inventory = client.Context.ResolveReference(first.Id)!;
        Call(client, inventory, "MultiAdd", [new List<object?> { launcher, cloning, fuel }, f.ShipId], Flag(InventoryFlag.Hangar));
        Assert.Contains(List(client, inventory, InventoryFlag.Hangar), row => row.Id == launcher && row.Quantity == 2);
        if (bindBeforeControl)
        {
            Call(client, "structureControl", "TakeControl", [structure]);
        }
        Call(client, inventory, "Add", [launcher, structure], new() { ["flag"] = (long)InventoryFlag.HighSlot0, ["qty"] = 1L });
        var high = Assert.Single(List(client, inventory, InventoryFlag.HighSlot0));
        Assert.Equal(47298, high.TypeId);
        Assert.Equal(f.CorporationId, high.OwnerId);
        Assert.NotEqual(launcher, high.Id);
        Assert.Contains(List(client, inventory, InventoryFlag.Hangar), row => row.Id == launcher && row.Quantity == 1);
        Call(client, inventory, "Add", [cloning, structure], new() { ["flag"] = (long)StructureRules.FirstServiceSlot, ["qty"] = 1L });
        var module = Assert.Single(f.Structures.Read(f.PilotId, structure)!.Modules);
        Assert.Equal(cloning, module.ItemId);
        Assert.False(module.Online);
        Assert.Equal(first.Id, Bind(client, !hangarFirst).Id);
        Call(client, inventory, "Add", [fuel, structure], new() { ["flag"] = (long)StructureRules.FuelBayFlag, ["qty"] = 4000L });
        Assert.Contains(f.Structures.Inventory(f.PilotId, structure), i => i.FlagId == StructureRules.FuelBayFlag && i.Quantity == 4000);
        Call(client, "dogmaIM", "Activate", [cloning, "online", null, 0L]);
        Assert.True(Assert.Single(f.Structures.Read(f.PilotId, structure)!.Modules).Online);
        Assert.Contains(f.Structures.Inventory(f.PilotId, structure), i => i.FlagId == StructureRules.FuelBayFlag && i.Quantity < 4000);
        Call(client, "dogmaIM", "Deactivate", [cloning, "online"]);
        Call(client, inventory, "Add", [cloning, structure], Flag(InventoryFlag.Hangar));
        Call(client, inventory, "Add", [high.Id, structure], Flag(InventoryFlag.Hangar));
        Assert.Empty(f.Structures.Read(f.PilotId, structure)!.Modules);
        var personal = List(client, inventory, InventoryFlag.Hangar);
        Assert.Contains(personal, i => i.Id == cloning && i.OwnerId == f.PilotId);
        Assert.Contains(personal, i => i.Id == high.Id && i.OwnerId == f.PilotId);
        Call(client, "structureControl", "ReleaseControl", []);
        Assert.Equal(first.Id, Bind(client, true).Id);
        Call(client, "structureControl", "TakeControl", [structure]);
        Call(client, inventory, "MultiAdd", [new List<object?> { launcher, cloning }, structure], Flag(InventoryFlag.AutoFit));
        Assert.Equal(launcher, Assert.Single(List(client, inventory, InventoryFlag.HighSlot0)).Id);
        Assert.Equal(cloning, Assert.Single(f.Structures.Read(f.PilotId, structure)!.Modules).ItemId);
        Call(client, "structureControl", "ReleaseControl", []);
        Assert.Equal(f.ShipId, client.Context.Pilot.ShipId);
    }

    [Fact]
    public void SharedHangarPreservesPersonalStackOperationsAndShipTransfers()
    {
        using Fixture f = new(liveWorld: true);
        long structure = f.Online().Id;
        long ore = f.Item(34, 40);
        f.Db.Services.GetRequiredService<IStationDocking>().Dock(f.PilotId, f.ShipId, structure);
        using CorporationTestClient client = new(f.Db, 1000001);
        var hangar = Bind(client, true);
        Assert.Equal(hangar.Id, Reference(client, "GetInventory", [(long)InventoryContainerId.Hangar, null]).Id);
        Assert.Equal(hangar.Id, Reference(client, "GetInventory", [(long)InventoryContainerId.Structure, (long)f.CorporationId]).Id);
        string inventory = client.Context.ResolveReference(hangar.Id)!;
        Call(client, inventory, "Add", [ore, f.ShipId]);
        Call(client, "invbroker", "SplitStack", [structure, ore, 10L, f.PilotId]);
        var split = Assert.Single(Stacks(), row => row.Id != ore);
        Assert.Equal(10, split.Quantity);
        Call(client, inventory, "MultiMerge", [new List<object?> { new object?[] { split.Id, ore, 3L } }, structure]);
        Assert.Equal(33, Stacks().Single(i => i.Id == ore).Quantity);
        Assert.Equal(7, Stacks().Single(i => i.Id == split.Id).Quantity);
        Assert.IsType<PilotCallResult.Failure>(client.CallService(inventory, "StackAll", [(long)StructureRules.FuelBayFlag]));
        client.Context.Notifications.Clear();
        Call(client, inventory, "StackAll", []);
        Assert.Contains(client.Context.Notifications, n => n.Name == "OnItemChange");
        var combined = Assert.Single(Stacks());
        Assert.Equal(40, combined.Quantity);
        string ship = client.Context.ResolveReference(Reference(client, "GetInventoryFromId", [f.ShipId]).Id)!;
        Assert.Equal($"@ship:{f.ShipId}", ship);
        Call(client, ship, "Add", [combined.Id, structure], Flag(InventoryFlag.Cargo));
        Assert.Empty(Stacks());
        Assert.Contains(List(client, ship, InventoryFlag.Cargo), i => i.Id == combined.Id && i.Quantity == 40);
        Call(client, inventory, "MultiAdd", [new List<object?> { combined.Id }, f.ShipId]);
        Assert.Equal(40, Assert.Single(Stacks()).Quantity);

        IEnumerable<InventoryRow> Stacks() => List(client, inventory, InventoryFlag.Hangar).Where(i => i.TypeId == 34);
    }

    [Fact]
    public void GuestsKeepPersonalBindingsAndRevokedManagersCannotUseCachedAuthority()
    {
        using Fixture f = new(liveWorld: true);
        long structure = f.Online().Id;
        f.Structures.SetAccess(f.PilotId, structure, true, []);
        var guest = f.Db.Store.FindPilot(1000002)!;
        var services = f.Db.Services;
        f.Db.Store.SetPosition(guest.ShipId, Fixture.Point, Fixture.SystemId);
        services.GetRequiredService<IStationDocking>().Dock(guest.PilotId, guest.ShipId, structure);
        using CorporationTestClient client = new(f.Db, 1000002);
        var personal = Bind(client, true);
        Assert.Equal("@hangar", client.Context.ResolveReference(personal.Id));
        Assert.Equal(personal.Id, Bind(client, false).Id);
        Assert.Contains(List(client, "@hangar", InventoryFlag.Hangar), i => i.Id == guest.ShipId);
        Assert.DoesNotContain(List(client, "@hangar", InventoryFlag.Hangar), i => i.OwnerId == f.PilotId);
        var membership = services.GetRequiredService<ICorporationMembership>();
        var invite = membership.Invite(f.PilotId, guest.PilotId);
        membership.Update(
            guest.PilotId,
            new(invite.Id, guest.PilotId, f.CorporationId, "", CorporationApplicationStatus.Joined, "", invite.AppliedAt)
        );
        SetRole((long)CorporationRole.StationManager);
        string cached = client.Context.ResolveReference(Bind(client, true).Id)!;
        Assert.Equal($"@structure-inventory:{structure}", cached);
        var core = Assert.Single(List(client, cached, (InventoryFlag)StructureRules.CoreRoomFlag));
        Assert.Equal(f.CorporationId, core.OwnerId);
        SetRole(0);
        Assert.Equal(personal.Id, Bind(client, true).Id);
        Assert.Equal(personal.Id, Bind(client, false).Id);
        Assert.IsType<PilotCallResult.Failure>(client.CallService(cached, "List", []));
        Assert.IsType<PilotCallResult.Failure>(client.CallService(cached, "Add", [core.Id, structure], Flag(InventoryFlag.Hangar)));
        Assert.Contains(f.Structures.Inventory(f.PilotId, structure), i => i.Id == core.Id && i.OwnerId == f.CorporationId);

        void SetRole(long roles) =>
            services
                .GetRequiredService<ICorporationRoles>()
                .UpdateMembers(f.PilotId, [new(guest.PilotId, null, null, null, new(roles, 0, 0, 0, 0, 0, 0, 0), null, 0)]);
    }

    [Fact]
    public void ControlPermissionAloneDoesNotPromotePersonalHangarOrExposeFuel()
    {
        using Fixture f = new(liveWorld: true);
        long structure = f.Online().Id;
        f.Structures.DepositFuel(f.PilotId, structure, f.Item(4051, 100), 100);
        var visitor = f.Db.Store.FindPilot(1000002)!;
        var groups = f.Db.Services.GetRequiredService<IPilotAccessGroups>();
        var access = groups.Create(f.PilotId, "Gunners", "");
        groups.ChangeMembers(f.PilotId, access.Id, [new(visitor.PilotId, AccessGroupRole.Member)]);
        f.Db.Services.GetRequiredService<IStructureAccessProfiles>()
            .SaveSettings(
                f.PilotId,
                f.CorporationId,
                [new(StructureSetting.CanDock, access.Id), new(StructureSetting.CanControl, access.Id)]
            );
        Assert.True(f.Structures.CanControl(visitor.PilotId, structure));
        Assert.False(f.Structures.CanManage(visitor.PilotId, structure));
        f.Db.Store.SetPosition(visitor.ShipId, Fixture.Point, Fixture.SystemId);
        f.Db.Services.GetRequiredService<IStationDocking>().Dock(visitor.PilotId, visitor.ShipId, structure);
        using CorporationTestClient client = new(f.Db, 1000002);
        var personal = Bind(client, true);
        Assert.Equal("@hangar", client.Context.ResolveReference(personal.Id));
        Call(client, "structureControl", "TakeControl", [structure]);
        Assert.Equal(personal.Id, Bind(client, true).Id);
        string gunner = client.Context.ResolveReference(Bind(client, false).Id)!;
        Assert.Empty(List(client, gunner, (InventoryFlag)StructureRules.FuelBayFlag));
        Assert.Empty(List(client, "@hangar", (InventoryFlag)StructureRules.FuelBayFlag));
        Call(client, "structureControl", "ReleaseControl", []);
        Assert.IsType<PilotCallResult.Failure>(client.CallService(gunner, "List", []));
    }

    [Fact]
    public void SharedInventoryRejectsInvalidSlotQuantityAndForeignEquipmentWithoutChangingStacks()
    {
        using var f = StructureAttackTests.Prepare();
        long structure = f.Online(40340).Id;
        long launcher = f.Item(47298, 2);
        f.Db.Services.GetRequiredService<IStationDocking>().Dock(f.PilotId, f.ShipId, structure);
        using CorporationTestClient client = new(f.Db, 1000001);
        string inventory = client.Context.ResolveReference(Bind(client, true).Id)!;
        Call(client, inventory, "Add", [launcher, f.ShipId], Flag(InventoryFlag.Hangar));
        Call(client, "structureControl", "TakeControl", [structure]);
        var core = Assert.Single(List(client, inventory, (InventoryFlag)StructureRules.CoreRoomFlag));
        Reject(launcher, InventoryFlag.LowSlot0, 1);
        Reject(launcher, InventoryFlag.HighSlot0, 2);
        Reject(core.Id, InventoryFlag.HighSlot0, 1);
        Assert.Empty(List(client, inventory, InventoryFlag.HighSlot0));
        Assert.Contains(List(client, inventory, InventoryFlag.Hangar), i => i.Id == launcher && i.Quantity == 2);
        Assert.Equal(core.Id, Assert.Single(List(client, inventory, (InventoryFlag)StructureRules.CoreRoomFlag)).Id);

        void Reject(long item, InventoryFlag flag, long quantity) =>
            Assert.IsType<PilotCallResult.Failure>(
                client.CallService(inventory, "Add", [item, structure], new() { ["flag"] = (long)flag, ["qty"] = quantity })
            );
    }

    [Fact]
    public void StationHangarAndBoundShipStillFitOrdinaryEquipment()
    {
        using PassiveFittingTests.Fixture f = new();
        long module = f.Grant(3651, 2);
        f.Train(3386, 1);
        using CorporationTestClient client = new(f.Db, 1000001);
        var personal = Reference(client, "GetInventory", [(long)InventoryContainerId.Hangar, null]);
        Assert.Equal("@hangar", client.Context.ResolveReference(personal.Id));
        Assert.Equal(personal.Id, Bind(client, false).Id);
        string ship = client.Context.ResolveReference(Reference(client, "GetInventoryFromId", [f.ShipId]).Id)!;
        Assert.Equal($"@ship:{f.ShipId}", ship);
        Call(client, ship, "Add", [module, f.StationId], new() { ["flag"] = (long)InventoryFlag.HighSlot0, ["qty"] = 1L });
        Assert.Contains(List(client, ship, InventoryFlag.HighSlot0), i => i.TypeId == 3651 && i.OwnerId == f.PilotId);
        Assert.Contains(List(client, "@hangar", InventoryFlag.Hangar), i => i.Id == module && i.Quantity == 1);
    }

    private static BlueObjectReference Bind(CorporationTestClient client, bool hangar) =>
        hangar
            ? Reference(client, "GetInventory", [(long)InventoryContainerId.Structure, null])
            : Reference(client, "GetInventoryFromId", [client.Context.Pilot.DockedLocationId, 1L]);

    private static BlueObjectReference Reference(CorporationTestClient client, string method, object?[] args) =>
        Assert.IsType<BlueObjectReference>(Call(client, "invbroker", method, args).Reply.ToBlue());

    private static Dictionary<string, object?> Flag(InventoryFlag flag) => new() { ["flag"] = (long)flag };

    private static IReadOnlyList<InventoryRow> List(CorporationTestClient client, string service, InventoryFlag flag) =>
        Assert.IsType<BlueList<InventoryRow>>(Call(client, service, "List", [], Flag(flag)).Reply).Items;

    private static PilotCallResult.Success Call(
        CorporationTestClient client,
        string service,
        string method,
        object?[] args,
        Dictionary<string, object?>? keywords = null
    )
    {
        var result = client.CallService(service, method, args, keywords);
        Assert.True(result is PilotCallResult.Success, $"{service}.{method} {result}");
        return (PilotCallResult.Success)result;
    }
}
