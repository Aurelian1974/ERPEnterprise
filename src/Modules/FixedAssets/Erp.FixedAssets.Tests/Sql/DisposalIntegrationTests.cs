using System.Globalization;
using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Casarea prin pipeline (02.15 M5 3.3; pasul M5.1): comisia si aprobarea (65620), componentele active adaugate automat si cerute la validare (65110),
/// cota lunii iesirii scrisa de iesire si exclusa din AML, valorile la iesire, fisa in starea 8, nota „6811 = 28xx”, „28xx = 21x”, „6583 = 21x”, stornarea
/// cu jurnalul inversat si blocarea ei dupa amortizarea validata a lunii (65690).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DisposalIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly DateOnly Day = new(2026, 11, 10);

    private static readonly DateOnly ExitDay = new(2026, 12, 15);

    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.DisposalCreate, FixedAssetsPermissions.DisposalValidate, FixedAssetsPermissions.DisposalReverse,
        FixedAssetsPermissions.DepreciationView, FixedAssetsPermissions.DepreciationGenerate]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Un bun din grupa AUTO pus in functiune pe 20.11.2026, cu amortizarea pana in noiembrie in jurnal (ca dupa o amortizare validata).</summary>
    private async Task<long> Asset(string name, decimal value, decimal depreciated)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-CAS')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-CAS', N'Depozit Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-CAS';
            """, new { Database.CompanyId });
        var costCenter = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-CAS-CJ')
                INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, CreatedBy) VALUES (@CompanyId, 'COST_CENTER', N'CC-CAS-CJ', N'Depozit Cluj', 1);
            SELECT Id FROM core.DimensionValue WHERE CompanyId = @CompanyId AND DimensionType = 'COST_CENTER' AND Code = N'CC-CAS-CJ';
            """, new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: await Admin(), CostCenterId: costCenter);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), Day, null, null, "Aport", null, null, false, null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(await Admin(), true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        var assetId = intake.Lines.Single().AssetId;
        if (depreciated != 0m)
        {
            await Execute("""
                INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, MonthsDelta, DocumentType, DocumentId, CreatedBy)
                VALUES (@Id, 'BOOK', '20261101', 'DEPRECIATION', @Depreciated, 1, 'FixedAssets.DepreciationRun', 1, 1)
                """, new { Id = assetId, Depreciated = depreciated });
        }

        return assetId;
    }

    private async Task<decimal> DecemberRate(long assetId)
    {
        var plan = await Send(new GetAssetDepreciationPlan(assetId));
        return plan.Rows.Where(r => r.BookCode == "BOOK" && r.PeriodMonth == new DateOnly(2026, 12, 1))
            .Sum(r => decimal.Parse(r.Amount!, CultureInfo.InvariantCulture));
    }

    private async Task<AssetDisposalDto> Scrap(params long[] assets)
    {
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-CAS"), ExitDay, null, null, "Propunere de casare",
            [.. assets.Select(a => new AssetDisposalLineInput(a))], [new DisposalMemberInput(await Admin(), true, "Președinte")]));
        return await Send(new GetAssetDisposal(saved.Id));
    }

    private async Task<AssetDisposalDto> Approve(AssetDisposalDto document)
    {
        Permissions.Add(FixedAssetsPermissions.DisposalApprove);
        await Send(new ApproveAssetDisposal(document.Id, true, document.RowVersion));
        return await Send(new GetAssetDisposal(document.Id));
    }

    private async Task Post(long id)
    {
        var payloads = await QueryList<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixIesit' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetDisposalId\":{id},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<MijlocFixIesit>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.AssetDisposal' AND SourceDocumentId = @Id
            """, new { Id = id }));
    }

    private Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Entries(long id) =>
        QueryList<(string Account, decimal Debit, decimal Credit)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.AssetDisposal' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = id });

    private Task<(decimal Gross, decimal Depreciation)> Balance(long assetId) => Query<(decimal, decimal)>(
        "SELECT ISNULL(SUM(GrossDelta), 0), ISNULL(SUM(DepreciationDelta), 0) FROM fa.AssetLedger WHERE AssetId = @Id AND BookCode = 'BOOK'",
        new { Id = assetId });

    private Task<byte> Status(long assetId) => Query<byte>("SELECT Status FROM fa.Asset WHERE Id = @Id", new { Id = assetId });

    [Fact]
    [Trait("Criteriu", "02.15-M5-A2")]
    public async Task The_scrap_writes_the_exit_month_rate_books_the_net_value_and_is_left_out_of_the_monthly_run()
    {
        Allow();
        var forklift = await Asset("Stivuitor diesel Balkancar (casare)", 64_300m, 3_000m);
        var rate = await DecemberRate(forklift);
        Assert.True(rate > 0m);

        // Ciorna AML din decembrie, generata inaintea iesirii, cuprinde fisa; iesirea o scoate.
        await Send(new GenerateDepreciationRun(new DateOnly(2026, 12, 1)));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM fa.DepreciationRunLine AS l JOIN fa.DepreciationRun AS r ON r.Id = l.DepreciationRunId
            WHERE r.CompanyId = @CompanyId AND r.Status = 1 AND l.AssetId = @Id AND l.BookCode = 'BOOK'
            """, new { Database.CompanyId, Id = forklift }));

        // Fara aprobare, casarea nu se valideaza (65620).
        var draft = await Scrap(forklift);
        Assert.Equal(FaAmounts.Money(rate), draft.Books.Single(b => b.BookCode == "BOOK").ExitDepreciation);
        Assert.Equal(DisposalErrorCodes.CommitteeRequired, await Error(() => Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion))));
        var approved = await Approve(draft);
        Assert.NotNull(approved.ApprovedAt);
        await Send(new ValidateAssetDisposal(approved.Id, approved.RowVersion));

        var done = await Send(new GetAssetDisposal(approved.Id));
        Assert.Equal((byte)3, done.Status);
        var book = done.Books.Single(b => b.BookCode == "BOOK");
        Assert.Equal("64300.00", book.GrossValue);
        Assert.Equal(FaAmounts.Money(rate), book.ExitDepreciation);
        Assert.Equal(FaAmounts.Money(3_000m + rate), book.AccumulatedDepreciation);
        Assert.Equal(FaAmounts.Money(64_300m - 3_000m - rate), book.NetValue);
        Assert.Equal((byte)8, await Status(forklift));
        Assert.Equal((0m, 0m), await Balance(forklift));
        Assert.Equal(0, await Query<int>("""
            SELECT COUNT(*) FROM fa.DepreciationRunLine AS l JOIN fa.DepreciationRun AS r ON r.Id = l.DepreciationRunId
            WHERE r.CompanyId = @CompanyId AND r.Status = 1 AND l.AssetId = @Id
            """, new { Database.CompanyId, Id = forklift }));

        // O fisa iesita nu mai iese o data (65601).
        Assert.Equal(DisposalErrorCodes.CannotExit, await Error(() => Scrap(forklift)));

        await Post(done.Id);
        var entries = await Entries(done.Id);
        Assert.Contains(entries, e => e.Account == "6811" && e.Debit == rate);
        Assert.Contains(entries, e => e.Account == "6583" && e.Debit == 64_300m - 3_000m - rate);
        Assert.Contains(entries, e => e.Account.StartsWith("2813", StringComparison.Ordinal) && e.Debit == 3_000m + rate && e.Credit == rate);
        Assert.Contains(entries, e => e.Account.StartsWith("2133", StringComparison.Ordinal) && e.Credit == 64_300m);

        // Stornarea in luna deschisa: jurnalul inversat, fisa revine in functiune; nota cu semn opus.
        await Send(new ReverseAssetDisposal(done.Id, ExitDay, "Casare greșită", done.RowVersion));
        Assert.Equal((byte)2, await Status(forklift));
        Assert.Equal((64_300m, 3_000m), await Balance(forklift));
        await Post(done.Id);
        Assert.All(await Entries(done.Id), e => Assert.Equal((0m, 0m), (e.Debit, e.Credit)));
    }

    private Task<int> Beneficiary(string name) => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, @Name, 1, @Fiscal, 1, 0, 1, N'Str. Exemplu 5', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name, Fiscal = Random.Shared.Next(1000000, 9999999).ToString(CultureInfo.InvariantCulture) });

    [Fact]
    [Trait("Criteriu", "02.15-M5-3.5")]
    public async Task The_donation_books_the_net_value_on_6582_and_marks_the_sponsorship_and_the_free_supply_for_taxes()
    {
        Allow();
        var laptop = await Asset("Laptop donat (donație)", 10_000m, 3_000m);
        var rate = await DecemberRate(laptop);
        var partner = await Beneficiary("Asociația Exemplu");
        var donation = await Transaction("IMF-DON");

        // Fara contract, donatia e refuzata; cu contract si marcata sponsorizare se valideaza fara comisie.
        Assert.Equal(DisposalErrorCodes.DetailsRequired, await Error(() => Send(new CreateAssetDisposal(donation, ExitDay, null, partner,
            null, [new AssetDisposalLineInput(laptop)], null))));
        // Valoarea din contract (raspunsul 4 al expertului contabil) ramane pe linie, informativa: nota ramane pe valoarea neta.
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-DON"), ExitDay, null, partner, null,
            [new AssetDisposalLineInput(laptop, ContractValue: 9_000m)], null, ContractRef: "Contract sponsorizare 14/2026", IsSponsorship: true));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        Assert.Equal(("Contract sponsorizare 14/2026", true, (string?)null), (draft.ContractRef, draft.IsSponsorship, draft.InvestmentAccountCode));
        Assert.Equal("9000.00", Assert.Single(draft.Lines).ContractValue);
        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));

        var payload = await Query<string>("SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixIesit' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetDisposalId\":{draft.Id},%" });
        var exited = JsonSerializer.Deserialize<MijlocFixIesit>(payload, Json)!;
        Assert.True(exited.IsSponsorship);
        Assert.True(exited.IsFreeSupply);

        await Post(draft.Id);
        var entries = await Entries(draft.Id);
        Assert.Contains(entries, e => e.Account == "6582" && e.Debit == 10_000m - 3_000m - rate);
        Assert.DoesNotContain(entries, e => e.Account == "6583");
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-3.5")]
    public async Task The_contribution_books_the_titles_at_the_contribution_value_and_the_gain_on_768()
    {
        Allow();
        var press = await Asset("Presă hidraulică (aport)", 20_000m, 5_000m);
        var rate = await DecemberRate(press);
        var company = await Beneficiary("Exemplu Asociat SRL");
        var net = 20_000m - 5_000m - rate;
        var contribution = await Transaction("IMF-APT");

        // Aportul cere contul titlurilor primite (261-265) si valoarea de aport pe fisa.
        Assert.Equal(DisposalErrorCodes.DetailsRequired, await Error(() => Send(new CreateAssetDisposal(contribution, ExitDay, null, company,
            null, [new AssetDisposalLineInput(press, 16_000m)], null, ContractRef: "Hotărârea AGA 3/2026", InvestmentAccountCode: "267"))));
        // Contul de forma buna, dar absent din planul de conturi: refuzat (verificat in Finante, plan 5.1).
        Assert.Equal(DisposalErrorCodes.DetailsRequired, await Error(() => Send(new CreateAssetDisposal(contribution, ExitDay, null, company,
            null, [new AssetDisposalLineInput(press, 16_000m)], null, ContractRef: "Hotărârea AGA 3/2026", InvestmentAccountCode: "263.99"))));
        var saved = await Send(new CreateAssetDisposal(await Transaction("IMF-APT"), ExitDay, null, company, null, [new AssetDisposalLineInput(press, 16_000m)],
            null, ContractRef: "Hotărârea AGA 3/2026", InvestmentAccountCode: "261"));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));
        Assert.Equal((byte)8, await Status(press));

        await Post(draft.Id);
        var entries = await Entries(draft.Id);
        Assert.Contains(entries, e => e.Account == "261" && e.Debit == 16_000m && e.Credit == 0m);
        Assert.Contains(entries, e => e.Account == "768" && e.Credit == 16_000m - net);
        Assert.Contains(entries, e => e.Account.StartsWith("2133", StringComparison.Ordinal) && e.Credit == 20_000m);
        Assert.DoesNotContain(entries, e => e.Account is "6583" or "668" or "265");
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A5")]
    public async Task The_imputed_shortage_needs_a_treatment_at_least_the_net_value_and_books_4282_7581_without_vat()
    {
        Allow();
        var projector = await Asset("Videoproiector Epson (lipsă)", 7_200m, 5_400m);
        var screen = await Asset("Ecran proiecție (lipsă)", 900m, 300m);
        var rate = await DecemberRate(projector);
        var screenRate = await DecemberRate(screen);
        var net = 7_200m - 5_400m - rate;
        var employee = await Admin();
        var shortage = await Transaction("IMF-LIP");
        var lines = new[] { new AssetDisposalLineInput(projector), new AssetDisposalLineInput(screen) };

        // Fara tratament validarea e refuzata (65630); imputata fara persoana, la salvare (65630).
        var saved = await Send(new CreateAssetDisposal(shortage, ExitDay, null, null, "Lipsă la inventar", lines, null));
        var draft = await Send(new GetAssetDisposal(saved.Id));
        Assert.Equal("FA_CHARGE_PERSON_REQUIRED", await Error(() => Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion))));
        // Fara imputari decizia nu se tipareste (plan 5.1, E15).
        Assert.Equal(OperationErrorCodes.Invalid, await Error(() => Send(new PrintChargeDecision(draft.Id))));
        Assert.Equal("FA_CHARGE_PERSON_REQUIRED", await Error(() => Send(new SaveAssetDisposal(draft.Id, ExitDay, null, null, null, lines, null,
            draft.RowVersion, Charges: [new AssetDisposalChargeInput(projector, ShortageTreatments.Imputed, Amount: 2_100m)]))));

        // Calamitatea se marcheaza numai la lipsa neimputabila (raspunsul 7).
        Assert.Equal(CoreErrorCodes.Validation, await Error(() => Send(new SaveAssetDisposal(draft.Id, ExitDay, null, null, null, lines, null,
            draft.RowVersion, Charges: [new AssetDisposalChargeInput(projector, ShortageTreatments.Imputed, employee, Amount: 2_100m, IsCalamity: true)]))));

        // Suma sub valoarea neta e refuzata la validare (65631).
        await Send(new SaveAssetDisposal(draft.Id, ExitDay, null, null, null, lines, null, draft.RowVersion,
            Charges: [new AssetDisposalChargeInput(projector, ShortageTreatments.Imputed, employee, Amount: 100m, DueDate: ExitDay, DecisionRef: "Decizia 21/2026"),
                new AssetDisposalChargeInput(screen, ShortageTreatments.NonImputable)]));
        draft = await Send(new GetAssetDisposal(saved.Id));
        Assert.Equal(2, draft.Charges.Count);
        Assert.Equal("FA_CHARGE_BELOW_NET", await Error(() => Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion))));

        await Send(new SaveAssetDisposal(draft.Id, ExitDay, null, null, null, lines, null, draft.RowVersion,
            Charges: [new AssetDisposalChargeInput(projector, ShortageTreatments.Imputed, employee, Amount: 2_100m, DueDate: ExitDay, DecisionRef: "Decizia 21/2026"),
                new AssetDisposalChargeInput(screen, ShortageTreatments.NonImputable)]));
        draft = await Send(new GetAssetDisposal(saved.Id));
        await Send(new ValidateAssetDisposal(draft.Id, draft.RowVersion));
        Assert.Equal((byte)8, await Status(projector));
        Assert.Equal(FaAmounts.Money(net + 900m - 300m - screenRate), (await Send(new GetAssetDisposal(draft.Id))).BookNetValue);
        // Decizia de imputare tiparita (macheta m5-04; plan 5.1, E15).
        var decision = await Send(new PrintChargeDecision(draft.Id));
        Assert.StartsWith("decizie-imputare-", decision.FileName, StringComparison.Ordinal);
        Assert.Equal("%PDF"u8.ToArray(), decision.Content.Take(4).ToArray());

        var charge = JsonSerializer.Deserialize<Erp.FixedAssets.Contracts.ImputareInregistrata>(await Query<string>(
            "SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.ImputareInregistrata' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetDisposalId\":{draft.Id},%" }), Json)!;
        Assert.Equal((projector, (int?)employee, 2_100m, "Decizia 21/2026"), (charge.AssetId, charge.EmployeeId, charge.Amount, charge.DecisionRef));
        var exited = JsonSerializer.Deserialize<MijlocFixIesit>(await Query<string>(
            "SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.MijlocFixIesit' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"assetDisposalId\":{draft.Id},%" }), Json)!;
        Assert.All(exited.Assets.Where(a => a.AssetId == screen), a => Assert.True(a.IsNonDeductible && a.RequiresVatAdjustment));
        Assert.All(exited.Assets.Where(a => a.AssetId == projector), a => Assert.True(!a.IsNonDeductible && a.RequiresVatAdjustment));

        await Post(draft.Id);
        var entries = await Entries(draft.Id);
        Assert.Contains(entries, e => e.Account == "4282" && e.Debit == 2_100m);
        Assert.Contains(entries, e => e.Account == "7581" && e.Credit == 2_100m);
        Assert.Contains(entries, e => e.Account == "6583" && e.Debit == net + 900m - 300m - screenRate);
        Assert.DoesNotContain(entries, e => e.Account == "4427");

        // Rapoartele M5.7: registrul (fisele cu rezultatul = −valoarea neta, fara venit), imputarile, valorile fiscale pentru D101.
        var register = await Send(new Erp.FixedAssets.Application.Reports.GetDisposalRegister(ExitDay, ExitDay, shortage));
        var projectorRow = register.Rows.Single(r => r.AssetId == projector);
        Assert.Equal((net, -net), (decimal.Parse(projectorRow.NetValue, CultureInfo.InvariantCulture), decimal.Parse(projectorRow.Result, CultureInfo.InvariantCulture)));
        Assert.Contains(register.Totals, x => x.TransactionCode == "IMF-LIP" && x.Assets >= 2);
        var charges = await Send(new Erp.FixedAssets.Application.Reports.GetDisposalCharges(ExitDay, ExitDay));
        Assert.Contains(charges, c => c.AssetId == projector && c.Amount == "2100.00" && c.IsEmployee && c.DecisionRef == "Decizia 21/2026");
        var screenTax = decimal.Parse(register.Rows.Single(r => r.AssetId == screen).TaxNetValue, CultureInfo.InvariantCulture);
        Erp.FixedAssets.Contracts.FiscalDepreciationSummaryDto? summary = null;
        await InTransaction(async sp => summary = await sp.GetRequiredService<Erp.FixedAssets.Contracts.IFiscalDepreciationQuery>()
            .GetSummaryAsync(Database.CompanyId, 2026, 12, Ct));
        Assert.Equal(screenTax, summary!.ShortageNonDeductible);
        // Lipsa imputata are valoarea fiscala ramasa deductibila (raspunsul 7): intra in DisposedTaxNetValue, ecranul neimputabil nu.
        var projectorTax = decimal.Parse(projectorRow.TaxNetValue, CultureInfo.InvariantCulture);
        Assert.True(projectorTax > 0m && summary.DisposedTaxNetValue >= projectorTax);

        // Stornarea publica imputarea cu semn opus.
        var done = await Send(new GetAssetDisposal(draft.Id));
        await Send(new ReverseAssetDisposal(done.Id, ExitDay, "Bunul a fost găsit", done.RowVersion));
        Assert.Equal(-2_100m, await Query<decimal>("""
            SELECT SUM(CAST(JSON_VALUE(Payload, '$.amount') AS decimal(19,2))) FROM core.Outbox
            WHERE EventType LIKE N'%.ImputareInregistrata' AND Payload LIKE @Id AND JSON_VALUE(Payload, '$.isReversal') = 'true'
            """, new { Id = $"%\"assetDisposalId\":{draft.Id},%" }));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A6")]
    public async Task The_parent_leaves_with_its_active_components_and_a_scrap_needs_them_on_the_document()
    {
        Allow();
        var machine = await Asset("Linie de îmbuteliere (casare)", 120_000m, 0m);
        var motor = await Asset("Motor linie de îmbuteliere (casare)", 18_000m, 0m);
        await Execute("UPDATE fa.Asset SET ParentAssetId = @Parent, ComponentNo = 1 WHERE Id = @Id", new { Parent = machine, Id = motor });

        // Componenta activa se adauga automat, cu linia parintelui.
        var draft = await Scrap(machine);
        Assert.Equal(2, draft.Lines.Count);
        var component = draft.Lines.Single(l => l.AssetId == motor);
        Assert.Equal(draft.Lines.Single(l => l.AssetId == machine).Id, component.ParentLineId);

        // Scoasa de pe document (de exemplu, adaugata intre timp), validarea o cere (65110).
        await Execute("DELETE FROM fa.AssetDisposalLine WHERE Id = @Id", new { component.Id });
        var approved = await Approve(await Send(new GetAssetDisposal(draft.Id)));
        Assert.Equal("FA_COMPONENTS_OPEN", await Error(() => Send(new ValidateAssetDisposal(approved.Id, approved.RowVersion))));

        // A doua ciorna pe aceeasi fisa e refuzata (65604); ciorna anulata o elibereaza.
        Assert.Equal("FA_ASSET_ON_OTHER_DISPOSAL", await Error(() => Scrap(machine)));
        await Send(new CancelAssetDisposal(approved.Id, approved.RowVersion));
        var second = await Approve(await Scrap(machine));
        await Send(new ValidateAssetDisposal(second.Id, second.RowVersion));
        Assert.Equal((byte)8, await Status(machine));
        Assert.Equal((byte)8, await Status(motor));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M5-A2")]
    public async Task The_scrap_is_not_reversed_after_the_month_depreciation_was_validated_and_the_sale_starts_only_from_the_invoice()
    {
        Allow();
        Assert.Equal(DisposalErrorCodes.SaleOnlyFromSales, await Error(async () => await Send(new CreateAssetDisposal(await Transaction("IMF-VZ"), ExitDay,
            null, null, null, [new AssetDisposalLineInput(1)], null))));

        var press = await Asset("Presă hidraulică (casare)", 30_000m, 1_000m);
        var approved = await Approve(await Scrap(press));
        await Send(new ValidateAssetDisposal(approved.Id, approved.RowVersion));
        var done = await Send(new GetAssetDisposal(approved.Id));

        // Amortizarea unei luni ulterioare validata dupa iesire (simulata ca document AML validat) blocheaza stornarea (65690).
        await Execute("""
            INSERT INTO fa.DepreciationRun (CompanyId, TransactionTypeId, Number, PeriodMonth, AccountingDate, Status, GeneratedBy, GeneratedAt, ValidatedAt,
                ValidatedBy, CreatedBy)
            SELECT @CompanyId, Id, N'AML-TEST-01', '20270101', '20270131', 3, 2, SYSUTCDATETIME(), DATEADD(SECOND, 5, SYSUTCDATETIME()), 1, 1
            FROM core.TransactionType WHERE Code = N'AML-LUN' AND CompanyId IS NULL;
            """, new { Database.CompanyId });
        try
        {
            Assert.Equal(DisposalErrorCodes.ReverseBlocked,
                await Error(() => Send(new ReverseAssetDisposal(done.Id, ExitDay, "Greșeală", done.RowVersion))));
        }
        finally
        {
            await Execute("DELETE FROM fa.DepreciationRun WHERE CompanyId = @CompanyId AND Number = N'AML-TEST-01'", new { Database.CompanyId });
        }
    }
}
