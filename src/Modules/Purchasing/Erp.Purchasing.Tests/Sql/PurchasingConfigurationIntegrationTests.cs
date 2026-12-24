using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Analysis;
using Erp.Purchasing.Application.Behaviors;
using Erp.Purchasing.Application.Buyers;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Configurarea Achizitiilor pe SQL Server real (02.04, A1.1): tranzactiile livrate si sursele lor, setarile firmei cu seriile ei, achizitorii
/// responsabili, permisiunile si rolurile. Baza e creata cu collation-ul fix case sensitive al produsului (A1-A14).
/// </summary>
[Trait("Category", "Integration")]
public sealed class PurchasingConfigurationIntegrationTests(PurchasingDatabase database) : PurchasingTestBase(database), IClassFixture<PurchasingDatabase>
{
    private sealed record TransactionRow(int Id, string Code, string Name, string Behavior, string DocumentType, byte Mode, string? ConsumptionGroup, bool LimitsConsumption,
        decimal OverTolerancePct, bool IsSystem, bool IsActive, int? CompanyId);

    private sealed record SourceRow(int TransactionTypeId, string SourceDocumentType, bool IsPrimary, byte Level, byte Measure, string? AllowedStatuses);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    [Fact]
    [Trait("Criteriu", "02.04-A1-A1")]
    public async Task Every_behavior_has_a_system_transaction_that_matches_its_declaration()
    {
        var rows = await QueryList<TransactionRow>("""
            SELECT Id, Code, Name, Behavior, DocumentType, Mode, ConsumptionGroup, LimitsConsumption, OverTolerancePct, IsSystem, IsActive, CompanyId
            FROM core.TransactionType WHERE Module = 'purch';
            """);
        var sources = await QueryList<SourceRow>("""
            SELECT s.TransactionTypeId, s.SourceDocumentType, s.IsPrimary, s.[Level], s.Measure, s.AllowedStatuses
            FROM core.TransactionTypeSource AS s JOIN core.TransactionType AS t ON t.Id = s.TransactionTypeId WHERE t.Module = 'purch';
            """);

        Assert.Equal(PurchaseBehaviors.Shipped.Select(t => t.Code).Order(StringComparer.Ordinal), rows.Select(r => r.Code).Order(StringComparer.Ordinal));
        foreach (var shipped in PurchaseBehaviors.Shipped)
        {
            var behavior = PurchaseBehaviors.All.Single(b => b.Behavior == shipped.Behavior);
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
    [Trait("Criteriu", "02.04-A1-A1")]
    public async Task The_behavior_catalog_of_the_core_sees_all_28_behaviors_and_the_shipped_transactions_are_listed_for_an_administrator()
    {
        await InTransaction(async services =>
        {
            Assert.Equal(28, services.GetRequiredService<ITransactionBehaviorCatalog>().All.Count(b => b.Module == "purch"));
            var receipts = await services.GetRequiredService<ITransactionTypeService>().ListForUserAsync(Database.CompanyId,
                PurchaseDocumentTypes.GoodsReceipt, Ct);
            Assert.Equal(["NIR-CF", "NIR-AV", "NIR-FF", "NIR-MAN", "NIR-IMP"], receipts.Select(t => t.Code));
        });
    }

    [Fact]
    public async Task The_document_types_of_the_module_exist_for_numbering()
    {
        var codes = await QueryList<string>("SELECT Code FROM core.DocumentType WHERE ModuleCode = N'Purchasing' ORDER BY Code");
        Assert.Equal(Enum.GetValues<PurchaseDocumentType>().Select(PurchaseDocumentTypes.CodeOf).Order(StringComparer.Ordinal), codes);
    }

    [Fact]
    public async Task Permissions_and_roles_follow_the_specification()
    {
        var all = await QueryList<string>("SELECT Code FROM core.Permission WHERE ModuleCode = N'Purch' ORDER BY Code");
        Assert.Equal(typeof(PurchasingPermissions).GetFields().Select(f => (string)f.GetRawConstantValue()!).Order(StringComparer.Ordinal), all);

        async Task<IReadOnlyList<string>> Of(string role) => await QueryList<string>("""
            SELECT p.Code FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = @Role AND p.ModuleCode = N'Purch' ORDER BY p.Code;
            """, new { Role = role });

        Assert.Equal(all, await Of("SEF_ACHIZITII"));
        Assert.Equal(all, await Of("ADMIN"));
        // A3 8: Achizitorul gestioneaza si trimite comenzile; directorii si ceilalti le consulta; AUDITOR primeste toate permisiunile „.View”.
        // A7 8: rapoartele, performanța, editarea evaluărilor, tabloul de bord și propunerile de termen.
        Assert.Equal(["Purch.Dashboard.View", "Purch.Inbox.View", "Purch.Invoice.DecideDifferences", "Purch.Invoice.View", "Purch.LeadTime.Accept", "Purch.Need.Manage",
            "Purch.Order.Manage", "Purch.Order.Send", "Purch.Order.View", "Purch.Performance.View", "Purch.PriceList.Manage", "Purch.PriceList.View", "Purch.Quotation.Award",
            "Purch.Receipt.View", "Purch.Report.View", "Purch.Report.ViewValue", "Purch.Request.Create", "Purch.Return.Edit", "Purch.Return.Manual", "Purch.Rfq.Manage",
            "Purch.SupplierEvaluation.Edit", "Purch.SupplierItem.Manage", "Purch.SupplierTerms.Manage", "Purch.SupplierTerms.View"],
            await Of("ACHIZITOR"));
        Assert.Equal(["Purch.Request.Create"], await Of("SOLICITANT"));
        // A5 8: contabilul de furnizori are facturile, fără validarea fără SPV și înaintea aprobării; contabilul șef are tot.
        // A6 8: și DVI-ul, ratele vamale și repartizarea costurilor.
        Assert.Equal(["Purch.CostSplitTemplate.Manage", "Purch.Customs.Edit", "Purch.Customs.Reverse", "Purch.Customs.Validate", "Purch.Customs.View",
            "Purch.CustomsTariff.Manage", "Purch.ExceptionLog.View", "Purch.Inbox.Process", "Purch.Inbox.View", "Purch.Invoice.DecideDifferences", "Purch.Invoice.Edit",
            "Purch.Invoice.EditVat", "Purch.Invoice.Reverse", "Purch.Invoice.Validate", "Purch.Invoice.View", "Purch.LandedCost.Edit", "Purch.Order.View",
            "Purch.PriceList.View", "Purch.Receipt.EditPrice", "Purch.Receipt.View", "Purch.Report.View", "Purch.Report.ViewValue", "Purch.SupplierItem.Manage",
            "Purch.SupplierTerms.View"], await Of("CONTABIL_FURNIZORI"));
        Assert.Equal(["Purch.Customs.View", "Purch.ImportShipment.Manage", "Purch.Invoice.View", "Purch.LandedCost.Edit", "Purch.Order.View", "Purch.Receipt.View"],
            await Of("ACHIZITOR_IMPORT"));
        Assert.Contains("Purch.Invoice.ValidateWithoutSpv", await Of("CONTABIL_SEF"));
        // A4 8: gestionarul inregistreaza avizele, numara, valideaza NIR-urile si face retururi.
        Assert.Equal(["Purch.DeliveryNote.Manage", "Purch.Order.View", "Purch.PriceList.View", "Purch.Receipt.Edit", "Purch.Receipt.Validate", "Purch.Receipt.View",
            "Purch.Request.Create", "Purch.Return.Edit"],
            await Of("GESTIONAR"));
        Assert.Equal(["Purch.Order.View"], await Of("DIRECTOR_FINANCIAR"));
        Assert.Equal(["Purch.Order.View"], await Of("DIRECTOR_GENERAL"));
        Assert.Equal(["Purch.Customs.View", "Purch.Dashboard.View", "Purch.ExceptionLog.View", "Purch.Inbox.View", "Purch.Invoice.View", "Purch.Order.View",
            "Purch.Performance.View", "Purch.PriceList.View", "Purch.Receipt.View", "Purch.Report.View", "Purch.Report.ViewValue", "Purch.SupplierTerms.View"],
            await Of("AUDITOR"));
    }

    [Fact]
    public async Task Activating_a_company_creates_default_settings_and_the_document_series_once()
    {
        var company = await NewCompany();
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseSettings WHERE CompanyId = @company", new { company }));

        await InTransaction(services => services.GetRequiredService<IPurchaseSettingsStore>().EnsureAsync(company, 1, Ct), company);
        await InTransaction(services => services.GetRequiredService<IPurchaseSettingsStore>().EnsureAsync(company, 1, Ct), company);

        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseSettings WHERE CompanyId = @company", new { company }));
        var series = await QueryList<(string Code, string Prefix)>("""
            SELECT t.Code, n.Prefix FROM core.NumberSeries AS n JOIN core.DocumentType AS t ON t.Id = n.DocumentTypeId
            WHERE n.CompanyId = @company AND t.ModuleCode = N'Purchasing' AND n.[Year] = YEAR(CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)) AND n.IsDefault = 1 ORDER BY t.Code;
            """, new { company });
        Assert.Equal(14, series.Count);
        Assert.Equal(("Purchasing.SupplierEvaluation", "EVF"), series.Single(s => s.Code == PurchaseDocumentTypes.SupplierEvaluation));
        Assert.Equal(("Purchasing.ReceiptReport", "PVR"), series.Single(s => s.Code == PurchaseDocumentTypes.ReceiptReport));
        Assert.Equal(("Purchasing.GoodsReceipt", "NIR"), series.Single(s => s.Code == PurchaseDocumentTypes.GoodsReceipt));
        Assert.Equal(("Purchasing.PurchaseOrder", "CF"), series.Single(s => s.Code == PurchaseDocumentTypes.PurchaseOrder));
        // Facturile si stornarile primite au registre separate, deci prefixe diferite (altfel FF000001 ar aparea de doua ori).
        Assert.Equal(("Purchasing.SupplierInvoice", "FF"), series.Single(s => s.Code == PurchaseDocumentTypes.SupplierInvoice));
        Assert.Equal(("Purchasing.SupplierCreditNote", "FS"), series.Single(s => s.Code == PurchaseDocumentTypes.SupplierCreditNote));
        Assert.DoesNotContain(series, s => s.Code is PurchaseDocumentTypes.SupplierProforma);
        Assert.Equal(("Purchasing.ImportCustomsDeclaration", "DVI"), series.Single(s => s.Code == PurchaseDocumentTypes.ImportCustomsDeclaration));

        var saved = await Send(new GetPurchaseSettings(), companyId: company);
        Assert.Equal((RequiresOrderPolicy.Warn, 0.5m, 10m, true, true, false), (saved.RequiresOrder, saved.PriceVarianceTolerancePct,
            saved.PriceVarianceToleranceAmount, saved.AllowInvoiceWithReceipt, saved.EInvoiceAutoMatch, saved.EInvoiceAutoDraft));
        Assert.NotEmpty(saved.RowVersion);
    }

    [Fact]
    public async Task An_inactive_company_is_skipped_without_error_so_the_FirmaModificata_consumer_does_not_fail()
    {
        var company = await NewCompany();
        await Query<int>("UPDATE core.Company SET IsActive = 0 WHERE Id = @company; SELECT @@ROWCOUNT;", new { company });

        await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Purchasing.Infrastructure.Events.InitializeCompanyPurchasing>(services).HandleAsync(new FirmaModificata("1", "Firmă inactivă", true, false) { CompanyId = company }, Ct),
            company);

        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseSettings WHERE CompanyId = @company", new { company }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.NumberSeries WHERE CompanyId = @company", new { company }));

        // Firma inexistenta ramane o eroare.
        var missing = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Query<int>(
            "EXEC purch.usp_PurchaseSettings_Ensure @CompanyId = -1, @UserId = 1; SELECT 0;"));
        Assert.Equal(53015, missing.Number);
    }

    [Fact]
    public async Task Simultaneous_first_opens_of_the_settings_initialize_the_company_once()
    {
        // Citirea setarilor (interogare, fara tranzactia pipeline-ului) initializeaza firma; procedura isi deschide tranzactia si serializeaza.
        var company = await NewCompany();
        var reads = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Send(new GetPurchaseSettings(), companyId: company)));

        Assert.All(reads, r => Assert.Equal(reads[0].RowVersion, r.RowVersion));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseSettings WHERE CompanyId = @company", new { company }));
        Assert.Equal(14, await Query<int>("SELECT COUNT(*) FROM core.NumberSeries WHERE CompanyId = @company", new { company }));
    }

    private static SavePurchaseSettings Edit(PurchaseSettingsDto s, Func<SavePurchaseSettings, SavePurchaseSettings>? change = null)
    {
        var save = new SavePurchaseSettings(s.AllowInvoiceWithReceipt, s.ReceiptTolerancePct, s.UnderDeliveryAutoClosePct, s.RequiresOrder,
            s.RequiresOrderAboveAmount, s.BlindReceipt, s.ReceiptDateRule, s.PriceVarianceTolerancePct, s.PriceVarianceToleranceAmount,
            s.QtyVarianceTolerancePct, s.EInvoiceAutoMatch, s.EInvoiceAutoLearn, s.EInvoiceAutoDraft, s.DefaultReceiptWarehouseId, s.OrderPdfTemplateId,
            s.RowVersion, s.OrderConfirmationRequired, s.OrderConfirmationReminderDays, s.OverdueReminderDays, s.OrderReapprovalTolerancePct, s.OrderSendMode);
        return change is null ? save : change(save);
    }

    [Fact]
    public async Task The_order_settings_of_A3_are_saved_and_validated()
    {
        var company = await NewCompany();
        var first = await Send(new GetPurchaseSettings(), companyId: company);
        Assert.Equal((false, (byte)2, (byte)1, 0m, (byte)1), (first.OrderConfirmationRequired, first.OrderConfirmationReminderDays, first.OverdueReminderDays,
            first.OrderReapprovalTolerancePct, first.OrderSendMode));

        await Send(Edit(first, s => s with { OrderConfirmationRequired = true, OrderConfirmationReminderDays = 3, OverdueReminderDays = 2,
            OrderReapprovalTolerancePct = 5m, OrderSendMode = 2 }), companyId: company);
        var saved = await Send(new GetPurchaseSettings(), companyId: company);
        Assert.Equal((true, (byte)3, (byte)2, 5m, (byte)2), (saved.OrderConfirmationRequired, saved.OrderConfirmationReminderDays, saved.OverdueReminderDays,
            saved.OrderReapprovalTolerancePct, saved.OrderSendMode));

        await Assert.ThrowsAnyAsync<Exception>(() => Send(Edit(saved, s => s with { OrderSendMode = 3 }), companyId: company));
    }

    [Fact]
    public async Task The_need_and_quotation_settings_of_A2_are_saved_validated_and_kept_when_omitted()
    {
        var company = await NewCompany();
        var first = await Send(new GetPurchaseSettings(), companyId: company);
        Assert.Equal(((short)7, 20000m, (byte)3, (byte)5, (byte)1, (short)24), (first.NeedReviewDays, first.RfqRequiredAboveRon, first.MinQuotesCount,
            first.RfqResponseDays, first.QuoteComparisonBasis, first.ApprovalReminderHours));

        await Send(Edit(first, s => s with { NeedReviewDays = 14, RfqRequiredAboveRon = 15000m, MinQuotesAboveRon = 30000m, MinQuotesCount = 2, RfqResponseDays = 7,
            QuoteComparisonBasis = 2, QuoteWeightPrice = 60, QuoteWeightLeadTime = 20, QuoteWeightPaymentTerm = 10, QuoteWeightRating = 10,
            ApprovalReminderHours = 48 }), companyId: company);
        var saved = await Send(new GetPurchaseSettings(), companyId: company);
        Assert.Equal(((short)14, 15000m, 30000m, (byte)2, (byte)7, (byte)2, (byte)60, (byte)20, (byte)10, (byte)10, (short)48), (saved.NeedReviewDays,
            saved.RfqRequiredAboveRon, saved.MinQuotesAboveRon, saved.MinQuotesCount, saved.RfqResponseDays, saved.QuoteComparisonBasis, saved.QuoteWeightPrice,
            saved.QuoteWeightLeadTime, saved.QuoteWeightPaymentTerm, saved.QuoteWeightRating, saved.ApprovalReminderHours));

        // Un apelant vechi, care nu trimite setarile A2, nu le schimba.
        await Send(Edit(saved, s => s with { BlindReceipt = true }), companyId: company);
        var kept = await Send(new GetPurchaseSettings(), companyId: company);
        Assert.Equal(((short)14, (byte)60, (short)48), (kept.NeedReviewDays, kept.QuoteWeightPrice, kept.ApprovalReminderHours));

        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(Edit(kept, s => s with { QuoteWeightPrice = 50, QuoteWeightLeadTime = 20,
            QuoteWeightPaymentTerm = 10, QuoteWeightRating = 10 }), companyId: company))).Code);
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(Edit(kept, s => s with { QuoteWeightPrice = 100 }), companyId: company))).Code);
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(Edit(kept, s => s with { NeedReviewDays = 0 }), companyId: company))).Code);

        // Procedura refuza singura ponderile care nu insumeaza 100 (53008), fara validatorul aplicatiei.
        var weights = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Query<int>("""
            EXEC purch.usp_PurchaseSettings_Save @CompanyId = @company, @AllowInvoiceWithReceipt = 1, @ReceiptTolerancePct = 0, @UnderDeliveryAutoClosePct = 0,
                @RequiresOrder = 1, @BlindReceipt = 0, @ReceiptDateRule = 1, @PriceVarianceTolerancePct = 0, @PriceVarianceToleranceAmount = 0,
                @QtyVarianceTolerancePct = 0, @EInvoiceAutoMatch = 1, @EInvoiceAutoLearn = 1, @EInvoiceAutoDraft = 0, @RowVersion = @rowVersion, @UserId = 1,
                @QuoteWeightPrice = 90, @QuoteWeightLeadTime = 0, @QuoteWeightPaymentTerm = 0, @QuoteWeightRating = 0, @OrderReapprovalTolerancePct = 0;
            """, new { company, rowVersion = kept.RowVersion }));
        Assert.Equal(53008, weights.Number);
    }

    [Fact]
    [Trait("Criteriu", "R222")]
    public async Task Settings_are_saved_with_optimistic_concurrency_limits_and_permission()
    {
        var company = await NewCompany();
        var first = await Send(new GetPurchaseSettings(), companyId: company);
        var saved = await Send(Edit(first, s => s with { RequiresOrder = RequiresOrderPolicy.Block, RequiresOrderAboveAmount = 2500m, BlindReceipt = true,
            ReceiptTolerancePct = 2m, EInvoiceAutoDraft = true }), companyId: company);

        var current = await Send(new GetPurchaseSettings(), companyId: company);
        Assert.Equal((RequiresOrderPolicy.Block, 2500m, true, 2m, true), (current.RequiresOrder, current.RequiresOrderAboveAmount, current.BlindReceipt,
            current.ReceiptTolerancePct, current.EInvoiceAutoDraft));
        Assert.Equal(saved.RowVersion, current.RowVersion);

        // Versiunea veche (a primului ecran) e refuzata: altcineva a salvat intre timp.
        var stale = await Refused(() => Send(Edit(first, s => s with { RequiresOrder = RequiresOrderPolicy.No }), companyId: company));
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", stale.Code);

        var tooHigh = await Refused(() => Send(Edit(current, s => s with { ReceiptTolerancePct = 101m }), companyId: company));
        Assert.Equal(CoreErrorCodes.Validation, tooHigh.Code);
        Assert.Equal(2m, (await Send(new GetPurchaseSettings(), companyId: company)).ReceiptTolerancePct);

        // Gestiunea implicita a receptiei: a firmei si activa; a altei firme sau inactiva e refuzata.
        Assert.Equal("PURCH_SETTINGS_WAREHOUSE_INVALID", (await Refused(() => Send(Edit(current, s => s with {
            DefaultReceiptWarehouseId = FakeWarehouseLookup.Add(Database.CompanyId) }), companyId: company))).Code);
        Assert.Equal("PURCH_SETTINGS_WAREHOUSE_INVALID", (await Refused(() => Send(Edit(current, s => s with {
            DefaultReceiptWarehouseId = FakeWarehouseLookup.Add(company, isActive: false) }), companyId: company))).Code);
        var own = FakeWarehouseLookup.Add(company);
        await Send(Edit(current, s => s with { DefaultReceiptWarehouseId = own }), companyId: company);
        current = await Send(new GetPurchaseSettings(), companyId: company);
        Assert.Equal(own, current.DefaultReceiptWarehouseId);

        // Procedura refuza si singura valorile lipsa sau in afara intervalului (53008), chiar fara validatorul aplicatiei.
        var missingValue = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Query<int>("""
            EXEC purch.usp_PurchaseSettings_Save @CompanyId = @company, @AllowInvoiceWithReceipt = 1, @ReceiptTolerancePct = NULL, @UnderDeliveryAutoClosePct = 0,
                @RequiresOrder = 1, @BlindReceipt = 0, @ReceiptDateRule = 1, @PriceVarianceTolerancePct = 0, @PriceVarianceToleranceAmount = 0,
                @QtyVarianceTolerancePct = 0, @EInvoiceAutoMatch = 1, @EInvoiceAutoLearn = 1, @EInvoiceAutoDraft = 0, @RowVersion = @rowVersion, @UserId = 1;
            """, new { company, rowVersion = current.RowVersion }));
        Assert.Equal(53008, missingValue.Number);
        var error = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Query<int>("""
            EXEC purch.usp_PurchaseSettings_Save @CompanyId = @company, @AllowInvoiceWithReceipt = 1, @ReceiptTolerancePct = 0, @UnderDeliveryAutoClosePct = 0,
                @RequiresOrder = 1, @BlindReceipt = 0, @ReceiptDateRule = 1, @PriceVarianceTolerancePct = 0, @PriceVarianceToleranceAmount = -1,
                @QtyVarianceTolerancePct = 0, @EInvoiceAutoMatch = 1, @EInvoiceAutoLearn = 1, @EInvoiceAutoDraft = 0, @RowVersion = @rowVersion, @UserId = 1;
            """, new { company, rowVersion = current.RowVersion }));
        Assert.Equal(53008, error.Number);
        // R222: mesajul fix cu „%” ajunge intreg la utilizator (nedublat in THROW, ar fi fost gol).
        var shelfLife = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Query<int>("""
            EXEC purch.usp_ReceiptSettings_Save @CompanyId = @company, @BlindReceipt = 0, @BlindRecountAllowed = 0, @ReceiptCommitteeMode = 0,
                @ReceiptMinShelfLifePct = 101, @RowVersion = @rowVersion, @UserId = 1;
            """, new { company, rowVersion = current.RowVersion }));
        Assert.Equal((53008, "Setările recepției nu sunt valide: modul comisiei 0, 1 sau 2, termenul minim între 0 și 100%, pragul nenegativ."),
            (shelfLife.Number, shelfLife.Message));

        Permissions.Remove(PurchasingPermissions.SettingsManage);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(Edit(current), companyId: company))).Code);
        Assert.Equal(2m, (await Send(new GetPurchaseSettings(), companyId: company)).ReceiptTolerancePct);   // citirea ramane liberă pentru utilizatorii autentificați
    }

    [Fact]
    [Trait("Criteriu", "02.04-A7-A3")]
    public async Task The_performance_settings_and_the_evaluation_criteria_are_edited_with_checked_weights_and_criteria_deactivated_not_deleted()
    {
        var company = await NewCompany();
        var current = await Send(new GetPerformanceSettings(), companyId: company);
        Assert.Equal(((byte)40, (byte)30, (byte)15, (byte)10, (byte)5, 85m, 70m), (current.ScoreWeightDelivery, current.ScoreWeightQuality, current.ScoreWeightPrice,
            current.ScoreWeightInvoicing, current.ScoreWeightResponsiveness, current.ClassAMin, current.ClassBMin));
        SavePerformanceSettings Edit(PerformanceSettingsDto s, byte delivery, byte quality, decimal classB) => new(s.OtdEarlyDays, 1, s.CompleteTolerancePct, delivery, quality,
            s.ScoreWeightPrice, s.ScoreWeightInvoicing, s.ScoreWeightResponsiveness, s.ClassAMin, classB, 3, s.LeadTimeProposalDays, s.EvaluationFrequencyMonths,
            s.EvaluationMinSpendRon, s.AutoWeightPct, 1, s.SingleSourceSharePct, s.RowVersion);

        // Ponderile care nu dau 100 și clasa B peste A sunt refuzate de validator și, direct, de procedură (53803).
        var weights = await Assert.ThrowsAsync<ErpValidationException>(() => Send(Edit(current, 50, 30, 70m), companyId: company));
        Assert.Contains("scoreWeightDelivery", weights.Errors.Keys);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(Edit(current, 45, 25, 90m), companyId: company));
        var direct = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Query<int>("""
            EXEC purch.usp_PerformanceSettings_Save @CompanyId = @company, @OtdEarlyDays = 2, @OtdLateDays = 0, @CompleteTolerancePct = 2, @ScoreWeightDelivery = 50,
                @ScoreWeightQuality = 30, @ScoreWeightPrice = 15, @ScoreWeightInvoicing = 10, @ScoreWeightResponsiveness = 5, @ClassAMin = 85, @ClassBMin = 70,
                @MinDeliveriesForScore = 5, @LeadTimeProposalDays = 1, @EvaluationFrequencyMonths = 12, @EvaluationMinSpendRon = 10000, @AutoWeightPct = 80,
                @BuyerDataScope = 0, @SingleSourceSharePct = 80, @RowVersion = @rowVersion, @UserId = 1;
            """, new { company, rowVersion = current.RowVersion }));
        Assert.Equal(53803, direct.Number);

        // Salvarea valabilă intră în scor (usp_SupplierPerformance_Settings); versiunea veche e refuzată (53014).
        await Send(Edit(current, 45, 25, 65m), companyId: company);
        var saved = await Send(new GetPerformanceSettings(), companyId: company);
        Assert.Equal(((byte)45, (byte)25, 65m, (short)3, (byte)1, (byte)1), (saved.ScoreWeightDelivery, saved.ScoreWeightQuality, saved.ClassBMin, saved.MinDeliveriesForScore,
            saved.BuyerDataScope, saved.OtdLateDays));
        Assert.Equal(65m, await Query<decimal>("SELECT ClassBMin FROM purch.PurchaseSettings WHERE CompanyId = @company", new { company }));
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", (await Refused(() => Send(Edit(current, 40, 30, 70m), companyId: company))).Code);

        // Criteriile: cele cinci livrate apar la prima deschidere; se adaugă unul, se redenumește altul, iar cel lipsă din listă se dezactivează, nu se șterge.
        var criteria = await Send(new GetEvaluationCriteria(), companyId: company);
        Assert.Equal(["CERTIFICATES", "COMMUNICATION", "COMMERCIAL", "FLEXIBILITY", "COMPLIANCE_DOCS"], criteria.Select(c => c.Code));
        var kept = criteria.Where(c => c.Code != "FLEXIBILITY").Select(c => c.Code == "COMMERCIAL" ? c with { Name = "Prețuri și termene de plată" } : c).ToList();
        var active = await Send(new SaveEvaluationCriteria([.. kept, new EvaluationCriterionDefDto(null, "esg", "Sustenabilitate", false, false, 6, true)]), companyId: company);
        Assert.Equal(5, active);
        var after = await Send(new GetEvaluationCriteria(), companyId: company);
        Assert.Equal(6, after.Count);
        Assert.False(after.Single(c => c.Code == "FLEXIBILITY").IsActive);
        Assert.Equal(("Prețuri și termene de plată", false), (after.Single(c => c.Code == "COMMERCIAL").Name, after.Single(c => c.Code == "ESG").IsRequired));

        // Un cod deja folosit (chiar de un criteriu inactiv) e refuzat (53811); validatorul cere cel puțin un criteriu activ.
        Assert.Equal("PURCH_EVALUATION_CRITERION_DUPLICATE", (await Refused(() => Send(new SaveEvaluationCriteria([.. after.Where(c => c.IsActive),
            new EvaluationCriterionDefDto(null, "FLEXIBILITY", "Altă flexibilitate", true, false, 7, true)]), companyId: company))).Code);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveEvaluationCriteria([.. after.Select(c => c with { IsActive = false })]), companyId: company));

        // Fără dreptul de setări, citirea merge, salvarea nu.
        Permissions.Remove(PurchasingPermissions.PerformanceSettings);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(new SaveEvaluationCriteria(after), companyId: company))).Code);
        Assert.Equal(6, (await Send(new GetEvaluationCriteria(), companyId: company)).Count);
        Permissions.Add(PurchasingPermissions.PerformanceSettings);
    }

    [Fact]
    public async Task The_settings_provider_reads_defaults_without_writing_for_a_company_that_was_not_activated()
    {
        var company = await NewCompany();
        await InTransaction(async services =>
        {
            var settings = await services.GetRequiredService<IPurchaseSettingsProvider>().GetAsync(company, Ct);
            Assert.Equal(RequiresOrderPolicy.Warn, settings.RequiresOrder);
        }, company);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.PurchaseSettings WHERE CompanyId = @company", new { company }));
    }

    [Fact]
    public async Task A_buyer_is_assigned_to_a_supplier_or_a_group_with_one_primary_each_and_the_role_of_the_company()
    {
        var onSupplier = await Send(new SaveBuyerAssignment(null, Database.BuyerId, Database.SupplierId, null, true, Database.ChiefBuyerId,
            new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 15), null));
        var onGroup = await Send(new SaveBuyerAssignment(null, Database.ChiefBuyerId, null, Database.ItemGroupId, true, null, null, null, null));

        var supplierRows = await Send(new GetBuyerAssignments(PartnerId: Database.SupplierId));
        var row = Assert.Single(supplierRows);
        Assert.Equal((onSupplier.Id, "Laura Vasile", "Dan Toma", new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 15), true),
            (row.Id, row.UserName, row.SubstituteUserName, row.ValidFrom, row.ValidTo, row.IsPrimary));
        Assert.Equal(["Băuturi"], (await Send(new GetBuyerAssignments(ItemGroupId: Database.ItemGroupId))).Select(r => r.ItemGroupName));

        // Cel de-al doilea responsabil principal pe acelasi furnizor e refuzat; ca secundar e acceptat.
        var duplicate = new SaveBuyerAssignment(null, Database.ChiefBuyerId, Database.SupplierId, null, true, null, null, null, null);
        Assert.Equal("PURCH_BUYER_PRIMARY_DUPLICATE", (await Refused(() => Send(duplicate))).Code);
        var secondary = await Send(duplicate with { IsPrimary = false });
        Assert.Equal(2, (await Send(new GetBuyerAssignments(PartnerId: Database.SupplierId))).Count);

        // Modificarea cere versiunea vazuta; cea veche e refuzata.
        var updated = await Send(new SaveBuyerAssignment(onSupplier.Id, Database.BuyerId, Database.SupplierId, null, true, null, null, null, onSupplier.RowVersion));
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", (await Refused(() => Send(new SaveBuyerAssignment(onSupplier.Id, Database.BuyerId, Database.SupplierId, null,
            true, null, null, null, onSupplier.RowVersion)))).Code);
        Assert.NotEqual(onSupplier.RowVersion, updated.RowVersion);

        // Utilizatorul fara rolul Achizitor sau Sef achizitii in firma, furnizorul fara rol de furnizor, tinta dubla si perioada inversata.
        Assert.Equal("PURCH_BUYER_ASSIGNMENT_INVALID", (await Refused(() => Send(new SaveBuyerAssignment(null, Database.AdminId, Database.SupplierId, null, false,
            null, null, null, null)))).Code);
        Assert.Equal("PURCH_BUYER_ASSIGNMENT_INVALID", (await Refused(() => Send(new SaveBuyerAssignment(null, Database.BuyerId, Database.SupplierId, null, false,
            null, null, null, null), companyId: Database.OtherCompanyId))).Code);
        Assert.Equal("PURCH_BUYER_ASSIGNMENT_INVALID", (await Refused(() => Send(new SaveBuyerAssignment(null, Database.BuyerId, Database.SupplierId, null, false,
            Database.AdminId, null, null, null)))).Code);   // inlocuitorul fara rolul de achizitor
        Assert.Equal("PURCH_PARTNER_NOT_SUPPLIER", (await Refused(() => Send(new SaveBuyerAssignment(null, Database.BuyerId, Database.CustomerId, null, false,
            null, null, null, null)))).Code);
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(new SaveBuyerAssignment(null, Database.BuyerId, Database.SupplierId, Database.ItemGroupId,
            false, null, null, null, null)))).Code);
        Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(new SaveBuyerAssignment(null, Database.BuyerId, Database.SupplierId, null, false, null,
            new DateOnly(2026, 9, 1), new DateOnly(2026, 8, 1), null)))).Code);

        // Alocarile unei firme nu se vad in alta, iar stergerea cere dreptul.
        Assert.Empty(await Send(new GetBuyerAssignments(), companyId: Database.OtherCompanyId));
        Assert.Equal("PURCH_BUYER_ASSIGNMENT_NOT_FOUND", (await Refused(() => Send(new DeleteBuyerAssignment(secondary.Id), companyId: Database.OtherCompanyId))).Code);
        Permissions.Remove(PurchasingPermissions.BuyerManage);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(new DeleteBuyerAssignment(secondary.Id)))).Code);
        Permissions.Add(PurchasingPermissions.BuyerManage);
        Assert.True(await Send(new DeleteBuyerAssignment(secondary.Id)));
        Assert.Equal(onGroup.Id, (await Send(new GetBuyerAssignments(ItemGroupId: Database.ItemGroupId))).Single().Id);
    }
}
