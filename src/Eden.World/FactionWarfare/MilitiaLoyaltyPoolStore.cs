using Eden.Data.World.Characters;
using Eden.Data.World.Corporations;
using Eden.Data.World.FactionWarfare;
using Eden.Gameplay.FactionWarfare;
using Eden.Infrastructure.Registration;
using Eden.World.Runtime;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;

namespace Eden.World.FactionWarfare;

[Injectable(InjectionType.Singleton)]
internal sealed class MilitiaLoyaltyPoolStore(WorldDatabase database) : IMilitiaLoyaltyPool
{
    private const int MaxLoyaltyPointPool = 384;
    private const int MinLoyaltyPointDonation = 10;

    private LiveWorld Resident =>
        LiveWorld.Find(database.Path) ?? throw new InvalidDataException("Faction warfare loyalty pool requires the resident world.");

    public int ReadSystemLoyaltyPoints(int systemId) =>
        Resident.Economy.Inspect(world =>
        {
            var occupation = world.Set<SavedWarzoneOccupation>().Find(systemId);
            return occupation?.LoyaltyPoints ?? 0;
        });

    public (int OldPoints, int NewPoints) DonateSystemLoyaltyPoints(long pilotId, int systemId, int points, int toIhub)
    {
        if (points < MinLoyaltyPointDonation)
        {
            throw new InvalidDataException("Donation must be at least 10 loyalty points.");
        }
        if (toIhub < 0)
        {
            throw new InvalidDataException("Choose a valid amount to add to the infrastructure hub.");
        }

        using var world = Resident.Economy.Begin(new(systems: [systemId]));
        var pilot = RequirePilot(world, pilotId);
        var corporation =
            world.Set<SavedCorporation>().Find(pilot.CorporationId) ?? throw new InvalidDataException("Choose a pilot in a corporation.");

        var faction =
            MilitiaEnlistmentStore.Effective(world, pilot) ?? throw new InvalidDataException("The pilot is not enlisted in a militia.");
        var issuer = MilitiaRules.Corporation(faction);

        var balance =
            world.Set<SavedCorporationLoyaltyBalance>().Find(corporation.Id, issuer)
            ?? throw new InvalidDataException("The corporation has no loyalty balance with this militia.");
        if (balance.Points < points)
        {
            throw new InvalidDataException("The corporation does not have that many loyalty points.");
        }

        var occupation =
            world.Set<SavedWarzoneOccupation>().Find(systemId) ?? world.Add(new SavedWarzoneOccupation { SystemId = systemId }).Entity;

        var oldPoints = occupation.LoyaltyPoints;
        var newPoints = checked(oldPoints + toIhub);
        if (newPoints > MaxLoyaltyPointPool)
        {
            throw new InvalidDataException("The infrastructure hub pool cannot take that many points.");
        }

        balance.Points = checked(balance.Points - points);
        occupation.LoyaltyPoints = newPoints;
        world.Commit();

        return (oldPoints, newPoints);
    }

    private static Pilot RequirePilot(WorldAction world, long pilotId) =>
        world.Pilots.Find(pilotId) is { } pilot && world.Set<SavedCharacterDeletion>().Find(pilotId)?.DeletedAt is null
            ? pilot
            : throw new InvalidDataException("Choose a pilot.");
}
