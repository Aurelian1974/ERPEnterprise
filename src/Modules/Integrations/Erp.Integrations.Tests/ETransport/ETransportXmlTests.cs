using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Erp.Core.Contracts;
using Erp.Integrations.Application.ETransport;
using Erp.Integrations.Domain;
using Erp.Sales.Contracts;

namespace Erp.Integrations.Tests.ETransport;

/// <summary>XML-ul RO e-Transport v2 (02.14, 4.7): valid pe schema ANAF, fereastra de 3 zile, valabilitatea UIT-ului si datele lipsa.</summary>
public sealed class ETransportXmlTests
{
    private const string Uit = "4L5Y2W6Q0C8K4A05";

    private static readonly ETransportOrganizer Company = new("RO", "RO18547290", "Exemplu Distribuție SRL");

    [Fact]
    [Trait("Criteriu", "02.14-I6-A1")]
    public void The_delivery_note_declaration_is_valid_on_the_v2_schema()
    {
        var xml = ETransportXml.Notification(Declaration(), "RO18547290", Company);

        Validate(xml);
        var root = XDocument.Parse(xml).Root!;
        Assert.Equal(("18547290", "AV-1001"), (root.Attribute("codDeclarant")!.Value, root.Attribute("refDeclarant")!.Value));
        var notification = root.Element(ETransportXml.Ns + "notificare")!;
        Assert.Equal("30", notification.Attribute("codTipOperatiune")!.Value);
        var transport = notification.Element(ETransportXml.Ns + "dateTransport")!;
        Assert.Equal(("CJ01ABC", "18547290", "Exemplu Distribuție SRL"), (transport.Attribute("nrVehicul")!.Value, transport.Attribute("codOrgTransport")!.Value,
            transport.Attribute("denumireOrgTransport")!.Value));
        Assert.Equal("12", notification.Element(ETransportXml.Ns + "locStartTraseuRutier")!.Element(ETransportXml.Ns + "locatie")!.Attribute("codJudet")!.Value);
        Assert.Equal("40", notification.Element(ETransportXml.Ns + "locFinalTraseuRutier")!.Element(ETransportXml.Ns + "locatie")!.Attribute("codJudet")!.Value);
        Assert.Equal("1250.5", notification.Element(ETransportXml.Ns + "bunuriTransportate")!.Attribute("greutateBruta")!.Value);
    }

    [Fact]
    [Trait("Criteriu", "02.14-I6-A1")]
    public void The_uit_is_valid_five_days_or_fifteen_for_an_intra_community_acquisition()
    {
        var day = new DateOnly(2026, 12, 10);
        Assert.Equal(new DateOnly(2026, 12, 14), ETransportRules.UitValidUntil(day, "30"));
        Assert.Equal(new DateOnly(2026, 12, 24), ETransportRules.UitValidUntil(day, ETransportRules.IntraCommunityAcquisition));
        Assert.Equal("ETRANSPORT/ws/v1/upload/ETRANSP/18547290/2", ETransportRules.Endpoint("RO18547290"));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I6-A2")]
    public void A_transport_more_than_three_days_ahead_is_outside_the_window()
    {
        var today = new DateOnly(2026, 12, 8);
        Assert.True(ETransportRules.IsWithinWindow(today.AddDays(3), today));
        Assert.False(ETransportRules.IsWithinWindow(today.AddDays(4), today));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I6-A3")]
    public void Correction_deletion_confirmation_and_vehicle_change_are_valid_on_the_schema()
    {
        var original = ETransportXml.Notification(Declaration(), "18547290", Company);
        var correction = ETransportXml.Correction(original, Uit.ToLowerInvariant(), new ETransportCorrectionDto("cj-02-xyz", null, new DateOnly(2026, 12, 11)));
        Validate(correction);
        var notification = XDocument.Parse(correction).Root!.Element(ETransportXml.Ns + "notificare")!;
        Assert.Equal(Uit, notification.Elements().First().Attribute("uit")!.Value);
        Assert.Equal((new DateOnly(2026, 12, 11), "30"), ETransportXml.Read(correction));
        Assert.Equal("CJ02XYZ", notification.Element(ETransportXml.Ns + "dateTransport")!.Attribute("nrVehicul")!.Value);

        // A doua corectie inlocuieste elementul corectie, nu il dubleaza.
        Validate(ETransportXml.Correction(correction, Uit, new ETransportCorrectionDto(null, "CJ03REM", null)));

        Validate(ETransportXml.Deletion("18547290", Uit));
        Validate(ETransportXml.Confirmation("18547290", Uit, null));
        Validate(ETransportXml.VehicleChange("18547290", Uit, "B 100 XYZ", null, new DateTime(2026, 12, 10, 16, 15, 0)));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I6-A1")]
    public void Missing_data_is_reported_at_once_without_an_xml()
    {
        var incomplete = Declaration() with
        {
            VehicleNo = null,
            Unloading = new ETransportPlaceDto("DE", null, "Berlin", null),
            Lines = [new ETransportLineDto("123", "Marfă", 0m, "KGM", 0m, 0m, 0m)],
        };

        var error = Assert.Throws<ErpException>(() => ETransportXml.Notification(incomplete, "18547290", Company));

        Assert.Equal(ETransportRules.IncompleteCode, error.Code);
        Assert.Contains("vehiculului", error.Message, StringComparison.Ordinal);
        Assert.Contains("frontierei", error.Message, StringComparison.Ordinal);
        Assert.Contains("cantitatea", error.Message, StringComparison.Ordinal);
        Assert.Contains("codul tarifar 123", error.Message, StringComparison.Ordinal);
    }

    internal static ETransportDeclarationDto Declaration(DateOnly? date = null) =>
        new(1, "Sales", "Sales.DeliveryNote", 1001, "30", "101", new ETransportPartyDto("RO14399840", "Client Exemplu SRL", "RO"),
            new ETransportPlaceDto("RO", "CJ", "Cluj-Napoca", "Str. Fabricii 1"), new ETransportPlaceDto("RO", "B", "București", "Bd. Unirii 10"), "cj 01 abc",
            null, null, date ?? new DateOnly(2026, 12, 10),
            [new ETransportLineDto("08031010", "Banane calitatea I", 1200m, "KGM", 1200m, 1250.5m, 15000.456m)], "AV-1001", new DateOnly(2026, 12, 9));

    private static void Validate(string xml)
    {
        var schemas = new XmlSchemaSet();
        schemas.Add(ETransportXml.Ns.NamespaceName, Path.Combine(AppContext.BaseDirectory, "ETransport", "schema_ETR_v2_20230126.xsd"));
        var errors = new List<string>();
        XDocument.Parse(xml).Validate(schemas, (_, e) => errors.Add(e.Message));
        Assert.Empty(errors);
    }
}
