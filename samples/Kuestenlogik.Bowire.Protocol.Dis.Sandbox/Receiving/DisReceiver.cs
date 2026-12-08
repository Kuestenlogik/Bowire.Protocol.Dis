// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Publishing;
using Microsoft.Extensions.Options;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Receiving;

/// <summary>
/// Puts what other simulations send into the <see cref="RemoteEntityStore"/>
/// (#69). The sandbox's own PDUs come back through multicast loopback; they
/// carry its site and application and are dropped. The same site and
/// application from another sender is another sandbox started with the same
/// ids: those PDUs are dropped as well, and the status bar says so.
/// </summary>
internal sealed class DisReceiver(
    IDatagramSource source, IDatagramSink sink, RemoteEntityStore store, ReceiverStatus status,
    IOptions<SandboxOptions> options, TimeProvider time, ILogger<DisReceiver> logger) : BackgroundService
{
    private readonly SandboxOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            (byte[] Datagram, IPEndPoint From) received;
            try
            {
                received = await source.ReceiveAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (SocketException ex)
            {
                // Without a socket there is nothing to wait for; sending goes on.
                logger.LogWarning("Not receiving DIS on udp://{Target}: {Message}", _options.Target, ex.Message);
                status.RecordListenError(ex.Message);
                return;
            }
            Handle(received.Datagram, received.From);
        }
    }

    internal void Handle(byte[] datagram, IPEndPoint from)
    {
        if (RemotePduReader.TryRead(datagram, _options.CommentDatumId) is not { } pdu
            || pdu.ExerciseId != _options.ExerciseId)
        {
            return;
        }
        if (pdu.Id.Site == _options.SiteId && pdu.Id.Application == _options.ApplicationId)
        {
            if (!sink.SentFrom(from))
            {
                if (status.ConflictFrom is null && logger.IsEnabled(LogLevel.Warning))
                {
                    logger.LogWarning(
                        "{From} sends with this sandbox's site {Site} and application {Application}; give one of them another ApplicationId.",
                        from, _options.SiteId, _options.ApplicationId);
                }
                status.RecordConflict(from, time.GetUtcNow());
            }
            return;
        }
        status.RecordReceived();
        store.Apply(pdu);
    }
}
