using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Listele de preturi ale furnizorilor, inlocuirea lor (A1-A11), propunerea de pret din baza (A1-A10) si importurile din Excel ale catalogului si ale
/// listelor (02.04, A1.3), pe SQL Server real.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SupplierPriceIntegrationTests(PurchasingDatabase database) : PurchasingTestBase(database), IClassFixture<PurchasingDatabase>
{
    private static readonly DateOnly Jan = new(2027, 1, 1);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private async Task<(int VariantId, string Sku, int BaseUom, string BaseUomCode, int BoxUom, string BoxUomCode)> NewVariant()
    {
        var code = Unique("PR");
        var item = await Query<(int ItemId, int Base, int Box)>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            DECLARE @Box int = (SELECT TOP (1) Id FROM core.UnitOfMeasure WHERE Id <> @Base AND IsActive = 1 ORDER BY Id);
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1), (@ItemId, @Box, 12);
            SELECT @ItemId AS ItemId, @Base AS [Base], @Box AS Box;
            """, new { Code = code });
        var variant = await Query<int>("""
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { item.ItemId, Code = code });
        var baseCode = await Query<string>("SELECT Code FROM core.UnitOfMeasure WHERE Id = @Id", new { Id = item.Base });
        var boxCode = await Query<string>("SELECT Code FROM core.UnitOfMeasure WHERE Id = @Id", new { Id = item.Box });
        return (variant, code, item.Base, baseCode, item.Box, boxCode);
    }

    private async Task<int> NewSupplier()
    {
        var code = Unique("F");
        return await Query<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, @Code, 1, @Code, 0, 1, 1, N'Str. Test 1', N'Ploiești', N'PH', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = code });
    }

    private static SaveSupplierPriceList List(int partner, string code, DateOnly from, DateOnly? to, params PriceLineInput[] lines) =>
        new(null, partner, code, "Lista " + code, "RON", false, from, to, null, null, lines, null);

    private static PriceLineInput Line(int variant, int uom, decimal minQty, decimal price, decimal discount = 0m) => new(variant, uom, minQty, price, discount, null, null);

    private async Task<int> ActiveList(int partner, string code, DateOnly from, DateOnly? to, params PriceLineInput[] lines)
    {
        var saved = await Send(List(partner, code, from, to, lines));
        await Send(new ActivateSupplierPriceList(saved.Id));
        return saved.Id;
    }

    private async Task<(byte Status, DateOnly? ValidTo)> State(int id)
    {
        var row = await Query<(byte Status, DateTime? ValidTo)>("SELECT Status, ValidTo FROM purch.SupplierPriceList WHERE Id = @id", new { id });
        return (row.Status, row.ValidTo is { } d ? DateOnly.FromDateTime(d) : null);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A11")]
    public async Task Activating_a_new_list_closes_the_replaced_one_the_day_before_and_an_overlap_without_replacement_is_refused()
    {
        var supplier = await NewSupplier();
        var (variant, _, baseUom, _, _, _) = await NewVariant();
        var first = await ActiveList(supplier, "L1", Jan, null, Line(variant, baseUom, 0, 1.21m), Line(variant, baseUom, 4800, 1.18m));
        Assert.Equal((PriceListStatus.Active, null), await State(first));

        // Lista noua incepe la 1 martie: cea veche se inchide pe 28 februarie si devine „inlocuita”; evenimentul se publica pentru lista noua.
        var second = await Send(List(supplier, "L2", new DateOnly(2027, 3, 1), null, Line(variant, baseUom, 0, 1.30m)));
        var change = await Send(new ActivateSupplierPriceList(second.Id));
        Assert.Equal(1, change.ReplacedLists);
        Assert.Equal((PriceListStatus.Replaced, new DateOnly(2027, 2, 28)), await State(first));
        Assert.Equal((PriceListStatus.Active, null), await State(second.Id));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%PreturiFurnizorModificate' AND Payload LIKE @like",
            new { like = $"%\"priceListId\":{second.Id},%" }));

        // O lista care incepe inaintea celei active, pe aceeasi varianta si acelasi prag, nu o inlocuieste: 53004; ramane ciorna.
        var early = await Send(List(supplier, "L3", new DateOnly(2027, 2, 1), null, Line(variant, baseUom, 0, 1.00m)));
        Assert.Equal("PURCH_PRICE_LIST_OVERLAP", (await Refused(() => Send(new ActivateSupplierPriceList(early.Id)))).Code);
        Assert.Equal((PriceListStatus.Draft, null), await State(early.Id));

        // Una cu sfarsit, in interiorul uneia deschise, ar lasa gol dupa ea: tot 53004.
        var bounded = await Send(List(supplier, "L4", new DateOnly(2027, 6, 1), new DateOnly(2027, 6, 30), Line(variant, baseUom, 0, 1.10m)));
        Assert.Equal("PURCH_PRICE_LIST_OVERLAP", (await Refused(() => Send(new ActivateSupplierPriceList(bounded.Id)))).Code);

        // Alt prag sau alta varianta nu se suprapune; alta moneda nu intra in conflict.
        var (other, _, otherUom, _, _, _) = await NewVariant();
        var disjoint = await Send(List(supplier, "L5", new DateOnly(2027, 2, 1), null, Line(variant, baseUom, 100, 1.05m), Line(other, otherUom, 0, 2m)));
        await Send(new ActivateSupplierPriceList(disjoint.Id));
        await Query<int>("UPDATE core.Currency SET IsActive = 1 WHERE Code = 'EUR'; SELECT 1");
        var eurSaved = await Send(List(supplier, "L6", new DateOnly(2027, 2, 1), null, Line(variant, baseUom, 0, 0.25m)) with { CurrencyCode = "EUR" });
        await Send(new ActivateSupplierPriceList(eurSaved.Id));

        // Inchiderea manuala: valabila pana la data, apoi nimic.
        var closed = await Send(new CloseSupplierPriceList(second.Id, new DateOnly(2027, 12, 31)));
        Assert.Equal(new DateOnly(2027, 12, 31), closed.ValidTo);
        Assert.Equal((PriceListStatus.Expired, new DateOnly(2027, 12, 31)), await State(second.Id));
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(new CloseSupplierPriceList(second.Id, new DateOnly(2027, 12, 31))))).Code);
    }

    [Fact]
    public async Task Draft_lists_are_validated_and_only_drafts_change()
    {
        var supplier = await NewSupplier();
        var (variant, _, baseUom, _, boxUom, _) = await NewVariant();
        var (stranger, _, strangerUom, _, _, _) = await NewVariant();

        // Prag dublat pe aceeasi varianta si UM: 53006; UM din afara setului articolului: 53005; furnizor fara rol: 53002.
        Assert.Equal("PURCH_PRICE_BREAK_INVALID", (await Refused(() => Send(List(supplier, "D1", Jan, null, Line(variant, baseUom, 10, 1m), Line(variant, baseUom, 10, 2m))))).Code);
        Assert.Equal("PURCH_UOM_NOT_IN_ITEM_SET", (await Refused(() => Send(List(supplier, "D2", Jan, null, Line(variant, 999999, 0, 1m))))).Code);
        Assert.Equal("PURCH_PARTNER_NOT_SUPPLIER", (await Refused(() => Send(List(Database.CustomerId, "D3", Jan, null, Line(variant, baseUom, 0, 1m))))).Code);

        // Acelasi prag in cutie si in bucata, sau cu perioade de linie diferite, e acceptat.
        var saved = await Send(List(supplier, "D4", Jan, null, Line(variant, baseUom, 10, 1m), Line(variant, boxUom, 10, 12m),
            new PriceLineInput(variant, baseUom, 10, 0.9m, 0m, new DateOnly(2027, 5, 1), new DateOnly(2027, 5, 31))));
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(List(supplier, "d4", Jan, null, Line(variant, baseUom, 0, 1m))))).Code);   // acelasi cod, alte majuscule

        // Ciorna se modifica (liniile se inlocuiesc), cu versiunea ei; o versiune veche e refuzata.
        var edited = await Send(List(supplier, "D4", Jan, null, Line(stranger, strangerUom, 0, 5m)) with { Id = saved.Id, RowVersion = saved.RowVersion });
        Assert.Equal("PURCH_CONCURRENCY_CONFLICT", (await Refused(() => Send(List(supplier, "D4", Jan, null, Line(stranger, strangerUom, 0, 6m)) with { Id = saved.Id, RowVersion = saved.RowVersion }))).Code);
        var detail = await Send(new GetSupplierPriceList(saved.Id));
        Assert.Single(detail.Lines);
        Assert.Equal(stranger, detail.Lines[0].ItemVariantId);

        // Dupa activare lista nu se mai modifica si nu se mai sterge; ciorna se sterge.
        await Send(new ActivateSupplierPriceList(saved.Id));
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(List(supplier, "D4", Jan, null, Line(stranger, strangerUom, 0, 7m)) with { Id = saved.Id, RowVersion = edited.RowVersion }))).Code);
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(new DeleteSupplierPriceList(saved.Id)))).Code);
        var draft = await Send(List(supplier, "D5", Jan, null, Line(variant, baseUom, 0, 1m)));
        await Send(new DeleteSupplierPriceList(draft.Id));
        Assert.Equal("PURCH_NOT_FOUND", (await Refused(() => Send(new GetSupplierPriceList(draft.Id)))).Code);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierPriceListLine WHERE PriceListId = @id", new { id = draft.Id }));

        // O lista fara linii nu se activeaza; o lista din alta firma nu se vede.
        Assert.Equal("PURCH_NOT_FOUND", (await Refused(() => Send(new GetSupplierPriceList(saved.Id), companyId: Database.OtherCompanyId))).Code);
        Assert.Contains((await Send(new GetSupplierPriceLists(supplier))), l => l.Id == saved.Id && l.Status == PriceListStatus.Active && l.LineCount == 1);
        Assert.Empty(await Send(new GetSupplierPriceLists(supplier), companyId: Database.OtherCompanyId));
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A10")]
    public async Task The_proposed_price_follows_the_threshold_then_the_last_price_and_converts_currencies_at_the_rate_of_the_day()
    {
        var supplier = await NewSupplier();
        var (variant, _, baseUom, _, boxUom, _) = await NewVariant();
        var (noPrice, _, noPriceUom, _, _, _) = await NewVariant();
        var (lastOnly, _, lastOnlyUom, _, _, _) = await NewVariant();
        await ActiveList(supplier, "P1", Jan, null, Line(variant, baseUom, 0, 1.21m), Line(variant, baseUom, 4800, 1.18m, 2m));
        await Query<int>("""
            INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, LastPrice, LastPriceCurrency, LastPurchaseDate, CreatedBy)
            VALUES (NULL, @supplier, @lastOnly, N'LP-1', @uom, 3.5, 'RON', '2026-12-01', 1);
            SELECT 1
            """, new { supplier, lastOnly, uom = lastOnlyUom });

        var date = new DateOnly(2027, 2, 10);
        var proposed = await Send(new ProposeSupplierPrices(supplier, date, "RON",
            [new(variant, baseUom, 4800m), new(variant, baseUom, 10m), new(variant, boxUom, 400m), new(lastOnly, lastOnlyUom, 3m), new(noPrice, noPriceUom, 1m),
             new(variant, baseUom, 5m)]));
        Assert.Equal(1.18m, proposed[0]!.UnitPrice);
        Assert.Equal(2m, proposed[0]!.DiscountPct);
        Assert.Equal(1.21m, proposed[1]!.UnitPrice);
        Assert.Equal(1.18m * 12m, proposed[2]!.UnitPrice);   // 400 cutii = 4800 bucati: pragul de 4800, pretul pe cutie
        Assert.True(proposed[2]!.IsConverted);
        Assert.Equal(3, proposed[3]!.Source);
        Assert.Equal(3.5m, proposed[3]!.UnitPrice);
        Assert.Equal(new DateOnly(2026, 12, 1), proposed[3]!.PriceDate);
        Assert.Null(proposed[4]);
        Assert.Equal(1.21m, proposed[5]!.UnitPrice);

        // Inaintea inceputului listei nu exista pret din lista; in EUR, pretul din lei se converteste la cursul zilei (strict anterior datei).
        var before = await Send(new ProposeSupplierPrices(supplier, new DateOnly(2026, 12, 15), "RON", [new(variant, baseUom, 1m)]));
        Assert.Null(before[0]);
        await Query<int>("""
            UPDATE core.Currency SET IsActive = 1 WHERE Code = 'EUR';
            INSERT INTO core.ExchangeRate (CurrencyCode, RateDate, Rate, Multiplier, Source, CreatedBy) VALUES ('EUR', '2027-02-09', 5.0000, 1, 'BNR', 1);
            SELECT 1
            """);
        var eur = await Send(new ProposeSupplierPrices(supplier, date, "EUR", [new(variant, baseUom, 10m)]));
        Assert.Equal(Math.Round(1.21m / 5m, 6), eur[0]!.UnitPrice);
        Assert.Equal("EUR", eur[0]!.CurrencyCode);
        Assert.True(eur[0]!.IsConverted);

        // Prin interfata publica, cu cheia = pozitia liniei.
        IReadOnlyDictionary<int, ProposedPrice?>? byIndex = null;
        await InTransaction(async services =>
            byIndex = await services.GetRequiredService<ISupplierPriceProvider>().ProposeAsync(Database.CompanyId, supplier, date, "RON",
                [(variant, baseUom, 4800m), (variant, baseUom, 1m)], Ct));
        Assert.Equal(1.18m, byIndex![0]!.UnitPrice);
        Assert.Equal(1.21m, byIndex[1]!.UnitPrice);
    }

    [Fact]
    public async Task A_partner_that_stops_being_a_supplier_loses_its_active_price_lists()
    {
        var supplier = await NewSupplier();
        var (variant, _, baseUom, _, _, _) = await NewVariant();
        var past = await ActiveList(supplier, "C1", new DateOnly(2020, 1, 1), null, Line(variant, baseUom, 0, 1m));
        var future = await ActiveList(supplier, "C2", new DateOnly(2099, 1, 1), null, Line(variant, baseUom, 5, 1m));
        // C2 nu se suprapune cu C1 pe acelasi prag? Are alt prag (5), deci ambele sunt active.
        Assert.Equal(PriceListStatus.Active, (await State(future)).Status);

        await InTransaction(async services =>
            Assert.Equal(0, await services.GetRequiredService<ISupplierPriceStore>().DeactivateForPartnerAsync(supplier, 1, Ct)));
        await Query<int>("UPDATE core.Partner SET IsCustomer = 1, IsSupplier = 0 WHERE Id = @supplier; SELECT 1", new { supplier });
        await InTransaction(async services =>
            Assert.Equal(2, await services.GetRequiredService<ISupplierPriceStore>().DeactivateForPartnerAsync(supplier, 1, Ct)));
        await InTransaction(async services =>
            Assert.Equal(0, await services.GetRequiredService<ISupplierPriceStore>().DeactivateForPartnerAsync(supplier, 1, Ct)));

        var closed = await State(past);
        Assert.Equal(PriceListStatus.Expired, closed.Status);
        Assert.Equal(RomaniaTime.Today(TimeProvider.System).AddDays(-1), closed.ValidTo);
        Assert.Equal((PriceListStatus.Draft, null), await State(future));
        // Preturile de pana ieri raman pentru datele vechi.
        var old = await Send(new ProposeSupplierPrices(supplier, new DateOnly(2024, 6, 1), "RON", [new(variant, baseUom, 1m)]));
        Assert.Equal(1m, old[0]!.UnitPrice);
    }

    [Fact]
    public async Task Price_commands_need_their_permissions()
    {
        var supplier = await NewSupplier();
        var (variant, _, baseUom, _, _, _) = await NewVariant();
        Permissions.Remove(PurchasingPermissions.PriceListManage);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(List(supplier, "R1", Jan, null, Line(variant, baseUom, 0, 1m))))).Code);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(new ImportSupplierPriceList("f.xlsx", "AA==", supplier, "R2", "R2", "RON", false, Jan, null, false, false)))).Code);
        Permissions.Remove(PurchasingPermissions.PriceListView);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(new GetSupplierPriceLists()))).Code);
        Permissions.Remove(PurchasingPermissions.SupplierItemManage);
        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(new ImportSupplierCatalog("f.xlsx", "AA==", false)))).Code);
    }

    private async Task<string> Workbook(string sheet, IReadOnlyList<SpreadsheetColumn> columns, params string?[][] rows)
    {
        byte[]? bytes = null;
        await InTransaction(services =>
        {
            bytes = services.GetRequiredService<ISpreadsheetFiles>().Write(sheet, columns, [.. rows.Select(r => (IReadOnlyList<string?>)r)], []);
            return Task.CompletedTask;
        });
        return Convert.ToBase64String(bytes!);
    }

    private async Task<string> Partner(int id) => await Query<string>("SELECT Code FROM core.Partner WHERE Id = @id", new { id });

    [Fact]
    public async Task The_catalog_import_validates_each_row_updates_on_reload_and_refuses_the_duplicate_codes()
    {
        var supplier = await NewSupplier();
        var partner = await Partner(supplier);
        var (_, sku1, _, uom1, _, box1) = await NewVariant();
        var (_, sku2, _, uom2, _, _) = await NewVariant();
        var (_, sku3, _, _, _, _) = await NewVariant();
        var code = Unique("AP");
        var file = await Workbook(SupplierCatalogSheet.SheetName, SupplierCatalogSheet.Columns,
            [partner, sku1, code, "Apă plată 0,5 L", "5941234500011", uom1, "24", "6", "5"],
            [partner, "NU-EXISTA", "X1", null, null, uom1, null, null, null],
            [partner, sku1, "X2", null, null, "ZZZ-UM", null, null, null],
            [partner, sku2, code.ToLowerInvariant(), "Altă apă", null, uom2, null, null, null],      // acelasi cod, alta varianta, acelasi UM: respins
            [partner, sku3, "X3", null, "123", uom1, null, null, null],                                // GTIN prea scurt
            [partner, sku1, "X4", null, null, uom1, "0", null, null],                                  // minim nul
            ["CL-ALFA", sku1, "X5", null, null, uom1, null, null, null],          // partener fara rol de furnizor
            ["FARA-FURNIZOR", sku1, "X6", null, null, uom1, null, null, null]);

        var check = await Send(new ImportSupplierCatalog("catalog.xlsx", file, false));
        Assert.Equal(8, check.TotalRows);
        Assert.Equal(1, check.ValidRows);
        Assert.Equal(7, check.ErrorRows);
        Assert.Equal(0, check.ImportedRows);
        Assert.NotNull(check.ErrorFile);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierItem WHERE PartnerId = @supplier", new { supplier }));
        Assert.Single(check.Errors, e => e.Message.Contains("două variante", StringComparison.Ordinal));

        var done = await Send(new ImportSupplierCatalog("catalog.xlsx", file, true));
        Assert.Equal(1, done.ImportedRows);
        var row = await Query<(string? Code, string? Gtin, decimal? MinQty, short? Lead, byte Source)>(
            "SELECT SupplierCode, Gtin, MinOrderQty, LeadTimeDays, Source FROM purch.SupplierItem WHERE PartnerId = @supplier", new { supplier });
        Assert.Equal((code, "5941234500011", 24m, (short?)5, (byte)2), row);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%CatalogFurnizorModificat' AND Payload LIKE @like",
            new { like = $"%\"partnerId\":{supplier},%" }));

        // Reluarea fisierului (cu minimul schimbat) actualizeaza randul, nu il dubleaza.
        var again = await Workbook(SupplierCatalogSheet.SheetName, SupplierCatalogSheet.Columns, [partner, sku1, code, "Apă plată 0,5 L", "5941234500011", uom1, "48", "6", "5"]);
        var reload = await Send(new ImportSupplierCatalog("catalog.xlsx", again, true));
        Assert.Equal(1, reload.UpdatedRows);
        Assert.Equal(1, reload.ImportedRows);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.SupplierItem WHERE PartnerId = @supplier", new { supplier }));
        Assert.Equal(48m, await Query<decimal>("SELECT MinOrderQty FROM purch.SupplierItem WHERE PartnerId = @supplier", new { supplier }));

        // Acelasi cod in alt UM al aceleiasi variante e alt rand; acelasi cod activ in acelasi UM la alta varianta e refuzat si fata de baza.
        var more = await Workbook(SupplierCatalogSheet.SheetName, SupplierCatalogSheet.Columns,
            [partner, sku1, code, null, null, box1, null, null, null],
            [partner, sku2, code, null, null, uom2, null, null, null]);
        var second = await Send(new ImportSupplierCatalog("catalog.xlsx", more, true));
        Assert.Equal(1, second.ImportedRows);
        Assert.Single(second.Errors);
        Assert.Equal(2, await Query<int>("SELECT COUNT(*) FROM purch.SupplierItem WHERE PartnerId = @supplier", new { supplier }));
    }

    /// <summary>
    /// Importul actualizează rândul activ, nu pe cel dezactivat cu același cod, și rândul general, nu pe cel învățat numai pentru firmă, care rămâne lângă el și când are alt articol.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_catalog_import_updates_the_active_general_row_beside_the_one_learned_for_the_company(bool sameItem)
    {
        var supplier = await NewSupplier();
        var (variant, sku, uom, uomCode, _, _) = await NewVariant();
        var other = sameItem ? variant : (await NewVariant()).VariantId;
        var code = Unique("AP");
        await Query<int>("""
            INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, Source, IsActive, CreatedBy)
            VALUES (@CompanyId, @supplier, @other, @code, @uom, 3, 1, 1), (NULL, @supplier, @variant, @code, @uom, 3, 0, 1), (NULL, @supplier, @variant, @code, @uom, 1, 1, 1);
            SELECT 1;
            """, new { Database.CompanyId, supplier, other, variant, code, uom });

        var done = await Send(new ImportSupplierCatalog("catalog.xlsx", await Workbook(SupplierCatalogSheet.SheetName, SupplierCatalogSheet.Columns,
            [await Partner(supplier), sku, code, null, null, uomCode, "48", null, null]), true));

        Assert.Equal((1, 1, 0), (done.ImportedRows, done.UpdatedRows, done.ErrorRows));
        Assert.Equal([(3, true, null), (3, false, null), (2, true, 48m)], await QueryList<(int, bool, decimal?)>(
            "SELECT CAST(Source AS int), IsActive, MinOrderQty FROM purch.SupplierItem WHERE PartnerId = @supplier ORDER BY Id", new { supplier }));
    }

    [Fact]
    public async Task The_price_list_import_is_all_or_nothing_creates_a_draft_and_can_activate_it()
    {
        var supplier = await NewSupplier();
        var (_, sku1, _, uom1, _, box1) = await NewVariant();
        var (_, sku2, _, uom2, _, _) = await NewVariant();
        var bad = await Workbook(SupplierPriceSheet.SheetName, SupplierPriceSheet.Columns,
            [sku1, uom1, "0", "1,2100", "0", null, null],
            [sku1, uom1, "4800", "1,1800", "2,5", null, null],
            ["NU-EXISTA", uom1, "0", "1", null, null, null],
            [sku2, uom1 == uom2 ? "ZZZ-UM" : uom1, "0", "1", null, null, null]);   // UM din alt articol decat setul lui (sau inexistent)
        var rejected = await Send(new ImportSupplierPriceList("lista.xlsx", bad, supplier, "IMP1", "Import 1", "RON", false, Jan, null, false, true));
        Assert.Equal(4, rejected.TotalRows);
        Assert.True(rejected.ErrorRows >= 1);
        Assert.Equal(0, rejected.ImportedRows);
        Assert.Null(rejected.PriceListId);
        Assert.NotNull(rejected.ErrorFile);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierPriceList WHERE PartnerId = @supplier", new { supplier }));

        var good = await Workbook(SupplierPriceSheet.SheetName, SupplierPriceSheet.Columns,
            [sku1, uom1, "0", "1,2100", "0", null, null],
            [sku1, uom1, "4800", "1,1800", "2,5", null, null],
            [sku1, box1, "0", "14.50", null, "2027-05-01", "01.06.2027"]);
        var verify = await Send(new ImportSupplierPriceList("lista.xlsx", good, supplier, "IMP1", "Import 1", "ron", false, Jan, null, false, false));
        Assert.Equal(0, verify.ErrorRows);
        Assert.Equal(3, verify.ValidRows);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM purch.SupplierPriceList WHERE PartnerId = @supplier", new { supplier }));

        var draft = await Send(new ImportSupplierPriceList("lista.xlsx", good, supplier, "IMP1", "Import 1", "ron", false, Jan, null, false, true));
        Assert.Equal(3, draft.ImportedRows);
        var detail = await Send(new GetSupplierPriceList(draft.PriceListId!.Value));
        Assert.Equal(PriceListStatus.Draft, detail.Header.Status);
        Assert.Equal("RON", detail.Header.CurrencyCode);
        Assert.Equal(3, detail.Lines.Count);
        Assert.Contains(detail.Lines, l => l.MinQty == 4800m && l.UnitPrice == 1.18m && l.DiscountPct == 2.5m);
        Assert.Contains(detail.Lines, l => l.ValidFrom == new DateOnly(2027, 5, 1) && l.ValidTo == new DateOnly(2027, 6, 1) && l.UnitPrice == 14.5m);

        // Reluarea cu acelasi cod rescrie ciorna (un singur antet), cu observatiile ei (R243), si poate activa lista; dupa activare, acelasi cod e refuzat.
        await Query<int>("UPDATE purch.SupplierPriceList SET Notes = N'Negociată în decembrie' WHERE Id = @Id; SELECT 1", new { Id = draft.PriceListId });
        var redo = await Workbook(SupplierPriceSheet.SheetName, SupplierPriceSheet.Columns, [sku1, uom1, "0", "1,3000", null, null, null]);
        var activated = await Send(new ImportSupplierPriceList("lista.xlsx", redo, supplier, "imp1", "Import 1", "RON", false, Jan, null, true, true));
        Assert.Equal(draft.PriceListId, activated.PriceListId);
        Assert.Equal("Negociată în decembrie", (await Send(new GetSupplierPriceList(draft.PriceListId!.Value))).Header.Notes);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.SupplierPriceList WHERE PartnerId = @supplier", new { supplier }));
        Assert.Equal((PriceListStatus.Active, null), await State(draft.PriceListId!.Value));
        Assert.Single((await Send(new GetSupplierPriceList(draft.PriceListId!.Value))).Lines);
        var again = await Assert.ThrowsAnyAsync<ErpValidationException>(() =>
            Send(new ImportSupplierPriceList("lista.xlsx", redo, supplier, "IMP1", "Import 1", "RON", false, Jan, null, false, true)));
        Assert.Contains("Code", again.Errors.Keys);
    }

    [Fact]
    public async Task The_import_templates_and_malformed_files_are_handled()
    {
        var catalog = await Send(new GetSupplierCatalogImportTemplate());
        var prices = await Send(new GetSupplierPriceImportTemplate());
        Assert.True(catalog.Content.Length > 0 && prices.Content.Length > 0);
        Assert.EndsWith(".xlsx", catalog.FileName, StringComparison.Ordinal);

        var notBase64 = await Assert.ThrowsAnyAsync<ErpValidationException>(() => Send(new ImportSupplierCatalog("x.xlsx", "***", false)));
        Assert.Contains("file", notBase64.Errors.Keys);
        var empty = await Assert.ThrowsAnyAsync<ErpValidationException>(() => Send(new ImportSupplierCatalog("x.xlsx", "", false)));
        Assert.Contains("file", empty.Errors.Keys);
    }
}
