using System.Text.Json;
using Eden.Data.World.Inventory;
using Eden.Gameplay.Dogma;
using Eden.World.Catalog;
using Eden.World.Fittings;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;

namespace Eden.World.Inventory;

internal static class CustomItemOverrideSchema
{
    internal static void Configure(ModelBuilder model) =>
        model.Entity<SavedCustomItemOverride>().ToTable("WorldCustomItemOverride").HasKey(r => r.ItemId);

    internal static void Upgrade(WorldDbContext world) =>
        world.Database.ExecuteSqlRaw(
            "CREATE TABLE IF NOT EXISTS WorldCustomItemOverride(ItemId INTEGER NOT NULL PRIMARY KEY,Payload TEXT NOT NULL)"
        );
}

internal sealed record CustomItemOverridePayload(
    string? CustomName,
    Dictionary<int, double> Attributes,
    bool BypassShipRestrictions = false
);

internal static class CustomItemOverrideStore
{
    internal const long WorldRulesItemId = -1;

    internal static CustomItemOverridePayload Decode(SavedCustomItemOverride saved)
    {
        var parsed = JsonSerializer.Deserialize<CustomItemOverridePayload>(saved.Payload);
        if (parsed is null)
        {
            return new(null, []);
        }
        return new(
            string.IsNullOrWhiteSpace(parsed.CustomName) ? null : parsed.CustomName.Trim(),
            parsed.Attributes ?? [],
            parsed.BypassShipRestrictions
        );
    }

    internal static bool BypassesRestrictions(WorldAction world, long itemId) =>
        Read(world, itemId)?.BypassShipRestrictions == true;

    internal static bool BypassesRestrictions(WorldDbContext world, long itemId) =>
        Read(world, itemId)?.BypassShipRestrictions == true;

    internal static bool IsSupercapitalUnlockEnabled(WorldAction world) =>
        Read(world, WorldRulesItemId)?.BypassShipRestrictions == true;

    internal static void SetSupercapitalUnlock(WorldAction world, bool enabled) =>
        Save(
            world,
            WorldRulesItemId,
            enabled ? new("supercapital_unlock", [], BypassShipRestrictions: true) : null
        );

    internal static bool AllowSupercapitalsForPlayer(WorldAction world, long pilotId) =>
        IsSupercapitalUnlockEnabled(world)
        && world.Pilots.Find(pilotId) is { AccountId: > 0 } pilot
        && pilot.AccountId != Eden.World.Capsuleers.CapsuleerCommunityStore.MinerAccountId
        && world.Set<Eden.Data.World.Capsuleers.SavedCapsuleerHauler>().Find(pilotId) is null;

    internal static string Encode(CustomItemOverridePayload payload) => JsonSerializer.Serialize(payload);

    internal static CustomItemOverridePayload? Read(WorldAction world, long itemId) =>
        world.Set<SavedCustomItemOverride>().Find(itemId) is { } saved ? Decode(saved) : null;

    internal static CustomItemOverridePayload? Read(WorldDbContext world, long itemId) =>
        world.Set<SavedCustomItemOverride>().Find(itemId) is { } saved ? Decode(saved) : null;

    internal static void Apply(WorldAction world, long itemId, Dictionary<DogmaAttributeId, double> target)
    {
        if (Read(world, itemId) is not { Attributes.Count: > 0 } payload)
        {
            return;
        }
        foreach (var (attrId, value) in payload.Attributes)
        {
            if (double.IsFinite(value))
            {
                target[(DogmaAttributeId)attrId] = value;
            }
        }
    }

    internal static void Apply(WorldDbContext world, long itemId, Dictionary<DogmaAttributeId, double> target)
    {
        if (Read(world, itemId) is not { Attributes.Count: > 0 } payload)
        {
            return;
        }
        foreach (var (attrId, value) in payload.Attributes)
        {
            if (double.IsFinite(value))
            {
                target[(DogmaAttributeId)attrId] = value;
            }
        }
    }

    internal static IReadOnlyDictionary<DogmaAttributeId, double> Attributes(
        WorldAction world,
        CatalogDbContext catalog,
        long itemId,
        int typeId
    )
    {
        var basis = MutaplasmidStore.Attributes(world, catalog, itemId, typeId);
        if (Read(world, itemId) is not { Attributes.Count: > 0 } payload)
        {
            return basis;
        }
        var copy = basis.ToDictionary();
        foreach (var (attrId, value) in payload.Attributes)
        {
            if (double.IsFinite(value))
            {
                copy[(DogmaAttributeId)attrId] = value;
            }
        }
        return copy;
    }

    internal static IReadOnlyDictionary<DogmaAttributeId, double> Attributes(
        WorldDbContext world,
        CatalogDbContext catalog,
        long itemId,
        int typeId
    )
    {
        var basis = PilotFittingStore.ReadAttributes(catalog, typeId);
        if (Read(world, itemId) is not { Attributes.Count: > 0 } payload)
        {
            return basis;
        }
        var copy = basis.ToDictionary();
        foreach (var (attrId, value) in payload.Attributes)
        {
            if (double.IsFinite(value))
            {
                copy[(DogmaAttributeId)attrId] = value;
            }
        }
        return copy;
    }

    internal static void Save(WorldAction world, long itemId, CustomItemOverridePayload? payload)
    {
        string? name = string.IsNullOrWhiteSpace(payload?.CustomName) ? null : payload.CustomName.Trim();
        Dictionary<int, double> attrs = [];
        if (payload?.Attributes is { Count: > 0 } raw)
        {
            foreach (var (attrId, value) in raw)
            {
                if (double.IsFinite(value))
                {
                    attrs[attrId] = value;
                }
            }
        }
        bool bypass = payload?.BypassShipRestrictions == true;
        var existing = world.Set<SavedCustomItemOverride>().Find(itemId);
        if (name is null && attrs.Count == 0 && !bypass)
        {
            if (existing is not null)
            {
                world.Remove(existing);
            }
            return;
        }
        string json = Encode(new(name, attrs, bypass));
        if (existing is not null)
        {
            existing.Payload = json;
        }
        else
        {
            world.Add(new SavedCustomItemOverride { ItemId = itemId, Payload = json });
        }
    }
}
