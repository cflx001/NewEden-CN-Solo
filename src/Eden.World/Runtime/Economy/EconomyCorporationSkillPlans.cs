using System.Text.Json;
using Eden.Data.World.Corporations;
using Eden.World.Corporations;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;

namespace Eden.World.Runtime.Economy;

internal sealed partial class ResidentEconomy
{
    private sealed record EconomyCorporationSkillPlanBook(int CorporationId, SavedCorporationSkillPlanBook Book);

    private void RegisterCorporationSkillPlans() =>
        Register(
            new EconomyTable<SavedCorporationSkillPlans, EconomyCorporationSkillPlanBook>(
                "WorldCorporationSkillPlans",
                row => new(row.CorporationId),
                row => new(row.CorporationId, row.Book),
                state => new SavedCorporationSkillPlans { CorporationId = state.CorporationId, Book = state.Book },
                ProjectCorporationSkillPlans,
                "CorporationId,Payload",
                reader => new(reader.GetInt32(1), CorporationSkillPlanSchema.ReadBook(reader.GetString(2))),
                state => new(state.CorporationId),
                primaryColumn: "CorporationId"
            )
        );

    private static void ProjectCorporationSkillPlans(
        WorldDbContext world,
        IReadOnlyList<EconomyChange<EconomyCorporationSkillPlanBook>> changes
    )
    {
        foreach (var batch in changes.Chunk(ProjectionBatchSize))
        {
            string removed = JsonSerializer.Serialize(batch.Where(change => change.Value is null).Select(change => change.Key.Id));
            world.Database.ExecuteSql(
                $"DELETE FROM WorldCorporationSkillPlans WHERE CorporationId IN (SELECT value FROM json_each({removed}))"
            );
            string rows = JsonSerializer.Serialize(batch.Where(change => change.Value is not null).Select(change => change.Value));
            world.Database.ExecuteSql(
                $"""
                INSERT INTO WorldCorporationSkillPlans(CorporationId,Payload)
                SELECT json_extract(value,'$.CorporationId'),json_extract(value,'$.Book')
                FROM json_each({rows}) WHERE 1
                ON CONFLICT(CorporationId) DO UPDATE SET Payload=excluded.Payload
                """
            );
        }
    }
}
