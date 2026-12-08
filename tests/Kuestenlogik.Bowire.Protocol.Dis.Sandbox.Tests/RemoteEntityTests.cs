// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Threading.Channels;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Entities;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Geo;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Publishing;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Receiving;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Tests;

/// <summary>
/// Objects of another sandbox on this one's map (#69): the datagrams are the
/// other sandbox's real wire bytes, the clock is a fake one.
/// </summary>
public sealed class RemoteEntityTests : IDisposable
{
    private const ushort OtherApplication = 3002;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
    private readonly SandboxOptions _ownOptions = new();
    private readonly RecordingSink _sink = new();
    private readonly RemoteEntityStore _remotes;
    private readonly ReceiverStatus _status = new();
    private readonly DisReceiver _receiver;
    private readonly List<RemoteChange> _changes = [];

    // The other sandbox: its own store and encoder, application 3002.
    private readonly EntityStore _other;
    private readonly PduFactory _otherPdus;
    private readonly PduFactory _ownPdus;
    private readonly IPEndPoint _otherSender = new(IPAddress.Parse("192.168.10.21"), 50999);

    public RemoteEntityTests()
    {
        var own = Options.Create(_ownOptions);
        _remotes = new RemoteEntityStore(_time, own);
        _remotes.Changed += _changes.Add;
        _receiver = new DisReceiver(
            new ChannelSource(), _sink, _remotes, _status, own, _time, NullLogger<DisReceiver>.Instance);
        _other = new EntityStore(_time);
        _otherPdus = new PduFactory(Options.Create(new SandboxOptions { ApplicationId = OtherApplication }), _time);
        _ownPdus = new PduFactory(own, _time);
    }

    public void Dispose()
    {
        _receiver.Dispose();
        _remotes.Dispose();
    }

    private static RemoteEntityId IdOf(SandboxEntity e) => new(1, OtherApplication, e.Number);

    private void FromOther(byte[] datagram) => _receiver.Handle(datagram, _otherSender);

    [Fact]
    public void An_Object_Of_Another_Sandbox_Appears_With_Its_Name_Type_Force_And_Position()
    {
        var tank = _other.Add("tank", Force.Opposing, 53.5, 10.0);
        _other.Update(tank.Number, "Leo", "tank", Force.Opposing, 0);

        FromOther(_otherPdus.EntityState(_other.Get(tank.Number)!));

        var remote = Assert.Single(_remotes.Snapshot());
        Assert.Equal(IdOf(tank), remote.Id);
        Assert.Equal("Leo", remote.Name);
        Assert.Equal("Main battle tank", remote.TypeLabel);
        Assert.Equal(Force.Opposing, remote.Force);
        Assert.Equal(53.5, remote.Position.Latitude, 6);
        Assert.Equal(10.0, remote.Position.Longitude, 6);
        Assert.False(remote.Moving);
        Assert.Equal(RemoteChangeKind.Added, Assert.Single(_changes).Kind);
        Assert.Equal(1, _status.Received);
    }

    [Fact]
    public void The_Sandboxs_Own_Pdus_Coming_Back_Are_Dropped_Without_A_Warning()
    {
        var own = new EntityStore(_time).Add("truck", Force.Friendly, 53.5, 10.0);

        _receiver.Handle(_ownPdus.EntityState(own), _sink.Own);

        Assert.Empty(_remotes.Snapshot());
        Assert.Null(_status.ConflictFrom);
        Assert.Equal(0, _status.Received);
    }

    [Fact]
    public void Its_Own_Site_And_Application_From_Another_Sender_Is_A_Conflict_And_Dropped()
    {
        // A second sandbox started with the same ids: Bowire cannot tell the two apart.
        var twin = new EntityStore(_time).Add("truck", Force.Friendly, 53.5, 10.0);

        _receiver.Handle(_ownPdus.EntityState(twin), _otherSender);

        Assert.Empty(_remotes.Snapshot());
        Assert.Equal(_otherSender, _status.ConflictFrom);
        Assert.Equal(_time.GetUtcNow(), _status.ConflictAt);
    }

    [Fact]
    public void Another_Exercise_Is_Not_This_Sandboxs_Business()
    {
        var pdus = new PduFactory(Options.Create(new SandboxOptions { ApplicationId = OtherApplication, ExerciseId = 2 }), _time);
        FromOther(pdus.EntityState(_other.Add("tank", Force.Opposing, 53.5, 10.0)));

        Assert.Empty(_remotes.Snapshot());
    }

    [Fact]
    public void A_Deleted_Object_Goes_With_Its_Deactivated_Entity_State()
    {
        var tank = _other.Add("tank", Force.Opposing, 53.5, 10.0);
        FromOther(_otherPdus.EntityState(tank));

        FromOther(_otherPdus.EntityState(tank, deactivated: true));

        Assert.Empty(_remotes.Snapshot());
        Assert.Equal(RemoteChangeKind.Deactivated, _changes[^1].Kind);
        Assert.True(_changes[^1].Gone);
    }

    [Fact]
    public void An_Object_Not_Heard_Of_For_The_Timeout_Goes_And_A_Heartbeat_Keeps_It()
    {
        // Default: three heartbeat intervals, 15 s.
        Assert.Equal(TimeSpan.FromSeconds(15), _ownOptions.RemoteTimeout);
        var tank = _other.Add("tank", Force.Opposing, 53.5, 10.0);
        var truck = _other.Add("truck", Force.Opposing, 53.6, 10.0);
        FromOther(_otherPdus.EntityState(tank));
        FromOther(_otherPdus.EntityState(truck));

        _time.Advance(TimeSpan.FromSeconds(10));
        FromOther(_otherPdus.EntityState(truck));   // the truck's heartbeat
        _time.Advance(TimeSpan.FromSeconds(5));

        var left = Assert.Single(_remotes.Snapshot());
        Assert.Equal(IdOf(truck), left.Id);
        Assert.Equal(RemoteChangeKind.TimedOut, _changes[^1].Kind);
        Assert.Equal(IdOf(tank), _changes[^1].Entity.Id);

        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Empty(_remotes.Snapshot());
    }

    [Fact]
    public void The_Timeout_Comes_From_Configuration()
    {
        var options = Options.Create(new SandboxOptions { RemoteTimeoutSeconds = 2 });
        using var remotes = new RemoteEntityStore(_time, options);
        remotes.Apply(RemotePduReader.TryRead(_otherPdus.EntityState(_other.Add("tank", Force.Opposing, 0, 0)), 900000)!);

        _time.Advance(TimeSpan.FromSeconds(1.9));
        Assert.Single(remotes.Snapshot());
        _time.Advance(TimeSpan.FromSeconds(0.1));
        Assert.Empty(remotes.Snapshot());
    }

    [Fact]
    public void A_Comment_Gives_The_Object_Its_Pairs_And_An_Empty_One_Clears_Them()
    {
        var tank = _other.Add("tank", Force.Opposing, 53.5, 10.0);
        // The pairs may come first; they wait for the object.
        _other.TrySetPairs(tank.Number, [new("status", "ready"), new("crew", "a=b")], out _);
        FromOther(_otherPdus.Comment(_other.Get(tank.Number)!));
        FromOther(_otherPdus.EntityState(_other.Get(tank.Number)!));

        Assert.Equal(
            [new("status", "ready"), new("crew", "a=b")],
            _remotes.Get(IdOf(tank))!.Pairs);

        _other.TrySetPairs(tank.Number, [], out _);
        FromOther(_otherPdus.Comment(_other.Get(tank.Number)!));
        Assert.Empty(_remotes.Get(IdOf(tank))!.Pairs);
    }

    [Fact]
    public void A_Comment_Counts_As_Heard()
    {
        var tank = _other.Add("tank", Force.Opposing, 53.5, 10.0);
        _other.TrySetPairs(tank.Number, [new("status", "ready")], out _);
        FromOther(_otherPdus.EntityState(_other.Get(tank.Number)!));

        _time.Advance(TimeSpan.FromSeconds(10));
        FromOther(_otherPdus.Comment(_other.Get(tank.Number)!));
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Single(_remotes.Snapshot());
    }

    [Fact]
    public void A_Moving_Object_Is_Extrapolated_By_Dead_Reckoning_Fpw()
    {
        var helicopter = _other.Add("helicopter", Force.Friendly, 53.5, 10.0);
        // Follow the mouse due north: two moves, 0.1 s apart, about 11.1 m.
        _other.Move(helicopter.Number, 53.5, 10.0, following: true);
        _time.Advance(TimeSpan.FromSeconds(0.1));
        _other.Move(helicopter.Number, 53.5001, 10.0, following: true);
        var moving = _other.Get(helicopter.Number)!;
        Assert.True(moving.SpeedMetresPerSecond > 100);

        FromOther(_otherPdus.EntityState(moving));
        var remote = _remotes.Get(new RemoteEntityId(1, OtherApplication, helicopter.Number))!;

        Assert.True(remote.Moving);
        Assert.Equal(moving.SpeedMetresPerSecond, remote.SpeedMetresPerSecond, 1);
        // Due north; float velocities may land just short of 360°.
        Assert.True(Math.Min(remote.HeadingDegrees, 360 - remote.HeadingDegrees) < 0.5, $"heading {remote.HeadingDegrees}");
        Assert.Equal(remote.North, remote.SpeedMetresPerSecond, 1);

        // Two seconds on: the same speed due north, straight from the wire's velocity.
        var later = remote.PositionAt(_time.GetUtcNow() + TimeSpan.FromSeconds(2));
        var metres = (later.Latitude - remote.Position.Latitude) * Math.PI / 180 * 6_371_008.8;
        Assert.Equal(2 * moving.SpeedMetresPerSecond, metres, 0);
        Assert.Equal(remote.Position.Longitude, later.Longitude, 6);
    }

    [Fact]
    public void A_Standing_Object_Stays_Where_It_Was_Sent()
    {
        var tank = _other.Add("tank", Force.Opposing, 53.5, 10.0);
        FromOther(_otherPdus.EntityState(tank));

        var remote = _remotes.Get(IdOf(tank))!;
        Assert.Equal(remote.Position, remote.PositionAt(_time.GetUtcNow() + TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void Anything_But_Entity_State_And_Comment_Is_Ignored()
    {
        _receiver.Handle([1, 2, 3], _otherSender);
        Assert.Empty(_remotes.Snapshot());
        Assert.Equal(0, _status.Received);
    }

    [Fact]
    public async Task The_Receiver_Reads_What_Arrives_Until_It_Is_Stopped()
    {
        var source = new ChannelSource();
        using var receiver = new DisReceiver(
            source, _sink, _remotes, _status, Options.Create(_ownOptions), _time, NullLogger<DisReceiver>.Instance);
        var added = new TaskCompletionSource<RemoteChange>(TaskCreationOptions.RunContinuationsAsynchronously);
        _remotes.Changed += c => added.TrySetResult(c);
        var ct = TestContext.Current.CancellationToken;

        await receiver.StartAsync(ct);
        source.Send(_otherPdus.EntityState(_other.Add("ship", Force.Neutral, 54.0, 8.0)), _otherSender);
        var change = await added.Task.WaitAsync(ct);
        await receiver.StopAsync(ct);

        Assert.Equal("Ship", change.Entity.TypeLabel);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public void A_Timeout_That_Is_Not_Positive_Is_Refused(double seconds)
    {
        var options = new SandboxOptions { RemoteTimeoutSeconds = seconds };
        options.Basemaps.Add(new BasemapOption { Id = "blank", Kind = "blank" });

        var result = new SandboxOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("RemoteTimeoutSeconds", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1:3002:7", true)]
    [InlineData("1:3002", false)]
    [InlineData("1:x:7", false)]
    [InlineData("1:3002:70000", false)]
    public void An_Id_Reads_Back_From_Its_Text(string text, bool valid)
    {
        Assert.Equal(valid, RemoteEntityId.TryParse(text, out var id));
        if (valid)
            Assert.Equal(text, id.ToString());
    }

    /// <summary>Datagrams handed in by the test; ReceiveAsync waits for the next one.</summary>
    private sealed class ChannelSource : IDatagramSource
    {
        private readonly Channel<(byte[], IPEndPoint)> _channel = Channel.CreateUnbounded<(byte[], IPEndPoint)>();

        public void Send(byte[] datagram, IPEndPoint from) => _channel.Writer.TryWrite((datagram, from));

        public ValueTask<(byte[] Datagram, IPEndPoint From)> ReceiveAsync(CancellationToken cancellationToken) =>
            _channel.Reader.ReadAsync(cancellationToken);
    }
}
