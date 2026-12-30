using Eden.Gameplay.Combat;
using Eden.Infrastructure.Registration;
using Eden.Protocol.Chat;
using Eden.Protocol.Development;
using Eden.Protocol.Docking;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Targeting;

namespace Eden.Protocol.Combat;

[Injectable(InjectionType.Scoped)]
internal sealed class AutoFireHandler(
    TimeProvider clock,
    IPilotAutoFire store,
    AutoFireSession session,
    TargetingHandler targeting,
    ModuleActivationHandler modules,
    CombatHandler combat,
    MissileHandler missiles,
    ChatHandler chat,
    AutoHarvest harvest
)
{
    private long? _lastScan;

    internal void ProcessChat(PilotCallContext context)
    {
        foreach (string action in chat.TakeAutoFireCommands())
        {
            try
            {
                Command(context, ["/autofire", action]);
            }
            catch (InvalidDataException)
            {
                context.Notifications.Add(
                    new DeveloperQuickGuide("自动集火指令未执行。请在本地频道输入 !autofire on、off、next 或 status。")
                );
            }
        }
    }

    internal PilotCallResult Command(PilotCallContext context, string[] command)
    {
        long pilot = context.Pilot.PilotId;
        string action = command.Length == 2 ? command[1].ToLowerInvariant() : "status";
        if (command.Length > 2 || action is not ("on" or "off" or "next" or "status"))
        {
            throw new InvalidDataException("使用 /autofire on、off、next 或 status。");
        }
        if (action is "on" or "off")
        {
            SetEnabled(context, action == "on");
        }
        bool enabled = session.Enabled(pilot);
        session.CheckLocks();
        if (action == "next" && enabled && AutoFireSession.Ready(context))
        {
            var choices = targeting.Acquired.Where(id => session.Eligible(context, id)).ToList();
            if (choices.Count > 0)
            {
                long next = choices[(choices.IndexOf(session.Target ?? 0) + 1) % choices.Count];
                if (next != session.Target)
                {
                    Stop(context);
                    session.Target = next;
                    _lastScan = null;
                }
            }
        }
        string state = enabled ? "已开启" : "已关闭";
        string focus = session.Target is long target ? $"当前目标 {target}" : "尚未选定目标";
        context.Notifications.Add(
            new DeveloperQuickGuide(
                $"自动集火{state}　{focus}<br>本地频道 !autofire on 开启或恢复　off 关闭　next 换靶　status 查看<br>"
                    + "炮台和定向导弹按锁定顺序选舰船，采集器和已放出的采矿无人机选择匹配的资源。手动停火后，解除全部锁定再锁定即可恢复。高安绿灯不会自动攻击玩家。"
            )
        );
        return PilotCallResult.None;
    }

    internal void SetEnabled(PilotCallContext context, bool enabled)
    {
        session.Set(context.Pilot.PilotId, enabled);
        harvest.Stop(context);
        Stop(context);
        _lastScan = null;
    }

    private void Stop(PilotCallContext context)
    {
        combat.StopAutoFire(context);
        missiles.StopAutoFire(context);
        session.Target = null;
    }

    // Only the session tick initiates attacks. Never race a pending manual command in the RPC pre-update.
    internal void Advance(PilotCallContext context)
    {
        targeting.Respond(context);
        if (!AutoFireSession.Ready(context) || targeting.Acquired.Count == 0)
        {
            harvest.Stop(context);
            if (session.Target.HasValue)
            {
                Stop(context);
            }
            _lastScan = null;
            return;
        }
        try
        {
            if (!session.Enabled(context.Pilot.PilotId))
            {
                return;
            }
            session.CheckLocks();
            if (
                _lastScan is long previous
                && clock.GetElapsedTime(previous) < TimeSpan.FromSeconds(1)
                && (session.Target is not long active || targeting.IsLocked(active))
            )
            {
                return;
            }
            _lastScan = clock.GetTimestamp();
            harvest.Advance(context);
            if (session.Target is not long current || !session.Eligible(context, current))
            {
                Stop(context);
                foreach (long locked in targeting.Acquired)
                {
                    if (session.Eligible(context, locked))
                    {
                        session.Target = locked;
                        break;
                    }
                }
            }
            if (session.Target is not long target)
            {
                return;
            }
            var pilot = context.Pilot;
            foreach (var weapon in store.Weapons(pilot.PilotId, pilot.ShipId))
            {
                long id = weapon.ModuleId;
                if (session.Held(id) || combat.ActiveEffect(pilot, id) is not null || missiles.ActiveEffect(pilot, id) is not null)
                {
                    continue;
                }
                if (!AutoFireSession.Ready(context) || !targeting.IsLocked(target))
                {
                    break;
                }
                string? effect = weapon.Turret switch
                {
                    WeaponActivation.Laser => CombatWireDefinitions.CivilianWeaponEffect,
                    WeaponActivation.AmmoFed => CombatWireDefinitions.AmmoWeaponEffect,
                    WeaponActivation.Disintegrator => CombatWireDefinitions.DisintegratorEffect,
                    null => MissileHandler.EffectName,
                    _ => null,
                };
                if (effect is null)
                {
                    continue;
                }
                session.Starting = id;
                try
                {
                    // Leave all validation, costs, repeats and pilot notifications to the native activation path.
                    modules.Call(context, "dogmaIM", "Activate", [id, effect, target, (long)int.MaxValue]);
                }
                finally
                {
                    session.Starting = null;
                }
            }
        }
        catch (InvalidDataException)
        {
            // The ship, fit or target can disappear while updating the scene. Fail closed until the next scan.
            Stop(context);
        }
    }
}
