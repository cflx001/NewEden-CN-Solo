using Eden.Data.Catalog.Exploration;
using Eden.Data.World.Exploration;
using Eden.Data.World.Mining;
using Eden.Gameplay.Combat;
using Eden.Gameplay.Exploration;
using Eden.Gameplay.Flight;
using Eden.Gameplay.Mining;
using Eden.World.Catalog;
using Eden.World.Combat.Npcs;
using Eden.World.Mining;
using Eden.World.Runtime;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;

namespace Eden.World.Exploration;

internal sealed partial class AgencyDirectory
{
    // Partition synthetic slots by family. These values never leave the Agency as scanner IDs.
    private const int ExplorationBase = 100000;
    private const int MiningBase = 200000;
    private const int EntranceBase = 300000;
    private const int ExitBase = 400000;

    private static AgencyListing Connection(int system, int slot, int type) =>
        new(system, slot, 0, 0, 1, 0, WormholeRules.StrengthAttribute, type);

    private static AgencyListing Complex(int system, DedComplex complex) =>
        new(
            system,
            DedComplexRules.SiteSlot,
            complex.Binding.DungeonId,
            complex.NameId,
            complex.Difficulty,
            complex.FactionId,
            CombatAnomalyRules.CombatStrengthAttribute
        );

    private static readonly CatalogDefinition<AgencyListing[]> s_combat = new(
        "agency-preview-combat",
        (c, _) => Templates(c, AgencyPage.Combat, false)
    );
    private static readonly CatalogDefinition<AgencyListing[]> s_major = new(
        "agency-preview-major",
        (c, _) => Templates(c, AgencyPage.Combat, true)
    );
    private static readonly CatalogDefinition<AgencyListing[]> s_ore = new(
        "agency-preview-ore",
        (c, _) => Templates(c, AgencyPage.Ore, false)
    );
    private static readonly CatalogDefinition<AgencyListing[]> s_signals = new(
        "agency-preview-signals",
        (c, _) => Templates(c, AgencyPage.Signatures, false)
    );

    private static int ExplorationSlot(int kind, int slot) => ExplorationBase + slot * 4 + kind;

    private static int Strength(ExplorationKind kind) =>
        kind == ExplorationKind.Relic ? HackingRules.RelicStrengthAttribute : HackingRules.DataStrengthAttribute;

    private sealed record Geography(int Id, int Wormhole, double? Security);

    private static readonly CatalogDefinition<Dictionary<int, Geography>> s_geography = new(
        "agency-geography",
        (catalog, _) =>
            catalog
                .Database.SqlQuery<Geography>(
                    $"""
                    SELECT CAST(Key AS INTEGER) AS Id, COALESCE(json_extract(Data,'$.wormholeClassID'),0) AS Wormhole,
                           json_extract(Data,'$.securityStatus') AS Security
                    FROM SourceRecord WHERE Dataset={CatalogData.Client.Systems.Name}
                    """
                )
                .ToDictionary(g => g.Id)
    );

    // Catalog work belongs to the startup phase. A selected pilot runs under GameplaySqlGuard.
    // Both combat views are needed because the major-threat setting can change without a restart.
    internal static void PrepareBrowse(CatalogDbContext catalog)
    {
        _ = catalog.GlobalDefinition(s_combat);
        _ = catalog.GlobalDefinition(s_major);
        _ = catalog.GlobalDefinition(s_ore);
        _ = catalog.GlobalDefinition(s_signals);
    }

    private static AgencyListing[] Templates(CatalogDbContext catalog, AgencyPage page, bool major)
    {
        List<AgencyListing> rows = [];
        var geography = catalog.GlobalDefinition(s_geography);
        Dictionary<int, bool> validation = [];
        Dictionary<(NpcPirateFaction?, int, int, ExplorationKind), ExplorationDefinition[]> exploration = [];
        Dictionary<(NpcPirateFaction?, int, double), CombatAnomalyDefinition[]> battles = [];
        var definitions = page == AgencyPage.Ore ? [] : CombatAnomalyCatalog.Read(catalog);
        bool signature = page == AgencyPage.Signatures;
        var complexes = signature ? DedComplexCatalog.Read(catalog) : [];
        if (signature)
        {
            foreach (var slot in WormholeCatalog.Read(catalog).Slots.Values.SelectMany(s => s))
            {
                rows.Add(Connection(slot.Source, EntranceBase + (int)(slot.Id % 10), slot.Type));
            }
        }
        foreach (int id in catalog.FirstCelestialPositions().Keys.Order())
        {
            if (catalog.FindSystem(id) is not { } system)
            {
                continue;
            }
            bool wormhole = WormholeRules.IsWormholeSystem(id);
            var geo = geography.GetValueOrDefault(id);
            int wormholeClass = wormhole ? geo?.Wormhole ?? 0 : 0;
            if (page is AgencyPage.Ore or AgencyPage.Signatures)
            {
                var family = signature ? MiningFamily.Gas : MiningFamily.Ore;
                foreach (
                    var slot in MiningSiteCatalog
                        .Eligible(catalog, id, wormholeClass, family, validation)
                        .GroupBy(s => MiningSiteCatalog.SlotDungeon(s.DungeonId))
                )
                {
                    var rock = slot.ElementAt(id % slot.Count());
                    rows.Add(
                        new(
                            id,
                            MiningBase + slot.Key,
                            rock.DungeonId,
                            rock.NameId,
                            rock.Difficulty,
                            0,
                            signature ? MiningSiteRules.GasStrengthAttribute : MiningSiteRules.OreStrengthAttribute
                        )
                    );
                }
            }
            var faction = NpcRegions.Pirates(system.RegionId);
            if (signature && !wormhole && geo?.Security is double status)
            {
                var candidates = complexes
                    .Where(d =>
                        (d.Binding.SecurityBands & DedComplexRules.SecurityBand(status)) != 0
                        && (d.FactionId == (int?)faction || d.FactionId == (int)NpcPirateFaction.RogueDrones)
                    )
                    .ToArray();
                if (candidates.Length != 0)
                {
                    rows.Add(Complex(id, candidates[NpcSpawnRules.Seed(id, DedComplexRules.SiteSlot) % candidates.Length]));
                }
            }
            if (page == AgencyPage.Ore || !wormhole && faction is null)
            {
                continue;
            }
            var classes = SleeperRules.SiteClasses(wormholeClass);
            double security = geo?.Security ?? 0.7;
            if (!wormhole || classes is not null)
            {
                var region = (faction, wormholeClass, signature ? 0 : security);
                if (!battles.TryGetValue(region, out var eligible))
                {
                    eligible = CombatAnomalyStore.Eligible(definitions, classes, signature, faction, major, security);
                    battles.Add(region, eligible);
                }
                int count = Math.Min(
                    eligible.Length,
                    signature ? ProbeScanRules.SignaturesPerSystem : AnomalyEncounterRules.SitesPerSystem
                );
                for (int slot = 0; slot < count; slot++)
                {
                    var def = eligible[NpcSpawnRules.Seed(id, slot, 0) % eligible.Length];
                    rows.Add(
                        new(
                            id,
                            slot,
                            def.DungeonId,
                            def.NameId,
                            def.Difficulty,
                            (int)def.Faction,
                            CombatAnomalyRules.CombatStrengthAttribute
                        )
                    );
                }
            }
            if (!signature)
            {
                continue;
            }
            int band =
                security >= 0.45 ? 0
                : security > 0 ? 1
                : 2;
            var sleepers = classes is { } buckets
                ? SleeperSiteCatalog.Exploration(catalog).Where(s => buckets.Contains(s.WormholeClass)).ToArray()
                : [];
            foreach (var kind in Enum.GetValues<ExplorationKind>())
            {
                var key = (faction, wormholeClass, band, kind);
                if (!exploration.TryGetValue(key, out var sites))
                {
                    sites = PirateExplorationStore.Eligible(catalog, kind, wormhole, sleepers, faction, band);
                    exploration.Add(key, sites);
                }
                if (sites.Length > 0)
                {
                    var site = sites[id % sites.Length];
                    rows.Add(
                        new(id, ExplorationSlot((int)kind, 0), site.DungeonId, site.NameId, site.Difficulty, site.FactionId, Strength(kind))
                    );
                }
            }
        }
        return rows.ToArray();
    }

    public IReadOnlyList<AgencyListing> Browse(AgencyPage page, long now)
    {
        using CatalogDbContext catalog = new(database.CatalogPath);
        var previews = catalog.GlobalDefinition(
            page switch
            {
                AgencyPage.Ore => s_ore,
                AgencyPage.Signatures => s_signals,
                _ => database.Settings.NpcPopulation.MajorThreatAnomalies ? s_major : s_combat,
            }
        );
        bool pirates = database.Settings.NpcPopulation.Pirates;
        var rows = previews.Where(r => pirates || r.Slot >= MiningBase).ToDictionary(r => (r.SystemId, r.Slot));
        bool signatures = page == AgencyPage.Signatures;
        return LiveWorld.Execute(
            database.Path,
            () =>
                WorldActionScope.Inspect(
                    database,
                    world =>
                    {
                        if (page != AgencyPage.Ore && pirates)
                        {
                            var defs = CombatAnomalyCatalog.Read(catalog).ToDictionary(d => d.DungeonId);
                            var complexes = signatures ? DedComplexCatalog.Read(catalog) : [];
                            foreach (
                                var group in world
                                    .Filter<WorldCombatAnomaly>(s =>
                                        s.IsSignature == signatures
                                        && s.IncursionTaleId == null
                                        && s.Slot != SleeperRules.GuardedSiteSlot
                                        && s.Slot != DedComplexRules.EscalationSlot
                                        && (s.Slot < (int)AgencyActivitySlot.Homefront || s.Slot > (int)AgencyActivitySlot.DrifterHive)
                                    )
                                    .AsEnumerable()
                                    .GroupBy(s => (s.SystemId, s.Slot))
                            )
                            {
                                var site = group.MaxBy(s => s.Id)!;
                                if (site.CompletedAt is not null)
                                {
                                    if (site.ReplaceAt is null || site.ReplaceAt > now)
                                    {
                                        rows.Remove(group.Key);
                                    }
                                }
                                else if (
                                    signatures
                                    && site.Slot == DedComplexRules.SiteSlot
                                    && complexes.FirstOrDefault(c => c.Binding.DungeonId == site.DungeonId) is { } complex
                                )
                                {
                                    rows[group.Key] = Complex(site.SystemId, complex);
                                }
                                else if (defs.TryGetValue(site.DungeonId, out var d))
                                {
                                    rows[group.Key] = new(
                                        site.SystemId,
                                        site.Slot,
                                        d.DungeonId,
                                        d.NameId,
                                        d.Difficulty,
                                        (int)d.Faction,
                                        CombatAnomalyRules.CombatStrengthAttribute
                                    );
                                }
                            }
                        }
                        if (signatures)
                        {
                            // Entrances occupy their catalog slots. Only publish a reverse contact after discovery.
                            foreach (var link in world.Filter<SavedWormholeConnection>(_ => true))
                            {
                                var key = (link.SourceSystem, EntranceBase + (int)(link.Id % 10));
                                var replace = link.ReplaceAt;
                                if (replace == 0 && link.ExpiresAt != 0 && link.ExpiresAt <= now)
                                {
                                    replace = link.ExpiresAt + WormholeRules.ReplacementSeconds * TimeSpan.TicksPerSecond;
                                }
                                if (replace != 0)
                                {
                                    if (replace > now)
                                    {
                                        rows.Remove(key);
                                    }
                                    continue;
                                }
                                if (link.ActivatedAt != 0)
                                {
                                    rows[key] = Connection(key.SourceSystem, key.Item2, link.TypeId);
                                }
                                if (link.ExitVisible)
                                {
                                    int slot = checked(ExitBase + (int)link.Id);
                                    rows[(link.DestinationSystem, slot)] = Connection(link.DestinationSystem, slot, WormholeRules.ExitType);
                                }
                            }
                        }
                        if (signatures && pirates)
                        {
                            foreach (
                                var group in world
                                    .Filter<SavedExplorationSite>(_ => true)
                                    .AsEnumerable()
                                    .GroupBy(s => (s.SystemId, Slot: ExplorationSlot(s.Kind, s.SovereigntySlot)))
                            )
                            {
                                var site = group.MaxBy(s => s.Id)!;
                                if (site.ReplaceAt is not null || site.ExpiresAt <= now)
                                {
                                    if (site.ReplaceAt is null || site.ReplaceAt > now)
                                    {
                                        rows.Remove(group.Key);
                                    }
                                    continue;
                                }
                                var d = PirateExplorationStore.Definition(catalog, site);
                                rows[group.Key] = new(
                                    site.SystemId,
                                    group.Key.Slot,
                                    d.DungeonId,
                                    d.NameId,
                                    d.Difficulty,
                                    d.FactionId,
                                    Strength(d.Kind)
                                );
                            }
                        }
                        if (page != AgencyPage.Combat)
                        {
                            var family = signatures ? MiningFamily.Gas : MiningFamily.Ore;
                            foreach (
                                var group in world
                                    .Filter<SavedMiningSite>(s => s.Family == family)
                                    .AsEnumerable()
                                    .Where(s => MiningSiteCatalog.Find(s.DungeonId) != null)
                                    .GroupBy(s => (s.SystemId, Slot: MiningBase + MiningSiteCatalog.SlotDungeon(s.DungeonId)))
                            )
                            {
                                var site = group.MaxBy(s => s.Id)!;
                                if (site.ReplaceAt is not null || site.ExpiresAt <= now)
                                {
                                    if ((site.ReplaceAt ?? site.ExpiresAt + MiningSiteRules.ReplacementDelay) > now)
                                    {
                                        rows.Remove(group.Key);
                                    }
                                    continue;
                                }
                                var d = MiningSiteCatalog.Find(site.DungeonId)!;
                                rows[group.Key] = new(
                                    site.SystemId,
                                    group.Key.Slot,
                                    d.DungeonId,
                                    d.NameId,
                                    d.Difficulty,
                                    0,
                                    signatures ? MiningSiteRules.GasStrengthAttribute : MiningSiteRules.OreStrengthAttribute
                                );
                            }
                        }
                        return (IReadOnlyList<AgencyListing>)rows.Values.OrderBy(s => s.SystemId).ThenBy(s => s.Slot).ToArray();
                    }
                ),
            nameof(Browse)
        );
    }
}
