using Eden.Gameplay.Combat;

namespace Eden.World.Runtime.Combat;

internal sealed class LiveAggressionIndex
{
    private readonly ResidentMap<long, LiveAggression> _byNpc;
    private readonly ResidentMap<long, ResidentSet<long>> _byTarget;

    internal LiveAggressionIndex(Dictionary<long, LiveAggression> rows)
    {
        _byNpc = rows;
        // The hydrated image is already committed, even when the first lookup
        // occurs inside a resident operation that later has to retry.
        Dictionary<long, HashSet<long>> targets = [];
        foreach (var row in rows.Values)
        {
            if (!targets.TryGetValue(row.ShipId, out var members))
            {
                members = [];
                targets.Add(row.ShipId, members);
            }
            members.Add(row.NpcId);
        }
        _byTarget = targets.ToDictionary(target => target.Key, target => (ResidentSet<long>)target.Value);
    }

    internal IReadOnlyDictionary<long, LiveAggression> ByNpc => _byNpc;
    internal ICollection<LiveAggression> Values => _byNpc.Values;
    internal int Count => _byNpc.Count;

    internal LiveAggression this[long npcId]
    {
        get => _byNpc[npcId];
        set
        {
            var previous = _byNpc.GetValueOrDefault(npcId);
            if (previous?.ShipId != value.ShipId)
            {
                if (previous is not null)
                {
                    RemoveFromTarget(previous.ShipId, npcId);
                }
                if (!_byTarget.TryGetValue(value.ShipId, out var members))
                {
                    members = [];
                    _byTarget.Add(value.ShipId, members);
                }
                members.Add(npcId);
            }
            _byNpc[npcId] = value;
        }
    }

    internal bool ContainsKey(long npcId) => _byNpc.ContainsKey(npcId);

    internal LiveAggression? GetValueOrDefault(long npcId) => _byNpc.GetValueOrDefault(npcId);

    internal bool TryGetValue(long npcId, out LiveAggression row) => _byNpc.TryGetValue(npcId, out row);

    internal IReadOnlyCollection<long> Targeting(long shipId) => _byTarget.TryGetValue(shipId, out var members) ? members : [];

    internal bool HasTarget(long shipId) => _byTarget.ContainsKey(shipId);

    internal void Remove(long npcId)
    {
        if (_byNpc.Remove(npcId, out var removed))
        {
            RemoveFromTarget(removed.ShipId, npcId);
        }
    }

    private void RemoveFromTarget(long shipId, long npcId)
    {
        var members = _byTarget[shipId];
        members.Remove(npcId);
        if (members.Count == 0)
        {
            _byTarget.Remove(shipId);
        }
    }
}
