// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Publishing;

/// <summary>
/// Sends to the configured target. Socket setup as in the replay sample:
/// multicast loopback on, so Bowire on the same machine sees the traffic.
/// </summary>
internal sealed class UdpDatagramSink : IDatagramSink, IDisposable
{
    private readonly UdpClient _client = new(AddressFamily.InterNetwork);
    private readonly IPEndPoint _target;

    public UdpDatagramSink(IOptions<SandboxOptions> options)
    {
        _target = options.Value.TargetEndPoint;
        _client.EnableBroadcast = true;
        _client.MulticastLoopback = true;
        _client.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, options.Value.Ttl);
        _client.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
    }

    private IPAddress[] _localAddresses = [];

    public void Send(byte[] datagram) => _client.Send(datagram, datagram.Length, _target);

    /// <summary>
    /// The sink's own port on one of this machine's addresses. The addresses
    /// are read again before a datagram counts as someone else's, so a
    /// changed network does not turn the sandbox's own traffic into a conflict.
    /// </summary>
    public bool SentFrom(IPEndPoint source)
    {
        if (_client.Client.LocalEndPoint is not IPEndPoint local || source.Port != local.Port)
            return false;
        if (IPAddress.IsLoopback(source.Address) || _localAddresses.Contains(source.Address))
            return true;
        _localAddresses = [.. NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)];
        return _localAddresses.Contains(source.Address);
    }

    public void Dispose() => _client.Dispose();
}
