using Erp.Core.Application.Partners;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Analysis;
using Erp.Sales.Application.Approvals;
using Erp.Sales.Application.Behaviors;
using Erp.Sales.Application.Nomenclatures;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>Configurarea vanzarilor pe baza reala (02.03, V1.1): tranzactiile livrate, tipurile de documente, permisiunile, setarile, nomenclatoarele.</summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SalesConfigurationIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private sealed record TransactionRow(int Id, string Code, string Name, string Behavior, string DocumentType, byte Mode, string? ConsumptionGroup,
        bool LimitsConsumption, decimal OverTolerancePct, bool IsSystem, bool IsActive, int? CompanyId);

    private sealed record SourceRow(int TransactionTypeId, string SourceDocumentType, bool IsPrimary, byte Level, byte Measure, string? AllowedStatuses);

    [Fact]
    [Trait("Criteriu", "02.03-V1-A1")]
    public async Task Every_behavior_has_a_system_transaction_that_matches_its_declaration()
    {
        var rows = await QueryList<TransactionRow>("""
            SELECT Id, Code, Name, Behavior, DocumentType, Mode, ConsumptionGroup, LimitsConsumption, OverTolerancePct, IsSystem, IsActive, CompanyId
            FROM core.TransactionType WHERE Module = 'sales';
            """);
        var sources = await QueryList<SourceRow>("""
            SELECT s.TransactionTypeId, s.SourceDocumentType, s.IsPrimary, s.[Level], s.Measure, s.AllowedStatuses
            FROM core.TransactionTypeSource AS s JOIN core.TransactionType AS t ON t.Id = s.TransactionTypeId WHERE t.Module = 'sales';
            """);

        Assert.Equal(SalesBehaviors.Shipped.Select(t => t.Code).Order(StringComparer.Ordinal), rows.Select(r => r.Code).Order(StringComparer.Ordinal));
        foreach (var shipped in SalesBehaviors.Shipped)
        {
            var behavior = SalesBehaviors.All.Single(b => b.Behavior == shipped.Behavior);
            var row = rows.Single(r => r.Code == shipped.Code);
            Assert.Equal((shipped.Name, behavior.Behavior, behavior.DocumentType, (byte)behavior.Mode, behavior.ConsumptionGroup, behavior.LimitsConsumption),
                (row.Name, row.Behavior, row.DocumentType, row.Mode, row.ConsumptionGroup, row.LimitsConsumption));
            Assert.True(row.IsSystem && row.IsActive && row.CompanyId is null && row.OverTolerancePct == 0m, shipped.Code);

            var seeded = sources.Where(s => s.TransactionTypeId == row.Id).OrderBy(s => s.SourceDocumentType, StringComparer.Ordinal)
                .Select(s => (s.SourceDocumentType, s.IsPrimary, s.Level, s.Measure, s.AllowedStatuses)).ToList();
            var declared = behavior.Sources.OrderBy(s => s.SourceDocumentType, StringComparer.Ordinal)
                .Select(s => (s.SourceDocumentType, s.IsPrimary, (byte)s.Level, (byte)s.Measure,
                    s.DefaultStatuses.Count == 0 ? null : "[" + string.Join(",", s.DefaultStatuses) + "]")).ToList();
            Assert.Equal(declared, seeded);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A1")]
    public async Task The_core_catalog_sees_the_27_behaviors_and_lists_the_delivery_note_transactions()
    {
        await InTransaction(async services =>
        {
            Assert.Equal(27, services.GetRequiredService<ITransactionBehaviorCatalog>().All.Count(b => b.Module == "sales"));
            var notes = await services.GetRequiredService<ITransactionTypeService>().ListForUserAsync(Database.CompanyId, SalesDocumentTypes.DeliveryNote, Ct);
            Assert.Equal(["AV-CV", "AV-DL", "AV-CSG", "AV-MAN", "AV-STO"], notes.Select(t => t.Code));
        });

        // Nucleul nu are stergere de tranzactii: o tranzactie de sistem doar se dezactiveaza (V1-A1, 50010 nu are cum sa apara).
    }

    [Fact]
    public async Task The_document_types_of_the_module_exist_for_numbering_with_fiscal_delivery_notes_and_invoices()
    {
        var types = await QueryList<(string Code, bool IsFiscalDefault)>("SELECT Code, IsFiscalDefault FROM core.DocumentType WHERE ModuleCode = N'Sales' ORDER BY Code");
        Assert.Equal(Enum.GetValues<SalesDocumentType>().Select(SalesDocumentTypes.CodeOf).Append(SalesDocumentTypes.PriceChange).Append(SalesDocumentTypes.DeliveryPlan)
            .Append(SalesDocumentTypes.ConsignmentReport).Order(StringComparer.Ordinal),
            types.Select(t => t.Code));
        Assert.Equal(["Sales.CreditNote", "Sales.DeliveryNote", "Sales.Invoice"], types.Where(t => t.IsFiscalDefault).Select(t => t.Code));
    }

    [Fact]
    public async Task Permissions_and_roles_follow_the_specification()
    {
        var all = await QueryList<string>("SELECT Code FROM core.Permission WHERE ModuleCode = N'Sales' ORDER BY Code");
        Assert.Equal(typeof(SalesPermissions).GetFields().Select(f => (string)f.GetRawConstantValue()!).Order(StringComparer.Ordinal), all);

        async Task<IReadOnlyList<string>> Of(string role) => await QueryList<string>("""
            SELECT p.Code FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = @Role AND p.ModuleCode = N'Sales' ORDER BY p.Code;
            """, new { Role = role });

        Assert.Equal(all, await Of("SEF_VANZARI"));
        Assert.Equal(all, await Of("ADMIN"));
        Assert.Equal(all, await Of("DIRECTOR_COMERCIAL"));
        Assert.Equal(["Sales.Commission.View", "Sales.Credit.ViewExposure", "Sales.CustomerItem.Manage", "Sales.CustomerTerms.View", "Sales.DeliveryNote.Edit",
            "Sales.DeliveryNote.Validate", "Sales.DeliveryNote.View", "Sales.Discount.View", "Sales.Invoice.Edit", "Sales.Invoice.Validate", "Sales.Invoice.View",
            "Sales.Invoice.WithDelivery", "Sales.Order.Cancel", "Sales.Order.CloseLine", "Sales.Order.Confirm", "Sales.Order.Edit", "Sales.Order.View",
            "Sales.Price.Override", "Sales.PriceList.View", "Sales.Proforma.Edit", "Sales.Proforma.Issue", "Sales.Proforma.View", "Sales.Quote.Cancel",
            "Sales.Quote.Edit", "Sales.Quote.Reserve", "Sales.Quote.Send", "Sales.Quote.View", "Sales.Report.View", "Sales.Return.Edit", "Sales.Return.View"],
            await Of("AGENT_VANZARI"));
        Assert.Equal(["Sales.Approval.Value", "Sales.Commission.View", "Sales.Credit.ViewExposure", "Sales.CustomerItem.Manage", "Sales.CustomerTerms.View",
            "Sales.Discount.View", "Sales.Order.Cancel", "Sales.Order.CloseLine", "Sales.Order.Confirm", "Sales.Order.Edit", "Sales.Order.View",
            "Sales.Price.ViewCost", "Sales.PriceChange.Prepare", "Sales.PriceList.View", "Sales.Proforma.Edit", "Sales.Proforma.Issue", "Sales.Proforma.View",
            "Sales.Quote.Cancel", "Sales.Quote.Edit", "Sales.Quote.Reserve", "Sales.Quote.Send", "Sales.Quote.View", "Sales.Rebate.Manage", "Sales.Report.View",
            "Sales.Report.ViewMargin", "Sales.Return.Edit", "Sales.Return.View"], await Of("KEY_ACCOUNT"));
        Assert.Equal(["Sales.BillingPlan.Manage", "Sales.Credit.Edit", "Sales.Credit.Validate", "Sales.CustomerItem.Manage", "Sales.CustomerTerms.View",
            "Sales.DeliveryNote.Confirm",
            "Sales.DeliveryNote.View", "Sales.EInvoice.Correct", "Sales.EInvoice.Resubmit", "Sales.EInvoice.View", "Sales.Invoice.Advance",
            "Sales.Invoice.AssetLine", "Sales.Invoice.Edit", "Sales.Invoice.Mass", "Sales.Invoice.Validate", "Sales.Invoice.View", "Sales.Invoice.WithDelivery",
            "Sales.Order.View", "Sales.Price.Override", "Sales.PriceList.View", "Sales.Proforma.Cancel", "Sales.Proforma.Edit",
            "Sales.Proforma.Issue", "Sales.Proforma.LinkPayment", "Sales.Proforma.View", "Sales.Quote.View", "Sales.Return.View"], await Of("OPERATOR_FACTURARE"));
        Assert.Equal(["Sales.Commission.View", "Sales.Credit.ViewExposure", "Sales.CustomerTerms.View", "Sales.Discount.View", "Sales.EInvoice.Correct",
            "Sales.EInvoice.View", "Sales.ETransport.Manage", "Sales.ExceptionLog.View", "Sales.Invoice.View", "Sales.Invoice.ViewCost",
            "Sales.Order.ReleaseAdvanceHold", "Sales.Order.View", "Sales.Price.ViewCost", "Sales.PriceList.View", "Sales.Proforma.LinkPayment",
            "Sales.Proforma.View", "Sales.Quote.View", "Sales.Report.View", "Sales.Report.ViewMargin", "Sales.Return.View"], await Of("CONTABIL_CLIENTI"));
        Assert.Equal(["Sales.CustomerTerms.View", "Sales.DeliveryNote.Edit", "Sales.DeliveryNote.View", "Sales.DeliveryOrder.Pick", "Sales.DeliveryOrder.View",
            "Sales.PriceChange.Prepare", "Sales.PriceList.View", "Sales.Return.Receive", "Sales.Return.View"], await Of("GESTIONAR"));
        Assert.Equal(["Sales.Commission.View", "Sales.CustomerTerms.View", "Sales.DeliveryNote.View", "Sales.DeliveryOrder.View", "Sales.Discount.View",
            "Sales.EInvoice.View", "Sales.ExceptionLog.View", "Sales.Invoice.View", "Sales.Order.View", "Sales.PriceList.View", "Sales.Proforma.View",
            "Sales.Quote.View", "Sales.Report.View", "Sales.Return.View"], await Of("AUDITOR"));
        Assert.Equal(["Sales.CustomerTerms.View", "Sales.DeliveryNote.View", "Sales.Discount.View", "Sales.Invoice.View", "Sales.Order.CloseLine", "Sales.Order.Confirm",
            "Sales.Order.Edit", "Sales.Order.Import", "Sales.Order.View", "Sales.PriceList.View", "Sales.Proforma.Edit", "Sales.Proforma.View", "Sales.Return.Edit",
            "Sales.Return.View"], await Of("OPERATOR_COMENZI"));
    }

    [Fact]
    public async Task Activating_a_company_creates_default_settings_and_the_document_series_once()
    {
        var company = await NewCompany();
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(company, 1, Ct), company);
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(company, 1, Ct), company);

        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM sales.SalesSettings WHERE CompanyId = @company", new { company }));
        var series = await QueryList<(string Code, string Prefix, bool IsFiscal)>("""
            SELECT t.Code, n.Prefix, n.IsFiscal FROM core.NumberSeries AS n JOIN core.DocumentType AS t ON t.Id = n.DocumentTypeId
            WHERE n.CompanyId = @company AND t.ModuleCode = N'Sales' AND n.[Year] = YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)) AND n.IsDefault = 1 ORDER BY t.Code;
            """, new { company });
        Assert.Equal(11, series.Count);
        Assert.Equal(("Sales.PriceChange", "MPV", false), series.Single(s => s.Code == SalesDocumentTypes.PriceChange));
        // Lista BAZA goala, implicita, in lei, cu aprobare (V2 5.2), o singura data.
        Assert.Equal((1, true, true), await Query<(int, bool, bool)>(
            "SELECT COUNT(*), CAST(MAX(CAST(IsDefault AS int)) AS bit), CAST(MAX(CAST(RequiresApproval AS int)) AS bit) FROM sales.PriceList WHERE CompanyId = @company",
            new { company }));
        Assert.Equal(("Sales.DeliveryNote", "AV", true), series.Single(s => s.Code == SalesDocumentTypes.DeliveryNote));
        Assert.Equal(("Sales.Invoice", "FV", true), series.Single(s => s.Code == SalesDocumentTypes.Invoice));
        Assert.Equal(("Sales.Order", "CV", false), series.Single(s => s.Code == SalesDocumentTypes.Order));
        Assert.DoesNotContain(series, s => s.Code == SalesDocumentTypes.CreditNote);

        var settings = await Send(new GetSalesSettings(), companyId: company);
        Assert.Equal((CreditCheckMode.Block, CreditCheckPoint.OrderConfirm | CreditCheckPoint.Delivery, (short)30, (short)48, (short)14, (short)60, (short)381),
            (settings.CreditCheckMode, settings.CreditCheckPoints, settings.OverdueBlockDays, settings.CreditReleaseValidHours, settings.ReservationExpiryDays,
                settings.MaxPaymentTermDays, settings.EInvoiceCreditNoteFormat));
        Assert.Equal(await Query<int>("SELECT Id FROM core.PaymentMethod WHERE Code = N'OP'"), settings.DefaultPaymentMethodId);
        Assert.NotEmpty(settings.RowVersion);
    }

    [Fact]
    public async Task An_inactive_company_is_skipped_without_error_so_the_FirmaModificata_consumer_does_not_fail()
    {
        var company = await NewCompany();
        await Query<int>("UPDATE core.Company SET IsActive = 0 WHERE Id = @company; SELECT @@ROWCOUNT;", new { company });

        await InTransaction(services => new Erp.Sales.Infrastructure.Events.InitializeCompanySales(services.GetRequiredService<ISalesSettingsStore>())
            .HandleAsync(new FirmaModificata("1", "Firmă inactivă", true, false) { CompanyId = company }, Ct), company);

        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM sales.SalesSettings WHERE CompanyId = @company", new { company }));
        var missing = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Query<int>(
            "EXEC sales.usp_SalesSettings_Ensure @CompanyId = -1, @UserId = 1; SELECT 0;"));
        Assert.Equal(52018, missing.Number);
    }

    [Fact]
    [Trait("Criteriu", "02.14-I2-A1")]
    public async Task A_company_without_a_settings_row_reads_the_default_invoicing_settings()
    {
        // Validarea facturii cu portul e-Factura pornit citeste setarile facturarii (PDF-ul in XML) inainte ca firma sa le fi salvat (gasit de E2E-ul I7).
        var company = await NewCompany();
        SalesInvoicingSettingsDto? settings = null;
        await InTransaction(async services => settings = await services.GetRequiredService<ISalesInvoicingSettingsStore>().GetAsync(company, Ct), company);

        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM sales.SalesSettings WHERE CompanyId = @company", new { company }));
        Assert.NotNull(settings);
        Assert.Equal(((byte)0, "20:00", true, true, (byte)1, false, false, (byte)5, (short)30, 5000m),
            (settings.MassInvoicingMode, settings.MassInvoicingTime, settings.MassInvoicingAutoValidate, settings.EmailOnValidation, settings.EInvoiceSendMode,
                settings.EInvoiceForeignPartners, settings.EInvoiceAttachPdf, settings.EInvoiceSendDeadlineDays, settings.PublicAuthorityMaxTermDays,
                settings.CashPaymentLimitAmount));
    }

    [Fact]
    public async Task A_company_without_sales_settings_is_told_what_to_do_until_the_worker_creates_them()
    {
        var company = await NewCompany();
        // Cele cinci citiri care cer randul din sales.SalesSettings.
        Func<IServiceProvider, Task>[] reads =
        [
            s => s.GetRequiredService<ISalesAnalysisStore>().GetSettingsAsync(company, Ct),
            s => s.GetRequiredService<IDiscountStore>().GetSettingsAsync(company, Ct),
            s => s.GetRequiredService<ISalesOrderStore>().LoadSettingsAsync(company, 0, Ct),
            s => s.GetRequiredService<IQuoteStore>().LoadLineDataAsync(company, Database.CustomerId, new DateOnly(2026, 12, 17), [], Ct),
            s => s.GetRequiredService<ISalesApprovalStore>().PlanAsync(company, 1, SalesDocumentType.SalesOrder, 100m, 0, Ct),
        ];
        foreach (var read in reads)
        {
            var error = await Assert.ThrowsAsync<ErpException>(() => InTransaction(read, company));
            Assert.Equal((ErpErrorKind.Conflict, "SALES_SETTINGS_INVALID"), (error.Kind, error.Code));
            Assert.Contains("reîncărcați pagina", error.Message, StringComparison.Ordinal);
            Assert.Contains("ErpWorker", error.Message, StringComparison.Ordinal);
        }

        // Dupa evenimentul de firma, aceleasi citiri raspund.
        await InTransaction(s => s.GetRequiredService<ISalesSettingsStore>().EnsureAsync(company, 1, Ct), company);
        foreach (var read in reads)
        {
            await InTransaction(read, company);
        }
    }

    [Fact]
    public async Task Settings_are_saved_validated_and_protected_against_concurrent_edits()
    {
        var company = await NewCompany();
        var first = await Send(new GetSalesSettings(), companyId: company);
        var warehouse = FakeWarehouseLookup.Add(company);

        var saved = await Send(Edit(first, s => s with { DeliveryTolerancePct = 3m, CreditCheckMode = CreditCheckMode.Warn, OverdueBlockDays = 45,
            DefaultDeliveryWarehouseId = warehouse, EInvoiceCreditNoteFormat = 380 }), companyId: company);
        var read = await Send(new GetSalesSettings(), companyId: company);
        Assert.Equal((3m, CreditCheckMode.Warn, (short)45, warehouse, (short)380),
            (read.DeliveryTolerancePct, read.CreditCheckMode, read.OverdueBlockDays, read.DefaultDeliveryWarehouseId, read.EInvoiceCreditNoteFormat));
        Assert.Equal(saved.RowVersion, read.RowVersion);

        // Versiunea veche: 52017. Blocarea fara moment de verificare: validare. Gestiunea altei firme: refuzata.
        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(Edit(first), companyId: company));
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", stale.Code);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(Edit(read, s => s with { CreditCheckMode = CreditCheckMode.Block,
            CreditCheckPoints = CreditCheckPoint.None }), companyId: company));
        var foreign = await Assert.ThrowsAsync<ErpException>(() => Send(Edit(read, s => s with { DefaultDeliveryWarehouseId = FakeWarehouseLookup.Add(Database.OtherCompanyId) }),
            companyId: company));
        Assert.Equal("SALES_SETTINGS_INVALID", foreign.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A14")]
    public async Task The_seeded_nomenclatures_are_complete_and_rerunning_the_seed_keeps_the_customer_names()
    {
        Assert.Equal(["DISTRIB", "HORECA", "INSTIT", "PF", "RETAIL"], (await Send(new GetSalesNomenclature(SalesNomenclatureKind.CustomerGroup))).Where(r => r.IsSystem).Select(r => r.Code));
        // Celelalte teste ale clasei adauga valori proprii in aceeasi baza: se numara doar cele livrate.
        Assert.Equal(5, (await Send(new GetSalesNomenclature(SalesNomenclatureKind.SalesChannel))).Count(r => r.IsSystem));
        var shipping = await Send(new GetSalesNomenclature(SalesNomenclatureKind.ShippingMethod));
        Assert.True(shipping.Single(s => s.Code == "PROPRIU").RequiresVehicle);
        var reasons = (await Send(new GetSalesNomenclature(SalesNomenclatureKind.ReasonCode))).Where(r => r.IsSystem).ToList();
        Assert.Equal(34, reasons.Count);
        Assert.Equal(4, reasons.Count(r => r.ReasonKind == ReasonKind.DeliveryDifference));

        // Clientul redenumeste o valoare livrata; seed-ul rulat din nou nu dubleaza si nu suprascrie (MIG-06).
        var horeca = (await Send(new GetSalesNomenclature(SalesNomenclatureKind.CustomerGroup))).Single(r => r.Code == "HORECA");
        await Send(new SaveSalesNomenclature(SalesNomenclatureKind.CustomerGroup, horeca.Id, "HORECA", "HoReCa Cluj", true, PaymentTermDays: 15,
            CreditCheckMode: CreditCheckMode.Warn, RowVersion: horeca.RowVersion));
        var seed = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "src", "Modules", "Sales", "Erp.Sales.Infrastructure", "Database", "Seed",
            "05_Nomenclatures.sql"), Ct);
        await Query<int>(seed + "\nSELECT 0;");
        var groups = await Send(new GetSalesNomenclature(SalesNomenclatureKind.CustomerGroup));
        Assert.Equal(5, groups.Count(r => r.IsSystem));
        Assert.Equal(("HoReCa Cluj", (short?)15), (groups.Single(r => r.Code == "HORECA").Name, groups.Single(r => r.Code == "HORECA").PaymentTermDays));
        Assert.Equal(34, (await Send(new GetSalesNomenclature(SalesNomenclatureKind.ReasonCode))).Count(r => r.IsSystem));
    }

    [Fact]
    public async Task Nomenclature_codes_are_unique_case_insensitive_and_shipped_codes_are_locked()
    {
        var code = "Z" + Guid.NewGuid().ToString("N")[..6];
        var saved = await Send(new SaveSalesNomenclature(SalesNomenclatureKind.SalesChannel, null, code.ToLowerInvariant(), "Canal nou", true));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveSalesNomenclature(SalesNomenclatureKind.SalesChannel, null, code, "Altul", true)));
        Assert.Equal("SALES_CODE_DUPLICATE", duplicate.Code);
        Assert.Equal(code.ToUpperInvariant(), (await Send(new GetSalesNomenclature(SalesNomenclatureKind.SalesChannel))).Single(r => r.Id == saved.Id).Code);

        var reason = (await Send(new GetSalesNomenclature(SalesNomenclatureKind.ReasonCode))).Single(r => r.Code == "PROMISIUNE");
        var locked = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveSalesNomenclature(SalesNomenclatureKind.ReasonCode, reason.Id, "PROMIS", reason.Name,
            true, ReasonKind.CreditRelease, true, RowVersion: reason.RowVersion)));
        Assert.Equal("SALES_CODE_LOCKED", locked.Code);
        // Acelasi cod de motiv e permis pe alt tip (unic pe tip).
        await Send(new SaveSalesNomenclature(SalesNomenclatureKind.ReasonCode, null, "PROMISIUNE", "Altă promisiune", true, ReasonKind.DocumentCancel));
        // Dezactivarea unei valori livrate e permisa.
        await Send(new SaveSalesNomenclature(SalesNomenclatureKind.ReasonCode, reason.Id, reason.Code, reason.Name, false, ReasonKind.CreditRelease, true,
            RowVersion: reason.RowVersion));
    }

    [Fact]
    public async Task Payment_methods_are_shared_in_the_core_with_their_UNCL_4461_codes()
    {
        var list = await Send(new GetPaymentMethods());
        Assert.Equal(14, list.MeansCodes.Count);
        Assert.Equal(["NUM", "OP", "CARD", "DD", "CMP", "CEC", "BO", "RAMB"], list.Methods.Where(m => m.IsSystem).Select(m => m.Code));
        Assert.Equal("42", list.Methods.Single(m => m.Code == "OP").PaymentMeansCode);

        var code = "POS" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();
        var saved = await Send(new SavePaymentMethod(null, code, "Card POS terminal", "48", 3, true, true, 90, null));
        Assert.Equal("48", (await Send(new GetPaymentMethods())).Methods.Single(m => m.Id == saved.Id).PaymentMeansCode);
        var badCode = await Assert.ThrowsAsync<ErpException>(() => Send(new SavePaymentMethod(null, "X" + code, "Greșit", "999", 7, false, true, 99, null)));
        Assert.Equal(ErpErrorKind.Validation, badCode.Kind);
        var op = list.Methods.Single(m => m.Code == "OP");
        await Assert.ThrowsAsync<ErpException>(() => Send(new SavePaymentMethod(op.Id, "OPX", op.Name, op.PaymentMeansCode, op.Kind, false, true, op.SortOrder,
            op.RowVersion)));
    }

    private static SaveSalesSettings Edit(SalesSettingsDto s, Func<SaveSalesSettings, SaveSalesSettings>? change = null)
    {
        var save = new SaveSalesSettings(s.AllowInvoiceWithDelivery, s.AllowAdvanceInvoices, s.DeliveryTolerancePct, s.UnderDeliveryAutoClosePct,
            s.ReserveOnConfirm, s.ReservationExpiryDays, s.CreditCheckMode, s.CreditCheckPoints, s.CreditExposureIncludesOrders, s.OverdueBlockDays,
            s.CreditReleaseValidHours, s.QuoteValidityDays, s.RequiresCustomerOrderRef, s.DefaultInvoiceGrouping, s.UninvoicedDeliveryAlertDays,
            s.MaxPaymentTermDays, s.DefaultDeliveryWarehouseId, s.DefaultPaymentMethodId, s.EInvoiceSendDeadlineDays, s.EInvoiceDeadlineKind,
            s.EInvoiceCreditNoteFormat, s.RowVersion);
        return change is null ? save : change(save);
    }
}
