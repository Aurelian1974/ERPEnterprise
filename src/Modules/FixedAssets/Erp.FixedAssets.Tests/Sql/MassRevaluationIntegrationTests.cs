using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Reevaluarea in masa prin pipeline (02.15 M4 3.2, 4.5; pasul M4.5): ciorna MVM-REVM din filtru (grupa CLAD si locul), importul raportului (65431 pe o
/// fisa din afara documentului, nimic salvat), previzualizarea cu nota pe grupa, validarea numai cu documentul intreg (65406), apoi o scadere mai mare
/// decat rezerva impartita intre 105 si 6813 (M4-A5).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class MassRevaluationIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly January = new(2027, 1, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.ValueChangeCreate, FixedAssetsPermissions.ValueChangeValidate, FixedAssetsPermissions.OperationReverse,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.RevaluationImport]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>O cladire (grupa CLAD, reevaluarea afecteaza si TAX) pusa in functiune pe 20.11.2026, cu amortizarea cumulata pe BOOK si TAX (lunile amortizate inainte, ca la o preluare).</summary>
    private async Task<long> Building(string name, decimal value, decimal depreciated, short months = 1)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'CLAD'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'TM-REV')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'TM-REV', N'Clădiri Timișoara', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'TM-REV';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-ADM')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-ADM', N'Administrativ', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-ADM';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false, null,
            [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var assetId = intake.Lines.Single().AssetId;
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', @Depreciated, @Months, 'FixedAssets.DepreciationRun', 1, 1),
                   (@Id, 'TAX', '20261101', 'DEPRECIATION', @Depreciated, @Months, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { Id = assetId, Depreciated = depreciated, Months = months });
        return assetId;
    }

    private async Task<AssetValueChangeDto> Revalue(long assetId, decimal fairValue, DateOnly? effective = null)
    {
        var saved = await Send(new CreateAssetValueChange(await Transaction("MVM-REV"), new DateOnly(2026, 11, 30), effective, null, null, null,
            [new AssetValueChangeLineInput(assetId, RecoverableValue: fairValue)]));
        await Send(new AttachValueChangeDocument(saved.Id, "Raport evaluare ANEVAR 42.pdf", "%PDF-1.4 raport"u8.ToArray()));
        var draft = await Send(new GetAssetValueChange(saved.Id));
        await Send(new ValidateAssetValueChange(draft.Id, draft.RowVersion));
        return await Send(new GetAssetValueChange(draft.Id));
    }

    private async Task Post<TEvent>(string eventName, string idField, long id, string sourceType) where TEvent : IntegrationEvent
    {
        var payloads = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE @Type AND Payload LIKE @Id ORDER BY Id",
            new { Type = "%." + eventName, Id = $"%\"{idField}\":{id},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            var evt = JsonSerializer.Deserialize<TEvent>(payload, Json)!;
            await InTransaction(sp => evt switch
            {
                MijlocFixModificat m => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(m, Ct),
                AmortizareCalculata a => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(a, Ct),
                _ => throw new InvalidOperationException(eventName),
            });
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = @Type AND SourceDocumentId = @Id
            """, new { Type = sourceType, Id = id }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(string sourceType, long id) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = @Type AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Type = sourceType, Id = id });

    private Task<(decimal Gross, decimal Depreciation, decimal Impairment, decimal Reserve)> Balance(long assetId, string book = "BOOK") =>
        Query<(decimal, decimal, decimal, decimal)>("""
            SELECT ISNULL(SUM(GrossDelta), 0), ISNULL(SUM(DepreciationDelta), 0), ISNULL(SUM(ImpairmentDelta), 0), ISNULL(SUM(ReserveDelta), 0)
            FROM fa.AssetLedger WHERE AssetId = @Id AND BookCode = @Book
            """, new { Id = assetId, Book = book });

    private static byte[] Csv(params string[] rows) => System.Text.Encoding.UTF8.GetBytes(string.Join("\r\n", ["NrInventar;ValoareJusta;DurataRamasa;Nota", .. rows]));

    [Fact]
    [Trait("Criteriu", "02.15-M4-A5")]
    public async Task The_mass_revaluation_imports_the_report_and_splits_a_decrease_over_the_reserve_between_105_and_6813()
    {
        Allow();
        var sediu = await Building("Sediu administrativ Timișoara", 100_000m, 20_000m);
        var magazie = await Building("Magazie Timișoara", 100_000m, 30_000m);
        var platforma = await Building("Platformă betonată Timișoara", 50_000m, 0m);
        // Rezerva de 11.000 a magaziei, dintr-o reevaluare anterioara (70.000 -> 81.000).
        await Revalue(magazie, 81_000m, January);

        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'CLAD'", new { Database.CompanyId });
        var location = await Query<int>("SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'TM-REV'", new { Database.CompanyId });
        var created = await Send(new CreateMassRevaluation(await Transaction("MVM-REVM"), new DateOnly(2026, 11, 30), January, null, "Raport ANEVAR 2026",
            group, location, null));
        var draft = await Send(new GetAssetValueChange(created.Id));
        Assert.Equal([sediu, magazie, platforma], draft.Lines.Select(l => l.AssetId).Order());
        Assert.All(draft.Lines, l => Assert.Null(l.RecoverableValue));
        var number = draft.Lines.ToDictionary(l => l.AssetId, l => l.InventoryNumber);

        // O fisa din afara documentului: 65431, nimic salvat.
        Assert.Equal(RevaluationErrorCodes.ImportUnknownAsset, await Error(() => Send(new ImportRevaluationReport(draft.Id, "raport.csv",
            Csv($"{number[sediu]};90000,00;;", "MF 999999;1000,00;;"), draft.RowVersion))));
        Assert.All((await Send(new GetAssetValueChange(draft.Id))).Lines, l => Assert.Null(l.RecoverableValue));

        // Importul completeaza sediul (+10.000 in rezerva) si magazia (-18.000: 11.000 din rezerva, 7.000 pe 6813); platforma ramane fara valoare.
        var imported = await Send(new ImportRevaluationReport(draft.Id, "raport.csv",
            Csv($"{number[sediu]};90.000,00;;", $"{number[magazie]};63000,00;;Fisuri"), draft.RowVersion));
        Assert.Equal((2, 1), (imported.ImportedRows, imported.LinesWithoutValue));
        var preview = await Send(new GetRevaluationPreview(draft.Id));
        Assert.Equal((3, 1, 1, "10000.00", 1, "18000.00"), (preview.Assets, preview.WithoutValue, preview.Increases, preview.IncreaseAmount, preview.Decreases,
            preview.DecreaseAmount));
        Assert.Contains(preview.Note, n => n.Operation == "REV_RESERVE_DOWN" && n.Amount == "11000.00" && n.DebitAccount == "105");
        Assert.Contains(preview.Note, n => n.Operation == "REV_LOSS" && n.Amount == "7000.00" && n.DebitAccount == "6813");
        // Procesul-verbal al ciornei (plan 5.1, E12): efectul calculat ca la validare.
        var draftReport = await Send(new PrintRevaluationReport(draft.Id));
        Assert.StartsWith("pv-reevaluare-ciorna-", draftReport.FileName, StringComparison.Ordinal);
        Assert.Equal("%PDF"u8.ToArray(), draftReport.Content.Take(4).ToArray());

        // Documentul se valideaza doar intreg (65406); fara platforma, validarea trece.
        await Send(new AttachValueChangeDocument(draft.Id, "Raport ANEVAR clădiri 2026.pdf", "%PDF-1.4 raport"u8.ToArray()));
        var withMissing = await Send(new GetAssetValueChange(draft.Id));
        Assert.Equal(OperationErrorCodes.Invalid, await Error(() => Send(new ValidateAssetValueChange(withMissing.Id, withMissing.RowVersion))));
        var kept = withMissing.Lines.Where(l => l.RecoverableValue is not null)
            .Select(l => new AssetValueChangeLineInput(l.AssetId, RecoverableValue: FaAmounts.Parse(l.RecoverableValue!), Notes: l.Notes)).ToList();
        var saved = await Send(new SaveAssetValueChange(withMissing.Id, withMissing.DocumentDate, withMissing.EffectiveMonth, null, null, withMissing.Notes, kept,
            withMissing.RowVersion));
        await Send(new ValidateAssetValueChange(saved.Id, saved.RowVersion));

        Assert.Equal((90_000m, 0m, 0m, 10_000m), await Balance(sediu));
        Assert.Equal((63_000m, 0m, 0m, 0m), await Balance(magazie));
        // Procesul-verbal al documentului validat: valoarea neta dinainte din valoarea justa si efectul din jurnal.
        // Raportul lucreaza pe randul intern cu decimal (raspunsul are textul; plan 5.1, E19f).
        AssetValueChangeData? document = null;
        await InTransaction(async sp => document = await sp.GetRequiredService<IAssetValueChangeStore>().GetAsync(Database.CompanyId, saved.Id, Ct));
        var report = RevaluationReport.FromBooks(document!).Where(l => l.BookCode == "BOOK")
            .ToDictionary(l => l.InventoryNumber, l => (l.NetBefore, l.FairValue, l.ReserveDelta, l.Result));
        Assert.Equal((80_000m, 90_000m, 10_000m, 0m), report[number[sediu]]);
        Assert.Equal((81_000m, 63_000m, -11_000m, -7_000m), report[number[magazie]]);
        Assert.Equal("%PDF"u8.ToArray(), (await Send(new PrintRevaluationReport(saved.Id))).Content.Take(4).ToArray());
        await Post<MijlocFixModificat>(nameof(MijlocFixModificat), "assetValueChangeId", saved.Id, FixedAssetDocumentTypes.AssetValueChange);
        var entries = await Entries(FixedAssetDocumentTypes.AssetValueChange, saved.Id);
        Assert.Contains(entries, e => e.Account == "105" && e.Debit == 11_000m && e.Credit == 10_000m);
        Assert.Contains(entries, e => e.Account == "6813" && e.Debit == 7_000m);
    }
}
