using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Darea in folosinta (02.15 M6 3.1; pasul M6.1): OBF-BC din bonul de consum asteapta primitorii (lista „De dat in folosinta”, 65751), o linie se
/// imparte intre primitori, validarea creeaza pozitiile si miscarile, iar nota 8035 e in partida simpla (in afara bilantului); OBF-INI nu are nota,
/// cu numere individuale OB pe bucata; articolul ne-obiect de inventar (65753) si angajatul plecat (65752) sunt refuzate.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InUseIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Date = new(2026, 12, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Location() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'OB-CJ')
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'OB-CJ', N'Birou Cluj, etaj 1', 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'OB-CJ';
        """, new { Database.CompanyId });

    /// <summary>Un articol al catalogului (ItemType 9 = obiect de inventar, 1 = marfa).</summary>
    private Task<int> Item(string code, string name, byte type) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Item WHERE Code = @Code)
        BEGIN
            DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
            SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, @Name, @Type, @Set, @Uom, @Vat, 1, 1);
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (SCOPE_IDENTITY(), @Uom, 1);
        END;
        SELECT Id FROM core.Item WHERE Code = @Code;
        """, new { Code = code, Name = name, Type = type });

    private async Task<SavedInUseIssue> StockDraft(long sourceId, int item, decimal quantity, decimal unit)
    {
        SavedInUseIssue? saved = null;
        var tx = await Transaction("OBF-BC");
        await InTransaction(async sp => saved = await sp.GetRequiredService<IInUseIssueStore>().SaveAsync(new InUseIssueRecord(null, Database.CompanyId, tx,
            Date, sourceId, "BC 7712", true, null, [new InUseIssueLineRecord(1, 501, item, null, quantity, unit, quantity * unit, null, null, null, null)],
            null), Database.AdminId, Ct));
        return saved!;
    }

    private async Task Post(long issueId)
    {
        var payloads = await QueryList<string>("""
            SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ObiectInventarDatInFolosinta' AND Payload LIKE @Id ORDER BY Id
            """, new { Id = $"%\"inUseIssueId\":{issueId},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<ObiectInventarDatInFolosinta>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.InUseIssue' AND SourceDocumentId = @Id
            """, new { Id = issueId }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(long issueId) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.InUseIssue' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = issueId });

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public async Task The_issue_from_the_stock_issue_waits_for_receivers_and_posts_8035_single_entry_outside_the_balance()
    {
        Allow();
        var monitor = await Item("MON-P2425", "Monitor Dell P2425", 9);
        var admin = await Admin();
        var location = await Location();
        var saved = await StockDraft(900_001, monitor, 3m, 1_240m);

        // Fara primitor: in lista „De dat in folosinta”; validarea e refuzata (65751).
        var pending = await Send(new GetInUseIssues(Pending: true));
        Assert.Contains(pending, x => x.Id == saved.Id && x.PendingCount == 1 && x.Amount == "3720.00");
        var draft = await Send(new GetInUseIssue(saved.Id));
        Assert.True(draft.PostsOffBalance);
        Assert.Equal("FA_INUSE_RECEIVER_REQUIRED", await Error(() => Send(new ValidateInUseIssue(draft.Id, draft.RowVersion))));

        // Linia bonului se imparte: un monitor la persoana, doua in sala (locatia); cantitatea trebuie sa insumeze bonul.
        Assert.Equal(InUseErrorCodes.Invalid, await Error(() => Send(new SaveInUseIssue(draft.Id, Date, null,
            [new InUseIssueLineInput(1, 501, monitor, null, 2m, 0m, admin, null, null, null)], draft.RowVersion))));
        var split = await Send(new SaveInUseIssue(draft.Id, Date, null,
            [new InUseIssueLineInput(1, 501, monitor, null, 1m, 0m, admin, location, null, null),
             new InUseIssueLineInput(2, 501, monitor, null, 2m, 0m, null, location, null, null)], draft.RowVersion));
        draft = await Send(new GetInUseIssue(split.Id));
        Assert.Equal([("1", "1240.00"), ("2", "2480.00")], draft.Lines.Select(l => (l.Quantity, l.Amount)));
        Assert.All(draft.Lines, l => Assert.Equal("1240", l.UnitValue));

        await Send(new ValidateInUseIssue(draft.Id, draft.RowVersion));
        var issued = await Send(new GetInUseIssue(draft.Id));
        Assert.Equal((byte)3, issued.Status);
        Assert.StartsWith("OBF", issued.Number, StringComparison.Ordinal);
        Assert.Equal([("1", "1240.00"), ("2", "2480.00")], issued.Records.Select(r => (r.Quantity, r.Value)));
        Assert.All(issued.Records, r => Assert.Null(r.IndividualNumber));

        var page = await Send(new GetInUseRecords(Date, LocationId: location));
        Assert.Equal(2, page.Rows.Count(r => r.IssueId == issued.Id));
        Assert.Equal(1, (await Send(new GetInUseRecords(Date, EmployeeId: admin))).Rows.Count(r => r.IssueId == issued.Id));
        Assert.DoesNotContain((await Send(new GetInUseRecords(Date.AddDays(-1), LocationId: location))).Rows, r => r.IssueId == issued.Id);

        // Plan 5.1 (E9): seria pozitiei, cautata dupa prefix fara majuscule; golul o sterge; pozitia inexistenta (65015).
        var serialized = page.Rows.First(r => r.IssueId == issued.Id).Id;
        Assert.Equal("SN-OB-4471", (await Send(new SetInUseSerialNumber(serialized, "  SN-OB-4471 "))).SerialNumber);
        Assert.Equal([serialized], (await Send(new GetInUseRecords(Date, Search: "sn-ob-44"))).Rows.Select(r => r.Id));
        Assert.Equal("SN-OB-4471", (await Send(new GetInUseRecords(Date, LocationId: location))).Rows.Single(r => r.Id == serialized).SerialNumber);
        Assert.Null((await Send(new SetInUseSerialNumber(serialized, " "))).SerialNumber);
        Assert.Empty((await Send(new GetInUseRecords(Date, Search: "SN-OB-44"))).Rows);
        Assert.Equal("FA_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SetInUseSerialNumber(long.MaxValue, "X")))).Code);

        // Plan 5.1 (E9b): etichetele pozitiilor in formatul mijloacelor fixe (codul articolului, pozitia nu are numar individual), ZPL; pozitia straina (65015).
        Permissions.Add(FixedAssetsPermissions.LabelPrint);
        var zpl = await Send(new PrintInUseLabels([serialized], LabelOutput.Zpl, 2));
        Assert.Equal("text/plain; charset=utf-8", zpl.ContentType);
        Assert.Contains("^XA", System.Text.Encoding.UTF8.GetString(zpl.Content), StringComparison.Ordinal);
        Assert.Equal("FA_NOT_FOUND", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new PrintInUseLabels([serialized, long.MaxValue])))).Code);

        // Nota 8035 numai pe debit (partida simpla); Finantele o accepta desi nu e echilibrata.
        await Post(issued.Id);
        Assert.Equal([("8035", 3_720m, 0m)], await Entries(issued.Id));

        // D406 (plan 5.4, 13.12.2026): postarile in partida simpla din clasa 8 nu intra in registrul notelor nici in totaluri; contul 8035 ramane in
        // nomenclatorul conturilor, cu soldurile.
        var (entry, journal) = await Query<(long, int)>("SELECT Id, JournalId FROM fin.JournalEntry WHERE SourceDocumentType = N'FixedAssets.InUseIssue' AND SourceDocumentId = @Id",
            new { Id = issued.Id });
        await InTransaction(async sp =>
        {
            var saft = sp.GetRequiredService<Erp.Finance.Application.Declarations.ISaftStore>();
            var month = new DateOnly(Date.Year, Date.Month, 1);
            var end = month.AddMonths(1).AddDays(-1);
            Assert.DoesNotContain(await saft.LedgerPageAsync(Database.CompanyId, journal, month, end, 0, 0, int.MaxValue, Ct), l => l.EntryId == entry);
            var parts = await saft.SegmentsAsync(Database.CompanyId, month, end, int.MaxValue, Ct);
            Assert.All(parts, p => Assert.Equal(p.TotalDebit, p.TotalCredit));
            var summary = await saft.SummaryAsync(Database.CompanyId, month, end, Ct);
            Assert.Equal((parts.Sum(p => p.Entries), summary.TotalDebit), (summary.Entries, summary.TotalCredit));
            Assert.Contains((await saft.MasterDataAsync(Database.CompanyId, month, end, Ct)).Accounts, a => a.Code == "8035");
        });

        // Darea validata nu se mai anuleaza (65750).
        Assert.Equal("FA_INUSE_STATUS", await Error(() => Send(new CancelInUseIssue(issued.Id, issued.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "R222")]
    public async Task An_item_name_with_a_percent_sign_is_kept_in_the_refusal_message()
    {
        Allow();
        var shirt = await Item("TRI-B100", "Tricou bumbac 100%", 9);
        var draft = await Send(new GetInUseIssue((await StockDraft(900_222, shirt, 1m, 60m)).Id));

        var error = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateInUseIssue(draft.Id, draft.RowVersion)));

        Assert.Equal("FA_INUSE_RECEIVER_REQUIRED", error.Code);
        Assert.Equal("Linia 1 (Tricou bumbac 100%) nu are persoana primitoare și nici locația.", error.Message);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A1")]
    public async Task The_opening_issue_has_no_note_gets_individual_numbers_and_refuses_other_items_and_departed_employees()
    {
        Allow();
        var chair = await Item("SC-KIN-6000", "Scaun ergonomic Kinnarps 6000", 9);
        var goods = await Item("MARFA-OB-T", "Marfă de test", 1);
        var admin = await Admin();
        var opening = await Transaction("OBF-INI");
        var departed = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = N'ana.plecata')
                INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, HireDate, LeaveDate, IsActive, CreatedBy)
                VALUES (@CompanyId, N'ana.plecata', N'Ana', N'Plecată', '2020-01-01', '2026-06-30', 0, 1);
            SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = N'ana.plecata';
            """, new { Database.CompanyId });

        // OBF-BC nu se creeaza manual; articolul care nu e obiect de inventar e refuzat (65753).
        Assert.Equal(InUseErrorCodes.Invalid, await Error(async () => await Send(new CreateInUseIssue(await Transaction("OBF-BC"), Date, null,
            [new InUseIssueLineInput(1, null, chair, null, 1m, 10m, admin, null, null, null)]))));
        Assert.Equal("FA_INUSE_ITEM_NOT_OB", await Error(() => Send(new CreateInUseIssue(opening, Date, null,
            [new InUseIssueLineInput(1, null, goods, null, 1m, 10m, admin, null, null, null)]))));

        // Angajatul plecat la data darii: refuzat la validare (65752); ciorna se anuleaza.
        var gone = await Send(new CreateInUseIssue(opening, Date, null, [new InUseIssueLineInput(1, null, chair, null, 1m, 1_450m, departed, null, null, null)]));
        Assert.Equal("FA_INUSE_PERSON_INACTIVE", await Error(() => Send(new ValidateInUseIssue(gone.Id, gone.RowVersion))));
        await Send(new CancelInUseIssue(gone.Id, gone.RowVersion));
        Assert.Equal((byte)9, (await Send(new GetInUseIssue(gone.Id))).Status);

        // Cu numere individuale: 3 scaune = 3 pozitii OB, cu valoarea rotunjita si diferenta pe ultima; fara nota.
        await Execute("UPDATE fa.FixedAssetSettings SET InUseIndividualNumbers = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        try
        {
            Assert.Equal("FA_INUSE_INDIVIDUAL_QTY", await Error(async () =>
            {
                var half = await Send(new CreateInUseIssue(opening, Date, null, [new InUseIssueLineInput(1, null, chair, null, 1.5m, 10m, admin, null, null, null)]));
                await Send(new ValidateInUseIssue(half.Id, half.RowVersion));
            }));
            var saved = await Send(new CreateInUseIssue(opening, Date, "Preluare inițială",
                [new InUseIssueLineInput(1, null, chair, null, 3m, 333.333333m, admin, null, null, null)]));
            var draft = await Send(new GetInUseIssue(saved.Id));
            Assert.False(draft.PostsOffBalance);
            Assert.Equal("1000.00", draft.Amount);
            // Fara balanta de deschidere in baza de test: preluarea se confirma cu motivul diferentei fata de 8035 (65790, M6.4).
            await Send(new ValidateInUseIssue(draft.Id, draft.RowVersion, "Balanța de deschidere vine ulterior"));
            var issued = await Send(new GetInUseIssue(draft.Id));
            Assert.Equal(["333.33", "333.33", "333.34"], issued.Records.Select(r => r.Value));
            Assert.All(issued.Records, r => Assert.Matches("^OB [0-9]{6}$", r.IndividualNumber!));
            Assert.Equal(3, issued.Records.Select(r => r.IndividualNumber).Distinct().Count());

            var payload = await Query<string>("""
                SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.ObiectInventarDatInFolosinta' AND Payload LIKE @Id ORDER BY Id
                """, new { Id = $"%\"inUseIssueId\":{issued.Id},%" });
            var evt = JsonSerializer.Deserialize<ObiectInventarDatInFolosinta>(payload, Json)!;
            Assert.Null(evt.Accounting);
            Assert.Equal(3, evt.Positions.Count);
        }
        finally
        {
            await Execute("UPDATE fa.FixedAssetSettings SET InUseIndividualNumbers = 0 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        }
    }
}
