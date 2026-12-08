// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Receiving;

/// <summary>Where received datagrams come from. UDP in the app, a queue in the tests.</summary>
internal interface IDatagramSource
{
    /// <summary>The next datagram and its sender; waits until one arrives.</summary>
    ValueTask<(byte[] Datagram, IPEndPoint From)> ReceiveAsync(CancellationToken cancellationToken);
}
