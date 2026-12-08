// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Receiving;

/// <summary>
/// Listens where the sandbox sends: the target's port, joined to its group
/// when the target is multicast. The port is shared (address reuse), so two
/// sandboxes and Bowire on one machine all receive the same traffic. A
/// unicast target reaches only one socket on a machine; use multicast or
/// broadcast for more than one receiver there.
/// </summary>
internal sealed class UdpDatagramSource(IOptions<SandboxOptions> options) : IDatagramSource, IDisposable
{
    private readonly IPEndPoint _target = options.Value.TargetEndPoint;
    private UdpClient? _client;

    public async ValueTask<(byte[] Datagram, IPEndPoint From)> ReceiveAsync(CancellationToken cancellationToken)
    {
        _client ??= Open();
        var result = await _client.ReceiveAsync(cancellationToken);
        return (result.Buffer, result.RemoteEndPoint);
    }

    private UdpClient Open()
    {
        var client = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = false };
        try
        {
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            client.Client.Bind(new IPEndPoint(IPAddress.Any, _target.Port));
            if (IsMulticast(_target.Address))
                client.JoinMulticastGroup(_target.Address);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static bool IsMulticast(IPAddress address) => address.GetAddressBytes()[0] is >= 224 and <= 239;

    public void Dispose() => _client?.Dispose();
}
