using Eden.World.Catalog;

namespace Eden.World.Exploration;

internal static class ExplorationCatalogPreparation
{
    internal static void PrepareSignatures(CatalogDbContext catalog)
    {
        _ = CombatAnomalyCatalog.Read(catalog);
        _ = DedComplexCatalog.Read(catalog);
        _ = GhostSiteCatalog.Read(catalog);
        _ = RareExplorationCatalog.Read(catalog);
        _ = SleeperSiteCatalog.Exploration(catalog);
        _ = WormholeCatalog.Read(catalog);
    }

    internal static void Prepare(CatalogDbContext catalog)
    {
        PrepareSignatures(catalog);
        _ = HackingCatalog.Sites;
        _ = HackingCatalog.LootGroups(catalog);
        _ = WormholeEnvironmentStore.Environments(catalog);
        _ = AgencyDirectory.IceSystems(catalog);
        AgencyDirectory.PrepareBrowse(catalog);
        IncursionStore.PrepareCatalog(catalog);
        AbyssalLootCatalog.Prepare(catalog);
        ProvingCatalog.Prepare(catalog);
    }
}
