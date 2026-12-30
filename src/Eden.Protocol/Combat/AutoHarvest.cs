using Eden.Gameplay.Drones;
using Eden.Gameplay.Flight;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Mining;
using Eden.Infrastructure.Registration;
using Eden.Protocol.Drones;
using Eden.Protocol.Mining;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Targeting;

namespace Eden.Protocol.Combat;

// Harvest only existing locks and already launched drones. The independent routing mod owns its own cycles.
[Injectable(InjectionType.Scoped)]
internal sealed class AutoHarvest(
    IPilotAutoMining store,
    MiningHandler mining,
    DroneHandler drones,
    TargetingHandler targeting,
    AutoMiningHandler routes
)
{
    private readonly HashSet<long> _modules = [];
    private readonly Dictionary<long, long> _assigned = [];
    private long? _session;

    internal void Stop(PilotCallContext context)
    {
        if (!_session.HasValue)
        {
            return;
        }
        if (!routes.Running)
        {
            foreach (long id in _modules)
            {
                mining.StopHarvest(context, id);
            }
            mining.ResetManualStops();
        }
        if (context.Selected && context.Flight.CanTarget)
        {
            ReleaseDrones(context, []);
        }
        _modules.Clear();
        _assigned.Clear();
        drones.ResetOrders();
        _session = null;
    }

    private void ReleaseDrones(PilotCallContext context, IReadOnlyList<StaticSpaceObject> rocks)
    {
        foreach (var (id, target) in _assigned.ToArray())
        {
            var current = context.Flight.VisibleDrones.FirstOrDefault(d => d.Id == id);
            if (
                current is null
                || current.ShipId != context.Pilot.ShipId
                || current.PilotId != context.Pilot.PilotId
                || drones.ManuallyOrdered(id)
                || current.Delegation is not null
                || current.TargetId != target
                || current.Activity is DroneActivity.Idle or DroneActivity.ReturningToBay
            )
            {
                _assigned.Remove(id);
            }
            else if (!rocks.Any(r => r.Id == target) && drones.HarvestOrder(context, id, null))
            {
                _assigned.Remove(id);
            }
        }
    }

    internal static bool Matches(AutoMiningModule module, StaticSpaceObject rock, double distance) =>
        distance <= module.Range
        && (
            PhasedMiningRules.IsAsteroid(rock.TypeId)
                ? module.Family == MiningFamily.Ore
                : MiningDefinitions.MatchesFamily(module.Family, rock.CategoryId, rock.GroupId)
        )
        && module.Matches(rock);

    internal static bool Matches(UtilityDroneKind kind, StaticSpaceObject rock) =>
        kind is UtilityDroneKind.IceMining or UtilityDroneKind.OreMining
        && rock.GroupId != MiningDefinitions.MercoxitGroup
        && MiningDefinitions.MatchesFamily(
            kind == UtilityDroneKind.IceMining ? MiningFamily.Ice : MiningFamily.Ore,
            rock.CategoryId,
            rock.GroupId
        );

    internal void Advance(PilotCallContext context)
    {
        if (routes.Running || _session != targeting.LockSession)
        {
            Stop(context);
            if (routes.Running)
            {
                return;
            }
        }
        var pilot = context.Pilot;
        var rocks = targeting
            .Acquired.Where(targeting.IsLocked)
            .Select(context.Flight.LocalObject)
            .OfType<StaticSpaceObject>()
            .Where(r => MiningDefinitions.IsResource(r.CategoryId, r.GroupId))
            .ToArray();
        ReleaseDrones(context, rocks);
        if (rocks.Length == 0)
        {
            return;
        }
        _session = targeting.LockSession;
        foreach (var module in store.Modules(pilot.PilotId, pilot.ShipId))
        {
            if (mining.IsActive(module.Id) || mining.WasManuallyStopped(module.Id))
            {
                continue;
            }
            foreach (var rock in rocks)
            {
                double distance = Math.Max(0, pilot.Position!.DistanceTo(rock.Position) - pilot.Flight.ShipRadius - rock.Radius);
                if (!Matches(module, rock, distance))
                {
                    continue;
                }
                try
                {
                    mining.StartAutomatic(context, module, rock.Id);
                    _modules.Add(module.Id);
                    break;
                }
                catch (CargoCapacityException)
                {
                    break;
                }
                catch (InvalidDataException)
                {
                    // Depleted between updates. The next locked rock may still be available.
                }
            }
        }
        foreach (var drone in context.Flight.VisibleDrones.ToArray())
        {
            if (
                drone.PilotId != pilot.PilotId
                || drone.ShipId != pilot.ShipId
                || drone.Delegation is not null
                || drone.RecallWarp is not null
                || drone.Activity != DroneActivity.Idle
                || drones.ManuallyOrdered(drone.Id)
                || drone.Profile.Utility is not { Mining: true } utility
            )
            {
                continue;
            }
            foreach (var rock in rocks.Where(r => Matches(utility.Kind, r)))
            {
                if (drones.HarvestOrder(context, drone.Id, rock.Id))
                {
                    _assigned[drone.Id] = rock.Id;
                    break;
                }
            }
        }
    }
}
