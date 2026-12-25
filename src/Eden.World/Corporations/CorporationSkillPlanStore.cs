using System.Buffers.Binary;
using System.Collections.Immutable;
using Eden.Data.World.Corporations;
using Eden.Gameplay.Corporations;
using Eden.Gameplay.Skills;
using Eden.Infrastructure.Registration;
using Eden.World.Catalog;
using Eden.World.Runtime;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;

namespace Eden.World.Corporations;

[Injectable]
internal sealed class CorporationSkillPlanStore(WorldDatabase database) : ICorporationSkillPlans
{
    private const string Table = "WorldCorporationSkillPlans";
    private ResidentEconomy Economy =>
        LiveWorld.Find(database.Path)?.Economy ?? throw new InvalidDataException("Corporation skill plans require a running world.");

    public IReadOnlyList<Guid> List(CorporationSkillPlanOwner owner) =>
        Economy.Inspect(world =>
        {
            RequirePilot(world, owner);
            SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
            return ReadBook(world, corporation.Id).Plans.Select(plan => plan.Id).ToArray();
        });

    public CorporationSkillPlanDetails Read(CorporationSkillPlanOwner owner, Guid planId) =>
        Economy.Inspect(world =>
        {
            RequirePilot(world, owner);
            SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
            SavedCorporationSkillPlan plan =
                ReadBook(world, corporation.Id).Plans.FirstOrDefault(p => p.Id == planId)
                ?? throw new KeyNotFoundException("Corporation skill plan not found.");
            return Details(plan);
        });

    public IReadOnlyList<Guid> ListShared(CorporationSkillPlanOwner owner) => List(owner);

    public CorporationSkillPlanDetails ReadShared(CorporationSkillPlanOwner owner, Guid planId) => Read(owner, planId);

    public Guid Create(CorporationSkillPlanOwner owner, CorporationSkillPlanDetails details)
    {
        string name = SkillPlanRules.NormalizeName(details.Name);
        SkillPlanRules.CheckDescription(details.Description);
        using var world = Economy.Begin(TransactionParticipants.None);
        RequirePilot(world, owner);
        SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
        SavedCorporationSkillPlanBook book = ReadBook(world, corporation.Id);
        if (book.Plans.Length >= SkillPlanRules.MaxPlans)
        {
            throw new InvalidDataException($"You can save up to {SkillPlanRules.MaxPlans} corporation skill plans.");
        }
        SavedCorporationSkillPlan plan = new(Guid.NewGuid(), name, details.Description, details.CategoryId, ReadSkills(details.Skills), []);
        var next = book with { Plans = book.Plans.Add(plan) };
        SaveBook(world, corporation.Id, next);
        world.Commit();
        return plan.Id;
    }

    public void SetName(CorporationSkillPlanOwner owner, Guid planId, string name) =>
        EditPlan(owner, planId, plan => plan with { Name = SkillPlanRules.NormalizeName(name) });

    public void SetDescription(CorporationSkillPlanOwner owner, Guid planId, string description) =>
        EditPlan(
            owner,
            planId,
            plan =>
            {
                SkillPlanRules.CheckDescription(description);
                return plan with { Description = description };
            }
        );

    public void SetSkills(CorporationSkillPlanOwner owner, Guid planId, IReadOnlyList<CorporationSkillPlanSkill> skills) =>
        EditPlan(owner, planId, plan => plan with { Skills = ReadSkills(skills) });

    public void SetCategory(CorporationSkillPlanOwner owner, Guid planId, Guid categoryId) =>
        EditPlan(owner, planId, plan => plan with { CategoryId = categoryId });

    public void Delete(CorporationSkillPlanOwner owner, Guid planId)
    {
        using var world = Economy.Begin(TransactionParticipants.None);
        RequirePilot(world, owner);
        SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
        SavedCorporationSkillPlanBook book = ReadBook(world, corporation.Id);
        if (book.Plans.FirstOrDefault(plan => plan.Id == planId) is { } plan)
        {
            var next = book with { Plans = book.Plans.Remove(plan) };
            if (next.TrackedPlanId == planId)
            {
                next = next with { TrackedPlanId = Guid.Empty };
            }
            SaveBook(world, corporation.Id, next);
        }
        world.Commit();
    }

    public IReadOnlyList<CorporationSkillPlanMilestone> ListMilestones(CorporationSkillPlanOwner owner, Guid planId) =>
        Economy.Inspect(world =>
        {
            RequirePilot(world, owner);
            SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
            SavedCorporationSkillPlan plan =
                ReadBook(world, corporation.Id).Plans.FirstOrDefault(p => p.Id == planId)
                ?? throw new KeyNotFoundException("Corporation skill plan not found.");
            return plan.Milestones.Select(milestone => Milestone(planId, milestone)).ToArray();
        });

    public Guid CreateMilestone(
        CorporationSkillPlanOwner owner,
        Guid planId,
        CorporationSkillPlanMilestoneTarget target,
        string description
    )
    {
        SkillPlanRules.CheckDescription(description);
        using var world = Economy.Begin(TransactionParticipants.None);
        RequirePilot(world, owner);
        SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
        SavedCorporationSkillPlanBook book = ReadBook(world, corporation.Id);
        SavedCorporationSkillPlan plan =
            ReadBook(world, corporation.Id).Plans.FirstOrDefault(p => p.Id == planId)
            ?? throw new KeyNotFoundException("Corporation skill plan not found.");
        var existing = plan.Milestones.FirstOrDefault(milestone => milestone.TypeId == target.TypeId && milestone.Level == target.Level);
        if (existing is not null)
        {
            return existing.Id;
        }
        if (plan.Milestones.Length >= SkillPlanRules.MaxMilestones)
        {
            throw new InvalidDataException($"A skill plan can have up to {SkillPlanRules.MaxMilestones} milestones.");
        }
        using CatalogDbContext catalog = new(database.CatalogPath);
        CheckTarget(catalog, target.TypeId, target.Level);
        SavedCorporationSkillPlanMilestone milestone = new(Guid.NewGuid(), target.TypeId, target.Level, description);
        var nextPlan = plan with { Milestones = plan.Milestones.Add(milestone) };
        var next = book with { Plans = book.Plans.Replace(plan, nextPlan) };
        SaveBook(world, corporation.Id, next);
        world.Commit();
        return milestone.Id;
    }

    public void SetMilestoneDescription(CorporationSkillPlanOwner owner, Guid milestoneId, string description)
    {
        SkillPlanRules.CheckDescription(description);
        using var world = Economy.Begin(TransactionParticipants.None);
        RequirePilot(world, owner);
        SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
        SavedCorporationSkillPlanBook book = ReadBook(world, corporation.Id);
        SavedCorporationSkillPlan? plan =
            FindMilestonePlan(book, milestoneId) ?? throw new KeyNotFoundException("Corporation skill plan milestone not found.");
        var milestone = plan.Milestones.First(milestone => milestone.Id == milestoneId);
        var milestones = plan.Milestones.Replace(milestone, milestone with { Description = description });
        var nextPlan = plan with { Milestones = milestones };
        var next = book with { Plans = book.Plans.Replace(plan, nextPlan) };
        SaveBook(world, corporation.Id, next);
        world.Commit();
    }

    public void DeleteMilestone(CorporationSkillPlanOwner owner, Guid milestoneId)
    {
        using var world = Economy.Begin(TransactionParticipants.None);
        RequirePilot(world, owner);
        SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
        SavedCorporationSkillPlanBook book = ReadBook(world, corporation.Id);
        SavedCorporationSkillPlan? plan = FindMilestonePlan(book, milestoneId);
        if (plan is null)
        {
            world.Commit();
            return;
        }
        var nextPlan = plan with { Milestones = plan.Milestones.RemoveAll(milestone => milestone.Id == milestoneId) };
        var next = book with { Plans = book.Plans.Replace(plan, nextPlan) };
        SaveBook(world, corporation.Id, next);
        world.Commit();
    }

    private LiveWorld Resident =>
        LiveWorld.Find(database.Path) ?? throw new InvalidOperationException("Corporation skill plans require the resident world.");

    private SavedCorporationSkillPlanBook ReadBook(WorldAction world, int corporationId) =>
        world.Set<SavedCorporationSkillPlans>().Find(corporationId)?.Book ?? SavedCorporationSkillPlanBook.Empty;

    private void SaveBook(WorldAction world, int corporationId, SavedCorporationSkillPlanBook book)
    {
        if (book.Plans.IsEmpty && book.TrackedPlanId == Guid.Empty)
        {
            if (world.Set<SavedCorporationSkillPlans>().Find(corporationId) is { } saved)
            {
                world.Remove(saved);
            }
        }
        else
        {
            (
                world.Set<SavedCorporationSkillPlans>().Find(corporationId)
                ?? world.Add(new SavedCorporationSkillPlans { CorporationId = corporationId }).Entity
            ).Book = book;
        }
    }

    private void EditPlan(CorporationSkillPlanOwner owner, Guid planId, Func<SavedCorporationSkillPlan, SavedCorporationSkillPlan> edit)
    {
        using var world = Economy.Begin(TransactionParticipants.None);
        RequirePilot(world, owner);
        SavedCorporation corporation = CorporationRoleStore.Current(world, owner.PilotId);
        SavedCorporationSkillPlanBook book = ReadBook(world, corporation.Id);
        SavedCorporationSkillPlan plan = RequirePlan(book, planId);
        var next = book with { Plans = book.Plans.Replace(plan, edit(plan)) };
        SaveBook(world, corporation.Id, next);
        world.Commit();
    }

    private static void RequirePilot(WorldAction world, CorporationSkillPlanOwner owner)
    {
        if (
            owner.AccountId <= 0
            || owner.PilotId <= 0
            || world.Pilots.Find(owner.PilotId)?.AccountId != owner.AccountId
            || world.Set<Eden.Data.World.Characters.SavedCharacterDeletion>().Find(owner.PilotId)?.DeletedAt is not null
        )
        {
            throw new UnauthorizedAccessException("This account does not own the selected pilot.");
        }
    }

    private static SavedCorporationSkillPlan RequirePlan(SavedCorporationSkillPlanBook book, Guid planId) =>
        book.Plans.FirstOrDefault(plan => plan.Id == planId) ?? throw new KeyNotFoundException("Corporation skill plan not found.");

    private static SavedCorporationSkillPlan? FindMilestonePlan(SavedCorporationSkillPlanBook book, Guid milestoneId) =>
        book.Plans.FirstOrDefault(plan => plan.Milestones.Any(milestone => milestone.Id == milestoneId));

    private static CorporationSkillPlanDetails Details(SavedCorporationSkillPlan plan) =>
        new(
            plan.Name,
            plan.Description,
            plan.Skills.Select(skill => new CorporationSkillPlanSkill(skill.TypeId, skill.Level)).ToArray(),
            plan.CategoryId
        );

    private static CorporationSkillPlanMilestone Milestone(Guid planId, SavedCorporationSkillPlanMilestone milestone) =>
        new(milestone.Id, planId, new(milestone.TypeId, milestone.Level), milestone.Description);

    private ImmutableArray<SavedCorporationSkillPlanSkill> ReadSkills(IReadOnlyList<CorporationSkillPlanSkill> skills)
    {
        if (skills.Count > SkillPlanRules.MaxSkills)
        {
            throw new InvalidDataException($"A skill plan can have up to {SkillPlanRules.MaxSkills} skill entries.");
        }
        using CatalogDbContext catalog = new(database.CatalogPath);
        var entries = ImmutableArray.CreateBuilder<SavedCorporationSkillPlanSkill>(skills.Count);
        foreach (var skill in skills)
        {
            CheckTarget(catalog, skill.TypeId, skill.Level);
            entries.Add(new(skill.TypeId, skill.Level));
        }
        return entries.MoveToImmutable();
    }

    private void CheckTarget(CatalogDbContext catalog, int typeId, int? level)
    {
        if (
            typeId <= 0
            || catalog.FittingType(typeId) is not { } type
            || catalog.Read(CatalogData.Client.Types, (long)typeId)?.Published != 1
            || level is int skillLevel
                && (type.CategoryId != (int)Eden.Gameplay.Inventory.InventoryCategory.Skill || !SkillPlanRules.ValidSkillLevel(skillLevel))
        )
        {
            throw new InvalidDataException("Choose a published item or a published skill at level 1 to 5.");
        }
    }
}
