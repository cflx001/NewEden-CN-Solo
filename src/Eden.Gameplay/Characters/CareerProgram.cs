namespace Eden.Gameplay.Characters;

public enum CareerPath
{
    Overall,
    Explorer,
    Industrialist,
    Enforcer,
    Soldier,
}

public enum CareerLabel
{
    Alpha = 1,
    Omega = 2,
}

public enum CareerMetric
{
    Points,
    ExploreAgent,
    Entrepreneur,
    Producer,
    EnforcerAgent,
    SoldierAgent,
    Scan,
    Hack,
    Jump,
    Wormhole,
    Sell,
    Salvage,
    Veldspar,
    Scordite,
    Pyroxeres,
    Plagioclase,
    Kernite,
    RefineVeldspar,
    RefineScordite,
    RefinePyroxeres,
    RefinePlagioclase,
    RefineKernite,
    Shuttle,
    Frigate,
    Destroyer,
    Cruiser,
    Copy,
    Material,
    Time,
    Kills,
    Bounty,
    Spend,
    Standing,
    Loyalty,
    Mail,
    Contact,
    Chat,
    Corporation,
    Fleet,
    Pvp,
    Loss,
    Militia,
    Capture,
    Defend,
    Shield,
    Armor,
    FrigateKills,
    DestroyerKills,
    CruiserKills,
    Security,
    Distribution,
    Mining,
    CombatSite,
    GasSite,
    CombatWin,
    LowHack,
    NullHack,
    WormHack,
    HighRegion,
    LowRegion,
    NullRegion,
    Samples,
    Epic,
    AbyssEnter,
    AbyssFinish,
    Challenge,
    Duel,
    Web,
    Drain,
    Neutralize,
    Blueprint,
    Triglavian,
    EpicComplete,
    LoyaltySpent,
    Paint,
    Scramble,
    Disrupt,
    WeaponDisrupt,
    MilitiaKill,
    MilitiaMission,
}

public sealed record CareerGoal(
    int Name,
    int Description,
    CareerPath Path,
    string Group,
    CareerMetric Metric,
    int Target,
    int Points,
    int Isk = 0,
    int SkillPoints = 0,
    int Item = 0
)
{
    // Stable local offer IDs, independent of insertion order and translation.
    public Guid Id => new(Name, 0x3662, 0x4168, 0x91, 0x2d, 0x41, 0x49, 0x52, 0, 0, 1);
}

public sealed record CareerState(CareerGoal Goal, int Progress, long Completed, long Alpha, long Omega);

public interface ICareerProgram
{
    IReadOnlyList<CareerState> Read(long account, long pilot);
    bool Claim(long account, long pilot, Guid id, CareerLabel label);
}

public static class CareerProgram
{
    public const int Graduation = 750;
    public static readonly IReadOnlyList<CareerGoal> Goals = Build();
    public static readonly IReadOnlyDictionary<Guid, CareerGoal> ById = Goals.ToDictionary(g => g.Id);

    // Build 3662168 localization_fsd message pairs and careergoals/client/const group keys.
    // This solo schedule distributes 1000 CP per path over the supported activities.
    private static IReadOnlyList<CareerGoal> Build()
    {
        List<CareerGoal> goals = [];
        CareerPath path = CareerPath.Explorer;
        void Series(string group, CareerMetric metric, int name, int points, params int[] targets)
        {
            for (int i = 0; i < targets.Length; i++)
            {
                goals.Add(new(name + i, name + i + 188, path, group, metric, targets[i], points, 10000 * (i + 1)));
            }
        }
        const string agent = "CareerAgentMissions";
        Series(agent, CareerMetric.ExploreAgent, 601356, 20, 1, 2, 3, 4, 5);
        Series("Scanning", CareerMetric.Scan, 601361, 30, 1, 10, 25, 50);
        Series("Hacking", CareerMetric.Hack, 601365, 20, 1, 5, 10, 15, 25);
        Series("Wormholes", CareerMetric.Wormhole, 601373, 25, 1, 5, 10, 15);
        Series("Navigation", CareerMetric.Jump, 601385, 40, 25, 50, 100);
        Series("AdvancedHacking", CareerMetric.LowHack, 601370, 40, 20);
        Series("AdvancedHacking", CareerMetric.NullHack, 601371, 40, 20);
        Series("AdvancedHacking", CareerMetric.WormHack, 601372, 40, 20);
        Series("GasSites", CareerMetric.GasSite, 601377, 20, 1, 5, 10, 15);
        Series("CombatSites", CareerMetric.CombatSite, 601381, 20, 1, 5, 10, 15);
        Series("AdvancedNavigation", CareerMetric.HighRegion, 601388, 35, 5);
        Series("AdvancedNavigation", CareerMetric.LowRegion, 601389, 35, 5);
        Series("AdvancedNavigation", CareerMetric.NullRegion, 601390, 35, 5);
        Series("ProjectDiscovery", CareerMetric.Samples, 601391, 15, 1, 5, 10, 25, 50);
        path = CareerPath.Industrialist;
        const string industrial = "IndustrialistCareerAgentsMissions";
        Series(industrial, CareerMetric.Entrepreneur, 601396, 20, 2, 4, 6, 8, 10);
        Series(industrial, CareerMetric.Producer, 601401, 20, 2, 4, 6, 8, 10);
        Series("Market", CareerMetric.Sell, 601406, 20, 50000, 100000, 250000, 500000, 1000000);
        Series("Salvage", CareerMetric.Salvage, 601411, 30, 10, 25, 50);
        int[] ore = [49000, 30000, 16000, 14000, 4000];
        for (int i = 0; i < ore.Length; i++)
        {
            Series("ResourceHarvesting", CareerMetric.Veldspar + i, 601414 + i, 30, ore[i]);
            Series("Refining", CareerMetric.RefineVeldspar + i, 601419 + i, 30, ore[i]);
        }
        for (int i = 0; i < 4; i++)
        {
            Series("Manufacturing", CareerMetric.Shuttle + i, 601424 + i, 30, 1);
        }

        Series("Research", CareerMetric.Blueprint, 601438, 15, 1);
        Series("Research", CareerMetric.Copy, 601439, 15, 1);
        Series("Research", CareerMetric.Material, 601440, 30, 1);
        Series("Research", CareerMetric.Time, 601441, 30, 1);
        Series("DistributionAgent", CareerMetric.Distribution, 601428, 10, 1, 5, 10, 15, 20);
        Series("MiningAgent", CareerMetric.Mining, 601433, 10, 1, 5, 10, 15, 20);
        path = CareerPath.Enforcer;
        Series("SecurityAgent", CareerMetric.Security, 601452, 16, 1, 5, 10, 15, 20);
        Series("AbyssalDeadspace", CareerMetric.AbyssEnter, 601457, 10, 1);
        Series("AbyssalDeadspace", CareerMetric.Triglavian, 601460, 10, 30);
        Series("AbyssalDeadspace", CareerMetric.AbyssFinish, 601458, 20, 1, 5);
        Series("CombatSites", CareerMetric.CombatWin, 601470, 20, 5, 15, 25);
        Series("EpicArc", CareerMetric.Epic, 601473, 10, 1, 5, 10, 20);
        Series("EpicArc", CareerMetric.EpicComplete, 601477, 20, 1);
        Series(agent, CareerMetric.EnforcerAgent, 601442, 15, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
        Series("Combat", CareerMetric.Kills, 601461, 30, 100, 150, 200, 250, 300);
        Series("Bounties", CareerMetric.Bounty, 601466, 30, 250000, 500000, 1000000, 5000000);
        Series("Market", CareerMetric.Spend, 601478, 25, 50000, 250000, 500000, 1000000);
        Series("Standings", CareerMetric.Standing, 601482, 25, 10, 25, 50, 100);
        Series("LoyaltyPoints", CareerMetric.Loyalty, 601486, 25, 50, 100, 250, 500);
        Series("LoyaltyPoints", CareerMetric.LoyaltySpent, 601490, 20, 300);
        path = CareerPath.Soldier;
        Series("ElectronicWarfare", CareerMetric.Web, 601506, 10, 300);
        Series("ElectronicWarfare", CareerMetric.Paint, 601507, 10, 300);
        Series("ElectronicWarfare", CareerMetric.Disrupt, 601508, 10, 300);
        Series("ElectronicWarfare", CareerMetric.Scramble, 601509, 10, 300);
        Series("ElectronicWarfare", CareerMetric.WeaponDisrupt, 601510, 10, 300);
        Series("CapacitorWarfare", CareerMetric.Drain, 601518, 10, 50, 100, 250);
        Series("CapacitorWarfare", CareerMetric.Neutralize, 601521, 10, 100, 500, 2000);
        Series("Support", CareerMetric.Shield, 601529, 10, 500, 1000, 2500);
        Series("Support", CareerMetric.Armor, 601532, 10, 500, 1000, 2500);
        Series("Duels", CareerMetric.Challenge, 601540, 20, 1);
        Series("Duels", CareerMetric.Duel, 601541, 20, 5, 10, 15);
        Series(agent, CareerMetric.SoldierAgent, 601491, 20, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
        Series("Social", CareerMetric.Chat, 601501, 30, 1);
        Series("Social", CareerMetric.Fleet, 601502, 30, 1);
        Series("Social", CareerMetric.Corporation, 601503, 30, 1);
        Series("Social", CareerMetric.Mail, 601504, 30, 1);
        Series("Social", CareerMetric.Contact, 601505, 30, 1);
        Series("Combat", CareerMetric.FrigateKills, 601511, 40, 75);
        Series("Combat", CareerMetric.DestroyerKills, 601512, 40, 75);
        Series("Combat", CareerMetric.CruiserKills, 601513, 40, 75);
        Series("PvP", CareerMetric.Pvp, 601514, 20, 2, 3, 4, 5);
        Series("FactionWarfare", CareerMetric.Militia, 601524, 10, 1);
        Series("FactionWarfare", CareerMetric.MilitiaKill, 601525, 10, 1);
        Series("FactionWarfare", CareerMetric.MilitiaMission, 601526, 10, 1);
        Series("FactionWarfare", CareerMetric.Defend, 601527, 10, 1);
        Series("FactionWarfare", CareerMetric.Capture, 601528, 10, 1);
        Series("Destruction", CareerMetric.Loss, 601535, 30, 1, 5, 10, 15, 20);
        // Basic frigates from the empire lines. Local substitutes for unavailable retail SKIN offers.
        int[] ships = [586, 584, 587, 588];
        for (int i = 0; i < 4; i++)
        {
            goals.Add(
                new(
                    602237 + i * 2,
                    602236 + i * 2,
                    (CareerPath)(i + 1),
                    "",
                    CareerMetric.Points,
                    Graduation,
                    0,
                    SkillPoints: 100000,
                    Item: ships[i]
                )
            );
        }

        int[] names = [599619, 602246, 602251, 602253],
            descriptions = [599620, 602248, 602250, 602252];
        for (int i = 0; i < 4; i++)
        {
            goals.Add(
                new(
                    names[i],
                    descriptions[i],
                    CareerPath.Overall,
                    "",
                    CareerMetric.Points,
                    Graduation * (i + 1),
                    0,
                    SkillPoints: 50000 + i * 25000
                )
            );
        }

        return goals.AsReadOnly();
    }
}
