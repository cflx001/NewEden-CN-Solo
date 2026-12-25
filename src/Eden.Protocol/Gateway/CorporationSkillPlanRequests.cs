using System.Net;
using Eden.Gameplay.Corporations;
using Google.Protobuf;
using CorpPlan = Eden.Protocol.Gateway.CorporationSkillPlan;
using CorpPlanMilestones = Eden.Protocol.Gateway.CorporationSkillPlan.Milestones;
using MilestoneShared = Eden.Protocol.Gateway.Plans.Milestones.Shared;
using PlanShared = Eden.Protocol.Gateway.Plans.Shared;

namespace Eden.Protocol.Gateway;

internal static class CorporationSkillPlanRequests
{
    private const string Api = "eve_public.corporation.skill.plan.";
    private const string MilestoneApi = Api + "milestone.";

    internal static GatewayReply? Read(
        string type,
        ByteString payload,
        AuthoritativeContext? context,
        long? account,
        ICorporationSkillPlans? plans
    )
    {
        if (plans is null || !type.StartsWith(Api, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            long pilotId = context?.Identity?.Character?.Sequential ?? 0;
            if (account is not long accountId || accountId <= 0 || pilotId <= 0)
            {
                return new(HttpStatusCode.Unauthorized);
            }

            var owner = new CorporationSkillPlanOwner(accountId, pilotId);
            var result = Dispatch(type, payload, owner, plans);
            return result is null ? null : new(HttpStatusCode.OK, result);
        }
        catch (UnauthorizedAccessException)
        {
            return new(HttpStatusCode.Unauthorized);
        }
        catch (KeyNotFoundException)
        {
            return new(HttpStatusCode.NotFound);
        }
        catch (Exception error) when (error is InvalidDataException or InvalidProtocolBufferException or OverflowException)
        {
            return new(HttpStatusCode.BadRequest);
        }
    }

    private static IMessage? Dispatch(string type, ByteString payload, CorporationSkillPlanOwner owner, ICorporationSkillPlans plans)
    {
        return type switch
        {
            Api + "GetAllRequest" => ReadAll(owner, plans),
            Api + "GetRequest" => Read(CorpPlan.GetRequest.Parser.ParseFrom(payload), owner, plans),
            Api + "GetSharedRequest" => ReadShared(CorpPlan.GetSharedRequest.Parser.ParseFrom(payload), owner, plans),
            Api + "CreateRequest" => Create(CorpPlan.CreateRequest.Parser.ParseFrom(payload), owner, plans),
            Api + "SetNameRequest" => SetName(CorpPlan.SetNameRequest.Parser.ParseFrom(payload), owner, plans),
            Api + "SetDescriptionRequest" => SetDescription(CorpPlan.SetDescriptionRequest.Parser.ParseFrom(payload), owner, plans),
            Api + "SetSkillRequirementsRequest" => SetSkills(CorpPlan.SetSkillRequirementsRequest.Parser.ParseFrom(payload), owner, plans),
            Api + "SetCategoryRequest" => SetCategory(CorpPlan.SetCategoryRequest.Parser.ParseFrom(payload), owner, plans),
            Api + "DeleteRequest" => Delete(CorpPlan.DeleteRequest.Parser.ParseFrom(payload), owner, plans),
            MilestoneApi + "GetAllRequest" => ReadMilestones(CorpPlanMilestones.GetAllRequest.Parser.ParseFrom(payload), owner, plans),
            MilestoneApi + "CreateRequest" => CreateMilestone(CorpPlanMilestones.CreateRequest.Parser.ParseFrom(payload), owner, plans),
            MilestoneApi + "SetDescriptionRequest" => SetMilestoneDescription(
                CorpPlanMilestones.SetDescriptionRequest.Parser.ParseFrom(payload),
                owner,
                plans
            ),
            MilestoneApi + "DeleteRequest" => DeleteMilestone(CorpPlanMilestones.DeleteRequest.Parser.ParseFrom(payload), owner, plans),
            _ => null,
        };
    }

    private static IMessage ReadAll(CorporationSkillPlanOwner owner, ICorporationSkillPlans plans)
    {
        var response = new CorpPlan.GetAllResponse();
        foreach (var id in plans.List(owner))
        {
            response.SkillPlans.Add(
                new CorpPlan.GetAllResponse.Types.SkillPlans
                {
                    Identifier = new() { Uuid = ByteString.CopyFrom(id.ToByteArray(bigEndian: true)) },
                }
            );
        }
        return response;
    }

    private static IMessage Read(CorpPlan.GetRequest request, CorporationSkillPlanOwner owner, ICorporationSkillPlans plans)
    {
        var planId = ReadId(request.SkillPlan);
        var details = plans.Read(owner, planId);
        return new CorpPlan.GetResponse { SkillPlan = WriteAttributes(details) };
    }

    private static IMessage ReadShared(CorpPlan.GetSharedRequest request, CorporationSkillPlanOwner owner, ICorporationSkillPlans plans)
    {
        var planId = ReadId(request.SkillPlan);
        var details = plans.ReadShared(owner, planId);
        return new CorpPlan.GetSharedResponse { SkillPlan = WriteAttributes(details) };
    }

    private static IMessage Create(CorpPlan.CreateRequest request, CorporationSkillPlanOwner owner, ICorporationSkillPlans plans)
    {
        var details = ReadDetails(request.SkillPlan);
        var id = plans.Create(owner, details);
        return new CorpPlan.CreateResponse { SkillPlan = new() { Uuid = ByteString.CopyFrom(id.ToByteArray(bigEndian: true)) } };
    }

    private static IMessage SetName(CorpPlan.SetNameRequest request, CorporationSkillPlanOwner owner, ICorporationSkillPlans plans)
    {
        plans.SetName(owner, ReadId(request.SkillPlan), request.Name);
        return new CorpPlan.SetNameResponse();
    }

    private static IMessage SetDescription(
        CorpPlan.SetDescriptionRequest request,
        CorporationSkillPlanOwner owner,
        ICorporationSkillPlans plans
    )
    {
        plans.SetDescription(owner, ReadId(request.SkillPlan), request.Description);
        return new CorpPlan.SetDescriptionResponse();
    }

    private static IMessage SetSkills(
        CorpPlan.SetSkillRequirementsRequest request,
        CorporationSkillPlanOwner owner,
        ICorporationSkillPlans plans
    )
    {
        plans.SetSkills(owner, ReadId(request.SkillPlan), request.Requirements.Select(ReadSkill).ToArray());
        return new CorpPlan.SetSkillRequirementsResponse();
    }

    private static IMessage SetCategory(CorpPlan.SetCategoryRequest request, CorporationSkillPlanOwner owner, ICorporationSkillPlans plans)
    {
        plans.SetCategory(owner, ReadId(request.SkillPlan), ReadCategoryId(request.Category));
        return new CorpPlan.SetCategoryResponse();
    }

    private static IMessage Delete(CorpPlan.DeleteRequest request, CorporationSkillPlanOwner owner, ICorporationSkillPlans plans)
    {
        plans.Delete(owner, ReadId(request.SkillPlan));
        return new CorpPlan.DeleteResponse();
    }

    private static IMessage ReadMilestones(
        CorpPlanMilestones.GetAllRequest request,
        CorporationSkillPlanOwner owner,
        ICorporationSkillPlans plans
    )
    {
        var planId = ReadId(request.SkillPlan);
        var response = new CorpPlanMilestones.GetAllResponse();
        foreach (var milestone in plans.ListMilestones(owner, planId))
        {
            response.Milestones.Add(
                new CorpPlanMilestones.GetAllResponse.Types.Milestone
                {
                    Identifier = new() { Uuid = ByteString.CopyFrom(milestone.Id.ToByteArray(bigEndian: true)) },
                    Data = WriteMilestoneAttributes(milestone),
                }
            );
        }
        return response;
    }

    private static IMessage CreateMilestone(
        CorpPlanMilestones.CreateRequest request,
        CorporationSkillPlanOwner owner,
        ICorporationSkillPlans plans
    )
    {
        var planId = ReadId(request.Milestone?.SkillPlan);
        var target = ReadMilestoneTarget(request.Milestone);
        var id = plans.CreateMilestone(owner, planId, target, request.Milestone?.Description ?? "");
        return new CorpPlanMilestones.CreateResponse { Milestone = new() { Uuid = ByteString.CopyFrom(id.ToByteArray(bigEndian: true)) } };
    }

    private static IMessage SetMilestoneDescription(
        CorpPlanMilestones.SetDescriptionRequest request,
        CorporationSkillPlanOwner owner,
        ICorporationSkillPlans plans
    )
    {
        plans.SetMilestoneDescription(owner, ReadMilestoneId(request.Identifier), request.Description);
        return new CorpPlanMilestones.SetDescriptionResponse();
    }

    private static IMessage DeleteMilestone(
        CorpPlanMilestones.DeleteRequest request,
        CorporationSkillPlanOwner owner,
        ICorporationSkillPlans plans
    )
    {
        plans.DeleteMilestone(owner, ReadMilestoneId(request.Milestone));
        return new CorpPlanMilestones.DeleteResponse();
    }

    private static Guid ReadId(PlanShared.Identifier? identifier) =>
        identifier?.Uuid.Length == 16
            ? new Guid(identifier.Uuid.Span, bigEndian: true)
            : throw new InvalidDataException("Choose a valid skill plan ID.");

    private static Guid ReadMilestoneId(MilestoneShared.Identifier? identifier) =>
        identifier?.Uuid.Length == 16
            ? new Guid(identifier.Uuid.Span, bigEndian: true)
            : throw new InvalidDataException("Choose a valid milestone ID.");

    private static Guid ReadCategoryId(CorpPlan.Category.Identifier? identifier) =>
        identifier?.Uuid.Length == 16
            ? new Guid(identifier.Uuid.Span, bigEndian: true)
            : throw new InvalidDataException("Choose a valid category ID.");

    private static CorporationSkillPlanDetails ReadDetails(CorpPlan.Attributes attributes) =>
        new(
            attributes.Name,
            attributes.Description,
            attributes.SkillRequirements.Select(ReadSkill).ToArray(),
            ReadCategoryId(attributes.Category)
        );

    private static CorpPlan.Attributes WriteAttributes(CorporationSkillPlanDetails details)
    {
        var attributes = new CorpPlan.Attributes
        {
            Name = details.Name,
            Description = details.Description,
            Category = new CorpPlan.Category.Identifier { Uuid = ByteString.CopyFrom(details.CategoryId.ToByteArray(bigEndian: true)) },
        };
        attributes.SkillRequirements.Add(details.Skills.Select(WriteSkill));
        return attributes;
    }

    private static int ReadTypeId(ulong? id) =>
        id is > 0 and <= int.MaxValue ? (int)id.Value : throw new InvalidDataException("Choose a valid type ID.");

    private static CorporationSkillPlanSkill ReadSkill(PlanShared.SkillRequirement skill) =>
        new(ReadTypeId(skill.SkillType?.Sequential), checked((int)skill.Level));

    private static PlanShared.SkillRequirement WriteSkill(CorporationSkillPlanSkill skill) =>
        new()
        {
            SkillType = new() { Sequential = checked((ulong)skill.TypeId) },
            Level = checked((uint)skill.Level),
        };

    private static CorporationSkillPlanMilestoneTarget ReadMilestoneTarget(MilestoneShared.Attributes? milestone)
    {
        if (milestone is null)
        {
            throw new InvalidDataException("Choose a milestone target.");
        }
        return milestone.MilestoneCase switch
        {
            MilestoneShared.Attributes.MilestoneOneofCase.TrainToType => new CorporationSkillPlanMilestoneTarget(
                ReadTypeId(milestone.TrainToType?.Sequential),
                null
            ),
            MilestoneShared.Attributes.MilestoneOneofCase.Skill => ReadMilestoneSkillTarget(milestone.Skill),
            _ => throw new InvalidDataException("Choose a milestone item or skill."),
        };
    }

    private static CorporationSkillPlanMilestoneTarget ReadMilestoneSkillTarget(PlanShared.SkillRequirement? skill)
    {
        if (skill is null)
        {
            throw new InvalidDataException("Choose a valid skill requirement.");
        }
        var parsed = ReadSkill(skill);
        return new CorporationSkillPlanMilestoneTarget(parsed.TypeId, parsed.Level);
    }

    private static MilestoneShared.Attributes WriteMilestoneAttributes(CorporationSkillPlanMilestone milestone)
    {
        var attributes = new MilestoneShared.Attributes
        {
            SkillPlan = new() { Uuid = ByteString.CopyFrom(milestone.PlanId.ToByteArray(bigEndian: true)) },
            Description = milestone.Description,
        };
        if (milestone.Target.Level is int level)
        {
            attributes.Skill = WriteSkill(new CorporationSkillPlanSkill(milestone.Target.TypeId, level));
        }
        else
        {
            attributes.TrainToType = new() { Sequential = checked((ulong)milestone.Target.TypeId) };
        }
        return attributes;
    }
}
