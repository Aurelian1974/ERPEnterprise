using Dapper;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Data;
using Erp.Core.Infrastructure.Documents;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// Baza pentru tranzactii si legaturi (02.01, 3.6): firmele 5 si 6, administratorul, achizitorul (STANDARD pe firma 5) si auditorul (AUDITOR pe
/// firma 5), plus tranzactiile de test pe comportamentele achizitiilor (A1 3.2), cu sursele lor.
/// </summary>
public sealed class DocumentLinkDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int BuyerId { get; private set; }

    public int AuditorId { get; private set; }

    public IReadOnlyDictionary<string, int> Types { get; private set; } = new Dictionary<string, int>();

    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        databaseName = $"ERP_IT_LINK_{Guid.NewGuid():N}"[..20].ToUpperInvariant();
        ConnectionString = await sql.CreateErpDatabaseAsync(databaseName, CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        await connection.ExecuteAsync("""
            SET IDENTITY_INSERT core.Company ON;
            INSERT INTO core.Company (Id, Code, Name, FiscalCode, VatPayer, TradeRegisterNo, ShareCapital, Address, City, CountyCode,
                CountryCode, DefaultPrecisionPolicyId, CreatedBy)
            SELECT v.Id, v.Code, v.Name, v.FiscalCode, 1, N'J40/1/2020', 200, N'Str. Test 1', N'București', N'B', 'RO', p.Id, 1
            FROM (VALUES (5, N'IT5', N'Firma IT 5', N'5000005'), (6, N'IT6', N'Firma IT 6', N'6000006')) AS v (Id, Code, Name, FiscalCode)
            CROSS JOIN core.PrecisionPolicy AS p
            WHERE p.Code = N'STANDARD';
            SET IDENTITY_INSERT core.Company OFF;
            """);
        var users = (await connection.QueryAsync<(string UserName, int Id)>("""
            DECLARE @Ids TABLE (Id int, UserName nvarchar(50));
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, CreatedBy)
            OUTPUT inserted.Id, inserted.UserName INTO @Ids
            VALUES (NEWID(), N'admin.dl', N'Admin', 1, 1, 1), (NEWID(), N'laura.vasile', N'Laura Vasile', 1, 1, 1),
                   (NEWID(), N'auditor.dl', N'Auditor', 1, 1, 1);
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT i.Id, r.Id, a.CompanyId, 1
            FROM (VALUES (N'admin.dl', N'ADMIN', NULL), (N'laura.vasile', N'STANDARD', 5), (N'auditor.dl', N'AUDITOR', 5)) AS a (UserName, RoleCode, CompanyId)
            JOIN @Ids AS i ON i.UserName = a.UserName
            JOIN core.Role AS r ON r.Code = a.RoleCode;
            SELECT UserName, Id FROM @Ids;
            """)).ToDictionary(u => u.UserName, u => u.Id);
        AdminId = users["admin.dl"];
        BuyerId = users["laura.vasile"];
        AuditorId = users["auditor.dl"];

        // Code, CompanyId, DocumentType, Behavior, Mode, Group, Tolerance, Limits, SourceType, AllowedStatuses (3 Trimisa, 4 Confirmata)
        Types = (await connection.QueryAsync<(string Code, int Id)>("""
            -- Tranzactiile livrate ale Achizitiilor (seed purch) se scot: testele Nucleului isi definesc propriile tranzactii, cu aceleasi coduri.
            DELETE s FROM core.TransactionTypeSource AS s JOIN core.TransactionType AS t ON t.Id = s.TransactionTypeId WHERE t.Module = 'purch';
            DELETE FROM core.TransactionType WHERE Module = 'purch';
            DECLARE @T TABLE (Code nvarchar(20), CompanyId int NULL, DocumentType varchar(40), Behavior varchar(60), Mode tinyint,
                ConsumptionGroup varchar(20) NULL, Tolerance decimal(9,4), Limits bit, SourceType varchar(40) NULL, Statuses nvarchar(100) NULL,
                SortOrder int);
            INSERT INTO @T VALUES
                (N'NIR-CF',     NULL, 'Purchasing.GoodsReceipt',    'GoodsReceipt.FromPurchaseOrder',  2, 'RECEIVE', 0, 1, 'Purchasing.Order',        N'[3,4]', 10),
                (N'NIR-CF-PAL', NULL, 'Purchasing.GoodsReceipt',    'GoodsReceipt.FromPurchaseOrder',  2, 'RECEIVE', 2, 1, 'Purchasing.Order',        N'[3,4]', 20),
                (N'NIR',        NULL, 'Purchasing.GoodsReceipt',    'GoodsReceipt.Manual',             1, NULL,      0, 1, NULL,                      NULL,     5),
                (N'NIR-RESTR',  NULL, 'Purchasing.GoodsReceipt',    'GoodsReceipt.FromPurchaseOrder',  2, 'RECEIVE', 0, 1, 'Purchasing.Order',        NULL,     30),
                (N'NIR-F6',     6,    'Purchasing.GoodsReceipt',    'GoodsReceipt.FromPurchaseOrder',  2, 'RECEIVE', 0, 1, 'Purchasing.Order',        NULL,     40),
                (N'FF-CF',      NULL, 'Purchasing.SupplierInvoice', 'SupplierInvoice.FromPurchaseOrder', 2, 'INVOICE', 0, 1, 'Purchasing.Order',      NULL,     10),
                (N'FF-NIR',     NULL, 'Purchasing.SupplierInvoice', 'SupplierInvoice.FromGoodsReceipt',  2, 'INVOICE', 0, 1, 'Purchasing.GoodsReceipt', NULL,   20),
                (N'CO-NC',      NULL, 'Purchasing.Rfq',             'Rfq.FromPurchaseNeed',              2, 'RFQ',     0, 0, 'Purchasing.Order',      NULL,     10);
            DECLARE @Ids TABLE (Id int, Code nvarchar(20));
            INSERT INTO core.TransactionType (CompanyId, Module, DocumentType, Behavior, Code, Name, Mode, ConsumptionGroup, OverTolerancePct,
                LimitsConsumption, IsSystem, SortOrder, CreatedBy)
            OUTPUT inserted.Id, inserted.Code INTO @Ids
            SELECT CompanyId, 'purch', DocumentType, Behavior, Code, CONCAT(N'Tranzacția ', Code), Mode, ConsumptionGroup, Tolerance, Limits, 1,
                SortOrder, 1
            FROM @T;
            INSERT INTO core.TransactionTypeSource (TransactionTypeId, SourceDocumentType, IsPrimary, [Level], Measure, AllowedStatuses)
            SELECT i.Id, t.SourceType, 1, 1, 1, t.Statuses
            FROM @T AS t JOIN @Ids AS i ON i.Code = t.Code
            WHERE t.SourceType IS NOT NULL;
            -- NIR-RESTR e doar a rolului AUDITOR, implicita lui; FF-CF e implicita rolului STANDARD.
            INSERT INTO core.TransactionTypeRole (TransactionTypeId, RoleId, IsDefault, CreatedBy)
            SELECT i.Id, r.Id, 1, 1
            FROM (VALUES (N'NIR-RESTR', N'AUDITOR'), (N'FF-CF', N'STANDARD')) AS v (Code, RoleCode)
            JOIN @Ids AS i ON i.Code = v.Code
            JOIN core.Role AS r ON r.Code = v.RoleCode;
            SELECT Code, Id FROM @Ids;
            """)).ToDictionary(t => t.Code, t => t.Id, StringComparer.Ordinal);
    }

    public ValueTask DisposeAsync() => databaseName.Length == 0 ? ValueTask.CompletedTask : new(sql.DropTestDatabaseAsync(databaseName));
}

/// <summary>
/// Tranzactii si legaturi intre documente pe SQL Server real (02.01, 3.6; partea din Nucleu a criteriilor A1-A3…A6 din 02.04 A1), cu datele
/// demo ale comenzii CF 2280 (3.840 buc APA05). Documentele sursa vin dintr-o sursa in memorie, in locul modulului Achizitii.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DocumentLinkIntegrationTests(DocumentLinkDatabase database) : IClassFixture<DocumentLinkDatabase>
{
    private const string Order = "Purchasing.Order";
    private const string Receipt = "Purchasing.GoodsReceipt";
    private const string Invoice = "Purchasing.SupplierInvoice";

    private static long nextId = 1000;

    private readonly MemorySource orders = new(Order);
    private readonly MemorySource receipts = new(Receipt);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ITransactionBehavior[] Behaviors =
    [
        new TestBehavior("GoodsReceipt.FromPurchaseOrder", Receipt, "RECEIVE"),
        new TestBehavior("GoodsReceipt.Manual", Receipt, null),
        new TestBehavior("SupplierInvoice.FromPurchaseOrder", Invoice, "INVOICE"),
        new TestBehavior("SupplierInvoice.FromGoodsReceipt", Invoice, "INVOICE"),
        new TestBehavior("Rfq.FromPurchaseNeed", "Purchasing.Rfq", "RFQ", LimitsConsumption: false),
    ];

    private static long NewId() => Interlocked.Increment(ref nextId);

    /// <summary>O comanda confirmata (stare 4) cu o linie de 3.840 buc, ca CF 2280.</summary>
    private (long OrderId, long LineId) NewOrder(int companyId = 5, decimal qty = 3840m, byte status = 4)
    {
        var (orderId, lineId) = (NewId(), NewId());
        orders.Add(companyId, new SourceLineRow(orderId, lineId, status, qty, qty * 1.21m, qty * 1.21m));
        return (orderId, lineId);
    }

    private sealed class Scope(DbSession session, DocumentLinkService links, DocumentStatusLog log, TransactionTypeService types) : IAsyncDisposable
    {
        public DbSession Session { get; } = session;

        public DocumentLinkService Links { get; } = links;

        public DocumentStatusLog Log { get; } = log;

        public TransactionTypeService Types { get; } = types;

        public Task CommitAsync() => Session.CommitAsync(Ct);

        public ValueTask DisposeAsync() => Session.DisposeAsync();
    }

    private async Task<Scope> BeginAsync(int? userId = null, int companyId = 5)
    {
        var session = new DbSession(database.ConnectionString);
        await session.BeginAsync(Ct);
        var context = new FakeContext { UserId = userId ?? database.BuyerId, CompanyId = companyId };
        var types = new TransactionTypeService(session, context);
        var service = new DocumentLinkService(session, context, types, new TransactionBehaviorCatalog(Behaviors), [orders, receipts]);
        return new Scope(session, service, new DocumentStatusLog(session, context), types);
    }

    private static SourceLineKey OrderLine(long orderId, long lineId, string group = "RECEIVE") => new("purch", Order, orderId, lineId, group);

    private static DocumentRef Nir(long id) => new("purch", Receipt, id);

    private async Task ConsumeAsync(string type, DocumentRef dest, IReadOnlyList<LinkRequest> links, LinkState state = LinkState.Active,
        int? userId = null, int companyId = 5)
    {
        await using var scope = await BeginAsync(userId, companyId);
        await scope.Links.ConsumeAsync(companyId, dest, database.Types[type], links, state, Ct);
        await scope.CommitAsync();
    }

    private async Task<AvailableLine> AvailableAsync(SourceLineKey line)
    {
        await using var scope = await BeginAsync();
        return (await scope.Links.GetAvailableAsync([line], Ct)).Single();
    }

    private static async Task<int> SqlErrorAsync(Func<Task> action) => (await Assert.ThrowsAsync<SqlException>(action)).Number;

    [Fact]
    [Trait("Criteriu", "02.04-A1-A3")]
    public async Task Receipt_over_the_remaining_quantity_passes_within_the_transaction_tolerance_and_is_refused_without_it()
    {
        var (orderId, lineId) = NewOrder();
        var line = OrderLine(orderId, lineId);
        await ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(line, NewId(), 1920m, null, null)]);   // NIR 4486

        Assert.Equal(50045, await SqlErrorAsync(() => ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(line, NewId(), 1932m, null, null)])));
        await ConsumeAsync("NIR-CF-PAL", Nir(NewId()), [new LinkRequest(line, NewId(), 1932m, null, null)]);   // NIR 4487, +12 in 2 %

        var available = await AvailableAsync(line);
        Assert.Equal((3840m, 3852m, -12m), (available.Total, available.Consumed, available.Available));
    }

    [Fact]
    [Trait("Criteriu", "R222")]
    public async Task A_receipt_over_the_tolerance_is_refused_with_the_percent_sign_in_the_message()
    {
        var (orderId, lineId) = NewOrder();
        var refused = await Assert.ThrowsAsync<SqlException>(() =>
            ConsumeAsync("NIR-CF-PAL", Nir(NewId()), [new LinkRequest(OrderLine(orderId, lineId), NewId(), 3917m, null, null)]));   // 3.840 + 2 % = 3.916,8
        Assert.Equal((50045, $"Cantitatea preluată (3917) depășește disponibilul (3840) plus toleranța de 2 % pe linia {lineId} a documentului {Order} {orderId}."),
            (refused.Number, refused.Message));
    }

    [Theory]
    [InlineData("Discount 15% neacordat")]
    [InlineData("Marja 20%, rest")]
    [InlineData("final 7%")]
    [InlineData("%s %d %%")]
    [InlineData("fără procent")]
    [Trait("Criteriu", "R222")]
    public async Task The_common_message_function_keeps_the_text_through_throw(string text)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        var thrown = await Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(@text); THROW 50001, @Message, 1;", new { text }));
        Assert.Equal(text, thrown.Message);
        Assert.Null(await connection.ExecuteScalarAsync<string?>("SELECT core.fn_ThrowMessage(NULL)"));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A4")]
    public async Task Two_simultaneous_receipts_on_the_same_remaining_quantity_consume_it_once()
    {
        var (orderId, lineId) = NewOrder();
        var line = OrderLine(orderId, lineId);
        await ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(line, NewId(), 1920m, null, null)]);

        async Task<bool> Receive()
        {
            await using var scope = await BeginAsync();
            try
            {
                await scope.Links.ConsumeAsync(5, Nir(NewId()), database.Types["NIR-CF"], [new LinkRequest(line, NewId(), 1920m, null, null)],
                    LinkState.Active, Ct);
                await Task.Delay(300, Ct);   // pastreaza blocarea cat celalalt asteapta
                await scope.CommitAsync();
                return true;
            }
            catch (SqlException e) when (e.Number == 50045)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(Receive(), Receive());
        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(0m, (await AvailableAsync(line)).Available);
    }

    [Fact]
    [Trait("Criteriu", "02.01-N1.6")]
    public async Task The_receipt_that_closes_the_order_line_takes_the_exact_remaining_value()
    {
        var (orderId, lineId) = (NewId(), NewId());
        orders.Add(5, new SourceLineRow(orderId, lineId, 4, 3m, 100.00m, 100.00m));
        var line = OrderLine(orderId, lineId);
        for (var i = 0; i < 3; i++)
        {
            await ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(line, NewId(), 1m, 33.33m, 33.33m)]);
        }

        await using var connection = new SqlConnection(database.ConnectionString);
        var amounts = (await connection.QueryAsync<(decimal Amount, decimal AmountRon)>(
            "SELECT Amount, AmountRon FROM core.DocumentLink WHERE SourceDocumentType = @type AND SourceLineId = @lineId ORDER BY Id;",
            new { type = Order, lineId })).ToList();
        Assert.Equal([(33.33m, 33.33m), (33.33m, 33.33m), (33.34m, 33.34m)], amounts);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A5")]
    public async Task Receiving_and_invoicing_consume_the_order_line_independently()
    {
        var (orderId, lineId) = NewOrder();
        await ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(OrderLine(orderId, lineId), NewId(), 1920m, null, null)]);

        await using var scope = await BeginAsync();
        var available = await scope.Links.GetAvailableAsync([OrderLine(orderId, lineId), OrderLine(orderId, lineId, "INVOICE")], Ct);
        Assert.Equal(1920m, available.Single(a => a.Line.ConsumptionGroup == "RECEIVE").Available);
        Assert.Equal(3840m, available.Single(a => a.Line.ConsumptionGroup == "INVOICE").Available);
    }

    /// <summary>Sursa care da pe un grup alta cantitate decat a liniei (R214): grupul ei se consuma, se citeste si se inchide pe cantitatea lui, celelalte pe a liniei.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_group_with_its_own_quantity_is_consumed_and_closed_on_that_quantity_and_the_others_on_the_line()
    {
        var (orderId, lineId) = (NewId(), NewId());
        orders.Add(5, new SourceLineRow(orderId, lineId, 4, 10m, null, null) { GroupQty = new Dictionary<string, decimal> { ["RECEIVE"] = 6m } });
        var (receive, invoice) = (OrderLine(orderId, lineId), OrderLine(orderId, lineId, "INVOICE"));
        Assert.Equal((6m, 10m), ((await AvailableAsync(receive)).Available, (await AvailableAsync(invoice)).Available));

        Assert.Equal(50045, await SqlErrorAsync(() => ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(receive, NewId(), 7m, null, null)])));
        await ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(receive, NewId(), 5m, null, null)]);
        await ConsumeAsync("FF-CF", new DocumentRef("purch", Invoice, NewId()), [new LinkRequest(invoice, NewId(), 10m, null, null)]);
        Assert.Equal((1m, 0m), ((await AvailableAsync(receive)).Available, (await AvailableAsync(invoice)).Available));

        // Inchiderea restului: cel mult ce a ramas pe grup.
        async Task Close(decimal qty)
        {
            await using var scope = await BeginAsync();
            await scope.Links.CloseLineAsync(receive, qty, "Rest renunțat", Ct);
            await scope.CommitAsync();
        }

        Assert.Equal(50045, await SqlErrorAsync(() => Close(2m)));

        // Reactivarea dupa o dezactivare de alt document (nota de credit): tot pe cantitatea grupului, chiar daca linia ar mai avea loc.
        var credit = new DocumentRef("purch", "Purchasing.SupplierCreditNote", NewId());
        var receipt = Nir(NewId());
        await ConsumeAsync("NIR-CF", receipt, [new LinkRequest(receive, NewId(), 1m, null, null)]);
        async Task InScope(Func<IDocumentLinkService, Task> action)
        {
            await using var scope = await BeginAsync();
            await action(scope.Links);
            await scope.CommitAsync();
        }

        await InScope(links => links.DeactivateAsync(receipt, Ct, null, credit));
        Assert.Equal(1m, (await AvailableAsync(receive)).Available);
        var replacement = Nir(NewId());
        await ConsumeAsync("NIR-CF", replacement, [new LinkRequest(receive, NewId(), 1m, null, null)]);
        IReadOnlyList<ReactivationShortfall> shortfalls = [];
        await InScope(async links => shortfalls = await links.CheckReactivationAsync(credit, Ct));
        Assert.Equal(lineId, Assert.Single(shortfalls).Line.LineId);
        await InScope(links => links.DeactivateAsync(replacement, Ct));
        await InScope(links => links.ReactivateAsync(credit, Ct));
        Assert.Equal(0m, (await AvailableAsync(receive)).Available);
        await InScope(links => links.DeactivateAsync(receipt, Ct));

        await Close(1m);
        Assert.Equal(0m, (await AvailableAsync(receive)).Available);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A6")]
    public async Task A_draft_reserves_the_quantity_cancelling_it_releases_it_and_reversing_a_validated_receipt_restores_it()
    {
        var (orderId, lineId) = NewOrder();
        var line = OrderLine(orderId, lineId);
        var draft = Nir(NewId());
        await ConsumeAsync("NIR-CF", draft, [new LinkRequest(line, NewId(), 1000m, null, null)], LinkState.Draft);
        var reserved = await AvailableAsync(line);
        Assert.Equal((1000m, 0m, 2840m), (reserved.InDraft, reserved.Consumed, reserved.Available));

        // Salvarea din nou a ciornei inlocuieste legaturile ei, nu le aduna.
        await ConsumeAsync("NIR-CF", draft, [new LinkRequest(line, NewId(), 1200m, null, null)], LinkState.Draft);
        Assert.Equal(2640m, (await AvailableAsync(line)).Available);

        await using (var cancel = await BeginAsync())
        {
            await cancel.Links.DeactivateAsync(draft, Ct);
            await cancel.CommitAsync();
        }

        Assert.Equal(3840m, (await AvailableAsync(line)).Available);

        var validated = Nir(NewId());
        await ConsumeAsync("NIR-CF", validated, [new LinkRequest(line, NewId(), 1920m, null, null)], LinkState.Draft);
        await using (var validate = await BeginAsync())
        {
            await validate.Links.ActivateAsync(validated, Ct);
            await validate.CommitAsync();
        }

        Assert.Equal((0m, 1920m), ((await AvailableAsync(line)).InDraft, (await AvailableAsync(line)).Consumed));
        Assert.Equal(50046, await SqlErrorAsync(() => ConsumeAsync("NIR-CF", validated, [new LinkRequest(line, NewId(), 10m, null, null)])));

        await using (var reverse = await BeginAsync())
        {
            await reverse.Links.DeactivateAsync(validated, Ct);
            await reverse.CommitAsync();
        }

        Assert.Equal(3840m, (await AvailableAsync(line)).Available);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task The_transaction_must_be_usable_by_the_company_and_the_user_and_the_source_must_have_an_allowed_type_and_status()
    {
        var (orderId, lineId) = NewOrder();
        LinkRequest[] links = [new LinkRequest(OrderLine(orderId, lineId), NewId(), 10m, null, null)];

        Assert.Equal(50041, await SqlErrorAsync(() => ConsumeAsync("NIR-F6", Nir(NewId()), links)));
        Assert.Equal(50041, await SqlErrorAsync(() => ConsumeAsync("FF-CF", Nir(NewId()), links)));   // tranzactia altui tip de document
        Assert.Equal(50042, await SqlErrorAsync(() => ConsumeAsync("NIR-RESTR", Nir(NewId()), links)));
        await ConsumeAsync("NIR-RESTR", Nir(NewId()), links, userId: database.AuditorId);
        await ConsumeAsync("NIR-RESTR", Nir(NewId()), links, userId: database.AdminId);
        Assert.Equal(50043, await SqlErrorAsync(() => ConsumeAsync("NIR", Nir(NewId()), links)));       // manuala, fara surse

        var receiptId = NewId();
        receipts.Add(5, new SourceLineRow(receiptId, NewId(), 2, 10m, 12.1m, 12.1m));
        var receiptLine = new SourceLineKey("purch", Receipt, receiptId, receipts.Lines.Last().Row.LineId, "RECEIVE");
        Assert.Equal(50043, await SqlErrorAsync(() => ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(receiptLine, NewId(), 1m, null, null)])));

        var (draftOrder, draftLine) = NewOrder(status: 1);
        Assert.Equal(50044, await SqlErrorAsync(() =>
            ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(OrderLine(draftOrder, draftLine), NewId(), 1m, null, null)])));

        // Comanda altei firme nu e o sursa pentru firma 5.
        var (otherOrder, otherLine) = NewOrder(companyId: 6);
        var foreign = await Assert.ThrowsAsync<ErpException>(() =>
            ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(OrderLine(otherOrder, otherLine), NewId(), 1m, null, null)]));
        Assert.Equal("CORE_INVALID_REFERENCE", foreign.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task An_informative_consumption_group_records_links_without_limiting_them()
    {
        var (orderId, lineId) = NewOrder(qty: 100m);
        var rfqLine = OrderLine(orderId, lineId, "RFQ");
        await ConsumeAsync("CO-NC", new DocumentRef("purch", "Purchasing.Rfq", NewId()), [new LinkRequest(rfqLine, NewId(), 100m, null, null)]);
        await ConsumeAsync("CO-NC", new DocumentRef("purch", "Purchasing.Rfq", NewId()), [new LinkRequest(rfqLine, NewId(), 100m, null, null)]);
        Assert.Equal(-100m, (await AvailableAsync(rfqLine)).Available);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task A_consumed_source_line_is_locked_and_its_remainder_can_only_be_closed_with_a_reason()
    {
        var (orderId, lineId) = NewOrder();
        var line = OrderLine(orderId, lineId);
        var order = new DocumentRef("purch", Order, orderId);
        await ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(line, NewId(), 3600m, null, null)]);

        await using (var edit = await BeginAsync())
        {
            await edit.Links.EnsureSourceFreeAsync(order, [NewId()], Ct);   // alta linie, nepreluata
            Assert.Equal(50046, await SqlErrorAsync(() => edit.Links.EnsureSourceFreeAsync(order, [lineId], Ct)));
        }

        await using (var cancel = await BeginAsync())
        {
            Assert.Equal(50046, await SqlErrorAsync(() => cancel.Links.EnsureSourceFreeAsync(order, null, Ct)));
        }

        await using (var close = await BeginAsync())
        {
            Assert.Equal(50045, await SqlErrorAsync(() => close.Links.CloseLineAsync(line, 241m, "Furnizorul nu mai livrează", Ct)));
        }

        await using (var close = await BeginAsync())
        {
            await close.Links.CloseLineAsync(line, 240m, "Furnizorul nu mai livrează restul", Ct);
            await close.CommitAsync();
        }

        var closed = await AvailableAsync(line);
        Assert.Equal((240m, 0m), (closed.Closed, closed.Available));
        Assert.Equal(50045, await SqlErrorAsync(() => ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(line, NewId(), 1m, null, null)])));

        await using (var reopen = await BeginAsync())
        {
            await reopen.Links.ReopenLineAsync(line, Ct);
            await reopen.CommitAsync();
        }

        Assert.Equal(240m, (await AvailableAsync(line)).Available);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task The_trail_of_a_receipt_goes_up_to_the_order_and_down_to_the_invoice()
    {
        var (orderId, lineId) = NewOrder();
        var receiptId = NewId();
        var receiptLineId = NewId();
        await ConsumeAsync("NIR-CF", Nir(receiptId), [new LinkRequest(OrderLine(orderId, lineId), receiptLineId, 1920m, null, null)]);
        receipts.Add(5, new SourceLineRow(receiptId, receiptLineId, 2, 1920m, 2323.2m, 2323.2m));
        var invoiceId = NewId();
        await ConsumeAsync("FF-NIR", new DocumentRef("purch", Invoice, invoiceId),
            [new LinkRequest(new SourceLineKey("purch", Receipt, receiptId, receiptLineId, "INVOICE"), NewId(), 1920m, null, null)]);

        await using var scope = await BeginAsync();
        var trail = await scope.Links.GetTrailAsync(Nir(receiptId), Ct);
        var up = Assert.Single(trail.Links, l => l.Direction == -1);
        var down = Assert.Single(trail.Links, l => l.Direction == 1);
        Assert.Equal((orderId, "NIR-CF", 1920m, LinkState.Active), (up.Source.DocumentId, up.TransactionCode, up.Qty, up.State));
        Assert.Equal((invoiceId, "FF-NIR"), (down.Dest.DocumentId, down.TransactionCode));

        var fromOrder = await scope.Links.GetTrailAsync(new DocumentRef("purch", Order, orderId), Ct);
        Assert.Equal(new[] { 1, 2 }, fromOrder.Links.Where(l => l.Direction == 1).Select(l => l.Depth).Order().ToArray());
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task The_trail_is_limited_to_the_links_of_the_current_company()
    {
        var (orderId, lineId) = NewOrder();
        var receiptId = NewId();
        await ConsumeAsync("NIR-CF", Nir(receiptId), [new LinkRequest(OrderLine(orderId, lineId), NewId(), 1920m, null, null)]);

        await using var own = await BeginAsync();
        Assert.Single((await own.Links.GetTrailAsync(new DocumentRef("purch", Order, orderId), Ct)).Links);

        await using var other = await BeginAsync(companyId: 6);
        Assert.Empty((await other.Links.GetTrailAsync(new DocumentRef("purch", Order, orderId), Ct)).Links);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task A_user_sees_the_transactions_of_his_roles_with_the_default_of_the_first_role()
    {
        await using var scope = await BeginAsync();
        var buyer = await scope.Types.ListForUserAsync(5, Receipt, Ct);
        Assert.Equal(["NIR", "NIR-CF", "NIR-CF-PAL"], buyer.Select(t => t.Code));
        Assert.DoesNotContain(buyer, t => t.IsDefault);
        Assert.Equal("FF-CF", Assert.Single(await scope.Types.ListForUserAsync(5, Invoice, Ct), t => t.IsDefault).Code);

        await using var auditor = await BeginAsync(database.AuditorId);
        Assert.Equal("NIR-RESTR", Assert.Single(await auditor.Types.ListForUserAsync(5, Receipt, Ct), t => t.IsDefault).Code);
        await using var admin = await BeginAsync(database.AdminId, 6);
        Assert.Equal(["NIR", "NIR-CF", "NIR-CF-PAL", "NIR-RESTR", "NIR-F6"], (await admin.Types.ListForUserAsync(6, Receipt, Ct)).Select(t => t.Code));

        var nirCf = await scope.Types.GetAsync(database.Types["NIR-CF"], Ct);
        var source = Assert.Single(nirCf.Sources);
        Assert.Equal((Order, LinkLevel.Line, LinkMeasure.Quantity), (source.SourceDocumentType, source.Level, source.Measure));
        Assert.Equal(new byte[] { 3, 4 }, source.AllowedStatuses.ToArray());
    }

    private async Task<(byte State, string? ByType, long? ById, DateTime? At, int? By)> LinkOfAsync(DocumentRef dest, long destLineId)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.QuerySingleAsync<(byte, string?, long?, DateTime?, int?)>("""
            SELECT State, DeactivatedByDocumentType, DeactivatedByDocumentId, DeactivatedAt, DeactivatedBy FROM core.DocumentLink
            WHERE DestDocumentType = @type AND DestDocumentId = @id AND DestLineId = @destLineId
            """, new { type = dest.DocumentType, id = dest.DocumentId, destLineId });
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task Links_deactivated_by_another_document_are_reactivated_only_by_it_with_the_deactivation_data_cleared()
    {
        // Un NIR cu două linii (60 și 40) pe o linie de comandă de 100; o notă de credit eliberează linia de 40.
        var (orderId, lineId) = NewOrder(qty: 100m);
        var line = OrderLine(orderId, lineId);
        var (nir, first, second) = (Nir(NewId()), NewId(), NewId());
        await ConsumeAsync("NIR-CF", nir, [new LinkRequest(line, first, 60m, null, null), new LinkRequest(line, second, 40m, null, null)]);
        var note = new DocumentRef("purch", "Purchasing.SupplierCreditNote", NewId());
        await using (var release = await BeginAsync())
        {
            await release.Links.DeactivateAsync(nir, Ct, [second], note);
            await release.CommitAsync();
        }

        var released = await LinkOfAsync(nir, second);
        Assert.Equal(((byte)0, note.DocumentType, note.DocumentId), (released.State, released.ByType, released.ById));
        Assert.NotNull(released.At);
        Assert.Equal(((byte)2, 40m), ((await LinkOfAsync(nir, first)).State, (await AvailableAsync(line)).Available));

        // O ciornă anulată a altui document lasă o legătură inactivă fără document: nu e a notei și rămâne inactivă.
        var (cancelled, cancelledLine) = (Nir(NewId()), NewId());
        await ConsumeAsync("NIR-CF", cancelled, [new LinkRequest(line, cancelledLine, 10m, null, null)], LinkState.Draft);
        await using (var cancel = await BeginAsync())
        {
            await cancel.Links.DeactivateAsync(cancelled, Ct);
            await cancel.CommitAsync();
        }

        await using (var reverse = await BeginAsync())
        {
            Assert.Empty(await reverse.Links.CheckReactivationAsync(note, Ct));
            Assert.Equal(1, await reverse.Links.ReactivateAsync(note, Ct));
            await reverse.CommitAsync();
        }

        Assert.Equal(((byte)2, (string?)null, (long?)null, (DateTime?)null, (int?)null), await LinkOfAsync(nir, second));
        Assert.Equal((byte)0, (await LinkOfAsync(cancelled, cancelledLine)).State);
        Assert.Equal(0m, (await AvailableAsync(line)).Available);

        // A doua oară nu mai are ce reactiva.
        await using var again = await BeginAsync();
        Assert.Equal(0, await again.Links.ReactivateAsync(note, Ct));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task Reactivation_is_refused_as_a_whole_when_another_document_took_the_source_meanwhile()
    {
        var (orderId, lineId) = NewOrder(qty: 100m);
        var line = OrderLine(orderId, lineId);
        var (nir, first, second) = (Nir(NewId()), NewId(), NewId());
        await ConsumeAsync("NIR-CF", nir, [new LinkRequest(line, first, 60m, null, null), new LinkRequest(line, second, 40m, null, null)]);
        var note = new DocumentRef("purch", "Purchasing.SupplierCreditNote", NewId());
        await using (var release = await BeginAsync())
        {
            await release.Links.DeactivateAsync(nir, Ct, [first, second], note);
            await release.CommitAsync();
        }

        // Fără cantitatea liniei sursă, procedura apelată direct refuză reactivarea (50021).
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            Assert.Equal(50021, await SqlErrorAsync(() => connection.ExecuteAsync(
                "DECLARE @Lines core.DocumentLinkLineList; BEGIN TRANSACTION; EXEC core.usp_DocumentLink_Reactivate @CompanyId = 5, "
                + "@DeactivatedByDocumentType = @type, @DeactivatedByDocumentId = @id, @Lines = @Lines", new { type = note.DocumentType, id = note.DocumentId })));
        }

        // Alt NIR, numai în ciornă, rezervă 70 din cele 100: cele două legături (100) nu mai au loc, nici măcar una dintre ele.
        await ConsumeAsync("NIR-CF", Nir(NewId()), [new LinkRequest(line, NewId(), 70m, null, null)], LinkState.Draft);
        await using (var reverse = await BeginAsync())
        {
            var shortfall = Assert.Single(await reverse.Links.CheckReactivationAsync(note, Ct));
            Assert.Equal((line, 100m, 30m), (shortfall.Line, shortfall.Requested, shortfall.Available));
            Assert.Equal(50045, await SqlErrorAsync(() => reverse.Links.ReactivateAsync(note, Ct)));
        }

        Assert.Equal(((byte)0, (byte)0), ((await LinkOfAsync(nir, first)).State, (await LinkOfAsync(nir, second)).State));
    }

    /// <summary>Restul liniei sursă închis manual după eliberare nu mai e disponibil: reactivarea e refuzată, ca un consum nou.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task Reactivation_is_refused_when_the_released_quantity_was_closed_by_hand()
    {
        var (orderId, lineId) = NewOrder(qty: 100m);
        var line = OrderLine(orderId, lineId);
        var (nir, first, second) = (Nir(NewId()), NewId(), NewId());
        await ConsumeAsync("NIR-CF", nir, [new LinkRequest(line, first, 60m, null, null), new LinkRequest(line, second, 40m, null, null)]);
        var note = new DocumentRef("purch", "Purchasing.SupplierCreditNote", NewId());
        await using (var release = await BeginAsync())
        {
            await release.Links.DeactivateAsync(nir, Ct, [second], note);
            await release.Links.CloseLineAsync(line, 30m, "Furnizorul nu mai livrează restul", Ct);
            await release.CommitAsync();
        }

        await using (var reverse = await BeginAsync())
        {
            var shortfall = Assert.Single(await reverse.Links.CheckReactivationAsync(note, Ct));
            Assert.Equal((line, 40m, 10m), (shortfall.Line, shortfall.Requested, shortfall.Available));
            Assert.Equal(50045, await SqlErrorAsync(() => reverse.Links.ReactivateAsync(note, Ct)));
        }

        // Restul redeschis e din nou disponibil.
        await using (var reopen = await BeginAsync())
        {
            await reopen.Links.ReopenLineAsync(line, Ct);
            Assert.Equal(1, await reopen.Links.ReactivateAsync(note, Ct));
            await reopen.CommitAsync();
        }

        Assert.Equal((byte)2, (await LinkOfAsync(nir, second)).State);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task The_deactivating_document_is_given_whole_and_only_at_deactivation_and_reactivation_needs_the_document_transaction()
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        Assert.Equal(50021, await SqlErrorAsync(() => connection.ExecuteAsync(
            "BEGIN TRANSACTION; EXEC core.usp_DocumentLink_SetState @DestDocumentType = 'Purchasing.GoodsReceipt', @DestDocumentId = 1, @State = 2, @UserId = 1, "
            + "@DeactivatedByDocumentType = 'Purchasing.SupplierCreditNote', @DeactivatedByDocumentId = 1")));
        Assert.Equal(50021, await SqlErrorAsync(() => connection.ExecuteAsync(
            "BEGIN TRANSACTION; EXEC core.usp_DocumentLink_SetState @DestDocumentType = 'Purchasing.GoodsReceipt', @DestDocumentId = 1, @State = 0, @UserId = 1, "
            + "@DeactivatedByDocumentId = 1")));
        Assert.Equal(50028, await SqlErrorAsync(() => connection.ExecuteAsync(
            "DECLARE @Lines core.DocumentLinkLineList; EXEC core.usp_DocumentLink_Reactivate @CompanyId = 5, "
            + "@DeactivatedByDocumentType = 'Purchasing.SupplierCreditNote', @DeactivatedByDocumentId = 1, @Lines = @Lines")));

        // Aceeași regulă pe tabel, pentru orice altă scriere: întreg sau deloc, și numai pe legătura dezactivată (State 0).
        var (orderId, lineId) = NewOrder(qty: 10m);
        var nir = Nir(NewId());
        await ConsumeAsync("NIR-CF", nir, [new LinkRequest(OrderLine(orderId, lineId), NewId(), 10m, null, null)]);
        foreach (var values in new[]
        {
            "State = 0, DeactivatedByDocumentType = 'Purchasing.SupplierCreditNote'", "State = 0, DeactivatedByDocumentId = 1",
            "DeactivatedByDocumentType = 'Purchasing.SupplierCreditNote', DeactivatedByDocumentId = 1",
        })
        {
            Assert.Equal(547, await SqlErrorAsync(() => connection.ExecuteAsync(
                $"UPDATE core.DocumentLink SET {values} WHERE DestDocumentType = 'Purchasing.GoodsReceipt' AND DestDocumentId = @id", new { id = nir.DocumentId })));
        }
    }

    /// <summary>
    /// Două operații care iau aceleași documente sursă în ordine inversă: victima deadlock-ului primește 50006 cu starea 3, pe care pipeline-ul o reia ca pe 1205
    /// (SP-17); celălalt 50006 (starea 1) ajunge la utilizator.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task A_deadlock_on_the_source_documents_is_retried_like_any_other_deadlock()
    {
        const string Lock = "DECLARE @Sources core.SourceDocumentList; INSERT INTO @Sources VALUES ('Purchasing.Order', @id); EXEC core.usp_DocumentLink_Lock @Sources = @Sources;";
        var (one, two) = (NewId(), NewId());
        await using var winner = new SqlConnection(database.ConnectionString);
        await using var victim = new SqlConnection(database.ConnectionString);
        await winner.OpenAsync(Ct);
        await victim.OpenAsync(Ct);
        await winner.ExecuteAsync("SET DEADLOCK_PRIORITY HIGH;");
        await victim.ExecuteAsync("SET DEADLOCK_PRIORITY LOW;");
        await using var kept = await winner.BeginTransactionAsync(Ct);
        await using var lost = await victim.BeginTransactionAsync(Ct);
        await winner.ExecuteAsync(Lock, new { id = one }, kept);
        await victim.ExecuteAsync(Lock, new { id = two }, lost);

        var waiting = winner.ExecuteAsync(Lock, new { id = two }, kept);
        var refused = await Assert.ThrowsAsync<SqlException>(() => victim.ExecuteAsync(Lock, new { id = one }, lost));
        await victim.CloseAsync();
        await waiting;

        var failures = new SqlServerTransientFailures();
        Assert.Equal((50006, (byte)3, true), (refused.Number, refused.State, failures.IsTransient(refused)));
        Assert.False(failures.IsTransient(await Assert.ThrowsAsync<SqlException>(() => winner.ExecuteAsync("THROW 50006, N'Modificat de alt utilizator.', 1;", transaction: kept))));
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task The_status_history_is_append_only()
    {
        var receipt = Nir(NewId());
        await using (var scope = await BeginAsync())
        {
            await scope.Log.WriteAsync(receipt, null, 1, null, Ct);
            await scope.Log.WriteAsync(receipt, 1, 2, "Validare", Ct);
            Assert.Equal(50021, await SqlErrorAsync(() => scope.Log.WriteAsync(receipt, 2, 2, null, Ct)));
        }

        await using (var scope = await BeginAsync())
        {
            await scope.Log.WriteAsync(receipt, null, 1, null, Ct);
            await scope.Log.WriteAsync(receipt, 1, 2, " Validare ", Ct);
            await scope.CommitAsync();
        }

        await using var connection = new SqlConnection(database.ConnectionString);
        var rows = (await connection.QueryAsync<(byte To, string? Reason, int UserId)>(
            "SELECT ToStatus, Reason, UserId FROM core.DocumentStatusLog WHERE DocumentType = @Type AND DocumentId = @Id ORDER BY Id",
            new { Type = Receipt, Id = receipt.DocumentId })).ToList();
        Assert.Equal([(1, null, database.BuyerId), (2, "Validare", database.BuyerId)], rows.Select(r => ((int)r.To, r.Reason, r.UserId)));
        Assert.Equal(50009, await SqlErrorAsync(() => connection.ExecuteAsync("DELETE FROM core.DocumentStatusLog WHERE DocumentId = @Id",
            new { Id = receipt.DocumentId })));
    }

    private sealed record TestBehavior(string Behavior, string DocumentType, string? ConsumptionGroup, bool LimitsConsumption = true)
        : ITransactionBehavior
    {
        public string Module => "purch";

        public TransactionMode Mode => ConsumptionGroup is null ? TransactionMode.Manual : TransactionMode.FromSource;

        public IReadOnlyList<SourceSpec> Sources => [];

        public IReadOnlyList<string> AllowedDefaults => [];

        public bool ForbidsTolerance => false;
    }

    /// <summary>Documentele sursa ale unui modul, in memorie: liniile cu firma lor.</summary>
    private sealed class MemorySource(string documentType) : ILinkableDocumentSource
    {
        public List<(int CompanyId, SourceLineRow Row)> Lines { get; } = [];

        public string Module => "purch";

        public string DocumentType => documentType;

        public void Add(int companyId, SourceLineRow row)
        {
            lock (Lines)
            {
                Lines.Add((companyId, row));
            }
        }

        public Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SourceDocumentRow>>([]);

        public Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
        {
            lock (Lines)
            {
                return Task.FromResult<IReadOnlyList<SourceLineRow>>(
                    Lines.Where(l => l.CompanyId == companyId && documentIds.Contains(l.Row.DocumentId)).Select(l => l.Row).ToList());
            }
        }
    }
}
