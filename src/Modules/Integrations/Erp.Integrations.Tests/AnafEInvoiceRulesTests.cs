using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.EInvoices;

namespace Erp.Integrations.Tests;

/// <summary>Regulile incarcarii e-Factura (02.14, 4.3 pasul 2) si citirea raspunsurilor ANAF.</summary>
public sealed class AnafEInvoiceRulesTests
{
    [Fact]
    [Trait("Criteriu", "SEC-01")]
    public void The_error_file_brings_its_messages_unless_it_has_a_dtd()
    {
        const string errors = "<header><Error errorMessage=\" CUI greșit \"/></header>";
        Assert.Equal(["CUI greșit"], AnafEInvoiceClient.ErrorsFromZip(Zip(errors)));
        Assert.Empty(AnafEInvoiceClient.ErrorsFromZip(Zip("<!DOCTYPE header>" + errors)));

        static byte[] Zip(string xml)
        {
            var content = System.Text.Encoding.UTF8.GetBytes(xml);
            return Erp.Testing.Sql.TestArchives.Declaring("5.xml", content, (uint)content.Length);
        }
    }

    [Theory]
    [Trait("Criteriu", "02.14-I2-A2")]
    [InlineData("380", "RO", "RO14399840", "14399840", "FCTEL/rest/upload?standard=UBL&cif=18547290")]
    [InlineData("381", "RO", "RO14399840", null, "FCTEL/rest/upload?standard=CN&cif=18547290")]
    [InlineData("380", "DE", "DE123456789", null, "FCTEL/rest/upload?standard=UBL&cif=18547290&extern=DA")]
    [InlineData("389", "RO", "14399840", null, "FCTEL/rest/upload?standard=UBL&cif=18547290&autofactura=DA")]
    [InlineData("380", "RO", null, "1900101400011", "FCTEL/rest/uploadb2c?standard=UBL&cif=18547290")]
    public void The_endpoint_follows_the_document_and_the_buyer(string type, string country, string? vatId, string? legalId, string expected) =>
        Assert.Equal(expected, AnafEInvoiceRules.Endpoint(type, "RO18547290", country, vatId, legalId));

    [Fact]
    public void Buyer_cif_and_backoff()
    {
        Assert.Equal("14399840", AnafEInvoiceRules.BuyerCif("RO", "RO 14399840", null));
        Assert.Equal("14399840", AnafEInvoiceRules.BuyerCif("RO", null, "14399840"));
        Assert.Null(AnafEInvoiceRules.BuyerCif("DE", "DE123456789", null));
        Assert.Null(AnafEInvoiceRules.BuyerCif("RO", null, "1900101400011"));
        Assert.Equal(new[] { 1, 5, 15, 60, 60 }, Enumerable.Range(1, 5).Select(a => (int)AnafEInvoiceRules.Backoff(a).TotalMinutes));
    }

    [Fact]
    public void The_message_list_reads_the_cifs_from_the_details_and_an_empty_interval_is_not_an_error()
    {
        var page = AnafEInvoiceClient.ParseList("""
            {"mesaje":[{"data_creare":"202612081015","cif":"18547290","id_solicitare":"5001","detalii":"Factura cu id_incarcare=5001 emisa de cif_emitent=18547290 pentru cif_beneficiar=14399840","tip":"FACTURA TRIMISA","id":"3001"}],
             "numar_total_pagini":2}
            """, 200);
        var m = Assert.Single(page.Messages);
        Assert.Equal((3001L, 5001L, "18547290", "14399840", 2), (m.Id, m.UploadIndex!.Value, m.IssuerCif, m.BuyerCif, page.TotalPages));
        Assert.Equal(new DateTime(2026, 12, 8, 8, 15, 0, DateTimeKind.Utc), m.CreatedAtAnaf);
        Assert.Equal('T', AnafEInvoiceClient.KindOf(m.Type));
        Assert.Empty(AnafEInvoiceClient.ParseList("""{"eroare":"Nu exista mesaje in intervalul selectat","titlu":"Lista Mesaje"}""", 200).Messages);
        Assert.Throws<Erp.Core.Contracts.ErpException>(() => AnafEInvoiceClient.ParseList("""{"eroare":"CIF introdus nu este valid"}""", 200));
    }
}
