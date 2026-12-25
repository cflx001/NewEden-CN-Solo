using System.Collections.Immutable;

namespace Eden.Data.World.Corporations;

public sealed class SavedCorporationSkillPlans
{
    public int CorporationId { get; set; }
    public SavedCorporationSkillPlanBook Book { get; set; } = SavedCorporationSkillPlanBook.Empty;
}

public sealed record SavedCorporationSkillPlanBook(Guid TrackedPlanId, ImmutableArray<SavedCorporationSkillPlan> Plans)
{
    public static SavedCorporationSkillPlanBook Empty { get; } = new(Guid.Empty, []);
}

public sealed record SavedCorporationSkillPlan(
    Guid Id,
    string Name,
    string Description,
    Guid CategoryId,
    ImmutableArray<SavedCorporationSkillPlanSkill> Skills,
    ImmutableArray<SavedCorporationSkillPlanMilestone> Milestones
);

public readonly record struct SavedCorporationSkillPlanSkill(int TypeId, int Level);

public sealed record SavedCorporationSkillPlanMilestone(Guid Id, int TypeId, int? Level, string Description);
