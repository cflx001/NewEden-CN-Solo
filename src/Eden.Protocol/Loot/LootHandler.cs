using System.Globalization;
using Eden.Gameplay.Flight;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Loot;
using Eden.Infrastructure.Registration;
using Eden.Protocol.Docking;
using Eden.Protocol.Flight;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;

namespace Eden.Protocol.Loot;

[Injectable]
internal sealed class LootHandler(
    IWrecks wrecks,
    ICargoJettison jettison,
    TimeProvider clock,
    IDeployedCargoContainers? deployed = null,
    IPilotCapitalTravel? travel = null
) : ISelectedPilotCallHandler
{
    public PilotCallResult Call(
        PilotCallContext context,
        string service,
        string method,
        object?[] args,
        Dictionary<string, object?>? keywords = null
    )
    {
        if ((service, method) == ("eject", "LaunchShipOrContainerFromWreckOrContainer"))
        {
            return LaunchContents(context, args, keywords);
        }
        bool bind = service == "invbroker" && method == "GetInventoryFromId" && args is [long, ..];
        long id;
        if (bind)
        {
            id = (long)args[0]!;
        }
        else if (
            !service.StartsWith(WreckWireDefinitions.BindingPrefix, StringComparison.Ordinal)
            || !long.TryParse(
                service.AsSpan(WreckWireDefinitions.BindingPrefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out id
            )
        )
        {
            return PilotCallResult.Unsupported;
        }
        if (
            bind
            && (
                !JetcanRules.IsJetcan(id)
                    && !context.Flight.VisibleWrecks.Any(w => w.Id == id)
                    && context.Flight.LocalObject(id)?.Skyhook is null
                    && context.Flight.LocalObject(id)?.GroupId != MobileTractorRules.GroupId
                || deployed?.HandlesDeployed(id) == true
            )
        )
        {
            return PilotCallResult.Unsupported;
        }
        if (!context.Flight.CanTarget)
        {
            return new PilotCallResult.Failure("Approach the container in a ship outside warp before opening it.");
        }
        try
        {
            context.Flight.Checkpoint();
            if (!context.Flight.CanTarget)
            {
                return new PilotCallResult.Failure("Approach the container in a ship outside warp before opening it.");
            }
            long now = clock.GetUtcNow().UtcDateTime.ToFileTimeUtc();
            if (!bind && JetcanRules.IsJetcan(id) && method is "Add" or "MultiAdd")
            {
                var request = DepositRequest(method, args, keywords);
                foreach (var change in jettison.Deposit(context.Pilot.PilotId, id, request, now))
                {
                    InventoryChangesWire.NotifyItemChange(context, change);
                }
                return PilotCallResult.None;
            }
            var contents = wrecks.Read(context.Pilot.PilotId, id, now);
            if (bind)
            {
                return context.Reference(
                    WreckWireDefinitions.BindingPrefix + id.ToString(CultureInfo.InvariantCulture),
                    PilotBindingLifetime.Location
                );
            }
            if (contents.Container.GroupId == MobileTractorRules.GroupId && method is "Add" or "MultiAdd")
            {
                return new PilotCallResult.Failure("Only the tractor unit can deposit items in this cargo bay.");
            }
            if (contents.Container.GroupId == MobileTractorRules.GroupId && method is "StackAll" or "MultiMerge" && travel is not null)
            {
                IReadOnlyList<InventoryStackMerge>? operations = null;
                if (method == "StackAll")
                {
                    object? flag = args.Length == 1 ? args[0] : keywords?.GetValueOrDefault("flag");
                    if (
                        args.Length > 1
                        || keywords?.Keys.Any(k => k != "flag" || args.Length != 0) == true
                        || flag is not null && !Equals(flag, (long)InventoryFlag.Cargo) && !Equals(flag, 0L)
                    )
                    {
                        throw new InvalidDataException("Choose the tractor cargo bay.");
                    }
                }
                else if (args is [List<object?> rows, long source] && source == id && keywords is not { Count: > 0 })
                {
                    operations = rows.Select(row =>
                            BlueRead.Tuple(row, 3) is [long from, long target, long n] && n is > 0 and <= int.MaxValue
                                ? new InventoryStackMerge(from, target, (int)n)
                                : throw new InvalidDataException("Invalid tractor stack merge.")
                        )
                        .ToArray();
                }
                else
                {
                    throw new InvalidDataException("Merge stacks within this tractor unit.");
                }
                foreach (var change in travel.StackTractor(context.Pilot.PilotId, id, operations))
                {
                    InventoryChangesWire.NotifyItemChange(context, change);
                }
                return PilotCallResult.None;
            }
            if (method == "GetSelfInvItem" && args.Length == 0)
            {
                return InventoryRow.From(contents.Container);
            }
            if (method == "GetCapacity" && contents.Capacity is double capacity)
            {
                return new JetcanCapacityReply(capacity, contents.Items.Sum(i => i.Volume * i.Quantity));
            }
            if (method == "List")
            {
                object? flag = args.FirstOrDefault() ?? keywords?.GetValueOrDefault("flag");
                return new BlueList<InventoryRow>(
                    contents.Items.Where(item => flag is null || Equals(flag, (long)item.FlagId)).Select(InventoryRow.From).ToArray()
                );
            }
            return PilotCallResult.Unsupported;
        }
        catch (CargoCapacityException error)
        {
            return new PilotCallResult.NamedFailure("NotEnoughCargoSpace", new CargoSpaceErrorValues(error.Available, error.Required));
        }
        catch (InvalidDataException error)
        {
            return new PilotCallResult.Failure(error.Message);
        }
    }

    private PilotCallResult LaunchContents(PilotCallContext context, object?[] args, Dictionary<string, object?>? keywords)
    {
        if (args is not [long source, long target] || source <= 0 || target <= 0 || keywords is { Count: > 0 })
        {
            return new PilotCallResult.Failure("Choose an item and its source container to launch it into space.");
        }
        var flight = context.Flight;
        flight.Checkpoint();
        if (flight.InWarp || flight.PreparingWarp)
        {
            return new PilotCallResult.NamedFailure("ShipInWarp", BlueEmpty.Dictionary);
        }
        if (context.ControlledStructureId is not null || !flight.CanTarget)
        {
            return PilotCallResult.None;
        }
        IReadOnlyList<InventoryChange> changes;
        try
        {
            var pilot = context.Pilot;
            changes = wrecks.LaunchContents(pilot.PilotId, pilot.ShipId, source, target, clock.GetUtcNow().UtcDateTime.ToFileTimeUtc());
        }
        catch (InvalidDataException)
        {
            // The eject service returns None for a valid request even when the launch is refused.
            return PilotCallResult.None;
        }
        flight.RefreshPeers();
        flight.RefreshWrecks();
        foreach (var change in changes)
        {
            InventoryChangesWire.NotifyItemChange(context, change);
        }
        SafeLogoffHandler.Cancel(context, SafeLogoffBlocker.Jettison);
        return PilotCallResult.None;
    }

    private static InventoryMoveRequest DepositRequest(string method, object?[] args, Dictionary<string, object?>? keywords)
    {
        if (args is not [var selection, long source])
        {
            throw new InvalidDataException("Select cargo items and a source hold.");
        }
        long[] ids = (method, selection) switch
        {
            ("Add", long id) => [id],
            ("MultiAdd", List<object?> list) when list.All(i => i is long) => list.Cast<long>().ToArray(),
            _ => throw new InvalidDataException("Invalid cargo container transfer."),
        };
        object? flag = keywords?.GetValueOrDefault("flag");
        object? quantity = keywords?.GetValueOrDefault("qty");
        if (flag is not (null or (long)InventoryFlag.None) || quantity is not (null or long and > 0 and <= int.MaxValue))
        {
            throw new InvalidDataException("Invalid cargo container flag or quantity.");
        }
        return new(ids, source, (int)InventoryFlag.None, quantity is long count ? (int)count : null);
    }
}

internal sealed record JetcanCapacityReply(double Capacity, double Used) : BlueModel
{
    public override object ToBlue() =>
        new BlueInstance("utillib.KeyVal", new Dictionary<string, object?> { ["capacity"] = Capacity, ["used"] = Used });
}
