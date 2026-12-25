using Eden.Data.World.Combat;
using Eden.Data.World.Combat.Npcs;
using Eden.Data.World.Fittings;
using Eden.Data.World.Propulsion;
using Eden.Data.World.Repair;
using Eden.Gameplay.Propulsion;

namespace Eden.World.Runtime.Economy;

internal sealed partial class EconomyTransaction
{
    internal ActiveFittedModule[] ActiveFitModules(long ship) =>
        FitEffectRows<ActiveFittedModule, EconomyActiveFittedModule>(
            nameof(ActiveFittedModule.ShipId),
            ship,
            static (row, id) => row.ShipId == id,
            static (row, id) => row.ShipId == id
        );

    internal WorldTackle[] TackleOnShip(long ship)
    {
        var rows = (EconomySet<WorldTackle, EconomyWorldTackle>)Set<WorldTackle>();
        var targets = rows.IndexedKeys(nameof(WorldTackle.TargetId), ship);
        if (targets.Count == 0 && rows.Materializations == 0)
        {
            return [];
        }
        var shipTargets = rows.IndexedKeys(nameof(WorldTackle.TargetKind), TackleTargetKind.Ship);
        // Match the candidate order of the original expression query.
        return rows.SelectIndexedRows(
            targets.Count <= shipTargets.Count ? targets : shipTargets,
            row => row.TargetId == ship && row.TargetKind == TackleTargetKind.Ship,
            row => row.TargetId == ship && row.TargetKind == TackleTargetKind.Ship
        );
    }

    internal WorldNpcEwar[] NpcEwarOnShip(long ship) =>
        FitEffectRows<WorldNpcEwar, EconomyWorldNpcEwar>(
            nameof(WorldNpcEwar.TargetShipId),
            ship,
            static (row, id) => row.TargetShipId == id && row.AppliedJson is not null,
            static (row, id) => row.TargetShipId == id && row.AppliedJson is not null
        );

    internal WorldPlayerEwar[] PlayerEwarOnTarget(long target) =>
        FitEffectRows<WorldPlayerEwar, EconomyWorldPlayerEwar>(
            nameof(WorldPlayerEwar.TargetId),
            target,
            static (row, id) => row.TargetId == id,
            static (row, id) => row.TargetId == id
        );

    internal WorldRemoteAssistance[] RemoteAssistanceOnShip(long ship) =>
        FitEffectRows<WorldRemoteAssistance, EconomyWorldRemoteAssistance>(
            nameof(WorldRemoteAssistance.TargetId),
            ship,
            static (row, id) => row.TargetId == id,
            static (row, id) => row.TargetId == id
        );

    private TRow[] FitEffectRows<TRow, TState>(
        string index,
        long target,
        Func<TState, long, bool> matchState,
        Func<TRow, long, bool> matchRow
    )
        where TRow : class
        where TState : class
    {
        var rows = (EconomySet<TRow, TState>)Set<TRow>();
        var candidates = rows.IndexedKeys(index, target);
        return candidates.Count == 0 && rows.Materializations == 0
            ? []
            : rows.SelectIndexedRows(candidates, row => matchState(row, target), row => matchRow(row, target));
    }
}
