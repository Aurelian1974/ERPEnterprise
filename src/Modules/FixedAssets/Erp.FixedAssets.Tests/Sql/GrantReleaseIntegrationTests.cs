using System.Globalization;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Reluarea la venituri a donatiilor si a plusurilor de inventar (pasul M7.8; OMFP 1802/2014 pct. 394 alin. (3), functiunea contului 475): fisa intrata prin
/// donatie (21x = 4753) isi trece soldul pe 7584 pe masura amortizarii BOOK (linia AML GRANT_RELEASE, nota „4753 = 7584”), iar la casare restul
/// („4753 = 7584” in nota iesirii); soldul de reluat ajunge la zero.
/// </summary>
[Trait("Category", "Integration")]
public sealed class GrantReleaseIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly December = new(2026, 12, 1);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.DisposalCreate, FixedAssetsPermissions.DisposalValidate, FixedAssetsPermissions.DisposalApprove,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate, FixedAssetsPermissions.DepreciationValidate]);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Un utilaj primit prin donatie (MFI-DON, grupa AUTO), pus in functiune pe 20.11.2026: se amortizeaza din decembrie.</summary>
    private async Task<long> Donated(string name, decimal value, string transaction = "MFI-DON")
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DON')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-DON', N'Atelier Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DON';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-DON-CJ')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-DON-CJ', N'Atelier Cluj', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-DON-CJ';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction(transaction), new DateOnly(2026, 11, 10), null, null, "Contract donație 7/2026", null,
            null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    private Task<decimal> GrantAt(long assetId, DateOnly at) => Query<decimal>(
        "SELECT ISNULL((SELECT Remaining FROM fa.tvf_AssetGrantAt(@CompanyId, @At) WHERE AssetId = @Id), 0)",
        new { Database.CompanyId, Id = assetId, At = at.ToDateTime(TimeOnly.MinValue) });

    private Task<(string Operation, decimal Amount, decimal Remaining)> Grant(long assetId) => Query<(string, decimal, decimal)>(
        "SELECT Operation, Amount, Remaining FROM fa.tvf_AssetGrant(@CompanyId) WHERE AssetId = @Id", new { Database.CompanyId, Id = assetId });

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
                AmortizareCalculata a => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(a, Ct),
                MijlocFixIesit e => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp).HandleAsync(e, Ct),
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

    [Fact]
    [Trait("Criteriu", "02.15-M7-A3")]
    public async Task The_donation_is_released_to_7584_with_the_monthly_depreciation_and_the_rest_at_the_exit()
    {
        Allow();
        var asset = await Donated("Strung donat", 12_000m);
        Assert.Equal(("DONATION", 12_000m, 12_000m), await Grant(asset));
        var plan = await Send(new GetAssetDepreciationPlan(asset));
        var rate = plan.Rows.Where(r => r.BookCode == "BOOK" && r.PeriodMonth == December).Sum(r => decimal.Parse(r.Amount!, CultureInfo.InvariantCulture));
        Assert.True(rate > 0m);

        // Raspunsul 14: subventia 4751 pe un bun cumparat (aport, fara alta sursa de reluat): cel mult valoarea neta, stearsa cat AML nu e validata.
        var funded = await Donated("Linie finanțată PNRR", 10_000m, "MFI-APT");
        var fundedRate = (await Send(new GetAssetDepreciationPlan(funded))).Rows.Where(r => r.BookCode == "BOOK" && r.PeriodMonth == December)
            .Sum(r => decimal.Parse(r.Amount!, CultureInfo.InvariantCulture));
        Assert.Equal("FA_SUBSIDY_INVALID", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new AddAssetSubsidy(funded, "4751", 10_000.01m,
            new DateOnly(2026, 11, 25), "Contract finanțare 12/2026")))).Code);
        var wrong = await Send(new AddAssetSubsidy(funded, "4758", 1_000m, new DateOnly(2026, 11, 25), "Greșit"));
        Assert.Equal(funded, await Send(new DeleteAssetSubsidy(wrong)));
        var subsidy = await Send(new AddAssetSubsidy(funded, "4751", 6_000m, new DateOnly(2026, 11, 25), "Contract finanțare 12/2026"));
        Assert.Equal(("SUBSIDY_4751", 6_000m, 6_000m), await Grant(funded));
        var listed = await Send(new GetAssetSubsidies(funded));
        Assert.Equal(("4751", "6000.00", "6000.00"), (listed.Items.Single().SubsidyAccount, listed.Items.Single().Amount, listed.Remaining));

        // Reluarea proportionala se rotunjeste cu modul firmei (NET-14, R112): un bun cu rata lunara 100,01 si subventie pe jumatate din valoare
        // reia 50,005, adica 50,00 pe modul 0 (la par); pe modul implicit ar fi 50,01. Celelalte doua reluari nu sunt la jumatatea unui ban.
        var months = plan.Rows.Count(r => r.BookCode == "BOOK" && decimal.Parse(r.Amount ?? "0", CultureInfo.InvariantCulture) > 0m);
        Assert.True(months > 0 && months % 2 == 0);
        var half = await Donated("Presa cu subventie pe jumatate", months * 100.01m, "MFI-APT");
        Assert.Equal(100.01m, (await Send(new GetAssetDepreciationPlan(half))).Rows.Where(r => r.BookCode == "BOOK" && r.PeriodMonth == December)
            .Sum(r => decimal.Parse(r.Amount!, CultureInfo.InvariantCulture)));
        await Send(new AddAssetSubsidy(half, "4751", months * 50.005m, new DateOnly(2026, 11, 25), "Contract finantare 13/2026"));
        const string SetMode = """
            UPDATE p SET RoundingMode = @Mode FROM core.PrecisionPolicy AS p JOIN core.Company AS c ON c.DefaultPrecisionPolicyId = p.Id WHERE c.Id = @CompanyId
            """;
        const decimal halfRelease = 50.00m;

        // AML: linia GRANT_RELEASE = cota lunii (soldul acopera tot brutul); totalul amortizarii BOOK nu o cuprinde.
        await Execute(SetMode, new { Mode = 0, Database.CompanyId });
        long runId;
        try
        {
            runId = await Send(new GenerateDepreciationRun(December));
        }
        finally
        {
            await Execute(SetMode, new { Mode = 1, Database.CompanyId });
        }

        Assert.Equal(halfRelease, await Query<decimal>(
            "SELECT Amount FROM fa.DepreciationRunLine WHERE DepreciationRunId = @Id AND AssetId = @Asset AND LineKind = 'GRANT_RELEASE'",
            new { Id = runId, Asset = half }));
        var run = await Send(new GetDepreciationRun(runId));
        var fundedRelease = Math.Round(fundedRate * 6_000m / 10_000m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(rate + fundedRelease + halfRelease, run.Aggregates.Where(a => a.LineKind == "GRANT_RELEASE")
            .Sum(a => decimal.Parse(a.Amount, CultureInfo.InvariantCulture)));
        Assert.Equal(await Query<decimal>("""
            SELECT SUM(Amount) FROM fa.DepreciationRunLine WHERE DepreciationRunId = @Id AND BookCode = 'BOOK' AND LineKind IN ('REGULAR', 'CATCH_UP')
            """, new { Id = runId }), decimal.Parse(run.BookAmount, CultureInfo.InvariantCulture));
        await Send(new ValidateDepreciationRun(runId, run.RowVersion!));
        Assert.Equal(12_000m - rate, (await Grant(asset)).Remaining);
        Assert.Equal(6_000m - fundedRelease, (await Grant(funded)).Remaining);
        Assert.Equal("FA_SUBSIDY_PERIOD_DEPRECIATED", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new DeleteAssetSubsidy(subsidy)))).Code);
        // D406 active: InvestmentSupport = restul 475x la sfarsitul perioadei (raspunsul 14 al contabilului, plan 5.1).
        await using (var provider = Services(null, null))
        {
            await using var scope = provider.CreateAsyncScope();
            var saft = await scope.ServiceProvider.GetRequiredService<ISaftAssetsQuery>()
                .GetAsync(Database.CompanyId, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), Ct);
            Assert.Equal(12_000m - rate, saft.Assets.Single(a => a.AssetId == asset).InvestmentSupport);
            Assert.Equal(6_000m - fundedRelease, saft.Assets.Single(a => a.AssetId == funded).InvestmentSupport);
        }


        await Post<AmortizareCalculata>(nameof(AmortizareCalculata), "depreciationRunId", runId, "FixedAssets.DepreciationRun");
        var monthly = await Entries("FixedAssets.DepreciationRun", runId);
        Assert.Contains(monthly, e => e.Account == "4753" && e.Debit == rate && e.Credit == 0m);
        Assert.Contains(monthly, e => e.Account == "4751" && e.Debit == fundedRelease + halfRelease && e.Credit == 0m);
        Assert.Contains(monthly, e => e.Account == "7584" && e.Credit == rate + fundedRelease + halfRelease && e.Debit == 0m);

        // Casarea dupa amortizarea lunii: restul soldului trece pe 7584 in nota iesirii.
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), new DateOnly(2026, 12, 28), null, null, "Uzură",
            [new AssetDisposalLineInput(asset)], [new DisposalMemberInput(await Admin(), true, "Președinte")]));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ApproveAssetDisposal(draft.Id, true, draft.RowVersion));
        draft = await Send(new GetAssetDisposal(draft.Id));
        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));
        Assert.Equal(0m, (await Grant(asset)).Remaining);
        Assert.Equal((12_000m - rate, 0m), (await GrantAt(asset, new DateOnly(2026, 12, 27)), await GrantAt(asset, new DateOnly(2026, 12, 31))));

        await Post<MijlocFixIesit>(nameof(MijlocFixIesit), "assetDisposalId", draft.Id, FixedAssetDocumentTypes.AssetDisposal);
        var exit = await Entries(FixedAssetDocumentTypes.AssetDisposal, draft.Id);
        Assert.Contains(exit, e => e.Account == "4753" && e.Debit == 12_000m - rate);
        Assert.Contains(exit, e => e.Account == "7584" && e.Credit == 12_000m - rate);
    }
}
