using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Declarations;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Bank;
using Erp.Finance.Tests.Bank;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Evenimentele declaratiilor, randurile manuale cu motiv, obligatia de plata (propunerea de OP, stingerea la plata) si rectificativa
/// (02.02, C4 3.3, 3.7, 4.5, 5.1; C4.2b). Baza proprie, ca soldul reportat al D300 sa nu depinda de celelalte teste.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TaxReturnCorrectiveIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    private static long sequence = 986_000;

    public TaxReturnCorrectiveIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.TaxView, FinancePermissions.TaxPrepare, FinancePermissions.TaxGenerate, FinancePermissions.TaxSubmit,
            FinancePermissions.PeriodView, FinancePermissions.FiscalYearClose, FinancePermissions.BankView, FinancePermissions.TreasuryAccountManage]);

    [Fact]
    [Trait("Criteriu", "02.02-C4-A11")]
    [Trait("Criteriu", "02.02-C4.2b")]
    public async Task Manual_rows_need_a_reason_the_obligation_proposes_an_order_and_is_settled_and_a_corrective_replaces_the_submitted_return()
    {
        var partner = await Setup();
        var from = new DateOnly(2026, 9, 1);
        var to = new DateOnly(2026, 9, 30);
        Assert.True((await Post(PostingAdapters.SalesInvoice(Sale(partner, 1210m, 210m, new DateOnly(2026, 9, 10))))).Posted);
        var id = await Send(new CalculateTaxReturn("D300", from, to));
        var current = await Send(new GetTaxReturn(id));

        // Randurile calculate nu se editeaza (51945); randul declarativ cere motiv; cu motiv, valoarea intra in totaluri (210 + 50 colectata).
        var calculated = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SetTaxReturnManualValue(id, current.RowVersion, "L-S21", "VAT", "1.00", "Test")));
        Assert.Equal("FIN_TAX_RETURN_ROW_NOT_EDITABLE", calculated.Code);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SetTaxReturnManualValue(id, current.RowVersion, "ADJUST", "COLLECTED", "50.00", " ")));
        var version = await Send(new SetTaxReturnManualValue(id, current.RowVersion, "ADJUST", "COLLECTED", "50.00", "Regularizare art. 287 Cod fiscal"));
        version = await Send(new SetTaxReturnManualValue(id, version, "CARRIED", "VAT", "0.00", "Fără sold reportat"));
        current = await Send(new GetTaxReturn(id));
        Assert.Equal(("260.00", (byte)1), (current.AmountDue, current.Status));
        var adjust = current.Lines.Single(l => l is { RowCode: "ADJUST", ColumnCode: "COLLECTED" });
        Assert.Equal((true, "0.00", "50.00", "Regularizare art. 287 Cod fiscal"), (adjust.IsManual, adjust.CalculatedValue, adjust.ManualValue, adjust.ManualReason));

        // Generarea publica DeclaratieGenerata; depunerea creeaza obligatia si publica ObligatieFiscalaCreata; perioada depusa nu se recalculeaza.
        version = await Send(new VerifyTaxReturn(id, version));
        await SetMonth(9, 3);
        version = await Send(new GenerateTaxReturn(id, version));
        Assert.Equal(1, await Events(nameof(DeclaratieGenerata), $"%\"returnId\":{id},%"));
        await Send(new SubmitTaxReturn(id, version, "INTERNT-D300-09"));
        var obligation = (await Send(new GetTaxReturn(id))).Obligations!.Single();
        Assert.Equal(("260.00", "0.00", (DateOnly?)null), (obligation.Amount, obligation.PaidAmount, obligation.PaidAt));
        Assert.Equal(1, await Events(nameof(ObligatieFiscalaCreata), $"%\"obligationId\":{obligation.Id},%"));
        var submitted = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CalculateTaxReturn("D300", from, to)));
        Assert.Equal("FIN_TAX_RETURN_ALREADY_SUBMITTED", submitted.Code);

        // F2: cu contul platitor si IBAN-ul contului unic setate, obligatia propune un OP ciorna catre buget, legat de obligatie.
        var (bank, _) = await NewBank();
        var treasuryIban = StatementFiles.RomanianIban("TREZ", "4075069XXX000001");
        await Send(new SaveVatSettings(null, bank, treasuryIban));
        var created = new ObligatieFiscalaCreata(obligation.Id, id, "D300", from, 1, 260m, obligation.DueDate, "INTERNT-D300-09") { CompanyId = Database.CompanyId };
        await Consume(service => service.ProposePaymentAsync(created, Ct));
        await Consume(service => service.ProposePaymentAsync(created, Ct));
        var orderId = (await Send(new GetTaxReturn(id))).Obligations!.Single().PaymentOrderId!.Value;
        var order = await Send(new GetPaymentOrder(orderId));
        Assert.Equal((PaymentPurpose.StateBudget, PaymentOrderOrigin.OtherModule, treasuryIban, "INTERNT-D300-09", "260.00"),
            (order.Purpose, order.Origin, order.BeneficiaryIban, order.BudgetObligationRef, order.Amount));
        Assert.Equal(TaxObligationService.Reference(obligation.Id), order.Lines.Single().SettlementRef);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.PaymentOrder WHERE CompanyId = @Company AND BudgetObligationRef = 'INTERNT-D300-09'",
            new { Company = Database.CompanyId }));

        // Plata cu referinta obligatiei o stinge si scoate suma planificata din prognoza; stornarea platii o redeschide.
        var payment = new PlataInregistrata(bank, TreasuryAccountKind.Bank, PaymentOrderRules.DocumentType, orderId, "OP 1", new DateOnly(2026, 10, 24), null, null,
            "RON", 1m, 260m, 260m, [new TreasuryMovementLine(1, "BANK-PLATA-BUGET", 260m, 260m, TaxObligationService.Reference(obligation.Id), null)])
        {
            CompanyId = Database.CompanyId,
        };
        await Consume(service => service.PayAsync(payment, Ct));
        await Consume(service => service.PayAsync(payment, Ct));
        Assert.Equal(("260.00", (DateOnly?)new DateOnly(2026, 10, 24), false), await Obligation(id));
        await Consume(service => service.UnpayAsync(new DocumentTrezorerieStornat(orderId, orderId + 1, new DateOnly(2026, 10, 25))
        {
            CompanyId = Database.CompanyId, DocumentType = PaymentOrderRules.DocumentType,
        }, Ct));
        Assert.Equal(("0.00", (DateOnly?)null, true), await Obligation(id));

        // Redeschiderea lunii depuse publica DeclaratieDeVerificat (Contabilul sef e notificat).
        await SetMonth(9, 1);
        await InTransaction(async sp =>
        {
            await sp.GetRequiredService<TaxReturnService>().RecheckAsync(Database.CompanyId, from, to, reopened: true, Ct);
            return true;
        });
        Assert.Equal(1, await Events(nameof(DeclaratieDeVerificat), $"%\"returnId\":{id},%"));

        // Rectificativa: Kind 2, legata de declaratia depusa, cu valorile manuale preluate si diferentele fata de ea; la depunere o inlocuieste
        // (Status 5), iar obligatia ei e doar diferenta (105 lei).
        Assert.True((await Post(PostingAdapters.SalesInvoice(Sale(partner, 605m, 105m, new DateOnly(2026, 9, 20))))).Posted);
        var correctiveId = await Send(new CreateCorrectiveTaxReturn(id));
        Assert.Equal(correctiveId, await Send(new CreateCorrectiveTaxReturn(id)));
        var corrective = await Send(new GetTaxReturn(correctiveId));
        Assert.Equal(((byte)2, (int?)id, "INTERNT-D300-09", "365.00"), (corrective.Kind, corrective.CorrectsReturnId, corrective.CorrectsRegistrationNumber,
            corrective.AmountDue));
        var due = corrective.Lines.Single(l => l is { RowCode: "TOTAL", ColumnCode: "DUE" });
        Assert.Equal(("365.00", "260.00"), (due.CalculatedValue, due.OriginalValue));
        Assert.Equal("50.00", corrective.Lines.Single(l => l is { RowCode: "ADJUST", ColumnCode: "COLLECTED" }).ManualValue);
        Assert.Equal(correctiveId, await Send(new FindTaxReturn("D300", from)));
        var notSubmitted = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new CreateCorrectiveTaxReturn(correctiveId)));
        Assert.Equal("FIN_TAX_RETURN_NOT_GENERATED", notSubmitted.Code);

        version = await Send(new VerifyTaxReturn(correctiveId, corrective.RowVersion));
        await SetMonth(9, 3);
        version = await Send(new GenerateTaxReturn(correctiveId, version));
        await Send(new SubmitTaxReturn(correctiveId, version, "INTERNT-D300-09R"));
        Assert.Equal((byte)5, (await Send(new GetTaxReturn(id))).Status);
        Assert.Equal(((byte)4, "105.00"), ((await Send(new GetTaxReturn(correctiveId))).Status,
            (await Send(new GetTaxReturn(correctiveId))).Obligations!.Single().Amount));
        Assert.Equal(correctiveId, await Send(new FindTaxReturn("D300", from)));
        await Send(new GenerateTaxCalendar(2026));
        Assert.Equal(correctiveId, (await Send(new GetTaxCalendar(new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 30))))
            .Single(c => c.FormCode == "D300" && c.PeriodFrom == from).ReturnId);
    }

    private Task Consume(Func<TaxObligationService, Task> action) => InTransaction(async sp =>
    {
        await action(sp.GetRequiredService<TaxObligationService>());
        return true;
    });

    private async Task<(string Paid, DateOnly? PaidAt, bool PlanActive)> Obligation(int returnId)
    {
        var o = (await Send(new GetTaxReturn(returnId))).Obligations!.Single();
        var active = await Query<bool>("""
            SELECT p.IsActive FROM fin.TaxObligation AS o JOIN fin.CashFlowPlanItem AS p ON p.Id = o.PlanItemId WHERE o.Id = @Id
            """, new { o.Id });
        return (o.PaidAmount, o.PaidAt, active);
    }

    private Task<int> Events(string type, string pattern) =>
        Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE @Type AND Payload LIKE @Pattern", new { Type = "%" + type, Pattern = pattern });

    private async Task<int> Setup()
    {
        if (await Query<int>("SELECT COUNT(*) FROM fin.FiscalYear WHERE CompanyId = @Company AND Year = 2026", new { Company = Database.CompanyId }) == 0)
        {
            await Send(new Application.Periods.CreateFiscalYear(2026));
        }

        var center = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Vânzări', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("RC") });
        await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM fin.CompanySetting WHERE CompanyId = @Company AND Code = @Code)
                INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Code, @Value, 1);
            SELECT 0;
            """,
            new { Company = Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        return await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Partener rectificativă SRL', 1, @Fiscal, 1, 1, 1, N'Str. Scurtă 5', N'Iași', N'IS', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("RC-"), Fiscal = Unique("RO9") });
    }

    private Task<PostingOutcome> Post(PostingRequest request) => InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct));

    private Task SetMonth(int month, byte status) => Query<int>(
        "UPDATE fin.AccountingPeriod SET Status = @Status WHERE CompanyId = @Company AND StartDate = @Start; SELECT @@ROWCOUNT;",
        new { Company = Database.CompanyId, Status = status, Start = new DateTime(2026, month, 1) });

    private FacturaEmisa Sale(int partner, decimal total, decimal vat, DateOnly date)
    {
        var id = Interlocked.Increment(ref sequence);
        return new FacturaEmisa(id, partner, $"FV-{id}", date, date, "RON", 1m, total, total, vat, vat, false, false, null, false,
            [new InvoiceDueDate(date.AddDays(30), total)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
    }
}
