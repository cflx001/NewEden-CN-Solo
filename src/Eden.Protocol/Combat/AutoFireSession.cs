using Eden.Gameplay.Combat;
using Eden.Infrastructure.Registration;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Targeting;

namespace Eden.Protocol.Combat;

// Per connection. Only the opt-in flag survives character selection or a reconnect.
[Injectable(InjectionType.Scoped)]
internal sealed class AutoFireSession(IPilotAutoFire store, TargetingHandler targeting, TimeProvider clock)
{
    private readonly HashSet<long> _held = [];
    private long _lockSession;
    private long _pilot;
    private bool _enabled;

    internal long? Starting { get; set; }
    internal long? Target { get; set; }

    internal bool Enabled(long pilot)
    {
        if (pilot != _pilot)
        {
            _enabled = store.Enabled(pilot);
            if (_pilot != 0)
            {
                Reset();
            }
            _pilot = pilot;
        }
        return _enabled;
    }

    internal void Set(long pilot, bool enabled)
    {
        store.Set(pilot, enabled);
        _pilot = pilot;
        _enabled = enabled;
        Reset();
    }

    private void Reset()
    {
        Target = null;
        _held.Clear();
        _lockSession = targeting.LockSession;
    }

    internal void CheckLocks()
    {
        if (_lockSession != targeting.LockSession || targeting.Acquired.Count == 0)
        {
            Reset();
        }
    }

    internal void Hold(IEnumerable<long> modules)
    {
        CheckLocks();
        _held.UnionWith(modules);
    }

    internal bool Held(long module) => _held.Contains(module);

    internal static bool Ready(PilotCallContext context) =>
        context.Selected
        && context.ControlledStructureId is null
        && context.SafeLogoff is null
        && context.Flight.CanTarget
        && !context.Flight.PreparingWarp
        && !context.Flight.IndustrialProtectionActive;

    internal bool Eligible(PilotCallContext context, long target)
    {
        if (!targeting.IsLocked(target))
        {
            return false;
        }
        if (context.Flight.FindPilotWeaponTarget(target) is not null)
        {
            return store.CanEngagePilot(
                context.Pilot.PilotId,
                target,
                context.Pilot.SystemId,
                clock.GetUtcNow().UtcDateTime.ToFileTimeUtc()
            );
        }
        return context.Flight.VisibleNpcs.Any(n => n.Id == target);
    }

    internal bool CanRepeat(PilotCallContext context, long target, long? launcher = null) =>
        Ready(context)
        && _pilot == context.Pilot.PilotId
        && _enabled
        && _lockSession == targeting.LockSession
        && Target == target
        && Eligible(context, target)
        && (launcher is null || store.Weapons(_pilot, context.Pilot.ShipId).Any(w => w.ModuleId == launcher && w.Turret is null));
}
