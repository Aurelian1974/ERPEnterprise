using System.Text;
using Erp.Core.Contracts;
using Erp.Sales.Application.Imports;
using Erp.Sales.Application.Proformas;

namespace Erp.Sales.Tests;

/// <summary>Citirea fisierelor de comenzi (V3 3.12): CSV dupa profil, UBL 2.1 Order si EDIFACT ORDERS D96A.</summary>
public sealed class OrderImportParserTests
{
    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void An_excel_file_that_expands_too_much_is_refused_before_it_is_opened()
    {
        var bomb = Erp.Testing.Sql.TestArchives.Declaring("xl/workbook.xml", "<x/>"u8.ToArray(), 201 * 1024 * 1024);
        var error = Assert.Throws<ErpException>(() => new Erp.Sales.Infrastructure.Imports.OrderFileReader().Read(OrderImportFormat.Excel, bomb, null));
        Assert.Contains("200 MB", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public void An_excel_file_whose_sheet_is_cut_short_is_an_invalid_file_not_a_server_error()
    {
        using var workbook = new ClosedXML.Excel.XLWorkbook();
        var sheet = workbook.AddWorksheet("Comenzi");
        for (var r = 1; r <= 500; r++)
        {
            sheet.Cell(r, 1).Value = r;
        }

        using var saved = new MemoryStream();
        workbook.SaveAs(saved);
        // Foaia declara mai putin decat are, deci se citeste trunchiat.
        var lying = Erp.Testing.Sql.TestArchives.Redeclared(saved.ToArray(), 2_000, "xl/worksheets/sheet1.xml");
        var reader = new Erp.Sales.Infrastructure.Imports.OrderFileReader();
        Assert.Equal("SALES_IMPORT_PROFILE_INVALID", Assert.Throws<ErpException>(() => reader.Read(OrderImportFormat.Excel, lying, null)).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A9")]
    public void Csv_rows_are_grouped_into_messages_by_fiscal_code_delivery_point_and_reference()
    {
        var csv = string.Join("\r\n",
            "Ref;Data;CUI;GLN livrare;Cod;Cantitate;Pret;Denumire",
            "MR-1001;04.12.2026;RO14399842;5940000000024;APA2N;12;3,50;Apă plată",
            "MR-1001;04.12.2026;RO14399842;5940000000024;APA5N;6;7,25;\"Apă; 5L\"",
            ";;;;;;;",
            "MR-1002;05.12.2026;RO14399842;5940000000031;APA2N;1.200,5;;Apă plată");
        var profile = ImportColumns.FromJson(
            """{"CustomerOrderRef":1,"CustomerOrderDate":2,"BuyerFiscalCode":3,"DeliveryGln":4,"OurCode":5,"Qty":6,"UnitPrice":7,"Name":8}""",
            true, ';', ',', "dd.MM.yyyy");

        var orders = OrderParsers.FromCsv(csv, profile);

        Assert.Equal(["MR-1001", "MR-1002"], orders.Select(o => o.CustomerOrderRef));
        var first = orders[0];
        Assert.Equal((new DateOnly(2026, 12, 4), "RO14399842", "5940000000024"), (first.CustomerOrderDate!.Value, first.BuyerFiscalCode!, first.DeliveryGln!));
        Assert.Equal([(1, "APA2N", 12m, (decimal?)3.50m, "Apă plată"), (2, "APA5N", 6m, 7.25m, "Apă; 5L")],
            first.Lines.Select(l => ((int)l.LineNo, l.OurCode!, l.Qty, l.UnitPrice, l.Name!)));
        Assert.Equal((1200.5m, (decimal?)null), (orders[1].Lines[0].Qty, orders[1].Lines[0].UnitPrice));
    }

    [Fact]
    public void An_unreadable_number_names_the_row()
    {
        var profile = ImportColumns.FromJson("""{"OurCode":1,"Qty":2}""", false, ';', ',', "dd.MM.yyyy");
        var error = Assert.Throws<ErpException>(() => OrderParsers.FromCsv("APA2N;12\nAPA5N;doisprezece", profile));
        Assert.Equal("SALES_IMPORT_PROFILE_INVALID", error.Code);
        Assert.Contains("Rândul 2", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ubl_orders_are_read_by_local_name()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <Order xmlns="urn:oasis:names:specification:ubl:schema:xsd:Order-2"
                   xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                   xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cbc:ID>MR-2001</cbc:ID>
              <cbc:IssueDate>2026-12-04</cbc:IssueDate>
              <cac:BuyerCustomerParty><cac:Party>
                <cbc:EndpointID schemeID="0088">5940000000017</cbc:EndpointID>
                <cac:PartyTaxScheme><cbc:CompanyID>RO14399842</cbc:CompanyID></cac:PartyTaxScheme>
              </cac:Party></cac:BuyerCustomerParty>
              <cac:Delivery>
                <cac:DeliveryLocation><cbc:ID schemeID="0088">5940000000024</cbc:ID></cac:DeliveryLocation>
                <cac:RequestedDeliveryPeriod><cbc:StartDate>2026-12-10</cbc:StartDate></cac:RequestedDeliveryPeriod>
              </cac:Delivery>
              <cac:OrderLine><cac:LineItem>
                <cbc:ID>1</cbc:ID>
                <cbc:Quantity unitCode="H87">24</cbc:Quantity>
                <cac:Price><cbc:PriceAmount currencyID="RON">3.50</cbc:PriceAmount></cac:Price>
                <cac:Item>
                  <cbc:Name>APA PLATA 2L</cbc:Name>
                  <cac:BuyersItemIdentification><cbc:ID>C-77</cbc:ID></cac:BuyersItemIdentification>
                  <cac:StandardItemIdentification><cbc:ID schemeID="0160">5941234567890</cbc:ID></cac:StandardItemIdentification>
                </cac:Item>
              </cac:LineItem></cac:OrderLine>
            </Order>
            """;

        var order = Assert.Single(OrderParsers.FromUbl(new MemoryStream(Encoding.UTF8.GetBytes(xml))));

        Assert.Equal(("MR-2001", new DateOnly(2026, 12, 4), "RO14399842", "5940000000017", "5940000000024", new DateOnly(2026, 12, 10)),
            (order.CustomerOrderRef!, order.CustomerOrderDate!.Value, order.BuyerFiscalCode!, order.BuyerGln!, order.DeliveryGln!, order.RequestedDate!.Value));
        var line = Assert.Single(order.Lines);
        Assert.Equal(("5941234567890", "C-77", "APA PLATA 2L", "H87", 24m, (decimal?)3.50m), (line.Gtin!, line.CustomerCode!, line.Name!, line.UomCode!, line.Qty, line.UnitPrice));
    }

    [Fact]
    public void Ubl_with_a_dtd_is_refused()
    {
        const string xml = """<?xml version="1.0"?><!DOCTYPE Order [<!ENTITY x "y">]><Order><ID>&x;</ID></Order>""";
        Assert.Equal("SALES_IMPORT_PROFILE_INVALID",
            Assert.Throws<ErpException>(() => OrderParsers.FromUbl(new MemoryStream(Encoding.UTF8.GetBytes(xml)))).Code);
    }

    [Fact]
    public void Edifact_orders_messages_are_split_with_the_release_character()
    {
        const string edi = """
            UNA:+.? '
            UNB+UNOC:3+5940000000017:14+5940000000048:14+261204:0900+77'
            UNH+1+ORDERS:D:96A:UN:EAN008'
            BGM+220+MR-3001+9'
            DTM+137:20261204:102'
            DTM+2:20261210:102'
            NAD+BY+5940000000017::9'
            RFF+VA:RO14399842'
            NAD+DP+5940000000024::9'
            LIN+1++5941234567890:SRV'
            PIA+1+APA2N:SA+C-77:IN'
            IMD+F++:::APA PLATA 2L?+'
            QTY+21:12:PCE'
            PRI+AAA:3.50'
            LIN+2++5941234567906:SRV'
            QTY+21:6'
            UNS+S'
            UNT+15+1'
            UNH+2+ORDERS:D:96A:UN:EAN008'
            BGM+220+MR-3002+9'
            NAD+BY+5940000000017::9'
            LIN+1++5941234567890:SRV'
            QTY+21:1'
            UNT+5+2'
            UNZ+2+77'
            """;

        var orders = OrderParsers.FromEdifact(edi);

        Assert.Equal(["MR-3001", "MR-3002"], orders.Select(o => o.CustomerOrderRef));
        var first = orders[0];
        Assert.Equal(("RO14399842", "5940000000017", "5940000000024", new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 10)),
            (first.BuyerFiscalCode!, first.BuyerGln!, first.DeliveryGln!, first.CustomerOrderDate!.Value, first.RequestedDate!.Value));
        Assert.Equal(2, first.Lines.Count);
        var line = first.Lines[0];
        Assert.Equal(("5941234567890", "APA2N", "C-77", "APA PLATA 2L+", "PCE", 12m, (decimal?)3.50m),
            (line.Gtin!, line.OurCode!, line.CustomerCode!, line.Name!, line.UomCode!, line.Qty, line.UnitPrice));
        Assert.Equal((6m, (string?)null), (first.Lines[1].Qty, first.Lines[1].UomCode));
        Assert.Equal(1m, Assert.Single(orders[1].Lines).Qty);
    }
}

/// <summary>Repartizarea avansului pe cotele de TVA (V3 3.11).</summary>
public sealed class AdvanceSplitterTests
{
    private static readonly VatGroup[] Order4449 = [new(1, 11m, 4110.00m, 452.10m), new(2, 21m, 1392.00m, 292.32m)];

    [Fact]
    [Trait("Criteriu", "02.03-V3-A10")]
    public void A_50_percent_advance_of_order_4449_is_3123_21_split_by_vat_rate()
    {
        var split = AdvanceSplitter.Split(Order4449, 50m, null, 2, MidpointRounding.AwayFromZero);

        Assert.Equal([(11m, 2055.00m, 226.05m), (21m, 696.00m, 146.16m)], split.Select(g => (g.VatPercent, g.NetAmount, g.VatAmount)));
        Assert.Equal(3123.21m, split.Sum(g => g.NetAmount + g.VatAmount));
    }

    [Fact]
    public void An_advance_amount_is_split_proportionally_and_adds_up_exactly()
    {
        var split = AdvanceSplitter.Split(Order4449, null, 1000m, 2, MidpointRounding.AwayFromZero);

        Assert.Equal(1000m, split.Sum(g => g.NetAmount + g.VatAmount));
        Assert.Equal(730.35m, split[0].NetAmount + split[0].VatAmount);
        Assert.All(split, g => Assert.True(Math.Abs(Math.Round(g.NetAmount * g.VatPercent / 100m, 2) - g.VatAmount) <= 0.01m));
    }
}
