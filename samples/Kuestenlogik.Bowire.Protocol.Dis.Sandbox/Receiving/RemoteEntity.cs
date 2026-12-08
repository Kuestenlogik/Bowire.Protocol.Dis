// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Entities;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Geo;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Receiving;

/// <summary>A DIS entity id: site, application, entity number.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "A parameter type of the public Blazor components (RemoteEntityList, RemoteEntityDetails).")]
public readonly record struct RemoteEntityId(ushort Site, ushort Application, ushort Number)
{
    /// <summary><c>site:application:number</c>, as Bowire writes it.</summary>
    public override string ToString() => $"{Site}:{Application}:{Number}";

    /// <summary>Reads <c>site:application:number</c>.</summary>
    public static bool TryParse(string? text, out RemoteEntityId id)
    {
        id = default;
        var parts = text?.Split(':');
        if (parts is not { Length: 3 }
            || !ushort.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var site)
            || !ushort.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var application)
            || !ushort.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }
        id = new RemoteEntityId(site, application, number);
        return true;
    }
}

/// <summary>
/// An object another simulation sends (#69), as last heard: read-only here.
/// Position and velocity are those of the last Entity State; between two,
/// <see cref="PositionAt"/> extrapolates by dead reckoning FPW.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "A parameter type of the public Blazor components (RemoteEntityList, RemoteEntityDetails).")]
public sealed record RemoteEntity(
    RemoteEntityId Id,
    string Name,
    string TypeLabel,
    Force Force,
    GeoPosition Position,
    DateTimeOffset StateAt,
    DateTimeOffset LastHeardAt,
    IReadOnlyList<KeyValuePair<string, string>> Pairs)
{
    /// <summary>Where the last Entity State put it, in world coordinates.</summary>
    internal Ecef Location { get; init; }

    /// <summary>Its velocity in world coordinates, zero when it stands.</summary>
    internal Ecef Velocity { get; init; }

    /// <summary>Speed over ground in m/s.</summary>
    public double SpeedMetresPerSecond => Math.Sqrt((East * East) + (North * North));

    /// <summary>Course over ground in degrees, 0 when it stands.</summary>
    public double HeadingDegrees => SpeedMetresPerSecond > 0
        ? GeoConversion.NormalizeDegrees(Math.Atan2(East, North) * 180.0 / Math.PI)
        : 0;

    /// <summary>Velocity east in m/s at <see cref="Position"/>.</summary>
    public double East { get; init; }

    /// <summary>Velocity north in m/s at <see cref="Position"/>.</summary>
    public double North { get; init; }

    /// <summary>Whether it has a velocity, and so moves between two Entity States.</summary>
    public bool Moving => Velocity != default;

    /// <summary>Dead reckoning FPW: the last location plus velocity times the time since.</summary>
    internal Ecef LocationAt(DateTimeOffset now)
    {
        var seconds = Math.Max(0, (now - StateAt).TotalSeconds);
        return new Ecef(
            Location.X + (Velocity.X * seconds),
            Location.Y + (Velocity.Y * seconds),
            Location.Z + (Velocity.Z * seconds));
    }

    /// <summary>Where it is at <paramref name="now"/>: extrapolated while it moves, as last sent while it stands.</summary>
    public GeoPosition PositionAt(DateTimeOffset now) =>
        Moving ? GeoConversion.FromEcef(LocationAt(now)) : Position;
}

internal enum RemoteChangeKind
{
    Added,
    Updated,
    Deactivated,
    TimedOut,
}

/// <summary>What changed, with the entity after the change (when gone: as it was last).</summary>
internal sealed record RemoteChange(RemoteChangeKind Kind, RemoteEntity Entity)
{
    public bool Gone => Kind is RemoteChangeKind.Deactivated or RemoteChangeKind.TimedOut;
}
