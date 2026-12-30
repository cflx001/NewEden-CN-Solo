namespace Eden.Gameplay.Combat;

public sealed record AutoFireWeapon(long ModuleId, WeaponActivation? Turret);

public interface IPilotAutoFire
{
    bool Enabled(long pilotId);
    void Set(long pilotId, bool enabled);
    bool CanEngagePilot(long pilotId, long targetShipId, int systemId, long now);
    IReadOnlyList<AutoFireWeapon> Weapons(long pilotId, long shipId);
}
