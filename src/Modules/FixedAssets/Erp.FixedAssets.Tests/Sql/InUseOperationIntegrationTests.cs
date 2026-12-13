using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Periods;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Erp.FixedAssets.Infrastructure.InUse;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Miscarile si iesirile din folosinta (02.15 M6 3.2, 3.3, 4.4; pasul M6.3, M6-A3): transferul partial imparte pozitia (65751, 65754), restituirea
/// cere locatia de depozitare a obiectelor folosite, casarea cere comisia (65770) si da nota „8035” credit, lipsa imputata „4282 = 7581” fara TVA cu
/// imputarea; transferul nu schimba evidenta totala; stornarea e refuzata dupa o miscare ulterioara (65780), iar darea nu se mai storneaza dupa transfer.
/// Evidenta pentru concordanta IN_USE urmeaza pozitiile.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InUseOperationIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Date = new(2026, 12, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue, FixedAssetsPermissions.InUseTransfer,
        FixedAssetsPermissions.InUseReturn, FixedAssetsPermissions.InUseWriteOff]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Employee(string no, string first, string last) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No)
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, HireDate, IsActive, CreatedBy)
            VALUES (@CompanyId, @No, @First, @Last, '2020-01-01', 1, 1);
        SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No;
        """, new { Database.CompanyId, No = no, First = first, Last = last });

    private Task<int> Location(string code, string name, bool storage) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, IsInUseStorage, CreatedBy) VALUES (@CompanyId, @Code, @Name, 1, @Storage, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code, Name = name, Storage = storage });

    private Task<int> Item(string name) => Query<int>("""
        DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, @Name, 9, @Set, @Uom, @Vat, 1, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        SELECT @Item;
        """, new { Code = "OBM-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name });

    /// <summary>Darea initiala (OBF-INI) validata: o pozitie cu cantitatea si valoarea date, la persoana.</summary>
    private Task<int> CostCenter() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-OB')
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-OB', N'Birouri', 1);
        SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-OB';
        """, new { Database.CompanyId });

    private async Task<(long IssueId, long RecordId)> Issued(int item, decimal quantity, decimal unit, int employee, int? costCenter = null)
    {
        var saved = await Send(new CreateInUseIssue(await Transaction("OBF-INI"), Date, null,
            [new InUseIssueLineInput(1, null, item, null, quantity, unit, employee, null, costCenter, null)]));
        await Send(new ValidateInUseIssue(saved.Id, saved.RowVersion, "Fără balanță de deschidere în test"));
        return (saved.Id, (await Send(new GetInUseIssue(saved.Id))).Records.Single().Id);
    }

    private Task<(decimal Quantity, decimal Value)> Balance(long recordId) => Query<(decimal, decimal)>("""
        SELECT ISNULL(SUM(QuantityDelta), 0), ISNULL(SUM(ValueDelta), 0) FROM fa.InUseMovement WHERE InUseRecordId = @Id
        """, new { Id = recordId });

    private async Task<SavedInUseOperation> Operation(string transaction, params InUseOperationLineInput[] lines) =>
        await Send(new CreateInUseOperation(await Transaction(transaction), Date, "Test", null, lines));

    private async Task<InUseOperationDto> Validated(SavedInUseOperation saved)
    {
        await Send(new ValidateInUseOperation(saved.Id, saved.RowVersion));
        return await Send(new GetInUseOperation(saved.Id));
    }

    private async Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Posted(long operationId)
    {
        var payloads = await QueryList<string>("""
            SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ObiectInventarScosDinFolosinta' AND Payload LIKE @Id ORDER BY Id
            """, new { Id = $"%\"inUseOperationId\":{operationId},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<ObiectInventarScosDinFolosinta>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.InUseWriteOff' AND SourceDocumentId = @Id
            """, new { Id = operationId }));
        return await QueryList<(string, decimal, decimal)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.InUseWriteOff' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = operationId });
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A3")]
    public async Task With_the_person_analytic_the_transfer_moves_8035_from_the_old_holder_to_the_new_one()
    {
        Allow();
        var admin = await Admin();
        var ioana = await Employee("ob.ioana", "Ioana", "Rus");
        var monitor = await Item("Monitor Dell P2725");
        var (_, record) = await Issued(monitor, 1m, 500m, admin);
        await Execute("UPDATE fa.FixedAssetSettings SET InUsePersonAnalytics = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        try
        {
            var transfer = await Validated(await Operation("OBT-MAN", new InUseOperationLineInput(1, record, 1m, ToEmployeeId: ioana)));
            var payload = Assert.Single(await QueryList<string>("""
                SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.ObiectInventarMutat' AND Payload LIKE @Id
                """, new { Id = $"%\"inUseOperationId\":{transfer.Id},%" }));
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<ObiectInventarMutat>(payload, Json)!, Ct));

            Assert.Empty(await QueryList<string>("""
                SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.InUseTransfer' AND SourceDocumentId = @Id
                """, new { Id = transfer.Id }));
            var lines = await QueryList<(string Account, int? Employee, decimal Debit, decimal Credit)>("""
                SELECT g.Code, l.EmployeeId, l.DebitRon, l.CreditRon
                FROM fin.JournalLine AS l
                JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
                JOIN fin.GlAccount AS g ON g.Id = l.AccountId
                WHERE e.SourceDocumentType = N'FixedAssets.InUseTransfer' AND e.SourceDocumentId = @Id
                ORDER BY l.DebitRon
                """, new { Id = transfer.Id });
            Assert.Equal([("8035", (int?)admin, 0m, 500m), ("8035", (int?)ioana, 500m, 0m)], lines);

            // Soldul 8035 pe persoana, citit de comparatia preluarii initiale (65790), are si liniile fara gestiune.
            IReadOnlyList<LedgerEmployeeBalance> balances = [];
            await InTransaction(async sp => balances = await sp.GetRequiredService<ISubledgerLedgerQuery>()
                .GetEmployeeBalancesAsync(Database.CompanyId, Date, ["InventoryObjectInUse"], Ct));
            Assert.Equal(500m, balances.Single(b => b.EmployeeId == ioana).Amount);
        }
        finally
        {
            await Execute("UPDATE fa.FixedAssetSettings SET InUsePersonAnalytics = 0 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A3")]
    public async Task A_partial_transfer_splits_the_position_and_the_return_goes_to_the_used_objects_storage_without_changing_the_total()
    {
        Allow();
        var admin = await Admin();
        var mihnea = await Employee("ob.mihnea", "Mihnea", "Pavel");
        var office = await Location("OB-SALA", "Sala de ședințe", storage: false);
        var storage = await Location("OB-MAG", "Magazie obiecte folosite Cluj", storage: true);
        var monitor = await Item("Monitor Dell P2425");
        var (issueId, record) = await Issued(monitor, 3m, 333.333333m, admin);
        var provider = new Func<Task<decimal>>(async () =>
        {
            decimal total = 0;
            await InTransaction(async sp => total = (await ActivatorUtilities.CreateInstance<InUseSubledgerBalanceProvider>(sp)
                .GetBalancesAsync(Database.CompanyId, Date, Ct)).Sum(b => b.Amount));
            return total;
        });
        var before = await provider();

        // Fara primitor (65751); peste cantitatea pozitiei (65754).
        Assert.Equal("FA_INUSE_RECEIVER_REQUIRED", await Error(async () => await Validated(await Operation("OBT-MAN", new InUseOperationLineInput(1, record, 1m)))));
        Assert.Equal("FA_INUSE_QTY_EXCEEDS", await Error(async () =>
            await Validated(await Operation("OBT-MAN", new InUseOperationLineInput(1, record, 4m, ToEmployeeId: mihnea)))));

        // Un monitor la Mihnea Pavel in sala: pozitia sursa ramane cu 2 si 666,67, cea noua are 1 si 333,33.
        // Plan 5.1 (E9): seria trece pe pozitia noua.
        await Send(new SetInUseSerialNumber(record, "SN-MON-01"));
        var transfer = await Validated(await Operation("OBT-MAN", new InUseOperationLineInput(1, record, 1m, ToEmployeeId: mihnea, ToLocationId: office)));
        Assert.Equal((byte)3, transfer.Status);
        Assert.StartsWith("OBT", transfer.Number, StringComparison.Ordinal);
        var moved = transfer.Lines.Single();
        Assert.Equal("333.33", moved.Value);
        Assert.Equal((2m, 666.67m), await Balance(record));
        Assert.Equal((1m, 333.33m), await Balance(moved.NewRecordId!.Value));
        Assert.Contains((await Send(new GetInUseRecords(Date, EmployeeId: mihnea))).Rows,
            r => r.Id == moved.NewRecordId && r.IssueId == issueId && r.SerialNumber == "SN-MON-01");
        Assert.Equal(before, await provider());

        // Darea nu se mai storneaza dupa transfer (65780; serviciul apelat direct, fara maparea erorilor din pipeline).
        Assert.Equal(65780, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(async () =>
            await InTransaction(async sp => await sp.GetRequiredService<InUseIssueService>()
                .ReverseAsync((await sp.GetRequiredService<IInUseIssueStore>().GetAsync(Database.CompanyId, issueId, Ct))!, Date, "Test", Ct)))).Number);

        // Restituirea la o locatie care nu e de depozitare e refuzata; la magazie, cu starea, fara persoana.
        Assert.Equal(InUseErrorCodes.Invalid, await Error(() => Operation("OBR-MAN", new InUseOperationLineInput(1, moved.NewRecordId.Value, 1m,
            ToLocationId: office, Condition: 2))));
        var back = await Validated(await Operation("OBR-MAN", new InUseOperationLineInput(1, moved.NewRecordId.Value, 1m, ToLocationId: storage,
            Condition: 2)));
        var stored = back.Lines.Single().NewRecordId!.Value;
        Assert.Equal((1m, 333.33m), await Balance(stored));
        Assert.Contains((await Send(new GetInUseRecords(Date, LocationId: storage))).Rows, r => r.Id == stored && r.EmployeeId is null);
        Assert.Equal(before, await provider());

        // Transferul nu se storneaza dupa restituirea pozitiei primite (65780); restituirea da, apoi transferul.
        Assert.Equal("FA_INUSE_REVERSE_BLOCKED", await Error(() => Send(new ReverseInUseOperation(transfer.Id, Date, "Greșit", transfer.RowVersion))));
        await Send(new ReverseInUseOperation(back.Id, Date, "Greșit", back.RowVersion));
        await Send(new ReverseInUseOperation(transfer.Id, Date, "Greșit", (await Send(new GetInUseOperation(transfer.Id))).RowVersion));
        Assert.Equal((3m, 1_000m), await Balance(record));
        Assert.Equal((byte)8, (await Send(new GetInUseOperation(transfer.Id))).Status);

        // Documentele ulterioare stornate nu mai blocheaza: darea se storneaza, pozitiile-copil raman goale.
        await InTransaction(async sp => await sp.GetRequiredService<InUseIssueService>()
            .ReverseAsync((await sp.GetRequiredService<IInUseIssueStore>().GetAsync(Database.CompanyId, issueId, Ct))!, Date, "Test", Ct));
        Assert.Equal((0m, 0m), await Balance(record));
        Assert.Equal((0m, 0m), await Balance(moved.NewRecordId.Value));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A3")]
    public async Task The_write_off_needs_the_committee_and_credits_8035_and_the_charged_shortage_posts_4282_7581_without_vat()
    {
        Allow();
        var admin = await Admin();
        var chair = await Item("Scaun ergonomic");
        var (_, record) = await Issued(chair, 2m, 900m, admin, await CostCenter());

        // Casarea fara comisie (65770); cu comisie: o bucata scoasa din folosinta, nota „8035” credit 900.
        var draft = await Operation("OBC-MAN", new InUseOperationLineInput(1, record, 1m));
        Assert.Equal("FA_INUSE_COMMITTEE_REQUIRED", await Error(() => Send(new ValidateInUseOperation(draft.Id, draft.RowVersion))));
        var withCommittee = await Send(new SaveInUseOperation(draft.Id, Date, "Uzură", null, [new InUseOperationLineInput(1, record, 1m)],
            [new DisposalMemberInput(admin, true, "Președinte")], draft.RowVersion));
        var writeOff = await Validated(withCommittee);
        Assert.Equal((1m, 900m), await Balance(record));
        Assert.Equal([("8035", 0m, 900m)], await Posted(writeOff.Id));
        Erp.Pdf.PdfSetup.Configure(null);
        var pdf = await Send(new PrintInUseOperation(writeOff.Id));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.True(pdf.Content.Length > 1000);

        // Lipsa imputata angajatului: „8035” credit 900 si „4282 = 7581” 1.100 fara TVA; evenimentul imputarii.
        Assert.Equal(InUseErrorCodes.Invalid, await Error(async () => await Validated(await Operation("OBC-LIP",
            new InUseOperationLineInput(1, record, 1m, Treatment: 1)))));
        var shortage = await Validated(await Operation("OBC-LIP", new InUseOperationLineInput(1, record, 1m, Treatment: 1, ChargeEmployeeId: admin,
            ChargeAmount: 1_100m, DecisionRef: "Decizia 12/2026")));
        Assert.Equal((0m, 0m), await Balance(record));
        Assert.Equal([("4282", 1_100m, 0m), ("7581", 0m, 1_100m), ("8035", 0m, 900m)], await Posted(shortage.Id));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%.ImputareObiectInventarInregistrata' AND Payload LIKE @Id
            """, new { Id = $"%\"inUseOperationId\":{shortage.Id},%" }));

        // Pozitia golita nu mai poate fi casata (65754); stornarea lipsei o readuce.
        Assert.Equal("FA_INUSE_QTY_EXCEEDS", await Error(async () =>
            await Validated(await Send(new CreateInUseOperation(await Transaction("OBC-MAN"), Date, null, null, [new InUseOperationLineInput(1, record, 1m)],
                [new DisposalMemberInput(admin, true, null)])))));
        await Send(new ReverseInUseOperation(shortage.Id, Date, "Găsit", shortage.RowVersion));
        Assert.Equal((1m, 900m), await Balance(record));

        // Pozitia fara centru de cost: venitul din imputare (7581) ia centrul de cost ales pe linie (plan 5.1); pe lipsa neimputabila e refuzat (65756).
        var costCenter = await CostCenter();
        var (_, bare) = await Issued(await Item("Lampă de birou"), 1m, 150m, admin);
        Assert.Equal(InUseErrorCodes.Invalid, await Error(() => Operation("OBC-LIP", new InUseOperationLineInput(1, bare, 1m, ToCostCenterId: costCenter,
            Treatment: 2))));
        var charged = await Validated(await Operation("OBC-LIP", new InUseOperationLineInput(1, bare, 1m, ToCostCenterId: costCenter, Treatment: 1,
            ChargeEmployeeId: admin, ChargeAmount: 200m)));
        Assert.Equal([("4282", 200m, 0m), ("7581", 0m, 200m), ("8035", 0m, 150m)], await Posted(charged.Id));
        Assert.Equal(costCenter, await Query<int?>("""
            SELECT l.CostCenterId FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.InUseWriteOff' AND e.SourceDocumentId = @Id AND g.Code = N'7581'
            """, new { Id = charged.Id }));
    }
}
