using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Core.Infrastructure.Messaging;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Bank;
using Erp.Finance.Application.Fx;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Accounting;
using Erp.Finance.Domain.Settlement;
using Erp.Finance.Infrastructure;
using Erp.Finance.Infrastructure.Declarations;
using Erp.Finance.Infrastructure.Events;
using Erp.Finance.Tests.Bank;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// Contarea prin outbox, cu consumatorii Worker-ului (R266): desfacerea unei linii de extras, reevaluarea si efectele au nota lor, iar ea nu se aduna cu nota
/// altui eveniment al aceleiasi operatii. Evenimentele trecute fara nota se conteaza o singura data dupa migrarea 2026.12.298.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostingThroughOutboxIntegrationTests : BankTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static long sequence = 700_000;

    public PostingThroughOutboxIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.BankView, FinancePermissions.BankStatementImport, FinancePermissions.BankStatementReconcile,
            FinancePermissions.BankStatementValidate, FinancePermissions.BankStatementUnvalidate, FinancePermissions.BankStatementAcceptGap, FinancePermissions.FxView,
            FinancePermissions.FxRevalue, FinancePermissions.FxReverseRevaluation, FinancePermissions.CommercialPaperManage]);

    /// <summary>Un tur al Worker-ului; <paramref name="before"/> = cel dinaintea lui R266, fara cei patru consumatori contabili.</summary>
    private async Task Worker(bool before = false)
    {
        var services = new ServiceCollection().AddLogging().AddOutboxDispatcher(Database.ConnectionString);
        services.AddCoreInfrastructure(Database.ConnectionString, new LicenseOptions(Development: true));
        services.AddFinanceInfrastructure(Database.ConnectionString);
        services.AddIntegrationEventHandler<IncasareInregistrata, PostEvents>();
        services.AddIntegrationEventHandler<PlataInregistrata, PostEvents>();
        services.AddIntegrationEventHandler<DiferentaCursInregistrata, PostEvents>();
        services.AddIntegrationEventHandler<DocumentTrezorerieStornat, SettleTaxObligations>();
        if (!before)
        {
            services.AddIntegrationEventHandler<DocumentTrezorerieStornat, PostEvents>();
            services.AddIntegrationEventHandler<EfectComercialModificat, PostEvents>();
            services.AddIntegrationEventHandler<ReevaluareValutaraValidata, PostEvents>();
            services.AddIntegrationEventHandler<ReevaluareValutaraStornata, PostEvents>();
        }

        await using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<OutboxDispatcher>();
        OutboxRunResult run;
        do
        {
            run = await dispatcher.RunOnceAsync(Ct);
            Assert.Equal((0, 0), (run.Retried, run.Failed));
        }
        while (run.Fetched > 0);
    }

    /// <summary>Migrarea care repune in asteptare evenimentele trecute, rulata din fisierul livrat.</summary>
    private async Task Reopen()
    {
        var script = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "src", "Modules", "Core", "Erp.Core.Infrastructure", "Database", "Migrations",
            "2026.12.298_Outbox_Reopen_Unposted.sql"), Ct);
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.ExecuteAsync(script);
    }

    /// <summary>Centrul de cost implicit al firmei, cerut pe clasele 6 si 7.</summary>
    private Task DefaultCostCenter(int company) => Query<int>("""
        DECLARE @Id int;
        INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Administrativ', 1, 1);
        SET @Id = SCOPE_IDENTITY();
        DELETE FROM fin.CompanySetting WHERE CompanyId = @Company AND Code = @Setting;
        INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Setting, CAST(@Id AS nvarchar(20)), 1);
        SELECT @Id;
        """, new { Company = company, Code = Unique("CC-"), Setting = PostingService.DefaultCostCenterSetting });

    /// <summary>Soldul (debit minus credit) lasat de notele unui document pe fiecare cont, fara conturile stinse.</summary>
    private Task<IReadOnlyList<(string Account, decimal Balance)>> Balances(string documentType, long documentId) => QueryList<(string, decimal)>("""
        SELECT a.Code, SUM(l.DebitRon - l.CreditRon)
        FROM fin.JournalEntry AS e JOIN fin.JournalLine AS l ON l.EntryId = e.Id JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE e.SourceDocumentType = @Type AND e.SourceDocumentId = @Id AND e.Status IN (2, 3)
        GROUP BY a.Code HAVING SUM(l.DebitRon - l.CreditRon) <> 0 ORDER BY a.Code
        """, new { Type = documentType, Id = documentId });

    /// <summary>Soldul partenerului pe un cont, din toate notele lui.</summary>
    private Task<decimal> Balance(int partner, string account) => Query<decimal>("""
        SELECT ISNULL(SUM(l.DebitRon - l.CreditRon), 0)
        FROM fin.JournalEntry AS e JOIN fin.JournalLine AS l ON l.EntryId = e.Id JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE l.PartnerId = @Partner AND a.Code LIKE @Account + '%' AND e.Status IN (2, 3)
        """, new { Partner = partner, Account = account });

    private Task<string?> Account(int treasuryAccountId) =>
        Query<string?>("SELECT GlAccountCode FROM fin.TreasuryAccount WHERE Id = @Id", new { Id = treasuryAccountId });

    // ---------- Linia de extras ----------

    private async Task<(long Id, string Bank)> Line(decimal amount)
    {
        var (account, iban) = await NewBank();
        var imported = Assert.Single((await Import(account, StatementFiles.Camt053(iban, "RON", 50_000m,
            [new TestEntry(Day, amount, Unique("R266"), null, null, "Operatie")], "1"))).Statements);
        return ((await Send(new GetBankStatement(imported.BankStatementId))).Lines.Single().Id, (await Account(account))!);
    }

    private async Task Validate(long line, string operation, string amount, int? partner = null, string? settlement = null)
    {
        var current = await Send(new GetBankStatementLine(line));
        var explained = await Send(new ExplainBankStatementLine(line,
            [new BankLinePartInput(await OperationType(operation), amount, partner, null, settlement, null, null, null, null, null, null)], current.RowVersion));
        await Send(new ValidateBankStatementLines([new BankLineVersion(line, explained.RowVersion)]));
    }

    private async Task Undo(long line) =>
        await Send(new UnvalidateBankStatementLine(line, "Explicație greșită.", (await Send(new GetBankStatementLine(line))).RowVersion));

    private Task<int> Reversals(long line) => Query<int>(
        "SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceDocumentType = 'Finance.BankStatementLine' AND SourceDocumentId = @Id AND ReversalOfId IS NOT NULL", new { Id = line });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Criteriu", "02.02-C2-4.2")]
    [Trait("Criteriu", "02.02-F2-A11")]
    public async Task An_undone_statement_line_reverses_its_own_entry_and_not_the_one_of_the_next_validation(bool past)
    {
        await DefaultCostCenter(Database.CompanyId);
        var (line, bank) = await Line(-12.40m);
        await Validate(line, "BANK-COMISION", "-12.40");
        await Undo(line);
        await Validate(line, "BANK-DOBANDA-PLATA", "-12.40");
        if (past)
        {
            // Cum a ramas la firmele de pana acum: amandoua validarile contate, desfacerea nu.
            await Worker(before: true);
            Assert.Equal([(bank, -24.80m), ("627", 12.40m), ("666", 12.40m)], (await Balances(BankLineRules.DocumentType, line)).OrderBy(b => b.Account, StringComparer.Ordinal));
            await Reopen();
        }

        await Worker();
        await Worker();

        // Ramane numai a doua explicare, o singura data.
        Assert.Equal([(bank, -12.40m), ("666", 12.40m)], (await Balances(BankLineRules.DocumentType, line)).OrderBy(b => b.Account, StringComparer.Ordinal));
        Assert.Equal(1, await Reversals(line));
    }

    /// <summary>
    /// Notele de pana la R266 nu au momentul validarii, numai ora scrierii lor. Momentele sunt scrise explicit: cele doua ceasuri (serverul SQL si cel al
    /// aplicatiei) nu se compara in test, iar marja de 5 minute dintre ele se verifica pe ambele parti.
    /// </summary>
    [Theory]
    [InlineData(-60, true)]
    [InlineData(-6, true)]
    [InlineData(-2, false)]
    [InlineData(1, false)]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task An_older_entry_without_its_moment_is_reversed_only_when_it_was_surely_written_before_the_undo(int minutesFromUndo, bool reversed)
    {
        await DefaultCostCenter(Database.CompanyId);
        var (line, bank) = await Line(-7m);
        await Validate(line, "BANK-COMISION", "-7");
        await Undo(line);
        await Validate(line, "BANK-DOBANDA-PLATA", "-7");
        await Worker(before: true);
        Assert.Equal(2, await Query<int>("""
            DECLARE @Undo datetime2(3) = (SELECT TRY_CONVERT(datetime2(3), JSON_VALUE(Payload, '$.occurredAtUtc'), 127) FROM core.Outbox
                                          WHERE EventType LIKE N'%.DocumentTrezorerieStornat' AND JSON_VALUE(Payload, '$.originalDocumentId') = CAST(@Id AS nvarchar(20))
                                            AND JSON_VALUE(Payload, '$.documentType') = 'Finance.BankStatementLine');
            UPDATE s SET Payload = JSON_MODIFY(s.Payload, '$.occurredAtUtc', NULL)
            FROM fin.JournalEntrySource AS s JOIN fin.JournalEntry AS e ON e.Id = s.EntryId
            WHERE e.SourceDocumentType = 'Finance.BankStatementLine' AND e.SourceDocumentId = @Id;
            UPDATE e SET CreatedAt = DATEADD(MINUTE, CASE WHEN e.Id = f.FirstId THEN @Minutes ELSE 3 END, @Undo)
            FROM fin.JournalEntry AS e CROSS JOIN (SELECT MIN(x.Id) AS FirstId FROM fin.JournalEntry AS x
                                                   WHERE x.SourceDocumentType = 'Finance.BankStatementLine' AND x.SourceDocumentId = @Id) AS f
            WHERE e.SourceDocumentType = 'Finance.BankStatementLine' AND e.SourceDocumentId = @Id AND @Undo IS NOT NULL;
            SELECT @@ROWCOUNT;
            """, new { Id = line, Minutes = minutesFromUndo }));
        await Reopen();
        await Worker();

        var queued = await QueryList<(byte Reason, string Details)>(
            "SELECT Reason, Details FROM fin.PostingQueue WHERE SourceDocumentType = 'Finance.BankStatementLine' AND SourceDocumentId = @Id AND Status = 1", new { Id = line });
        if (reversed)
        {
            Assert.Equal([(bank, -7m), ("666", 7m)], (await Balances(BankLineRules.DocumentType, line)).OrderBy(b => b.Account, StringComparer.Ordinal));
            Assert.Empty(queued);
            return;
        }

        // Nota scrisa in jurul desfacerii sau dupa ea poate fi a oricarei validari: nu se inverseaza pe ghicite, hotaraste contabilul din „De contat”.
        Assert.Equal(0, await Reversals(line));
        var row = Assert.Single(queued);
        Assert.Equal((byte)PostingFailureReason.Unexpected, row.Reason);
        Assert.Contains("stornați-o din Note contabile", row.Details, StringComparison.Ordinal);
    }

    /// <summary>
    /// Validarea si desfacerea aceleiasi linii au acelasi document. Cand validarea asteapta in „De contat”, desfacerea asteapta si ea; cand validarea e
    /// ignorata, desfacerea nu mai are ce inversa si iese din coada, nu se asteapta pe ea insasi.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    [Trait("Criteriu", "02.02-C2-4.4")]
    public async Task The_undo_of_a_line_leaves_the_queue_when_the_waiting_validation_is_ignored()
    {
        // Fara centrul de cost cerut pe clasa 6, validarea ramane in coada.
        await Query<int>("DELETE FROM fin.CompanySetting WHERE CompanyId = @Company AND Code = @Setting; SELECT 1;",
            new { Company = Database.CompanyId, Setting = PostingService.DefaultCostCenterSetting });
        Permissions.UnionWith([FinancePermissions.JournalEntryView, FinancePermissions.PostingRetry, FinancePermissions.PostingIgnore]);
        var (line, _) = await Line(-4m);
        await Validate(line, "BANK-COMISION", "-4");
        await Undo(line);
        await Worker();
        async Task<List<PostingQueueItemDto>> Queue(byte status) => [.. (await Send(new GetPostingQueue(status)))
            .Where(q => q.SourceDocumentType == BankLineRules.DocumentType && q.SourceDocumentId == line).OrderBy(q => q.Id)];

        var waiting = await Queue(1);
        Assert.Equal([nameof(PlataInregistrata), nameof(DocumentTrezorerieStornat)], waiting.Select(q => q.EventType));
        Assert.Contains("așteaptă și el contarea", waiting[1].Details, StringComparison.Ordinal);
        // Cat validarea asteapta, desfacerea reincercata asteapta si ea.
        Assert.Equal(new PostingRetryDto(0, 1), await Send(new RetryPostingQueue(waiting[1].Id)));

        await Send(new IgnorePostingQueueItem(waiting[0].Id, "Linie greșită", waiting[0].RowVersion));
        Assert.Equal(new PostingRetryDto(0, 0), await Send(new RetryPostingQueue(waiting[1].Id)));

        Assert.Empty(await Queue(1));
        var closed = Assert.Single(await Queue(2));
        Assert.Equal((waiting[1].Id, (long?)null, "Documentul stornat nu are notă contabilă de inversat."), (closed.Id, closed.ResolvedEntryId, closed.Details));
        Assert.Empty(await Balances(BankLineRules.DocumentType, line));
    }

    /// <summary>Linia validata si desfacuta de doua ori, cu toate patru in „De contat”: ignorate validarile, nicio desfacere nu o mai asteapta pe cealalta.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    [Trait("Criteriu", "02.02-C2-4.4")]
    public async Task Two_undos_of_the_same_line_do_not_wait_for_each_other()
    {
        await Query<int>("DELETE FROM fin.CompanySetting WHERE CompanyId = @Company AND Code = @Setting; SELECT 1;",
            new { Company = Database.CompanyId, Setting = PostingService.DefaultCostCenterSetting });
        Permissions.UnionWith([FinancePermissions.JournalEntryView, FinancePermissions.PostingRetry, FinancePermissions.PostingIgnore]);
        var (line, _) = await Line(-5m);
        for (var turn = 0; turn < 2; turn++)
        {
            await Validate(line, "BANK-COMISION", "-5");
            await Undo(line);
        }

        await Worker();
        async Task<List<PostingQueueItemDto>> Queue(byte status) => [.. (await Send(new GetPostingQueue(status)))
            .Where(q => q.SourceDocumentType == BankLineRules.DocumentType && q.SourceDocumentId == line).OrderBy(q => q.Id)];

        var waiting = await Queue(1);
        Assert.Equal([nameof(PlataInregistrata), nameof(DocumentTrezorerieStornat), nameof(PlataInregistrata), nameof(DocumentTrezorerieStornat)],
            waiting.Select(q => q.EventType));
        foreach (var validation in waiting.Where(q => q.EventType == nameof(PlataInregistrata)))
        {
            await Send(new IgnorePostingQueueItem(validation.Id, "Linie greșită", validation.RowVersion));
        }

        foreach (var undo in waiting.Where(q => q.EventType == nameof(DocumentTrezorerieStornat)))
        {
            Assert.Equal(new PostingRetryDto(0, 0), await Send(new RetryPostingQueue(undo.Id)));
        }

        Assert.Empty(await Queue(1));
        Assert.Equal(2, (await Queue(2)).Count);
        Assert.Empty(await Balances(BankLineRules.DocumentType, line));
    }

    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task Undoing_a_line_that_had_no_entry_does_not_reverse_the_entry_of_the_next_validation()
    {
        await DefaultCostCenter(Database.CompanyId);
        var (line, bank) = await Line(-9m);
        // Linia confirmase un ordin de plata, deci validarea ei nu are nota (F2 4.4); aici, numai desfacerea ei.
        await Enqueue(new DocumentTrezorerieStornat((int)line, (int)line, Day)
        {
            CompanyId = Database.CompanyId, DocumentType = BankLineRules.DocumentType, OccurredAtUtc = DateTime.UtcNow.AddMinutes(-5),
        }, processed: true);
        await Validate(line, "BANK-COMISION", "-9");
        await Worker(before: true);

        await Reopen();
        await Worker();

        Assert.Equal([(bank, -9m), ("627", 9m)], (await Balances(BankLineRules.DocumentType, line)).OrderBy(b => b.Account, StringComparer.Ordinal));
        Assert.Equal(0, await Reversals(line));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PostingQueue WHERE SourceDocumentType = 'Finance.BankStatementLine' AND SourceDocumentId = @Id",
            new { Id = line }));
    }

    // ---------- Reevaluarea ----------

    [Fact]
    [Trait("Criteriu", "02.02-F4-A7")]
    [Trait("Criteriu", "02.02-F4-A9")]
    public async Task The_revaluation_entry_and_the_corrections_of_later_payments_leave_the_realized_difference_once()
    {
        var company = Database.FxCompanyId;
        await DefaultCostCenter(company);
        await Rate(new DateOnly(2024, 1, 31), 4.97m);
        var partner = await NewPartner();
        var supplier = await NewPartner();
        async Task<long> Register(IntegrationEvent invoice) => await InTransaction(sp => invoice is FacturaEmisa sale
            ? sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync(sale, Ct)
            : sp.GetRequiredService<InvoiceOpenItems>().RegisterAsync((FacturaFurnizorValidata)invoice, Ct), company);
        var issued = new DateOnly(2024, 1, 10);
        var invoice = await Register(new FacturaEmisa(Interlocked.Increment(ref sequence), partner, Unique("FV-"), issued, issued, "EUR", 4.95m, 1000m, 4950m, 0m, 0m, false, false,
            null, false, [new InvoiceDueDate(issued.AddDays(30), 1000m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = company });
        await Register(new FacturaFurnizorValidata(Interlocked.Increment(ref sequence), supplier, Unique("FF-"), issued, issued, "EUR", 4.95m, 2000m, 9900m, 0m, 0m, false, false,
            null, false, [new InvoiceDueDate(issued.AddDays(30), 2000m)], null, null, EInvoiceStatus.ReceivedFromSpv, null) { CompanyId = company });
        // Incasarea din februarie la 4,99: castig realizat 40 fata de 4.950.
        await InTransaction(sp => sp.GetRequiredService<ISettlementService>().RegisterPaymentAsync(new PaymentSettlementRequest(company, partner, PartnerRole.Customer,
            "Finance.CashDocument", Interlocked.Increment(ref sequence), "", Unique("CH-"), new DateOnly(2024, 2, 10), "EUR", 4.99m, 1000m, 4990m, false,
            [new SettlementTarget(invoice, null)], false), Ct), company);

        var run = await Send(new GetFxRevaluation(await Send(new GenerateFxRevaluation(2024, 1), companyId: company)), companyId: company);
        var validated = await Send(new ValidateFxRevaluation(run.Id, run.RowVersion), companyId: company);
        await Worker();

        // Reevaluarea (+20 pe client) si corectia incasarii ulterioare (-20) se sting: pe client ramane diferenta realizata, 40, nu 60.
        Assert.Equal([("401", -40m), ("4111", 20m), ("6651", 40m), ("7651", -20m)], await Balances("Finance.FxRevaluation", run.Id));
        Assert.Equal((40m, -40m), (await Balance(partner, "4111"), await Balance(supplier, "401")));

        await Send(new ReverseFxRevaluation(run.Id, validated.RowVersion), companyId: company);
        await Worker();
        Assert.Empty(await Balances("Finance.FxRevaluation", run.Id));
        Assert.Equal((40m, 0m), (await Balance(partner, "4111"), await Balance(supplier, "401")));
    }

    // ---------- Efectele comerciale ----------

    [Fact]
    [Trait("Criteriu", "02.02-C2-3.2")]
    [Trait("Criteriu", "02.02-F3-A10")]
    public async Task A_commercial_paper_reduces_the_partner_once_and_the_bank_line_closes_the_portfolio_account()
    {
        await DefaultCostCenter(Database.CompanyId);
        var customer = await NewPartner();
        var supplier = await NewPartner();
        Task<FinanceSaved> Paper(int partner, PaperDirection direction, string amount) => Send(new RegisterCommercialPaper(partner, direction, PaperKind.PromissoryNote,
            Unique("BO"), Unique(""), null, null, amount, "RON", Day.AddDays(-5), Day, null, []));

        // Primit si incasat prin extras: 5113 = 4111, apoi 5121 = 5113.
        var received = await Paper(customer, PaperDirection.Received, "1000");
        var (inLine, inBank) = await Line(1000m);
        await Validate(inLine, "BANK-INCASARE-EFECT", "1000", customer, $"EF:{received.Id}");
        // Emis si platit de banca la scadenta: 401 = 403, apoi 403 = 5121.
        var issued = await Paper(supplier, PaperDirection.Issued, "500");
        var (outLine, outBank) = await Line(-500m);
        await Validate(outLine, "BANK-PLATA-EFECT", "-500");
        await Worker();

        Assert.Equal([("4111", -1000m), ("5113", 1000m)], await Balances("Finance.CommercialPaper", received.Id));
        Assert.Equal([(inBank, 1000m), ("5113", -1000m)], (await Balances(BankLineRules.DocumentType, inLine)).OrderByDescending(b => b.Balance));
        Assert.Equal([("401", 500m), ("403", -500m)], await Balances("Finance.CommercialPaper", issued.Id));
        Assert.Equal([("403", 500m), (outBank, -500m)], (await Balances(BankLineRules.DocumentType, outLine)).OrderByDescending(b => b.Balance));
        Assert.Equal((-1000m, 500m), (await Balance(customer, "4111"), await Balance(supplier, "401")));

        // Refuzat: creanta revine intreaga, iar portofoliul se goleste.
        var refused = await Paper(customer, PaperDirection.Received, "300");
        await Send(new ChangeCommercialPaperStatus(refused.Id, PaperStatus.Refused, Day, null, null, null, null, "Lipsă disponibil", refused.RowVersion));
        await Worker();
        Assert.Empty(await Balances("Finance.CommercialPaper", refused.Id));
        Assert.Equal(-1000m, await Balance(customer, "4111"));
    }

    // ---------- Evenimentele trecute ----------

    [Fact]
    [Trait("Criteriu", "02.01-A8")]
    public async Task Past_events_without_an_entry_are_reopened_once_and_the_other_consumers_do_not_run_again()
    {
        const string taxes = "Erp.Finance.Infrastructure.Declarations.SettleTaxObligations";
        var partner = await NewPartner();
        EfectComercialModificat Paper(decimal amount) => new((int)Interlocked.Increment(ref sequence), 1, 1, 1, amount, partner, Day)
        {
            CompanyId = Database.CompanyId, AmountRon = amount,
        };
        var lost = Paper(100m);
        var postedNow = Paper(200m);
        var reversal = new DocumentTrezorerieStornat((int)Interlocked.Increment(ref sequence), (int)Interlocked.Increment(ref sequence), Day)
        {
            CompanyId = Database.CompanyId, DocumentType = "Finance.CashIn",
        };
        var receipt = new IncasareInregistrata(1, TreasuryAccountKind.Cash, "Finance.CashIn", (int)Interlocked.Increment(ref sequence), "DI", Day, null, null, "RON", 1m, 1m, 1m, [])
        {
            CompanyId = Database.CompanyId,
        };
        foreach (var evt in new IntegrationEvent[] { lost, postedNow, reversal, receipt })
        {
            await Enqueue(evt, processed: true);
        }

        await Query<int>("INSERT INTO core.InboxProcessed (EventId, Consumer) VALUES (@Id, @Consumer); SELECT 1;", new { Id = postedNow.EventId, Consumer = PostEvents.ConsumerName });
        // Returul se reia si dupa un aviz stornat; daca partea lui a iesit deja din 418, hotararea se ia la contare (ReturnCreditIntegrationTests).
        var returned = await Query<Guid>("""
            DECLARE @Id uniqueidentifier = NEWID();
            INSERT INTO core.Outbox (EventId, EventType, EventVersion, CompanyId, CorrelationId, Payload, OccurredAt, Status, ProcessedAt) VALUES
                (@Id, N'Erp.Sales.Contracts.ReturClientReceptionat', 1, @Company, NEWID(), N'{"deliveryNoteId":11}', SYSUTCDATETIME(), 1, SYSUTCDATETIME()),
                (NEWID(), N'Erp.Sales.Contracts.AvizStornat', 1, @Company, NEWID(), N'{"accounting":{"reversedDocumentId":11}}', SYSUTCDATETIME(), 1, SYSUTCDATETIME());
            SELECT @Id;
            """, new { Company = Database.CompanyId });

        await Reopen();

        Assert.Equal(((byte)0, true), await State(lost.EventId));
        Assert.Equal(((byte)0, true), await State(reversal.EventId));
        Assert.Equal(((byte)0, true), await State(returned));
        Assert.Equal(((byte)1, false), await State(postedNow.EventId));
        Assert.Equal(((byte)1, false), await State(receipt.EventId));
        Assert.Equal([taxes], await QueryList<string>("SELECT Consumer FROM core.InboxProcessed WHERE EventId = @Id", new { Id = reversal.EventId }));

        await Worker();
        await Reopen();
        await Worker();

        Assert.Equal([("4111", -100m), ("5113", 100m)], await Balances("Finance.CommercialPaper", lost.CommercialPaperId));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceEventId = @Id", new { Id = lost.EventId }));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceEventId = @Id", new { Id = postedNow.EventId }));
    }

    private Task<(byte Status, bool Waiting)> State(Guid eventId) => Query<(byte, bool)>(
        "SELECT Status, CAST(CASE WHEN ProcessedAt IS NULL AND NextAttemptAt IS NULL AND Attempts = 0 THEN 1 ELSE 0 END AS bit) FROM core.Outbox WHERE EventId = @Id",
        new { Id = eventId });

    /// <summary>Un mesaj pus direct in outbox, cu momentul din eveniment; <paramref name="processed"/> = incheiat de Worker-ul dinaintea lui R266.</summary>
    private Task Enqueue(IntegrationEvent evt, bool processed) => Query<int>("""
        INSERT INTO core.Outbox (EventId, EventType, EventVersion, CompanyId, CorrelationId, Payload, OccurredAt, Status, ProcessedAt, Attempts)
        VALUES (@EventId, @EventType, 1, @CompanyId, NEWID(), @Payload, SYSUTCDATETIME(), @Processed, CASE WHEN @Processed = 1 THEN SYSUTCDATETIME() END, 2);
        SELECT 1;
        """, new { evt.EventId, EventType = evt.GetType().FullName, evt.CompanyId, Payload = JsonSerializer.Serialize(evt, evt.GetType(), Json), Processed = processed });
}
