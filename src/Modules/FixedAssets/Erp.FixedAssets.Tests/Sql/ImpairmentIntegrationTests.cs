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
/// Deprecierea si reluarea ei prin pipeline (02.15 M4 3.2, 4.3; pasul M4.3): valoarea recuperabila sub valoarea neta da IMPAIRMENT pe BOOK, nota
/// „6813 = 29xx” si planul pe valoarea neta noua; deprecierea peste valoarea neta e refuzata (65420); validarea cere raportul atasat (65430);
/// reluarea pleaca din deprecierea validata, cel mult ce a ramas din ea (65421), cu nota „29xx = 7813”.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ImpairmentIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly Day = new(2026, 11, 10);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.ValueChangeCreate, FixedAssetsPermissions.ValueChangeValidate, FixedAssetsPermissions.OperationReverse,
        FixedAssetsPermissions.DepreciationView]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>
    /// Un bun din grupa AUTO pus in functiune pe 20.11.2026, cu amortizarea cumulata pana in noiembrie (randul de jurnal al lunii, ca dupa o amortizare
    /// validata): valoarea neta = valoarea - amortizarea.
    /// </summary>
    private async Task<long> Asset(string name, decimal value, decimal depreciated)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DIS')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-DIS', N'Distribuție Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DIS';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-DIS-CJ')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-DIS-CJ', N'Distribuție Cluj', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-DIS-CJ';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport", null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var assetId = intake.Lines.Single().AssetId;
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', @Depreciated, 1, 'FixedAssets.DepreciationRun', 1, 1)
            """, new { Id = assetId, Depreciated = depreciated });
        return assetId;
    }

    private async Task<AssetValueChangeDto> Draft(string transaction, IReadOnlyList<AssetValueChangeLineInput> lines, long? impairmentId = null,
        bool attach = true)
    {
        var saved = await Send(new CreateAssetValueChange(await Transaction(transaction), new DateOnly(2026, 11, 30), null, null, null, null, lines,
            impairmentId));
        if (attach)
        {
            await Send(new AttachValueChangeDocument(saved.Id, "Raport evaluare 117.pdf", "%PDF-1.4 raport"u8.ToArray()));
        }

        return await Send(new GetAssetValueChange(saved.Id));
    }

    private async Task Post(long id)
    {
        var payloads = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixModificat' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetValueChangeId\":{id},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MijlocFixModificat>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetValueChange' AND SourceDocumentId = @Id
            """, new { Id = id }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(long id) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.AssetValueChange' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = id });

    private Task<decimal> Impairment(long assetId, string book = "BOOK") => Query<decimal>(
        "SELECT ISNULL(SUM(ImpairmentDelta), 0) FROM fa.AssetLedger WHERE AssetId = @Id AND BookCode = @Book", new { Id = assetId, Book = book });

    [Fact]
    [Trait("Criteriu", "02.15-M4-A3")]
    public async Task The_impairment_books_6813_against_29xx_and_the_plan_follows_the_new_net_value()
    {
        Allow();
        var van = await Asset("Autoutilitară Iveco Daily", 96_000m, 33_600m);

        // 70.000 peste valoarea neta de 62.400 e refuzata (65420).
        var tooMuch = await Draft("MVM-DEP", [new AssetValueChangeLineInput(van, 70_000m)]);
        Assert.Equal("FA_IMPAIRMENT_EXCEEDS_NET", await Error(() => Send(new ValidateAssetValueChange(tooMuch.Id, tooMuch.RowVersion))));
        await Send(new CancelAssetValueChange(tooMuch.Id, tooMuch.RowVersion));

        // Fara raportul atasat, validarea e refuzata (65430); cu el, valoarea recuperabila 48.000 da deprecierea de 14.400.
        var withoutReport = await Draft("MVM-DEP", [new AssetValueChangeLineInput(van, RecoverableValue: 48_000m)], attach: false);
        Assert.Equal(ValueChangeErrorCodes.JustificationRequired,
            await Error(() => Send(new ValidateAssetValueChange(withoutReport.Id, withoutReport.RowVersion))));
        await Send(new AttachValueChangeDocument(withoutReport.Id, "Raport evaluare 117.pdf", "%PDF-1.4 raport"u8.ToArray()));
        Assert.Single(await Send(new GetValueChangeAttachments(withoutReport.Id)));
        var current = await Send(new GetAssetValueChange(withoutReport.Id));
        await Send(new ValidateAssetValueChange(current.Id, current.RowVersion));

        var done = await Send(new GetAssetValueChange(current.Id));
        Assert.Equal((byte)3, done.Status);
        Assert.Equal("14400.00", done.Lines.Single().Amount);
        Assert.Equal("48000.00", done.Lines.Single().RecoverableValue);
        Assert.Equal(14_400m, await Impairment(van));
        Assert.Equal(0m, await Impairment(van, "TAX"));

        // Planul de pe BOOK din decembrie imparte valoarea neta noua de 48.000.
        var plan = await Send(new GetAssetDepreciationPlan(van));
        Assert.Equal(48_000m, plan.Rows.Where(r => r.BookCode == "BOOK" && r.PeriodMonth >= new DateOnly(2026, 12, 1))
            .Sum(r => TextDecimal.Parse(r.Amount!)));

        // Atasamentele raman ale ciornei: dupa validare nu se mai adauga.
        Assert.Equal(OperationErrorCodes.Status,
            await Error(() => Send(new AttachValueChangeDocument(done.Id, "Alt raport.pdf", "%PDF-1.4 alt"u8.ToArray()))));

        await Post(done.Id);
        var entries = await Entries(done.Id);
        Assert.Contains(entries, e => e.Account == "6813" && e.Debit == 14_400m);
        Assert.Contains(entries, e => e.Account.StartsWith("2913", StringComparison.Ordinal) && e.Credit == 14_400m);
    }

    /// <summary>Deprecieri si Estimari si reclasificari cer lista fara fel si pastreaza felurile lor; Reevaluari si Modernizari cer un singur fel (R310).</summary>
    [Fact]
    [Trait("Criteriu", "02.15-M4-A3")]
    public async Task The_list_answers_with_every_kind_when_none_is_asked_and_only_with_the_one_asked_otherwise()
    {
        Allow();
        var van = await Asset("Autoutilitară Iveco Daily (listă)", 96_000m, 33_600m);
        var impairment = await Draft("MVM-DEP", [new AssetValueChangeLineInput(van, RecoverableValue: 48_000m)]);
        await Send(new ValidateAssetValueChange(impairment.Id, impairment.RowVersion));
        var estimate = await Draft("MVM-DNU", [new AssetValueChangeLineInput(van, RemainingLifeMonths: 36, BookCode: "BOOK")], attach: false);

        async Task<IReadOnlyList<(long Id, string Kind)>> Listed(GetAssetValueChanges request) =>
            [.. (await Send(request)).Where(d => d.Id == impairment.Id || d.Id == estimate.Id).Select(d => (d.Id, d.ChangeKind))];

        // Aceeasi zi pe amandoua: cel mai nou intai.
        Assert.Equal([(estimate.Id, "ESTIMATE"), (impairment.Id, "IMPAIRMENT")], await Listed(new GetAssetValueChanges()));
        Assert.Equal([(impairment.Id, "IMPAIRMENT")], await Listed(new GetAssetValueChanges(Status: 3)));
        Assert.Equal([(estimate.Id, "ESTIMATE")], await Listed(new GetAssetValueChanges(ChangeKind: "ESTIMATE")));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A3")]
    public async Task The_reversal_starts_from_the_validated_impairment_and_never_exceeds_it()
    {
        Allow();
        var van = await Asset("Autoutilitară Iveco Daily (reluare)", 96_000m, 33_600m);
        var impairment = await Draft("MVM-DEP", [new AssetValueChangeLineInput(van, RecoverableValue: 48_000m)]);
        await Send(new ValidateAssetValueChange(impairment.Id, impairment.RowVersion));
        await Post(impairment.Id);

        // Reluarea cere deprecierea sursa validata si fisele ei.
        Assert.Equal(OperationErrorCodes.Invalid, await Error(() => Draft("MVM-DEPR", [new AssetValueChangeLineInput(van, 1_000m)])));

        // Peste deprecierea de 14.400: refuzata (65421).
        var tooMuch = await Draft("MVM-DEPR", [new AssetValueChangeLineInput(van, 15_000m)], impairment.Id);
        Assert.Equal("FA_REVERSAL_EXCEEDS_IMPAIRMENT", await Error(() => Send(new ValidateAssetValueChange(tooMuch.Id, tooMuch.RowVersion))));
        await Send(new CancelAssetValueChange(tooMuch.Id, tooMuch.RowVersion));

        // Valoarea recuperabila noua 54.000 peste valoarea neta de 48.000: reluare de 6.000, nota „29xx = 7813”.
        var reversal = await Draft("MVM-DEPR", [new AssetValueChangeLineInput(van, RecoverableValue: 54_000m)], impairment.Id);
        Assert.Equal(impairment.Id, reversal.Lines.Single().SourceDocumentId);
        await Send(new ValidateAssetValueChange(reversal.Id, reversal.RowVersion));
        Assert.Equal(8_400m, await Impairment(van));
        await Post(reversal.Id);
        var entries = await Entries(reversal.Id);
        Assert.Contains(entries, e => e.Account == "7813" && e.Credit == 6_000m);
        Assert.Contains(entries, e => e.Account.StartsWith("2913", StringComparison.Ordinal) && e.Debit == 6_000m);

        // Ramas din deprecierea sursa: 8.400; o a doua reluare de 9.000 e refuzata.
        var second = await Draft("MVM-DEPR", [new AssetValueChangeLineInput(van, 9_000m)], impairment.Id);
        Assert.Equal("FA_REVERSAL_EXCEEDS_IMPAIRMENT", await Error(() => Send(new ValidateAssetValueChange(second.Id, second.RowVersion))));

        // Deprecierea nu se mai storneaza cat exista reluarea validata dupa ea (65490); reluarea se storneaza.
        var validatedImpairment = await Send(new GetAssetValueChange(impairment.Id));
        Assert.Equal("FA_REVERSE_BLOCKED", await Error(() => Send(new ReverseAssetValueChange(impairment.Id, new DateOnly(2026, 11, 30), "Greșeală",
            validatedImpairment.RowVersion))));
        var validatedReversal = await Send(new GetAssetValueChange(reversal.Id));
        await Send(new ReverseAssetValueChange(reversal.Id, new DateOnly(2026, 11, 30), "Greșeală", validatedReversal.RowVersion));
        Assert.Equal(14_400m, await Impairment(van));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A3")]
    public async Task The_reversal_is_capped_at_the_net_value_the_asset_would_have_had_without_the_impairment()
    {
        // Raspunsul 8 al expertului contabil: planul merge pe valoarea neta depreciata (48.000), deci dupa o amortizare de 12.000 valoarea neta fara
        // depreciere ar fi fost 62.400 × 36.000 / 48.000 = 46.800; se pot relua cel mult 46.800 - 36.000 = 10.800 din cei 14.400 (65422).
        Allow();
        var van = await Asset("Autoutilitară Iveco Daily (plafon)", 96_000m, 33_600m);
        var impairment = await Draft("MVM-DEP", [new AssetValueChangeLineInput(van, RecoverableValue: 48_000m)]);
        await Send(new ValidateAssetValueChange(impairment.Id, impairment.RowVersion));
        await Execute("""
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
            VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', 12000, 0, 'FixedAssets.DepreciationRun', 2, 1)
            """, new { Id = van });

        var over = await Draft("MVM-DEPR", [new AssetValueChangeLineInput(van, 10_800.01m)], impairment.Id);
        var error = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetValueChange(over.Id, over.RowVersion)));
        Assert.Equal("FA_REVERSAL_EXCEEDS_UNIMPAIRED_NET", error.Code);
        await Send(new CancelAssetValueChange(over.Id, over.RowVersion));

        var reversal = await Draft("MVM-DEPR", [new AssetValueChangeLineInput(van, 10_800m)], impairment.Id);
        await Send(new ValidateAssetValueChange(reversal.Id, reversal.RowVersion));
        Assert.Equal(3_600m, await Impairment(van));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A3")]
    [Trait("Regula", "NET-14")]
    public async Task The_cap_of_a_reversal_follows_the_rounding_mode_of_the_company()
    {
        // fa.usp_AssetValueChange_Validate, plafonul reluarii (R112): core.fn_RoundAmount(ISNULL(c.Cap, 0)), o data in comparatia cu suma reluata si
        // o data in valoarea din mesajul 65422.
        // Date: fisa de 96.000,01 cu amortizarea 33.600 (valoare neta 62.400,01); valoarea recuperabila 48.000 da deprecierea 14.400,01; apoi o
        // amortizare de 24.000, jumatate din valoarea neta de 48.000. Plafonul: 14.400,01 x (48.000 - 24.000) / 48.000 = 7.200,005, jumatate exacta
        // de ban cu cifra dinainte para (0): 7.200,01 pe modul implicit, 7.200,00 pe modul 0.
        // Tipuri: @Cap decimal(19,4) x (decimal(19,4) - decimal(19,4)) = decimal(38,6), impartit la decimal(19,4) = decimal(38,6): 345.600.240,000000
        // / 48.000 = 7.200,005000, exact; @Cap si coloana Cap sunt decimal(19,4), deci functia primeste 7.200,0050 intreg in @Value decimal(28,10).
        // Implicit: reluarea de 7.200,02 e refuzata cu „cel mult 7.200,01”, cea de 7.200,01 trece. Pe modul 0, pe o fisa identica, aceeasi reluare de
        // 7.200,01 e refuzata cu „cel mult 7.200,00”. Ciornele se fac pe modul implicit; amortizarea e pusa direct in jurnal, ca la testul vecin.
        Allow();

        async Task<(long Van, long Impairment)> Prepared(string name)
        {
            var van = await Asset(name, 96_000.01m, 33_600m);
            var impairment = await Draft("MVM-DEP", [new AssetValueChangeLineInput(van, RecoverableValue: 48_000m)]);
            await Send(new ValidateAssetValueChange(impairment.Id, impairment.RowVersion));
            // Presupunerea calculului, din baza: deprecierea sursa.
            Assert.Equal(14_400.01m, await Impairment(van));
            await Execute("""
                INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
                VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', 24000, 0, 'FixedAssets.DepreciationRun', 2, 1)
                """, new { Id = van });
            Assert.Equal(24_000m, await Query<decimal>("""
                SELECT GrossValue - AccumulatedDepreciation - Impairment FROM fa.vw_AssetBookBalance WITH (NOEXPAND) WHERE AssetId = @Id AND BookCode = 'BOOK'
                """, new { Id = van }));
            return (van, impairment.Id);
        }

        var standard = await Prepared("Autoutilitară Iveco Daily (plafon, rotunjire A)");
        var other = await Prepared("Autoutilitară Iveco Daily (plafon, rotunjire B)");

        var over = await Draft("MVM-DEPR", [new AssetValueChangeLineInput(standard.Van, 7_200.02m)], standard.Impairment);
        var refused = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetValueChange(over.Id, over.RowVersion)));
        Assert.Equal("FA_REVERSAL_EXCEEDS_UNIMPAIRED_NET", refused.Code);
        Assert.Contains("200,01", refused.Message, StringComparison.Ordinal);
        await Send(new CancelAssetValueChange(over.Id, over.RowVersion));
        var atCap = await Draft("MVM-DEPR", [new AssetValueChangeLineInput(standard.Van, 7_200.01m)], standard.Impairment);
        await Send(new ValidateAssetValueChange(atCap.Id, atCap.RowVersion));
        Assert.Equal(7_200.00m, await Impairment(standard.Van));

        var same = await Draft("MVM-DEPR", [new AssetValueChangeLineInput(other.Van, 7_200.01m)], other.Impairment);
        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            var capped = await Assert.ThrowsAnyAsync<ErpException>(() => Send(new ValidateAssetValueChange(same.Id, same.RowVersion)));
            Assert.Equal("FA_REVERSAL_EXCEEDS_UNIMPAIRED_NET", capped.Code);
            Assert.Contains("200,00", capped.Message, StringComparison.Ordinal);
            Assert.Equal(14_400.01m, await Impairment(other.Van));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
