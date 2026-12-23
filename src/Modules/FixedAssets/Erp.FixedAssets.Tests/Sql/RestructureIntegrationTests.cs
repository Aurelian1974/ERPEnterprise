using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Depreciation;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Compunerea si descompunerea prin pipeline (02.15 M4 3.4, 4.8; pasul M4.8): trei fise compuse intr-una noua pastreaza totalurile pe fiecare regim,
/// sursele trec in starea 7 si stornarea le readuce in functiune (fisa noua in starea 9); o singura sursa e refuzata (65470), iar doua surse cu
/// metode fiscale diferite si amortizarea inceputa nu se compun (65471). Descompunerea 60/40 pastreaza sursa cu 60 % si creeaza fisa noua cu 40 %.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RestructureIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private void Allow() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.RestructureCreate, FixedAssetsPermissions.RestructureValidate, FixedAssetsPermissions.OperationReverse,
        FixedAssetsPermissions.DepreciationView]);

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAnyAsync<ErpException>(action)).Code;

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    /// <summary>Bunuri din grupa ECHIP puse in functiune pe 20.11.2026, cate o fisa pe valoare.</summary>
    private Task<IReadOnlyList<long>> Assets(params (string Name, decimal Value)[] items) => Assets("MFI-APT", items);

    private async Task<IReadOnlyList<long>> Assets(string transaction, params (string Name, decimal Value)[] items)
    {
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-DEP', N'Depozit Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DEP';
            """, new { Database.CompanyId });
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'ECHIP'", new { Database.CompanyId });
        var admin = await Admin();
        var lines = items.Select(i => new AssetIntakeLineInput(i.Name, group, null, i.Value, 1, LocationId: location, ResponsibleEmployeeId: admin))
            .ToList();
        var saved = await Send(new SaveAssetIntake(null, await Transaction(transaction), new DateOnly(2026, 11, 10), null, null, "Contract 12/2026", null, null, false, null,
            lines, null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(admin, true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return [.. intake.Lines.OrderBy(l => l.LineNumber).Select(l => l.AssetId)];
    }

    /// <summary>Bunuri din grupa ECHIP intrate pe 10.11.2026 si nepuse in functiune (starea 1); intoarce intrarea si fisele.</summary>
    private async Task<(long IntakeId, IReadOnlyList<(long LineId, long AssetId)> Lines)> PendingAssets(params (string Name, decimal Value)[] items)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'ECHIP'", new { Database.CompanyId });
        var location = await Query<int>("""
            IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DEP')
                INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'CJ-DEP', N'Depozit Cluj', 1, 1);
            SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'CJ-DEP';
            """, new { Database.CompanyId });
        var admin = await Admin();
        var lines = items.Select(i => new AssetIntakeLineInput(i.Name, group, null, i.Value, 1, LocationId: location, ResponsibleEmployeeId: admin)).ToList();
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Facturi diferite", null, null,
            false, null, lines, null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        return (intake.Id, [.. intake.Lines.OrderBy(l => l.LineNumber).Select(l => (l.Id, l.AssetId))]);
    }

    /// <summary>Soldurile pe regim (brut, amortizare) ale fiselor, insumate.</summary>
    private async Task<Dictionary<string, (decimal Gross, decimal Depreciation)>> Totals(IEnumerable<long> assets)
    {
        var rows = await QueryList<(string BookCode, decimal Gross, decimal Depreciation)>("""
            SELECT v.BookCode, SUM(v.GrossValue), SUM(v.AccumulatedDepreciation)
            FROM fa.vw_AssetBookBalance AS v WITH (NOEXPAND)
            WHERE v.AssetId IN @Ids
            GROUP BY v.BookCode
            """, new { Ids = assets.ToArray() });
        return rows.ToDictionary(r => r.BookCode, r => (r.Gross, r.Depreciation), StringComparer.Ordinal);
    }

    private Task<byte> Status(long assetId) => Query<byte>("SELECT Status FROM fa.Asset WHERE Id = @Id", new { Id = assetId });

    [Fact]
    [Trait("Criteriu", "02.15-M4-A7")]
    public async Task Merging_three_assets_keeps_the_totals_on_every_book_and_closes_the_sources()
    {
        Allow();
        var sources = await Assets(("Server rack", 18_400m), ("Unitate de stocare", 9_600m), ("UPS 10 kVA", 4_250m));
        var before = await Totals(sources);
        var merge = await Transaction("CDM-CMP");

        // O singura sursa: refuzata (65470).
        Assert.Equal("FA_MERGE_MIN_SOURCES", await Error(() => Send(new CreateAssetRestructure(merge, new DateOnly(2026, 11, 30), null, null,
            [sources[0]], [new RestructureTargetInput(false, "Sistem server", null, null, null, null, null, null)]))));

        var saved = await Send(new CreateAssetRestructure(merge, new DateOnly(2026, 11, 30), null, "Sistem funcțional unic", sources,
            [new RestructureTargetInput(false, "Sistem server cu stocare și UPS", null, null, null, null, null, null)]));
        var draft = await Send(new GetAssetRestructure(saved.Id));
        Assert.Equal(new DateOnly(2026, 12, 1), draft.EffectiveMonth);
        Assert.Equal(3, draft.Sources.Count);
        await Send(new ValidateAssetRestructure(draft.Id, draft.RowVersion));

        var posted = await Send(new GetAssetRestructure(draft.Id));
        Assert.Equal((byte)3, posted.Status);
        var target = Assert.Single(posted.Targets).AssetId!.Value;
        Assert.NotNull(posted.Targets[0].InventoryNumber);
        Assert.Equal(before, await Totals([target]));
        Assert.All(await Totals(sources), t => Assert.Equal((0m, 0m), t.Value));
        foreach (var source in sources)
        {
            Assert.Equal((byte)7, await Status(source));
        }

        Assert.Equal((byte)2, await Status(target));
        Assert.Contains((await Send(new GetAssetDepreciationPlan(target))).Rows, r => r.BookCode == "BOOK" && r.PeriodMonth == new DateOnly(2026, 12, 1));

        // Stornarea: sursele revin in functiune cu valorile lor, fisa noua trece in starea 9.
        await Send(new ReverseAssetRestructure(posted.Id, new DateOnly(2026, 12, 2), "Greșeală", posted.RowVersion));
        Assert.Equal((byte)9, await Status(target));
        foreach (var source in sources)
        {
            Assert.Equal((byte)2, await Status(source));
        }

        Assert.Equal(before, await Totals(sources));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A7")]
    public async Task Assets_not_yet_commissioned_merge_into_a_pending_asset_commissioned_from_the_merge()
    {
        Allow();
        var (intakeId, lines) = await PendingAssets(("Unitate centrală", 6_200m), ("Monitor 27\"", 1_450m), ("Licență sistem de operare", 900m));
        var sources = lines.Select(l => l.AssetId).ToList();
        var before = await Totals(sources);
        var active = await Assets(("Imprimantă laser (PIF)", 2_300m));
        var merge = await Transaction("CDM-CMP");
        var date = new DateOnly(2026, 11, 25);
        RestructureTargetInput Target() => new(false, "Stație de lucru", null, null, null, null, null, null);

        // Sursele in curs se compun numai intre ele (65472), nu cu o fisa in functiune.
        Assert.Equal("FA_MERGE_SOURCE_BLOCKED", await Error(() => Send(new CreateAssetRestructure(merge, date, null, null, [sources[0], active[0]],
            [Target()]))));

        // Prima compunere: tinta ramane in curs, fara data PIF si fara plan; stornarea (inainte de PIF) readuce sursele in starea 1.
        var first = await Send(new CreateAssetRestructure(merge, date, null, null, sources, [Target()]));
        await Send(new ValidateAssetRestructure(first.Id, (await Send(new GetAssetRestructure(first.Id))).RowVersion));
        var reversed = await Send(new GetAssetRestructure(first.Id));
        var dropped = reversed.Targets.Single().AssetId!.Value;
        Assert.Equal((byte)1, await Status(dropped));
        await Send(new ReverseAssetRestructure(first.Id, date, "Altă componență", reversed.RowVersion));
        Assert.Equal((byte)9, await Status(dropped));
        foreach (var source in sources)
        {
            Assert.Equal((byte)1, await Status(source));
        }

        var saved = await Send(new CreateAssetRestructure(merge, date, null, "Componente pe facturi diferite", sources, [Target()]));
        await Send(new ValidateAssetRestructure(saved.Id, (await Send(new GetAssetRestructure(saved.Id))).RowVersion));
        var posted = await Send(new GetAssetRestructure(saved.Id));
        var targetLine = posted.Targets.Single();
        var target = targetLine.AssetId!.Value;
        Assert.Equal((byte)1, await Status(target));
        Assert.Null(await Query<DateTime?>("SELECT CommissioningDate FROM fa.Asset WHERE Id = @Id", new { Id = target }));
        Assert.Equal(before, await Totals([target]));
        foreach (var source in sources)
        {
            Assert.Equal((byte)7, await Status(source));
        }
        Assert.Empty((await Send(new GetAssetDepreciationPlan(target))).Rows);

        // Liniile intrarii nu se mai pun in functiune (fisele sunt compuse); PIF-ul se face pe tinta compunerii.
        var admin = await Admin();
        var pifTx = await Transaction("PIF-MFI");
        await Assert.ThrowsAnyAsync<ErpException>(() => Send(new GenerateAssetCommissioning(pifTx,
            [new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intakeId, lines[0].LineId, 1m, null, null)], new DateOnly(2026, 12, 3), null,
            [new CommissioningMemberInput(admin, true, "Președinte")], null)));
        var pif = await Send(new GenerateAssetCommissioning(pifTx,
            [new GenerationPick(FixedAssetDocumentTypes.AssetRestructure, posted.Id, targetLine.Id, 1m, null, null)], new DateOnly(2026, 12, 3), "Recepție",
            [new CommissioningMemberInput(admin, true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(pif.Id, pif.RowVersion));
        Assert.Equal((byte)2, await Status(target));
        Assert.Contains((await Send(new GetAssetDepreciationPlan(target))).Rows, r => r.BookCode == "BOOK" && r.PeriodMonth == new DateOnly(2027, 1, 1));

        // Dupa PIF compunerea nu se mai storneaza.
        Assert.Equal("FA_ASSET_STATE_INVALID", await Error(async () => await Send(new ReverseAssetRestructure(posted.Id, new DateOnly(2026, 12, 4), "Târziu",
            (await Send(new GetAssetRestructure(posted.Id))).RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A7")]
    public async Task Sources_added_to_an_existing_asset_keep_its_number_and_extend_its_life_until_reversed()
    {
        Allow();
        var sources = await Assets(("Modul raft A", 4_000m), ("Modul raft B", 3_000m));
        var target = (await Assets(("Linie de rafturi", 20_000m)))[0];
        var number = await Query<string>("SELECT InventoryNumber FROM fa.Asset WHERE Id = @Id", new { Id = target });
        var before = await Totals([.. sources, target]);
        var targetBefore = await Totals([target]);
        Task<short> Life(string book) => Query<short>("SELECT UsefulLifeMonths FROM fa.AssetBook WHERE AssetId = @Id AND BookCode = @Book",
            new { Id = target, Book = book });
        var lifeBefore = await Life("BOOK");
        var merge = await Transaction("CDM-CMP");
        var date = new DateOnly(2026, 11, 30);

        // Tinta nu e si sursa (65406); fara denumire, fisa tinta isi pastreaza numele.
        Assert.Equal("FA_OPERATION_INVALID", await Error(() => Send(new CreateAssetRestructure(merge, date, null, null, [sources[0], target],
            [new RestructureTargetInput(false, null, null, null, null, null, null, null)], target))));

        var saved = await Send(new CreateAssetRestructure(merge, date, null, "Extinderea liniei", sources,
            [new RestructureTargetInput(false, null, null, null, null, null, null, 48)], target));
        var draft = await Send(new GetAssetRestructure(saved.Id));
        Assert.Equal((target, number), (draft.TargetAssetId, draft.TargetInventoryNumber));
        await Send(new ValidateAssetRestructure(draft.Id, draft.RowVersion));

        var posted = await Send(new GetAssetRestructure(draft.Id));
        Assert.Equal(target, posted.Targets.Single().AssetId);
        Assert.Equal(number, await Query<string>("SELECT InventoryNumber FROM fa.Asset WHERE Id = @Id", new { Id = target }));
        Assert.Equal((byte)2, await Status(target));
        Assert.Equal(before, await Totals([target]));
        foreach (var source in sources)
        {
            Assert.Equal((byte)7, await Status(source));
        }

        // Durata prelungita: lunile consumate (niciuna inca) + 48, pe fiecare regim.
        Assert.Equal((short)48, await Life("BOOK"));
        Assert.Equal((short)48, await Life("TAX"));
        Assert.Contains((await Send(new GetAssetDepreciationPlan(target))).Rows, r => r.BookCode == "BOOK" && r.PeriodMonth == new DateOnly(2026, 12, 1));

        // Stornarea: sursele revin, tinta ramane cu valorile si durata ei.
        await Send(new ReverseAssetRestructure(posted.Id, new DateOnly(2026, 12, 2), "Greșeală", posted.RowVersion));
        Assert.Equal((byte)2, await Status(target));
        Assert.Equal(targetBefore, await Totals([target]));
        Assert.Equal(lifeBefore, await Life("BOOK"));
        foreach (var source in sources)
        {
            Assert.Equal((byte)2, await Status(source));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A7")]
    public async Task Merging_sources_with_different_started_tax_methods_is_refused()
    {
        Allow();
        var sources = await Assets(("Strung A", 30_000m), ("Strung B", 32_000m));
        await Query<int>("""
            UPDATE fa.AssetBook SET PriorDepreciationMonths = 2 WHERE BookCode = 'TAX' AND AssetId IN @Ids;
            UPDATE b SET DepreciationProfileId = (SELECT TOP (1) p.Id FROM fa.DepreciationProfile AS p
                                                  WHERE p.Method <> (SELECT x.Method FROM fa.DepreciationProfile AS x WHERE x.Id = b.DepreciationProfileId)
                                                    AND p.Method IN (1, 2) ORDER BY p.Id)
            FROM fa.AssetBook AS b WHERE b.BookCode = 'TAX' AND b.AssetId = @Second;
            SELECT 1;
            """, new { Ids = sources.ToArray(), Second = sources[1] });

        var saved = await Send(new CreateAssetRestructure(await Transaction("CDM-CMP"), new DateOnly(2026, 11, 30), null, null, sources,
            [new RestructureTargetInput(false, "Linie strunguri", null, null, null, null, null, null)]));
        var draft = await Send(new GetAssetRestructure(saved.Id));
        Assert.Equal("FA_MERGE_TAX_METHOD_MIXED", await Error(() => Send(new ValidateAssetRestructure(draft.Id, draft.RowVersion))));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A8")]
    public async Task Splitting_60_40_keeps_60_percent_on_the_source_and_creates_a_new_asset_with_the_rest()
    {
        Allow();
        var rack = (await Assets(("Sistem rafturi paletizare", 84_000m))).Single();
        var saved = await Send(new CreateAssetRestructure(await Transaction("CDM-DSC"), new DateOnly(2026, 11, 30), null, null, [rack],
        [
            new RestructureTargetInput(true, null, 60m, null, null, null, null, null),
            new RestructureTargetInput(false, "Rafturi paletizare Timișoara", 40m, null, null, null, null, null),
        ]));
        var draft = await Send(new GetAssetRestructure(saved.Id));
        await Send(new ValidateAssetRestructure(draft.Id, draft.RowVersion));
        var posted = await Send(new GetAssetRestructure(draft.Id));
        var created = posted.Targets.Single(t => !t.KeepsSource).AssetId!.Value;

        Assert.Equal((byte)2, await Status(rack));
        Assert.Equal((byte)2, await Status(created));
        Assert.Equal(50_400m, (await Totals([rack]))["BOOK"].Gross);
        Assert.Equal(33_600m, (await Totals([created]))["BOOK"].Gross);
        Assert.Equal(33_600m, (await Totals([created]))["TAX"].Gross);
    }

    private Task<decimal?> Remaining(long assetId) => Query<decimal?>(
        "SELECT (SELECT Remaining FROM fa.tvf_AssetGrant(@CompanyId) WHERE AssetId = @Id)", new { Database.CompanyId, Id = assetId });

    [Fact]
    [Trait("Criteriu", "02.15-M4-A7")]
    public async Task The_rest_of_a_donation_moves_with_the_value_on_merge_and_split_and_comes_back_on_reversal()
    {
        // Restul de reluat pe 7584 (4753, pasul M7.8) urmeaza valoarea bruta mutata: la compunere trece tot pe fisa noua, la descompunerea 60/40
        // 40 % pleaca pe fisa noua; stornarea compunerii il readuce pe surse.
        Allow();
        var sources = await Assets("MFI-DON", ("Compresor donat", 6_000m), ("Uscător donat", 4_000m));
        var saved = await Send(new CreateAssetRestructure(await Transaction("CDM-CMP"), new DateOnly(2026, 11, 30), null, null, sources,
            [new RestructureTargetInput(false, "Stație aer comprimat", null, null, null, null, null, null)]));
        var draft = await Send(new GetAssetRestructure(saved.Id));
        await Send(new ValidateAssetRestructure(draft.Id, draft.RowVersion));
        var merged = await Send(new GetAssetRestructure(draft.Id));
        var target = Assert.Single(merged.Targets).AssetId!.Value;
        Assert.Equal(10_000m, await Remaining(target));
        Assert.Equal(0m, await Remaining(sources[0]) ?? 0m);
        Assert.Equal(0m, await Remaining(sources[1]) ?? 0m);

        await Send(new ReverseAssetRestructure(merged.Id, new DateOnly(2026, 12, 2), "Compunere greșită", merged.RowVersion));
        Assert.Null(await Remaining(target));
        Assert.Equal(6_000m, await Remaining(sources[0]));
        Assert.Equal(4_000m, await Remaining(sources[1]));

        var split = await Send(new CreateAssetRestructure(await Transaction("CDM-DSC"), new DateOnly(2026, 11, 30), null, null, [sources[0]],
        [
            new RestructureTargetInput(true, null, 60m, null, null, null, null, null),
            new RestructureTargetInput(false, "Compresor secundar", 40m, null, null, null, null, null),
        ]));
        var splitDraft = await Send(new GetAssetRestructure(split.Id));
        await Send(new ValidateAssetRestructure(splitDraft.Id, splitDraft.RowVersion));
        var created = (await Send(new GetAssetRestructure(split.Id))).Targets.Single(t => !t.KeepsSource).AssetId!.Value;
        Assert.Equal(3_600m, await Remaining(sources[0]));
        Assert.Equal(2_400m, await Remaining(created));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A8")]
    [Trait("Regula", "NET-14")]
    public async Task The_share_of_a_subsidy_moved_at_a_split_follows_the_rounding_mode_of_the_company()
    {
        // fa.usp_AssetRestructure_Validate, partea din restul de reluat care urmeaza valoarea bruta mutata (R112):
        // core.fn_RoundAmount(g.Remaining * m.Gross / v.GrossValue).
        // Date: fisa de 10.000 cu o subventie 4751 de 100,01 (restul de reluat), descompusa 50/50 cu sursa pastrata: pe fisa noua pleaca brutul de
        // 5.000, deci 100,01 x 5.000 / 10.000 = 50,005, jumatate exacta de ban cu cifra dinainte para (0): 50,01 pe modul implicit (sursa ramane cu
        // 50,00), 50,00 pe modul 0 (sursa ramane cu 50,01). Sursa pastreaza o parte, deci suma scrisa e chiar partea rotunjita, nu diferenta.
        // Tipuri: Remaining decimal(38,2) x Gross decimal(38,4) = decimal(38,6); impartit la GrossValue decimal(38,4) = decimal(38,6);
        // 500.050,000000 / 10.000 = 50,005000, exact, ajunge intreg in @Value decimal(28,10).
        // Doua descompuneri identice, pe doua fise (validarea schimba starea); ciornele se fac pe modul implicit.
        Allow();

        async Task<(long Source, long Id, byte[] RowVersion)> Prepared(string name)
        {
            var source = (await Assets((name, 10_000m))).Single();
            await Send(new Erp.FixedAssets.Application.Register.AddAssetSubsidy(source, "4751", 100.01m, new DateOnly(2026, 11, 25), "Contract finanțare 21/2026"));
            // Presupunerile calculului, din baza: restul de reluat si valoarea bruta BOOK a sursei.
            Assert.Equal(100.01m, await Remaining(source));
            Assert.Equal(10_000m, (await Totals([source]))["BOOK"].Gross);
            var saved = await Send(new CreateAssetRestructure(await Transaction("CDM-DSC"), new DateOnly(2026, 11, 30), null, null, [source],
            [
                new RestructureTargetInput(true, null, 50m, null, null, null, null, null),
                new RestructureTargetInput(false, name + " (jumătate)", 50m, null, null, null, null, null),
            ]));
            var draft = await Send(new GetAssetRestructure(saved.Id));
            return (source, draft.Id, draft.RowVersion);
        }

        async Task<(decimal Source, decimal Created)> Split((long Source, long Id, byte[] RowVersion) prepared)
        {
            await Send(new ValidateAssetRestructure(prepared.Id, prepared.RowVersion));
            var created = (await Send(new GetAssetRestructure(prepared.Id))).Targets.Single(t => !t.KeepsSource).AssetId!.Value;
            // Brutul mutat pe fisa noua: 5.000 pe ambele moduri.
            Assert.Equal(5_000m, (await Totals([created]))["BOOK"].Gross);
            return (await Remaining(prepared.Source) ?? 0m, await Remaining(created) ?? 0m);
        }

        var standard = await Prepared("Linie de ambalare subvenționată A");
        var other = await Prepared("Linie de ambalare subvenționată B");
        Assert.Equal((50.00m, 50.01m), await Split(standard));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToEven);
        try
        {
            Assert.Equal((50.01m, 50.00m), await Split(other));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M4-A8")]
    [Trait("Regula", "NET-14")]
    public async Task The_share_of_a_subsidy_moved_at_a_split_reaches_the_rounding_with_the_decimals_after_the_sixth()
    {
        // fa.usp_AssetRestructure_Validate, partea din restul de reluat care urmeaza valoarea bruta mutata (R112, G98). Expresia veche,
        // g.Remaining decimal(38,2) x m.Gross decimal(38,4) / v.GrossValue decimal(38,4), avea tipul decimal(38,6): catul era taiat la 6 zecimale.
        // Cea noua, ISNULL(TRY_CAST(g.Remaining AS decimal(13,2)) * TRY_CAST(m.Gross AS decimal(16,4)) / TRY_CAST(v.GrossValue AS decimal(19,4)), ...),
        // e decimal(38,10) si ajunge intreaga in @Value decimal(28,10).
        // Date: fisa de 300.000 cu o subventie 4751 de 3,00 lei (restul de reluat), descompusa cu sursa pastrata: pe fisa noua pleaca brutul de
        // 100.000,01, deci 3,00 x 100.000,01 / 300.000 = 1,0000001 lei (taiat la 6 zecimale: 1,000000). Modul 1: 1,00 pe fisa noua (sursa ramane
        // cu 2,00); modul 4 (in sus, rest sub jumatate de ban): 1,01 (sursa ramane cu 1,99).
        // Doua descompuneri identice, pe doua fise (validarea schimba starea); ciornele se fac pe modul implicit.
        Allow();

        async Task<(long Source, long Id, byte[] RowVersion)> Prepared(string name)
        {
            var source = (await Assets((name, 300_000m))).Single();
            await Send(new Erp.FixedAssets.Application.Register.AddAssetSubsidy(source, "4751", 3.00m, new DateOnly(2026, 11, 25), "Contract finanțare 98/2026"));
            // Presupunerile calculului, din baza: restul de reluat si valoarea bruta BOOK a sursei.
            Assert.Equal(3.00m, await Remaining(source));
            Assert.Equal(300_000m, (await Totals([source]))["BOOK"].Gross);
            var saved = await Send(new CreateAssetRestructure(await Transaction("CDM-DSC"), new DateOnly(2026, 11, 30), null, null, [source],
            [
                new RestructureTargetInput(true, null, null, 199_999.99m, null, null, null, null),
                new RestructureTargetInput(false, name + " (parte)", null, 100_000.01m, null, null, null, null),
            ]));
            var draft = await Send(new GetAssetRestructure(saved.Id));
            return (source, draft.Id, draft.RowVersion);
        }

        async Task<(decimal Source, decimal Created)> Split((long Source, long Id, byte[] RowVersion) prepared)
        {
            await Send(new ValidateAssetRestructure(prepared.Id, prepared.RowVersion));
            var created = (await Send(new GetAssetRestructure(prepared.Id))).Targets.Single(t => !t.KeepsSource).AssetId!.Value;
            // Brutul mutat pe fisa noua: 100.000,01 pe ambele moduri.
            Assert.Equal(100_000.01m, (await Totals([created]))["BOOK"].Gross);
            return (await Remaining(prepared.Source) ?? 0m, await Remaining(created) ?? 0m);
        }

        var standard = await Prepared("Linie de îmbuteliere subvenționată A");
        var other = await Prepared("Linie de îmbuteliere subvenționată B");
        Assert.Equal((2.00m, 1.00m), await Split(standard));

        await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.ToPositiveInfinity);
        try
        {
            Assert.Equal((1.99m, 1.01m), await Split(other));
        }
        finally
        {
            await CompanyRoundingMode.SetAsync(Database.ConnectionString, Database.CompanyId, MidpointRounding.AwayFromZero);
        }
    }
}
