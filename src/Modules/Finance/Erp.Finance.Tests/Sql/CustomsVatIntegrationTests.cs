using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Application.Periods;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Periods;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain.Accounting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// TVA-ul de import in Finante (R211; 02.02 C4 3.1, 3.2, 3.4): declaratia vamala pe randurile formularului D300, declaratia fara nicio suma de contat (scutita, fara
/// taxe vamale) si coada „De contat”.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.02-C4-A2")]
public sealed class CustomsVatIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private const string DocumentType = "Purchasing.ImportCustomsDeclaration";
    private static long sequence = 978_000;

    public CustomsVatIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.TaxView, FinancePermissions.TaxPrepare, FinancePermissions.TaxGenerate, FinancePermissions.PeriodView,
            FinancePermissions.PeriodSoftClose, FinancePermissions.FiscalYearClose, FinancePermissions.JournalEntryView, FinancePermissions.PostingRetry,
            FinancePermissions.PostingIgnore]);

    [Fact]
    public async Task The_declarations_fill_the_rows_of_their_payment_mode_and_the_foreign_invoice_fills_none()
    {
        await Year();
        var supplier = await NewPartner("CN", 3, "Ningbo Test Co.");
        var day = new DateOnly(2026, 6, 10);
        Assert.True((await Post(Invoice(supplier, day, new SupplierInvoiceVatLine("A-IMP", "S21", 21, 5000, 0, 0)))).Posted);
        // Serviciul intracomunitar e pe aceleasi randuri 7 si 22 ca importul cu certificat de amanare (22 repeta randul 7).
        var eu = await NewPartner("DE", 2, "Beispiel GmbH");
        Assert.True((await Post(Invoice(eu, day, new SupplierInvoiceVatLine("A-IC-S", "S21", 21, 100, 21, 21)))).Posted);
        foreach (var (component, line, duty) in new (string?, SupplierInvoiceVatLine, decimal)[]
        {
            ("CustomsVatDeferred", new("A-IMP-AM", "S21", 21, 1100, 231, 231), 100), ("CustomsVat", new("A-IMP-S21", "S21", 21, 2000, 420, 420), 0),
            ("CustomsVat", new("A-IMP-S11", "R11", 11, 300, 33, 33), 0), (null, new("A-IMP-E", "E0", 0, 500, 0, 0), 40),
        })
        {
            var posted = await Post(Declaration(supplier, day, duty, component, line));
            Assert.True(posted.Posted, posted.Details);
        }

        var exempt = Declaration(supplier, day, 0m, null, new SupplierInvoiceVatLine("A-IMP-E", "E0", 0, 700, 0, 0));
        Assert.Equal((null, null), (await Post(exempt)) is var none ? (none.EntryId, none.Reason) : default);

        var june = (await Send(new GetAccountingPeriods())).Single(y => y.Year == 2026).Periods.Single(p => p.PeriodNo == 6);
        var closing = (await Send(new RunPeriodClose(june.Id))).Steps.Single(s => s.StepCode == "VAT_CLOSING");
        Assert.True(closing.Outcome == CloseCheckOutcome.Ok, string.Join(" | ", closing.Issues.Select(i => $"{i.DocumentRef} {i.Amount} {i.Message}")));

        var id = await Send(new CalculateTaxReturn("D300", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)));
        var version = await Send(new VerifyTaxReturn(id, (await Send(new GetTaxReturn(id))).RowVersion));
        await Query<int>("UPDATE fin.AccountingPeriod SET Status = 3 WHERE Id = @Id; SELECT 0;", new { june.Id });
        try
        {
            await Send(new GenerateTaxReturn(id, version));
        }
        finally
        {
            await Query<int>("UPDATE fin.AccountingPeriod SET Status = 1 WHERE Id = @Id; SELECT 0;", new { june.Id });
        }

        var file = await Send(new DownloadTaxReturnFile((await Send(new GetTaxReturn(id))).Files.Single().Id));
        var xml = System.Xml.Linq.XDocument.Load(new MemoryStream(file.Content)).Root!;
        string? Field(string name) => (string?)xml.Attribute(name);
        Assert.Equal(("1200", "252"), (Field("R7_1"), Field("R7_2")));
        Assert.Equal((Field("R7_1"), Field("R7_2")), (Field("R22_1"), Field("R22_2")));
        Assert.Equal(("2000", "420", "300", "33"), (Field("R24_1"), Field("R24_2"), Field("R25_1"), Field("R25_2")));
        Assert.Equal(("1200", null), (Field("R30_1"), Field("R30_2")));
        Assert.Equal(("252", "705"), (Field("R17_2"), Field("R31_2")));

        // Documentele randului: declaratia fara nota apare cu numarul ei, fara legatura spre o nota.
        var documents = await Send(new GetTaxReturnRowDocuments(id, "R30"));
        Assert.Equal([(false, "700.00"), (true, "500.00")], documents.Select(d => (d.EntryId is not null && d.EntryNumber is not null, d.BaseRon)));
        Assert.Equal(exempt.Payload.DocumentNumber, documents[0].DocumentNumber);
        Assert.Null(Assert.Single((await Send(new GetVatJournal(2026, 6, 2))).Rows, r => r.DocumentNumber == exempt.Payload.DocumentNumber).EntryId);
        // D394 si D390 nu declara importul: numai serviciul intracomunitar e in D390.
        Assert.Equal(["P"], (await Send(new GetTaxReturn(await Send(new CalculateTaxReturn("D390", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)))))).Lines
            .Select(l => l.RowCode).Distinct());
    }

    [Fact]
    public async Task A_declaration_without_amounts_waits_for_the_closed_month_is_registered_once_and_its_reversal_takes_it_back()
    {
        await Year();
        var supplier = await NewPartner("CN", 3, "Ningbo Test Co.");
        var request = Declaration(supplier, new DateOnly(2026, 7, 10), 0m, null, new SupplierInvoiceVatLine("A-IMP-E", "E0", 0, 700, 0, 0));
        var id = request.Payload.DocumentId;
        await Query<int>("UPDATE fin.AccountingPeriod SET Status = 3 WHERE CompanyId = @CompanyId AND StartDate = '2026-07-01'; SELECT 0;", new { Database.CompanyId });
        try
        {
            Assert.Equal(PostingFailureReason.ClosedPeriod, (await Post(request)).Reason);
        }
        finally
        {
            await Query<int>("UPDATE fin.AccountingPeriod SET Status = 1 WHERE CompanyId = @CompanyId AND StartDate = '2026-07-01'; SELECT 0;", new { Database.CompanyId });
        }

        // Stornarea sosita inainte asteapta declaratia ei din coada.
        var reversal = Reversal(request);
        Assert.Equal((PostingFailureReason.ClosedPeriod, "Documentul stornat așteaptă și el contarea; se rezolvă împreună."), (await Post(reversal)) is var p ? (p.Reason, p.Details) : default);
        Assert.Empty(await Bases(id));

        var waiting = (await InTransaction(sp => sp.GetRequiredService<IPostingStore>().DueAsync(new QueueFilter(Database.CompanyId), Ct))).ToDictionary(q => q.EventId);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            // A doua reincercare a aceluiasi rand gaseste coada inchisa si nu mai scrie nimic.
            var outcome = await InTransaction(sp => sp.GetRequiredService<PostingService>().RetryAsync(waiting[request.EventId], Ct));
            Assert.Equal((null, null), (outcome.EntryId, outcome.Reason));
            Assert.Equal([700m], await Bases(id));
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var outcome = await InTransaction(sp => sp.GetRequiredService<PostingService>().RetryAsync(waiting[reversal.EventId], Ct));
            Assert.Equal((null, null), (outcome.EntryId, outcome.Reason));
            Assert.Equal([700m, -700m], await Bases(id));
        }

        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.PostingQueue WHERE SourceDocumentId = @id AND Status = 1", new { id }));

        // Declaratia ignorata in coada nu e in registru, deci stornarea ei nu are ce lua inapoi.
        var ignored = Declaration(supplier, new DateOnly(2026, 7, 10), 0m, null, new SupplierInvoiceVatLine("A-IMP-E", "E0", 0, 900, 0, 0));
        Assert.Equal("Stornarea unei declarații vamale fără taxe și fără TVA nu are notă contabilă.", (await Post(Reversal(ignored))).Details);
        Assert.Empty(await Bases(ignored.Payload.DocumentId));
    }

    [Fact]
    public async Task A_declaration_without_its_vat_rows_or_with_other_vat_than_the_entry_waits_in_the_queue()
    {
        await Year();
        var supplier = await NewPartner("CN", 3, "Ningbo Test Co.");
        var day = new DateOnly(2026, 8, 10);
        var older = Declaration(supplier, day, 100m, "CustomsVat", new SupplierInvoiceVatLine("A-IMP-S21", "S21", 21, 1100, 231, 231));
        older = older with { Payload = older.Payload with { InvoiceVatLines = null } };
        var refused = await Post(older);
        Assert.Equal(PostingFailureReason.Unexpected, refused.Reason);
        Assert.Contains("fără TVA-ul pe tip de operațiune și cotă", refused.Details, StringComparison.Ordinal);

        var other = Declaration(supplier, day, 100m, "CustomsVatDeferred", new SupplierInvoiceVatLine("A-IMP-AM", "S21", 21, 1100, 231, 231));
        other = other with { Payload = other.Payload with { InvoiceVatLines = [new SupplierInvoiceVatLine("A-IMP-AM", "S21", 21, 1100, 230, 230)] } };
        Assert.Contains("(230,00 lei) diferă de TVA-ul din nota contabilă (231,00 lei)", (await Post(other)).Details, StringComparison.Ordinal);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceDocumentType = @DocumentType AND SourceDocumentId IN (@A, @B)",
            new { DocumentType, A = older.Payload.DocumentId, B = other.Payload.DocumentId }));
    }

    /// <summary>
    /// Declaratia cu taxe si TVA ignorata in coada nu e nici in contabilitate, nici in registru: stornarea ei nu scrie nota cu minus si nici randuri cu minus, ci iese
    /// din coada. Stornarea trece numai dupa ce declaratia nu mai asteapta.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task The_reversal_of_an_ignored_declaration_with_taxes_has_nothing_to_take_back()
    {
        await Year();
        var supplier = await NewPartner("CN", 3, "Ningbo Test Co.");
        var request = Declaration(supplier, new DateOnly(2026, 9, 10), 100m, "CustomsVat", new SupplierInvoiceVatLine("A-IMP-S21", "S21", 21, 1100, 231, 231));
        var id = request.Payload.DocumentId;
        var older = request with { Payload = request.Payload with { InvoiceVatLines = null } };
        Assert.Equal(PostingFailureReason.Unexpected, (await Post(older)).Reason);
        var reversal = Reversal(request);
        Assert.Equal((PostingFailureReason.Unexpected, "Documentul stornat așteaptă și el contarea; se rezolvă împreună."),
            (await Post(reversal)) is var p ? (p.Reason, p.Details) : default);

        var waiting = (await Send(new GetPostingQueue())).Where(q => q.SourceDocumentType == DocumentType && q.SourceDocumentId == id).ToDictionary(q => q.EventId);
        await Send(new IgnorePostingQueueItem(waiting[older.EventId].Id, "Înregistrată din nou", waiting[older.EventId].RowVersion));
        Assert.Equal(new PostingRetryDto(0, 0), await Send(new RetryPostingQueue(waiting[reversal.EventId].Id)));

        var closed = Assert.Single(await Send(new GetPostingQueue(2)), q => q.EventId == reversal.EventId);
        Assert.Equal(((long?)null, "Documentul stornat nu are notă contabilă de inversat."), (closed.ResolvedEntryId, closed.Details));
        Assert.Equal(0, await Entries(id));
        Assert.Empty(await Bases(id));
    }

    /// <summary>Stornarea ajunsa la contare cat declaratia e inca in outbox (contarea ei a picat trecator) o asteapta, apoi ii inverseaza nota si randurile.</summary>
    [Fact]
    [Trait("Criteriu", "02.02-C2-4.2")]
    public async Task The_reversal_waits_for_the_declaration_still_in_the_outbox()
    {
        await Year();
        var supplier = await NewPartner("CN", 3, "Ningbo Test Co.");
        var request = Declaration(supplier, new DateOnly(2026, 9, 11), 100m, "CustomsVat", new SupplierInvoiceVatLine("A-IMP-S21", "S21", 21, 1100, 231, 231));
        var id = request.Payload.DocumentId;
        await Query<int>("""
            INSERT INTO core.Outbox (EventId, EventType, EventVersion, CompanyId, CorrelationId, Payload, OccurredAt)
            VALUES (@EventId, N'Erp.Purchasing.Contracts.DVIValidat', 1, @CompanyId, NEWID(), @Payload, SYSUTCDATETIME());
            SELECT 0;
            """, new { request.EventId, Database.CompanyId, Payload = $$"""{"declarationId":{{id}}}""" });

        // Stornarea altei declaratii nu o asteapta pe aceasta.
        var other = Declaration(supplier, new DateOnly(2026, 9, 11), 100m, "CustomsVat", new SupplierInvoiceVatLine("A-IMP-S21", "S21", 21, 1100, 231, 231));
        Assert.Equal("Documentul stornat nu are notă contabilă de inversat.", (await Post(Reversal(other))).Details);

        var reversal = Reversal(request);
        Assert.Equal((PostingFailureReason.Unexpected, "Documentul stornat așteaptă și el contarea; se rezolvă împreună."),
            (await Post(reversal)) is var p ? (p.Reason, p.Details) : default);
        Assert.True((await Post(request)).Posted);
        await Query<int>("UPDATE core.Outbox SET Status = 1, ProcessedAt = SYSUTCDATETIME() WHERE EventId = @EventId; SELECT 0;", new { request.EventId });

        var waiting = Assert.Single(await Send(new GetPostingQueue()), q => q.EventId == reversal.EventId);
        Assert.Equal(new PostingRetryDto(1, 0), await Send(new RetryPostingQueue(waiting.Id)));
        Assert.Equal(2, await Entries(id));
        Assert.Equal([1100m, -1100m], await Bases(id));
    }

    /// <summary>Fara tranzactie, randul din coada s-ar inchide chiar daca registrul nu se mai scrie: apelul e refuzat, si direct, si prin procedura care o cheama (SP-03).</summary>
    [Fact]
    public async Task Closing_an_event_without_its_entry_outside_a_transaction_is_refused()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var direct = new SqlCommand("""
            DECLARE @Code int, @Message nvarchar(400);
            EXEC fin.usp_PostingQueue_CloseWithoutEntry @CompanyId = 1, @EventId = '00000000-0000-0000-0000-000000000001', @AccountingDate = '2026-09-10', @Details = N'x',
                @ErrorCode = @Code OUTPUT, @ErrorMessage = @Message OUTPUT;
            """, connection);
        Assert.Equal(51865, (await Assert.ThrowsAsync<SqlException>(() => direct.ExecuteNonQueryAsync(Ct))).Number);
        await using var register = new SqlCommand("""
            EXEC fin.usp_VatEntry_WriteWithoutEntry @CompanyId = 1, @EventId = '00000000-0000-0000-0000-000000000001', @SourceDocumentType = 'x', @SourceDocumentId = 1,
                @DocumentNumber = N'x', @DocumentDate = '2026-09-10', @Direction = 2, @ExigibilityDate = '2026-09-10', @Details = N'x', @Rows = N'[]';
            """, connection);
        Assert.Equal(51865, (await Assert.ThrowsAsync<SqlException>(() => register.ExecuteNonQueryAsync(Ct))).Number);
    }

    /// <summary>Numai randul fara TVA poate fi fara nota contabila: TVA-ul din registru trebuie sa fie si pe 4426 sau 4427.</summary>
    [Fact]
    public async Task A_register_row_with_vat_must_have_its_entry()
    {
        await Year();
        var supplier = await NewPartner("CN", 3, "Ningbo Test Co.");
        var request = Declaration(supplier, new DateOnly(2026, 9, 12), 0m, null, new SupplierInvoiceVatLine("A-IMP-E", "E0", 0, 700, 0, 0));
        Assert.Null((await Post(request)).EntryId);
        var refused = await Assert.ThrowsAsync<SqlException>(() => Query<int>(
            "UPDATE fin.VatEntry SET VatRon = 1 WHERE SourceDocumentType = @DocumentType AND SourceDocumentId = @DocumentId; SELECT 0;",
            new { DocumentType, request.Payload.DocumentId }));
        Assert.Equal(547, refused.Number);
        Assert.Contains("CK_VatEntry_WithoutEntry", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>Evenimentul DVIValidat, cum il trimit Achizitiile: taxele vamale, TVA-ul (componenta modului de plata; null = scutit) si randul din jurnal.</summary>
    private PostingRequest Declaration(int supplier, DateOnly date, decimal duty, string? vatComponent, SupplierInvoiceVatLine line)
    {
        var id = Interlocked.Increment(ref sequence);
        List<AccountingComponent> components = [];
        if (duty != 0m)
        {
            components.Add(new AccountingComponent("CustomsDuty", duty, duty) { PartnerId = supplier });
        }

        if (vatComponent is not null)
        {
            components.Add(new AccountingComponent(vatComponent, line.VatRon, line.VatRon) { PartnerId = supplier, OperationTypeCode = "A-IMP", VatCategory = "S" });
        }

        return new PostingRequest(Guid.NewGuid(), "DVIValidat", Database.CompanyId, new AccountingPayload(DocumentType, $"DVI-{id}", date, date, "RON", 1m, [], components)
        {
            SourceModule = "Purchasing", DocumentId = id, PartnerId = supplier, InvoiceVatLines = [line],
        });
    }

    /// <summary>Evenimentul DVIStornat al declaratiei: acelasi document, cu semn opus.</summary>
    private static PostingRequest Reversal(PostingRequest declaration) => declaration with
    {
        EventId = Guid.NewGuid(), EventType = "DVIStornat",
        Payload = declaration.Payload with
        {
            IsReversal = true, ReversedDocumentId = declaration.Payload.DocumentId,
            Components = [.. declaration.Payload.Components.Select(c => c with { Amount = -c.Amount, AmountRon = -c.AmountRon })],
            InvoiceVatLines = [.. declaration.Payload.InvoiceVatLines!.Select(l => l with { BaseRon = -l.BaseRon, VatRon = -l.VatRon, DeductibleVatRon = -l.DeductibleVatRon })],
        },
    };

    /// <summary>Factura furnizorului extern, fara TVA datorat lui; TVA-ul randului, daca are, e autolichidat (4426 = 4427).</summary>
    private PostingRequest Invoice(int partner, DateOnly date, SupplierInvoiceVatLine line)
    {
        var id = Interlocked.Increment(ref sequence);
        List<AccountingComponent> components = [new("Net", line.BaseRon, line.BaseRon), new("Total", line.BaseRon, line.BaseRon)];
        if (line.VatRon != 0m)
        {
            components.Add(new AccountingComponent("Vat", line.VatRon, line.VatRon) { VatCategory = "AE", OperationTypeCode = line.OperationTypeCode });
        }

        return new PostingRequest(Guid.NewGuid(), nameof(FacturaFurnizorValidata), Database.CompanyId,
            new AccountingPayload(FacturaFurnizorValidata.DocumentType, $"FF-{id}", date, date, "RON", 1m, line.VatRon != 0m ? ["ReverseCharge"] : [], components)
            {
                SourceModule = "Purchasing", DocumentId = id, PartnerId = partner, InvoiceVatLines = [line],
            });
    }

    private Task<PostingOutcome> Post(PostingRequest request) => InTransaction(sp => sp.GetRequiredService<PostingService>().PostAsync(request, Ct));

    private Task<IReadOnlyList<decimal>> Bases(long id) =>
        QueryList<decimal>("SELECT BaseRon FROM fin.VatEntry WHERE SourceDocumentType = @DocumentType AND SourceDocumentId = @id ORDER BY Id", new { DocumentType, id });

    private Task<int> Entries(long id) =>
        Query<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceDocumentType = @DocumentType AND SourceDocumentId = @id", new { DocumentType, id });

    private async Task Year()
    {
        if (await Query<int>("SELECT COUNT(*) FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND Year = 2026", new { Database.CompanyId }) == 0)
        {
            await Send(new CreateFiscalYear(2026));
        }

        var center = await Query<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', @Code, N'Import', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Database.CompanyId, Code = "IMP" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant() });
        await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM fin.CompanySetting WHERE CompanyId = @CompanyId AND Code = @Code)
                INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@CompanyId, @Code, @Value, 1);
            SELECT 0;
            """, new { Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }
}
