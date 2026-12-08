// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Geo;
using Microsoft.Extensions.Options;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Receiving;

/// <summary>
/// The objects other simulations send (#69). An object goes when its Entity
/// State says it is deactivated, or when nothing has been heard of it for
/// <see cref="SandboxOptions.RemoteTimeout"/>. The timeout is a timer set to
/// the earliest such moment, not a sweep. Changes are raised outside the
/// lock, so a handler may read the store again.
/// </summary>
internal sealed class RemoteEntityStore : IDisposable
{
    private readonly TimeProvider _time;
    private readonly TimeSpan _timeout;
    private readonly Lock _gate = new();
    private readonly Dictionary<RemoteEntityId, RemoteEntity> _entities = [];

    // A Comment can arrive before the first Entity State of its object: its
    // pairs wait here, and go with the timeout like an object does.
    private readonly Dictionary<RemoteEntityId, (IReadOnlyList<KeyValuePair<string, string>> Pairs, DateTimeOffset At)> _pendingPairs = [];
    private readonly ITimer _expiry;

    public RemoteEntityStore(TimeProvider time, IOptions<SandboxOptions> options)
    {
        _time = time;
        _timeout = options.Value.RemoteTimeout;
        _expiry = time.CreateTimer(_ => Expire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public event Action<RemoteChange>? Changed;

    public IReadOnlyList<RemoteEntity> Snapshot()
    {
        lock (_gate)
            return [.. _entities.Values.OrderBy(e => e.Id.Site).ThenBy(e => e.Id.Application).ThenBy(e => e.Id.Number)];
    }

    public RemoteEntity? Get(RemoteEntityId id)
    {
        lock (_gate)
            return _entities.GetValueOrDefault(id);
    }

    public void Apply(RemotePdu pdu)
    {
        switch (pdu)
        {
            case RemoteState state:
                Apply(state);
                break;
            case RemoteComment comment:
                Apply(comment);
                break;
        }
    }

    private void Apply(RemoteState state)
    {
        var now = _time.GetUtcNow();
        RemoteChange? change;
        lock (_gate)
        {
            if (state.Deactivated)
            {
                _pendingPairs.Remove(state.Id);
                change = _entities.Remove(state.Id, out var gone)
                    ? new RemoteChange(RemoteChangeKind.Deactivated, gone with { LastHeardAt = now })
                    : null;
            }
            else
            {
                var known = _entities.TryGetValue(state.Id, out var current);
                IReadOnlyList<KeyValuePair<string, string>> pairs = current?.Pairs ?? [];
                if (_pendingPairs.Remove(state.Id, out var pending))
                    pairs = pending.Pairs;
                var position = GeoConversion.FromEcef(state.Location);
                var (east, north) = GeoConversion.EastNorth(position, state.Velocity);
                var entity = new RemoteEntity(state.Id, state.Name, state.TypeLabel, state.Force, position, now, now, pairs)
                {
                    Location = state.Location,
                    Velocity = state.Velocity,
                    East = east,
                    North = north,
                };
                _entities[state.Id] = entity;
                change = new RemoteChange(known ? RemoteChangeKind.Updated : RemoteChangeKind.Added, entity);
            }
            Reschedule(now);
        }
        Raise(change);
    }

    private void Apply(RemoteComment comment)
    {
        var now = _time.GetUtcNow();
        RemoteChange? change = null;
        lock (_gate)
        {
            if (_entities.TryGetValue(comment.Id, out var current))
            {
                var entity = current with { Pairs = comment.Pairs, LastHeardAt = now };
                _entities[comment.Id] = entity;
                change = new RemoteChange(RemoteChangeKind.Updated, entity);
            }
            else
            {
                _pendingPairs[comment.Id] = (comment.Pairs, now);
            }
            Reschedule(now);
        }
        Raise(change);
    }

    /// <summary>Drops every object not heard of for the timeout; the timer calls it.</summary>
    internal void Expire()
    {
        var now = _time.GetUtcNow();
        List<RemoteChange> gone = [];
        lock (_gate)
        {
            foreach (var entity in _entities.Values.Where(e => now - e.LastHeardAt >= _timeout).ToList())
            {
                _entities.Remove(entity.Id);
                gone.Add(new RemoteChange(RemoteChangeKind.TimedOut, entity));
            }
            foreach (var id in _pendingPairs.Where(p => now - p.Value.At >= _timeout).Select(p => p.Key).ToList())
                _pendingPairs.Remove(id);
            Reschedule(now);
        }
        foreach (var change in gone)
            Raise(change);
    }

    // Under the lock: the timer fires when the first object would go.
    private void Reschedule(DateTimeOffset now)
    {
        var heard = _entities.Values.Select(e => e.LastHeardAt).Concat(_pendingPairs.Values.Select(p => p.At)).ToList();
        if (heard.Count == 0)
        {
            _expiry.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }
        // Never zero: a timer due at once may run its callback inside Change,
        // under this lock.
        var due = heard.Min() + _timeout - now;
        _expiry.Change(due > TimeSpan.Zero ? due : TimeSpan.FromMilliseconds(1), Timeout.InfiniteTimeSpan);
    }

    private void Raise(RemoteChange? change)
    {
        if (change is not null)
            Changed?.Invoke(change);
    }

    public void Dispose() => _expiry.Dispose();
}
