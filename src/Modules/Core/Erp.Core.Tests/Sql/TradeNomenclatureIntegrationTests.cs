using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using Erp.Core.Tests.Items;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>Baza proprie: testul rescrie nomenclatorul NC8 (2025, apoi 2026), deci nu-l imparte cu alte teste.</summary>
public sealed class TradeNomenclatureDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int CompanyId { get; private set; }

    private string databaseName = string.Empty;

    public async ValueTask InitializeAsync()
    {
        databaseName = $"ERP_IT_NC8_{Guid.NewGuid():N}"[..20].ToUpperInvariant();
        ConnectionString = await sql.CreateErpDatabaseAsync(databaseName, CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        AdminId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, CreatedBy) VALUES (NEWID(), N'nc8.admin', N'NC8', 1, 1, 1);
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT @Id, r.Id, NULL, 1 FROM core.Role AS r WHERE r.Code = N'ADMIN';
            SELECT @Id;
            """);
        CompanyId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'NC8', N'Firma NC8', N'18547290', 1, 0, N'J40/1234/2015', N'Str. 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
    }

    public ValueTask DisposeAsync() => databaseName.Length == 0 ? ValueTask.CompletedTask : new(sql.DropTestDatabaseAsync(databaseName));
}

/// <summary>Importul nomenclatoarelor INS pe SQL Server real (02.04 A6 3.7): analiza, deciziile, aplicarea si codurile de revizuit.</summary>
[Trait("Category", "Integration")]
public sealed class TradeNomenclatureIntegrationTests(TradeNomenclatureDatabase database) : IClassFixture<TradeNomenclatureDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<T> Send<T>(IRequest<T> request)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(TradeNomenclatureIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton<ILicenseInfo>(new FakeLicense());
        var context = new FakeContext { UserId = database.AdminId, CompanyId = database.CompanyId };
        context.Permissions.UnionWith([CorePermissions.ItemView, CorePermissions.ItemManage, CorePermissions.CnNomenclatureManage]);
        services.AddSingleton<ICurrentContext>(context);
        services.AddSingleton<Erp.Core.Application.Me.ICurrentUserProfile>(context);
        services.AddScoped<HandlerCalls>();
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    private Task<NomenclatureImportBatchDto> Analyze(string file, short year, params string[] nomenclatures) =>
        Send(new AnalyzeNomenclatureImport(year, file, Convert.ToBase64String(InsNomenclatureReaderTests.Bytes(file)), nomenclatures));

    private async Task<int> NewItem(string code, string? cn)
    {
        var lookups = await Send(new GetItemLookups());
        var saved = await Send(new SaveItem(null, code, "Articol " + code, 1, lookups.UomSets.Single(s => s.Code == "BUC").Id,
            lookups.VatRates.Single(v => v.Code == "S21").Id, null, null, null, true, cn, null, null, null, null, true, null));
        return saved.Id;
    }

    /// <summary>Evenimentele CodNcArticolModificat ale unui articol (N5.2), in ordine: (varianta, vechi, nou, sursa).</summary>
    private async Task<List<(int? Variant, string? Old, string? New, string Source)>> CnEvents(int itemId)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return [.. await connection.QueryAsync<(int?, string?, string?, string)>("""
            SELECT CAST(JSON_VALUE(Payload, '$.itemVariantId') AS int), JSON_VALUE(Payload, '$.oldCnCode'), JSON_VALUE(Payload, '$.newCnCode'),
                   JSON_VALUE(Payload, '$.source')
            FROM core.Outbox
            WHERE EventType = N'Erp.Core.Contracts.CodNcArticolModificat' AND JSON_VALUE(Payload, '$.itemId') = CAST(@itemId AS nvarchar(20))
            ORDER BY Id;
            """, new { itemId })];
    }

    private async Task<string?> ItemCn(int itemId)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.ExecuteScalarAsync<string?>("SELECT CnCode FROM core.Item WHERE Id = @itemId", new { itemId });
    }

    [Fact]
    [Trait("Criteriu", "02.04-A6-A15")]
    [Trait("Criteriu", "02.04-A6-A11")]
    [Trait("Criteriu", "02.04-A6-A8")]
    [Trait("Criteriu", "02.01-N1.5")]
    public async Task Import_2026_over_2025_applies_only_accepted_proposals_and_moves_items_to_the_chosen_code()
    {
        // Seed-ul 2026 e in baza: acelasi an din XML (fara diacritice) nu propune nimic.
        var same = await Analyze("CN_2026.xml", 2026, TradeNomenclatureCodes.Cn);
        Assert.Empty(same.Lines);
        Assert.Empty((await Analyze("nomenclatoare.xls", 2026, TradeNomenclatureCodes.DeliveryTerm, TradeNomenclatureCodes.TransactionNature,
            TradeNomenclatureCodes.TransportMode)).Lines);
        var invalid = await Assert.ThrowsAsync<ErpException>(() => NewItem("NC8X", "12345678"));
        Assert.Equal(TradeNomenclatureCodes.ItemCnInvalid, invalid.Code);

        // Baza cu nomenclatorul 2025: importul pe o baza goala propune toate randurile ca noi.
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.ExecuteAsync("DELETE FROM core.CnCodeHistory; DELETE FROM core.CnCode;");
        }

        var y2025 = await Analyze("nomenclatoare.xls", 2025, TradeNomenclatureCodes.Cn);
        Assert.All(y2025.Lines, l => Assert.Equal(1, l.ChangeKind));
        await Send(new DecideNomenclatureImport(y2025.Id, null, TradeNomenclatureCodes.Cn, null, 1, null, null, false));
        await Send(new ApplyNomenclatureImport(y2025.Id));

        var graphite = await NewItem("GRAFIT", "38011000");
        var transformer = await NewItem("TRAFO", "8504 40 85");
        var untouched = await NewItem("APA", "22011011");

        var y2026 = await Analyze("nomenclatoare.xls", 2026, TradeNomenclatureCodes.Cn);
        var nc8 = y2026.Lines.Where(l => l.Kind == 5).ToList();
        Assert.Equal((27, 14), (nc8.Count(l => l.ChangeKind == 1), nc8.Count(l => l.ChangeKind == 2)));
        Assert.Equal(168, nc8.Count(l => l.ChangeKind == 3 && l.OldNameRo != l.NewNameRo));
        var removedGraphite = nc8.Single(l => l.Code == "38011000");
        Assert.Equal(("38011010,38011090", 1), (removedGraphite.Replacements, removedGraphite.UsageCount));

        // Totul acceptat, apoi respinsa descrierea gresita a sursei („m22”); codul folosit fara inlocuitor opreste aplicarea.
        await Send(new DecideNomenclatureImport(y2026.Id, null, TradeNomenclatureCodes.Cn, null, 1, null, null, false));
        var typo = nc8.Single(l => l.Code == "41041151");
        await Send(new DecideNomenclatureImport(y2026.Id, typo.Id, null, null, 2, "Eroare evidentă a sursei (m22 în loc de m²)", null, false));
        var blocked = await Assert.ThrowsAsync<ErpException>(() => Send(new ApplyNomenclatureImport(y2026.Id)));
        Assert.Equal(TradeNomenclatureCodes.ReplacementRequired, blocked.Code);

        var wrong = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new DecideNomenclatureImport(y2026.Id, removedGraphite.Id, null, null, 1, null, "38180011", false)));
        Assert.Equal("CORE_INVALID_REFERENCE", wrong.Code);
        await Send(new DecideNomenclatureImport(y2026.Id, removedGraphite.Id, null, null, 1, null, "38011010", false));
        await Send(new DecideNomenclatureImport(y2026.Id, nc8.Single(l => l.Code == "85044085").Id, null, null, 1, null, null, true));
        var applied = await Send(new ApplyNomenclatureImport(y2026.Id));
        Assert.Equal(2, applied.Status);
        Assert.Equal(2, applied.Lines.Single(l => l.Id == typo.Id).Decision);

        Assert.Equal("38011010", await ItemCn(graphite));
        Assert.Equal("85044085", await ItemCn(transformer));
        Assert.Equal("22011011", await ItemCn(untouched));

        // CodNcArticolModificat (N5.2): codul inlocuit la aplicare, cu sursa Import; codul pastrat pentru verificare nu se schimba.
        Assert.Equal([(null, null, "38011000", "Item"), (null, "38011000", "38011010", "Import")], await CnEvents(graphite));
        Assert.Equal([(null, null, "85044085", "Item")], await CnEvents(transformer));
        Assert.Equal([(null, null, "22011011", "Item")], await CnEvents(untouched));

        // Istoricul (N1.5): codul scos ramane valabil in 2025, cu denumirea lui; codul redenumit are doua perioade; respinsul una singura.
        await using (var session = new Erp.Core.Infrastructure.Data.DbSession(database.ConnectionString))
        {
            var query = new Erp.Core.Infrastructure.Items.TradeNomenclatureStore(session);
            Assert.True(await query.IsValidCnCodeAsync("38011000", new DateOnly(2025, 6, 30), Ct));
            Assert.False(await query.IsValidCnCodeAsync("38011000", new DateOnly(2026, 2, 1), Ct));
            var old = await query.GetCnCodeAtDateAsync("38011000", new DateOnly(2025, 6, 30), Ct);
            Assert.Equal((removedGraphite.OldNameRo, new DateOnly(2025, 12, 31)), (old?.NameRo, old?.ValidTo));
            Assert.Null(await query.GetCnCodeAtDateAsync("38011000", new DateOnly(2026, 2, 1), Ct));

            var renamed = nc8.First(l => l.ChangeKind == 3 && l.OldNameRo != l.NewNameRo && l.Id != typo.Id);
            Assert.Equal(renamed.OldNameRo, (await query.GetCnCodeAtDateAsync(renamed.Code!, new DateOnly(2025, 6, 30), Ct))?.NameRo);
            Assert.Equal(renamed.NewNameRo, (await query.GetCnCodeAtDateAsync(renamed.Code!, new DateOnly(2026, 6, 30), Ct))?.NameRo);
        }

        var renamedHistory = await Send(new GetCnCodeHistory(nc8.First(l => l.ChangeKind == 3 && l.OldNameRo != l.NewNameRo && l.Id != typo.Id).Key));
        Assert.Equal([new DateOnly(2026, 1, 1), new DateOnly(2025, 1, 1)], renamedHistory.Select(v => v.ValidFrom));
        Assert.Equal(new DateOnly(2025, 12, 31), renamedHistory[1].ValidTo);
        Assert.Single(await Send(new GetCnCodeHistory(typo.Key)));
        var review = await Send(new ListCnCodesToReview());
        var trafo = review.Single(r => r.ItemId == transformer);
        Assert.Equal((2, "85044084,85044087"), (trafo.Reason, trafo.ProposedCodes));
        Assert.DoesNotContain(review, r => r.ItemId == graphite);
        // Lista arata doar articolele vizibile in firma din antet: fara drept in firma, nici cele comune.
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            var foreign = await connection.QueryAsync<int>("EXEC core.usp_CnCode_ReviewList @UserId = @user, @CompanyId = -1;",
                new { user = database.AdminId });
            Assert.DoesNotContain(transformer, foreign);
        }

        var tobacco = await Send(new SearchCnCodes("24011035", null));
        Assert.StartsWith("Tutunuri uscate natural", Assert.Single(tobacco).NameRo, StringComparison.Ordinal);
        Assert.Contains("2,6 m²", Assert.Single(await Send(new SearchCnCodes("41041151", null))).NameRo, StringComparison.Ordinal);
        Assert.Empty(await Send(new SearchCnCodes("38011000", null)));
        Assert.Equal(2, (await Send(new SearchCnCodes("380110", null, OnlyNc8: true))).Count);
        // Denumirea se cauta fara majuscule si diacritice (SQL-25), pe baza CS a clientului.
        Assert.Contains(await Send(new SearchCnCodes("TUTUNURI USCATE NATURAL", null, OnlyNc8: true)), c => c.Code == "24011035");
        Assert.Contains(await Send(new SearchCnCodes("ape minerale si ape gazeificate, care contin zahar", null, OnlyNc8: true)), c => c.Code == "22021000");
    }

    [Fact]
    public async Task Variant_code_and_delivery_term_flags_are_kept_and_exposed_to_other_modules()
    {
        var lookups = await Send(new GetItemLookups());
        var item = await Send(new SaveItem(null, "BANDA48", "Bandă adezivă 48 mm", 1, lookups.UomSets.Single(s => s.Code == "BUC").Id,
            lookups.VatRates.Single(v => v.Code == "S21").Id, null, null, null, true, "39191080", null, null, null, null, true, null));
        var variant = (await Send(new GetItemVariants(item.Id))).Variants.Single();
        var invalid = await Assert.ThrowsAsync<ErpException>(() => Send(new SetItemVariantCnCode(variant.Id, "99999999")));
        Assert.Equal(TradeNomenclatureCodes.ItemCnInvalid, invalid.Code);

        await using var session = new Erp.Core.Infrastructure.Data.DbSession(database.ConnectionString);
        var query = new Erp.Core.Infrastructure.Items.TradeNomenclatureStore(session);
        Assert.Equal("39191080", (await query.GetEffectiveCnCodesAsync([variant.Id], Ct))[variant.Id].CnCode);
        await Send(new SetItemVariantCnCode(variant.Id, "3919 10 19"));
        var effective = (await query.GetEffectiveCnCodesAsync([variant.Id], Ct))[variant.Id];
        Assert.Equal(("39191019", true), (effective.CnCode, effective.IsValid));
        Assert.Equal([(null, null, "39191080", "Item"), (variant.Id, null, "39191019", "Item")], await CnEvents(item.Id));

        // Articolul altei firme: codul variantei nu se schimba din firma curenta (proprietarul, 3.4), iar modificarea se anuleaza.
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.ExecuteAsync("""
                INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                    DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
                SELECT N'NC8B', N'Firma NC8 B', N'14399840', 1, 0, N'J40/1235/2015', N'Str. 2', N'București', N'B', 'RO', Id, 1, 1, 1
                FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
                UPDATE core.Item SET OwnerCompanyId = SCOPE_IDENTITY() WHERE Id = @item;
                """, new { item = item.Id });
        }

        await Assert.ThrowsAsync<ErpException>(() => Send(new SetItemVariantCnCode(variant.Id, null)));
        Assert.Equal("39191019", (await query.GetEffectiveCnCodesAsync([variant.Id], Ct))[variant.Id].CnCode);
        Assert.True(await query.IsValidCnCodeAsync("39191019", new DateOnly(2026, 11, 20), Ct));
        Assert.False(await query.IsValidCnCodeAsync("39191099", new DateOnly(2026, 11, 20), Ct));

        var fca = await query.GetDeliveryTermAsync("FCA", Ct);
        Assert.Equal((false, false), (fca!.MainCarriagePaidBySeller, fca.InsurancePaidBySeller));
        Assert.True((await query.GetDeliveryTermAsync("CIP", Ct))!.InsurancePaidBySeller);
        await Assert.ThrowsAsync<ErpException>(() => Send(new SaveDeliveryTermFlags("FCA", false, true)));
        var nomenclatures = await Send(new GetTradeNomenclatures());
        Assert.Equal((12, 28, 8), (nomenclatures.DeliveryTerms.Count, nomenclatures.TransactionNatures.Count, nomenclatures.TransportModes.Count));
    }

    [Fact]
    [Trait("Criteriu", "SEC-05")]
    public async Task A_file_over_10_MB_is_refused_before_it_is_read()
    {
        var error = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new AnalyzeNomenclatureImport(2026, "nomenclatoare.xls", Convert.ToBase64String(new byte[10 * 1024 * 1024 + 1]), [TradeNomenclatureCodes.Cn])));
        Assert.Equal((TradeNomenclatureCodes.FileInvalid, "Fișierul depășește 10 MB."), (error.Code, error.Message));
    }
}
