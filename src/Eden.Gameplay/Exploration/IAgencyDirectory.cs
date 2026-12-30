namespace Eden.Gameplay.Exploration;

public sealed record AgencySystemCount(int SystemId, int Count);

public sealed record AgencyIceDirectory(IReadOnlyList<AnomalySystemSites> Known, IReadOnlyList<AgencySystemCount> Available);

public sealed record AgencyOreDirectory(IReadOnlyList<AnomalySystemSites> Known, IReadOnlyList<AgencySystemCount> Available);

public enum AgencyPage
{
    Combat,
    Ore,
    Signatures,
}

// Display metadata only. A preview is not an item, a scan result or a warp destination.
public sealed record AgencyListing(
    int SystemId,
    int Slot,
    int DungeonId,
    int NameId,
    int Difficulty,
    int FactionId,
    int Strength,
    int? WormholeTypeId = null
);

public interface IAgencyDirectory
{
    IReadOnlyList<AgencyListing> Browse(AgencyPage page, long now);
    AgencyIceDirectory Ice(long now);
    AgencyOreDirectory Ore(long now);
    IReadOnlyList<AgencySystemCount> OreInRange(int systemId, long now);
    IReadOnlyList<AgencySystemCount> Bulwark(long now);
    IReadOnlyList<AgencySystemCount> Signatures(long now);
}
