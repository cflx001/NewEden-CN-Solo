using System.Security.Claims;
using Eden.Data.World.Inventory;
using Eden.Gameplay.Docking;
using Eden.Gameplay.Dogma;
using Eden.Gameplay.Inventory;
using Eden.World.Catalog;
using Eden.World.Fittings;
using Eden.World.Inventory;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;

namespace Eden.Server.Administration;

internal sealed partial class AdministrationOperations
{
    private static readonly (DogmaAttributeId Attr, double DefaultValue)[] s_essentialFlightDefaults =
    [
        (DogmaAttributeId.Mass, 100_000_000),
        (DogmaAttributeId.MaxVelocity, 250),
        (DogmaAttributeId.Agility, 1.5),
        (DogmaAttributeId.BaseWarpSpeed, 3),
        (DogmaAttributeId.WarpSpeedMultiplier, 1),
        (DogmaAttributeId.CapacitorCapacity, 100_000),
        (DogmaAttributeId.CapacitorRechargeTime, 300_000),
        (DogmaAttributeId.CpuOutput, 20_000),
        (DogmaAttributeId.PowerOutput, 100_000),
        (DogmaAttributeId.CalibrationCapacity, 400),
        (DogmaAttributeId.CargoCapacity, 50_000),
        (DogmaAttributeId.DroneCapacity, 500),
        (DogmaAttributeId.DroneBandwidth, 125),
        (DogmaAttributeId.MaxTargetRange, 150_000),
        (DogmaAttributeId.MaxLockedTargets, 10),
        (DogmaAttributeId.ScanResolution, 400),
        (DogmaAttributeId.SignatureRadius, 1500),
        (DogmaAttributeId.ShieldCapacity, 50_000),
        (DogmaAttributeId.ArmorHitPoints, 50_000),
        (DogmaAttributeId.StructureHitPoints, 50_000),
    ];

    private static readonly (DogmaAttributeId Attr, double DefaultValue)[] s_entitySlotDefaults =
    [
        (DogmaAttributeId.HighSlots, 8),
        (DogmaAttributeId.MediumSlots, 8),
        (DogmaAttributeId.LowSlots, 8),
        (DogmaAttributeId.RigSlots, 3),
        (DogmaAttributeId.TurretSlotsLeft, 8),
        (DogmaAttributeId.LauncherSlotsLeft, 8),
    ];

    internal async Task<bool> GetGodModeSupercapitalUnlock(ClaimsPrincipal user)
    {
        await Authorize(user);
        return WorldActionScope.Inspect(database, CustomItemOverrideStore.IsSupercapitalUnlockEnabled);
    }

    internal async Task<string> SetGodModeSupercapitalUnlock(ClaimsPrincipal user, bool enabled)
    {
        await Authorize(user);
        using WorldActionScope scope = new(database, TransactionParticipants.None);
        CustomItemOverrideStore.SetSupercapitalUnlock(scope.World, enabled);
        scope.World.SaveChanges();
        scope.Commit();
        return enabled
            ? "已开启「玩家超旗解锁」：玩家可在普通 NPC 空间站/昇威建筑组装与停靠泰坦、超级航母，并可驾驶旗舰/超旗通过高安星门（AI 与 NPC 不受影响）。"
            : "已恢复原版超旗与旗舰限制。";
    }

    internal async Task<string> SpawnAndAssembleSpecialShip(ClaimsPrincipal user, long pilotId, int typeId, bool boardIfOffline)
    {
        await Authorize(user);
        using WorldActionScope scope = new(database, new(pilots: [pilotId]));
        var world = scope.World;
        using CatalogDbContext db = new(database.CatalogPath);
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var type = db.FittingType(typeId) ?? throw new InvalidDataException($"未知的舰船/实体 TypeID：{typeId}。");
        bool isEntity = type.CategoryId == (int)InventoryCategory.Entity;
        if (type.CategoryId != (int)InventoryCategory.Ship && !isEntity)
        {
            throw new InvalidDataException($"「{FormatItemName(typeId)}」既不是舰船也不是 NPC 实体，无法直接组装。");
        }
        var active = pilot.ActiveShip;
        if (active.Position is not null || active.DockedLocationId <= 0)
        {
            throw new InvalidDataException("请先将角色停靠在空间站或建筑内，再直接组装特殊舰船。");
        }

        string rawName = chineseNames.ItemName(typeId) is { Length: > 0 } zh ? zh : type.Name;
        string shipName = rawName.Length > FleetDefinitions.MaximumShipNameLength
            ? rawName[..FleetDefinitions.MaximumShipNameLength]
            : rawName;

        var ship = world
            .Ships.Add(
                new Ship
                {
                    Id = world.NextItemId(),
                    OwnerId = pilotId,
                    TypeId = typeId,
                    StationId = active.StationId,
                    StructureId = active.StructureId,
                    Name = shipName,
                }
            )
            .Entity;

        var baseAttrs = PilotFittingStore.ReadAttributes(db, typeId).ToDictionary();
        if (type.Mass is double mass && mass > 0)
        {
            baseAttrs[DogmaAttributeId.Mass] = mass;
        }
        if (type.Capacity is double cap && cap > 0)
        {
            baseAttrs[DogmaAttributeId.CargoCapacity] = cap;
        }

        Dictionary<int, double> seeded = [];
        foreach (var (attr, defVal) in s_essentialFlightDefaults)
        {
            if (!baseAttrs.TryGetValue(attr, out double existing) || existing <= 0 || !double.IsFinite(existing))
            {
                seeded[(int)attr] = defVal;
            }
        }
        if (isEntity)
        {
            foreach (var (attr, defVal) in s_entitySlotDefaults)
            {
                if (!baseAttrs.TryGetValue(attr, out double existing) || existing <= 0 || !double.IsFinite(existing))
                {
                    seeded[(int)attr] = defVal;
                }
            }
        }

        CustomItemOverrideStore.Save(world, ship.Id, new(null, seeded, BypassShipRestrictions: true));
        bool online = pilotGate.IsOnline(pilot.AccountId);
        bool boardedNow = false;
        if (!online && boardIfOffline)
        {
            pilot.ActiveShipId = ship.Id;
            boardedNow = true;
        }
        world.SaveChanges();
        scope.Commit();

        string seedNote = seeded.Count > 0 ? $"，并已自动补齐 {seeded.Count} 项缺失的飞行/槽位属性" : "";
        string actionNote = boardedNow
            ? "（角色离线，已直接设为当前驾驶舰船，下次登录即可试飞）"
            : "。请在游戏内打开舰船机库右键「激活舰船」（已自动免除隐藏技能与超旗/特效限制）";
        return $"已直接组装特殊舰船「{FormatItemName(typeId)}」（舰船 ID #{ship.Id}）{seedNote}{actionNote}。";
    }

    internal async Task<string> EmergencySwitchToSafeShip(ClaimsPrincipal user, long pilotId)
    {
        await Authorize(user);
        long accountId = WorldActionScope.Inspect(
            database,
            world => (world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。")).AccountId
        );
        if (pilotGate.IsOnline(accountId))
        {
            throw new InvalidDataException("请先完全退出游戏客户端后再执行「紧急切回安全舰船」，以防客户端状态错位。");
        }

        using WorldActionScope scope = new(database, new(pilots: [pilotId]));
        var world = scope.World;
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var active = pilot.ActiveShip;
        long currentDock = active.DockedLocationId;

        var safeShips = world
            .Filter<Ship>(s => s.OwnerId == pilotId && s.Position == null && s.StoredInId == null && s.Id != active.Id)
            .AsEnumerable()
            .Where(s =>
                catalog.Items.TryGetValue(s.TypeId, out var def)
                && def.CategoryId == (int)InventoryCategory.Ship
                && !CustomItemOverrideStore.BypassesRestrictions(world, s.Id)
            )
            .OrderByDescending(s => s.DockedLocationId == currentDock && currentDock > 0)
            .ThenBy(s => s.Id)
            .ToArray();

        Ship target;
        if (safeShips.Length > 0)
        {
            target = safeShips[0];
        }
        else
        {
            int stationId = active.StationId > 0 ? active.StationId : 60003760;
            long? structureId = active.StationId > 0 ? active.StructureId : null;
            target = world
                .Ships.Add(
                    new Ship
                    {
                        Id = world.NextItemId(),
                        OwnerId = pilotId,
                        TypeId = FleetDefinitions.CapsuleType,
                        StationId = stationId,
                        StructureId = structureId,
                        Name = "应急太空舱",
                    }
                )
                .Entity;
        }
        pilot.ActiveShipId = target.Id;
        world.SaveChanges();
        scope.Commit();

        string locName = target.StationId > 0 && catalog.StationNames.TryGetValue(target.StationId, out string? sn)
            ? sn
            : $"空间站/建筑 {target.DockedLocationId}";
        return $"已将「{pilot.Name}」安全切回「{target.Name}」（{FormatItemName(target.TypeId)}，#{target.Id}），位于「{locName}」。现在可以重新登录游戏。";
    }

    internal async Task<string> ForceBoardShipOffline(ClaimsPrincipal user, long pilotId, long shipId)
    {
        await Authorize(user);
        long accountId = WorldActionScope.Inspect(
            database,
            world => (world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。")).AccountId
        );
        if (pilotGate.IsOnline(accountId))
        {
            throw new InvalidDataException("请先完全退出游戏客户端后再执行「离线强制登舰」，以防客户端状态错位。");
        }

        using WorldActionScope scope = new(database, new(pilots: [pilotId], ships: [shipId]));
        var world = scope.World;
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("找不到指定的玩家角色。");
        var ship = world.Ships.Find(shipId) ?? throw new InvalidDataException("找不到指定的舰船。");
        if (ship.OwnerId != pilotId || ship.Position is not null || ship.StoredInId is not null || ship.DockedLocationId <= 0)
        {
            throw new InvalidDataException("只能强制登上该角色拥有、已停靠且未装进舰船维护舱的舰船。");
        }
        pilot.ActiveShipId = ship.Id;
        world.SaveChanges();
        scope.Commit();

        return $"已将「{pilot.Name}」的当前座驾强制切换为「{ship.Name}」（{FormatItemName(ship.TypeId)}，#{ship.Id}）。重新登录游戏即可尝试驾驶；若客户端出现异常，退出游戏后点第 9 节「紧急切回安全舰船」即可恢复。";
    }
}
