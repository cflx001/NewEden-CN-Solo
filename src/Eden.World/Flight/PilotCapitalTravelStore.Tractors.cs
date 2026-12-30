using Eden.Data.Catalog;
using Eden.Data.World.Characters;
using Eden.Data.World.Flight;
using Eden.Data.World.Inventory;
using Eden.Data.World.Loot;
using Eden.Gameplay.Agents;
using Eden.Gameplay.Docking;
using Eden.Gameplay.Dogma;
using Eden.Gameplay.Flight;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Loot;
using Eden.World.Catalog;
using Eden.World.Combat;
using Eden.World.Fittings;
using Eden.World.Inventory;
using Eden.World.Loot;
using Eden.World.Runtime;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;

namespace Eden.World.Flight;

internal sealed partial class PilotCapitalTravelStore
{
    private sealed record TractorProfile(double Range, double Stop, double Velocity, long Cycle, double Capacity, double Access);

    private static readonly CatalogDefinition<TractorProfile> s_tractorProfiles = new("mobile-tractor", LoadTractorProfile);

    private static TractorProfile LoadTractorProfile(CatalogDbContext catalog, int typeId)
    {
        var type = catalog.RequireItem(typeId);
        var components = catalog.Require(CatalogData.Client.Spacecomponentsbytype, (long)typeId);
        double Read(string component, string key) =>
            components.GetValueOrDefault(component)?.GetValueOrDefault(key) switch
            {
                ClientSpacecomponentsbytypeValueValueChoiceLong value => value.Value,
                ClientSpacecomponentsbytypeValueValueChoiceDouble value => value.Value,
                _ => 0,
            };
        double seconds = Read("autoTractorBeam", "cycleTimeSeconds");
        double range = Read("autoTractorBeam", "maxRange");
        double stop = Read("autoTractorBeam", "minRange");
        double speed = catalog.FittingAttributes(typeId).GetValueOrDefault(DogmaAttributeId.MaxTractorVelocity);
        double access = Read("cargoBay", "accessRange");
        if (
            type.GroupId != MobileTractorRules.GroupId
            || type.Capacity is not > 0
            || !(range > stop && stop > 0 && speed > 0)
            || !(seconds >= 1 && seconds == Read("autoLooter", "cycleTimeSeconds") && access >= stop)
            || !components.ContainsKey("scoop")
        )
        {
            throw new InvalidDataException("The mobile tractor unit has an incomplete catalog profile.");
        }
        return new(range, stop, speed, checked((long)(seconds * TimeSpan.TicksPerSecond)), (double)type.Capacity, access);
    }

    internal static SavedCynoDeployable? Tractor(WorldAction world, long id) =>
        world.Set<SavedCynoDeployable>().Find(id) is { } row && MobileTractorRules.Supports(row.TypeId) ? row : null;

    public bool IsTractorUnit(long itemId) =>
        LiveWorld.Find(database.Path) is { Economy: var economy }
        && economy.MayHaveTractors
        && (economy.IsLoaded ? economy.Peek<SavedCynoDeployable>(itemId) : economy.Inspect(world => Tractor(world, itemId))) is { } row
        && MobileTractorRules.Supports(row.TypeId);

    private static Pilot RequireTractorAccess(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        SavedCynoDeployable unit,
        long now,
        bool scoop = false
    )
    {
        var pilot = world.Pilots.Find(pilotId);
        if (
            unit.PilotId != pilotId
            || unit.ExpiresAt <= now
            || !scoop && unit.OnlineAt > now
            || pilot?.ActiveShip.Position is not { } point
            || pilot.ActiveShip.OwnerId != pilotId
            || CrimewatchPersistence.System(catalog, pilot.ActiveShip) != unit.SystemId
        )
        {
            throw new InvalidDataException("Choose your own available tractor unit in this solar system.");
        }
        world.RequireUncloaked(pilot.ActiveShipId);
        double radii = (catalog.RequireItem(pilot.ActiveShip.TypeId).Radius ?? 0) + (catalog.RequireItem(unit.TypeId).Radius ?? 0);
        double range = catalog.Definition(s_tractorProfiles, unit.TypeId).Access;
        if (MobilePosition(unit).DistanceTo(new(point.X, point.Y, point.Z)) > range + radii)
        {
            throw new InvalidDataException("Approach your tractor unit before accessing it.");
        }
        return pilot;
    }

    internal static WreckInventory ReadTractor(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        SavedCynoDeployable unit,
        long now
    )
    {
        RequireTractorAccess(world, catalog, pilotId, unit, now);
        var type = catalog.RequireItem(unit.TypeId);
        var item = new InventoryItem(
            unit.Id,
            type.Id,
            pilotId,
            unit.SystemId,
            (int)InventoryFlag.None,
            1,
            type.GroupId,
            type.CategoryId,
            PilotInventoryStore.Volume(catalog, type.Id),
            Singleton: true
        );
        return new(
            item,
            PilotInventoryStore.List(world, catalog, pilotId, unit.Id),
            catalog.Definition(s_tractorProfiles, unit.TypeId).Capacity
        );
    }

    internal static IReadOnlyList<InventoryChange> TakeTractor(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        long shipId,
        SavedCynoDeployable unit,
        IReadOnlyList<long> itemIds,
        int? quantity,
        InventoryFlag hold,
        long now
    )
    {
        var pilot = RequireTractorAccess(world, catalog, pilotId, unit, now);
        var changes = SpaceLootTransfer.Take(world, catalog, pilot, shipId, unit.Id, itemIds, quantity, hold);
        unit.ExpiresAt = checked(now + catalog.Definition(s_mobileProfiles, unit.TypeId).Lifetime);
        return changes;
    }

    public IReadOnlyList<InventoryChange> StackTractor(long pilotId, long unitId, IReadOnlyList<InventoryStackMerge>? operations)
    {
        using var world = Live.Economy.Begin(new(pilots: [pilotId]));
        using CatalogDbContext catalog = new(database.CatalogPath);
        var unit = Tractor(world, unitId) ?? throw new InvalidDataException("Choose a deployed tractor unit.");
        RequireTractorAccess(world, catalog, pilotId, unit, Now);
        List<InventoryChange> changes = [];
        StackCargo(world, catalog, unit, operations, changes);
        world.Commit();
        return changes;
    }

    private static void StackCargo(
        WorldAction world,
        CatalogDbContext catalog,
        SavedCynoDeployable unit,
        IReadOnlyList<InventoryStackMerge>? operations,
        List<InventoryChange> changes
    )
    {
        var stacks = world
            .Filter<OwnedItem>(i => i.LocationId == unit.Id)
            .AsEnumerable()
            .Where(i =>
                i.OwnerId == unit.PilotId
                && i.FlagId == (int)InventoryFlag.Cargo
                && !i.Singleton
                && !i.Online
                && i.Quantity > 0
                && i.BlueprintRuns == -1
                && i.MaterialEfficiency == 0
                && i.TimeEfficiency == 0
                && world.ContainedInventoryIds(i.Id).Count == 0
                && !Industry.PilotIndustryStore.IsInstalled(world, i.Id)
            )
            .OrderBy(i => i.Id)
            .ToDictionary(i => i.Id);
        var before = new Dictionary<long, InventoryItem>();
        void Merge(OwnedItem from, OwnedItem to, int count)
        {
            if (from.VolumeOverride != to.VolumeOverride || count > int.MaxValue - to.Quantity)
            {
                throw new InvalidDataException("These stacks cannot be combined.");
            }
            var source = PilotInventoryStore.Read(catalog, from);
            var target = PilotInventoryStore.Read(catalog, to);
            var result = InventoryStackRules.Merge(source, target, count);
            before.TryAdd(from.Id, source);
            before.TryAdd(to.Id, target);
            to.Quantity = result.Target;
            from.Quantity = result.Source;
            if (result.Source == 0)
            {
                world.Remove(from);
            }
        }
        if (operations is not null)
        {
            InventoryStackRules.CheckMergeSelection(operations);
            foreach (var op in operations)
            {
                if (!stacks.TryGetValue(op.SourceItemId, out var from) || !stacks.TryGetValue(op.TargetItemId, out var to))
                {
                    throw new InvalidDataException("Select packaged stacks in your tractor cargo bay.");
                }
                Merge(from, to, op.Quantity);
            }
        }
        else
        {
            // Automatic deposits preserve the identity of an existing stack, even for older incoming loot.
            var arriving = changes.Select(c => c.Item.Id).ToHashSet();
            foreach (var group in stacks.Values.GroupBy(i => (i.TypeId, i.VolumeOverride, i.CrystalDamage)))
            {
                if (arriving.Count > 0 && !group.Any(i => arriving.Contains(i.Id)))
                {
                    continue;
                }
                var retained = group.FirstOrDefault(i => !arriving.Contains(i.Id)) ?? group.First();
                foreach (var item in group)
                {
                    if (item != retained && item.Quantity <= int.MaxValue - retained.Quantity)
                    {
                        Merge(item, retained, item.Quantity);
                    }
                }
            }
        }
        // Collapse transfer and merge into one final delta per item. A newly split and consumed row was never visible.
        foreach (var (id, original) in before)
        {
            int index = changes.FindIndex(change => change.Item.Id == id);
            var prior = index < 0 ? original : changes[index].Previous;
            if (index >= 0)
            {
                changes.RemoveAt(index);
            }
            if (stacks[id].Quantity > 0)
            {
                changes.Add(new(PilotInventoryStore.Read(catalog, stacks[id]), prior));
            }
            else if (prior is not null)
            {
                changes.Add(new(prior with { Quantity = 0 }, prior));
            }
        }
    }

    public InventoryChange ScoopTractor(long pilotId, long shipId, long itemId, InventoryFlag hold)
    {
        using var world = Live.Economy.Begin(new(pilots: [pilotId], ships: [shipId]));
        using CatalogDbContext catalog = new(database.CatalogPath);
        long now = Now;
        var pilot = ActivePilot(world, pilotId, shipId);
        var unit = Tractor(world, itemId) ?? throw new InvalidDataException("Choose a deployed tractor unit.");
        RequireTractorAccess(world, catalog, pilotId, unit, now, scoop: true);
        RequireReady(world, catalog, pilot, now, allowSkyhookRaidLink: true);
        var item = new OwnedItem
        {
            Id = itemId,
            TypeId = unit.TypeId,
            OwnerId = pilotId,
            LocationId = shipId,
            FlagId = (int)hold,
            Quantity = 1,
            Singleton = true,
        };
        var inventory = PilotInventoryStore.Read(catalog, item);
        if (
            hold is not (InventoryFlag.Cargo or InventoryFlag.FleetHangar)
            || ShipHoldRules.Definition((int)hold)?.Allows(inventory) != true
            || world.Set<OwnedItem>().Find(itemId) is not null
        )
        {
            throw new InvalidDataException("Choose your ship's cargo or fleet hangar for this tractor unit.");
        }
        double used = InventoryPersistence.UsedVolume(world, catalog, pilotId, shipId, (int)hold);
        double capacity = PilotInventoryStore.HoldCapacity(world, catalog, pilotId, shipId, (int)hold);
        ItemSpawnRules.CheckCapacity(inventory.Volume, 1, used, capacity);
        ReleaseTractorCargo(world, unit, now, destroyed: false);
        world.Remove(unit);
        world.Add(item);
        world.Commit();
        Live.MobileBeams.Stop(itemId);
        return new(inventory, null);
    }

    private static void ReleaseTractorCargo(WorldAction world, SavedCynoDeployable unit, long now, bool destroyed)
    {
        SavedJetcan? can = null;
        foreach (var item in world.Filter<OwnedItem>(item => item.LocationId == unit.Id).ToArray())
        {
            // Build 3662168 cargoBay.lootDropPercentage is 50 for all five units. Scooping preserves every stack.
            if (destroyed && Random.Shared.Next(2) == 0)
            {
                world.Remove(item);
                continue;
            }
            can ??= JetcanStore.Create(
                world,
                world.Pilots.Find(unit.PilotId)!,
                unit.SystemId,
                MobilePosition(unit),
                checked(now + JetcanRules.Lifetime),
                abandoned: false
            );
            item.LocationId = can.Id;
            item.FlagId = (int)InventoryFlag.None;
        }
    }

    internal void AdvanceTractors(long now)
    {
        if (LiveWorld.Find(database.Path) is not { Economy: var economy } live)
        {
            return;
        }
        live.MobileBeams.Expire(now);
        if (!economy.MayHaveTractors)
        {
            return;
        }
        var due = economy.Inspect(world =>
            world
                .Filter<SavedCynoDeployable>(row => MobileTractorRules.Types.Contains(row.TypeId))
                .AsEnumerable()
                .Where(row => row.NextDecloakPingAt <= now || row.ExpiresAt <= now)
                .OrderBy(row => row.Id)
                .Select(row => (row.Id, row.PilotId, row.SystemId))
                .ToArray()
        );
        if (due.Length == 0)
        {
            return;
        }
        using CatalogDbContext catalog = new(database.CatalogPath);
        HashSet<long> moved = [];
        foreach (var entry in due)
        {
            using var systemScope = live.UseSystem(entry.SystemId);
            using var world = economy.Begin(new(pilots: [entry.PilotId], systems: [entry.SystemId]));
            if (Tractor(world, entry.Id) is not { } unit)
            {
                continue;
            }
            if (unit.ExpiresAt <= now)
            {
                foreach (var cargo in world.Filter<OwnedItem>(item => item.LocationId == unit.Id).ToArray())
                {
                    world.Remove(cargo);
                }
                world.Remove(unit);
                world.Commit();
                live.MobileBeams.Stop(entry.Id);
                continue;
            }
            if (unit.OnlineAt > now || unit.NextDecloakPingAt > now)
            {
                continue;
            }
            var profile = catalog.Definition(s_tractorProfiles, unit.TypeId);
            // Advance at the one-second Destiny cadence. Never replay long offline intervals or charge the activation delay.
            const long step = TimeSpan.TicksPerSecond;
            long boundary = now - (now - unit.OnlineAt) % step;
            long last = Math.Max(unit.OnlineAt, unit.NextDecloakPingAt - step);
            long elapsed = boundary - last;
            if (elapsed < 0 || elapsed > profile.Cycle)
            {
                elapsed = 0;
            }
            unit.NextDecloakPingAt = checked(boundary + step);
            (long Target, TractorMotion Motion)? beam = null;
            List<InventoryChange> changes = [];
            if (
                world.Pilots.Find(unit.PilotId) is { } pilot
                && pilot.ActiveShip.Position is not null
                && CrimewatchPersistence.System(catalog, pilot.ActiveShip) == unit.SystemId
                && presence.FindOnline(unit.SystemId, pilot.ActiveShipId) is not null
            )
            {
                beam = TractorCycle(world, catalog, live, pilot, unit, profile, now, elapsed, moved, changes);
            }
            if (changes.Count != 0)
            {
                StackCargo(world, catalog, unit, null, changes);
            }
            world.Commit();
            if (beam is { } active)
            {
                live.MobileBeams.Start(active.Target, active.Motion, now);
            }
            else
            {
                live.MobileBeams.Stop(entry.Id);
            }
            if (changes.Count != 0)
            {
                inventoryEvents.Publish(entry.PilotId, changes);
            }
        }
    }

    private sealed record TractorTarget(long Id, SpacePosition Point, double Distance, WorldWreck? Wreck, SavedJetcan? Can);

    private (long Target, TractorMotion Motion)? TractorCycle(
        WorldAction world,
        CatalogDbContext catalog,
        LiveWorld live,
        Pilot owner,
        SavedCynoDeployable unit,
        TractorProfile profile,
        long now,
        long elapsed,
        HashSet<long> moved,
        List<InventoryChange> changes
    )
    {
        int system = unit.SystemId;
        var origin = MobilePosition(unit);
        TractorTarget? nearest = null;
        double free = profile.Capacity - InventoryPersistence.UsedVolume(world, catalog, owner.Id, unit.Id, (int)InventoryFlag.Cargo);

        void Consider(long id, SpacePosition point, LootRights rights, WorldWreck? wreck, SavedJetcan? can)
        {
            double distance = origin.DistanceTo(point);
            if (distance > profile.Range || moved.Contains(id) || !SpaceLootRights.CanTake(world, owner, system, rights, now, fleets))
            {
                return;
            }
            if (distance <= profile.Stop + 0.001)
            {
                Collect(id, can);
            }
            else if (nearest is null || distance < nearest.Distance || distance == nearest.Distance && id < nearest.Id)
            {
                nearest = new(id, point, distance, wreck, can);
            }
        }

        void Collect(long id, SavedJetcan? can)
        {
            var items = world.Filter<OwnedItem>(item => item.LocationId == id).OrderBy(item => item.Id).ToArray();
            foreach (var item in items)
            {
                if (item.Quantity <= 0 || item.Online || world.ContainedInventoryIds(item.Id).Count != 0)
                {
                    continue;
                }
                var before = PilotInventoryStore.Read(catalog, item);
                double volume = before.Volume;
                if (!double.IsFinite(volume) || volume < 0)
                {
                    continue;
                }
                int amount =
                    volume == 0
                        ? item.Quantity
                        : (int)Math.Clamp(Math.Floor((free + InventoryDefinitions.ResourceTolerance) / volume), 0, item.Quantity);
                if (amount <= 0 || item.Singleton && amount != item.Quantity)
                {
                    continue;
                }
                if (amount < item.Quantity)
                {
                    var split = InventoryPersistence.SplitTransfer(world, catalog, item, before, unit.Id, (int)InventoryFlag.Cargo, amount);
                    var portion = world.Set<OwnedItem>().Find(split[1].Item.Id)!;
                    portion.OwnerId = owner.Id;
                    changes.Add(split[0]);
                    changes.Add(new(PilotInventoryStore.Read(catalog, portion), null));
                }
                else
                {
                    item.OwnerId = owner.Id;
                    item.LocationId = unit.Id;
                    item.FlagId = (int)InventoryFlag.Cargo;
                    changes.Add(new(PilotInventoryStore.Read(catalog, item), before));
                }
                free -= amount * volume;
            }
            if (can is not null && items.Length > 0 && items.All(item => item.LocationId != id))
            {
                world.Remove(can);
            }
        }

        foreach (var wreck in world.Filter<WorldWreck>(wreck => wreck.SystemId == system && wreck.ExpiresAt > now).ToArray())
        {
            if (!MissionSalvageRules.IsWreck(wreck.Id) && live.Tractors.Position(wreck.Id) is null)
            {
                Consider(wreck.Id, new(wreck.X, wreck.Y, wreck.Z), new(wreck.OwnerId, wreck.CorporationId, wreck.Abandoned), wreck, null);
            }
        }
        foreach (var can in world.Filter<SavedJetcan>(can => can.SystemId == system && can.ExpiresAt > now).ToArray())
        {
            Consider(can.Id, new(can.X, can.Y, can.Z), new(can.OwnerId, can.CorporationId, can.Abandoned), null, can);
        }
        if (nearest is not { } target)
        {
            return null;
        }
        moved.Add(target.Id);
        // First advertise a new pull at its original position, including short pulls that take less than a tick.
        if (elapsed <= TimeSpan.TicksPerSecond && !live.MobileBeams.Pulling(unit.Id, target.Id))
        {
            elapsed = 0;
        }
        double remaining = Math.Max(profile.Stop, target.Distance - profile.Velocity * TimeSpan.FromTicks(elapsed).TotalSeconds);
        var next = origin + (target.Point - origin) * (remaining / target.Distance);
        if (target.Wreck is { } w)
        {
            (w.X, w.Y, w.Z) = (next.X, next.Y, next.Z);
        }
        else if (target.Can is { } can)
        {
            (can.X, can.Y, can.Z) = (next.X, next.Y, next.Z);
        }
        if (remaining <= profile.Stop)
        {
            Collect(target.Id, target.Can);
            return null;
        }
        var direction = (origin - target.Point).Unit;
        return (target.Id, new(unit.Id, unit.TypeId, origin - direction * profile.Stop, direction * profile.Velocity, now));
    }
}
