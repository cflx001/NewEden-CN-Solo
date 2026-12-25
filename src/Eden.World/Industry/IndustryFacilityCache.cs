using Eden.Data.World.Structures;
using Eden.Gameplay.Industry;
using Eden.Gameplay.Structures;
using Eden.Infrastructure.Registration;
using Eden.World.Catalog;
using Eden.World.Storage;

namespace Eden.World.Industry;

/// <summary>
/// Caches pre-warmed industry facility data per solar system region.
///
/// Two layers are cached:
/// 1. Base facility data (station enumeration, catalog modifiers, reaction products) - changes infrequently.
/// 2. Priced facility data (economic indices, service access rates, online status) - changes when
///    economic indices are revised or structure services change state.
///
/// Pre-warming both layers at server startup avoids the per-request enumeration and
/// catalog/world lookup cost that freezes the client on the first industry tab open.
/// </summary>
[Injectable]
internal sealed class IndustryFacilityCache
{
    // regionId -> list of (station, modifiers, reactionProducts)
    private readonly Dictionary<
        int,
        IReadOnlyList<(IndustryStation Station, IReadOnlyList<IndustryFacilityModifier> Modifiers, IReadOnlyList<int>? ReactionProducts)>
    > _byRegion = new();

    // regionId -> facilityId -> priced IndustryFacility (base pricing, pilot-agnostic)
    private readonly Dictionary<int, Dictionary<long, IndustryFacility>> _pricedByRegion = new();

    public IReadOnlyList<(
        IndustryStation Station,
        IReadOnlyList<IndustryFacilityModifier> Modifiers,
        IReadOnlyList<int>? ReactionProducts
    )> Get(int regionId) => _byRegion.TryGetValue(regionId, out var list) ? list : [];

    public void Warm(
        int regionId,
        IReadOnlyList<(
            IndustryStation Station,
            IReadOnlyList<IndustryFacilityModifier> Modifiers,
            IReadOnlyList<int>? ReactionProducts
        )> facilities
    ) => _byRegion[regionId] = facilities;

    public IndustryFacility? GetPriced(int regionId, long facilityId) =>
        _pricedByRegion.TryGetValue(regionId, out var facilities) && facilities.TryGetValue(facilityId, out var facility) ? facility : null;

    public void WarmPriced(int regionId, IReadOnlyDictionary<long, IndustryFacility> facilities)
    {
        _pricedByRegion[regionId] = new Dictionary<long, IndustryFacility>(facilities);
    }

    public void InvalidatePriced(int regionId) => _pricedByRegion.Remove(regionId);

    public void InvalidateAllPriced()
    {
        _pricedByRegion.Clear();
    }
}
