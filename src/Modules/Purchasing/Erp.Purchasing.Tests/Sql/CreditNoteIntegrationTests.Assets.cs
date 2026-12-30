using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Nota de credit pe linia de imobilizare fără NIR (02.04, A5 4.11; 02.15, M2 3.3; R214): cât linia nu e preluată în registru, nota se contează invers facturii
/// („401 = 231” cu minus), iar bucățile și valoarea ei ies din coada „Imobilizări de preluat”; linia preluată e refuzată până la stornarea intrării.
/// </summary>
public sealed partial class CreditNoteIntegrationTests
{
    /// <summary>Intrările MFI-GRP pe linia facturii, cum le-ar da Mijloacele fixe (IGroupAssetIntakeReader; citirea reală are testul ei în AssetSaleIntegrationTests).</summary>
    private readonly Dictionary<long, string> groupIntakes = [];

    protected override void Configure(IServiceCollection services) => services.AddSingleton<IGroupAssetIntakeReader>(new GroupIntakes(groupIntakes));

    private sealed class GroupIntakes(IReadOnlyDictionary<long, string> intakes) : IGroupAssetIntakeReader
    {
        public Task<IReadOnlyDictionary<long, string>> ListAsync(int companyId, IReadOnlyCollection<long> invoiceLineIds, CancellationToken ct) => Task.FromResult(intakes);
    }

    private sealed record AssetInvoice(int Supplier, long InvoiceId, long LineId, int Center, byte Kind)
    {
        public string Account => Kind == 1 ? "231.PRL" : "231.INV";
    }

    /// <summary>Factura validată cu o linie de imobilizare (1 = mijloc fix, 2 = investiție în curs, cu proiectul ei) și TVA dedus în parte.</summary>
    private async Task<AssetInvoice> AssetInvoiceOf(decimal qty, decimal price, byte kind = 1, decimal deductible = 100m, string currency = "RON", DateOnly? date = null)
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var center = await CostCenter();
        var project = kind == 1 ? (int?)null : await Project();
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, currency,
            HeaderOn(Unique("SV "), date ?? Today, center) with { ProjectId = project },
            [new SupplierInvoiceLineInput(null, item, uom, qty, price, null, null, null, deductible, null, null, null, NonStockAssetKind: kind)], null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        return new AssetInvoice(supplier, saved.Id, (await Send(new GetSupplierInvoice(saved.Id))).Lines.Single().Id, center, kind);
    }

    private Task<int> Project() => Query<int>("""
        INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, 'PROJECT', @Code, N'Hală', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Database.CompanyId, Code = Unique("PRJ") });

    /// <summary>Soldul contului 231.INV pe proiecte, din notele documentelor date; proiectele cu sold zero lipsesc.</summary>
    private async Task<Dictionary<int, decimal>> ConstructionByProject(params long[] documents) => (await QueryList<(int Project, decimal Amount)>("""
        SELECT ISNULL(l.ProjectId, 0), SUM(l.DebitRon - l.CreditRon)
        FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        WHERE a.Code = N'231.INV' AND e.SourceDocumentType = @type AND e.SourceDocumentId IN @documents
        GROUP BY l.ProjectId HAVING SUM(l.DebitRon - l.CreditRon) <> 0;
        """, new { type = FacturaFurnizorValidata.DocumentType, documents })).ToDictionary(r => r.Project, r => r.Amount);

    /// <summary>Linia din coada „Imobilizări de preluat”: bucățile, valoarea fără TVA și valoarea de preluat; null = nu mai e în coadă.</summary>
    private async Task<(decimal Qty, decimal Net, decimal Value)?> Pending(AssetInvoice asset)
    {
        IReadOnlyList<AssetPurchaseLineDto> lines = [];
        await InTransaction(async sp => lines = await sp.GetRequiredService<IAssetPurchaseLineReader>().ListAsync(Database.CompanyId, [asset.LineId], Ct));
        return lines.SingleOrDefault() is { } line ? (line.QtyBase, line.NetAmountRon, line.ValueRon) : null;
    }

    private async Task<Dictionary<string, decimal>> AssetBalances(params long[] documents)
    {
        var balances = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var id in documents)
        {
            foreach (var (code, amount) in await Entry(FacturaFurnizorValidata.DocumentType, id))
            {
                balances[code] = balances.GetValueOrDefault(code) + amount;
            }
        }

        return balances;
    }

    /// <summary>Intrarea din registrul de imobilizări, în ciornă sau validată, așa cum o vede Nucleul: legătura liniei facturii pe grupul registrului.</summary>
    private async Task TakeIntoRegister(AssetInvoice asset, decimal qty, LinkState state) => await Execute("""
        INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType, DestDocumentId, DestLineId,
            TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy)
        VALUES (@CompanyId, 'PURCH', @type, @InvoiceId, @LineId, 'FA', 'FixedAssets.AssetIntake', @InvoiceId, @LineId, @transaction, @group, @qty, @state, 1);
        """, new
    {
        Database.CompanyId, type = PurchaseDocumentTypes.SupplierInvoice, asset.InvoiceId, asset.LineId, transaction = await TransactionId("FF-MAN"),
        group = asset.Kind == 1 ? PurchaseConsumptionGroups.AssetIn : PurchaseConsumptionGroups.CipIn, qty, state = (byte)state,
    });

    private Task LeaveRegister(AssetInvoice asset) =>
        Execute("UPDATE core.DocumentLink SET State = 0 WHERE SourceLineId = @LineId AND DestModule = 'FA'", new { asset.LineId });

    private Task<IReadOnlyList<long>> NotesOf(int supplier) =>
        QueryList<long>("SELECT Id FROM purch.SupplierInvoice WHERE PartnerId = @supplier AND DocKind = 3 AND IsInternalReversal = 0 ORDER BY Id", new { supplier });

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [Trait("Criteriu", "02.15-M2-A4")]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_credit_note_on_a_fixed_asset_line_takes_its_pieces_and_their_value_out_of_231_and_of_the_pending_queue(byte kind)
    {
        // 3 × 333,35 = 1.000,05 + TVA 210,01, dedus 50%: 105,01 pe 4426, 105,00 în valoarea de preluat.
        var asset = await AssetInvoiceOf(3m, 333.35m, kind, 50m);
        Assert.Equal((3m, 1000.05m, 1105.05m), await Pending(asset));

        var noteId = await Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        var line = (await Send(new GetSupplierInvoice(noteId))).Lines.Single();
        Assert.Equal((kind, -1m, 333.35m, 50m), (line.NonStockAssetKind, line.Qty, line.UnitPrice, line.DeductiblePct));

        await Settle(asset.Supplier);
        // Nota singură: 333,35 + TVA 70,00, din care 35,00 în valoarea scoasă de pe 231.
        Assert.Equal(new Dictionary<string, decimal> { ["401"] = 403.35m, ["4426"] = -35m, [asset.Account] = -368.35m }, await AssetBalances(noteId));
        var balances = await AssetBalances(asset.InvoiceId, noteId);
        Assert.Equal((2m, 666.70m, Of(balances, asset.Account)), (await Pending(asset))!.Value);

        // Bucățile rămase: linia iese din coadă, iar conturile facturii ajung la zero.
        var restId = await Credit(asset.InvoiceId, asset.LineId, 2m, asset.Center);
        await Settle(asset.Supplier);
        Assert.Null(await Pending(asset));
        balances = await AssetBalances(asset.InvoiceId, noteId, restId);
        Assert.Equal((0m, 0m, 0m), (Of(balances, asset.Account), Of(balances, "401"), Of(balances, "4426")));
        Assert.Equal(DocumentLinkErrorCodes.LinkQtyExceeded, (await Refused(() => Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center))).Code);

        // Stornarea notei readuce bucățile ei în coadă, cu valoarea lor.
        await UndoAllocations(restId);
        await Send(new ReverseSupplierInvoice(restId, "Notă greșită"));
        Assert.Equal((2m, 666.70m, 736.70m), await Pending(asset));
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(33.333333, 100, "RON", 33.34, 0.01)] // Factura 100,00; trei note de 33,33 fac 99,99.
    [InlineData(50.005, 100, "RON", 50.00, -0.01)] // 150,02 pe factură, 150,03 pe trei note.
    [InlineData(33.40, 50, "RON", 36.92, 0.02)] // Netul se împarte exact; TVA-ul nedeductibil e 10,52 pe factură și 3 × 3,50 pe note.
    [InlineData(10.01, 100, "EUR", 49.82, -0.01)] // 30,03 EUR × 4,9777 = 149,48 lei; trei note de 49,83.
    public async Task The_note_for_the_last_pieces_leaves_nothing_on_231_whatever_the_rounding(double price, int deductible, string currency, double last, double rest)
    {
        var day = Today.AddDays(-4);
        await TestExchangeRate.SetAsync(Database.ConnectionString, "EUR", day.AddDays(-1), 4.9777m);
        var asset = await AssetInvoiceOf(3m, (decimal)price, 1, deductible, currency, day);
        var notes = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            notes.Add(await Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center));
        }

        await Settle(asset.Supplier);

        // Documentul ultimei note e ca al celorlalte; numai contarea ei ia și restul, pe cheltuială.
        var lines = new List<SupplierInvoiceLineDto>();
        foreach (var note in notes)
        {
            lines.Add((await Send(new GetSupplierInvoice(note))).Lines.Single());
        }

        Assert.Single(lines.Select(l => (l.NetAmount, l.VatAmount)).Distinct());
        Assert.Equal([null, null, -(decimal)rest], lines.Select(l => l.CostAdjustmentRon));
        var balances = await AssetBalances(notes[2]);
        Assert.Equal((-(decimal)last, (decimal)rest), (Of(balances, "231.PRL"), Of(balances, "628")));
        Assert.Equal(0m, Of(await AssetBalances([asset.InvoiceId, .. notes]), "231.PRL"));
        Assert.Null(await Pending(asset));

        // Bucata readusă de stornarea primei note are în coadă exact soldul de pe 231, fără parte cu minus, iar creditată din nou lasă iar zero.
        await UndoAllocations(notes[0]);
        notes.Add((await Send(new ReverseSupplierInvoice(notes[0], "Notă greșită"))).Id);
        await Settle(asset.Supplier);
        var left = (await Pending(asset))!.Value;
        Assert.Equal((1m, Of(await AssetBalances([asset.InvoiceId, .. notes]), "231.PRL")), (left.Qty, left.Value));
        Assert.InRange(left.Net, 0m, left.Value);
        notes.Add(await Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center));
        await Settle(asset.Supplier);
        Assert.Equal(0m, Of(await AssetBalances([asset.InvoiceId, .. notes]), "231.PRL"));
        Assert.Null(await Pending(asset));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_rebate_of_the_whole_remaining_value_leaves_the_pieces_with_no_value_and_231_at_zero()
    {
        // 3 × 33,40 cu TVA dedus 50%: după o bucată creditată rămân 66,80 și 7,02 TVA nedeductibil; reducerea de 66,80 are 7,01.
        var asset = await AssetInvoiceOf(3m, 33.40m, deductible: 50m);
        var byPieces = await Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        Assert.Equal((2m, 66.80m, 73.82m), await Pending(asset));
        var rebate = await RebateDraft(asset.InvoiceId, (asset.LineId, 66.80m));
        await Send(new ValidateSupplierInvoice(rebate));
        await Settle(asset.Supplier);

        Assert.Equal((2m, 0m, 0m), await Pending(asset));
        var balances = await AssetBalances(asset.InvoiceId, byPieces, rebate);
        Assert.Equal((0m, 0.01m), (Of(balances, "231.PRL"), Of(balances, "628")));
        Assert.Empty(await CostDocuments(rebate));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_note_on_a_fixed_asset_line_keeps_the_vat_of_the_invoice_whatever_the_request_or_the_supplier_say_today()
    {
        var asset = await AssetInvoiceOf(2m, 1000m, deductible: 50m);
        var noteId = await CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        var invoiced = (await Send(new GetSupplierInvoice(asset.InvoiceId))).Lines.Single();
        var otherRate = await Query<int>("SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] NOT IN (0, 21) ORDER BY Id");
        async Task Resave(int? vatRateId, string? type, decimal? deductible)
        {
            var draft = await Send(new GetSupplierInvoice(noteId));
            await Send(new SaveSupplierInvoice(noteId, null, asset.Supplier, null, HeaderOn(draft.Header.SupplierDocNo, Today, asset.Center),
                [new SupplierInvoiceLineInput(draft.Lines[0].Id, draft.Lines[0].ItemVariantId, null, 1m, 1000m, null, vatRateId, type, deductible, null, null, null)], null,
                draft.Header.RowVersion));
            var line = (await Send(new GetSupplierInvoice(noteId))).Lines.Single();
            Assert.Equal((invoiced.VatRateId, "A-S21", 50m, -210m), (line.VatRateId, line.VatOperationType, line.DeductiblePct, line.VatAmount));
        }

        // Cererea nu schimbă TVA-ul liniei, deci nici nu cere dreptul de a-l schimba.
        Permissions.Remove(PurchasingPermissions.InvoiceEditVat);
        await Resave(otherRate, "A-NOD", 100m);
        // Furnizorul devenit inactiv ANAF: propunerea de azi ar fi A-NOD, cu TVA nedeductibil.
        await Execute("UPDATE core.Partner SET AnafInactive = 1 WHERE Id = @Supplier", new { asset.Supplier });
        await Resave(null, null, null);
        await Send(new ValidateSupplierInvoice(noteId));
        var restId = await Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        await Settle(asset.Supplier);

        Assert.All(await AssetBalances(asset.InvoiceId, noteId, restId), kv => Assert.Equal(0m, kv.Value));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task An_ordinary_line_called_an_asset_in_the_request_still_needs_the_right_to_change_the_vat()
    {
        var (supplier, invoiceId, lineId, center) = await ServiceInvoice(10m, 10m);
        var noteId = await CreditDraft(invoiceId, lineId, 4m, center);
        var draft = await Send(new GetSupplierInvoice(noteId));
        Task Resave(string? type) => Send(new SaveSupplierInvoice(noteId, null, supplier, null, HeaderOn(draft.Header.SupplierDocNo, Today, center),
            [new SupplierInvoiceLineInput(draft.Lines[0].Id, draft.Lines[0].ItemVariantId, null, 4m, 10m, null, null, type, null, null, null, null, NonStockAssetKind: 1)], null,
            draft.Header.RowVersion));

        Permissions.Remove(PurchasingPermissions.InvoiceEditVat);
        Assert.Equal(InvoiceErrorCodes.VatTypeLocked, (await Refused(() => Resave("A-NOD"))).Code);
        await Resave(null);
        var line = (await Send(new GetSupplierInvoice(noteId))).Lines.Single();
        Assert.Equal((0, draft.Lines[0].VatOperationType), (line.NonStockAssetKind, line.VatOperationType));
    }

    /// <summary>Factura și notele fără centru de cost: restul se contează ca orice cheltuială fără centru, pe cel implicit al firmei.</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_rounding_rest_of_notes_without_a_cost_center_goes_to_the_default_one_of_the_company()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("SV "), Today, null),
            [new SupplierInvoiceLineInput(null, item, uom, 3m, 33.333333m, null, null, null, null, null, null, null, NonStockAssetKind: 1)], null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        var lineId = (await Send(new GetSupplierInvoice(saved.Id))).Lines.Single().Id;
        var notes = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            notes.Add((await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
                [new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, saved.Id, lineId, 1m, null, null)], HeaderOn(Unique("NC "), Today, null)))).Id);
            await Send(new ValidateSupplierInvoice(notes[i]));
        }

        var center = await CostCenter();
        await SettleWithExpenses(supplier, center);

        Assert.Equal((0m, 0.01m), (Of(await AssetBalances([saved.Id, .. notes]), "231.PRL"), Of(await AssetBalances(notes[2]), "628")));
        Assert.Equal(center, await Query<int>("""
            SELECT l.CostCenterId FROM fin.JournalLine AS l JOIN fin.JournalEntry AS e ON e.Id = l.EntryId JOIN fin.GlAccount AS a ON a.Id = l.AccountId
            WHERE a.Code = N'628' AND e.SourceDocumentType = @type AND e.SourceDocumentId = @note;
            """, new { type = FacturaFurnizorValidata.DocumentType, note = notes[2] }));
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [Trait("Criteriu", "02.15-M2-A6")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_note_on_a_split_construction_line_takes_the_value_off_the_projects_of_the_invoice(bool byPct)
    {
        var (supplier, (item, uom), center) = (await NewSupplier(), await ServiceItem(), await CostCenter());
        var (first, second, other) = (await Project(), await Project(), await Project());
        InvoiceSplitInput Part(int project, decimal pct) => byPct ? new(null, project, pct, null) : new(null, project, null, pct * 10m);
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("SV "), Today, center) with { ProjectId = other },
            [new SupplierInvoiceLineInput(null, item, uom, 1m, 1000m, null, null, null, null, null, first, null, [Part(first, 60m), Part(second, 40m)], 2)], null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        var lineId = (await Send(new GetSupplierInvoice(saved.Id))).Lines.Single().Id;

        // Reducerea de 100 scade 60 și 40, nu tot de pe proiectul liniei.
        var rebate = await RebateDraft(saved.Id, (lineId, 100m));
        await Send(new ValidateSupplierInvoice(rebate));
        await Settle(supplier);
        Assert.Equal(new Dictionary<int, decimal> { [first] = 540m, [second] = 360m }, await ConstructionByProject(saved.Id, rebate));
        await UndoAllocations(rebate);
        var reversal = (await Send(new ReverseSupplierInvoice(rebate, "Notă greșită"))).Id;

        // Nota pe bucată, cu alt proiect în cerere (pe antet, pe linie și în repartizare): rămân cele ale facturii.
        var noteId = await CreditDraft(saved.Id, lineId, 1m, center);
        var draft = await Send(new GetSupplierInvoice(noteId));
        await Send(new SaveSupplierInvoice(noteId, null, supplier, null, HeaderOn(draft.Header.SupplierDocNo, Today, center) with { ProjectId = other },
            [new SupplierInvoiceLineInput(draft.Lines[0].Id, item, null, 1m, 1000m, null, null, null, null, null, other, null, [new(null, other, 100m, null)])], null,
            draft.Header.RowVersion));
        var resaved = await Send(new GetSupplierInvoice(noteId));
        Assert.Equal(first, resaved.Lines.Single().ProjectId);
        Assert.Equal([(first, -600m), (second, -400m)], resaved.Splits!.Select(s => (s.ProjectId!.Value, s.AmountRon)));
        await Send(new ValidateSupplierInvoice(noteId));
        await Settle(supplier);
        Assert.Empty(await ConstructionByProject(saved.Id, rebate, reversal, noteId));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [Trait("Criteriu", "02.15-M2-A6")]
    public async Task A_note_on_a_construction_line_takes_the_project_of_the_line_not_the_one_of_a_header()
    {
        var (supplier, (item, uom), center) = (await NewSupplier(), await ServiceItem(), await CostCenter());
        var (ofLine, ofInvoice, ofNote) = (await Project(), await Project(), await Project());
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("SV "), Today, center) with { ProjectId = ofInvoice },
            [
                new SupplierInvoiceLineInput(null, item, uom, 2m, 1000m, null, null, null, null, null, ofLine, null, NonStockAssetKind: 2),
                new SupplierInvoiceLineInput(null, item, uom, 1m, 500m, null, null, null, null, null, null, null, NonStockAssetKind: 2),
            ], null, null));
        // Ca la linia adusă din comandă fără proiect: rămâne goală, iar contarea ia proiectul din antetul facturii.
        await Execute("UPDATE purch.SupplierInvoiceLine SET ProjectId = NULL WHERE InvoiceId = @Id AND LineNumber = 2", new { saved.Id });
        await Send(new ValidateSupplierInvoice(saved.Id));
        var lines = (await Send(new GetSupplierInvoice(saved.Id))).Lines;
        Assert.Equal([ofLine, null], lines.Select(l => l.ProjectId));

        var note = await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [.. lines.Select(l => new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, saved.Id, l.Id, 1m, null, null))],
            HeaderOn(Unique("NC "), Today, center) with { ProjectId = ofNote }));
        await Send(new ValidateSupplierInvoice(note.Id));
        await Settle(supplier);
        // Linia cu proiectul ei și linia care îl ia din antetul facturii; antetul notei nu contează.
        Assert.Equal(new Dictionary<int, decimal> { [ofLine] = -1000m, [ofInvoice] = -500m }, await ConstructionByProject(note.Id));

        var rebate = await RebateDraft(saved.Id, (lines[0].Id, 100m));
        Assert.Equal(ofLine, (await Send(new GetSupplierInvoice(rebate))).Lines.Single().ProjectId);
        await Send(new ValidateSupplierInvoice(rebate));
        await Settle(supplier);
        Assert.Equal(new Dictionary<int, decimal> { [ofLine] = 900m }, await ConstructionByProject(saved.Id, note.Id, rebate));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_credit_note_takes_the_fixed_asset_line_together_with_the_other_lines_of_the_invoice()
    {
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var center = await CostCenter();
        var saved = await Send(new SaveSupplierInvoice(null, await TransactionId("FF-MAN"), supplier, "RON", HeaderOn(Unique("SV "), Today, center),
            [
                new SupplierInvoiceLineInput(null, item, uom, 10m, 10m, null, null, null, null, null, null, null),
                new SupplierInvoiceLineInput(null, item, uom, 1m, 1000m, null, null, null, null, null, null, null, NonStockAssetKind: 1),
            ], null, null));
        await Send(new ValidateSupplierInvoice(saved.Id));
        var lines = (await Send(new GetSupplierInvoice(saved.Id))).Lines;

        var note = await Send(new GenerateSupplierCreditNote(await TransactionId("FS-FF"),
            [.. lines.Select(l => new GenerationPick(PurchaseDocumentTypes.SupplierInvoice, saved.Id, l.Id, l.NonStockAssetKind == 0 ? 4m : 1m, null, null))],
            HeaderOn(Unique("NC "), Today, center)));
        await Send(new ValidateSupplierInvoice(note.Id));
        await Settle(supplier);

        Assert.Equal(new Dictionary<string, decimal> { ["401"] = 1258.40m, ["4426"] = -218.40m, ["628"] = -40m, ["231.PRL"] = -1000m }, await AssetBalances(note.Id));
    }

    [Theory]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [InlineData(1, LinkState.Draft)]
    [InlineData(1, LinkState.Active)]
    [InlineData(2, LinkState.Active)]
    public async Task A_line_already_in_the_asset_register_is_refused_until_its_intake_is_reversed(byte kind, LinkState state)
    {
        var asset = await AssetInvoiceOf(3m, 1000m, kind);
        // Ciornele de dinaintea preluării: nota pe bucăți și reducerea de preț.
        var byPieces = await CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        var rebate = await RebateDraft(asset.InvoiceId, (asset.LineId, 100m));
        await TakeIntoRegister(asset, 1m, state);

        var draft = await Send(new GetSupplierInvoice(byPieces));
        foreach (var action in new Func<Task>[]
        {
            () => CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center),
            () => RebateDraft(asset.InvoiceId, (asset.LineId, 50m)),
            () => Send(new SaveSupplierInvoice(byPieces, null, asset.Supplier, null, HeaderOn(draft.Header.SupplierDocNo, Today, asset.Center),
                [new SupplierInvoiceLineInput(draft.Lines[0].Id, draft.Lines[0].ItemVariantId, null, 1m, 1000m, null, null, null, null, null, null, null)], null,
                draft.Header.RowVersion)),
            () => Send(new ValidateSupplierInvoice(byPieces)),
            () => Send(new ValidateSupplierInvoice(rebate)),
            () => Send(new ReverseSupplierInvoice(asset.InvoiceId, "Factură greșită")),
        })
        {
            var refused = await Refused(action);
            Assert.Equal(DocumentLinkErrorCodes.SourceLineLocked, refused.Code);
            Assert.Contains("registrul de imobilizări", refused.Message, StringComparison.Ordinal);
        }

        Assert.Equal([byPieces, rebate], await NotesOf(asset.Supplier));

        // După stornarea intrării, amândouă trec.
        await LeaveRegister(asset);
        await Send(new ValidateSupplierInvoice(byPieces));
        await Send(new ValidateSupplierInvoice(rebate));
        Assert.Equal((2m, 1900m, 1900m), await Pending(asset));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [Trait("Criteriu", "02.15-M5-3.6")]
    public async Task A_line_whose_asset_entered_by_the_group_transfer_is_not_credited_and_not_moved_to_expense_but_its_invoice_can_be_reversed()
    {
        var asset = await AssetInvoiceOf(2m, 1000m);
        var byPieces = await CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        var draft = await Send(new GetSupplierInvoice(byPieces));
        groupIntakes[asset.LineId] = "MFI-GRP 12";

        foreach (var action in new Func<Task>[]
        {
            () => CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center),
            () => RebateDraft(asset.InvoiceId, (asset.LineId, 50m)),
            () => Send(new SaveSupplierInvoice(byPieces, null, asset.Supplier, null, HeaderOn(draft.Header.SupplierDocNo, Today, asset.Center),
                [new SupplierInvoiceLineInput(draft.Lines[0].Id, draft.Lines[0].ItemVariantId, null, 1m, 1000m, null, null, null, null, null, null, null)], null,
                draft.Header.RowVersion)),
            () => Send(new ValidateSupplierInvoice(byPieces)),
            () => InTransaction(sp => sp.GetRequiredService<IAssetPurchaseLineRelease>().ReleaseAsync(asset.InvoiceId, asset.LineId, "Nu e imobilizare", Ct)),
        })
        {
            var refused = await Refused(action);
            Assert.Equal(DocumentLinkErrorCodes.SourceLineLocked, refused.Code);
            Assert.Contains("transferul în grup MFI-GRP 12", refused.Message, StringComparison.Ordinal);
        }

        // Factura greșită se stornează și se înregistrează din nou, fără să se atingă intrarea (M5.8).
        await Send(new CancelSupplierInvoice(byPieces));
        await Send(new ReverseSupplierInvoice(asset.InvoiceId, "Factură greșită"));
    }

    /// <summary>
    /// Linia rămasă închisă în Nucleu după ce vânzătorul din grup și-a stornat vânzarea (M5.8; starea o arată AssetSaleIntegrationTests): închiderea nu oprește nota, iar
    /// 231 ajunge la zero.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    [Trait("Criteriu", "02.15-M5-3.6")]
    public async Task A_line_left_closed_by_a_cancelled_group_transfer_is_credited_like_any_other()
    {
        var asset = await AssetInvoiceOf(3m, 1000m);
        await InTransaction(sp => sp.GetRequiredService<IDocumentLinkService>().CloseLineAsync(new SourceLineKey(PurchaseDocumentTypes.Module,
            PurchaseDocumentTypes.SupplierInvoice, asset.InvoiceId, asset.LineId, PurchaseConsumptionGroups.AssetIn), 3m, "Preluată prin transferul în grup", Ct));

        var first = await Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        var rest = await Credit(asset.InvoiceId, asset.LineId, 2m, asset.Center);
        await Settle(asset.Supplier);
        Assert.Equal(0m, Of(await AssetBalances(asset.InvoiceId, first, rest), "231.PRL"));
        Assert.Null(await Pending(asset));

        await UndoAllocations(rest);
        await Send(new ReverseSupplierInvoice(rest, "Notă greșită"));
        Assert.Equal((2m, 2000m, 2000m), await Pending(asset));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task The_procedure_refuses_an_asset_kind_the_credited_invoice_line_does_not_have()
    {
        const string message = "nota de credit ia felul liniei pe care o scade";
        var asset = await AssetInvoiceOf(2m, 1000m);
        var noteId = await CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        async Task<SqlException> Save(string before) => await Assert.ThrowsAsync<SqlException>(() => Execute(
            $"SET XACT_ABORT ON; BEGIN TRANSACTION; {before} {SaveInvoiceSql} COMMIT;",
            new { id = noteId, company = Database.CompanyId, reason = (byte?)null, actor = Database.AdminId, asset.InvoiceId, asset.LineId }));

        // Linia facturii e obișnuită, are alt fel sau e a altei firme; altfel nota ar scădea un 231 pe care factura nu l-a pus.
        foreach (var before in new[]
        {
            "UPDATE purch.SupplierInvoiceLine SET NonStockAssetKind = 0 WHERE Id = @LineId;",
            "UPDATE purch.SupplierInvoiceLine SET NonStockAssetKind = 2 WHERE Id = @LineId;",
            "UPDATE purch.SupplierInvoice SET CompanyId = (SELECT MIN(Id) FROM core.Company WHERE Id <> @company) WHERE Id = @InvoiceId;",
        })
        {
            var refused = await Save(before);
            Assert.Equal(53016, refused.Number);
            Assert.Contains(message, refused.Message, StringComparison.Ordinal);
        }

        // Neatinsă, aceeași ciornă se salvează.
        await Execute(SaveInvoiceSql, new { id = noteId, company = Database.CompanyId, reason = (byte?)null, actor = Database.AdminId });
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_price_rebate_on_a_fixed_asset_line_lowers_only_its_value_and_is_reversed_only_before_the_intake()
    {
        var asset = await AssetInvoiceOf(2m, 1000m, deductible: 50m);
        var rebate = await RebateDraft(asset.InvoiceId, (asset.LineId, 100m));
        var line = (await Send(new GetSupplierInvoice(rebate))).Lines.Single();
        Assert.Equal((InvoiceLineKind.Service, (byte)1, -100m, 50m), (line.LineKind, line.NonStockAssetKind, line.NetAmount, line.DeductiblePct));
        await Send(new ValidateSupplierInvoice(rebate));
        await Settle(asset.Supplier);

        // Nota scade 231 cu 100 + TVA-ul nedeductibil (10,50); nu e marfă, deci fără corecție de cost.
        Assert.Equal(new Dictionary<string, decimal> { ["401"] = 121m, ["4426"] = -10.50m, ["231.PRL"] = -110.50m }, await AssetBalances(rebate));
        Assert.Empty(await CostDocuments(rebate));
        Assert.Null((await Send(new GetSupplierInvoice(rebate))).Lines.Single().CostAdjustmentRon);
        Assert.Equal((2m, 1900m, 2099.50m), await Pending(asset));

        // Bucățile nu se mai creditează la prețul întreg cât timp linia are o reducere, iar reducerea nu trece de valoarea rămasă.
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, (await Refused(() => CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center))).Code);
        Assert.Equal(InvoiceErrorCodes.RebateExceeded, (await Refused(() => RebateDraft(asset.InvoiceId, (asset.LineId, 1900.01m)))).Code);

        // Preluată la valoarea redusă: reducerea nu se mai stornează; după stornarea intrării, da.
        await TakeIntoRegister(asset, 2m, LinkState.Active);
        await UndoAllocations(rebate);
        Assert.Equal(DocumentLinkErrorCodes.SourceLineLocked, (await Refused(() => Send(new ReverseSupplierInvoice(rebate, "Notă greșită")))).Code);
        await LeaveRegister(asset);
        await Send(new ReverseSupplierInvoice(rebate, "Notă greșită"));
        Assert.Equal((2m, 2000m, 2210m), await Pending(asset));
        await Credit(asset.InvoiceId, asset.LineId, 2m, asset.Center);
        Assert.Null(await Pending(asset));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_credit_note_by_pieces_is_reversed_after_the_other_pieces_entered_the_register()
    {
        var asset = await AssetInvoiceOf(3m, 1000m);
        var noteId = await Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        await TakeIntoRegister(asset, 2m, LinkState.Active);

        await Send(new ReverseSupplierInvoice(noteId, "Notă greșită"));

        // Bucata notei revine: din 3 facturate, 2 sunt preluate.
        IReadOnlyList<AvailableLine> available = [];
        await InTransaction(async sp => available = await sp.GetRequiredService<IDocumentLinkService>().GetAvailableAsync(
            [new SourceLineKey(PurchaseDocumentTypes.Module, PurchaseDocumentTypes.SupplierInvoice, asset.InvoiceId, asset.LineId, PurchaseConsumptionGroups.AssetIn)], Ct));
        var line = Assert.Single(available);
        Assert.Equal((3m, 2m, 1m), (line.Total, line.Consumed, line.Available));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_credit_note_by_pieces_followed_by_a_rebate_is_reversed_only_before_the_intake()
    {
        // 3 × 1.000, o bucată creditată, apoi 200 reducere: rămân 2 bucăți la 1.800. Preluate la 900, bucata întoarsă ar avea 2.800 / 3, nu 1.000.
        var asset = await AssetInvoiceOf(3m, 1000m);
        var noteId = await Credit(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        await Send(new ValidateSupplierInvoice(await RebateDraft(asset.InvoiceId, (asset.LineId, 200m))));
        Assert.Equal((2m, 1800m, 1800m), await Pending(asset));
        await TakeIntoRegister(asset, 2m, LinkState.Active);

        Assert.Equal(DocumentLinkErrorCodes.SourceLineLocked, (await Refused(() => Send(new ReverseSupplierInvoice(noteId, "Notă greșită")))).Code);
        await LeaveRegister(asset);
        await Send(new ReverseSupplierInvoice(noteId, "Notă greșită"));
        Assert.Equal((3m, 2800m, 2800m), await Pending(asset));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_credit_note_on_a_fixed_asset_line_keeps_the_price_and_the_asset_kind_of_the_invoice()
    {
        var asset = await AssetInvoiceOf(2m, 1000m);
        var noteId = await CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        var draft = await Send(new GetSupplierInvoice(noteId));
        Task<SupplierInvoiceSaved> Resave(decimal price, byte? kind = null) => Send(new SaveSupplierInvoice(noteId, null, asset.Supplier, null,
            HeaderOn(draft.Header.SupplierDocNo, Today, asset.Center),
            [new SupplierInvoiceLineInput(draft.Lines[0].Id, draft.Lines[0].ItemVariantId, null, 1m, price, null, null, null, null, null, null, null, NonStockAssetKind: kind)], null,
            draft.Header.RowVersion));
        var refused = await Refused(() => Resave(900m));
        Assert.Equal(InvoiceErrorCodes.CreditWholeLine, refused.Code);
        Assert.Contains("reducere de preț", refused.Message, StringComparison.Ordinal);

        // Ciorna de dinaintea regulii, fără felul de imobilizare: refuzată la validare, reparată la salvare, orice fel ar trimite cererea.
        await Execute("UPDATE purch.SupplierInvoiceLine SET NonStockAssetKind = 0 WHERE InvoiceId = @noteId", new { noteId });
        Assert.Equal(InvoiceErrorCodes.CreditAssetLine, (await Refused(() => Send(new ValidateSupplierInvoice(noteId)))).Code);
        await Resave(1000m, 0);
        Assert.Equal((byte)1, (await Send(new GetSupplierInvoice(noteId))).Lines.Single().NonStockAssetKind);
        await Send(new ValidateSupplierInvoice(noteId));
        Assert.Equal((1m, 1000m, 1000m), await Pending(asset));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A5-4.11")]
    public async Task A_fixed_asset_line_received_before_the_invoice_still_has_no_credit_note()
    {
        var warehouse = await NewWarehouse();
        var supplier = await NewSupplier();
        var (item, uom) = await ServiceItem();
        var center = await CostCenter();
        var receipt = await Send(new SaveGoodsReceipt(null, await TransactionId("NIR-MAN"), supplier, null, warehouse, Today, null, SupplierDocKind.DeliveryNote, Unique("AV "),
            Today, null, [new GoodsReceiptLineInput(null, item, uom, 1m, null, 1000m, null, null, null, null, false, null, null, null, 1)], null));
        await Send(new ValidateGoodsReceipt(receipt.Id));
        var generated = await Send(new GenerateSupplierInvoice(await TransactionId("FF-NIR"),
            [new GenerationPick(PurchaseDocumentTypes.GoodsReceipt, receipt.Id, (await Send(new GetGoodsReceipt(receipt.Id))).Lines[0].Id, 1m, null, null)],
            HeaderOn(Unique("FN "), Today, center)));
        await Send(new ValidateSupplierInvoice(generated.Id));
        var lineId = (await Send(new GetSupplierInvoice(generated.Id))).Lines.Single().Id;

        foreach (var action in new Func<Task>[] { () => CreditDraft(generated.Id, lineId, 1m, center), () => RebateDraft(generated.Id, (lineId, 100m)) })
        {
            var refused = await Refused(action);
            Assert.Equal(InvoiceErrorCodes.CreditAssetLine, refused.Code);
            Assert.Contains("NIR", refused.Message, StringComparison.Ordinal);
        }

        Assert.Empty(await NotesOf(supplier));
    }

    [Theory]
    [Trait("Criteriu", "02.15-M2-A4")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_line_with_a_credit_note_does_not_move_to_expense_until_the_note_is_cancelled_or_reversed(bool validated)
    {
        var asset = await AssetInvoiceOf(2m, 1000m);
        var noteId = await CreditDraft(asset.InvoiceId, asset.LineId, 1m, asset.Center);
        if (validated)
        {
            await Send(new ValidateSupplierInvoice(noteId));
        }

        Task Release() => InTransaction(sp => sp.GetRequiredService<IAssetPurchaseLineRelease>().ReleaseAsync(asset.InvoiceId, asset.LineId, "Nu e imobilizare", Ct));
        Assert.Equal(53431, await SqlError(Release));

        if (validated)
        {
            await Send(new ReverseSupplierInvoice(noteId, "Notă greșită"));
        }
        else
        {
            await Send(new CancelSupplierInvoice(noteId));
        }

        await Release();
        Assert.Null(await Pending(asset));
    }
}
