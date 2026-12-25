using System.Text.Json;
using Eden.Data.World.Corporations;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;

namespace Eden.World.Corporations;

internal static class CorporationSkillPlanSchema
{
    internal static void Configure(ModelBuilder model)
    {
        var row = model.Entity<SavedCorporationSkillPlans>();
        row.ToTable("WorldCorporationSkillPlans").HasKey(plans => plans.CorporationId);
        row.HasOne<Eden.Data.World.Corporations.SavedCorporation>()
            .WithOne()
            .HasForeignKey<SavedCorporationSkillPlans>(plans => plans.CorporationId);
        row.Property(plans => plans.Book).HasColumnName("Payload").HasConversion(book => WriteBook(book), payload => ReadBook(payload));
    }

    internal static void Upgrade(WorldDbContext world) =>
        world.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS WorldCorporationSkillPlans(
                CorporationId INTEGER PRIMARY KEY REFERENCES WorldCorporation(Id) ON DELETE CASCADE,
                Payload TEXT NOT NULL);
            """
        );

    internal static SavedCorporationSkillPlanBook ReadBook(string payload) =>
        JsonSerializer.Deserialize<SavedCorporationSkillPlanBook>(payload)
        ?? throw new InvalidDataException("Invalid saved corporation skill plan book.");

    private static string WriteBook(SavedCorporationSkillPlanBook book) => JsonSerializer.Serialize(book);
}
