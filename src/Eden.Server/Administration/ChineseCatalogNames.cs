using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Eden.Data.Catalog;
using Eden.Gameplay.Inventory;
using Eden.World.Catalog;

namespace Eden.Server.Administration;

internal sealed record MarketGroupInfo(int Id, int? ParentId, string Name, bool HasTypes, ImmutableArray<int> ChildIds);

internal sealed record DogmaAttributeMeta(
    int Id,
    string ChineseName,
    string EnglishName,
    bool HighIsGood,
    int? UnitId,
    bool Published,
    int? CategoryId
);

internal sealed partial class ChineseCatalogNames(CatalogProvider catalog)
{
    private const string PickleKey = "res:/localizationfsd/localization_fsd_zh.pickle,";

    private sealed record Snapshot(
        bool Loaded,
        int TotalMessages,
        string? LoadError,
        FrozenDictionary<int, string> Items,
        FrozenDictionary<int, bool> Published,
        FrozenDictionary<int, int> ItemMarketGroups,
        FrozenDictionary<int, int> ItemMetaGroups,
        FrozenDictionary<int, string> ItemDescriptions,
        FrozenDictionary<int, string> Regions,
        FrozenDictionary<int, string> Corporations,
        FrozenSet<int> LpCorporations,
        FrozenDictionary<int, string> Categories,
        FrozenDictionary<int, string> Groups,
        FrozenDictionary<int, string> MetaGroups,
        FrozenDictionary<int, MarketGroupInfo> MarketGroups,
        ImmutableArray<int> RootMarketGroups,
        FrozenDictionary<int, string> MarketPaths,
        FrozenDictionary<int, FrozenSet<int>> MarketSubtrees,
        FrozenDictionary<int, int> MarketCountsPublished,
        FrozenDictionary<int, int> MarketCountsAll,
        FrozenDictionary<int, DogmaAttributeMeta> DogmaAttributes
    );

    private readonly object _sync = new();
    private Snapshot? _snapshot;

    private Snapshot GetSnapshot()
    {
        var current = Volatile.Read(ref _snapshot);
        if (current is not null)
        {
            return current;
        }
        lock (_sync)
        {
            if (_snapshot is null)
            {
                _snapshot = Load(catalog);
            }
            return _snapshot;
        }
    }

    internal void WarmUp() => _ = GetSnapshot();

    internal void ReloadIfFailed()
    {
        lock (_sync)
        {
            if (_snapshot is { Loaded: false })
            {
                _snapshot = null;
            }
        }
    }

    internal bool Loaded => GetSnapshot().Loaded;
    internal int TotalMessages => GetSnapshot().TotalMessages;
    internal string? LoadError => GetSnapshot().LoadError;

    internal string? ItemName(int typeId) => GetSnapshot().Items.GetValueOrDefault(typeId);

    internal bool IsPublished(int typeId) => GetSnapshot().Published.GetValueOrDefault(typeId, true);

    internal int? ItemMarketGroup(int typeId) =>
        GetSnapshot().ItemMarketGroups.TryGetValue(typeId, out int mg) ? mg : null;

    internal int? ItemMetaGroup(int typeId) =>
        GetSnapshot().ItemMetaGroups.TryGetValue(typeId, out int meta) ? meta : null;

    internal string? ItemDescription(int typeId) => GetSnapshot().ItemDescriptions.GetValueOrDefault(typeId);

    internal string? RegionName(int regionId) => GetSnapshot().Regions.GetValueOrDefault(regionId);

    internal string? CorpName(int corpId) => GetSnapshot().Corporations.GetValueOrDefault(corpId);

    internal bool HasLpStore(int corpId) => GetSnapshot().LpCorporations.Contains(corpId);

    internal string? CategoryName(int categoryId) => GetSnapshot().Categories.GetValueOrDefault(categoryId);

    internal string? GroupName(int groupId) => GetSnapshot().Groups.GetValueOrDefault(groupId);

    internal string? MetaGroupName(int metaGroupId) => GetSnapshot().MetaGroups.GetValueOrDefault(metaGroupId);

    internal IReadOnlyList<(int Id, string Name)> AllMetaGroups() =>
        GetSnapshot().MetaGroups.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value)).ToArray();

    internal MarketGroupInfo? MarketGroup(int id) => GetSnapshot().MarketGroups.GetValueOrDefault(id);

    internal IReadOnlyList<MarketGroupInfo> ChildMarketGroups(int? parentId)
    {
        var snap = GetSnapshot();
        IEnumerable<int> ids = parentId is int pid
            ? (snap.MarketGroups.TryGetValue(pid, out var parent) ? parent.ChildIds : [])
            : snap.RootMarketGroups;
        return ids.Select(id => snap.MarketGroups.GetValueOrDefault(id)).Where(info => info is not null).ToArray()!;
    }

    internal IReadOnlyList<MarketGroupInfo> MarketBreadcrumb(int? marketGroupId)
    {
        if (marketGroupId is not int id)
        {
            return [];
        }
        var snap = GetSnapshot();
        List<MarketGroupInfo> chain = [];
        HashSet<int> visited = [];
        int? cur = id;
        while (cur is int cid && visited.Add(cid) && snap.MarketGroups.TryGetValue(cid, out var info))
        {
            chain.Add(info);
            cur = info.ParentId;
        }
        chain.Reverse();
        return chain;
    }

    internal string MarketPath(int? marketGroupId) =>
        marketGroupId is int id ? GetSnapshot().MarketPaths.GetValueOrDefault(id, "") : "";

    internal IReadOnlySet<int> MarketSubtree(int marketGroupId) =>
        GetSnapshot().MarketSubtrees.GetValueOrDefault(marketGroupId) ?? FrozenSet<int>.Empty;

    internal int MarketSubtreeItemCount(int marketGroupId, bool includeUnpublished)
    {
        var snap = GetSnapshot();
        var table = includeUnpublished ? snap.MarketCountsAll : snap.MarketCountsPublished;
        return table.GetValueOrDefault(marketGroupId);
    }

    internal DogmaAttributeMeta? DogmaAttribute(int attrId) =>
        GetSnapshot().DogmaAttributes.GetValueOrDefault(attrId);

    internal IReadOnlyList<DogmaAttributeMeta> SearchDogmaAttributes(string? query, int limit = 30)
    {
        var attrs = GetSnapshot().DogmaAttributes.Values;
        string q = (query ?? "").Trim();
        if (q.Length == 0)
        {
            return attrs.OrderBy(a => a.Id).Take(limit).ToArray();
        }
        int? exactId = int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedId) ? parsedId : null;
        string[] tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return attrs
            .Where(a =>
                exactId == a.Id
                || tokens.All(t =>
                    a.ChineseName.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || a.EnglishName.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || a.Id.ToString(CultureInfo.InvariantCulture).Contains(t, StringComparison.Ordinal)
                )
            )
            .OrderBy(a => exactId == a.Id ? 0 : a.Published ? 1 : 2)
            .ThenBy(a => a.ChineseName.Length > 0 ? 0 : 1)
            .ThenBy(a => a.Id)
            .Take(limit)
            .ToArray();
    }

    private static readonly FrozenDictionary<string, string[]> s_aliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        // Ships: faction / pirate / iconic CN vs international names & nicknames
        ["毒蜥"] = ["Gila", "吉拉"],
        ["吉拉"] = ["Gila"],
        ["响尾蛇"] = ["Rattlesnake", "响尾蛇"],
        ["噩梦"] = ["Nightmare"],
        ["恶梦"] = ["Nightmare"],
        ["小马"] = ["Machariel", "马克瑞"],
        ["马克瑞"] = ["Machariel"],
        ["大鱼"] = ["Rorqual", "长须鲸"],
        ["长须鲸"] = ["Rorqual"],
        ["海乌鸦"] = ["Raven Navy Issue"],
        ["海狂怒"] = ["Vexor Navy Issue"],
        ["海暴风"] = ["Tempest Fleet Issue"],
        ["海台风"] = ["Typhoon Fleet Issue"],
        ["海狞獾"] = ["Caracal Navy Issue"],
        ["海幼龙"] = ["Drake Navy Issue"],
        ["海多米"] = ["Dominix Navy Issue"],
        ["海先驱"] = ["Harbinger Navy Issue"],
        ["海布鲁"] = ["Brutix Navy Issue"],
        ["海飓风"] = ["Hurricane Fleet Issue"],
        ["海猛鲑"] = ["Ferox Navy Issue"],
        ["海末日"] = ["Armageddon Navy Issue"],
        ["海灾难"] = ["Apocalypse Navy Issue"],
        ["海万王"] = ["Megathron Navy Issue"],
        ["狂怒"] = ["Vexor"],
        ["伊什塔"] = ["Ishtar"],
        ["多米"] = ["Dominix"],
        ["魔像"] = ["Golem"],
        ["帕拉丁"] = ["Paladin"],
        ["圣骑士"] = ["Paladin"],
        ["瓦尔戈"] = ["Vargur"],
        ["瓦格"] = ["Vargur"],
        ["克洛诺斯"] = ["Kronos"],
        ["阿斯特罗"] = ["Astero"],
        ["白星"] = ["Astero"],
        ["斯特修斯"] = ["Stratios"],
        ["白巡"] = ["Stratios"],
        ["涅斯托"] = ["Nestor"],
        ["白战列"] = ["Nestor"],
        ["塞纳波"] = ["Cynabal"],
        ["德拉米尔"] = ["Dramiel"],
        ["幽灵"] = ["Phantasm"],
        ["幻影"] = ["Phantasm"],
        ["巴盖斯特"] = ["Barghest"],
        ["奥苏斯"] = ["Orthrus"],
        ["加姆尔"] = ["Garmur"],
        ["巴尔戈"] = ["Bhaalgorn"],
        ["阿什姆"] = ["Ashimmu"],
        ["克鲁尔"] = ["Cruor"],
        ["蚯蚓"] = ["Worm"],
        ["虫子"] = ["Worm"],
        ["幼龙"] = ["Drake"],
        ["狞獾"] = ["Caracal"],
        ["渡鸦"] = ["Raven"],
        ["乌鸦"] = ["Raven"],
        ["台风"] = ["Typhoon"],
        ["暴风"] = ["Tempest"],
        ["灾难"] = ["Apocalypse"],
        ["末日"] = ["Armageddon"],
        ["地狱天使"] = ["Abaddon"],
        ["万王"] = ["Megathron"],
        ["亥伯龙"] = ["Hyperion"],
        ["鹏鲲"] = ["Tengu"],
        ["鹏"] = ["Tengu"],
        ["洛基"] = ["Loki"],
        ["圣卒"] = ["Legion"],
        ["海神"] = ["Proteus"],
        ["回旋"] = ["Retriever"],
        ["猎获"] = ["Covetor"],
        ["麦基诺"] = ["Mackinaw"],
        ["霍克"] = ["Hulk"],
        ["轻舟"] = ["Skiff"],
        ["冲锋"] = ["Venture"],
        ["虎鲸"] = ["Orca"],
        ["小鱼"] = ["Porpoise"],
        ["阿凡达"] = ["Avatar"],
        ["神使"] = ["Avatar"],
        ["俄洛巴斯"] = ["Erebus"],
        ["利维坦"] = ["Leviathan"],
        ["诸神黄昏"] = ["Ragnarok"],
        ["尼克斯"] = ["Nyx"],
        ["冥府"] = ["Hel"],
        ["赫尔"] = ["Hel"],
        ["飞龙"] = ["Wyvern"],
        ["万古"] = ["Aeon"],
        ["亡灵"] = ["Revenant"],
        ["小强"] = ["Cockroach"],
        ["蟑螂"] = ["Cockroach"],
        ["北极星"] = ["Polaris"],
        ["元帅"] = ["Marshal"],
        ["执法者"] = ["Enforcer"],
        ["安抚者"] = ["Pacifier"],
        ["勒沙克"] = ["Leshak"],
        ["维德马克"] = ["Vedmak"],
        ["德雷卡瓦克"] = ["Drekavac"],
        ["基基莫拉"] = ["Kikimora"],
        ["伊奇"] = ["Ikitursa"],
        ["泰坦"] = ["Titan"],
        ["无畏"] = ["Dreadnought"],
        ["航母"] = ["Carrier"],
        ["大航"] = ["Supercarrier"],
        ["劫掠"] = ["Marauder"],
        // Modules, weapons, drones & common slang
        ["微曲"] = ["Microwarpdrive"],
        ["加力"] = ["Afterburner"],
        ["跳刀"] = ["Micro Jump Drive"],
        ["损控"] = ["Damage Control"],
        ["全抗"] = ["Multispectrum"],
        ["红甲"] = ["Reactive Armor Hardener"],
        ["黄甲"] = ["Multispectrum Coating", "Energized", "Armor Hardener"],
        ["修盾"] = ["Shield Booster"],
        ["盾修"] = ["Shield Booster"],
        ["修甲"] = ["Armor Repairer"],
        ["甲修"] = ["Armor Repairer"],
        ["注电"] = ["Capacitor Booster"],
        ["电回"] = ["Cap Recharger"],
        ["回电"] = ["Cap Recharger"],
        ["电池"] = ["Cap Battery"],
        ["反跳"] = ["Warp Scrambler", "Warp Disruptor"],
        ["长反"] = ["Warp Disruptor"],
        ["短反"] = ["Warp Scrambler"],
        ["网子"] = ["Stasis Webifier"],
        ["隐身"] = ["Cloaking"],
        ["隐形"] = ["Cloaking"],
        ["重导"] = ["Heavy Missile"],
        ["轻导"] = ["Light Missile"],
        ["迅轻"] = ["Rapid Light"],
        ["迅重"] = ["Rapid Heavy"],
        ["巡航"] = ["Cruise Missile"],
        ["鱼雷"] = ["Torpedo"],
        ["岗哨"] = ["Sentry"],
        ["无增"] = ["Drone Damage Amplifier"],
        ["弹道"] = ["Ballistic Control"],
        ["散热"] = ["Heat Sink"],
        ["磁稳"] = ["Magnetic Field Stabilizer"],
        ["回转"] = ["Gyrostabilizer"],
        ["条采"] = ["Strip Miner"],
        ["冰采"] = ["Ice Harvester"],
        ["气采"] = ["Gas Cloud"],
        ["脑插"] = ["Implant"],
        ["涂装"] = ["SKIN"],
        ["稳跃"] = ["Warp Core Stabilizer"],
        ["惯性"] = ["Inertial Stabilizers"],
        ["纳米"] = ["Nanofiber"],
        ["牵引"] = ["Tractor Beam"],
        ["打捞"] = ["Salvager"],
        ["探针"] = ["Probe"],
        ["数据破译"] = ["Data Analyzer"],
        ["数据破解"] = ["Data Analyzer"],
        ["遗迹破译"] = ["Relic Analyzer"],
        ["遗迹破解"] = ["Relic Analyzer"],
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    internal static string[] ExpandAliases(string token)
    {
        List<string> terms = [token];
        if (s_aliases.TryGetValue(token, out var exact))
        {
            terms.AddRange(exact);
            return terms.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        foreach (var (alias, targets) in s_aliases)
        {
            if (alias.Length >= 2 && token.Contains(alias, StringComparison.OrdinalIgnoreCase))
            {
                terms.AddRange(targets);
            }
        }
        return terms.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static Snapshot Load(CatalogProvider catalog)
    {
        try
        {
            using CatalogDbContext db = new(catalog.Identity.Path);
            Dictionary<int, long> typeNameIds = [];
            Dictionary<int, long> typeDescIds = [];
            Dictionary<int, bool> published = [];
            Dictionary<int, int> itemMarketGroups = [];
            Dictionary<int, int> itemMetaGroups = [];
            Dictionary<int, long> regionNameIds = [];
            Dictionary<int, long> corpNameIds = [];
            HashSet<int> lpCorps = [];
            Dictionary<int, long> categoryNameIds = [];
            Dictionary<int, long> groupNameIds = [];
            Dictionary<int, long> metaGroupNameIds = [];
            Dictionary<int, (int? ParentId, long? NameId, bool HasTypes)> rawMarketGroups = [];
            HashSet<int> needed = [];

            foreach (var row in db.Records(CatalogData.Client.Types))
            {
                if (row.Key is > 0 and <= int.MaxValue)
                {
                    int id = (int)row.Key;
                    published[id] = row.Value.Published == 1;
                    if (row.Value.MarketGroupID is > 0 and <= int.MaxValue)
                    {
                        itemMarketGroups[id] = (int)row.Value.MarketGroupID.Value;
                    }
                    if (row.Value.MetaGroupID is > 0 and <= int.MaxValue)
                    {
                        itemMetaGroups[id] = (int)row.Value.MetaGroupID.Value;
                    }
                    if (row.Value.TypeNameID is > 0 and <= int.MaxValue)
                    {
                        typeNameIds[id] = row.Value.TypeNameID.Value;
                        needed.Add((int)row.Value.TypeNameID.Value);
                    }
                    if (row.Value.DescriptionID is > 0 and <= int.MaxValue)
                    {
                        typeDescIds[id] = row.Value.DescriptionID.Value;
                        needed.Add((int)row.Value.DescriptionID.Value);
                    }
                }
            }
            foreach (var row in db.Records(CatalogData.Client.Regions))
            {
                if (row.Key is > 0 and <= int.MaxValue && row.Value.NameID is > 0 and <= int.MaxValue)
                {
                    regionNameIds[(int)row.Key] = row.Value.NameID.Value;
                    needed.Add((int)row.Value.NameID.Value);
                }
            }
            foreach (var row in db.Records(CatalogData.Client.Npccorporations))
            {
                if (row.Key is > 0 and <= int.MaxValue)
                {
                    int id = (int)row.Key;
                    if (row.Value.LpOfferTables is { Length: > 0 })
                    {
                        lpCorps.Add(id);
                    }
                    if (row.Value.NameID is > 0 and <= int.MaxValue)
                    {
                        corpNameIds[id] = row.Value.NameID.Value;
                        needed.Add((int)row.Value.NameID.Value);
                    }
                }
            }
            // Categories and metagroups are not part of the prepared runtime catalog,
            // so read them straight from SourceRecord (the same way PinFile does).
            foreach (var row in db.Set<SourceRecord>()
                .Where(record => record.Dataset == CatalogData.Client.Categories.Name)
                .AsEnumerable())
            {
                if (long.TryParse(row.Key, CultureInfo.InvariantCulture, out long key) && key is > 0 and <= int.MaxValue)
                {
                    ClientCategories value = row.Read<ClientCategories>();
                    if (value.CategoryNameID is > 0 and <= int.MaxValue)
                    {
                        categoryNameIds[(int)key] = value.CategoryNameID.Value;
                        needed.Add((int)value.CategoryNameID.Value);
                    }
                }
            }
            foreach (var row in db.Records(CatalogData.Client.Groups))
            {
                if (row.Key is > 0 and <= int.MaxValue && row.Value.GroupNameID is > 0 and <= int.MaxValue)
                {
                    groupNameIds[(int)row.Key] = row.Value.GroupNameID.Value;
                    needed.Add((int)row.Value.GroupNameID.Value);
                }
            }
            foreach (var row in db.Set<SourceRecord>()
                .Where(record => record.Dataset == CatalogData.Client.Metagroups.Name)
                .AsEnumerable())
            {
                if (long.TryParse(row.Key, CultureInfo.InvariantCulture, out long key) && key is > 0 and <= int.MaxValue)
                {
                    ClientMetagroups value = row.Read<ClientMetagroups>();
                    if (value.NameID is > 0 and <= int.MaxValue)
                    {
                        metaGroupNameIds[(int)key] = value.NameID.Value;
                        needed.Add((int)value.NameID.Value);
                    }
                }
            }
            foreach (var row in db.Records(CatalogData.Client.Marketgroups))
            {
                if (row.Key is > 0 and <= int.MaxValue)
                {
                    int id = (int)row.Key;
                    int? parentId = row.Value.ParentGroupID is > 0 and <= int.MaxValue ? (int)row.Value.ParentGroupID.Value : null;
                    long? nameId = row.Value.NameID is > 0 and <= int.MaxValue ? row.Value.NameID.Value : null;
                    if (nameId is long nid)
                    {
                        needed.Add((int)nid);
                    }
                    rawMarketGroups[id] = (parentId, nameId, row.Value.HasTypes == 1);
                }
            }

            Dictionary<int, (string EnglishName, long? DisplayNameId, long? TooltipTitleId, bool HighIsGood, int? UnitId, bool Published, int? CategoryId)> rawDogmaAttrs = [];
            foreach (var row in db.Set<SourceRecord>()
                .Where(record => record.Dataset == CatalogData.Client.Dogmaattributes.Name)
                .AsEnumerable())
            {
                if (long.TryParse(row.Key, CultureInfo.InvariantCulture, out long key) && key is > 0 and <= int.MaxValue)
                {
                    ClientDogmaattributes value = row.Read<ClientDogmaattributes>();
                    long? dispId = value.DisplayNameID is > 0 and <= int.MaxValue ? value.DisplayNameID.Value : null;
                    long? tipId = value.TooltipTitleID is > 0 and <= int.MaxValue ? value.TooltipTitleID.Value : null;
                    if (dispId is long did)
                    {
                        needed.Add((int)did);
                    }
                    if (tipId is long tid)
                    {
                        needed.Add((int)tid);
                    }
                    rawDogmaAttrs[(int)key] = (
                        value.Name ?? $"Attribute {key}",
                        dispId,
                        tipId,
                        (value.HighIsGood ?? 1) != 0,
                        value.UnitID is > 0 and <= int.MaxValue ? (int)value.UnitID.Value : null,
                        (value.Published ?? 0) != 0,
                        value.CategoryID is > 0 and <= int.MaxValue ? (int)value.CategoryID.Value : null
                    );
                }
            }

            string? picklePath = FindPicklePath();
            Dictionary<int, string> messages = picklePath is not null ? ReadPickle(picklePath, needed) : [];

            Dictionary<int, DogmaAttributeMeta> dogmaAttrs = new(rawDogmaAttrs.Count);
            foreach (var (id, info) in rawDogmaAttrs)
            {
                string zh = info.DisplayNameId is long did && messages.TryGetValue((int)did, out string? text) && !string.IsNullOrWhiteSpace(text)
                    ? text.Trim()
                    : info.TooltipTitleId is long tid && messages.TryGetValue((int)tid, out string? tip) && !string.IsNullOrWhiteSpace(tip)
                        ? tip.Trim()
                        : "";
                dogmaAttrs[id] = new(id, zh, info.EnglishName, info.HighIsGood, info.UnitId, info.Published, info.CategoryId);
            }

            Dictionary<int, string> descriptions = new(typeDescIds.Count);
            foreach (var (typeId, descId) in typeDescIds)
            {
                if (messages.TryGetValue((int)descId, out string? rawDesc) && !string.IsNullOrWhiteSpace(rawDesc))
                {
                    string cleaned = CleanDescription(rawDesc);
                    if (cleaned.Length > 0)
                    {
                        descriptions[typeId] = cleaned;
                    }
                }
            }

            // Build market group tree
            Dictionary<int, string> mgNames = new(rawMarketGroups.Count);
            Dictionary<int, List<int>> childrenMap = [];
            List<int> roots = [];
            foreach (var (id, info) in rawMarketGroups)
            {
                string name = info.NameId is long nid && messages.TryGetValue((int)nid, out string? text) && !string.IsNullOrWhiteSpace(text)
                    ? text.Trim()
                    : $"市场分组 {id}";
                mgNames[id] = name;
                if (info.ParentId is int pid && rawMarketGroups.ContainsKey(pid))
                {
                    if (!childrenMap.TryGetValue(pid, out var list))
                    {
                        list = [];
                        childrenMap[pid] = list;
                    }
                    list.Add(id);
                }
                else
                {
                    roots.Add(id);
                }
            }

            // Preferred top-level ordering: ships, modules, ammo, drones, implants, skills, blueprints, structures first
            int RootRank(int id) => id switch
            {
                4 => 0,     // Ships
                9 => 1,     // Ship Equipment
                11 => 2,    // Ammunition & Charges
                157 => 3,   // Drones
                24 => 4,    // Implants & Boosters
                150 => 5,   // Skills
                2 => 6,     // Blueprints & Reactions
                477 => 7,   // Structures
                2202 => 8,  // Structure Equipment
                955 => 9,   // Ship & Module Modifications (Rigs)
                _ => 50,
            };

            Dictionary<int, MarketGroupInfo> marketGroups = new(rawMarketGroups.Count);
            foreach (var (id, info) in rawMarketGroups)
            {
                var childIds = childrenMap.TryGetValue(id, out var list)
                    ? list.OrderBy(c => mgNames[c], StringComparer.OrdinalIgnoreCase).ToImmutableArray()
                    : ImmutableArray<int>.Empty;
                marketGroups[id] = new(id, info.ParentId is int p && rawMarketGroups.ContainsKey(p) ? p : null, mgNames[id], info.HasTypes, childIds);
            }
            var rootArray = roots.OrderBy(RootRank).ThenBy(id => mgNames[id], StringComparer.OrdinalIgnoreCase).ToImmutableArray();

            // Precompute full paths and subtrees
            Dictionary<int, string> marketPaths = new(marketGroups.Count);
            foreach (var id in marketGroups.Keys)
            {
                List<string> parts = [];
                HashSet<int> visited = [];
                int? cur = id;
                while (cur is int cid && visited.Add(cid) && marketGroups.TryGetValue(cid, out var mg))
                {
                    parts.Add(mg.Name);
                    cur = mg.ParentId;
                }
                parts.Reverse();
                marketPaths[id] = string.Join(" / ", parts);
            }

            Dictionary<int, FrozenSet<int>> marketSubtrees = new(marketGroups.Count);
            FrozenSet<int> CollectSubtree(int id)
            {
                if (marketSubtrees.TryGetValue(id, out var cached))
                {
                    return cached;
                }
                HashSet<int> set = [id];
                if (marketGroups.TryGetValue(id, out var mg))
                {
                    foreach (int child in mg.ChildIds)
                    {
                        foreach (int desc in CollectSubtree(child))
                        {
                            set.Add(desc);
                        }
                    }
                }
                var frozen = set.ToFrozenSet();
                marketSubtrees[id] = frozen;
                return frozen;
            }
            foreach (int id in marketGroups.Keys)
            {
                _ = CollectSubtree(id);
            }

            Dictionary<int, int> directPublished = [];
            Dictionary<int, int> directAll = [];
            foreach (var item in catalog.Items.Values)
            {
                if (!itemMarketGroups.TryGetValue(item.Id, out int mg))
                {
                    continue;
                }
                directAll[mg] = directAll.GetValueOrDefault(mg) + 1;
                if (
                    published.GetValueOrDefault(item.Id, true)
                    && (
                        AdministrationOperations.CanSpawnPhysical((InventoryCategory)item.CategoryId, item.GroupId)
                        || ItemSpawnRules.AutomaticReward(item.Id)
                    )
                )
                {
                    directPublished[mg] = directPublished.GetValueOrDefault(mg) + 1;
                }
            }

            Dictionary<int, int> marketCountsPublished = new(marketSubtrees.Count);
            Dictionary<int, int> marketCountsAll = new(marketSubtrees.Count);
            foreach (var (id, subtree) in marketSubtrees)
            {
                int pubCount = 0;
                int allCount = 0;
                foreach (int mgId in subtree)
                {
                    pubCount += directPublished.GetValueOrDefault(mgId);
                    allCount += directAll.GetValueOrDefault(mgId);
                }
                marketCountsPublished[id] = pubCount;
                marketCountsAll[id] = allCount;
            }

            string? clientRoot = ResolveClientRoot();
            string? loadError = picklePath is null
                ? clientRoot is null
                    ? "未配置 EVE 客户端路径（请设置 EDEN_CLIENT_ROOT 环境变量，或在启动器 config.json 中配置 clientRoot）。"
                    : "未在已配置的 EVE 客户端目录中找到中文语言包索引或资源文件（tq/resfileindex.txt）。"
                : messages.Count == 0
                    ? "中文语言包已找到，但未解析出任何词条。"
                    : null;

            return new(
                loadError is null,
                messages.Count,
                loadError,
                Map(typeNameIds, messages),
                published.ToFrozenDictionary(),
                itemMarketGroups.ToFrozenDictionary(),
                itemMetaGroups.ToFrozenDictionary(),
                descriptions.ToFrozenDictionary(),
                Map(regionNameIds, messages),
                Map(corpNameIds, messages),
                lpCorps.ToFrozenSet(),
                Map(categoryNameIds, messages),
                Map(groupNameIds, messages),
                Map(metaGroupNameIds, messages),
                marketGroups.ToFrozenDictionary(),
                rootArray,
                marketPaths.ToFrozenDictionary(),
                marketSubtrees.ToFrozenDictionary(),
                marketCountsPublished.ToFrozenDictionary(),
                marketCountsAll.ToFrozenDictionary(),
                dogmaAttrs.ToFrozenDictionary()
            );
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[ChineseCatalogNames] {error}");
            return new(
                false,
                0,
                $"{error.GetType().Name}: {error.Message}",
                FrozenDictionary<int, string>.Empty,
                FrozenDictionary<int, bool>.Empty,
                FrozenDictionary<int, int>.Empty,
                FrozenDictionary<int, int>.Empty,
                FrozenDictionary<int, string>.Empty,
                FrozenDictionary<int, string>.Empty,
                FrozenDictionary<int, string>.Empty,
                FrozenSet<int>.Empty,
                FrozenDictionary<int, string>.Empty,
                FrozenDictionary<int, string>.Empty,
                FrozenDictionary<int, string>.Empty,
                FrozenDictionary<int, MarketGroupInfo>.Empty,
                ImmutableArray<int>.Empty,
                FrozenDictionary<int, string>.Empty,
                FrozenDictionary<int, FrozenSet<int>>.Empty,
                FrozenDictionary<int, int>.Empty,
                FrozenDictionary<int, int>.Empty,
                FrozenDictionary<int, DogmaAttributeMeta>.Empty
            );
        }
    }

    private static string CleanDescription(string raw)
    {
        string text = BrTagRegex().Replace(raw, "\n");
        text = HtmlTagRegex().Replace(text, "");
        text = text.Replace("&amp;", "&", StringComparison.Ordinal)
            .Replace("&lt;", "<", StringComparison.Ordinal)
            .Replace("&gt;", ">", StringComparison.Ordinal)
            .Replace("&quot;", "\"", StringComparison.Ordinal)
            .Replace("&#39;", "'", StringComparison.Ordinal)
            .Replace("&nbsp;", " ", StringComparison.Ordinal);
        text = MultiBlankLineRegex().Replace(text, "\n\n").Trim();
        return text.Length > 600 ? text[..600] + "…" : text;
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MultiBlankLineRegex();

    private static FrozenDictionary<int, string> Map(Dictionary<int, long> ids, Dictionary<int, string> messages)
    {
        Dictionary<int, string> result = new(ids.Count);
        foreach (var (id, nameId) in ids)
        {
            if (messages.TryGetValue((int)nameId, out string? text) && !string.IsNullOrWhiteSpace(text))
            {
                result[id] = text.Trim();
            }
        }
        return result.ToFrozenDictionary();
    }

    private static string? ResolveClientRoot()
    {
        string? envRoot = Environment.GetEnvironmentVariable("EDEN_CLIENT_ROOT");
        if (!string.IsNullOrWhiteSpace(envRoot) && Directory.Exists(envRoot))
        {
            return envRoot;
        }
        foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }
            DirectoryInfo? dir = new(start);
            for (int depth = 0; depth < 6 && dir is not null; depth++, dir = dir.Parent)
            {
                foreach (string candidate in new[]
                {
                    Path.Combine(dir.FullName, "config.json"),
                    Path.Combine(dir.FullName, "launcher", "config.json"),
                })
                {
                    string? configured = TryReadClientRootFromConfig(candidate);
                    if (configured is not null)
                    {
                        return configured;
                    }
                }
            }
        }
        return null;
    }

    private static string? TryReadClientRootFromConfig(string configPath)
    {
        if (!File.Exists(configPath))
        {
            return null;
        }
        try
        {
            using FileStream stream = File.OpenRead(configPath);
            using JsonDocument doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("clientRoot", out JsonElement prop) || prop.ValueKind != JsonValueKind.String)
            {
                return null;
            }
            string? raw = prop.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }
            string resolved = Path.IsPathRooted(raw)
                ? raw
                : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(configPath) ?? ".", raw));
            return Directory.Exists(resolved) ? resolved : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? FindPicklePath()
    {
        string? clientRoot = ResolveClientRoot();
        if (clientRoot is null)
        {
            return null;
        }
        string indexPath = Path.Combine(clientRoot, "tq", "resfileindex.txt");
        if (!File.Exists(indexPath))
        {
            return null;
        }
        foreach (string line in File.ReadLines(indexPath))
        {
            if (line.StartsWith(PickleKey, StringComparison.OrdinalIgnoreCase))
            {
                string[] parts = line.Split(',');
                if (parts.Length >= 2)
                {
                    string candidate = Path.Combine(clientRoot, "ResFiles", parts[1].Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }
        return null;
    }

    private static Dictionary<int, string> ReadPickle(string path, HashSet<int> needed)
    {
        Dictionary<int, string> map = new(Math.Min(needed.Count, 65536));
        using StreamReader reader = new(path, Encoding.Latin1, detectEncodingFromByteOrderMarks: false, bufferSize: 1 << 20);
        int pendingId = 0;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length >= 2)
            {
                int start = line[0] == 's' && line[1] == 'I' ? 2 : line[0] == 'I' ? 1 : 0;
                if (start > 0 && int.TryParse(line.AsSpan(start), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                {
                    pendingId = needed.Contains(id) ? id : 0;
                    continue;
                }
            }
            if (pendingId != 0 && line.Length >= 2 && line[0] == '(' && line[1] is 'V' or 'S')
            {
                string raw = line[2..];
                if (line[1] == 'S' && raw.Length >= 2 && ((raw[0] == '\'' && raw[^1] == '\'') || (raw[0] == '"' && raw[^1] == '"')))
                {
                    raw = raw[1..^1];
                }
                map[pendingId] = UnescapePython(raw);
                pendingId = 0;
            }
            else
            {
                pendingId = 0;
            }
        }
        return map;
    }

    private static string UnescapePython(string input)
    {
        if (input.IndexOf('\\') < 0)
        {
            return input;
        }
        StringBuilder sb = new(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            char ch = input[i];
            if (ch != '\\' || i + 1 >= input.Length)
            {
                sb.Append(ch);
                continue;
            }
            char next = input[++i];
            switch (next)
            {
                case 'n':
                    sb.Append('\n');
                    break;
                case 'r':
                    sb.Append('\r');
                    break;
                case 't':
                    sb.Append('\t');
                    break;
                case '\\':
                    sb.Append('\\');
                    break;
                case '\'':
                    sb.Append('\'');
                    break;
                case '"':
                    sb.Append('"');
                    break;
                case 'x' when i + 2 < input.Length
                    && int.TryParse(input.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int xCode):
                    sb.Append((char)xCode);
                    i += 2;
                    break;
                case 'u' when i + 4 < input.Length
                    && int.TryParse(input.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int uCode):
                    sb.Append((char)uCode);
                    i += 4;
                    break;
                case 'U' when i + 8 < input.Length
                    && int.TryParse(input.AsSpan(i + 1, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int UCode)
                    && UCode is >= 0 and <= 0x10FFFF:
                    sb.Append(char.ConvertFromUtf32(UCode));
                    i += 8;
                    break;
                default:
                    sb.Append('\\');
                    sb.Append(next);
                    break;
            }
        }
        return sb.ToString();
    }
}
