// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Publishing;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Tests;

/// <summary>Keeps every datagram instead of sending it; can be told to fail.</summary>
internal sealed class RecordingSink : IDatagramSink
{
    public List<byte[]> Datagrams { get; } = [];

    public bool Fail { get; set; }

    /// <summary>Where the sandbox's own datagrams come back from.</summary>
    public IPEndPoint Own { get; } = new(IPAddress.Parse("192.168.10.20"), 50123);

    public bool SentFrom(IPEndPoint source) => Own.Equals(source);

    public void Send(byte[] datagram)
    {
        if (Fail)
            throw new InvalidOperationException("network unreachable");
        Datagrams.Add(datagram);
    }

    /// <summary>PDU type byte of each datagram: 1 Entity State, 22 Comment.</summary>
    public IEnumerable<byte> Types => Datagrams.Select(d => d[2]);
}
