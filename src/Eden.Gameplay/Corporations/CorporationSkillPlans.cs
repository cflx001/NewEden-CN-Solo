using System.Collections.Immutable;

namespace Eden.Gameplay.Corporations;

public readonly record struct CorporationSkillPlanOwner(long AccountId, long PilotId);

public sealed record CorporationSkillPlanSkill(int TypeId, int Level);

public sealed record CorporationSkillPlanDetails(
    string Name,
    string Description,
    IReadOnlyList<CorporationSkillPlanSkill> Skills,
    Guid CategoryId
);

public sealed record CorporationSkillPlanMilestoneTarget(int TypeId, int? Level);

public sealed record CorporationSkillPlanMilestone(Guid Id, Guid PlanId, CorporationSkillPlanMilestoneTarget Target, string Description);

public interface ICorporationSkillPlans
{
    IReadOnlyList<Guid> List(CorporationSkillPlanOwner owner);
    CorporationSkillPlanDetails Read(CorporationSkillPlanOwner owner, Guid planId);
    IReadOnlyList<Guid> ListShared(CorporationSkillPlanOwner owner);
    CorporationSkillPlanDetails ReadShared(CorporationSkillPlanOwner owner, Guid planId);
    Guid Create(CorporationSkillPlanOwner owner, CorporationSkillPlanDetails details);
    void SetName(CorporationSkillPlanOwner owner, Guid planId, string name);
    void SetDescription(CorporationSkillPlanOwner owner, Guid planId, string description);
    void SetSkills(CorporationSkillPlanOwner owner, Guid planId, IReadOnlyList<CorporationSkillPlanSkill> skills);
    void SetCategory(CorporationSkillPlanOwner owner, Guid planId, Guid categoryId);
    void Delete(CorporationSkillPlanOwner owner, Guid planId);
    IReadOnlyList<CorporationSkillPlanMilestone> ListMilestones(CorporationSkillPlanOwner owner, Guid planId);
    Guid CreateMilestone(CorporationSkillPlanOwner owner, Guid planId, CorporationSkillPlanMilestoneTarget target, string description);
    void SetMilestoneDescription(CorporationSkillPlanOwner owner, Guid milestoneId, string description);
    void DeleteMilestone(CorporationSkillPlanOwner owner, Guid milestoneId);
}
