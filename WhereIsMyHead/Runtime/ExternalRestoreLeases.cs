using System;
using System.Collections.Generic;
using System.Linq;

namespace WhereIsMyHead.Runtime;

// Owner-keyed temporary restore leases clamped to 1..300s (prepared for Phase 3 IPC).
internal sealed class ExternalRestoreLeases
{
    public const int MinLeaseSeconds = 1;
    public const int MaxLeaseSeconds = 300;

    private readonly object gate = new();
    private readonly Dictionary<string, DateTime> leases = new(StringComparer.OrdinalIgnoreCase);

    public static TimeSpan ClampDuration(TimeSpan duration)
    {
        var min = TimeSpan.FromSeconds(MinLeaseSeconds);
        var max = TimeSpan.FromSeconds(MaxLeaseSeconds);
        if (duration < min)
            return min;
        if (duration > max)
            return max;
        return duration;
    }

    public DateTime? SetLease(string owner, TimeSpan duration, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return null;

        var expires = utcNow + ClampDuration(duration);
        lock (this.gate)
        {
            this.PruneExpiredUnlocked(utcNow);
            this.leases[owner.Trim()] = expires;
        }

        return expires;
    }

    public bool ClearLease(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return false;

        lock (this.gate)
            return this.leases.Remove(owner.Trim());
    }

    public int PruneExpired(DateTime utcNow)
    {
        lock (this.gate)
        {
            this.PruneExpiredUnlocked(utcNow);
            return this.leases.Count;
        }
    }

    public bool PruneExpiredAny(DateTime utcNow)
    {
        lock (this.gate)
        {
            var before = this.leases.Count;
            this.PruneExpiredUnlocked(utcNow);
            return this.leases.Count != before;
        }
    }

    public bool HasActiveLease(DateTime utcNow)
    {
        lock (this.gate)
        {
            this.PruneExpiredUnlocked(utcNow);
            return this.leases.Count > 0;
        }
    }

    public (string Owner, DateTime ExpiresUtc)[] ActiveOwners(DateTime utcNow)
    {
        lock (this.gate)
        {
            this.PruneExpiredUnlocked(utcNow);
            return this.leases
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => (pair.Key, pair.Value))
                .ToArray();
        }
    }

    public void ClearAll()
    {
        lock (this.gate)
            this.leases.Clear();
    }

    private void PruneExpiredUnlocked(DateTime utcNow)
    {
        if (this.leases.Count == 0)
            return;

        List<string>? expired = null;
        foreach (var (owner, expiresUtc) in this.leases)
        {
            if (utcNow >= expiresUtc)
                (expired ??= []).Add(owner);
        }

        if (expired is null)
            return;

        foreach (var owner in expired)
            this.leases.Remove(owner);
    }
}
