// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Receiving;

/// <summary>What the status bar shows about receiving (#69).</summary>
internal sealed class ReceiverStatus
{
    private long _received;

    public long Received => Interlocked.Read(ref _received);

    /// <summary>Why the sandbox does not receive, when it cannot.</summary>
    public string? ListenError { get; private set; }

    /// <summary>
    /// Another sender with this sandbox's site and application: Bowire would
    /// take both instances' objects for the same ones.
    /// </summary>
    public IPEndPoint? ConflictFrom { get; private set; }

    public DateTimeOffset? ConflictAt { get; private set; }

    public event Action? Changed;

    public void RecordReceived()
    {
        Interlocked.Increment(ref _received);
        Changed?.Invoke();
    }

    public void RecordListenError(string message)
    {
        ListenError = message;
        Changed?.Invoke();
    }

    public void RecordConflict(IPEndPoint from, DateTimeOffset at)
    {
        var first = ConflictFrom is null || !ConflictFrom.Equals(from);
        ConflictFrom = from;
        ConflictAt = at;
        if (first)
            Changed?.Invoke();
    }
}
