namespace Eden.Gameplay.Flight;

public static class MobileTractorRules
{
    // Build 3662168, group 1250. Keep activation and range values in spacecomponentsbytype.
    public const int GroupId = 1250;
    public const int Standard = 33475;
    public const int Packrat = 33700;
    public const int Magpie = 33702;
    public const int Sanguine = 56701;
    public const int Consortium = 81951;

    public static IReadOnlyList<int> Types { get; } = Array.AsReadOnly<int>([Standard, Packrat, Magpie, Sanguine, Consortium]);

    public static bool Supports(int type) => Types.Contains(type);
}
