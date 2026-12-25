using System.Security.Claims;
using Eden.Data.World.Market;
using Eden.Gameplay.Market;
using Eden.World.Catalog;
using Eden.World.Inventory;
using Eden.World.Market;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;

namespace Eden.Server.Administration;

internal sealed record GodModeJitaMarketStatus(
    int StationId,
    string StationName,
    string MarketModeLabel,
    int ActiveSellOrderCount,
    int ActiveSellTypeCount,
    int TotalEligibleMarketTypes,
    int GmAddedTypeCount,
    int DefaultInstitutionalStock
);

internal sealed partial class AdministrationOperations
{
    private const int JitaFourFourStationId = 60003760;
    private const long JitaStockManifestItemId = -2;
    private const long JitaStandardSourceBase = 900_000_000L;

    internal async Task<GodModeJitaMarketStatus> GetGodModeJitaMarketStatus(ClaimsPrincipal user)
    {
        await Authorize(user);
        long now = clock.GetUtcNow().UtcDateTime.ToFileTimeUtc();
        long cutoff = now - TimeSpan.FromDays(MarketDefinitions.NpcOrderDays).Ticks;

        int totalEligible = 0;
        foreach (var item in catalog.Items.Values)
        {
            if (chineseNames.IsPublished(item.Id) && chineseNames.ItemMarketGroup(item.Id) is > 0)
            {
                totalEligible++;
            }
        }

        return WorldActionScope.Inspect(
            database,
            world =>
            {
                var econ = world.Set<SavedWorldEconomy>().Find(WorldEconomySettings.SingletonId);
                bool progressive = RegionalMarketStore.Enabled(world);
                var activeKind = ResolveActiveNpcMarketKind(world, econ);
                string modeLabel = activeKind switch
                {
                    NpcMarketKind.Standard => "标准市场（EVE Ref 实时快照）",
                    NpcMarketKind.Development => "测试市场（全物品固定价）",
                    _ when progressive => "渐进式市场（Institutional + Regional）",
                    _ => "仅 NPC 机构市场（Institutional）",
                };

                var sellOrders = world
                    .Filter<NpcMarketOrder>(o => o.StationId == JitaFourFourStationId && !o.Bid && o.Remaining > 0)
                    .AsEnumerable()
                    .Where(o =>
                        o.Issued > cutoff
                        && o.Issued + (long)o.DurationDays * TimeSpan.TicksPerDay > now
                        && (progressive ? o.Kind is NpcMarketKind.Institutional or NpcMarketKind.Regional : o.Kind == activeKind)
                    )
                    .ToArray();

                int gmAdded = CustomItemOverrideStore.Read(world, JitaStockManifestItemId)?.Attributes.Count ?? 0;
                string stationName = catalog.StationNames.TryGetValue(JitaFourFourStationId, out string? sn)
                    ? sn
                    : "吉他 4-4 · 加达里海军装配车间";
                return new GodModeJitaMarketStatus(
                    JitaFourFourStationId,
                    stationName,
                    modeLabel,
                    sellOrders.Length,
                    sellOrders.Select(o => o.TypeId).Distinct().Count(),
                    totalEligible,
                    gmAdded,
                    econ?.InstitutionalStock ?? NpcSupplyRules.Stock
                );
            }
        );
    }

    internal async Task<string> StockJitaFourFourMarket(
        ClaimsPrincipal user,
        string priceMode,
        decimal fallbackOrFixedPriceIsk,
        int stockQuantity,
        bool overwriteExisting
    )
    {
        await Authorize(user);
        if (stockQuantity is < 1 or > 1_000_000)
        {
            throw new InvalidDataException("每件库存数量必须在 1 到 1,000,000 之间。");
        }
        if (fallbackOrFixedPriceIsk is < 0.01m or > 1_000_000_000_000m)
        {
            throw new InvalidDataException("参考兜底价 / 统一单价必须在 0.01 到 1,000,000,000,000 ISK 之间。");
        }

        long maxPriceCents = (long)(MarketDefinitions.MaximumOrderPrice * MarketDefinitions.CentsPerIsk);
        long fallbackCents = Math.Clamp(
            checked((long)decimal.Round(fallbackOrFixedPriceIsk * MarketDefinitions.CentsPerIsk, 0, MidpointRounding.AwayFromZero)),
            1,
            maxPriceCents
        );
        bool fixedMode = string.Equals(priceMode, "fixed", StringComparison.OrdinalIgnoreCase);
        long now = clock.GetUtcNow().UtcDateTime.ToFileTimeUtc();
        long cutoff = now - TimeSpan.FromDays(MarketDefinitions.NpcOrderDays).Ticks;

        using WorldActionScope scope = new(database, TransactionParticipants.None);
        var world = scope.World;
        using CatalogDbContext db = new(database.CatalogPath);
        var station = catalog.FindStation(JitaFourFourStationId) ?? throw new InvalidDataException("找不到吉他 4-4 空间站。");
        var econ = world.Set<SavedWorldEconomy>().Find(WorldEconomySettings.SingletonId);
        var activeKind = ResolveActiveNpcMarketKind(world, econ);

        var existing = world
            .Filter<NpcMarketOrder>(o => o.StationId == station.Id && !o.Bid && o.Kind == activeKind)
            .AsEnumerable()
            .ToDictionary(o => (o.TypeId, o.SourceOrderId));

        Dictionary<int, double> manifest = CustomItemOverrideStore.Read(world, JitaStockManifestItemId)?.Attributes is { Count: > 0 } prev
            ? new(prev)
            : [];

        int added = 0;
        int updated = 0;
        int skipped = 0;

        foreach (var row in db.Records(CatalogData.Client.Types))
        {
            if (row.Key is <= 0 or > int.MaxValue)
            {
                continue;
            }
            int id = (int)row.Key;
            if (!catalog.Items.ContainsKey(id))
            {
                continue;
            }
            int? mg = row.Value.MarketGroupID is > 0 and <= int.MaxValue ? (int)row.Value.MarketGroupID.Value : null;
            if (!TestingMarketRules.IsEligible(new(id, row.Value.Published == 1, mg)))
            {
                continue;
            }
            if (row.Value.Volume is not double vol || !double.IsFinite(vol) || vol < 0)
            {
                continue;
            }

            long sourceOrderId = activeKind == NpcMarketKind.Standard ? JitaStandardSourceBase + id : 0;
            long priceCents = ResolveJitaStockPriceCents(id, row.Value.BasePrice, fixedMode, fallbackCents, maxPriceCents);

            if (existing.TryGetValue((id, sourceOrderId), out var order))
            {
                if (overwriteExisting || order.Remaining <= 0 || order.Issued <= cutoff)
                {
                    order.PriceCents = priceCents;
                    order.Remaining = stockQuantity;
                    order.Entered = stockQuantity;
                    order.Issued = now;
                    order.DurationDays = MarketDefinitions.NpcOrderDays;
                    order.Range = MarketDefinitions.StationRange;
                    order.MinimumVolume = 1;
                    updated++;
                }
                else
                {
                    skipped++;
                }
            }
            else
            {
                var created = world
                    .Add(
                        new NpcMarketOrder
                        {
                            StationId = station.Id,
                            SystemId = station.SolarSystemId,
                            RegionId = station.RegionId,
                            OwnerId = station.OwnerId,
                            TypeId = id,
                            Bid = false,
                            PriceCents = priceCents,
                            Remaining = stockQuantity,
                            Entered = stockQuantity,
                            Issued = now,
                            Kind = activeKind,
                            SourceOrderId = sourceOrderId,
                            DurationDays = MarketDefinitions.NpcOrderDays,
                            Range = MarketDefinitions.StationRange,
                            MinimumVolume = 1,
                        }
                    )
                    .Entity;
                existing[(id, sourceOrderId)] = created;
                manifest[id] = 1;
                added++;
            }
        }

        CustomItemOverrideStore.Save(world, JitaStockManifestItemId, new("jita_full_market", manifest));
        world.SaveChanges();
        scope.Commit();

        string modeText = fixedMode ? $"统一固定价 {fallbackOrFixedPriceIsk:N2} ISK" : $"参考市场价（缺失时兜底 {fallbackOrFixedPriceIsk:N2} ISK）";
        return $"已完成吉他 4-4 全图鉴铺货（{modeText}，每件库存 {stockQuantity:N0}）：新增 {added:N0} 种、更新 {updated:N0} 种、保留原单 {skipped:N0} 种。游戏内打开市场或切换一次商品即可看到。";
    }

    internal async Task<string> ClearGmJitaMarketOrders(ClaimsPrincipal user)
    {
        await Authorize(user);
        using WorldActionScope scope = new(database, TransactionParticipants.None);
        var world = scope.World;
        var manifest = CustomItemOverrideStore.Read(world, JitaStockManifestItemId)?.Attributes;
        if (manifest is not { Count: > 0 })
        {
            return "当前没有可撤回的 GM 吉他补货卖单。";
        }

        var gmOrders = world
            .Filter<NpcMarketOrder>(o => o.StationId == JitaFourFourStationId && !o.Bid && o.Remaining > 0)
            .AsEnumerable()
            .Where(o =>
                manifest.ContainsKey(o.TypeId)
                && (o.Kind != NpcMarketKind.Standard || o.SourceOrderId == JitaStandardSourceBase + o.TypeId)
            )
            .ToArray();

        foreach (var order in gmOrders)
        {
            order.Remaining = 0;
        }
        CustomItemOverrideStore.Save(world, JitaStockManifestItemId, null);
        world.SaveChanges();
        scope.Commit();
        return $"已下架 {gmOrders.Length:N0} 条 GM 吉他补货卖单（库存清零以保护交易记录），原版系统订单保持不变。";
    }

    private static NpcMarketKind ResolveActiveNpcMarketKind(WorldAction world, SavedWorldEconomy? econ) =>
        world.Settings.Economy.StandardMarket ? NpcMarketKind.Standard
        : econ is { TestingMarket: false } ? NpcMarketKind.Institutional
        : NpcMarketKind.Development;

    private static long ResolveJitaStockPriceCents(
        int typeId,
        double? basePrice,
        bool fixedMode,
        long fallbackCents,
        long maxPriceCents
    )
    {
        if (fixedMode)
        {
            return fallbackCents;
        }
        if (MarketSnapshotCatalog.Quotes.TryGetValue(typeId, out var quote))
        {
            long? q = quote.SellCents ?? quote.BuyCents;
            if (q is > 0)
            {
                return Math.Clamp(q.Value, 1, maxPriceCents);
            }
        }
        if (basePrice is double bp && double.IsFinite(bp) && bp > 0)
        {
            decimal scaled = (decimal)bp * MarketDefinitions.CentsPerIsk;
            if (scaled >= 1m)
            {
                return Math.Clamp((long)decimal.Round(Math.Min(scaled, maxPriceCents), 0, MidpointRounding.AwayFromZero), 1, maxPriceCents);
            }
        }
        return fallbackCents;
    }
}
