namespace Eden.Gameplay.Flight;

// Build 3662168 client/spacecomponentsbytype, groups 1275 and 1276.
public static class MobileUtilityRules
{
    public const int ScanInhibitor = 33589;
    public const int ScanInhibitorGroup = 1275;
    public const int JumpGroup = 1276;
    public const int JumpUnit = 33591;
    public const int LongLifeJumpUnit = 33990;
    public const double InhibitorRange = 30_000;
    public const double WormholeClearance = 75_000;
    public const double JumpAccess = 5_000;
    public const double MaximumMass = 1_000_000_000;
    public const int SpoolMilliseconds = 12_000;

    public static bool JumpDriver(int type) => type is JumpUnit or LongLifeJumpUnit;

    public static bool Supports(int type) => type == ScanInhibitor || JumpDriver(type);

    public static bool Blocked(IEnumerable<SpacePosition> fields, SpacePosition position) =>
        fields.Any(center => center.DistanceTo(position) <= InhibitorRange);
}
