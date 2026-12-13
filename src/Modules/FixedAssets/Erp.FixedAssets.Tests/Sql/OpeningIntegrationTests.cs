using System.Text.Json;
using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Preluarea inițială (02.15 M2 3.8, exemplul 4.3, pasul M2.6) pe o bază proprie: firma începe evidența pe 01.12.2026, cu balanța de deschidere importată de Finanțe
/// (C3.4: lunile de dinainte închise ca importate) și data de deschidere 30.11.2026. Fișele vin din Excel în ciorne MFI-INI cu numerele păstrate; numărul existent e
/// refuzat pe rândul lui (65104); verificarea OPENING_ASSETS arată diferența pe contul de amortizare; validarea pune fișele în funcțiune, fără notă (M2-A7).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class OpeningIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly OpeningDate = new(2026, 11, 30);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.OpeningImport, FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.IntakeReverse, FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues]);

    /// <summary>Balanța de deschidere a firmei la 01.12.2026: 2131 = 150.000,00 D, 2813 = 61.180,00 C (cu 1.180,00 mai mult decât fișele), 1012 = 88.820,00 C.</summary>
    private async Task OpenLedger()
    {
        await Execute("""
            IF NOT EXISTS (SELECT 1 FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND StartDate = '2026-01-01')
                EXEC fin.usp_FiscalYear_Create @CompanyId = @CompanyId, @Year = 2026, @StartDate = '2026-01-01', @EndDate = '2026-12-31', @VatPeriodicity = 1, @UserId = 1;
            """, new { Database.CompanyId });
        await InTransaction(async sp =>
        {
            var store = sp.GetRequiredService<IOpeningBalanceStore>();
            var id = await store.SaveAsync(Database.CompanyId, new DateOnly(2026, 12, 1), "balanta.xlsx",
            [
                new OpeningBalanceRowInput(1, "2131", null, null, null, "150000.00", "0", "0", "0", "150000.00", "0"),
                new OpeningBalanceRowInput(2, "2813", null, null, null, "0", "61180.00", "0", "0", "0", "61180.00"),
                new OpeningBalanceRowInput(3, "1012", null, null, null, "0", "88820.00", "0", "0", "0", "88820.00"),
            ], Database.AdminId, Ct);
            await store.ValidateAsync(Database.CompanyId, id, Database.AdminId, Ct);
        });
    }

    private async Task<short> LifeMonths() =>
        (short)(await Query<decimal>("SELECT MaxLifeYears FROM fa.AssetClassification WHERE Code = N'2.1.28'") * 12);

    /// <summary>Un rând al șablonului, în ordinea coloanelor (OpeningAssetSheet.Columns).</summary>
    private static string?[] Row(string number, string name, string value, string depreciation, short months, short life, string group = "ECHIP",
        string pif = "2021-03-20", string profile = "LIN", string? parent = null) =>
        [number, name, group, "2.1.28", "2021-03-15", pif, value, null, depreciation, months.ToString(System.Globalization.CultureInfo.InvariantCulture), depreciation,
            months.ToString(System.Globalization.CultureInfo.InvariantCulture), profile, life.ToString(System.Globalization.CultureInfo.InvariantCulture), profile,
            life.ToString(System.Globalization.CultureInfo.InvariantCulture), null, null, "CLJ-DEP", "sorina.munteanu", null, null, "2020", null, parent];

    private async Task<string> Excel(params string?[][] rows)
    {
        await using var provider = Services(null, null);
        var files = provider.GetRequiredService<ISpreadsheetFiles>();
        return Convert.ToBase64String(files.Write(OpeningAssetSheet.SheetName, OpeningAssetSheet.Columns, [.. rows], []));
    }

    private Task Location() => Execute("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CLJ-DEP')
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CLJ-DEP', N'Depozit Cluj', 2, 1);
        """, new { Database.CompanyId });

    [Fact]
    [Trait("Criteriu", "M2-A7")]
    public async Task The_opening_import_refuses_an_existing_number_on_its_row_and_the_check_shows_the_depreciation_difference()
    {
        Allow();
        await OpenLedger();
        await Location();
        var life = await LifeMonths();

        // Primul fișier: strungul, cu numărul clientului.
        var first = await Send(new ImportOpeningAssets(OpeningDate, "mf-1.xlsx", await Excel(Row("MF 000101", "Strung CNC", "100000.00", "40000.00", 68, life)), true));
        Assert.Equal((1, 0, 1), (first.ValidRows, first.ErrorRows, first.ImportedRows));
        var strung = Assert.Single(first.IntakeIds);

        // Al doilea fișier: numărul strungului din nou (refuzat pe rândul lui, 65104), o grupă necunoscută și freza (importată).
        var file = await Excel(
            Row("MF 000101", "Strung CNC (dublură)", "100000.00", "40000.00", 68, life),
            Row("MF 000102", "Freză universală", "50.000,00", "20.000,00", 68, life),
            Row("MF 000103", "Bun fără grupă", "1000.00", "0", 0, life, group: "NUEXISTA"));
        var verified = await Send(new ImportOpeningAssets(OpeningDate, "mf-2.xlsx", file, false));
        Assert.Equal((3, 1, 2, 0), (verified.TotalRows, verified.ValidRows, verified.ErrorRows, verified.ImportedRows));
        Assert.Empty(verified.IntakeIds);
        var duplicate = Assert.Single(verified.Errors, e => e.Row == 2);
        Assert.Equal(("MF 000101", "FA_INVENTORY_NUMBER_DUPLICATE"), (duplicate.InventoryNumber, duplicate.Code));
        Assert.Contains(verified.Errors, e => e.Row == 4 && e.Message.Contains("Grupa", StringComparison.Ordinal));
        Assert.NotNull(verified.ErrorFile);

        var second = await Send(new ImportOpeningAssets(OpeningDate, "mf-2.xlsx", file, true));
        Assert.Equal((1, 2), (second.ImportedRows, second.ErrorRows));
        var freza = Assert.Single(second.IntakeIds);

        // OPENING_ASSETS înainte de validare: 2131 egal, 2813 cu 1.180,00 mai puțin în fișe (amortizarea neînregistrată pe fișele vechi).
        var check = await Send(new GetOpeningAssetsCheck(OpeningDate));
        Assert.Equal((2, 2, false), (check.AssetCount, check.DraftCount, check.Balanced));
        var gross = Assert.Single(check.Accounts, a => a.AccountCode == "2131");
        Assert.Equal(("150000.00", "150000.00", "0.00"), (gross.RegisterAmount, gross.LedgerAmount, gross.Difference));
        var depreciation = Assert.Single(check.Accounts, a => a.AccountCode == "2813");
        Assert.Equal(("60000.00", "61180.00", "-1180.00"), (depreciation.RegisterAmount, depreciation.LedgerAmount, depreciation.Difference));
        Assert.Equal("ECHIP", Assert.Single(depreciation.Groups).AssetGroupCode);

        // Setarea OpeningRequiresBalance (M2 7, plan 5.1): cu diferența de pe 2813, validarea e refuzată cu 65105; fără setare, verificarea doar informează.
        Permissions.UnionWith([FixedAssetsPermissions.ConfigurationView, FixedAssetsPermissions.ConfigurationManage]);
        var settings = await Send(new GetFixedAssetSettings());
        var version = await Send(new SaveFixedAssetSettings(settings with { OpeningRequiresBalance = true }));
        Assert.True((await Send(new GetFixedAssetSettings())).OpeningRequiresBalance);
        var blocked = await Send(new GetAssetIntake(strung));
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetIntake(strung, blocked.RowVersion)));
        Assert.Equal(("FA_OPENING_BALANCE_MISMATCH", ErpErrorKind.Conflict), (refused.Code, refused.Kind));
        Assert.Contains("2813", refused.Message, StringComparison.Ordinal);
        await Send(new SaveFixedAssetSettings(settings with { OpeningRequiresBalance = false, RowVersion = version }));

        // Validarea: luna noiembrie e închisă ca importată, dar preluarea nu face notă; fișele intră direct în funcțiune, cu numărul și datele clientului.
        foreach (var id in new[] { strung, freza })
        {
            var intake = await Send(new GetAssetIntake(id));
            Assert.Equal("MFI-INI", intake.TransactionCode);
            await Send(new ValidateAssetIntake(id, intake.RowVersion));
        }

        var assets = await QueryList<(string Number, byte Status, DateTime IntakeDate, DateTime CommissioningDate)>("""
            SELECT InventoryNumber, Status, IntakeDate, CommissioningDate FROM fa.Asset
            WHERE CompanyId = @CompanyId AND InventoryNumber IN (N'MF 000101', N'MF 000102') ORDER BY InventoryNumber
            """, new { Database.CompanyId });
        Assert.Equal([("MF 000101", (byte)2, new DateTime(2021, 3, 15), new DateTime(2021, 3, 20)), ("MF 000102", (byte)2, new DateTime(2021, 3, 15),
            new DateTime(2021, 3, 20))], assets);
        var books = await QueryList<(string Book, decimal Gross, decimal Depreciation, DateTime Start)>("""
            SELECT v.BookCode, v.GrossValue, v.AccumulatedDepreciation, b.DepreciationStart
            FROM fa.vw_AssetBookBalance AS v WITH (NOEXPAND)
            JOIN fa.Asset AS a ON a.Id = v.AssetId
            JOIN fa.AssetBook AS b ON b.AssetId = v.AssetId AND b.BookCode = v.BookCode
            WHERE a.CompanyId = @CompanyId AND a.InventoryNumber = N'MF 000102' ORDER BY v.BookCode
            """, new { Database.CompanyId });
        Assert.Equal([("BOOK", 50000.00m, 20000.00m, new DateTime(2021, 4, 1)), ("TAX", 50000.00m, 20000.00m, new DateTime(2021, 4, 1))], books);
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM fa.AssetCommissioning WHERE CompanyId = @CompanyId", new { Database.CompanyId }));
        var events = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixIntrat' ORDER BY Id");
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Null(JsonSerializer.Deserialize<MijlocFixIntrat>(e, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Accounting));

        // Seria implicită continuă după numerele preluate (M1-A10).
        Assert.True(await Query<long>("SELECT NextNumber FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND IsDefault = 1 AND Kind = 1",
            new { Database.CompanyId }) >= 103);
        var after = await Send(new GetOpeningAssetsCheck(OpeningDate));
        Assert.Equal((2, 0), (after.AssetCount, after.DraftCount));
    }

    [Fact]
    [Trait("Criteriu", "M2-A7")]
    public async Task Rows_with_wrong_dates_or_profiles_are_refused_and_a_cancelled_draft_frees_its_numbers()
    {
        Allow();
        await Location();
        var life = await LifeMonths();
        var file = await Excel(
            Row("OB-200", "Compresor", "20000.00", "5000.00", 24, life),
            Row("OB-201", "Pompă", "8000.00", "1000.00", 10, life, pif: "2026-12-05"),
            Row("OB-202", "Motor", "9000.00", "1000.00", 10, life, profile: "NUEXISTA"),
            Row("OB-203", "Motor de rezervă", "3000.00", "0", 0, life, parent: "OB-200"),
            Row("OB-204", "Ventilator", "3000.00", "4000.00", 10, life));

        var result = await Send(new ImportOpeningAssets(OpeningDate, "mf-3.xlsx", file, true));
        Assert.Equal((2, 3), (result.ImportedRows, result.ErrorRows));
        Assert.Contains(result.Errors, e => e.Row == 3 && e.Message.Contains("Data PIF", StringComparison.Ordinal));
        Assert.Contains(result.Errors, e => e.Row == 4 && e.Message.Contains("profil", StringComparison.Ordinal));
        Assert.Contains(result.Errors, e => e.Row == 6 && e.Code == IntakeErrorCodes.PriorDepreciationInvalid);

        // Componenta stă în aceeași ciornă cu fișa principală.
        var intake = await Send(new GetAssetIntake(Assert.Single(result.IntakeIds)));
        Assert.Equal(2, intake.Lines.Count);
        Assert.Equal((short)1, intake.Lines.Single(l => l.InventoryNumber == "OB-203").ParentLineNumber);
        Assert.All(intake.Lines, l => Assert.Equal(new DateOnly(2021, 3, 20), l.OpeningCommissioningDate));

        // Numărul unei ciorne e rezervat (65104 la a doua încărcare); anularea îl eliberează.
        var again = await Send(new ImportOpeningAssets(OpeningDate, "mf-3.xlsx", await Excel(Row("OB-200", "Compresor", "20000.00", "5000.00", 24, life)), false));
        Assert.Equal("FA_INVENTORY_NUMBER_DUPLICATE", Assert.Single(again.Errors).Code);
        await Send(new CancelAssetIntake(intake.Id, intake.RowVersion));
        var reloaded = await Send(new ImportOpeningAssets(OpeningDate, "mf-3.xlsx", await Excel(Row("OB-200", "Compresor", "20000.00", "5000.00", 24, life)), false));
        Assert.Equal((1, 0), (reloaded.ValidRows, reloaded.ErrorRows));

        // Preluarea manuală (M2.7c): aceleași reguli pe rândurile introduse în ecran; rândul gol se ignoră.
        var typed = await Send(new ImportOpeningAssets(OpeningDate, "Introducere manuală", string.Empty, false,
            [Row("OB-300", "Cuptor", "15000.00", "3000.00", 12, life), new string?[] { null, " " }, Row("OB-301", "Motor", "1000.00", "0", 0, life, profile: "NUEXISTA")]));
        Assert.Equal((2, 1, 1), (typed.TotalRows, typed.ValidRows, typed.ErrorRows));
        Assert.Equal(3, Assert.Single(typed.Errors).Row);
    }
}
