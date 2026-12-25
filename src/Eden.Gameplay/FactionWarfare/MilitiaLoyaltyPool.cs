namespace Eden.Gameplay.FactionWarfare;

public interface IMilitiaLoyaltyPool
{
    int ReadSystemLoyaltyPoints(int systemId);
    (int OldPoints, int NewPoints) DonateSystemLoyaltyPoints(long pilotId, int systemId, int points, int toIhub);
}
