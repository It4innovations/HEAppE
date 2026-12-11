using System;
using System.Collections.Concurrent;
using System.Linq;

namespace HEAppE.Utils.Security;

/// <summary>
///     Counts failed password sign-ins per account name and refuses further attempts for a while after
///     too many of them. It complements the per-address rate limit, which a distributed attacker avoids.
///     The state is kept in memory of the process.
/// </summary>
public static class LoginAttemptLimiter
{
    public const int MaxFailedAttempts = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private const int MaxTrackedAccounts = 50_000;

    private static readonly ConcurrentDictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the account has used up its failed attempts in the current window.</summary>
    public static bool IsLocked(string username)
    {
        if (string.IsNullOrEmpty(username)) return false;
        if (!Entries.TryGetValue(username, out var entry)) return false;
        if (DateTime.UtcNow - entry.WindowStart >= Window)
        {
            Entries.TryRemove(username, out _);
            return false;
        }

        return entry.Failures >= MaxFailedAttempts;
    }

    public static void RegisterFailure(string username)
    {
        if (string.IsNullOrEmpty(username)) return;
        var now = DateTime.UtcNow;
        if (Entries.Count >= MaxTrackedAccounts) RemoveExpired(now);
        if (Entries.Count >= MaxTrackedAccounts && !Entries.ContainsKey(username)) return;

        Entries.AddOrUpdate(username,
            _ => new Entry(1, now),
            (_, existing) => now - existing.WindowStart >= Window
                ? new Entry(1, now)
                : existing with { Failures = existing.Failures + 1 });
    }

    public static void Reset(string username)
    {
        if (!string.IsNullOrEmpty(username)) Entries.TryRemove(username, out _);
    }

    private static void RemoveExpired(DateTime now)
    {
        foreach (var key in Entries.Where(e => now - e.Value.WindowStart >= Window).Select(e => e.Key).ToList())
            Entries.TryRemove(key, out _);
    }

    private readonly record struct Entry(int Failures, DateTime WindowStart);
}
