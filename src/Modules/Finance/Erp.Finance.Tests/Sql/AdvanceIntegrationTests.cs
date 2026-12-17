using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Treasury;
using Erp.Purchasing.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Avansurile spre decontare si deconturile pe SQL Server real (02.02, F1 3.5, 3.7, 4.4; criteriile F1-A11, F1-A12): avansul nou pentru
/// un angajat cu avans depasit doar cu confirmare auditata, plata avansului care il acorda, decontul cu diurna, separarea sarcinilor si
/// dispozitia de incasare a diferentei care inchide avansul.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AdvanceIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 11);

    public AdvanceIntegrationTests(FinanceDatabase database) : base(database)
    {
        Permissions.UnionWith([FinancePermissions.CashView, FinancePermissions.CashCreate, FinancePermissions.CashValidate, FinancePermissions.AdvanceManage,
            FinancePermissions.ExpenseReportCreate, FinancePermissions.ExpenseReportApprove, FinancePermissions.ExpenseReportValidate]);
    }

    /// <summary>Facturile de furnizor ale firmei de test (contractul Achizitiilor, care nu sunt instalate aici).</summary>
    private readonly HashSet<long> companyInvoices = [];

    private bool withoutPurchasing;

    protected override void Configure(IServiceCollection services)
    {
        if (!withoutPurchasing)
        {
            services.AddSingleton<ISupplierInvoiceDirectory>(new Invoices(Database.CompanyId, companyInvoices));
        }
    }

    private sealed class Invoices(int owner, HashSet<long> ids) : ISupplierInvoiceDirectory
    {
        public Task<bool> ExistsAsync(int companyId, long supplierInvoiceId, CancellationToken ct) =>
            Task.FromResult(companyId == owner && ids.Contains(supplierInvoiceId));
    }

    private async Task<int> CashWithMoney()
    {
        var account = (await Send(new SaveTreasuryAccount(null, TreasuryAccountKind.Cash, Unique("CASA-"), "Casa avansuri", Database.HeadOfficeId, "RON", null,
            null, Database.CashierId, null, null, null, null, CashCloseMode.OnDemand, null, true,
            [new TreasuryCashierInput(Database.CashierId, true, null, null)], null))).Id;
        var type = await Query<int>("SELECT Id FROM fin.TreasuryOperationType WHERE Code = N'INC-DIVERSE'");
        var draft = await Send(new SaveCashDocument(null, account, CashDocumentKind.CashIn, new DateOnly(2026, 11, 2), null, null, null, null, null, null,
            [new CashLineInput(type, "10000", null, null, null, null, null, "7588")], null), Database.CashierId);
        await Send(new ValidateCashDocument(draft.Id, draft.RowVersion), Database.CashierId);
        return account;
    }

    private async Task<int> NewEmployee(string name)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, IsActive, CreatedBy) VALUES (@CompanyId, @No, @Name, N'Test', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, No = Unique("M"), Name = name });
    }

    private async Task<CashValidatedDto> ValidateDraft(int cashDocumentId)
    {
        var rowVersion = await Query<byte[]>("SELECT RowVersion FROM fin.CashDocument WHERE Id = @Id", new { Id = cashDocumentId });
        return await Send(new ValidateCashDocument(cashDocumentId, rowVersion), Database.CashierId);
    }

    private static int invoiceSequence = (int)(DateTime.UtcNow.Ticks % 1_000_000_000);

    private Task<byte> AdvanceStatus(int id) => Query<byte>("SELECT Status FROM fin.CashAdvance WHERE Id = @Id", new { Id = id });

    [Fact]
    [Trait("Criteriu", "02.02-F1-A11")]
    public async Task A_new_advance_for_an_employee_with_an_overdue_one_needs_a_confirmation_that_is_audited()
    {
        var cash = await CashWithMoney();
        var employee = await NewEmployee("Mihai");
        var first = await Send(new CreateCashAdvance(employee, AdvancePurpose.CurrentExpenses, "300", cash, Day, null, null, "Rechizite"));
        Assert.Equal(new DateOnly(2026, 11, 16), first.SettlementDueDate);
        Assert.Equal((byte)0, await AdvanceStatus(first.CashAdvanceId));

        // Validarea dispozitiei de plata acorda avansul si publica AvansDecontareAcordat.
        await ValidateDraft(first.CashDocumentId);
        Assert.Equal((byte)1, await AdvanceStatus(first.CashAdvanceId));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%AvansDecontareAcordat' AND Payload LIKE @Pattern",
            new { Pattern = $"%\"cashAdvanceId\":{first.CashAdvanceId},%" }));

        // Termenul trece (16.11 < azi): jobul il marcheaza Depasit.
        Assert.True(await new Infrastructure.Treasury.CashAdvanceOverdue(new Infrastructure.Treasury.FinanceConnection(Database.ConnectionString),
            TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<Infrastructure.Treasury.CashAdvanceOverdue>.Instance).RunAsync(Ct) >= 1);
        Assert.Equal((byte)4, await AdvanceStatus(first.CashAdvanceId));

        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new CreateCashAdvance(employee, AdvancePurpose.CurrentExpenses, "100", cash, Day,
            null, null, null)));
        Assert.Equal("FIN_ADVANCE_OVERDUE_UNCONFIRMED", refused.Code);

        var second = await Send(new CreateCashAdvance(employee, AdvancePurpose.CurrentExpenses, "100", cash, Day, null, null, null, ConfirmOverdue: true));
        Assert.True(await Query<bool>("SELECT OverdueConfirmed FROM fin.CashAdvance WHERE Id = @Id", new { Id = second.CashAdvanceId }));
        Assert.Equal("true", await Query<string>("""
            SELECT TOP (1) JSON_VALUE(Changes, '$.overdueConfirmed') FROM core.AuditEntry WHERE Action = N'Fin.Advance.Create' AND EntityId = @Id
            """, new { Id = second.CashAdvanceId }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.5")]
    public async Task The_settlement_term_of_an_advance_follows_the_company_setting_and_stays_between_1_and_30_working_days()
    {
        Permissions.UnionWith([FinancePermissions.TreasuryConfigure, FinancePermissions.BankView]);
        var current = await Send(new GetFinanceSettings());
        Assert.Equal(3, current.AdvanceSettlementWorkingDays);
        foreach (var invalid in new[] { 0, 31 })
        {
            var refused = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveFinanceSettings(current.RequireApproval, current.AutoValidateLevel, current.CardFeeTolerancePercent,
                current.CardSettlementDays, current.RequireSpvInvoice, current.WriteOffMaxAmountRon, invalid)));
            Assert.Contains("advanceSettlementWorkingDays", refused.Errors.Keys);
        }

        try
        {
            var saved = await Send(new SaveFinanceSettings(current.RequireApproval, current.AutoValidateLevel, current.CardFeeTolerancePercent, current.CardSettlementDays,
                current.RequireSpvInvoice, current.WriteOffMaxAmountRon, 5));
            Assert.Equal(5, saved.AdvanceSettlementWorkingDays);
            var cash = await CashWithMoney();
            var employee = await NewEmployee("Radu");
            // Miercuri 11.11 + 5 zile lucratoare = miercuri 18.11 (nu 16.11, ca la 3 zile).
            var advance = await Send(new CreateCashAdvance(employee, AdvancePurpose.CurrentExpenses, "200", cash, Day, null, null, "Cheltuieli"));
            Assert.Equal(new DateOnly(2026, 11, 18), advance.SettlementDueDate);
        }
        finally
        {
            await Send(new SaveFinanceSettings(current.RequireApproval, current.AutoValidateLevel, current.CardFeeTolerancePercent, current.CardSettlementDays,
                current.RequireSpvInvoice, current.WriteOffMaxAmountRon, 3));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.4")]
    public async Task With_the_separation_of_duties_off_the_author_of_an_expense_report_can_approve_it()
    {
        Permissions.UnionWith([FinancePermissions.TreasuryConfigure, FinancePermissions.BankView]);
        var current = await Send(new GetFinanceSettings());
        Assert.True(current.SeparateExpenseReportDuties);
        var employee = await NewEmployee("Vlad");
        var cazare = await Query<int>("SELECT Id FROM fin.ExpenseType WHERE Code = N'CAZARE'");
        SaveExpenseReport NewReport() => new(null, employee, null, new DateOnly(2026, 11, 13), "Cazare",
            [new ExpenseReportLineInput(cazare, JustificationKind.Receipt, "BF 0777", new DateOnly(2026, 11, 12), null, null, "119", "19", null, null, null, null)], null);
        Task<FinanceSettingsDto> Save(bool separate) => Send(new SaveFinanceSettings(current.RequireApproval, current.AutoValidateLevel, current.CardFeeTolerancePercent,
            current.CardSettlementDays, current.RequireSpvInvoice, current.WriteOffMaxAmountRon, current.AdvanceSettlementWorkingDays, separate));

        try
        {
            Assert.False((await Save(false)).SeparateExpenseReportDuties);
            var saved = await Send(NewReport(), Database.AccountantId);
            var submitted = await Send(new SubmitExpenseReport(saved.Id, (await Send(new GetExpenseReport(saved.Id))).RowVersion), Database.AccountantId);
            var approved = await Send(new ApproveExpenseReport(saved.Id, submitted.RowVersion), Database.AccountantId);
            Assert.NotEmpty(approved.RowVersion);

            // Pornita la loc, aceeasi aprobare a propriului decont e refuzata.
            Assert.True((await Save(true)).SeparateExpenseReportDuties);
            var other = await Send(NewReport(), Database.AccountantId);
            var otherSubmitted = await Send(new SubmitExpenseReport(other.Id, (await Send(new GetExpenseReport(other.Id))).RowVersion), Database.AccountantId);
            var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new ApproveExpenseReport(other.Id, otherSubmitted.RowVersion), Database.AccountantId));
            Assert.Equal("FIN_EXPENSE_REPORT_SELF_APPROVAL", refused.Code);
        }
        finally
        {
            await Save(true);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-A12")]
    public async Task An_expense_report_below_the_advance_generates_the_refund_whose_validation_closes_the_advance()
    {
        var cash = await CashWithMoney();
        var employee = await NewEmployee("Ana");
        var advance = await Send(new CreateCashAdvance(employee, AdvancePurpose.DomesticTrip, "1500", cash, Day, new DateOnly(2026, 11, 11),
            new DateOnly(2026, 11, 13), "Deplasare Cluj"));
        Assert.Equal(new DateOnly(2026, 11, 18), advance.SettlementDueDate);
        await ValidateDraft(advance.CashDocumentId);

        var types = await Query<(int Cazare, int Diurna)>("""
            SELECT (SELECT Id FROM fin.ExpenseType WHERE Code = N'CAZARE'), (SELECT Id FROM fin.ExpenseType WHERE Code = N'DIURNA-INT')
            """);
        // Cazare 1.190 lei + diurna 3 zile × 50 = 150 lei: total 1.340, diferenta -160 (angajatul restituie).
        var saved = await Send(new SaveExpenseReport(null, employee, advance.CashAdvanceId, new DateOnly(2026, 11, 13), "Deplasare Cluj",
        [
            new ExpenseReportLineInput(types.Cazare, JustificationKind.Receipt, "BF 0231", new DateOnly(2026, 11, 12), null, null, "1190", "190", null, null, null, null),
            new ExpenseReportLineInput(types.Diurna, JustificationKind.PerDiem, null, null, null, null, null, null, null, null, "3", null),
        ], null), Database.AccountantId);
        // Lista ecranului Deconturi de cheltuieli (o data minima trimisa procedurii o oprea cu eroare 500).
        Assert.Contains((await Send(new GetExpenseReports(), Database.AccountantId)).Reports, r => r.Id == saved.Id);
        var report = await Send(new GetExpenseReport(saved.Id));
        Assert.Equal(("1340.00", "-160.00"), (report.TotalJustified, report.Difference));
        var perDiem = report.Lines.Single(l => l.IsPerDiem);
        Assert.Equal(("150.00", "150.00", "0.00"), (perDiem.Amount, perDiem.NonTaxableAmount, perDiem.TaxableAmount));

        var submitted = await Send(new SubmitExpenseReport(saved.Id, report.RowVersion), Database.AccountantId);
        // Cine a intocmit decontul nu il aproba (separarea sarcinilor).
        var self = await Assert.ThrowsAsync<ErpException>(() => Send(new ApproveExpenseReport(saved.Id, submitted.RowVersion), Database.AccountantId));
        Assert.Equal("FIN_EXPENSE_REPORT_SELF_APPROVAL", self.Code);
        var approved = await Send(new ApproveExpenseReport(saved.Id, submitted.RowVersion), Database.CashierId);

        // RAMAS 2.2: bonul scanat se ataseaza decontului inainte de validare si se descarca de pe el; tipul fisierului e verificat.
        var receipt = "%PDF-1.4 bon fiscal scanat"u8.ToArray();
        var receiptId = await Send(new AttachExpenseReportReceipt(saved.Id, "bon 12.pdf", receipt), Database.AccountantId);
        var listed = Assert.Single(await Send(new GetExpenseReportReceipts(saved.Id)));
        Assert.Equal((receiptId, "bon 12.pdf", "application/pdf"), (listed.Id, listed.FileName, listed.ContentType));
        Assert.Equal(receipt, (await Send(new DownloadExpenseReportReceipt(saved.Id, receiptId))).Content);
        Assert.Equal("CORE_ATTACHMENT_NOT_FOUND", (await Assert.ThrowsAsync<ErpException>(() => Send(new DownloadExpenseReportReceipt(saved.Id + 1000, receiptId)))).Code);
        Assert.Equal("CORE_ATTACHMENT_INVALID", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new AttachExpenseReportReceipt(saved.Id, "bon.png", receipt), Database.AccountantId))).Code);

        var noCash = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new ValidateExpenseReport(saved.Id, approved.RowVersion, null)));
        Assert.Contains("settlementTreasuryAccountId", noCash.Errors.Keys);
        var validated = await Send(new ValidateExpenseReport(saved.Id, approved.RowVersion, cash));
        Assert.Equal("-160.00", validated.Difference);
        Assert.Equal("FIN_EXPENSE_REPORT_LOCKED", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new AttachExpenseReportReceipt(saved.Id, "bon 13.pdf", receipt), Database.AccountantId))).Code);
        Assert.Equal((byte)2, await AdvanceStatus(advance.CashAdvanceId));

        var refund = await Send(new GetCashDocument(validated.SettlementCashDocumentId!.Value), Database.CashierId);
        Assert.Equal((CashDocumentKind.CashIn, "160.00", "INC-RESTITUIRE-AVANS", employee), (refund.Kind, refund.TotalAmount, refund.Lines[0].OperationTypeCode,
            refund.EmployeeId));
        await ValidateDraft(refund.Id);
        Assert.Equal((byte)3, await AdvanceStatus(advance.CashAdvanceId));
        Assert.Equal(0m, await Query<decimal>("SELECT Balance FROM fin.CashAdvance WHERE Id = @Id", new { Id = advance.CashAdvanceId }));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%DecontCheltuieliValidat' AND Payload LIKE @Pattern",
            new { Pattern = $"%\"expenseReportId\":{saved.Id},%" }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.7")]
    public async Task The_line_details_come_back_with_the_names_of_the_dimensions_and_go_to_the_validated_event()
    {
        async Task<(int Id, string Text)> Dimension(string type, string name, int companyId)
        {
            var code = $"D{Guid.NewGuid():N}"[..10].ToUpperInvariant();
            return (await Query<int>("""
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@companyId, @type, @code, @name, 1, 1);
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """, new { companyId, type, code, name }), $"{code} · {name}");
        }

        var cash = await CashWithMoney();
        var (center, project) = (await Dimension("COST_CENTER", "Sediu", Database.CompanyId), await Dimension("PROJECT", "Extindere", Database.CompanyId));
        var foreign = await Dimension("COST_CENTER", "Alta firma", Database.OtherCompanyId);
        // Listele ecranului: centrele de cost si proiectele active ale firmei curente.
        var dimensions = (await Send(new GetExpenseReports(), Database.AccountantId)).Lookups.Dimensions;
        Assert.Contains(dimensions, d => d.Id == center.Id && d.DimensionType == "COST_CENTER");
        Assert.Contains(dimensions, d => d.Id == project.Id && d.DimensionType == "PROJECT");
        Assert.DoesNotContain(dimensions, d => d.Id == foreign.Id);

        var type = await Query<int>("SELECT Id FROM fin.ExpenseType WHERE Code = N'CAZARE'");
        var saved = await Send(new SaveExpenseReport(null, await NewEmployee("Mara"), null, Day, null,
            [new ExpenseReportLineInput(type, JustificationKind.Receipt, "BF 7", Day.AddDays(-1), "RO123", null, "119", "19", center.Id, project.Id, null, "Cazare Cluj")],
            null), Database.AccountantId);
        // O dimensiune devenita inactiva lipseste din liste, dar linia ii pastreaza numele.
        await Query<int>("UPDATE core.DimensionValue SET IsActive = 0 WHERE Id = @Id; SELECT @@ROWCOUNT", new { project.Id });
        Assert.DoesNotContain((await Send(new GetExpenseReports(), Database.AccountantId)).Lookups.Dimensions, d => d.Id == project.Id);
        var report = await Send(new GetExpenseReport(saved.Id));
        var line = Assert.Single(report.Lines);
        Assert.Equal((Day.AddDays(-1), "RO123", center.Id, project.Id, "Cazare Cluj"), (line.DocumentDate!.Value, line.SupplierFiscalCode, line.CostCenterId, line.ProjectId, line.Note));
        Assert.Equal((center.Text, project.Text), (line.CostCenterName, line.ProjectName));

        var submitted = await Send(new SubmitExpenseReport(saved.Id, report.RowVersion), Database.AccountantId);
        var approved = await Send(new ApproveExpenseReport(saved.Id, submitted.RowVersion), Database.CashierId);
        await Send(new ValidateExpenseReport(saved.Id, approved.RowVersion, cash));
        var payload = await Query<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%DecontCheltuieliValidat' AND Payload LIKE @Pattern",
            new { Pattern = $"%\"expenseReportId\":{saved.Id},%" });
        Assert.Contains($"\"costCenterId\":{center.Id}", payload, StringComparison.Ordinal);
        Assert.Contains($"\"projectId\":{project.Id}", payload, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-3.2")]
    public async Task The_supplier_invoice_paid_by_the_employee_is_settled_by_an_employee_payment_when_the_expense_report_is_validated()
    {
        var cash = await CashWithMoney();
        var employee = await NewEmployee("Dan");
        var advance = await Send(new CreateCashAdvance(employee, AdvancePurpose.DomesticTrip, "1000", cash, Day, new DateOnly(2026, 11, 11),
            new DateOnly(2026, 11, 12), "Achizitie"));
        await ValidateDraft(advance.CashDocumentId);

        // Factura de furnizor (Achizitii) de 600 lei, platita de angajat din avans; bonul de 300 lei nu are partida.
        var invoiceId = Interlocked.Increment(ref invoiceSequence);
        companyInvoices.Add(invoiceId);
        var invoiceItem = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(invoiceId,
            Database.LegalPartnerId, $"FF-{invoiceId}", Day, Day, "RON", 1m, 600m, 600m, 0, 0, false, false, null, false, [new InvoiceDueDate(Day.AddDays(30), 600m)],
            null, null, EInvoiceStatus.ReceivedFromSpv, null), Ct));
        var types = await Query<(int Materiale, int Cazare)>("""
            SELECT (SELECT TOP (1) Id FROM fin.ExpenseType WHERE IsPerDiem = 0 AND Code <> N'CAZARE' ORDER BY Id), (SELECT Id FROM fin.ExpenseType WHERE Code = N'CAZARE')
            """);
        var saved = await Send(new SaveExpenseReport(null, employee, advance.CashAdvanceId, new DateOnly(2026, 11, 12), "Achizitie",
        [
            new ExpenseReportLineInput(types.Materiale, JustificationKind.CompanyInvoice, $"FF-{invoiceId}", Day, null, invoiceId, "600", "0", null, null, null, null),
            new ExpenseReportLineInput(types.Cazare, JustificationKind.Receipt, "BF 1", Day, null, null, "300", "0", null, null, null, null),
        ], null), Database.AccountantId);
        var report = await Send(new GetExpenseReport(saved.Id));
        var submitted = await Send(new SubmitExpenseReport(saved.Id, report.RowVersion), Database.AccountantId);
        var approved = await Send(new ApproveExpenseReport(saved.Id, submitted.RowVersion), Database.CashierId);
        await Send(new ValidateExpenseReport(saved.Id, approved.RowVersion, cash));

        // Partida de tip 10 (plata prin angajat) pe furnizor, alocata integral pe factura, care se inchide.
        Assert.Equal(0m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @Id", new { Id = invoiceItem }));
        var payment = await Query<(byte Kind, int PartnerId, decimal Amount, decimal OpenAmount)>("""
            SELECT Kind, PartnerId, ABS(Amount), OpenAmount FROM fin.OpenItem
            WHERE SourceDocumentType = N'Finance.ExpenseReport' AND SourceDocumentId = @Id AND Role = 2
            """, new { Id = saved.Id });
        Assert.Equal(((byte)10, Database.LegalPartnerId, 600m, 0m), payment);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.7")]
    public async Task An_expense_report_with_an_invoice_that_is_not_validated_or_has_nothing_left_to_pay_is_not_validated()
    {
        var cash = await CashWithMoney();
        var employee = await NewEmployee("Lia");
        var type = await Query<int>("SELECT Id FROM fin.ExpenseType WHERE Code = N'CAZARE'");
        var invoiceId = Interlocked.Increment(ref invoiceSequence);
        companyInvoices.Add(invoiceId);
        async Task<(int Id, byte[] Version)> Approved(params string[] amounts)
        {
            var saved = await Send(new SaveExpenseReport(null, employee, null, Day, null,
                [.. amounts.Select(a => new ExpenseReportLineInput(type, JustificationKind.CompanyInvoice, $"FF-{invoiceId}", Day, null, invoiceId, a, "0",
                    null, null, null, null))], null), Database.AccountantId);
            var submitted = await Send(new SubmitExpenseReport(saved.Id, (await Send(new GetExpenseReport(saved.Id))).RowVersion), Database.AccountantId);
            return (saved.Id, (await Send(new ApproveExpenseReport(saved.Id, submitted.RowVersion), Database.CashierId)).RowVersion);
        }

        Task<IReadOnlyList<ExpenseReportInvoiceDto>> Search(string? text, int? company = null) =>
            Send(new SearchExpenseReportInvoices(text), Database.AccountantId, company);

        // Factura e a firmei, dar nevalidata in Achizitii: nu are partida, deci nu se poate alege, iar decontul nu se valideaza si nu ramane nimic inregistrat.
        var (id, version) = await Approved("150", "250");
        Assert.Empty(await Search($"FF-{invoiceId}"));
        Assert.All((await Send(new GetExpenseReport(id))).Lines, l => Assert.Equal((invoiceId, null), (l.SupplierInvoiceId!.Value, l.SupplierInvoiceNo)));
        var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateExpenseReport(id, version, cash)));
        Assert.Equal(("FIN_EXPENSE_REPORT_INVOICE_NOT_POSTED", ErpErrorKind.Conflict), (refused.Code, refused.Kind));
        Assert.Contains($"FF-{invoiceId}", refused.Message, StringComparison.Ordinal);
        Assert.Equal(((byte)3, null), await Query<(byte, string?)>("SELECT Status, Number FROM fin.ExpenseReport WHERE Id = @id", new { id }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%DecontCheltuieliValidat' AND Payload LIKE @Pattern",
            new { Pattern = $"%\"expenseReportId\":{id},%" }));

        // Validata in Achizitii, factura se gaseste dupa numar (si cu litere mici) si dupa furnizor, numai in firma ei; acelasi decont se valideaza.
        var item = await InTransaction(sp => sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(new FacturaFurnizorValidata(invoiceId,
            Database.LegalPartnerId, $"FF-{invoiceId}", Day, Day, "RON", 1m, 400m, 400m, 0, 0, false, false, null, false, [new InvoiceDueDate(Day.AddDays(30), 400m)],
            null, null, EInvoiceStatus.ReceivedFromSpv, null), Ct));
        var found = Assert.Single(await Search($"ff-{invoiceId}"));
        Assert.Equal((invoiceId, $"FF-{invoiceId}", Day, "RON", "400.00"), (found.Id, found.DocumentNo, found.DocumentDate, found.CurrencyCode, found.OpenAmount));
        Assert.Contains(await Search("agro nord distributie"), i => i.Id == invoiceId);
        Assert.DoesNotContain(await Search(null, Database.OtherCompanyId), i => i.Id == invoiceId);
        Assert.All((await Send(new GetExpenseReport(id))).Lines,
            l => Assert.Equal(($"FF-{invoiceId}", found.SupplierName), (l.SupplierInvoiceNo, l.SupplierName)));

        // Aceeasi factura pe doua linii: a doua nu mai are ce stinge, iar mesajul spune care e; sumele care incap in rest se valideaza.
        var (twice, twiceVersion) = await Approved("400", "400");
        var tooMuch = await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateExpenseReport(twice, twiceVersion, cash)));
        Assert.Equal("FIN_EXPENSE_REPORT_INVOICE_SETTLED", tooMuch.Code);
        Assert.StartsWith("Linia 2:", tooMuch.Message, StringComparison.Ordinal);
        Assert.Equal(((byte)3, null), await Query<(byte, string?)>("SELECT Status, Number FROM fin.ExpenseReport WHERE Id = @twice", new { twice }));
        Assert.Equal(-400m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @item", new { item }));

        // Furnizorul unit in altul (N5.6): factura se gaseste si se arata la partenerul pastrat, iar decontul o stinge.
        var kept = await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Păstrat Unic SRL', 1, @Code, 0, 1, 1, N'Str. Gării 1', N'Suceava', N'SV', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("PU") });
        await Query<int>("UPDATE core.Partner SET MergedIntoId = @kept, IsActive = 0 WHERE Id = @Id; SELECT 1;", new { kept, Id = Database.LegalPartnerId });
        try
        {
            Assert.Equal("Păstrat Unic SRL", (await Search("pastrat unic")).Single(i => i.Id == invoiceId).SupplierName);
            Assert.All((await Send(new GetExpenseReport(id))).Lines, l => Assert.Equal("Păstrat Unic SRL", l.SupplierName));
            await Send(new ValidateExpenseReport(id, version, cash));
        }
        finally
        {
            await Query<int>("UPDATE core.Partner SET MergedIntoId = NULL, IsActive = 1 WHERE Id = @Id; SELECT 1;", new { Id = Database.LegalPartnerId });
        }

        Assert.Equal(0m, await Query<decimal>("SELECT OpenAmount FROM fin.OpenItem WHERE Id = @item", new { item }));

        // Platita deja, factura nu se mai alege, iar al doilea decont pe ea e refuzat.
        Assert.Empty(await Search($"FF-{invoiceId}"));
        var (second, secondVersion) = await Approved("400");
        Assert.Equal("FIN_EXPENSE_REPORT_INVOICE_SETTLED",
            (await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateExpenseReport(second, secondVersion, cash)))).Code);

        // Alegerea facturii o are numai cine intocmeste decontul.
        Permissions.Remove(FinancePermissions.ExpenseReportCreate);
        Assert.Equal("CORE_FORBIDDEN", (await Assert.ThrowsAsync<ErpException>(() => Search(null))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.7")]
    public async Task An_expense_report_refuses_the_invoice_and_the_dimensions_of_another_company()
    {
        var employee = await NewEmployee("Ioana");
        var type = await Query<int>("SELECT Id FROM fin.ExpenseType WHERE Code = N'CAZARE'");
        Task<int> Dimension(int company, string dimension) => CompanyRows.DimensionAsync(Database.ConnectionString, company, dimension);
        var (own, other) = (Database.CompanyId, Database.OtherCompanyId);
        var (costCenter, project) = (await Dimension(own, "COST_CENTER"), await Dimension(own, "PROJECT"));
        var (invoice, foreignInvoice) = (Interlocked.Increment(ref invoiceSequence), Interlocked.Increment(ref invoiceSequence));
        companyInvoices.Add(invoice);
        var line = new ExpenseReportLineInput(type, JustificationKind.CompanyInvoice, "FF 1", Day, null, invoice, "100", "0", costCenter, project, null, null);
        SaveExpenseReport Report(ExpenseReportLineInput value) => new(null, employee, null, Day, null, [value], null);

        // SP-25 (R117): factura si dimensiunile altei firme, si dimensiunea firmei cu alt tip decat cel cerut.
        ExpenseReportLineInput[] refused =
        [
            line with { SupplierInvoiceId = foreignInvoice },
            line with { CostCenterId = await Dimension(other, "COST_CENTER") }, line with { ProjectId = await Dimension(other, "PROJECT") },
            line with { CostCenterId = project }, line with { ProjectId = costCenter },
        ];
        for (var i = 0; i < refused.Length; i++)
        {
            var error = await Record.ExceptionAsync(() => Send(Report(refused[i]), Database.AccountantId));
            Assert.True(error is ErpException { Code: "FIN_INVALID_REFERENCE" }, $"Cazul {i}: {error?.Message ?? "salvat"}");
        }

        var saved = await Send(Report(line), Database.AccountantId);

        // Fara modulul Achizitii decontul nu poate avea factura; fara factura se salveaza.
        withoutPurchasing = true;
        Assert.Equal("FIN_INVALID_REFERENCE", (await Assert.ThrowsAsync<ErpException>(() => Send(Report(line), Database.AccountantId))).Code);
        await Send(Report(line with { SupplierInvoiceId = null }), Database.AccountantId);
        withoutPurchasing = false;

        // Un decont salvat inainte de verificare, cu factura altei firme, nu se valideaza si nu trimite evenimentul.
        await Query<int>("UPDATE fin.ExpenseReportLine SET SupplierInvoiceId = @foreignInvoice WHERE ExpenseReportId = @Id; SELECT 1;", new { foreignInvoice, saved.Id });
        var cash = await CashWithMoney();
        var submitted = await Send(new SubmitExpenseReport(saved.Id, (await Send(new GetExpenseReport(saved.Id))).RowVersion), Database.AccountantId);
        var approved = await Send(new ApproveExpenseReport(saved.Id, submitted.RowVersion), Database.CashierId);
        Assert.Equal("FIN_INVALID_REFERENCE",
            (await Assert.ThrowsAsync<ErpException>(() => Send(new ValidateExpenseReport(saved.Id, approved.RowVersion, cash)))).Code);
        Assert.Equal((byte)3, await Query<byte>("SELECT Status FROM fin.ExpenseReport WHERE Id = @Id", new { saved.Id }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%DecontCheltuieliValidat' AND Payload LIKE @Pattern",
            new { Pattern = $"%\"expenseReportId\":{saved.Id},%" }));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.7")]
    public async Task A_submitted_or_approved_expense_report_goes_back_to_draft_with_a_reason_and_frees_its_advance()
    {
        var cash = await CashWithMoney();
        var employee = await NewEmployee("Sorin");
        var advance = await Send(new CreateCashAdvance(employee, AdvancePurpose.DomesticTrip, "500", cash, Day, Day, Day, "Deplasare"));
        await ValidateDraft(advance.CashDocumentId);
        var type = await Query<int>("SELECT Id FROM fin.ExpenseType WHERE Code = N'CAZARE'");
        SaveExpenseReport Report(int? id, int? advanceId, string amount, byte[]? version) => new(id, employee, advanceId, Day, null,
            [new ExpenseReportLineInput(type, JustificationKind.Receipt, "BF 7", Day, null, null, amount, "0", null, null, null, null)], version);
        var saved = await Send(Report(null, advance.CashAdvanceId, "400", null), Database.AccountantId);
        async Task<byte[]> Version() => (await Send(new GetExpenseReport(saved.Id))).RowVersion;
        async Task<string> Refused<T>(MediatR.IRequest<T> request) => (await Assert.ThrowsAsync<ErpException>(() => Send(request, Database.CashierId))).Code;

        // O ciorna nu are ce intoarce; motivul e obligatoriu.
        Assert.Equal("FIN_EXPENSE_REPORT_WRONG_STATUS", await Refused(new RejectExpenseReport(saved.Id, "Motiv", await Version())));
        await Send(new SubmitExpenseReport(saved.Id, await Version()), Database.AccountantId);
        var version = await Version();
        Assert.Contains("reason", (await Assert.ThrowsAsync<ErpValidationException>(() => Send(new RejectExpenseReport(saved.Id, " ", version)))).Errors.Keys);
        Assert.Contains("reason", (await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new WithdrawExpenseReport(saved.Id, new string('x', 501), version)))).Errors.Keys);

        // Si procedura cere motivul, oricine ar apela-o.
        foreach (var reason in new[] { null, "  " })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => InTransaction(sp => sp.GetRequiredService<IAdvanceStore>()
                .TransitionAsync(Database.CompanyId, saved.Id, version, "Return", null, false, Database.CashierId, Ct, reason)));
            Assert.Equal(51021, refused.Number);
        }

        // Decontul altei firme nu se vede.
        Assert.Equal("FIN_EXPENSE_REPORT_NOT_FOUND", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new RejectExpenseReport(saved.Id, "Motiv", version), companyId: Database.OtherCompanyId))).Code);

        // Aprobatorul respinge decontul trimis: motivul ramane pe ciorna, care se corecteaza si se trimite din nou.
        await Send(new RejectExpenseReport(saved.Id, " Lipsește factura de cazare. ", version), Database.CashierId);
        Assert.Equal("FIN_CONCURRENCY_CONFLICT", await Refused(new RejectExpenseReport(saved.Id, "Motiv", version)));
        var rejected = await Send(new GetExpenseReport(saved.Id));
        Assert.Equal((ExpenseReportStatus.Draft, "Lipsește factura de cazare.", null), (rejected.Status, rejected.ReturnReason, rejected.SubmittedAt));
        Assert.Equal(DateTimeKind.Utc, rejected.ReturnedAt?.Kind);
        Assert.NotNull(rejected.ReturnedByName);
        Assert.Equal("Lipsește factura de cazare.", await Query<string>("""
            SELECT TOP (1) JSON_VALUE(Changes, '$.reason') FROM core.AuditEntry WHERE Action = N'Fin.ExpenseReport.Reject' AND EntityId = @Id
            """, new { saved.Id }));
        var corrected = await Send(Report(saved.Id, advance.CashAdvanceId, "450", rejected.RowVersion), Database.AccountantId);
        var submitted = await Send(new SubmitExpenseReport(saved.Id, corrected.RowVersion), Database.AccountantId);
        var again = await Send(new GetExpenseReport(saved.Id));
        Assert.Equal((null, null, null), (again.ReturnedAt, again.ReturnedByName, again.ReturnReason));

        // Cel aprobat se retrage de contabil, fara dreptul de aprobare; aprobarea se pierde, deci nu se mai poate valida.
        var approved = await Send(new ApproveExpenseReport(saved.Id, submitted.RowVersion), Database.CashierId);
        Permissions.Remove(FinancePermissions.ExpenseReportApprove);
        Assert.Equal("CORE_FORBIDDEN", (await Assert.ThrowsAsync<ErpException>(() =>
            Send(new RejectExpenseReport(saved.Id, "Motiv", approved.RowVersion), Database.AccountantId))).Code);
        var withdrawn = await Send(new WithdrawExpenseReport(saved.Id, "Alt avans", approved.RowVersion), Database.AccountantId);
        Permissions.Add(FinancePermissions.ExpenseReportApprove);
        var draft = await Send(new GetExpenseReport(saved.Id));
        Assert.Equal((ExpenseReportStatus.Draft, null, null, "Alt avans"), (draft.Status, draft.ApprovedAt, draft.ApprovedByName, draft.ReturnReason));
        Assert.Equal("FIN_EXPENSE_REPORT_WRONG_STATUS", await Refused(new ValidateExpenseReport(saved.Id, withdrawn.RowVersion, cash)));

        // Ciorna renunta la avans, deci avansul se poate lega de alt decont.
        Assert.Equal("FIN_EXPENSE_REPORT_ADVANCE_MISMATCH", await Refused(Report(null, advance.CashAdvanceId, "500", null)));
        await Send(Report(saved.Id, null, "450", withdrawn.RowVersion), Database.AccountantId);
        var other = await Send(Report(null, advance.CashAdvanceId, "500", null), Database.AccountantId);

        // Decontul validat nu se mai intoarce in ciorna.
        submitted = await Send(new SubmitExpenseReport(other.Id, other.RowVersion), Database.AccountantId);
        approved = await Send(new ApproveExpenseReport(other.Id, submitted.RowVersion), Database.CashierId);
        var validated = await Send(new ValidateExpenseReport(other.Id, approved.RowVersion, null));
        Assert.Equal("FIN_EXPENSE_REPORT_WRONG_STATUS", await Refused(new RejectExpenseReport(other.Id, "Motiv", validated.RowVersion)));
        Assert.Equal("FIN_EXPENSE_REPORT_WRONG_STATUS", await Refused(new WithdrawExpenseReport(other.Id, "Motiv", validated.RowVersion)));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-8")]
    public async Task The_delivered_approver_role_reads_expense_reports_and_decides_on_them_without_the_right_to_write_them()
    {
        await CashWithMoney();
        var type = await Query<int>("SELECT Id FROM fin.ExpenseType WHERE Code = N'CAZARE'");
        var draft = new SaveExpenseReport(null, await NewEmployee("Dana"), null, Day, null,
            [new ExpenseReportLineInput(type, JustificationKind.Receipt, "BF 9", Day, null, null, "200", "0", null, null, null, null)], null);
        var saved = await Send(draft, Database.AccountantId);
        var receipt = "%PDF-1.4 bon"u8.ToArray();
        var receiptId = await Send(new AttachExpenseReportReceipt(saved.Id, "bon 9.pdf", receipt), Database.AccountantId);
        var submitted = await Send(new SubmitExpenseReport(saved.Id, (await Send(new GetExpenseReport(saved.Id))).RowVersion), Database.AccountantId);
        async Task<string> Refused<T>(MediatR.IRequest<T> request) => (await Assert.ThrowsAsync<ErpException>(() => Send(request, Database.CashierId))).Code;

        // Exact drepturile rolului livrat „Aprobator deconturi”.
        Permissions.Clear();
        Permissions.UnionWith(await QueryList<string>("""
            SELECT p.Code FROM core.Role AS r JOIN core.RolePermission AS rp ON rp.RoleId = r.Id JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = N'APROBATOR_DECONTURI'
            """));
        Assert.Contains(FinancePermissions.ExpenseReportApprove, Permissions);
        Assert.DoesNotContain(FinancePermissions.ExpenseReportCreate, Permissions);
        var page = await Send(new GetExpenseReports(), Database.CashierId);
        Assert.Contains(page.Reports, r => r.Id == saved.Id);
        Assert.Empty(page.Lookups.CashAccounts);
        Assert.Equal("200.00", (await Send(new GetExpenseReport(saved.Id), Database.CashierId)).TotalJustified);
        Assert.Equal(receiptId, Assert.Single(await Send(new GetExpenseReportReceipts(saved.Id), Database.CashierId)).Id);
        Assert.Equal(receipt, (await Send(new DownloadExpenseReportReceipt(saved.Id, receiptId), Database.CashierId)).Content);

        // Din alta firma, decontul si bonul lui nu se vad.
        async Task<string> FromOther<T>(MediatR.IRequest<T> request) =>
            (await Assert.ThrowsAsync<ErpException>(() => Send(request, Database.CashierId, Database.OtherCompanyId))).Code;
        Assert.DoesNotContain((await Send(new GetExpenseReports(), Database.CashierId, Database.OtherCompanyId)).Reports, r => r.Id == saved.Id);
        Assert.Equal("FIN_EXPENSE_REPORT_NOT_FOUND", await FromOther(new GetExpenseReport(saved.Id)));
        Assert.Equal("FIN_EXPENSE_REPORT_NOT_FOUND", await FromOther(new GetExpenseReportReceipts(saved.Id)));
        Assert.Equal("CORE_ATTACHMENT_NOT_FOUND", await FromOther(new DownloadExpenseReportReceipt(saved.Id, receiptId)));

        Assert.Equal("CORE_FORBIDDEN", await Refused(draft));
        Assert.Equal("CORE_FORBIDDEN", await Refused(new AttachExpenseReportReceipt(saved.Id, "alt bon.pdf", receipt)));
        var rejected = await Send(new RejectExpenseReport(saved.Id, "Lipsește factura", submitted.RowVersion), Database.CashierId);
        Assert.Equal("CORE_FORBIDDEN", await Refused(new SubmitExpenseReport(saved.Id, rejected.RowVersion)));

        // Cine valideaza vede deconturile si casele in care se inchide diferenta.
        Permissions.Clear();
        Permissions.Add(FinancePermissions.ExpenseReportValidate);
        Assert.NotEmpty((await Send(new GetExpenseReports(), Database.CashierId)).Lookups.CashAccounts);

        // Fara niciun drept pe deconturi, nicio citire nu merge, chiar cu alte drepturi de trezorerie.
        Permissions.Clear();
        Permissions.UnionWith([FinancePermissions.CashView, FinancePermissions.AdvanceManage]);
        Assert.Equal("CORE_FORBIDDEN", await Refused(new GetExpenseReports()));
        Assert.Equal("CORE_FORBIDDEN", await Refused(new GetExpenseReport(saved.Id)));
        Assert.Equal("CORE_FORBIDDEN", await Refused(new GetExpenseReportReceipts(saved.Id)));
        Assert.Equal("CORE_FORBIDDEN", await Refused(new DownloadExpenseReportReceipt(saved.Id, receiptId)));
    }

    [Fact]
    [Trait("Criteriu", "02.02-F1-3.6")]
    public async Task Cash_advances_without_a_trip_are_limited_per_person_and_day()
    {
        var cash = await CashWithMoney();
        var employee = await NewEmployee("Radu");
        var first = await Send(new CreateCashAdvance(employee, AdvancePurpose.CurrentExpenses, "4000", cash, Day, null, null, null));
        await ValidateDraft(first.CashDocumentId);
        // Primul avans e deja dupa termen fata de ziua de azi: avansul nou cere confirmarea.
        var second = await Send(new CreateCashAdvance(employee, AdvancePurpose.Purchase, "1500", cash, Day, null, null, null, ConfirmOverdue: true));
        var blocked = await Assert.ThrowsAsync<ErpException>(() => ValidateDraft(second.CashDocumentId));
        Assert.Equal("FIN_CASH_LIMIT_EXCEEDED", blocked.Code);

        // Deplasarile nu intra in plafonul avansurilor pe zi si persoana.
        var trip = await Send(new CreateCashAdvance(employee, AdvancePurpose.DomesticTrip, "1500", cash, Day, Day, Day, null, ConfirmOverdue: true));
        await ValidateDraft(trip.CashDocumentId);
    }
}
