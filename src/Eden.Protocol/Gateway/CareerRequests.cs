using System.Net;
using Eden.Gameplay.Characters;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Air = Eden.Protocol.Gateway.Career;

namespace Eden.Protocol.Gateway;

public sealed partial class GatewayRequests
{
    private const string CareerApi = "eve_public.career.goal.api.";

    private sealed record CareerWatch(long Pilot, DateTimeOffset Next, IReadOnlyList<CareerState> States);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, CareerWatch> _careers = new();

    private static Air.GoalId CareerId(CareerGoal goal) => new() { Uuid = ByteString.CopyFrom(goal.Id.ToByteArray(bigEndian: true)) };

    private GatewayReply? CareerRequest(string type, ByteString payload, Request request, long? authenticated)
    {
        if (
            type is not (CareerApi + "GetDefinitionsRequest" or CareerApi + "GetAllRequest" or CareerApi + "ClaimRewardRequest")
            || careerProgram is null
        )
        {
            return null;
        }

        try
        {
            if (type == CareerApi + "GetDefinitionsRequest")
            {
                _ = Air.GetDefinitionsRequest.Parser.ParseFrom(payload);
                return new(HttpStatusCode.OK, Definitions());
            }
            long pilot = request.AuthoritativeContext?.Identity?.Character?.Sequential ?? 0;
            if (authenticated is not long account || account <= 0 || pilot <= 0)
            {
                return new(HttpStatusCode.Unauthorized);
            }

            if (type == CareerApi + "ClaimRewardRequest")
            {
                var claim = Air.ClaimRewardRequest.Parser.ParseFrom(payload);
                if (claim.Goal?.Uuid.Length != 16 || claim.Label is not (1 or 2))
                {
                    return new(HttpStatusCode.BadRequest);
                }

                var id = new Guid(claim.Goal.Uuid.Span, bigEndian: true);
                return careerProgram.Claim(account, pilot, id, (CareerLabel)claim.Label)
                    ? new(HttpStatusCode.OK, new Air.ClaimRewardResponse())
                    : new(HttpStatusCode.Conflict);
            }
            _ = Air.GetAllRequest.Parser.ParseFrom(payload);
            var states = careerProgram.Read(account, pilot);
            var result = new Air.GetAllResponse();
            foreach (var state in states)
            {
                var row = new Air.GetAllResponse.Types.Goal { Goal_ = CareerId(state.Goal), Progress = (uint)state.Progress };
                if (state.Completed > 0)
                {
                    row.CompletedTime = Timestamp.FromDateTime(DateTime.FromFileTimeUtc(state.Completed));
                }
                else
                {
                    row.NotCompleted = true;
                }

                void Label(uint label, long time)
                {
                    var reward = new Air.GetAllResponse.Types.Goal.Types.RewardLabelState { Label = label };
                    if (time > 0)
                    {
                        reward.ClaimedTime = Timestamp.FromDateTime(DateTime.FromFileTimeUtc(time));
                    }
                    else
                    {
                        reward.NotClaimed = true;
                    }

                    row.RewardLabelStates.Add(reward);
                }
                Label(1, state.Alpha);
                if (state.Goal.SkillPoints > 0)
                {
                    Label(2, state.Omega);
                }

                result.Goals.Add(row);
            }
            _careers[account] = new(pilot, clock.GetUtcNow().AddSeconds(15), states);
            return new(HttpStatusCode.OK, result);
        }
        catch (InvalidProtocolBufferException)
        {
            return new(HttpStatusCode.BadRequest);
        }
        catch (UnauthorizedAccessException)
        {
            return new(HttpStatusCode.Unauthorized);
        }
    }

    private static Air.GetDefinitionsResponse Definitions()
    {
        var response = new Air.GetDefinitionsResponse();
        int order = 0;
        foreach (var g in CareerProgram.Goals)
        {
            var info = new Air.Attributes
            {
                Name = new() { Sequential = (uint)g.Name },
                Description = new() { Sequential = (uint)g.Description },
                Target = (uint)g.Target,
                Career = (uint)g.Path,
                CareerPoints = (uint)g.Points,
            };
            void Note(string key, string value) => info.UiAnnotations.Add(new Air.Annotation { Key = key, Value = value });
            Note("order", (++order).ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (g.Group.Length > 0)
            {
                Note("group", g.Group);
                // Pinned goal titles, descriptions and Aura guidance occupy adjacent runs of 188 message IDs.
                Note("auraTextID", (g.Name + 376).ToString(System.Globalization.CultureInfo.InvariantCulture));
                Note("duration", "0");
            }
            else
            {
                Note("subtype", g.Path == CareerPath.Overall ? "OVERALL_GOAL" : "CAREER_PATH_GOAL");
                Note("auraTextID", g.Description.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Note("duration", "0");
            }

            if (g.Isk > 0)
            {
                info.Rewards.Add(
                    new Air.Reward
                    {
                        RewardLabel = 1,
                        RewardType = new() { Isk = new() { Units = g.Isk } },
                    }
                );
            }

            if (g.Item > 0)
            {
                info.Rewards.Add(
                    new Air.Reward
                    {
                        RewardLabel = 1,
                        RewardType = new()
                        {
                            Item = new()
                            {
                                Identifier = new() { Sequential = (uint)g.Item },
                                Quantity = 1,
                            },
                        },
                    }
                );
            }

            if (g.SkillPoints > 0)
            {
                foreach (uint label in new uint[] { 1, 2 })
                {
                    info.Rewards.Add(
                        new Air.Reward
                        {
                            RewardLabel = label,
                            RewardType = new() { SkillPoints = (uint)g.SkillPoints },
                        }
                    );
                }
            }

            response.Goals.Add(new Air.GetDefinitionsResponse.Types.Goal { Goal_ = CareerId(g), Attributes = info });
        }
        return response;
    }

    public IReadOnlyList<Notice> CareerNotices(long account)
    {
        var now = clock.GetUtcNow();
        if (careerProgram is null || !_careers.TryGetValue(account, out var watch) || now < watch.Next)
        {
            return [];
        }

        var pending = watch with { Next = now.AddSeconds(15) };
        if (!_careers.TryUpdate(account, pending, watch))
        {
            return [];
        }

        IReadOnlyList<CareerState> states;
        try
        {
            states = careerProgram.Read(account, watch.Pilot);
        }
        catch (UnauthorizedAccessException)
        {
            _careers.TryRemove(new(account, pending));
            return [];
        }
        if (!_careers.TryUpdate(account, pending with { States = states }, pending))
        {
            return [];
        }

        List<Notice> result = [];
        foreach (var (current, previous) in states.Zip(watch.States))
        {
            if (current.Progress <= previous.Progress)
            {
                continue;
            }

            IMessage message =
                current.Completed > 0
                    ? new Air.CompletedNotice { Goal = CareerId(current.Goal) }
                    : new Air.ProgressedNotice { Goal = CareerId(current.Goal), Amount = (uint)current.Progress };
            result.Add(
                new Notice
                {
                    Dispatched = Timestamp.FromDateTimeOffset(now),
                    Uuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
                    InternalOrigin = "eden",
                    Payload = Any.Pack(message),
                }
            );
        }
        return result;
    }
}
