using System.Globalization;
using System.Security.Claims;
using Eden.Data.Catalog;
using Eden.Data.World.Capsuleers;
using Eden.Data.World.Characters;
using Eden.Data.World.Launcher;
using Eden.Data.World.Market;
using Eden.Data.World.Skills;
using Eden.Gameplay.Agents;
using Eden.Gameplay.Characters;
using Eden.Gameplay.Docking;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Market;
using Eden.Gameplay.Redemption;
using Eden.Gameplay.Repair;
using Eden.Gameplay.Skills;
using Eden.Protocol.PilotSessions;
using Eden.World.Capsuleers;
using Eden.World.Catalog;
using Eden.World.Inventory;
using Eden.World.Redemption;
using Eden.World.Runtime;
using Eden.World.Runtime.Economy;
using Eden.World.Skills;
using Eden.World.Storage;

namespace Eden.Server.Administration;

internal sealed record GodModeLpBalance(int CorpId, string Name, long Points);

internal sealed record GodModePilotInfo(
    long PilotId,
    string PilotName,
    long AccountId,
    string AccountName,
    bool IsOnline,
    bool Docked,
    long LocationId,
    string LocationName,
    int SystemId,
    string SystemName,
    string RegionName,
    long ActiveShipId,
    int ActiveShipTypeId,
    string ActiveShipTypeName,
    string ActiveShipName,
    decimal WalletIsk,
    long FreeSkillPoints,
    bool IsDeveloper,
    AccountCloneGrade CloneGrade,
    long PlexBalance,
    IReadOnlyList<GodModeLpBalance> LoyaltyBalances
);

internal sealed record GodModeItemResult(
    int TypeId,
    string ChineseName,
    string EnglishName,
    string CategoryName,
    string GroupName,
    string MarketPath,
    string MetaGroupName,
    string Description,
    bool Published,
    bool CanSpawnPhysical,
    bool CanRedeem,
    bool CanAssembleSpecialShip
);

internal sealed record GodModeMarketNode(int Id, string Name, bool HasTypes, int ItemCount);

internal sealed record GodModeMarketBrowse(IReadOnlyList<GodModeMarketNode> Breadcrumb, IReadOnlyList<GodModeMarketNode> Children);

internal sealed record GodModeGroupOption(int GroupId, string Name, int ItemCount);

internal sealed record GodModeItemPage(IReadOnlyList<GodModeItemResult> Items, int TotalCount, int Page, int PageSize);

internal sealed record GodModeCorpResult(int CorpId, string ChineseName, string EnglishName, bool HasLpStore);

internal sealed record GodModeLocationResult(long TargetId, string Name, string Kind, string SystemName, string RegionName);

internal sealed partial class AdministrationOperations
{
    private const long MaxFreeSpGrant = 500_000_000;
    private const decimal MaxIskAmount = 1_000_000_000_000_000m;
    private const long MaxLpGrant = 1_000_000_000;
    private const int MaxItemQuantity = 1_000_000_000;

    internal bool ChineseNamesLoaded => chineseNames.Loaded;
    internal int ChineseMessageCount => chineseNames.TotalMessages;
    internal string? ChineseLoadError => chineseNames.LoadError;
    internal void RetryChineseCatalogIfNeeded() => chineseNames.ReloadIfFailed();

    internal async Task<IReadOnlyList<GodModePilotInfo>> GodModePilots(ClaimsPrincipal user)
    {
        await Authorize(user);
        return WorldActionScope.Inspect(
            database,
            world =>
            {
                var deletedIds = world
                    .Filter<SavedCharacterDeletion>(d => d.DeletedAt != null)
                    .Select(d => d.PilotId)
                    .ToHashSet();
                var botIds = world.Set<SavedCapsuleerHauler>().Select(b => b.PilotId).ToHashSet();
                var pilots = world
                    .Pilots.AsEnumerable()
                    .Where(p => p.AccountId > 0 && p.AccountId != CapsuleerCommunityStore.MinerAccountId && !deletedIds.Contains(p.Id) && !botIds.Contains(p.Id))
                    .OrderBy(p => p.Id)
                    .ToArray();
                List<GodModePilotInfo> list = [];
                foreach (var pilot in pilots)
                {
                    var account = world.Set<Account>().Find(pilot.AccountId);
                    var cred = world.Set<SavedLauncherCredential>().Find(pilot.AccountId);
                    var ship = pilot.ActiveShip;
                    long walletCents = world.Set<PilotWallet>().Find(pilot.Id)?.Cents ?? 0;
                    long freeSp = world.Set<SavedFreeSkillPoints>().Find(pilot.Id)?.Points ?? 0;
                    var lpRows = world
                        .Filter<SavedLoyaltyBalance>(b => b.PilotId == pilot.Id && b.Points > 0)
                        .OrderByDescending(b => b.Points)
                        .Take(10)
                        .ToArray();
                    bool docked = ship.Position is null && ship.DockedLocationId > 0;
                    int systemId = ship.Position?.SystemId ?? (ship.StationId > 0 ? catalog.FindStation(ship.StationId)?.SolarSystemId ?? 0 : 0);
                    string systemName = systemId > 0 ? catalog.Systems.GetValueOrDefault(systemId)?.Name ?? $"星系 {systemId}" : "未知";
                    int regionId = systemId > 0 ? catalog.Systems.GetValueOrDefault(systemId)?.RegionId ?? 0 : 0;
                    string regionName = FormatRegion(regionId);
                    string locationName = docked
                        ? (ship.StationId > 0 && catalog.StationNames.TryGetValue(ship.StationId, out string? sn) ? sn : $"空间站/建筑 {ship.DockedLocationId}")
                        : $"{systemName}（太空中）";
                    string shipTypeName = FormatItemName(ship.TypeId);
                    long roles = cred?.Roles ?? (long)PilotRole.Player;
                    bool isDev = (roles & (long)PilotRole.GameMasterHigh) != 0 && (roles & (long)PilotRole.WorldMod) != 0;
                    var lpList = lpRows
                        .Select(b => new GodModeLpBalance(b.IssuerCorporationId, FormatCorpName(b.IssuerCorporationId), b.Points))
                        .ToArray();
                    list.Add(
                        new(
                            pilot.Id,
                            pilot.Name,
                            pilot.AccountId,
                            account?.UserName ?? $"账号 {pilot.AccountId}",
                            pilotGate.IsOnline(pilot.AccountId),
                            docked,
                            docked ? ship.DockedLocationId : systemId,
                            locationName,
                            systemId,
                            systemName,
                            regionName,
                            ship.Id,
                            ship.TypeId,
                            shipTypeName,
                            ship.Name,
                            (decimal)walletCents / MarketDefinitions.CentsPerIsk,
                            freeSp,
                            isDev,
                            account?.CloneGrade ?? AccountCloneGrade.Alpha,
                            account?.PlexBalance ?? 0,
                            lpList
                        )
                    );
                }
                return list;
            }
        );
    }

    internal async Task<IReadOnlyList<(int Id, string Name)>> GodModeMetaGroups(ClaimsPrincipal user)
    {
        await Authorize(user);
        return chineseNames.AllMetaGroups();
    }

    internal async Task<GodModeMarketBrowse> GodModeMarketChildren(
        ClaimsPrincipal user,
        int? parentGroupId,
        bool includeUnpublished
    )
    {
        await Authorize(user);
        var breadcrumb = chineseNames
            .MarketBreadcrumb(parentGroupId)
            .Select(mg => new GodModeMarketNode(mg.Id, mg.Name, mg.HasTypes, 0))
            .ToArray();

        List<GodModeMarketNode> children = [];
        foreach (var child in chineseNames.ChildMarketGroups(parentGroupId))
        {
            int count = chineseNames.MarketSubtreeItemCount(child.Id, includeUnpublished);
            if (count > 0)
            {
                children.Add(new(child.Id, child.Name, child.HasTypes, count));
            }
        }
        return new(breadcrumb, children);
    }

    internal async Task<IReadOnlyList<GodModeGroupOption>> GodModeCategoryGroups(
        ClaimsPrincipal user,
        string category,
        bool includeUnpublished
    )
    {
        await Authorize(user);
        Dictionary<int, int> counts = [];
        foreach (var item in FilterByCategory(catalog.Items.Values, category))
        {
            if (!IsItemVisible(item, includeUnpublished))
            {
                continue;
            }
            counts[item.GroupId] = counts.GetValueOrDefault(item.GroupId) + 1;
        }
        return counts
            .Select(kv => new GodModeGroupOption(kv.Key, chineseNames.GroupName(kv.Key) ?? $"分组 {kv.Key}", kv.Value))
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal async Task<GodModeItemPage> BrowseGodModeItems(
        ClaimsPrincipal user,
        string? query,
        string browseMode,
        int? marketGroupId,
        string category,
        int? groupId,
        int? metaGroupId,
        bool includeUnpublished,
        int page,
        int pageSize = 30
    )
    {
        await Authorize(user);
        pageSize = Math.Clamp(pageSize, 10, 100);
        page = Math.Max(0, page);

        string q = (query ?? "").Trim();
        int? exactId = int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedId) ? parsedId : null;
        string[] rawTokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[][] expandedTokens = rawTokens.Select(ChineseCatalogNames.ExpandAliases).ToArray();

        IEnumerable<CatalogItemDefinition> source = catalog.Items.Values;
        if (string.Equals(browseMode, "market", StringComparison.OrdinalIgnoreCase))
        {
            if (marketGroupId is int mgId)
            {
                var subtree = chineseNames.MarketSubtree(mgId);
                source = source.Where(item => chineseNames.ItemMarketGroup(item.Id) is int itemMg && subtree.Contains(itemMg));
            }
        }
        else
        {
            source = FilterByCategory(source, category);
            if (groupId is int gid && gid > 0)
            {
                source = source.Where(item => item.GroupId == gid);
            }
        }

        if (metaGroupId is int metaId && metaId > 0)
        {
            source = source.Where(item => chineseNames.ItemMetaGroup(item.Id) == metaId);
        }

        List<(int Score, string SortKey, CatalogItemDefinition Item, string Zh)> matches = [];
        foreach (var item in source)
        {
            if (!IsItemVisible(item, includeUnpublished))
            {
                continue;
            }
            string zh = chineseNames.ItemName(item.Id) ?? "";
            string en = item.Name;
            int score;
            if (exactId == item.Id)
            {
                score = 0;
            }
            else if (expandedTokens.Length == 0)
            {
                score = 50;
            }
            else
            {
                string grpName = chineseNames.GroupName(item.GroupId) ?? "";
                string mkPath = chineseNames.MarketPath(chineseNames.ItemMarketGroup(item.Id));
                bool allMatch = true;
                bool anyExact = false;
                bool anyPrefix = false;
                string idStr = item.Id.ToString(CultureInfo.InvariantCulture);

                foreach (string[] alts in expandedTokens)
                {
                    bool hit = false;
                    foreach (string term in alts)
                    {
                        if (
                            zh.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || en.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || grpName.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || mkPath.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || idStr.Contains(term, StringComparison.Ordinal)
                        )
                        {
                            hit = true;
                            if (zh.Equals(term, StringComparison.OrdinalIgnoreCase) || en.Equals(term, StringComparison.OrdinalIgnoreCase))
                            {
                                anyExact = true;
                            }
                            else if (zh.StartsWith(term, StringComparison.OrdinalIgnoreCase) || en.StartsWith(term, StringComparison.OrdinalIgnoreCase))
                            {
                                anyPrefix = true;
                            }
                            break;
                        }
                    }
                    if (!hit)
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (!allMatch)
                {
                    continue;
                }
                score = anyExact ? 1 : anyPrefix ? 2 : 3;
            }

            if (!chineseNames.IsPublished(item.Id))
            {
                score += 10;
            }
            matches.Add((score, zh.Length > 0 ? zh : en, item, zh));
        }

        int total = matches.Count;
        int maxPage = Math.Max(0, (total - 1) / pageSize);
        if (page > maxPage)
        {
            page = maxPage;
        }

        var pageItems = matches
            .OrderBy(m => m.Score)
            .ThenBy(m => m.SortKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Item.Id)
            .Skip(page * pageSize)
            .Take(pageSize)
            .Select(m =>
            {
                var item = m.Item;
                int? mgId = chineseNames.ItemMarketGroup(item.Id);
                int? metaIdVal = chineseNames.ItemMetaGroup(item.Id);
                return new GodModeItemResult(
                    item.Id,
                    m.Zh,
                    item.Name,
                    chineseNames.CategoryName(item.CategoryId) ?? $"分类 {item.CategoryId}",
                    chineseNames.GroupName(item.GroupId) ?? $"分组 {item.GroupId}",
                    chineseNames.MarketPath(mgId),
                    metaIdVal is int mid ? chineseNames.MetaGroupName(mid) ?? $"Meta {mid}" : "",
                    chineseNames.ItemDescription(item.Id) ?? "",
                    chineseNames.IsPublished(item.Id),
                    CanSpawnPhysical((InventoryCategory)item.CategoryId, item.GroupId),
                    CanRedeemItem(item.Id, (InventoryCategory)item.CategoryId),
                    item.CategoryId is (int)InventoryCategory.Ship or (int)InventoryCategory.Entity
                );
            })
            .ToArray();

        return new(pageItems, total, page, pageSize);
    }

    internal async Task<string> GrantGodModeItem(
        ClaimsPrincipal user,
        long pilotId,
        int typeId,
        int quantity,
        string destination
    )
    {
        await Authorize(user);
        if (typeId <= 0 || quantity is < 1 or > MaxItemQuantity)
        {
            throw new InvalidDataException($"数量必须在 1 到 {MaxItemQuantity:N0} 之间，且物品 ID 必须有效。");
        }
        bool toRedeem = string.Equals(destination, "redeem", StringComparison.OrdinalIgnoreCase);
        long now = clock.GetUtcNow().UtcDateTime.ToFileTimeUtc();

        using WorldActionScope scope = new(database, new(pilots: [pilotId]));
        var world = scope.World;
        using CatalogDbContext db = new(database.CatalogPath);
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var type = db.FittingType(typeId) ?? throw new InvalidDataException($"未知的物品类型 ID：{typeId}。");
        bool autoReward = ItemSpawnRules.AutomaticReward(typeId);
        bool online = pilotGate.IsOnline(pilot.AccountId);
        string display = FormatItemName(typeId);

        if (toRedeem || autoReward)
        {
            if (!CanRedeemItem(typeId, (InventoryCategory)type.CategoryId))
            {
                throw new InvalidDataException($"「{display}」不支持发至礼品兑换队列，请停靠空间站后改用「发至机库」。");
            }
            string rawLabel = chineseNames.ItemName(typeId) is { Length: > 0 } zh ? zh : type.Name;
            string label = rawLabel.Length > RedemptionRules.MaximumLabel ? rawLabel[..RedemptionRules.MaximumLabel] : rawLabel;
            AccountRedemptionStore.Grant(
                world,
                db,
                new RedeemGrant(pilot.AccountId, $"gm/{Guid.NewGuid():N}", typeId, quantity, label),
                now
            );
            scope.Commit();
            return $"已将 {display} × {quantity:N0} 发至账号「{pilot.Name}」的礼品兑换队列。"
                + (online ? "请在游戏中打开左下角「礼品兑换」领取（无需停站）。" : "下次登录游戏后可在「礼品兑换」中领取。");
        }

        if (!CanSpawnPhysical((InventoryCategory)type.CategoryId, type.GroupId))
        {
            throw new InvalidDataException($"「{display}」属于非物理物品（分类 {type.CategoryId}），无法直接生成到机库。");
        }
        var ship = pilot.ActiveShip;
        if (ship.Position is not null || ship.DockedLocationId <= 0)
        {
            throw new InvalidDataException("该角色当前不在空间站内，请停靠后再发至机库，或改用「发至礼品队列」。");
        }

        InventoryPersistence.MergeOutput(world, db, pilotId, ship.DockedLocationId, (int)InventoryFlag.Hangar, typeId, quantity);
        world.SaveChanges();
        scope.Commit();
        string stationName = ship.StationId > 0 && catalog.StationNames.TryGetValue(ship.StationId, out string? sn)
            ? sn
            : $"空间站/建筑 {ship.DockedLocationId}";
        return $"已将 {display} × {quantity:N0} 发至「{pilot.Name}」在「{stationName}」的机库。"
            + (online ? "若游戏中未立即看到，请重新打开物品机库或出站再进站刷新。" : "下次登录游戏即可在机库查看。");
    }

    internal async Task<string> GrantGodModeFreeSp(ClaimsPrincipal user, long pilotId, long deltaSp)
    {
        await Authorize(user);
        if (deltaSp is < 1 or > MaxFreeSpGrant)
        {
            throw new InvalidDataException($"单次发放技能点必须在 1 到 {MaxFreeSpGrant:N0} 之间。");
        }
        long now = clock.GetUtcNow().UtcDateTime.ToFileTimeUtc();
        using WorldActionScope scope = new(database, new(pilots: [pilotId]));
        var pilot = scope.World.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var changed = trainingStore.Credit(scope.World, pilotId, deltaSp, now);
        scope.Commit();
        bool online = pilotGate.IsOnline(pilot.AccountId);
        return $"已向「{pilot.Name}」发放 {deltaSp:N0} 自由技能点，当前未分配技能点：{changed.Remaining:N0}。"
            + (online ? "如游戏内未刷新，请重开技能面板或重新登录。" : "");
    }

    internal async Task<IReadOnlyList<GodModeItemResult>> SearchGodModeSkills(ClaimsPrincipal user, string? query)
    {
        var page = await BrowseGodModeItems(user, query, "catalog", null, "skill", null, null, includeUnpublished: false, page: 0, pageSize: 40);
        return page.Items;
    }

    internal async Task<string> ManageGodModeSkills(
        ClaimsPrincipal user,
        long pilotId,
        string mode,
        int? skillTypeId,
        int level
    )
    {
        await Authorize(user);
        bool online = IsPilotOnline(pilotId);
        string suffix = online ? "（如游戏内未立即更新，请重新打开角色/技能面板或小退重登）" : "";
        switch (mode)
        {
            case "all5":
                developerSkills.Execute(pilotId, "me", new DeveloperSkillAction.Give("all", 5));
                return $"已将全部已发布原版技能设为 5 级{suffix}。";
            case "starter":
                developerSkills.Execute(pilotId, "me", new DeveloperSkillAction.Starting());
                return $"已恢复该角色种族的初始技能{suffix}。";
            case "single":
                if (skillTypeId is not > 0 || level is < 0 or > 5)
                {
                    throw new InvalidDataException("请选择有效技能并将等级设在 0 到 5 之间。");
                }
                developerSkills.Execute(pilotId, "me", new DeveloperSkillAction.Give(skillTypeId.Value.ToString(CultureInfo.InvariantCulture), level));
                return $"已将「{FormatItemName(skillTypeId.Value)}」设为 {level} 级{suffix}。";
            case "remove":
                if (skillTypeId is not > 0)
                {
                    throw new InvalidDataException("请选择要移除的技能。");
                }
                developerSkills.Execute(pilotId, "me", new DeveloperSkillAction.Remove(skillTypeId.Value.ToString(CultureInfo.InvariantCulture)));
                return $"已移除技能「{FormatItemName(skillTypeId.Value)}」{suffix}。";
            default:
                throw new InvalidDataException("不支持的技能操作类型。");
        }
    }

    internal async Task<string> AdjustGodModeIsk(ClaimsPrincipal user, long pilotId, decimal amountIsk, bool setExact)
    {
        await Authorize(user);
        if (Math.Abs(amountIsk) > MaxIskAmount || (setExact && amountIsk < 0) || (!setExact && amountIsk == 0))
        {
            throw new InvalidDataException($"请输入合理的 ISK 数值（单次上限 {MaxIskAmount:N0} ISK，设定余额不能为负）。");
        }
        long cents = checked((long)decimal.Round(amountIsk * MarketDefinitions.CentsPerIsk, 0, MidpointRounding.AwayFromZero));

        using WorldActionScope scope = new(database, new(pilots: [pilotId]));
        var world = scope.World;
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var wallet = world.Set<PilotWallet>().Find(pilotId) ?? world.Add(new PilotWallet { PilotId = pilotId }).Entity;
        long before = wallet.Cents;
        long after;
        try
        {
            after = setExact ? cents : checked(before + cents);
        }
        catch (OverflowException)
        {
            throw new InvalidDataException("钱包余额超出支持上限。");
        }
        if (after < 0)
        {
            throw new InvalidDataException("调整后的钱包余额不能为负数。");
        }
        wallet.Cents = after;
        world.SaveChanges();
        scope.Commit();
        bool online = pilotGate.IsOnline(pilot.AccountId);
        return $"已更新「{pilot.Name}」的钱包余额：{(decimal)before / MarketDefinitions.CentsPerIsk:N2} → {(decimal)after / MarketDefinitions.CentsPerIsk:N2} ISK。"
            + (online ? "游戏内钱包通常会在 1~2 秒内自动刷新（如未刷新请重开钱包或重新登录）。" : "");
    }

    internal async Task<IReadOnlyList<GodModeCorpResult>> SearchGodModeLpCorps(ClaimsPrincipal user, string? query)
    {
        await Authorize(user);
        string q = (query ?? "").Trim();
        int? exactId = int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedId) ? parsedId : null;
        string[] tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        List<(int Score, GodModeCorpResult Corp)> matches = [];
        foreach (var (id, en) in catalog.NpcCorporations)
        {
            string zh = chineseNames.CorpName(id) ?? "";
            bool hasLp = chineseNames.HasLpStore(id);
            int score;
            if (exactId == id)
            {
                score = 0;
            }
            else if (tokens.Length == 0)
            {
                score = hasLp ? 50 : 100;
            }
            else if (
                tokens.All(t =>
                    zh.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || en.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || id.ToString(CultureInfo.InvariantCulture).Contains(t, StringComparison.Ordinal)
                )
            )
            {
                score = hasLp ? 1 : 5;
            }
            else
            {
                continue;
            }
            matches.Add((score, new(id, zh, en, hasLp)));
        }
        return matches
            .OrderBy(m => m.Score)
            .ThenBy(m => m.Corp.ChineseName.Length > 0 ? m.Corp.ChineseName : m.Corp.EnglishName, StringComparer.OrdinalIgnoreCase)
            .Take(40)
            .Select(m => m.Corp)
            .ToArray();
    }

    internal async Task<string> GrantGodModeLp(ClaimsPrincipal user, long pilotId, int corpId, long points)
    {
        await Authorize(user);
        if (!catalog.NpcCorporations.ContainsKey(corpId))
        {
            throw new InvalidDataException($"未知的 NPC 军团 ID：{corpId}。");
        }
        if (points is < 1 or > MaxLpGrant)
        {
            throw new InvalidDataException($"单次发放 LP 必须在 1 到 {MaxLpGrant:N0} 之间。");
        }
        using WorldActionScope scope = new(database, new(pilots: [pilotId]));
        var world = scope.World;
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var balance =
            world.Set<SavedLoyaltyBalance>().Find(pilotId, corpId)
            ?? world.Add(new SavedLoyaltyBalance { PilotId = pilotId, IssuerCorporationId = corpId }).Entity;
        long before = balance.Points;
        try
        {
            balance.Points = checked(before + points);
        }
        catch (OverflowException)
        {
            throw new InvalidDataException("忠诚点余额超出支持上限。");
        }
        long after = balance.Points;
        world.SaveChanges();
        scope.Commit();
        bool online = pilotGate.IsOnline(pilot.AccountId);
        return $"已向「{pilot.Name}」发放 {points:N0} 「{FormatCorpName(corpId)}」LP（{before:N0} → {after:N0}）。"
            + (online ? "如游戏内未刷新，请重开 LP 商店或钱包。" : "");
    }

    internal async Task<string> SetGodModeAccountAccess(
        ClaimsPrincipal user,
        long pilotId,
        bool enableGm,
        bool? permanentOmega = null
    )
    {
        await Authorize(user);
        using WorldActionScope scope = new(database, TransactionParticipants.None);
        var world = scope.World;
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var account = world.Set<Account>().Find(pilot.AccountId) ?? throw new InvalidDataException("找不到对应账号。");
        var cred =
            world.Set<SavedLauncherCredential>().Find(account.Id)
            ?? world
                .Add(
                    new SavedLauncherCredential(account.Id)
                    {
                        NormalizedName = account.UserName.Trim().ToUpperInvariant(),
                        PasswordHash = "",
                    }
                )
                .Entity;
        cred.Roles = enableGm ? (long)PilotRole.Developer : (long)PilotRole.Player;
        if (permanentOmega == true)
        {
            account.CloneGrade = AccountCloneGrade.Omega;
        }
        world.SaveChanges();
        scope.Commit(durableLauncher: true);
        string gmText = enableGm ? "已开启游戏内 / GM 指令权限（重新登录游戏后生效）" : "已恢复为普通玩家权限（重新登录游戏后生效）";
        string omegaText = permanentOmega == true ? "，并已设为永久欧米伽克隆" : "";
        return $"账号「{account.UserName}」{gmText}{omegaText}。";
    }

    internal async Task<string> RepairGodModeShip(ClaimsPrincipal user, long pilotId)
    {
        await Authorize(user);
        long shipId = WorldActionScope.Inspect(
            database,
            world => (world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。")).ActiveShipId
        );
        var result = developerRepairs.Restore(pilotId, shipId, new(DeveloperRepairKind.Ship));
        bool online = IsPilotOnline(pilotId);
        return $"已完成舰船全面修复（恢复护盾、装甲、结构、电容，修复装备 {result.Modules.Count} 件、晶体 {result.Charges.Count} 枚）。"
            + (online ? "如游戏内数值未刷新，请重新进出站或重新登录。" : "");
    }

    internal async Task<IReadOnlyList<GodModeLocationResult>> SearchGodModeLocations(ClaimsPrincipal user, string? query)
    {
        await Authorize(user);
        string q = (query ?? "").Trim();
        if (q.Length == 0)
        {
            return
            [
                Hub(60003760, "吉他 4-4 · 加达里海军装配车间 (Jita)"),
                Hub(60008494, "阿玛尔 VIII (Oris) · 帝国学院 (Amarr)"),
                Hub(60011866, "多迪谢 IX - 月20 · 联邦海军装配车间 (Dodixie)"),
                Hub(60004588, "伦斯 VI - 月8 · 布鲁托部落财政部 (Rens)"),
                Hub(60005686, "赫克 VIII - 月12 · 无限制造工厂 (Hek)"),
            ];
        }

        List<(int Score, GodModeLocationResult Location)> matches = [];
        int? exactId = int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : null;
        string[] tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var (sysId, sys) in catalog.Systems)
        {
            string reg = FormatRegion(sys.RegionId);
            if (exactId == sysId || tokens.All(t => sys.Name.Contains(t, StringComparison.OrdinalIgnoreCase) || reg.Contains(t, StringComparison.OrdinalIgnoreCase) || sysId.ToString(CultureInfo.InvariantCulture).Contains(t, StringComparison.Ordinal)))
            {
                int score = exactId == sysId ? 0 : sys.Name.Equals(q, StringComparison.OrdinalIgnoreCase) ? 1 : 3;
                matches.Add((score, new(sysId, sys.Name, "星系", sys.Name, reg)));
            }
        }
        foreach (var (stId, name) in catalog.StationNames)
        {
            if (catalog.FindStation(stId) is not { } st)
            {
                continue;
            }
            string sysName = catalog.Systems.GetValueOrDefault(st.SolarSystemId)?.Name ?? "";
            string reg = FormatRegion(st.RegionId);
            if (exactId == stId || tokens.All(t => name.Contains(t, StringComparison.OrdinalIgnoreCase) || sysName.Contains(t, StringComparison.OrdinalIgnoreCase) || stId.ToString(CultureInfo.InvariantCulture).Contains(t, StringComparison.Ordinal)))
            {
                int score = exactId == stId ? 0 : name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 2 : 4;
                matches.Add((score, new(stId, name, "空间站", sysName, reg)));
            }
        }
        return matches.OrderBy(m => m.Score).ThenBy(m => m.Location.Name, StringComparer.OrdinalIgnoreCase).Take(30).Select(m => m.Location).ToArray();

        GodModeLocationResult Hub(int stationId, string display)
        {
            var st = catalog.FindStation(stationId);
            return new(
                stationId,
                display,
                "热门贸易中心",
                st is not null ? catalog.Systems.GetValueOrDefault(st.SolarSystemId)?.Name ?? "" : "",
                st is not null ? FormatRegion(st.RegionId) : ""
            );
        }
    }

    internal async Task<string> TeleportGodModePilot(ClaimsPrincipal user, long pilotId, long targetId)
    {
        await Authorize(user);
        var (accountId, activeShipId, pilotName) = WorldActionScope.Inspect(
            database,
            world =>
            {
                var p = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
                return (p.AccountId, p.ActiveShipId, p.Name);
            }
        );
        if (pilotGate.IsOnline(accountId))
        {
            throw new InvalidDataException(
                $"角色「{pilotName}」当前在线！为防止客户端位置错位，请直接在游戏聊天框输入 /tr me {targetId} 瞬移（需开启 GM 指令权限），或先退出游戏后再从后台传送。"
            );
        }
        var moved = translocation.Move(pilotId, activeShipId, targetId);
        string destName = moved.Pilot.DockedLocationId > 0 && catalog.StationNames.TryGetValue((int)moved.Pilot.DockedLocationId, out string? sn)
            ? sn
            : catalog.Systems.GetValueOrDefault(moved.Pilot.SystemId)?.Name ?? targetId.ToString(CultureInfo.InvariantCulture);
        return $"已将「{pilotName}」安全传送至：{destName}（ID {targetId}）。下次登录即可抵达。";
    }

    private bool IsItemVisible(CatalogItemDefinition item, bool includeUnpublished)
    {
        if (!includeUnpublished && !chineseNames.IsPublished(item.Id))
        {
            return false;
        }
        if (!includeUnpublished && !CanSpawnPhysical((InventoryCategory)item.CategoryId, item.GroupId) && !ItemSpawnRules.AutomaticReward(item.Id))
        {
            return false;
        }
        return true;
    }

    private static IEnumerable<CatalogItemDefinition> FilterByCategory(IEnumerable<CatalogItemDefinition> source, string category) =>
        category switch
        {
            "ship" => source.Where(item => item.CategoryId == (int)InventoryCategory.Ship),
            "module" => source.Where(item => item.CategoryId == (int)InventoryCategory.Module),
            "charge" => source.Where(item => item.CategoryId == (int)InventoryCategory.Charge),
            "drone" => source.Where(item => item.CategoryId == (int)InventoryCategory.Drone),
            "blueprint" => source.Where(item => item.CategoryId == (int)InventoryCategory.Blueprint),
            "skill" => source.Where(item => item.CategoryId == (int)InventoryCategory.Skill),
            "implant" => source.Where(item => item.CategoryId == (int)InventoryCategory.Implant),
            "structure" => source.Where(item => item.CategoryId is (int)InventoryCategory.Structure or (int)InventoryCategory.Starbase),
            "entity" => source.Where(item => item.CategoryId == (int)InventoryCategory.Entity),
            "other" => source.Where(item =>
                item.CategoryId
                    is not (
                        (int)InventoryCategory.Ship
                        or (int)InventoryCategory.Module
                        or (int)InventoryCategory.Charge
                        or (int)InventoryCategory.Drone
                        or (int)InventoryCategory.Blueprint
                        or (int)InventoryCategory.Skill
                        or (int)InventoryCategory.Implant
                        or (int)InventoryCategory.Structure
                        or (int)InventoryCategory.Starbase
                        or (int)InventoryCategory.Entity
                    )
            ),
            _ => source,
        };

    private bool IsPilotOnline(long pilotId) =>
        WorldActionScope.Inspect(
            database,
            world => world.Pilots.Find(pilotId) is { } p && pilotGate.IsOnline(p.AccountId)
        );

    internal static bool CanSpawnPhysical(InventoryCategory category, int groupId)
    {
        bool container = category == InventoryCategory.Celestial && Enum.IsDefined((PersonalAssetContainerGroup)groupId);
        if (container)
        {
            return true;
        }
        return RedemptionRules.Deliverable(category)
            || category
                is InventoryCategory.Accessories
                    or InventoryCategory.Blueprint
                    or InventoryCategory.Starbase
                    or InventoryCategory.Reaction
                    or InventoryCategory.Decryptor
                    or InventoryCategory.PlanetaryIndustry
                    or InventoryCategory.SpecialEditionAssets
                    or InventoryCategory.ShipSkin
                    or InventoryCategory.ExpertSystem
                    or InventoryCategory.Personalization
                    or InventoryCategory.ColonyResource;
    }

    internal static bool CanRedeemItem(int typeId, InventoryCategory category) =>
        RedemptionRules.Deliverable(category)
        || ItemSpawnRules.AutomaticReward(typeId)
        || WarpathRewardTypes.Physical(typeId, category)
        || category == InventoryCategory.ExpertSystem
        || typeId is (
            AccountEntitlementRules.AccountBoundTrainingCertificateType
            or AccountEntitlementRules.CharacterResculptCertificateType
            or AccountEntitlementRules.TrainingCertificateType
        );

    private string FormatItemName(int typeId)
    {
        string? zh = chineseNames.ItemName(typeId);
        string en = catalog.Items.GetValueOrDefault(typeId)?.Name ?? $"Type {typeId}";
        return !string.IsNullOrWhiteSpace(zh) && !string.Equals(zh, en, StringComparison.OrdinalIgnoreCase)
            ? $"{zh} ({en})"
            : en;
    }

    private string FormatCorpName(int corpId)
    {
        string? zh = chineseNames.CorpName(corpId);
        string en = catalog.NpcCorporations.GetValueOrDefault(corpId) ?? $"Corp {corpId}";
        return !string.IsNullOrWhiteSpace(zh) && !string.Equals(zh, en, StringComparison.OrdinalIgnoreCase)
            ? $"{zh} ({en})"
            : en;
    }

    private string FormatRegion(int regionId)
    {
        if (regionId <= 0)
        {
            return "";
        }
        string? zh = chineseNames.RegionName(regionId);
        string en = catalog.Regions.GetValueOrDefault(regionId) ?? $"Region {regionId}";
        return !string.IsNullOrWhiteSpace(zh) && !string.Equals(zh, en, StringComparison.OrdinalIgnoreCase)
            ? zh
            : en;
    }
}
