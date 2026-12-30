using Eden.Infrastructure.Registration;
using Eden.Protocol.PilotSessions;

namespace Eden.Protocol.Combat;

// A HUD click only changes the selected character's preference. Activation stays on the normal session tick.
[Injectable(InjectionType.Scoped)]
internal sealed class AutoFireControlHandler(AutoFireHandler fire, AutoFireSession session, Targeting.TargetingHandler targeting)
    : ISelectedPilotCallHandler
{
    public PilotCallResult Call(
        PilotCallContext context,
        string service,
        string method,
        object?[] args,
        Dictionary<string, object?>? keywords = null
    )
    {
        if (service != "edenAutoFire")
        {
            return PilotCallResult.Unsupported;
        }
        long pilot = context.Pilot.PilotId;
        if (args is not [long expected, ..] || expected != pilot || keywords is { Count: > 0 })
        {
            return new PilotCallResult.Failure("Select your current character.");
        }
        if (method == "GetEnabled" && args is [_, long response and >= 0 and <= 12])
        {
            targeting.ConfigureResponse((int)response);
            return session.Enabled(pilot);
        }
        if (method == "GetEnabled" && args.Length == 1)
        {
            return session.Enabled(pilot);
        }
        if (method == "SetEnabled" && args is [_, bool enabled])
        {
            // A retry must not reset a manual hold or interrupt an active cycle.
            if (session.Enabled(pilot) != enabled)
            {
                fire.SetEnabled(context, enabled);
            }
            return session.Enabled(pilot);
        }
        return new PilotCallResult.Failure("Invalid auto-fire setting.");
    }
}
