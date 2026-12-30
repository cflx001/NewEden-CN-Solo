using System.Collections.Concurrent;
using Eden.Gameplay.Loot;

namespace Eden.World.Runtime;

// The maintenance worker spans systems. Only the visual projection is transient, positions commit with the cargo.
internal sealed class MobileTractorBeams
{
    private sealed record Beam(long Target, TractorMotion Motion, long Until);

    private readonly ConcurrentDictionary<long, Beam> _beams = new();

    internal void Expire(long now)
    {
        foreach (var pair in _beams)
        {
            if (pair.Value.Until <= now)
            {
                _beams.TryRemove(pair);
            }
        }
    }

    internal bool Pulling(long unit, long target) => _beams.TryGetValue(unit, out var beam) && beam.Target == target;

    internal void Stop(long unit) => _beams.TryRemove(unit, out _);

    internal void Start(long target, TractorMotion motion, long now) =>
        _beams[motion.UnitId] = new(target, motion, now + 3 * TimeSpan.TicksPerSecond);

    internal IReadOnlyList<WreckContact> Apply(IReadOnlyList<WreckContact> contacts, long now)
    {
        if (_beams.IsEmpty || contacts.Count == 0)
        {
            return contacts;
        }
        WreckContact[]? updated = null;
        foreach (var (_, beam) in _beams)
        {
            if (beam.Until <= now)
            {
                continue;
            }
            for (int i = 0; i < contacts.Count; i++)
            {
                if (contacts[i].Id == beam.Target)
                {
                    updated ??= contacts.ToArray();
                    updated[i] = contacts[i] with { Tractor = beam.Motion };
                    break;
                }
            }
        }
        return updated ?? contacts;
    }
}
