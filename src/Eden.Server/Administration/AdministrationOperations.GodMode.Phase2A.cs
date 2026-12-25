using System.Globalization;
using System.Security.Claims;
using Eden.Data.World.Inventory;
using Eden.Data.World.Structures;
using Eden.Gameplay.Docking;
using Eden.Gameplay.Dogma;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Structures;
using Eden.World.Catalog;
using Eden.World.Corporations;
using Eden.World.Fittings;
using Eden.World.Inventory;
using Eden.World.Runtime.Economy;

namespace Eden.Server.Administration;

internal sealed record GodModeCustomShipEntry(
    long ShipId,
    int TypeId,
    string ShipName,
    string TypeName,
    string LocationName,
    bool IsActive,
    bool Docked,
    string? CustomName,
    int OverrideCount
);

internal sealed record GodModeCustomModuleEntry(
    long ItemId,
    int TypeId,
    string TypeName,
    string LocationLabel,
    int Quantity,
    bool Singleton,
    bool Online,
    string? CustomName,
    int OverrideCount
);

internal sealed record GodModeCustomTargets(
    IReadOnlyList<GodModeCustomShipEntry> Ships,
    IReadOnlyList<GodModeCustomModuleEntry> FittedModules,
    IReadOnlyList<GodModeCustomModuleEntry> HangarModules
);

internal sealed record GodModeAttributeRow(
    int AttributeId,
    string ChineseName,
    string EnglishName,
    string CategoryGroup,
    string UnitHint,
    bool HighIsGood,
    bool IsResonance,
    bool IsRecommended,
    double BaseValue,
    double EffectiveValue,
    double? CustomValue
);

internal sealed record GodModeCustomInspect(
    string TargetKind,
    long TargetId,
    int TypeId,
    string DisplayTitle,
    string? CustomName,
    IReadOnlyList<GodModeAttributeRow> Attributes
);

internal sealed record GodModeStructureEntry(
    long StructureId,
    int TypeId,
    string Name,
    string TypeName,
    string SystemName,
    string RegionName,
    string StateLabel,
    bool HasCore,
    string TimerText,
    bool Unanchoring,
    bool HasActiveExtraction,
    string ExtractionText
);

internal sealed partial class AdministrationOperations
{
    private const int MaxCustomNameLength = 100;

    private static readonly int[] s_priorityAttributes =
    [
        // Ship defenses
        (int)DogmaAttributeId.ShieldCapacity,
        (int)DogmaAttributeId.ShieldEmResonance,
        (int)DogmaAttributeId.ShieldThermalResonance,
        (int)DogmaAttributeId.ShieldKineticResonance,
        (int)DogmaAttributeId.ShieldExplosiveResonance,
        (int)DogmaAttributeId.ArmorHitPoints,
        (int)DogmaAttributeId.ArmorEmResonance,
        (int)DogmaAttributeId.ArmorThermalResonance,
        (int)DogmaAttributeId.ArmorKineticResonance,
        (int)DogmaAttributeId.ArmorExplosiveResonance,
        (int)DogmaAttributeId.StructureHitPoints,
        (int)DogmaAttributeId.StructureEmResonance,
        (int)DogmaAttributeId.StructureThermalResonance,
        (int)DogmaAttributeId.StructureKineticResonance,
        (int)DogmaAttributeId.StructureExplosiveResonance,
        (int)DogmaAttributeId.DamageControlHullEmResonance,
        (int)DogmaAttributeId.DamageControlHullThermalResonance,
        (int)DogmaAttributeId.DamageControlHullKineticResonance,
        (int)DogmaAttributeId.DamageControlHullExplosiveResonance,
        (int)DogmaAttributeId.EmResistanceBonus,
        (int)DogmaAttributeId.ThermalResistanceBonus,
        (int)DogmaAttributeId.KineticResistanceBonus,
        (int)DogmaAttributeId.ExplosiveResistanceBonus,
        // Fitting & slots
        (int)DogmaAttributeId.CpuOutput,
        (int)DogmaAttributeId.PowerOutput,
        (int)DogmaAttributeId.CalibrationCapacity,
        (int)DogmaAttributeId.HighSlots,
        (int)DogmaAttributeId.MediumSlots,
        (int)DogmaAttributeId.LowSlots,
        (int)DogmaAttributeId.RigSlots,
        (int)DogmaAttributeId.TurretSlotsLeft,
        (int)DogmaAttributeId.LauncherSlotsLeft,
        (int)DogmaAttributeId.Cpu,
        (int)DogmaAttributeId.Power,
        // Capacitor & mobility
        (int)DogmaAttributeId.CapacitorCapacity,
        (int)DogmaAttributeId.CapacitorRechargeTime,
        (int)DogmaAttributeId.CapacitorNeed,
        (int)DogmaAttributeId.MaxVelocity,
        (int)DogmaAttributeId.Agility,
        (int)DogmaAttributeId.BaseWarpSpeed,
        (int)DogmaAttributeId.WarpSpeedMultiplier,
        (int)DogmaAttributeId.Mass,
        (int)DogmaAttributeId.SignatureRadius,
        // Holds & drones & targeting
        (int)DogmaAttributeId.CargoCapacity,
        (int)DogmaAttributeId.DroneCapacity,
        (int)DogmaAttributeId.DroneBandwidth,
        (int)DogmaAttributeId.MaxTargetRange,
        (int)DogmaAttributeId.MaxLockedTargets,
        (int)DogmaAttributeId.ScanResolution,
        // Module performance
        (int)DogmaAttributeId.Duration,
        (int)DogmaAttributeId.DamageMultiplier,
        (int)DogmaAttributeId.ShieldBonus,
        (int)DogmaAttributeId.ArmorRepairAmount,
        (int)DogmaAttributeId.SpeedFactor,
        (int)DogmaAttributeId.MaxRange,
        (int)DogmaAttributeId.AccuracyFalloff,
        (int)DogmaAttributeId.TrackingSpeed,
    ];

    private static readonly Dictionary<int, int> s_priorityRank = s_priorityAttributes
        .Select((id, idx) => (id, idx))
        .ToDictionary(x => x.id, x => x.idx);

    private static readonly Dictionary<int, string> s_zhAttributeFallbacks = new()
    {
        [(int)DogmaAttributeId.ShieldCapacity] = "护盾容量",
        [(int)DogmaAttributeId.ShieldEmResonance] = "护盾电磁承伤倍率",
        [(int)DogmaAttributeId.ShieldThermalResonance] = "护盾热能承伤倍率",
        [(int)DogmaAttributeId.ShieldKineticResonance] = "护盾动能承伤倍率",
        [(int)DogmaAttributeId.ShieldExplosiveResonance] = "护盾爆炸承伤倍率",
        [(int)DogmaAttributeId.ArmorHitPoints] = "装甲值",
        [(int)DogmaAttributeId.ArmorEmResonance] = "装甲电磁承伤倍率",
        [(int)DogmaAttributeId.ArmorThermalResonance] = "装甲热能承伤倍率",
        [(int)DogmaAttributeId.ArmorKineticResonance] = "装甲动能承伤倍率",
        [(int)DogmaAttributeId.ArmorExplosiveResonance] = "装甲爆炸承伤倍率",
        [(int)DogmaAttributeId.StructureHitPoints] = "结构值",
        [(int)DogmaAttributeId.StructureEmResonance] = "结构电磁承伤倍率",
        [(int)DogmaAttributeId.StructureThermalResonance] = "结构热能承伤倍率",
        [(int)DogmaAttributeId.StructureKineticResonance] = "结构动能承伤倍率",
        [(int)DogmaAttributeId.StructureExplosiveResonance] = "结构爆炸承伤倍率",
        [(int)DogmaAttributeId.DamageControlHullEmResonance] = "结构电磁承伤倍率（损控）",
        [(int)DogmaAttributeId.DamageControlHullThermalResonance] = "结构热能承伤倍率（损控）",
        [(int)DogmaAttributeId.DamageControlHullKineticResonance] = "结构动能承伤倍率（损控）",
        [(int)DogmaAttributeId.DamageControlHullExplosiveResonance] = "结构爆炸承伤倍率（损控）",
        [(int)DogmaAttributeId.EmResistanceBonus] = "电磁抗性加成",
        [(int)DogmaAttributeId.ThermalResistanceBonus] = "热能抗性加成",
        [(int)DogmaAttributeId.KineticResistanceBonus] = "动能抗性加成",
        [(int)DogmaAttributeId.ExplosiveResistanceBonus] = "爆炸抗性加成",
        [(int)DogmaAttributeId.CpuOutput] = "CPU 输出",
        [(int)DogmaAttributeId.PowerOutput] = "能量栅格输出",
        [(int)DogmaAttributeId.CalibrationCapacity] = "校准值上限",
        [(int)DogmaAttributeId.HighSlots] = "高能量槽位",
        [(int)DogmaAttributeId.MediumSlots] = "中能量槽位",
        [(int)DogmaAttributeId.LowSlots] = "低能量槽位",
        [(int)DogmaAttributeId.RigSlots] = "改装件槽位",
        [(int)DogmaAttributeId.TurretSlotsLeft] = "炮台硬点",
        [(int)DogmaAttributeId.LauncherSlotsLeft] = "导弹发射架硬点",
        [(int)DogmaAttributeId.Cpu] = "CPU 需求",
        [(int)DogmaAttributeId.Power] = "能量栅格需求",
        [(int)DogmaAttributeId.CapacitorCapacity] = "电容容量",
        [(int)DogmaAttributeId.CapacitorRechargeTime] = "电容回充时间",
        [(int)DogmaAttributeId.CapacitorNeed] = "单次耗电量",
        [(int)DogmaAttributeId.MaxVelocity] = "最大速度",
        [(int)DogmaAttributeId.Agility] = "惯性修正（越小转向越快）",
        [(int)DogmaAttributeId.BaseWarpSpeed] = "基础跃迁速度",
        [(int)DogmaAttributeId.WarpSpeedMultiplier] = "跃迁速度倍率",
        [(int)DogmaAttributeId.Mass] = "质量",
        [(int)DogmaAttributeId.SignatureRadius] = "信号半径",
        [(int)DogmaAttributeId.CargoCapacity] = "货舱容量",
        [(int)DogmaAttributeId.DroneCapacity] = "无人机挂舱容量",
        [(int)DogmaAttributeId.DroneBandwidth] = "无人机带宽",
        [(int)DogmaAttributeId.MaxTargetRange] = "最大锁定距离",
        [(int)DogmaAttributeId.MaxLockedTargets] = "最大锁定目标数",
        [(int)DogmaAttributeId.ScanResolution] = "扫描分辨率",
        [(int)DogmaAttributeId.Duration] = "循环时间",
        [(int)DogmaAttributeId.DamageMultiplier] = "伤害倍率",
        [(int)DogmaAttributeId.ShieldBonus] = "护盾回充量",
        [(int)DogmaAttributeId.ArmorRepairAmount] = "装甲维修量",
        [(int)DogmaAttributeId.SpeedFactor] = "速度加成",
        [(int)DogmaAttributeId.MaxRange] = "最佳射程",
        [(int)DogmaAttributeId.AccuracyFalloff] = "失准范围",
        [(int)DogmaAttributeId.TrackingSpeed] = "追踪速度",
        [19] = "动力速度比",
        [21] = "跃迁系数",
        [47] = "占用槽位数",
        [79] = "扫描速度",
        [124] = "主色调 ID",
        [129] = "最大载客数",
        [136] = "抗性均匀度",
        [153] = "跃迁耗电系数",
        [217] = "推进特效 ID",
        [246] = "助推器特效 ID",
        [484] = "护盾均匀度",
        [524] = "装甲均匀度",
        [525] = "结构均匀度",
        [661] = "最大定向速度",
        [662] = "目标速度伤害下限倍率",
        [763] = "最大同时激活数",
        [801] = "死亡空间禁用标记",
        [1178] = "高槽热容量",
        [1179] = "高槽散热速率",
        [1180] = "过载吸热率修正",
        [1196] = "中槽散热速率",
        [1198] = "低槽散热速率",
        [1199] = "中槽热容量",
        [1200] = "低槽热容量",
        [1224] = "过载产热倍率",
        [1259] = "高槽热衰减",
        [1261] = "中槽热衰减",
        [1262] = "低槽热衰减",
        [1555] = "势力战争击杀 LP",
        [1692] = "品质分组 ID",
        [1768] = "涂装配色方案 ID",
    };

    private static readonly HashSet<int> s_hiddenMetadataIds =
    [
        3, 15, 49, 128,
        182, 183, 184, 1285, 1289, 1290,
        277, 278, 279, 1286, 1287, 1288,
        422, 633, 763, 978, 1544, 1547, 1692, 1768, 5796,
        604, 605, 606, 609, 610,
        1298, 1299, 1300, 1301, 1872, 1879, 1880, 1881, 2065, 2396,
        2476, 2477, 2478, 2479, 2480, 2481, 2482, 2483, 2484, 2485, 2486, 2487, 2488,
    ];

    private static readonly string[] s_hiddenNamePrefixes =
    [
        "canFitShip", "chargeGroup", "requiredSkill", "disallow", "isCapitalSize",
        "faction", "gfx", "propulsionGraphic", "mainColor", "typeColor",
        "fwLpKill", "deadspaceUnsafe", "entity",
    ];

    private static readonly HashSet<int> s_hiddenCategoryIds = [8, 9, 12, 19, 31, 32, 33, 41, 42];

    internal async Task<GodModeCustomTargets> GodModeCustomTargets(ClaimsPrincipal user, long pilotId, long? selectedShipId)
    {
        await Authorize(user);
        return WorldActionScope.Inspect(
            database,
            world =>
            {
                var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
                var active = pilot.ActiveShip;
                var shipsRaw = world
                    .Filter<Ship>(s => s.OwnerId == pilotId)
                    .OrderByDescending(s => s.Id == active.Id)
                    .ThenBy(s => s.Id)
                    .ToArray();

                List<GodModeCustomShipEntry> ships = [];
                foreach (var s in shipsRaw)
                {
                    bool docked = s.Position is null && s.DockedLocationId > 0;
                    string locName = docked
                        ? (s.StationId > 0 && catalog.StationNames.TryGetValue(s.StationId, out string? sn) ? sn : $"空间站/建筑 {s.DockedLocationId}")
                        : $"{catalog.Systems.GetValueOrDefault(s.Position?.SystemId ?? 0)?.Name ?? "未知星系"}（太空中）";
                    var ov = CustomItemOverrideStore.Read(world, s.Id);
                    ships.Add(
                        new(
                            s.Id,
                            s.TypeId,
                            s.Name,
                            FormatItemName(s.TypeId),
                            locName,
                            s.Id == active.Id,
                            docked,
                            ov?.CustomName,
                            ov?.Attributes.Count ?? 0
                        )
                    );
                }

                long targetShipId = selectedShipId is long sid && shipsRaw.Any(s => s.Id == sid) ? sid : active.Id;
                var fittedRaw = world
                    .Filter<OwnedItem>(i => i.OwnerId == pilotId && i.LocationId == targetShipId)
                    .AsEnumerable()
                    .Where(i => InventoryDefinitions.IsFittedSlot(i.FlagId))
                    .OrderBy(i => i.FlagId)
                    .ToArray();

                List<GodModeCustomModuleEntry> fitted = [];
                foreach (var item in fittedRaw)
                {
                    var ov = CustomItemOverrideStore.Read(world, item.Id);
                    fitted.Add(
                        new(
                            item.Id,
                            item.TypeId,
                            FormatItemName(item.TypeId),
                            FormatSlotLabel(item.FlagId),
                            item.Quantity,
                            item.Singleton,
                            item.Online,
                            ov?.CustomName,
                            ov?.Attributes.Count ?? 0
                        )
                    );
                }

                List<GodModeCustomModuleEntry> hangar = [];
                if (active.Position is null && active.DockedLocationId > 0)
                {
                    var hangarRaw = world
                        .Filter<OwnedItem>(i =>
                            i.OwnerId == pilotId && i.LocationId == active.DockedLocationId && i.FlagId == (int)InventoryFlag.Hangar
                        )
                        .AsEnumerable()
                        .Where(i =>
                        {
                            var def = catalog.Items.GetValueOrDefault(i.TypeId);
                            return def is not null
                                && (InventoryCategory)def.CategoryId
                                    is InventoryCategory.Module
                                        or InventoryCategory.Subsystem
                                        or InventoryCategory.Drone
                                        or InventoryCategory.Charge
                                        or InventoryCategory.Implant;
                        })
                        .OrderByDescending(i => CustomItemOverrideStore.Read(world, i.Id) is not null)
                        .ThenBy(i => i.TypeId)
                        .ThenBy(i => i.Id)
                        .Take(120)
                        .ToArray();

                    foreach (var item in hangarRaw)
                    {
                        var ov = CustomItemOverrideStore.Read(world, item.Id);
                        hangar.Add(
                            new(
                                item.Id,
                                item.TypeId,
                                FormatItemName(item.TypeId),
                                item.Singleton ? "机库（单件）" : $"机库（堆叠 ×{item.Quantity:N0}）",
                                item.Quantity,
                                item.Singleton,
                                false,
                                ov?.CustomName,
                                ov?.Attributes.Count ?? 0
                            )
                        );
                    }
                }
                return new GodModeCustomTargets(ships, fitted, hangar);
            }
        );
    }

    internal async Task<long> UnpackGodModeItemForCustom(ClaimsPrincipal user, long pilotId, long itemId)
    {
        await Authorize(user);
        using WorldActionScope scope = new(database, new(pilots: [pilotId]));
        var world = scope.World;
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var item = world.Set<OwnedItem>().Find(itemId) ?? throw new InvalidDataException("找不到指定的物品。");
        if (item.OwnerId != pilotId)
        {
            throw new InvalidDataException("只能操作该角色自己的物品。");
        }
        if (item.Singleton)
        {
            return item.Id;
        }
        if (pilot.ActiveShip.Position is not null || item.LocationId != pilot.ActiveShip.DockedLocationId || item.FlagId != (int)InventoryFlag.Hangar)
        {
            throw new InvalidDataException("请停靠在物品所在空间站后再拆出单件进行魔改。");
        }
        long resultId;
        if (item.Quantity <= 1)
        {
            item.Quantity = 1;
            item.Singleton = true;
            resultId = item.Id;
        }
        else
        {
            item.Quantity -= 1;
            var single = world
                .Add(
                    new OwnedItem
                    {
                        Id = world.NextItemId(),
                        OwnerId = pilotId,
                        LocationId = item.LocationId,
                        FlagId = item.FlagId,
                        TypeId = item.TypeId,
                        Quantity = 1,
                        Singleton = true,
                    }
                )
                .Entity;
            resultId = single.Id;
        }
        world.SaveChanges();
        scope.Commit();
        return resultId;
    }

    internal async Task<GodModeCustomInspect> InspectGodModeCustomTarget(
        ClaimsPrincipal user,
        long pilotId,
        string targetKind,
        long targetId
    )
    {
        await Authorize(user);
        bool isShip = string.Equals(targetKind, "ship", StringComparison.OrdinalIgnoreCase);
        return WorldActionScope.Inspect(
            database,
            world =>
            {
                using CatalogDbContext db = new(database.CatalogPath);
                int typeId;
                string displayTitle;
                Dictionary<DogmaAttributeId, double> baseAttrs;

                if (isShip)
                {
                    var ship = world.Ships.Find(targetId) ?? throw new InvalidDataException("找不到指定的舰船。");
                    if (ship.OwnerId != pilotId)
                    {
                        throw new InvalidDataException("只能修改该角色自己的舰船。");
                    }
                    typeId = ship.TypeId;
                    displayTitle = $"{ship.Name} · {FormatItemName(typeId)}";
                    baseAttrs = PilotFittingStore.ReadAttributes(db, typeId).ToDictionary();
                    var hullDef = db.FittingType(typeId);
                    if (hullDef?.Mass is double mass)
                    {
                        baseAttrs[DogmaAttributeId.Mass] = mass;
                    }
                    if (hullDef?.Capacity is double cap)
                    {
                        baseAttrs[DogmaAttributeId.CargoCapacity] = cap;
                    }
                }
                else
                {
                    var item = world.Set<OwnedItem>().Find(targetId) ?? throw new InvalidDataException("找不到指定的装备。");
                    if (item.OwnerId != pilotId)
                    {
                        throw new InvalidDataException("只能修改该角色自己的装备。");
                    }
                    if (!item.Singleton)
                    {
                        throw new InvalidDataException("请先将该装备拆出为单件后再魔改。");
                    }
                    typeId = item.TypeId;
                    displayTitle = FormatItemName(typeId);
                    baseAttrs = MutaplasmidStore.Attributes(world, db, item.Id, typeId).ToDictionary();
                }

                var custom = CustomItemOverrideStore.Read(world, targetId);
                HashSet<int> attrIds = baseAttrs.Keys.Select(k => (int)k).ToHashSet();
                if (custom?.Attributes is { Count: > 0 } customMap)
                {
                    foreach (int id in customMap.Keys)
                    {
                        attrIds.Add(id);
                    }
                }

                List<GodModeAttributeRow> rows = [];
                foreach (int attrId in attrIds)
                {
                    double baseVal = baseAttrs.GetValueOrDefault((DogmaAttributeId)attrId);
                    double? customVal =
                        custom?.Attributes is not null && custom.Attributes.TryGetValue(attrId, out double cv) ? cv : null;
                    rows.Add(BuildAttributeRow(attrId, baseVal, customVal));
                }

                var sorted = rows
                    .OrderBy(r => r.CustomValue.HasValue ? 0 : 1)
                    .ThenBy(r => s_priorityRank.TryGetValue(r.AttributeId, out int rank) ? rank : 1000)
                    .ThenBy(r => r.AttributeId)
                    .ToArray();

                return new GodModeCustomInspect(isShip ? "ship" : "item", targetId, typeId, displayTitle, custom?.CustomName, sorted);
            }
        );
    }

    internal async Task<GodModeAttributeRow> BuildGodModeAttributePreview(ClaimsPrincipal user, int attributeId)
    {
        await Authorize(user);
        return BuildAttributeRow(attributeId, 0, 0);
    }

    internal async Task<IReadOnlyList<DogmaAttributeMeta>> SearchGodModeDogmaAttributes(ClaimsPrincipal user, string? query)
    {
        await Authorize(user);
        return chineseNames.SearchDogmaAttributes(query, 30);
    }

    internal async Task<string> SaveGodModeCustomOverride(
        ClaimsPrincipal user,
        long pilotId,
        string targetKind,
        long targetId,
        string? customName,
        Dictionary<int, double> overrides
    )
    {
        await Authorize(user);
        string? cleanName = string.IsNullOrWhiteSpace(customName) ? null : customName.Trim();
        if (cleanName is not null && (cleanName.Length > MaxCustomNameLength || cleanName.Any(char.IsControl)))
        {
            throw new InvalidDataException($"自定义名称不能超过 {MaxCustomNameLength} 个字符，且不能包含控制字符。");
        }
        foreach (var (attrId, value) in overrides)
        {
            if (attrId <= 0 || !double.IsFinite(value))
            {
                throw new InvalidDataException($"属性 {attrId} 的数值无效，请输入有限数字。");
            }
        }
        bool isShip = string.Equals(targetKind, "ship", StringComparison.OrdinalIgnoreCase);

        using WorldActionScope scope = new(database, new(pilots: [pilotId], ships: isShip ? [targetId] : []));
        var world = scope.World;
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        bool online = pilotGate.IsOnline(pilot.AccountId);

        if (isShip)
        {
            var ship = world.Ships.Find(targetId) ?? throw new InvalidDataException("找不到指定的舰船。");
            if (ship.OwnerId != pilotId)
            {
                throw new InvalidDataException("只能修改该角色自己的舰船。");
            }
            if (cleanName is not null)
            {
                ship.Name = cleanName.Length > FleetDefinitions.MaximumShipNameLength
                    ? cleanName[..FleetDefinitions.MaximumShipNameLength]
                    : cleanName;
            }
        }
        else
        {
            var item = world.Set<OwnedItem>().Find(targetId) ?? throw new InvalidDataException("找不到指定的装备。");
            if (item.OwnerId != pilotId)
            {
                throw new InvalidDataException("只能修改该角色自己的装备。");
            }
            if (!item.Singleton)
            {
                throw new InvalidDataException("堆叠物品不能直接魔改，请先拆出 1 件后再保存。");
            }
        }

        bool keepBypass = CustomItemOverrideStore.BypassesRestrictions(world, targetId);
        CustomItemOverrideStore.Save(world, targetId, new(cleanName, new(overrides), keepBypass));
        world.SaveChanges();
        scope.Commit();

        string label = isShip ? "舰船" : "单件装备";
        string aliasNote = cleanName is not null ? $"（名称/别名：{cleanName}）" : "";
        return $"已保存{label} #{targetId}{aliasNote} 的自定义配置（共 {overrides.Count} 项覆盖属性）。"
            + (online ? "重新登船或进出站后即可在游戏内刷新生效。" : "下次登录游戏后生效。");
    }

    internal async Task<string> ResetGodModeCustomOverride(
        ClaimsPrincipal user,
        long pilotId,
        string targetKind,
        long targetId
    )
    {
        await Authorize(user);
        bool isShip = string.Equals(targetKind, "ship", StringComparison.OrdinalIgnoreCase);
        using WorldActionScope scope = new(database, new(pilots: [pilotId], ships: isShip ? [targetId] : []));
        var world = scope.World;
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        if (isShip)
        {
            var ship = world.Ships.Find(targetId) ?? throw new InvalidDataException("找不到指定的舰船。");
            if (ship.OwnerId != pilotId)
            {
                throw new InvalidDataException("只能还原该角色自己的舰船。");
            }
        }
        else
        {
            var item = world.Set<OwnedItem>().Find(targetId) ?? throw new InvalidDataException("找不到指定的装备。");
            if (item.OwnerId != pilotId)
            {
                throw new InvalidDataException("只能还原该角色自己的装备。");
            }
        }
        CustomItemOverrideStore.Save(world, targetId, null);
        world.SaveChanges();
        scope.Commit();
        bool online = pilotGate.IsOnline(pilot.AccountId);
        return $"已恢复 #{targetId} 的原版默认属性。" + (online ? "重新登船或进出站后刷新。" : "");
    }

    internal async Task<string> CopyGodModeActiveShip(ClaimsPrincipal user, long pilotId)
    {
        await Authorize(user);
        long shipId = WorldActionScope.Inspect(
            database,
            world => (world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。")).ActiveShipId
        );
        var copied = developerFittings.CopyDocked(pilotId, shipId);
        return $"已复制当前舰船「{copied.Name}」（新舰船 ID #{copied.ShipId}，含装配、魔改属性与自定义别名）。若未立即显示，请切换标签或重新打开舰船机库。";
    }

    internal async Task<string> OnlineGodModeActiveShip(ClaimsPrincipal user, long pilotId)
    {
        await Authorize(user);
        long shipId = WorldActionScope.Inspect(
            database,
            world => (world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。")).ActiveShipId
        );
        var changed = developerFittings.Online(pilotId, shipId);
        return $"已强制上线当前舰船全部装备（变更 {changed.Items.Count} 件装备状态）。";
    }

    internal async Task<IReadOnlyList<GodModeStructureEntry>> GodModeStructures(ClaimsPrincipal user, long pilotId)
    {
        await Authorize(user);
        long now = clock.GetUtcNow().UtcDateTime.ToFileTimeUtc();
        return WorldActionScope.Inspect(
            database,
            world =>
            {
                int pilotCorpId = world.Pilots.Find(pilotId)?.CorporationId ?? 0;
                var extractions = world
                    .Filter<SavedMoonExtraction>(e => !e.Ended)
                    .AsEnumerable()
                    .GroupBy(e => e.StructureId)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Id).First());

                var rows = world
                    .Set<SavedStructure>()
                    .AsEnumerable()
                    .Where(s => s.State != StructureState.Destroyed)
                    .OrderByDescending(s => s.CorporationId == pilotCorpId)
                    .ThenBy(s => s.Id)
                    .Take(100)
                    .ToArray();

                List<GodModeStructureEntry> result = [];
                foreach (var s in rows)
                {
                    var sys = catalog.Systems.GetValueOrDefault(s.SystemId);
                    string timer = FormatRemaining(s.StateEndsAt, now, "阶段")
                        ?? FormatRemaining(s.DeployEndsAt, now, "部署")
                        ?? FormatRemaining(s.UnanchorAt, now, "解锚")
                        ?? "—";
                    bool hasExt = extractions.TryGetValue(s.Id, out var ext);
                    string extText = hasExt && ext is not null
                        ? (ext.FracturedAt.HasValue
                            ? "已引爆采集中"
                            : FormatRemaining(ext.ReadyAt, now, "就绪") ?? "已就绪可引爆")
                        : "—";
                    result.Add(
                        new(
                            s.Id,
                            s.TypeId,
                            string.IsNullOrWhiteSpace(s.Name) ? $"建筑 #{s.Id}" : s.Name,
                            FormatItemName(s.TypeId),
                            sys?.Name ?? $"星系 {s.SystemId}",
                            sys is not null ? FormatRegion(sys.RegionId) : "",
                            FormatStructureState(s.State),
                            s.HasCore,
                            timer,
                            s.UnanchorAt.HasValue,
                            hasExt,
                            extText
                        )
                    );
                }
                return result;
            }
        );
    }

    internal async Task<string> ControlGodModeStructure(ClaimsPrincipal user, long structureId, string action)
    {
        await Authorize(user);
        StructureGameMasterCommand cmd = action switch
        {
            "timer5s" => new StructureGameMasterCommand.SetTimer(TimeSpan.FromSeconds(5)),
            "deploy5s" => new StructureGameMasterCommand.SetDeployTimer(TimeSpan.FromSeconds(5)),
            "online" => new StructureGameMasterCommand.SetState(StructureState.ShieldVulnerable),
            "fitting" => new StructureGameMasterCommand.SetState(StructureState.Fitting),
            "unanchor5s" => new StructureGameMasterCommand.SetUnanchoringTimer(TimeSpan.FromSeconds(5)),
            "unanchorCancel" => new StructureGameMasterCommand.CancelUnanchoring(),
            _ => throw new InvalidDataException("不支持的建筑操作。"),
        };
        structureGm.Execute(structureId, cmd);
        string text = action switch
        {
            "timer5s" => "已将当前阶段计时设为 5 秒（请稍候自动推进）",
            "deploy5s" => "已将部署计时设为 5 秒",
            "online" => "已直接设为正常在线状态（护盾脆弱期）",
            "fitting" => "已设为装配无敌期（可放核心与装配）",
            "unanchor5s" => "已将解锚拆除计时设为 5 秒",
            "unanchorCancel" => "已取消解锚",
            _ => "操作已完成",
        };
        return $"建筑 #{structureId}：{text}。";
    }

    internal async Task<string> AdvanceGodModeMoonExtraction(ClaimsPrincipal user, long pilotId, long structureId, string phase)
    {
        await Authorize(user);
        MoonExtractionPhase target = phase switch
        {
            "ready" => MoonExtractionPhase.Ready,
            "mid" => MoonExtractionPhase.Midway,
            "decay" => MoonExtractionPhase.Decay,
            "stop" => MoonExtractionPhase.Stopped,
            _ => throw new InvalidDataException("不支持的月矿阶段。"),
        };
        _ = moonExtractionGm.AdvanceExtraction(pilotId, structureId, target);
        return $"精炼所 #{structureId} 的月矿开采已推进至「{(phase == "ready" ? "可引爆就绪" : phase)}」。";
    }

    private GodModeAttributeRow BuildAttributeRow(int attrId, double baseVal, double? customVal)
    {
        var meta = chineseNames.DogmaAttribute(attrId);
        string en = meta?.EnglishName ?? $"Attribute {attrId}";
        string zh = ResolveChineseAttrName(attrId, meta, en);
        string group = ResolveAttributeGroup(attrId, meta?.CategoryId, en);
        bool isResonance = meta?.UnitId == 108 || en.Contains("Resonance", StringComparison.OrdinalIgnoreCase);
        bool highIsGood = meta?.HighIsGood ?? !isResonance;
        bool recommended = IsRecommendedEditable(attrId, meta, en, customVal.HasValue);
        string unitHint = meta?.UnitId switch
        {
            108 => "承伤倍率（0=满抗）",
            105 => "%",
            109 => "倍率 ×",
            101 => "毫秒 ms",
            102 => "mm",
            104 => "惯性（越小越快）",
            106 => "CPU (tf)",
            107 => "能量栅格 (MW)",
            113 => "HP",
            114 => "电容 (GJ)",
            1 => "米 (m)",
            9 => "m³",
            10 => "m/s",
            11 => "m/s",
            118 => "kg",
            120 => "点",
            122 => "槽位",
            124 => "AU/s",
            128 => "Mbit/s",
            141 => "槽位",
            144 => "AU/s",
            _ => highIsGood ? "越大越强" : "越小越强",
        };
        return new(attrId, zh, en, group, unitHint, highIsGood, isResonance, recommended, baseVal, customVal ?? baseVal, customVal);
    }

    private static string ResolveChineseAttrName(int attrId, DogmaAttributeMeta? meta, string englishName)
    {
        if (meta?.ChineseName is { Length: > 0 } mzh)
        {
            return mzh;
        }
        if (s_zhAttributeFallbacks.TryGetValue(attrId, out string? fb))
        {
            return fb;
        }
        if (englishName.StartsWith("shipBonusRole", StringComparison.OrdinalIgnoreCase))
        {
            return $"船体角色加成 ({englishName})";
        }
        if (englishName.StartsWith("shipBonus", StringComparison.OrdinalIgnoreCase))
        {
            return $"船体技能加成 ({englishName})";
        }
        if (englishName.StartsWith("requiredSkill", StringComparison.OrdinalIgnoreCase))
        {
            return englishName.EndsWith("Level", StringComparison.OrdinalIgnoreCase)
                ? $"前置技能等级需求 ({englishName})"
                : $"前置技能需求 ({englishName})";
        }
        if (englishName.StartsWith("canFitShipGroup", StringComparison.OrdinalIgnoreCase))
        {
            return $"可装配舰船分组 ({englishName})";
        }
        if (englishName.StartsWith("canFitShipType", StringComparison.OrdinalIgnoreCase))
        {
            return $"可装配舰船类型 ({englishName})";
        }
        if (englishName.StartsWith("chargeGroup", StringComparison.OrdinalIgnoreCase))
        {
            return $"可用弹药分组 ({englishName})";
        }
        if (englishName.StartsWith("heatCapacity", StringComparison.OrdinalIgnoreCase))
        {
            return $"过载热容量 ({englishName})";
        }
        if (englishName.StartsWith("heatDissipationRate", StringComparison.OrdinalIgnoreCase))
        {
            return $"过载散热速率 ({englishName})";
        }
        if (englishName.StartsWith("heatAttenuation", StringComparison.OrdinalIgnoreCase))
        {
            return $"过载热衰减 ({englishName})";
        }
        return "";
    }

    private static string ResolveAttributeGroup(int attrId, int? categoryId, string englishName)
    {
        if (attrId == (int)DogmaAttributeId.CalibrationCapacity)
        {
            return "装配与槽位";
        }
        if (attrId == (int)DogmaAttributeId.Mass)
        {
            return "航行与跃迁";
        }
        if (attrId == (int)DogmaAttributeId.CargoCapacity)
        {
            return "货舱与采矿";
        }
        if (englishName.StartsWith("heat", StringComparison.OrdinalIgnoreCase))
        {
            return "过载与热能";
        }
        return categoryId switch
        {
            1 => "装配与槽位",
            2 => "护盾",
            3 => "装甲",
            4 => "结构",
            5 => "电容",
            6 => "锁定与感应",
            17 => "航行与跃迁",
            29 or 30 or 39 => "武器与导弹",
            20 or 21 or 22 or 23 or 24 or 25 or 26 or 27 or 28 or 36 => "电子战与辅助",
            10 or 34 or 38 => "无人机与舰载机",
            40 or 51 => "货舱与采矿",
            52 => "过载与热能",
            37 => "船体加成",
            _ => "其他",
        };
    }

    private static bool IsRecommendedEditable(int attrId, DogmaAttributeMeta? meta, string englishName, bool hasCustomOverride)
    {
        if (hasCustomOverride || attrId is (int)DogmaAttributeId.Mass or (int)DogmaAttributeId.CargoCapacity || s_priorityRank.ContainsKey(attrId))
        {
            return true;
        }
        if (meta?.Published != true)
        {
            return false;
        }
        if (s_hiddenMetadataIds.Contains(attrId))
        {
            return false;
        }
        if (meta.CategoryId is int catId && s_hiddenCategoryIds.Contains(catId))
        {
            return false;
        }
        foreach (string prefix in s_hiddenNamePrefixes)
        {
            if (englishName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    private static string FormatSlotLabel(int flagId)
    {
        if (InventoryDefinitions.IsHighSlot(flagId))
        {
            return $"高槽 #{flagId - (int)InventoryFlag.HighSlot0 + 1}";
        }
        if (InventoryDefinitions.IsMediumSlot(flagId))
        {
            return $"中槽 #{flagId - (int)InventoryFlag.MediumSlot0 + 1}";
        }
        if (InventoryDefinitions.IsLowSlot(flagId))
        {
            return $"低槽 #{flagId - (int)InventoryFlag.LowSlot0 + 1}";
        }
        if (InventoryDefinitions.IsRigSlot(flagId))
        {
            return $"改装件 #{flagId - (int)InventoryFlag.RigSlot0 + 1}";
        }
        if (InventoryDefinitions.IsSubsystemSlot(flagId))
        {
            return $"子系统 #{flagId - (int)InventoryFlag.SubsystemSlot0 + 1}";
        }
        return $"槽位 {flagId}";
    }

    private static string FormatStructureState(StructureState state) => state switch
    {
        StructureState.Unanchored => "未锚定",
        StructureState.Anchoring => "锚定中",
        StructureState.AnchorVulnerable => "锚定脆弱期",
        StructureState.DeployVulnerable => "部署脆弱期",
        StructureState.Fitting => "装配无敌期",
        StructureState.Onlining => "核心上线期",
        StructureState.ShieldVulnerable => "正常在线（护盾）",
        StructureState.ArmorReinforced => "装甲增强中",
        StructureState.ArmorVulnerable => "装甲脆弱期",
        StructureState.HullReinforced => "结构增强中",
        StructureState.HullVulnerable => "结构脆弱期",
        StructureState.FobInvulnerable => "无敌状态",
        _ => state.ToString(),
    };

    private static string? FormatRemaining(long? targetFileTime, long nowFileTime, string label)
    {
        if (targetFileTime is not long target || target <= 0)
        {
            return null;
        }
        long diffTicks = target - nowFileTime;
        if (diffTicks <= 0)
        {
            return $"{label} 已到期";
        }
        var span = TimeSpan.FromTicks(diffTicks);
        return span.TotalDays >= 1
            ? $"{label} 剩 {(int)span.TotalDays}天 {span.Hours}时{span.Minutes}分"
            : span.TotalHours >= 1
                ? $"{label} 剩 {(int)span.TotalHours}时{span.Minutes}分{span.Seconds}秒"
                : $"{label} 剩 {span.Minutes}分{span.Seconds}秒";
    }
}
