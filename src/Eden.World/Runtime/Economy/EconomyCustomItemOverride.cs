using System.Text.Json;
using Eden.Data.World.Inventory;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;

namespace Eden.World.Runtime.Economy;

internal sealed record EconomyCustomItemOverride(long ItemId, string Payload);

internal sealed partial class ResidentEconomy
{
    private void RegisterCustomItemOverride() =>
        Register(
            new EconomyTable<SavedCustomItemOverride, EconomyCustomItemOverride>(
                "WorldCustomItemOverride",
                row => new(row.ItemId),
                row => new(row.ItemId, row.Payload),
                state => new SavedCustomItemOverride { ItemId = state.ItemId, Payload = state.Payload },
                ProjectCustomItemOverride,
                "ItemId,Payload",
                reader => new(reader.GetInt64(1), reader.GetString(2)),
                state => new(state.ItemId),
                primaryColumn: "ItemId"
            )
        );

    private static void ProjectCustomItemOverride(WorldDbContext world, IReadOnlyList<EconomyChange<EconomyCustomItemOverride>> changes)
    {
        foreach (var batch in changes.Chunk(ProjectionBatchSize))
        {
            string removed = JsonSerializer.Serialize(batch.Where(c => c.Value is null).Select(c => c.Key.Id));
            world.Database.ExecuteSql($"DELETE FROM WorldCustomItemOverride WHERE ItemId IN (SELECT value FROM json_each({removed}))");
            string rows = JsonSerializer.Serialize(batch.Where(c => c.Value is not null).Select(c => c.Value));
            world.Database.ExecuteSql(
                $"""
                INSERT INTO WorldCustomItemOverride(ItemId,Payload)
                SELECT json_extract(value,'$.ItemId'),json_extract(value,'$.Payload') FROM json_each({rows}) WHERE 1
                ON CONFLICT(ItemId) DO UPDATE SET Payload=excluded.Payload
                """
            );
        }
    }
}
