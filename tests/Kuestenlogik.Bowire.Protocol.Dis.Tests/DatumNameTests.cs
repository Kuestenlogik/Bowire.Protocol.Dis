// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using Kuestenlogik.Bowire.Protocol.Dis.Enumerations;
using Kuestenlogik.Bowire.Protocol.Dis.Enumerations.Generated;
using Kuestenlogik.Bowire.Protocol.Dis.Pdu;
using Kuestenlogik.Bowire.Protocol.Dis.Pdu.SimulationManagement;
using Kuestenlogik.Bowire.Protocol.Dis.Records;

namespace Kuestenlogik.Bowire.Protocol.Dis.Tests;

/// <summary>Datum ids shown with their SISO-REF-010 name, values left raw (#68).</summary>
public sealed class DatumNameTests
{
    // 30000 is Status and 31300 Latitude in SISO-REF-010 enum 66; the DIS
    // sandbox's key-value records use 900000, which SISO leaves unassigned.
    private const uint Status = 30000;
    private const uint Latitude = 31300;
    private const uint Unassigned = 900000;

    private static PduHeader HeaderFor(DisPduType type) =>
        PduHeader.ForV6(1, type, DisProtocolFamily.SimulationManagement, 0);

    private static JsonElement Envelope(byte[] pdu)
    {
        using var doc = JsonDocument.Parse(BowireDisProtocol.TryBuildEnvelope(pdu, filter: null)!);
        return doc.RootElement.GetProperty("pdu").Clone();
    }

    private static byte[] Ascii(string text) => System.Text.Encoding.ASCII.GetBytes(text);

    [Fact]
    public void A_Data_Pdu_Names_Its_Assigned_Datum_Ids_And_Leaves_The_Others_Unnamed()
    {
        var data = new DataPdu(
            HeaderFor(DisPduType.Data),
            new EntityId(1, 1, 100), new EntityId(1, 1, 200),
            RequestId: 7,
            FixedDatums: [new FixedDatum(Status, 3), new FixedDatum(Unassigned, 4)],
            VariableDatums: [new VariableDatum(Latitude, 64, [1, 2, 3, 4, 5, 6, 7, 8])]);

        var pdu = Envelope(data.Marshal());

        var fixedDatums = pdu.GetProperty("fixedDatums");
        Assert.Equal(Status, fixedDatums[0].GetProperty("datumId").GetUInt32());
        Assert.Equal("Status", fixedDatums[0].GetProperty("datumName").GetString());
        Assert.Equal(3u, fixedDatums[0].GetProperty("datumValue").GetUInt32());
        Assert.Equal(Unassigned, fixedDatums[1].GetProperty("datumId").GetUInt32());
        Assert.Equal(JsonValueKind.Null, fixedDatums[1].GetProperty("datumName").ValueKind);

        var variable = pdu.GetProperty("variableDatums")[0];
        Assert.Equal("Latitude", variable.GetProperty("datumName").GetString());
        // The value stays the bytes it was: SISO names no type for the id.
        Assert.Equal(Convert.ToBase64String([1, 2, 3, 4, 5, 6, 7, 8]), variable.GetProperty("value").GetString());
    }

    [Fact]
    public void A_Comment_Pdu_Names_Its_Assigned_Datum_Ids_And_Leaves_The_Others_Unnamed()
    {
        var comment = new CommentPdu(
            HeaderFor(DisPduType.Comment),
            new EntityId(1, 3001, 5), new EntityId(0xFFFF, 0xFFFF, 0xFFFF),
            VariableDatums:
            [
                new VariableDatum(Status, 16, Ascii("OK")),
                new VariableDatum(Unassigned, 72, Ascii("callsign=")),
            ]);

        var datums = Envelope(comment.Marshal()).GetProperty("variableDatums");

        Assert.Equal("Status", datums[0].GetProperty("datumName").GetString());
        Assert.Equal(Unassigned, datums[1].GetProperty("datumId").GetUInt32());
        Assert.Equal(JsonValueKind.Null, datums[1].GetProperty("datumName").ValueKind);
    }

    [Fact]
    public void The_Name_Is_The_Siso_Description_Not_The_Identifier()
    {
        // The enum member drops the punctuation; the name keeps SISO's words.
        Assert.Equal(VariableRecordType.NotUsedInvalidValue, (VariableRecordType)0);
        Assert.Equal("Not Used (Invalid Value)", VariableRecordTypeNames.Of(0));
        Assert.Equal("Not Used (Invalid Value)", new FixedDatum(0, 0).DatumName);
        Assert.Null(VariableRecordTypeNames.Of(Unassigned));
    }
}
