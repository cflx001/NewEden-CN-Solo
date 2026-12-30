using Eden.Data.World.Characters;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;

namespace Eden.World.Runtime.Economy;

internal sealed partial class ResidentEconomy
{
    private sealed record CareerRow(long PilotId, string Payload);

    private void RegisterCareerProgram() =>
        Register(
            new EconomyTable<SavedCareerProgram, CareerRow>(
                "WorldCareerProgram",
                row => new(row.PilotId),
                row => new(row.PilotId, row.Payload),
                row => new() { PilotId = row.PilotId, Payload = row.Payload },
                ProjectCareerProgram,
                "PilotId,Payload",
                reader => new(reader.GetInt64(1), reader.GetString(2)),
                row => new(row.PilotId),
                primaryColumn: "PilotId"
            )
        );

    private static void ProjectCareerProgram(WorldDbContext world, IReadOnlyList<EconomyChange<CareerRow>> changes)
    {
        foreach (var change in changes)
        {
            if (change.Value is { } row)
            {
                world.Database.ExecuteSql(
                    $"""
                    INSERT INTO WorldCareerProgram(PilotId,Payload) VALUES({row.PilotId},{row.Payload})
                    ON CONFLICT(PilotId) DO UPDATE SET Payload=excluded.Payload
                    """
                );
            }
            else
            {
                world.Database.ExecuteSql($"DELETE FROM WorldCareerProgram WHERE PilotId={change.Key.Id}");
            }
        }
    }
}
