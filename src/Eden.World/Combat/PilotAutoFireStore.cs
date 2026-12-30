using Eden.Data.Catalog;
using Eden.Data.World.Characters;
using Eden.Data.World.Inventory;
using Eden.Gameplay.Characters;
using Eden.Gameplay.Combat;
using Eden.Gameplay.Docking;
using Eden.Gameplay.Dogma;
using Eden.Gameplay.Inventory;
using Eden.Infrastructure.Registration;
using Eden.World.Ammunition;
using Eden.World.Catalog;
using Eden.World.Characters;
using Eden.World.Combat.Weapons;
using Eden.World.Fittings;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;

namespace Eden.World.Combat;

[Injectable]
internal sealed class PilotAutoFireStore(WorldDatabase database) : IPilotAutoFire
{
    internal const string Setting = "eden.autoFire";

    public bool Enabled(long pilotId) =>
        WorldActionScope.Inspect(
            database,
            world => PilotCharacterSettingsStore.Read(world, pilotId, Setting)?.Value is CharacterSettingValue.Text { Value: "1" }
        );

    public void Set(long pilotId, bool enabled)
    {
        using WorldActionScope transaction = new(database, new(pilots: [pilotId]));
        PilotCharacterSettingsStore.Save(transaction.World, pilotId, new(Setting, new CharacterSettingValue.Text(enabled ? "1" : "0")));
        transaction.Commit();
    }

    public bool CanEngagePilot(long pilotId, long targetShipId, int systemId, long now) =>
        WorldActionScope.Inspect(
            database,
            world =>
            {
                var source = world.Pilots.Find(pilotId);
                var victim = world.Filter<Pilot>(p => p.ActiveShipId == targetShipId).SingleOrDefault();
                if (source?.ActiveShip.Position is null || victim?.ActiveShip.Position is null || victim.Id == pilotId)
                {
                    return false;
                }
                using CatalogDbContext catalog = new(database.CatalogPath);
                if (
                    CrimewatchPersistence.System(catalog, source.ActiveShip) != systemId
                    || CrimewatchPersistence.System(catalog, victim.ActiveShip) != systemId
                )
                {
                    return false;
                }
                // Even a legal engagement requires a manual click under full high-sec safety.
                if (
                    CrimewatchPersistence.Security(catalog, systemId) >= CrimewatchRules.HighSecurity
                    && (
                        source.SafetyLevel == ShipSafetyLevel.Full
                        || world.Set<Account>().Find(source.AccountId)!.GradeAt(now) == AccountCloneGrade.Alpha
                    )
                )
                {
                    return false;
                }
                // Advisory only. The paying transaction checks again against its own current snapshot.
                try
                {
                    CrimewatchPersistence.CheckPlayer(world, catalog, source, victim, systemId, now);
                    return true;
                }
                catch (InvalidDataException)
                {
                    return false;
                }
            }
        );

    public IReadOnlyList<AutoFireWeapon> Weapons(long pilotId, long shipId) =>
        WorldActionScope.Inspect(
            database,
            world =>
            {
                List<AutoFireWeapon> weapons = [];
                if (world.Pilots.Find(pilotId)?.ActiveShipId != shipId)
                {
                    return weapons;
                }
                using CatalogDbContext catalog = new(database.CatalogPath);
                var slaves = PilotWeaponBankStore.Read(world, shipId).SelectMany(b => b.SlaveIds).ToHashSet();
                var modules = world.Filter<OwnedItem>(i => i.OwnerId == pilotId && i.LocationId == shipId && i.Singleton && i.Online);
                foreach (var module in modules.OrderBy(i => i.FlagId))
                {
                    if (!InventoryDefinitions.IsHighSlot(module.FlagId) || slaves.Contains(module.Id))
                    {
                        continue;
                    }
                    if (module.TypeId == (int)CombatWeaponType.CivilianGatlingRailgun)
                    {
                        weapons.Add(new(module.Id, WeaponActivation.Laser));
                        continue;
                    }
                    int group = catalog.FittingType(module.TypeId)?.GroupId ?? 0;
                    // Only directed fire. Chain lightning, fireworks and auto-acquiring rounds pick other targets or effects.
                    if (
                        group
                            is CombatDefinitions.VortonGroup
                                or (int)MissileLauncherGroup.Festival
                                or (int)MissileLauncherGroup.BreacherPod
                        || !WeaponCatalog.Supported(catalog, module.TypeId, group)
                        || PilotAmmunitionStore.Contents(world, module.Id) is not { Quantity: > 0 } charge
                    )
                    {
                        continue;
                    }
                    if (MissileDefinitions.LauncherGroups.Contains(group))
                    {
                        if (FittingCatalog.DefaultEffect(catalog, charge.TypeId) != DogmaEffect.AutoTargetingMissile)
                        {
                            weapons.Add(new(module.Id, null));
                        }
                        continue;
                    }
                    weapons.Add(new(module.Id, AdvancedWeaponRules.Activation(AdvancedWeaponRules.Effect(group, true))));
                }
                return weapons;
            }
        );
}
