using System.Text;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Approvals;
using Erp.Sales.Application.Imports;
using Erp.Sales.Application.Orders;
using Erp.Sales.Application.Pricing;
using Erp.Sales.Application.Proformas;
using Erp.Sales.Application.Quotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Sales.Tests.Sql;

/// <summary>
/// Comanda dupa confirmare (02.03, V3.3) pe baza reala: aprobarea pe valoare, confirmarea trimisa clientului, proforma de avans legata de incasare,
/// importul comenzilor si prognoza incasarilor.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SalesOrderFlowIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    protected override void Configure(IServiceCollection services) => services.AddSingleton<IStockLedger, FakeStockLedger>();

    private async Task Ensure()
    {
        await InTransaction(services => services.GetRequiredService<ISalesSettingsStore>().EnsureAsync(Database.CompanyId, 1, Ct));
        await Query<int>("UPDATE sales.SalesSettings SET ReserveOnConfirm = 0, PromiseMode = 1 WHERE CompanyId = @C; SELECT 1;", new { C = Database.CompanyId });
    }

    private async Task<(int ListId, int[] Variants, string[] Codes)> Catalog(params decimal[] prices)
    {
        var code = Unique("F");
        var itemId = await Query<int>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1);
            SELECT @ItemId;
            """, new { Code = code });
        var list = await Send(new SavePriceList(null, Unique("CV"), "Lista fluxului", PriceListKind.Sales, "RON", false, null, 0m, null, null, false, Today,
            null, null, false, true, null));
        var variants = new int[prices.Length];
        var codes = new string[prices.Length];
        for (var i = 0; i < prices.Length; i++)
        {
            codes[i] = $"{code}-{i}";
            variants[i] = await Query<int>("INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Name, 1); SELECT CAST(SCOPE_IDENTITY() AS int);",
                new { ItemId = itemId, Code = codes[i], Name = $"Apă plată {codes[i]}" });
            await Send(new SavePriceListLine(null, list.Id, variants[i], null, 0m, prices[i], null, Today, null, false, null, null));
        }

        return (list.Id, variants, codes);
    }

    private static SalesOrderLineInput Line(int variantId, decimal qty) =>
        new(null, QuoteLineKind.Item, variantId, null, qty, null, null, 0m, null, null, null, null);

    private static SaveSalesOrder Order(int partnerId, int listId, int warehouseId, IReadOnlyList<SalesOrderLineInput> lines, string reference, decimal? advancePct = null,
        short? paymentTermDays = 45) =>
        new(Id: null, TransactionTypeId: null, DocDate: Today, PartnerId: partnerId, DeliveryPointId: null, SalesAgentId: null, SalesChannelId: null,
            CustomerOrderRef: reference, CustomerOrderDate: Today, CurrencyCode: "RON", PriceListId: listId, PaymentTermDays: paymentTermDays, PaymentMethodId: null,
            ShippingMethodId: null, Incoterm: null, IncotermPlace: null, WarehouseId: warehouseId, RequestedDate: null, AllowPartialDelivery: null,
            ReservationPriority: 3, AdvancePct: advancePct, NoteToCustomer: null, NoteToWarehouse: null, InternalNote: null, Lines: lines, RowVersion: null);

    [Fact]
    [Trait("Criteriu", "02.03-V3-A5")]
    public async Task An_order_over_the_authors_limit_waits_for_a_higher_level_and_is_confirmed_by_the_approval()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Aprobare SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(100m);
        var operatorUser = await Database.CreateUser("Operator", "OPERATOR_COMENZI");
        var keyAccount = await Database.CreateUser("Key account", "KEY_ACCOUNT", "OPERATOR_COMENZI");

        // Operatorul n-are regula: comanda de 200.000 lei cere nivelul 1 (SEF_VANZARI pana la 500.000) si asteapta fara numar.
        var saved = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 2000m)], Unique("PO-")), operatorUser);
        var pending = await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion), operatorUser);
        Assert.Equal((SalesOrderStatus.PendingApproval, (string?)null), (pending.Status, pending.Number));
        var order = await Send(new GetSalesOrder(saved.Id));
        Assert.Equal((byte?)1, order.Header.RequiredApprovalLevel);

        // Contextul deciziei (v3-11): cine a cerut, autorul fara regula, valoarea depasita, rolurile care pot aproba.
        var context = await Send(new GetSalesApprovalContext(SalesDocumentType.SalesOrder, saved.Id));
        Assert.Equal((operatorUser, false, true, (byte?)1), (context.RequestedBy, context.AuthorHasRule, context.ValueExceeded, context.RequiredLevel));
        Assert.Contains(context.ApproverRoles, r => r.RoleCode == "SEF_VANZARI" && r.Level == 1);
        Assert.DoesNotContain(context.ApproverRoles, r => r.RoleCode == "KEY_ACCOUNT");

        // Autorul nu-si aproba comanda (52116); key account-ul are nivelul 0 (52227).
        Assert.Equal("SALES_APPROVAL_SELF",
            await Error(() => Send(new DecideSalesApproval(SalesDocumentType.SalesOrder, saved.Id, true, null, order.Header.RowVersion), operatorUser)));
        Assert.Equal("SALES_APPROVAL_LEVEL",
            await Error(() => Send(new DecideSalesApproval(SalesDocumentType.SalesOrder, saved.Id, true, null, order.Header.RowVersion), keyAccount)));

        // Seful de vanzari aproba: comanda se confirma (numarul CV), iar jurnalul are cererea si aprobarea.
        var decided = await Send(new DecideSalesApproval(SalesDocumentType.SalesOrder, saved.Id, true, "Client strategic", order.Header.RowVersion), Database.ChiefUserId);
        Assert.Equal((byte)SalesOrderStatus.Confirmed, decided.Status);
        var confirmed = await Send(new GetSalesOrder(saved.Id));
        Assert.Equal(SalesOrderStatus.Confirmed, confirmed.Header.Status);
        Assert.StartsWith("CV", confirmed.Header.Number);
        var history = await Send(new GetSalesApprovalHistory(SalesDocumentType.SalesOrder, saved.Id));
        Assert.Equal([(ApprovalAction.Requested, operatorUser), (ApprovalAction.Approved, Database.ChiefUserId)], history.OrderBy(h => h.Id).Select(h => (h.Action, h.ActorId)));

        // Sub limita key account-ului (150.000), fara zile de plata peste conditiile clientului, comanda lui se confirma direct.
        var small = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 10m)], Unique("PO-"), paymentTermDays: null), keyAccount);
        Assert.Equal(SalesOrderStatus.Confirmed, (await Send(new ConfirmSalesOrder(small.Id, small.RowVersion), keyAccount)).Status);

        // Respingerea intoarce comanda in ciorna.
        var other = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 2000m)], Unique("PO-")), operatorUser);
        await Send(new ConfirmSalesOrder(other.Id, other.RowVersion), operatorUser);
        var waiting = await Send(new GetSalesOrder(other.Id));
        await Send(new DecideSalesApproval(SalesDocumentType.SalesOrder, other.Id, false, "Prea mult", waiting.Header.RowVersion), Database.ChiefUserId);
        Assert.Equal(SalesOrderStatus.Draft, (await Send(new GetSalesOrder(other.Id))).Header.Status);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A10")]
    public async Task The_advance_proforma_of_a_confirmed_order_is_paid_by_a_receipt_with_its_number_and_lifts_the_advance_hold()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Avans SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(10m);
        var saved = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 100m)], Unique("PO-"), advancePct: 50m));
        var confirmation = await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        Assert.True(confirmation.AdvanceHold);
        var order = await Send(new GetSalesOrder(saved.Id));

        // Proforma de avans s-a creat la confirmare (ciorna), cu jumatate din total pe cotele comenzii.
        var draft = Assert.Single(await Send(new GetProformas(null, null, saved.Id, null)));
        Assert.Equal((ProformaKind.Advance, ProformaStatus.Draft, Math.Round(order.Header.TotalAmount / 2m, 2)), (draft.Kind, draft.Status, draft.TotalAmount));
        var detail = await Send(new GetProforma(draft.Id));
        var issued = await Send(new IssueProforma(draft.Id, detail.Header.RowVersion));
        Assert.Equal(ProformaStatus.Issued, issued.Status);
        Assert.StartsWith("PF", issued.Number);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ProformaEmisa%' AND Payload LIKE '%' + @N + '%'",
            new { N = issued.Number }));
        var pdf = await Send(new GetProformaPdf(draft.Id));
        Assert.True(pdf.Content.Length > 1000);

        // Proforma emisa nu se mai modifica (52220); avansurile comenzii nu depasesc totalul (52219).
        Assert.Equal("SALES_PROFORMA_ISSUED", await Error(() => Send(new SaveProforma(draft.Id, null, Today, ProformaKind.Advance, partner, saved.Id, null, 10m, null,
            null, null, null, null, null, detail.Header.RowVersion))));
        Assert.Equal("SALES_PROFORMA_OVER_SOURCE", await Error(() => Send(new SaveProforma(null, null, Today, ProformaKind.Advance, partner, saved.Id, null,
            60m, null, null, null, null, null, null, null))));

        // Incasarea cu numarul proformei in detalii (consumatorul IncasareInregistrata) o plateste si ridica AdvanceHold.
        var amount = draft.TotalAmount;
        await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Sales.Infrastructure.Proformas.LinkProformaOnReceipt>(services)
            .HandleAsync(new Erp.Finance.Contracts.Treasury.IncasareInregistrata(1, (Erp.Finance.Contracts.Treasury.TreasuryAccountKind)2, "Finance.BankReceipt", 9001,
                "EXT 9001", Today, partner, null, "RON", 1m, amount, amount,
                [new Erp.Finance.Contracts.Treasury.TreasuryMovementLine(1, "INC_CLIENT", amount, amount, $"Avans {issued.Number} comanda", null)])
            { CompanyId = Database.CompanyId }, Ct));
        var paid = await Send(new GetProforma(draft.Id));
        Assert.Equal((ProformaStatus.Paid, amount), (paid.Header.Status, paid.Header.PaidAmount));
        Assert.False((await Send(new GetSalesOrder(saved.Id))).Header.AdvanceHold);

        // Aceeasi linie a incasarii nu se leaga de doua ori; proforma platita nu se anuleaza (52221).
        await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Sales.Infrastructure.Proformas.LinkProformaOnReceipt>(services)
            .HandleAsync(new Erp.Finance.Contracts.Treasury.IncasareInregistrata(1, (Erp.Finance.Contracts.Treasury.TreasuryAccountKind)2, "Finance.BankReceipt", 9001,
                "EXT 9001", Today, partner, null, "RON", 1m, amount, amount,
                [new Erp.Finance.Contracts.Treasury.TreasuryMovementLine(1, "INC_CLIENT", amount, amount, issued.Number, null)])
            { CompanyId = Database.CompanyId }, Ct));
        var again = await Send(new GetProforma(draft.Id));
        Assert.Single(again.Payments);
        await InTransaction(async services =>
        {
            var queries = services.GetRequiredService<IProformaQueries>();
            Assert.Single(await queries.GetPaymentsAsync(Database.CompanyId, draft.Id, Ct));
            Assert.Empty(await queries.GetPaymentsAsync(Database.OtherCompanyId, draft.Id, Ct));
        });
        Assert.Equal("SALES_DOCUMENT_LOCKED", await Error(() => Send(new CancelProforma(draft.Id, null, again.Header.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A14")]
    public async Task The_backlog_forecast_gives_the_confirmed_order_at_the_promised_date_plus_the_payment_term()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Prognoză SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(20m);
        FakeStockLedger.Projections[c.Variants[0]] = [.. Enumerable.Repeat(1000m, 60)];
        var saved = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 10m)], Unique("PO-")));
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));
        var order = await Send(new GetSalesOrder(saved.Id));
        var promised = order.Lines[0].Schedules.Count > 0 ? order.Lines[0].Schedules[0].PromisedDate!.Value : Today;

        await InTransaction(async services =>
        {
            var rows = await services.GetRequiredService<ISalesBacklogForecast>().GetOpenAsync(Database.CompanyId, Today, Today.AddDays(120), Ct);
            var row = Assert.Single(rows, r => r.DocumentType == SalesDocumentType.SalesOrder && r.DocumentId == saved.Id);
            Assert.Equal((order.Header.TotalAmount, promised.AddDays(45), false, false), (row.AmountWithVat, row.ExpectedReceiptDate, row.IsAdvance, row.IsOnHold));
        });

        // Cu CreditHold randul ramane, marcat „blocat”.
        await Query<int>("UPDATE sales.SalesOrder SET CreditHold = 1, CreditHoldReason = 1 WHERE Id = @Id; SELECT 1;", new { Id = saved.Id });
        await InTransaction(async services =>
        {
            var rows = await services.GetRequiredService<ISalesBacklogForecast>().GetOpenAsync(Database.CompanyId, Today, Today.AddDays(120), Ct);
            Assert.True(rows.Single(r => r.DocumentType == SalesDocumentType.SalesOrder && r.DocumentId == saved.Id).IsOnHold);
        });
    }

    [Fact]
    public async Task The_confirmation_is_sent_by_email_with_the_pdf_and_logged()
    {
        await Ensure();
        var partner = await Database.CreatePartner("Cafe Confirmare SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(15m);
        var saved = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 4m)], Unique("PO-")));
        Assert.Equal("SALES_DOCUMENT_LOCKED", await Error(() => Send(new SendOrderConfirmation(saved.Id, SendChannel.Email, "comenzi@example.com"))));
        await Send(new ConfirmSalesOrder(saved.Id, saved.RowVersion));

        await Send(new SendOrderConfirmation(saved.Id, SendChannel.Email, "comenzi@example.com"));
        var send = Assert.Single(await Send(new GetSalesOrderSends(saved.Id)));
        Assert.Equal((SendChannel.Email, "comenzi@example.com"), (send.Channel, send.Recipient));
        Assert.NotNull(send.AttachmentId);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.EmailMessage WHERE EntityType = N'Sales.Order' AND EntityId = @Id", new { Id = saved.Id }));
        Assert.True((await Send(new GetSalesOrderPdf(saved.Id))).Content.Length > 1000);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V3-A9")]
    public async Task An_import_creates_draft_orders_skips_the_duplicate_and_blocks_confirmation_until_the_unclear_line_is_resolved()
    {
        await Ensure();
        await Query<int>("UPDATE sales.SalesSettings SET ImportAutoConfirm = 0 WHERE CompanyId = @C; SELECT 1;", new { C = Database.CompanyId });
        var partner = await Database.CreatePartner("Mega Retail Import SRL");
        var warehouse = FakeWarehouseLookup.Add(Database.CompanyId);
        var c = await Catalog(3.5m, 7m);
        var fiscal = await Query<string>("SELECT FiscalCode FROM core.Partner WHERE Id = @P", new { P = partner });
        await Query<int>("""
            INSERT INTO sales.CustomerTerms (CompanyId, PartnerId, CustomerGroupId, PriceListId, CurrencyCode, DefaultWarehouseId, CreatedBy)
            SELECT @C, @P, (SELECT TOP (1) Id FROM sales.CustomerGroup ORDER BY Id), @L, 'RON', @W, 1;
            SELECT 1;
            """, new { C = Database.CompanyId, P = partner, L = c.ListId, W = warehouse });
        var existing = Unique("MR-");
        var before = await Send(Order(partner, c.ListId, warehouse, [Line(c.Variants[0], 1m)], existing));
        await Send(new ConfirmSalesOrder(before.Id, before.RowVersion));

        var first = Unique("MR-");
        var second = Unique("MR-");
        var csv = string.Join("\n",
            "Ref;CUI;Cod;Denumire;Cantitate;Pret",
            $"{first};RO{fiscal};{c.Codes[0]};;12;3,50",
            $"{first};RO{fiscal};;APA PLATA 2L ESTIVAL;6;",
            $"{second};RO{fiscal};{c.Codes[1]};;5;7",
            $"{existing};RO{fiscal};{c.Codes[0]};;1;");
        var profileId = (await Send(new SaveOrderImportProfile(null, Unique("P"), "Mega Retail CSV", partner, ";", true, ",", "dd.MM.yyyy",
            """{"CustomerOrderRef":1,"BuyerFiscalCode":2,"OurCode":3,"Name":4,"Qty":5,"UnitPrice":6}""", true, null))).Id;

        var result = await Send(new ImportSalesOrders(OrderImportFormat.Csv, profileId, "mega.csv", Encoding.UTF8.GetBytes(csv)));
        Assert.Equal((3, 2, 0, 1, 1), (result.Messages, result.Orders, result.Confirmed, result.Duplicates, result.UnresolvedLines));

        var import = await Send(new GetSalesOrderImport(result.ImportId));
        Assert.Equal([ImportMessageStatus.Created, ImportMessageStatus.Created, ImportMessageStatus.Duplicate], import.Messages.Select(m => m.Status));
        var message = import.Messages[0];
        Assert.Equal([ImportLineStatus.Certain, ImportLineStatus.NoMatch], message.Lines.Select(l => l.MatchStatus));
        var orderId = message.SalesOrderId!.Value;
        var draft = await Send(new GetSalesOrder(orderId));
        Assert.Equal((SalesOrderStatus.Draft, orderId, message.Id), (draft.Header.Status, draft.Header.Id, draft.Header.ImportMessageId!.Value));

        // Linia neclara blocheaza confirmarea (52212) pana se rezolva; confirmata cu invatare, catalogul clientului retine randul.
        Assert.Equal("SALES_IMPORT_UNRESOLVED", await Error(() => Send(new ConfirmSalesOrder(orderId, draft.Header.RowVersion))));
        var resolved = await Send(new ResolveImportLine(message.Lines[1].Id, false, c.Variants[1], null, true));
        Assert.All(resolved.Lines, l => Assert.Equal(ImportLineStatus.Certain, l.MatchStatus));
        var full = await Send(new GetSalesOrder(orderId));
        Assert.Equal([c.Variants[0], c.Variants[1]], full.Lines.Select(l => l.ItemVariantId!.Value));
        Assert.Equal(SalesOrderStatus.Confirmed, (await Send(new ConfirmSalesOrder(orderId, full.Header.RowVersion))).Status);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM sales.CustomerItem WHERE PartnerId = @P AND ItemVariantId = @V",
            new { P = partner, V = c.Variants[1] }));
    }
}
