// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Entities;
using Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Geo;
using OpenDisNet;
using OpenDisNet.Pdus;

namespace Kuestenlogik.Bowire.Protocol.Dis.Sandbox.Receiving;

/// <summary>What the sandbox reads from a datagram: an Entity State or a Comment.</summary>
internal abstract record RemotePdu(RemoteEntityId Id, byte ExerciseId);

internal sealed record RemoteState(
    RemoteEntityId Id, byte ExerciseId, string Name, string TypeLabel, Force Force,
    Ecef Location, Ecef Velocity, bool Deactivated) : RemotePdu(Id, ExerciseId);

internal sealed record RemoteComment(
    RemoteEntityId Id, byte ExerciseId, IReadOnlyList<KeyValuePair<string, string>> Pairs) : RemotePdu(Id, ExerciseId);

/// <summary>
/// Reads what other sandboxes send, with OpenDisNet like the sending side:
/// Bowire's decoder runs in Bowire anyway, so the sandbox stays a second,
/// independent implementation (#69).
/// </summary>
internal static class RemotePduReader
{
    private static readonly DisParseOptions s_options = new() { RequireVersion7 = false };

    /// <summary>The Entity State or Comment in <paramref name="datagram"/>; null for anything else or a datagram that does not parse.</summary>
    public static RemotePdu? TryRead(ReadOnlySpan<byte> datagram, uint commentDatumId)
    {
        if (!DisSerializer.TryDeserialize(datagram, out var pdu, out _, s_options))
            return null;
        return pdu switch
        {
            EntityStatePdu state when state.EntityId is { } id => State(state, id),
            CommentPdu comment when comment.OriginatingId?.SimulationAddress is { } address => new RemoteComment(
                new RemoteEntityId(address.Site, address.Application, comment.OriginatingId.ReferenceNumber),
                comment.ExerciseId,
                Pairs(comment.VariableDatums, commentDatumId)),
            _ => null,
        };
    }

    private static RemoteState State(EntityStatePdu pdu, EntityId id)
    {
        var entityId = new RemoteEntityId(id.SiteId, id.ApplicationId, id.EntityNumber);
        var name = Marking(pdu.Marking?.Characters);
        var location = pdu.EntityLocation is { } l ? new Ecef(l.X, l.Y, l.Z) : default;
        var velocity = pdu.EntityLinearVelocity is { } v ? new Ecef(v.X, v.Y, v.Z) : default;
        return new RemoteState(
            entityId, pdu.ExerciseId,
            string.IsNullOrEmpty(name) ? entityId.ToString() : name,
            TypeLabel(pdu.EntityType),
            Enum.IsDefined((Force)(byte)pdu.ForceId) ? (Force)(byte)pdu.ForceId : Force.Other,
            location,
            IsFinite(velocity) ? velocity : default,
            (pdu.EntityAppearance & Publishing.PduFactory.DeactivatedAppearance) != 0);
    }

    private static string Marking(byte[]? characters) =>
        characters is null ? "" : Encoding.ASCII.GetString(characters).TrimEnd('\0', ' ');

    /// <summary>The preset's label where the type is one, otherwise the SISO code.</summary>
    private static string TypeLabel(EntityType? type)
    {
        if (type is null)
            return "?";
        var kind = (byte)type.EntityKind;
        var domain = type.Domain?.Value ?? 0;
        var country = (ushort)type.Country;
        var preset = EntityPreset.All.FirstOrDefault(p =>
            p.Kind == kind && p.Domain == domain && p.Country == country
            && p.Category == type.Category && p.Subcategory == type.SubCategory);
        return preset?.Label ?? $"{kind}:{domain}:{country}:{type.Category}:{type.SubCategory}";
    }

    /// <summary>The sandbox's key-value records: <c>key=value</c> in UTF-8 under one datum id; other datums are not pairs.</summary>
    private static KeyValuePair<string, string>[] Pairs(IEnumerable<VariableDatum>? datums, uint commentDatumId)
    {
        if (datums is null)
            return [];
        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var datum in datums)
        {
            if ((uint)datum.VariableDatumId != commentDatumId || datum.VariableDatumValue is not { } value)
                continue;
            var length = (int)Math.Min(value.Length, (datum.VariableDatumLength + 7) / 8);
            var text = Encoding.UTF8.GetString(value, 0, length);
            var equals = text.IndexOf('=', StringComparison.Ordinal);
            pairs.Add(equals < 0
                ? new KeyValuePair<string, string>(text, "")
                : new KeyValuePair<string, string>(text[..equals], text[(equals + 1)..]));
        }
        return [.. pairs];
    }

    private static bool IsFinite(Ecef v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
}
