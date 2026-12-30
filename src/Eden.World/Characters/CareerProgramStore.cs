using System.Text.Json;
using Eden.Data.World.Agents;
using Eden.Data.World.Characters;
using Eden.Data.World.Chat;
using Eden.Data.World.Combat;
using Eden.Data.World.FactionWarfare;
using Eden.Data.World.Industry;
using Eden.Data.World.Inventory;
using Eden.Data.World.Mail;
using Eden.Data.World.Market;
using Eden.Data.World.Mining;
using Eden.Data.World.Redemption;
using Eden.Data.World.Skills;
using Eden.Gameplay.Agents;
using Eden.Gameplay.Characters;
using Eden.Gameplay.Corporations;
using Eden.Gameplay.Exploration;
using Eden.Gameplay.Industry;
using Eden.Gameplay.Market;
using Eden.Infrastructure.Registration;
using Eden.World.Agents;
using Eden.World.Catalog;
using Eden.World.Runtime;
using Eden.World.Runtime.Economy;
using Eden.World.Skills;
using Eden.World.Storage;
using M = Eden.Gameplay.Characters.CareerMetric;

namespace Eden.World.Characters;

[Injectable]
internal sealed class CareerProgramStore(
    WorldDatabase database,
    TimeProvider clock,
    INpcDirectory directory,
    Eden.Gameplay.Fleets.ICooperativeFleets fleets
) : ICareerProgram
{
    private sealed class Ledger
    {
        public Dictionary<M, HashSet<long>> Seen { get; set; } = [];

        public void Visit(M key, long site, int limit)
        {
            if (!Seen.TryGetValue(key, out var set))
            {
                Seen[key] = set = [];
            }

            if (set.Count < limit && set.Add(site))
            {
                Observe(key, set.Count);
            }
        }

        public Dictionary<M, long> Counters { get; set; } = [];
        public Dictionary<int, long> Completed { get; set; } = [];
        public Dictionary<int, long> Alpha { get; set; } = [];
        public Dictionary<int, long> Omega { get; set; } = [];

        public void Observe(M metric, long value)
        {
            if (value > Counters.GetValueOrDefault(metric))
            {
                Counters[metric] = value;
            }
        }

        public void Add(M metric, long amount)
        {
            if (amount > 0)
            {
                Counters[metric] = Math.Min(int.MaxValue, Counters.GetValueOrDefault(metric) + Math.Min(amount, int.MaxValue));
            }
        }
    }

    private ResidentEconomy Economy => LiveWorld.Find(database.Path)?.Economy ?? throw new InvalidOperationException("No resident world.");

    private static Ledger Load(WorldAction world, long id) =>
        JsonSerializer.Deserialize<Ledger>(world.Set<SavedCareerProgram>().Find(id)?.Payload ?? "{}")
        ?? throw new InvalidDataException("Missing AIR progress.");

    private static void Save(WorldAction world, long id, Ledger ledger)
    {
        var row = world.Set<SavedCareerProgram>().Find(id) ?? world.Add(new SavedCareerProgram { PilotId = id }).Entity;
        var payload = JsonSerializer.Serialize(ledger);
        if (row.Payload != payload)
        {
            row.Payload = payload;
        }
    }

    internal static void Increment(WorldAction world, long id, M metric, long count)
    {
        if (count <= 0 || world.Pilots.Find(id) is not { AccountId: > 0 })
        {
            return;
        }

        var ledger = Load(world, id);
        ledger.Add(metric, count);
        Save(world, id, ledger);
    }

    // Base ore type IDs from the pinned item catalog, in CareerMetric order.
    private static readonly int[] Ores = [1230, 1228, 1224, 18, 20];

    internal static void Jump(WorldAction world, CatalogDbContext catalog, long pilot, int system)
    {
        var ledger = Load(world, pilot);
        ledger.Add(M.Jump, 1);
        if (
            catalog.FindSystem(system) is { } location
            && catalog.Read(CatalogData.Client.Systems, (long)system)?.SecurityStatus is double security
        )
        {
            ledger.Visit(
                security >= 0.45 ? M.HighRegion
                    : security > 0 ? M.LowRegion
                    : M.NullRegion,
                location.RegionId,
                5
            );
        }

        Save(world, pilot, ledger);
    }

    internal static void Site(WorldAction world, long pilot, long site)
    {
        if (pilot <= 0 || world.Pilots.Find(pilot) is not { AccountId: > 0 })
        {
            return;
        }

        var ledger = Load(world, pilot);
        ledger.Visit(M.CombatSite, site, 15);
        Save(world, pilot, ledger);
    }

    internal static void Refine(WorldAction world, long id, int type, long quantity)
    {
        int index = Array.IndexOf(Ores, type);
        if (index >= 0)
        {
            Increment(world, id, M.RefineVeldspar + index, quantity);
        }
    }

    internal static void Record(WorldAction world, CatalogDbContext catalog, ProjectContribution action)
    {
        if (
            action.Kind
                is not (
                    ProjectContributionKind.ScanSignature
                    or ProjectContributionKind.SalvageWreck
                    or ProjectContributionKind.HarvestGas
                    or ProjectContributionKind.HackContainer
                    or ProjectContributionKind.KillNpc
                )
            || action.Quantity <= 0
        )
        {
            return;
        }

        long id = action.CharacterId;
        if (world.Pilots.Find(id) is not { AccountId: > 0 } pilot)
        {
            return;
        }

        var ledger = Load(world, id);
        switch (action.Kind)
        {
            case ProjectContributionKind.ScanSignature:
                ledger.Visit(M.Scan, action.TargetId, 50);
                if (action.VariantId == WormholeRules.StrengthAttribute)
                {
                    ledger.Visit(M.Wormhole, action.TargetId, 15);
                }

                break;
            case ProjectContributionKind.HarvestGas:
                ledger.Visit(M.GasSite, action.TargetId, 15);
                break;
            case ProjectContributionKind.HackContainer:
                if (WormholeRules.IsWormholeSystem(action.SolarSystemId))
                {
                    ledger.Add(M.WormHack, 1);
                }
                else if (
                    catalog.Read(CatalogData.Client.Systems, (long)action.SolarSystemId)?.SecurityStatus is double security
                    && security < 0.45
                )
                {
                    ledger.Add(security > 0 ? M.LowHack : M.NullHack, 1);
                }

                ledger.Add(M.Hack, 1);
                break;
            case ProjectContributionKind.SalvageWreck:
                ledger.Add(M.Salvage, 1);
                break;
            case ProjectContributionKind.KillNpc:
                ledger.Add(M.Kills, 1);
                if (action.TargetFactionId == 500026)
                {
                    ledger.Add(M.Triglavian, 1);
                }
                if (world.Set<Ship>().Find(pilot.ActiveShipId) is { } ship)
                {
                    switch (catalog.FittingType(ship.TypeId)?.GroupId)
                    {
                        case 25:
                            ledger.Add(M.FrigateKills, 1);
                            break;
                        case 420:
                            ledger.Add(M.DestroyerKills, 1);
                            break;
                        case 26:
                            ledger.Add(M.CruiserKills, 1);
                            break;
                    }
                }
                break;
        }
        Save(world, id, ledger);
    }

    private void History(WorldAction world, CatalogDbContext catalog, Pilot pilot, Ledger data)
    {
        long id = pilot.Id;
        Dictionary<M, int> missions = [];
        data.Observe(M.Samples, world.Set<Eden.Data.World.Exploration.SavedDiscoveryProgress>().Find(id)?.State.Submitted ?? 0);
        foreach (var row in world.Filter<SavedMission>(x => x.PilotId == id && x.State == MissionState.Completed))
        {
            var chain = CareerMissionCatalog.Find(row.MissionId)?.Chain;
            if (chain is null)
            {
                if (
                    EpicArcCatalog.Find(row.MissionId)?.EpicArcId is int arc
                    && EpicArcCatalog.RequireArc(catalog, arc).Nodes.GetValueOrDefault(row.MissionId) is { Successors.IsEmpty: true }
                )
                {
                    data.Observe(M.EpicComplete, 1);
                }
                if (row.Level == 1 && directory.Agent(row.AgentId)?.Type == AgentType.FactionalWarfare)
                {
                    data.Observe(M.MilitiaMission, 1);
                }
                M? kind =
                    EpicArcCatalog.Find(row.MissionId) != null
                        ? M.Epic
                        : directory.Agent(row.AgentId)?.DivisionId switch
                        {
                            MissionRules.SecurityDivision when row.Level == 1 => M.Security,
                            MissionRules.DistributionDivision => M.Distribution,
                            MissionRules.MiningDivision => M.Mining,
                            _ => null,
                        };
                if (kind is { } key)
                {
                    data.Observe(key, missions[key] = missions.GetValueOrDefault(key) + 1);
                }

                continue;
            }
            // Empire-specific roots from career-missions-3662168.json.
            M? metric = chain.RootMissionId switch
            {
                3096 or 3201 or 3203 or 3205 => M.Entrepreneur,
                3166 or 3168 or 3234 or 3244 => M.Producer,
                3120 or 3121 or 3122 or 3123 => M.EnforcerAgent,
                14990 or 14997 or 14998 or 14999 => M.ExploreAgent,
                15102 or 15103 or 15104 or 15105 => M.SoldierAgent,
                _ => null,
            };
            int step = 1;
            while (chain.PreviousMissionId > 0 && step < 10 && CareerMissionCatalog.Find(chain.PreviousMissionId)?.Chain is { } prev)
            {
                chain = prev;
                step++;
            }
            if (metric.HasValue)
            {
                data.Observe(metric.Value, step);
            }
        }
        long[] totals = new long[Ores.Length];
        foreach (var row in world.Filter<SavedPersonalMiningLog>(x => x.PilotId == id))
        {
            int index = Array.IndexOf(Ores, row.TypeId);
            if (index >= 0)
            {
                totals[index] += row.Quantity;
            }
        }
        for (int i = 0; i < totals.Length; i++)
        {
            data.Observe(M.Veldspar + i, totals[i]);
        }

        decimal spent = 0,
            sold = 0;
        foreach (var trade in world.Filter<MarketExecution>(x => x.PilotId == id && x.CorporationId == null))
        {
            decimal value = (decimal)trade.PriceCents * trade.Quantity;
            if (trade.IsBuy)
            {
                spent += value;
                if (
                    !data.Counters.ContainsKey(M.Blueprint)
                    && catalog.FittingType(trade.TypeId)?.CategoryId == (int)Eden.Gameplay.Inventory.InventoryCategory.Blueprint
                )
                {
                    data.Observe(M.Blueprint, 1);
                }
            }
            else
            {
                sold += value;
            }
        }
        data.Observe(M.Spend, (long)Math.Min(int.MaxValue, spent / 100));
        data.Observe(M.Sell, (long)Math.Min(int.MaxValue, sold / 100));
        foreach (var job in world.Filter<IndustryJob>(x => x.PilotId == id && x.Status == IndustryJobStatus.Delivered))
        {
            M? metric = job.Activity switch
            {
                IndustryActivity.Copying => M.Copy,
                IndustryActivity.ResearchMaterial => M.Material,
                IndustryActivity.ResearchTime => M.Time,
                IndustryActivity.Manufacturing => catalog.FittingType(job.ProductTypeId)?.GroupId switch
                {
                    31 => M.Shuttle,
                    25 => M.Frigate,
                    420 => M.Destroyer,
                    26 => M.Cruiser,
                    _ => null,
                },
                _ => null,
            };
            if (metric.HasValue)
            {
                data.Observe(metric.Value, 1);
            }
        }
        long bounty = 0,
            kills = 0;
        foreach (var payment in world.Filter<NpcBounty>(x => x.PilotId == id))
        {
            bounty += payment.AmountCents;
            kills += payment.Breakdown?.Counts.Values.Sum() ?? 1;
        }
        data.Observe(M.Kills, kills);
        data.Observe(
            M.MilitiaKill,
            world.Set<SavedMilitiaStatistics>().Find((int)Eden.Gameplay.FactionWarfare.MilitiaStatisticOwner.Pilot, id)?.Kills ?? 0
        );
        data.Observe(M.Bounty, bounty / 100);
        data.Observe(M.Loyalty, world.Filter<SavedLoyaltyBalance>(x => x.PilotId == id).AsEnumerable().Sum(x => x.Points));
        foreach (var row in world.Filter<SavedStandingTransaction>(x => x.PilotId == id && x.SourceId >= 1000000 && x.SourceId < 2000000))
        {
            data.Observe(M.Standing, (long)Math.Floor(row.After * 100));
        }

        data.Observe(M.Pvp, world.Filter<ShipLoss>(x => x.AttackerPilotId == id && x.PilotId != id).Count());
        data.Observe(M.Loss, world.Filter<ShipLoss>(x => x.PilotId == id).Count());
        if (world.Filter<SavedMail>(x => x.SenderId == id).Any())
        {
            data.Observe(M.Mail, 1);
        }

        if (world.Filter<SavedContact>(x => x.PilotId == id).Any())
        {
            data.Observe(M.Contact, 1);
        }

        if (world.Filter<SavedChatHistory>(x => true).AsEnumerable().Any(x => x.Entries.Any(e => e.SenderId == id)))
        {
            data.Observe(M.Chat, 1);
        }

        if (pilot.CorporationId >= 2000000)
        {
            data.Observe(M.Corporation, 1);
        }

        if (world.Set<SavedMilitiaEnlistment>().Find(id)?.DirectFaction != null)
        {
            data.Observe(M.Militia, 1);
        }
    }

    private static Pilot Owner(WorldAction world, long account, long id)
    {
        if (
            account <= 0
            || id <= 0
            || world.Pilots.Find(id) is not { } pilot
            || pilot.AccountId != account
            || world.Set<SavedCharacterDeletion>().Find(id)?.DeletedAt != null
        )
        {
            throw new UnauthorizedAccessException();
        }

        return pilot;
    }

    public IReadOnlyList<CareerState> Read(long account, long pilot)
    {
        bool member = fleets.Membership(pilot) is not null;
        using CatalogDbContext catalog = new(database.CatalogPath);
        using var world = Economy.Begin(new(pilots: [pilot]));
        var owner = Owner(world, account, pilot);
        var ledger = Load(world, pilot);
        if (member)
        {
            ledger.Observe(M.Fleet, 1);
        }
        History(world, catalog, owner, ledger);
        long now = clock.GetUtcNow().UtcDateTime.ToFileTimeUtc();
        int[] totals = new int[5];
        List<CareerState> states = [];
        foreach (var goal in CareerProgram.Goals)
        {
            int progress =
                goal.Metric == M.Points
                    ? totals[(int)goal.Path]
                    : (int)Math.Min(goal.Target, ledger.Counters.GetValueOrDefault(goal.Metric));
            if (progress >= goal.Target)
            {
                ledger.Completed.TryAdd(goal.Name, now);
                totals[(int)goal.Path] += goal.Points;
                totals[0] += goal.Points;
            }
            states.Add(
                new(
                    goal,
                    progress,
                    ledger.Completed.GetValueOrDefault(goal.Name),
                    ledger.Alpha.GetValueOrDefault(goal.Name),
                    ledger.Omega.GetValueOrDefault(goal.Name)
                )
            );
        }
        Save(world, pilot, ledger);
        world.Commit();
        return states;
    }

    public bool Claim(long account, long pilot, Guid id, CareerLabel label)
    {
        if (!CareerProgram.ById.TryGetValue(id, out var goal) || label is not (CareerLabel.Alpha or CareerLabel.Omega))
        {
            return false;
        }

        using var world = Economy.Begin(new(pilots: [pilot]));
        Owner(world, account, pilot);
        var ledger = Load(world, pilot);
        long now = clock.GetUtcNow().UtcDateTime.ToFileTimeUtc();
        if (!ledger.Completed.ContainsKey(goal.Name))
        {
            return false;
        }

        bool omega = label == CareerLabel.Omega;
        if (omega && (goal.SkillPoints == 0 || world.Set<Account>().Find(account)?.OmegaAvailableUntil is not long expiry || expiry <= now))
        {
            return false;
        }

        if (!(omega ? ledger.Omega : ledger.Alpha).TryAdd(goal.Name, now))
        {
            return false;
        }

        if (goal.Isk > 0)
        {
            var wallet = world.Set<PilotWallet>().Find(pilot) ?? world.Add(new PilotWallet { PilotId = pilot }).Entity;
            long amount = goal.Isk * 100L;
            wallet.Cents = checked(wallet.Cents + amount);
            world.Add(
                new SavedMarketPayment
                {
                    PilotId = pilot,
                    CounterpartyId = 1000125,
                    Kind = WalletEntryType.LoginMilestoneReward,
                    AmountCents = amount,
                    BalanceCents = wallet.Cents,
                    Time = now,
                }
            );
        }
        if (goal.SkillPoints > 0)
        {
            PilotTrainingStore.CreditSilentFreePoints(world, pilot, goal.SkillPoints);
            var points = world.Set<SavedFreeSkillPoints>().Find(pilot)!;
            points.Revision = checked(points.Revision + 1);
        }
        if (!omega && goal.Item > 0)
        {
            world.Add(
                new SavedRedeemToken
                {
                    AccountId = account,
                    Reference = $"air:{pilot}:{goal.Name}",
                    TypeId = goal.Item,
                    Quantity = 1,
                    Label = "AIR 职业计划",
                    Description = "职业路线毕业奖励",
                    CreatedAt = now,
                }
            );
        }

        Save(world, pilot, ledger);
        world.Commit();
        return true;
    }
}
