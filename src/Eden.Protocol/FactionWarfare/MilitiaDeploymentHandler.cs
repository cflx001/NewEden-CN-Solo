using Eden.Gameplay.FactionWarfare;
using Eden.Infrastructure.Registration;
using Eden.Protocol.Docking;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;

namespace Eden.Protocol.FactionWarfare;

[Injectable]
internal sealed class MilitiaDeploymentHandler(IMilitiaObjectiveDeployment deployments, TimeProvider clock)
{
    internal PilotCallResult? TryLaunch(PilotCallContext context, long[] ids, long? owner)
    {
        if (!ids.Any(id => deployments.IsDeployment(context.Pilot.PilotId, id)))
        {
            return null;
        }
        if (ids.Length > MilitiaObjectiveRules.MaximumDeployments || owner is long id && id != context.Pilot.PilotId)
        {
            return new PilotCallResult.Failure("Select militia cargo items to launch for yourself.");
        }
        if (!context.Flight.CanTarget)
        {
            return new PilotCallResult.Failure("Launch militia deployables from your active ship outside warp.");
        }
        try
        {
            context.Flight.Checkpoint();
            var deployed = deployments.Deploy(
                context.Pilot.PilotId,
                context.Pilot.ShipId,
                ids,
                clock.GetUtcNow().UtcDateTime.ToFileTimeUtc()
            );
            foreach (var row in deployed)
            {
                InventoryChangesWire.NotifyItemChange(context, row.Change);
            }
            return new DeploymentReply(deployed);
        }
        catch (InvalidDataException error)
        {
            return new PilotCallResult.Failure(error.Message);
        }
    }

    private sealed record DeploymentReply(IReadOnlyList<MilitiaDeployment> Deployments) : BlueModel
    {
        public override object ToBlue() => Deployments.ToDictionary(row => row.ItemId, row => (object?)new BlueList<long>([row.ObjectId]));
    }
}
