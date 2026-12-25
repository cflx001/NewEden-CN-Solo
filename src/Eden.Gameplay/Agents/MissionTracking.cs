using Eden.Gameplay.Flight;

namespace Eden.Gameplay.Agents;

public sealed record MissionTrackingTarget(int TypeId, long ItemId, SpacePosition Position);

public sealed record MissionTrackingEntry(MissionOffer Offer, IReadOnlyList<SpacePosition> Rooms)
{
    public IReadOnlyList<MissionTrackingTarget> Targets { get; init; } = [];
}

public enum MissionObjectiveKind
{
    Travel,
    TransportMissing,
    TransportPresent,
    DestroyAll,
    Destroy,
    Fetch,
    Mine,
    ReturnCargo,
    Complete,
    TalkToAgent,
}

public sealed record MissionTrackerObjective(
    MissionObjectiveKind Kind,
    long AgentId,
    int LocationId = 0,
    int TypeId = 0,
    int Quantity = 0,
    long TargetId = 0
);

public sealed record MissionTrackingState(
    MissionTrackerObjective Current,
    IReadOnlyList<MissionTrackerObjective> Objectives,
    bool InDungeon
);

public static class MissionTrackingRules
{
    public static MissionTrackingState Read(MissionTrackingEntry entry, int systemId, long? stationId, SpacePosition? position)
    {
        var offer = entry.Offer;
        if (offer.State != MissionState.Accepted)
        {
            throw new InvalidDataException("Track accepted missions only.");
        }
        bool inDungeon =
            offer.Kind is MissionKind.Combat or MissionKind.Mining
            && systemId == offer.SystemId
            && position is { } point
            && entry.Rooms.Any(room => room.DistanceTo(point) <= MissionRules.ArrivalRange);
        var complete = new MissionTrackerObjective(MissionObjectiveKind.Complete, offer.Agent.Id);
        if (offer.Kind == MissionKind.AgentHandoff && offer.EpicArcTargetAgentId is not null)
        {
            // The tracker builds its objective rows without the mission's bookmark list, so a
            // TalkToAgent row cannot be constructed there at all. Report the hand-off as travel
            // to the contact instead; its dungeon bookmark drives the warp/dock button.
            var contact = new MissionTrackerObjective(
                MissionObjectiveKind.Travel,
                offer.Agent.Id,
                offer.EpicArcTargetStation ?? offer.EpicArcTargetSystem ?? 0
            );
            return new(contact, [contact, complete], false);
        }
        if (offer.Kind == MissionKind.Choice)
        {
            return new(complete, [complete], false);
        }
        if (offer.Cargo is { } cargo)
        {
            var space = cargo.DestinationStation == offer.Agent.Id ? offer.Agent.Space : null;
            var missing = new MissionTrackerObjective(
                MissionObjectiveKind.TransportMissing,
                offer.Agent.Id,
                space?.SystemId ?? cargo.DestinationStation,
                cargo.TypeId,
                cargo.Quantity
            );
            // The pickup line carries no location of its own, so a pickup in another system
            // left the tracker with a row the pilot could not act on. Guide the flight first;
            // the pickup entry takes over once the pilot arrives.
            var pickup =
                cargo.PickupSystemId != systemId
                    ? new MissionTrackerObjective(MissionObjectiveKind.Travel, offer.Agent.Id, cargo.PickupSystemId)
                    : null;
            var present = missing with { Kind = MissionObjectiveKind.TransportPresent };
            bool atDestination = space is null
                ? position is null && stationId == cargo.DestinationStation
                : FixedAgentRules.InRange(space, systemId, position);
            var current =
                !offer.ObjectiveComplete ? pickup ?? missing
                : atDestination ? complete
                : present;
            return new(current, pickup is null ? [missing, present, complete] : [pickup, missing, present, complete], false);
        }
        var travel = new MissionTrackerObjective(MissionObjectiveKind.Travel, offer.Agent.Id, offer.SystemId);
        if ((offer.Kind == MissionKind.Trade || offer.RequiresScanner) && offer.Retrieval is { } trade)
        {
            var fetchTrade = new MissionTrackerObjective(
                MissionObjectiveKind.Fetch,
                offer.Agent.Id,
                TypeId: trade.TypeId,
                Quantity: trade.Quantity
            );
            var returnTrade = fetchTrade with
            {
                Kind = MissionObjectiveKind.TransportPresent,
                LocationId = offer.Agent.MissionLocationId!.Value,
            };
            bool atAgent = offer.Agent.Space is { } space
                ? FixedAgentRules.InRange(space, systemId, position)
                : stationId == offer.Agent.StationId && position is null;
            return new(
                !offer.ObjectiveComplete ? fetchTrade
                    : atAgent ? complete
                    : returnTrade,
                [fetchTrade, returnTrade, complete],
                inDungeon
            );
        }
        if (offer.Kind == MissionKind.Mining && offer.Retrieval is { } ore)
        {
            var mine = new MissionTrackerObjective(MissionObjectiveKind.Mine, offer.Agent.Id, TypeId: ore.TypeId, Quantity: ore.Quantity);
            var returnToAgent = mine with { Kind = MissionObjectiveKind.ReturnCargo, LocationId = offer.Agent.StationId!.Value };
            var clearEnemies = new MissionTrackerObjective(MissionObjectiveKind.DestroyAll, offer.Agent.Id);
            return new(
                offer.ObjectiveComplete ? (stationId == offer.Agent.StationId ? complete : returnToAgent)
                    : !inDungeon ? travel
                    : offer.MiningCombatRequired && ore.HasCargo && !offer.CombatComplete ? clearEnemies
                    : mine,
                offer.MiningCombatRequired
                    ? [travel, mine, clearEnemies, returnToAgent, complete]
                    : [travel, mine, returnToAgent, complete],
                inDungeon
            );
        }
        if (offer.VisitObjective)
        {
            // Fly to the stage's approach point. Without this the tracker fell through to
            // DestroyAll and told the pilot to clear optional escorts that never end the stage.
            var visit = new MissionTrackerObjective(MissionObjectiveKind.Travel, offer.Agent.Id, offer.SystemId);
            if (!offer.ObjectiveComplete)
            {
                return new(visit, [visit, complete], inDungeon);
            }
            var returnToAgent = new MissionTrackerObjective(
                MissionObjectiveKind.Travel,
                offer.Agent.Id,
                offer.Agent.MissionLocationId ?? offer.Agent.StationId ?? offer.SystemId
            );
            bool atReturnAgent = offer.Agent.Space is { } returnAgent
                ? FixedAgentRules.InRange(returnAgent, systemId, position)
                : position is null && stationId == offer.Agent.StationId;
            return new(atReturnAgent ? complete : returnToAgent, [visit, returnToAgent, complete], inDungeon);
        }
        if (offer.ContainerObjective && offer.Retrieval is { } containerPickup)
        {
            // The stage completes by emptying a mission container, not by clearing its
            // (optional) escorts. Without this the tracker asked for a clearance that can
            // never be met and never mentioned the cargo the agent actually wants.
            var fetchPickup = new MissionTrackerObjective(
                MissionObjectiveKind.Fetch,
                offer.Agent.Id,
                TypeId: containerPickup.TypeId,
                Quantity: containerPickup.Quantity
            );
            var returnPickup = fetchPickup with
            {
                Kind = MissionObjectiveKind.TransportPresent,
                LocationId = offer.Agent.MissionLocationId ?? offer.Agent.StationId ?? offer.SystemId,
            };
            bool atPickupAgent = offer.Agent.Space is { } pickupAgent
                ? FixedAgentRules.InRange(pickupAgent, systemId, position)
                : position is null && stationId == offer.Agent.StationId;
            return new(
                !offer.ObjectiveComplete ? fetchPickup
                    : atPickupAgent ? complete
                    : returnPickup,
                [fetchPickup, returnPickup, complete],
                inDungeon
            );
        }
        var destroy = new MissionTrackerObjective(MissionObjectiveKind.DestroyAll, offer.Agent.Id);
        var target = position is { } at
            ? entry.Targets.FirstOrDefault(target => target.Position.DistanceTo(at) <= MissionRules.ArrivalRange)
            : null;
        var combat = target is null
            ? destroy
            : new MissionTrackerObjective(MissionObjectiveKind.Destroy, offer.Agent.Id, TypeId: target.TypeId, TargetId: target.ItemId);
        var fetch = offer.Retrieval is { } retrieval
            ? new MissionTrackerObjective(
                MissionObjectiveKind.Fetch,
                offer.Agent.Id,
                TypeId: retrieval.TypeId,
                Quantity: retrieval.Quantity
            )
            : null;
        var returnLoot =
            fetch is not null && offer.Agent.MissionLocationId is int destinationLocation
                ? fetch with
                {
                    Kind = MissionObjectiveKind.ReturnCargo,
                    LocationId = destinationLocation,
                }
                : null;
        bool atIssuer = offer.Agent.Space is { } issuer
            ? FixedAgentRules.InRange(issuer, systemId, position)
            : position is null && stationId == offer.Agent.StationId;
        MissionTrackerObjective active = offer.ObjectiveComplete
            ? returnLoot is not null && !atIssuer
                ? returnLoot
                : complete
            : offer.CombatComplete && fetch is not null
                ? fetch
                : !inDungeon
                    ? travel
                    : combat;
        var goals = entry
            .Targets.Select(target => new MissionTrackerObjective(
                MissionObjectiveKind.Destroy,
                offer.Agent.Id,
                TypeId: target.TypeId,
                TargetId: target.ItemId
            ))
            .ToArray();
        List<MissionTrackerObjective> objectives = inDungeon ? [] : [travel];
        // A blanket DestroyAll and one Destroy per target both render with the same bookmark
        // header, so ship whichever is more specific instead of both.
        if (goals.Length == 0)
        {
            objectives.Add(destroy);
        }
        else
        {
            objectives.AddRange(goals);
        }
        if (fetch is not null)
        {
            objectives.Add(fetch);
        }
        if (returnLoot is not null)
        {
            objectives.Add(returnLoot);
        }
        objectives.Add(complete);
        return new(active, objectives.AsReadOnly(), inDungeon);
    }
}
