using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace HEAppE.Utils;

/// <summary>
/// Thread-safe in-memory cache to hold QScheduler quantum circuit payloads in RAM
/// across asynchronous operations and HTTP callbacks without disk I/O.
/// </summary>
public static class QSchedulerPayloadContext
{
    private sealed class PayloadEntry
    {
        public byte[] Data { get; }
        public DateTime CreatedAt { get; }

        public PayloadEntry(byte[] data)
        {
            Data = data;
            CreatedAt = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Largest payload that is kept in memory.
    /// </summary>
    public const long MaxPayloadBytes = 256L * 1024 * 1024;

    /// <summary>
    /// Upper limit of all payloads kept in memory at one time.
    /// </summary>
    public const long MaxTotalBytes = 1024L * 1024 * 1024;

    private enum PayloadKeyKind : byte
    {
        SubmittedTask,
        TaskSpecification
    }

    // Payloads are keyed only by IDs that the server generates, so a payload can never be picked up
    // by a task of another job or user. A submitted task and its specification come from two
    // independent ID sequences; the kind is part of the key, so equal numbers never meet.
    private static readonly ConcurrentDictionary<(PayloadKeyKind Kind, long Id), PayloadEntry> _payloads = new();

    // One buffer can be stored under both keys of a task; it counts towards the limit once.
    private static readonly Dictionary<byte[], int> _bufferReferences = new(ReferenceEqualityComparer.Instance);
    private static readonly object _sizeLock = new();
    private static long _totalBytes;

    /// <summary>
    /// Stores the payload bytes for a specific submitted task ID.
    /// </summary>
    /// <exception cref="InvalidOperationException">The payload does not fit into the memory limits.</exception>
    public static void StoreByTaskId(long taskId, byte[] payload)
    {
        Store((PayloadKeyKind.SubmittedTask, taskId), payload);
    }

    /// <summary>
    /// Stores the payload bytes for a specific task specification ID.
    /// </summary>
    /// <exception cref="InvalidOperationException">The payload does not fit into the memory limits.</exception>
    public static void StoreBySpecificationId(long specificationId, byte[] payload)
    {
        Store((PayloadKeyKind.TaskSpecification, specificationId), payload);
    }

    /// <summary>
    /// Attempts to retrieve the payload bytes for a specific submitted task ID.
    /// </summary>
    public static bool TryGetByTaskId(long taskId, out byte[] payload)
    {
        return TryGet((PayloadKeyKind.SubmittedTask, taskId), out payload);
    }

    /// <summary>
    /// Attempts to retrieve the payload bytes for a specific task specification ID.
    /// </summary>
    public static bool TryGetBySpecificationId(long specificationId, out byte[] payload)
    {
        return TryGet((PayloadKeyKind.TaskSpecification, specificationId), out payload);
    }

    /// <summary>
    /// Removes the payload for a specific submitted task ID from memory.
    /// </summary>
    public static void RemoveByTaskId(long taskId)
    {
        Remove((PayloadKeyKind.SubmittedTask, taskId));
    }

    /// <summary>
    /// Removes the payload for a specific task specification ID from memory.
    /// </summary>
    public static void RemoveBySpecificationId(long specificationId)
    {
        Remove((PayloadKeyKind.TaskSpecification, specificationId));
    }

    private static void Store((PayloadKeyKind Kind, long Id) key, byte[] payload)
    {
        if (payload == null) return;
        if (payload.LongLength > MaxPayloadBytes)
            throw new InvalidOperationException("QScheduler payload is too large to be kept in memory.");

        lock (_sizeLock)
        {
            _payloads.TryGetValue(key, out var existing);
            if (existing != null && ReferenceEquals(existing.Data, payload))
            {
                _payloads[key] = new PayloadEntry(payload);
                return;
            }

            // Bytes that the store would free (the replaced buffer, when this key is its last holder)
            // and bytes that it would add (the new buffer, when no key holds it yet)
            var freed = existing != null && _bufferReferences[existing.Data] == 1 ? existing.Data.LongLength : 0;
            var added = _bufferReferences.ContainsKey(payload) ? 0 : payload.LongLength;
            if (_totalBytes - freed + added > MaxTotalBytes)
                throw new InvalidOperationException("QScheduler payload memory limit reached; try again later.");

            if (existing != null) Release(existing.Data);
            _bufferReferences[payload] = _bufferReferences.TryGetValue(payload, out var references) ? references + 1 : 1;
            _totalBytes += added;
            _payloads[key] = new PayloadEntry(payload);
        }
    }

    private static bool TryGet((PayloadKeyKind Kind, long Id) key, out byte[] payload)
    {
        if (_payloads.TryGetValue(key, out var entry))
        {
            payload = entry.Data;
            return true;
        }
        payload = null;
        return false;
    }

    private static void Remove((PayloadKeyKind Kind, long Id) key)
    {
        lock (_sizeLock)
        {
            if (_payloads.TryRemove(key, out var removed))
                Release(removed.Data);
        }
    }

    // Called under _sizeLock
    private static void Release(byte[] buffer)
    {
        if (!_bufferReferences.TryGetValue(buffer, out var references)) return;
        if (references > 1)
        {
            _bufferReferences[buffer] = references - 1;
            return;
        }

        _bufferReferences.Remove(buffer);
        _totalBytes -= buffer.LongLength;
    }

    /// <summary>
    /// Cleans up any payloads that have exceeded the specified age (default: 24 hours).
    /// </summary>
    public static void CleanupExpired(TimeSpan? maxAge = null)
    {
        var limit = DateTime.UtcNow - (maxAge ?? TimeSpan.FromHours(24));
        foreach (var kvp in _payloads)
        {
            if (kvp.Value.CreatedAt < limit)
            {
                Remove(kvp.Key);
            }
        }
    }

    /// <summary>
    /// Clears all stored payloads (primarily for test cleanup).
    /// </summary>
    public static void Clear()
    {
        lock (_sizeLock)
        {
            _payloads.Clear();
            _bufferReferences.Clear();
            _totalBytes = 0;
        }
    }
}
