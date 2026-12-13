using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Counts;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Scanarea inventarului, pasul M7.2 (02.15 M7 3.2): comisia scaneaza numai locatiile ei (65853), eticheta gasita pe lista, in alt loc, necunoscuta
/// si bunul fara eticheta, cantitatea numarata pe pozitia OB, starea tehnica si poza; un lot offline trimis de doua ori nu dubleaza nimic (M7-A2);
/// dupa anulare scanarile sunt refuzate (65852). Pasul M7.7a: „Incheie locatia” (redeschisa de o scanare noua) si eticheta deteriorata (coada
/// etichetelor de reinnoit, golita de tiparirea etichetei).
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AssetCountScanIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly DateOnly CountDate = new(2026, 12, 10);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Employee(string no, string first, string last) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No)
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, HireDate, IsActive, CreatedBy)
            VALUES (@CompanyId, @No, @First, @Last, '2020-01-01', 1, 1);
        SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No;
        """, new { Database.CompanyId, No = no, First = first, Last = last });

    private Task<int> Location(string code, string name) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, @Code, @Name, 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code, Name = name });

    private Task<int> Item(string name) => Query<int>("""
        DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, @Name, 9, @Set, @Uom, @Vat, 1, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        SELECT @Item;
        """, new { Code = "INV-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name });

    private async Task<long> Issued(string name, decimal unit, int employee, int location, decimal quantity = 1m)
    {
        var saved = await Send(new CreateInUseIssue(await Transaction("OBF-INI"), new DateOnly(2026, 12, 1), null,
            [new InUseIssueLineInput(1, null, await Item(name), null, quantity, unit, employee, location, null, null)]));
        await Send(new ValidateInUseIssue(saved.Id, saved.RowVersion, "Fără balanță de deschidere în test"));
        return (await Send(new GetInUseIssue(saved.Id))).Records.Single().Id;
    }

    private async Task<long> Asset(string name, decimal value, int employee, int location)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var line = new AssetIntakeLineInput(name, group, null, value, 1, LocationId: location, ResponsibleEmployeeId: employee);
        var saved = await Send(new SaveAssetIntake(null, await Transaction("MFI-APT"), new DateOnly(2026, 11, 10), null, null, "Aport", null, null, false,
            null, [line], null));
        var intake = await Send(new GetAssetIntake((await Send(new ValidateAssetIntake(saved.Id, saved.RowVersion))).Id));
        var draft = await Send(new GenerateAssetCommissioning(await Transaction("PIF-MFI"),
            [.. intake.Lines.Select(l => new GenerationPick(FixedAssetDocumentTypes.AssetIntake, intake.Id, l.Id, 1m, null, null))],
            new DateOnly(2026, 11, 20), "Recepție", [new CommissioningMemberInput(employee, true, "Președinte")], null));
        await Send(new ValidateAssetCommissioning(draft.Id, draft.RowVersion));
        return intake.Lines.Single().AssetId;
    }

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private void Grant() => Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate,
        FixedAssetsPermissions.AssetView, FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage,
        FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue, FixedAssetsPermissions.CountView, FixedAssetsPermissions.CountCreate,
        FixedAssetsPermissions.CountStart, FixedAssetsPermissions.CountScan]);

    private static AssetCountScanInput Scan(int location, string? code, decimal? quantity = null, byte? condition = null, string? description = null,
        int minute = 0) => new(Guid.NewGuid(), location, code, quantity, condition, description, new DateTime(2026, 12, 10, 8, minute, 0, DateTimeKind.Utc));

    [Fact]
    [Trait("Criteriu", "02.15-M7-A2")]
    public async Task Scans_sent_twice_from_offline_do_not_duplicate_and_the_committee_scans_only_its_locations()
    {
        Grant();
        var admin = await Admin();
        var other = await Employee("scan.ioana", "Ioana", "Pavel");
        var room = await Location("SCAN-SALA", "Sala de ședințe Turda");
        var office = await Location("SCAN-BIR", "Birou etaj 2 Turda");
        var projector = await Asset("Videoproiector Epson EB-L630U", 5_100m, admin, room);
        var laptop = await Asset("Laptop Dell Latitude 5550", 6_300m, admin, office);
        var chairs = await Issued("Scaun vizitator", 120m, admin, room, 12m);

        var draft = await Send(new SaveAssetCount(null, await Transaction("INV-ANUAL"), CountDate, new DateOnly(2026, 12, 31), true, true, false,
            "Decizia 23/2026", null, [room, office], [], [
                new AssetCountCommitteeInput(1, "Comisia centrală", true, [new AssetCountMemberInput(other, true)], []),
                new AssetCountCommitteeInput(2, "Comisia sălii", false, [new AssetCountMemberInput(admin, true)], [room])], null));
        await Send(new StartAssetCount(draft.Id, draft.RowVersion));
        var lines = await Send(new GetAssetCountLines(draft.Id));
        string Label(Func<AssetCountLineDto, bool> pick) => lines.Single(pick).LabelCode;
        var projectorLabel = Label(l => l.AssetId == projector);
        var laptopLabel = Label(l => l.AssetId == laptop);
        var chairsLabel = Label(l => l.InUseRecordId == chairs);

        // Utilizatorul (in comisia salii) vede numai sala; biroul e al comisiei centrale (65853).
        var scope = await Send(new GetAssetCountScanScope());
        Assert.Equal([room], scope.Where(s => s.AssetCountId == draft.Id).Select(s => s.LocationId));
        // Interogarile nu trec prin traducerea erorilor din tranzactie: codul SQL se traduce in API (403 FA_COUNT_LOCATION_NOT_ASSIGNED).
        Assert.Equal(65853, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Send(new GetAssetCountScanList(draft.Id, office)))).Number);
        Assert.Equal("FA_COUNT_LOCATION_NOT_ASSIGNED",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new RecordAssetCountScans(draft.Id, [Scan(office, laptopLabel)])))).Code);

        var list = await Send(new GetAssetCountScanList(draft.Id, room));
        Assert.Equal(2, list.Lines.Count);
        Assert.Equal("Comisia sălii", list.Header.CommitteeName);

        // Plan 5.1 (E9): eticheta deteriorata se cauta in tot inventarul, si in afara salii: dupa denumire (fara diacritice), eticheta, obiectele de inventar.
        // Plan 5.1 (E9): si dupa seria obiectului de inventar.
        await Send(new SetInUseSerialNumber(chairs, "SCN-2026-77"));
        Assert.Contains(await Send(new SearchAssetCountLines(draft.Id, "scn-2026")), h => h.LabelCode == chairsLabel && h.SerialNumber == "SCN-2026-77");
        var hit = Assert.Single(await Send(new SearchAssetCountLines(draft.Id, "laptop dell")));
        Assert.Equal((laptopLabel, (int?)office, false), (hit.LabelCode, hit.ExpectedLocationId, hit.Scanned));
        Assert.Contains(await Send(new SearchAssetCountLines(draft.Id, chairsLabel.ToLowerInvariant())), h => h.LineKind == 2 && h.LabelCode == chairsLabel);
        Assert.Contains("text", (await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SearchAssetCountLines(draft.Id, " x ")))).Errors.Keys,
            StringComparer.OrdinalIgnoreCase);

        AssetCountScanInput[] batch = [
            Scan(room, projectorLabel.ToLowerInvariant(), condition: 2, minute: 1),
            // Plan 5.1 (E10): codul DataMatrix are si denumirea dupa „|”; se citeste numai numarul de inventar.
            Scan(room, laptopLabel + "|Laptop Dell Latitude 5440", minute: 2),
            Scan(room, chairsLabel, quantity: 11m, minute: 3),
            Scan(room, chairsLabel, minute: 4),
            Scan(room, "XX-999", minute: 5),
            Scan(room, null, description: "Tablă magnetică fără etichetă", condition: 1, minute: 6),
        ];
        var first = await Send(new RecordAssetCountScans(draft.Id, batch));
        Assert.Equal([AssetCountScanResults.Found, AssetCountScanResults.OtherLocation, AssetCountScanResults.Found, AssetCountScanResults.Found,
            AssetCountScanResults.Extra, AssetCountScanResults.Unlabeled], first.Select(r => r.ResultKind));
        Assert.All(first, r => Assert.False(r.Duplicate));
        Assert.Equal("Birou etaj 2 Turda", first[1].ExpectedLocationName);
        Assert.Equal(12m, first[3].FoundQuantity);

        // Retrimiterea aceluiasi lot (telefonul nu a primit raspunsul): nimic nou, aceleasi rezultate (M7-A2).
        var again = await Send(new RecordAssetCountScans(draft.Id, batch));
        Assert.All(again, r => Assert.True(r.Duplicate));
        Assert.Equal(first.Select(r => (r.ScanId, r.ResultKind, r.LineId)), again.Select(r => (r.ScanId, r.ResultKind, r.LineId)));
        Assert.Equal(6, await Query<int>("SELECT COUNT(*) FROM fa.AssetCountScan WHERE AssetCountId = @Id", new { draft.Id }));

        var after = await Send(new GetAssetCountLines(draft.Id));
        var p = after.Single(l => l.AssetId == projector);
        Assert.Equal(("1", room, (byte?)2), (p.FoundQuantity, p.FoundLocationId, p.Condition));
        Assert.Equal(("1", room), (after.Single(l => l.AssetId == laptop).FoundQuantity, after.Single(l => l.AssetId == laptop).FoundLocationId));
        Assert.Equal("12", after.Single(l => l.InUseRecordId == chairs).FoundQuantity);

        // Bunul gasit deja de alta comisie (aici, simulat: constatarea videoproiectorului trecuta pe comisia centrala): raspunsul o numeste,
        // cantitatea ramane 1 (M7 4.3).
        await Execute("""
            UPDATE l SET CommitteeId = c.Id FROM fa.AssetCountLine AS l JOIN fa.AssetCountCommittee AS c ON c.AssetCountId = l.AssetCountId AND c.IsCentral = 1
            WHERE l.AssetCountId = @Id AND l.AssetId = @Asset
            """, new { draft.Id, Asset = projector });
        var twice = (await Send(new RecordAssetCountScans(draft.Id, [Scan(room, projectorLabel, minute: 6)]))).Single();
        Assert.Equal(((short?)1, 1m), (twice.AlreadyFoundCommitteeNo, twice.FoundQuantity));

        // Un plus de numarare pe pozitie (+1) si apoi o noua numaratoare (o inlocuieste).
        await Send(new RecordAssetCountScans(draft.Id, [Scan(room, chairsLabel, minute: 7)]));
        Assert.Equal("13", (await Send(new GetAssetCountLines(draft.Id))).Single(l => l.InUseRecordId == chairs).FoundQuantity);
        await Send(new RecordAssetCountScans(draft.Id, [Scan(room, chairsLabel, quantity: 12m, minute: 8)]));
        Assert.Equal("12", (await Send(new GetAssetCountLines(draft.Id))).Single(l => l.InUseRecordId == chairs).FoundQuantity);

        // Plan 5.1 (E9b): eticheta de reinnoit si pe obiectul de inventar (numaratoarea data ramane), in coada; eticheta tiparita a pozitiei il scoate.
        await Send(new RecordAssetCountScans(draft.Id, [Scan(room, chairsLabel, quantity: 12m, minute: 9) with { LabelRenewal = true }]));
        var renewal = Assert.Single(await Send(new GetAssetLabelRenewals(draft.Id)), r => r.InUseRecordId == chairs);
        Assert.Equal((chairsLabel, (long?)null), (renewal.InventoryNumber, renewal.AssetId));
        Erp.Pdf.PdfSetup.Configure(null);
        Permissions.Add(FixedAssetsPermissions.LabelPrint);
        var chairLabels = await Send(new PrintInUseLabels([chairs]));
        Assert.Equal("application/pdf", chairLabels.ContentType);
        Assert.True(chairLabels.Content.Length > 1_000);
        Assert.DoesNotContain(await Send(new GetAssetLabelRenewals(draft.Id)), r => r.InUseRecordId == chairs);
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM fa.InUseLabelPrint WHERE InUseRecordId = @Id", new { Id = chairs }));

        // Lista telefonului: laptopul gasit aici, cele doua extra, poza pe bunul fara eticheta.
        var photo = await Send(new AttachAssetCountScanPhoto(draft.Id, batch[5].ScanId, "tabla.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        list = await Send(new GetAssetCountScanList(draft.Id, room));
        Assert.Equal(3, list.Lines.Count);
        Assert.Equal(2, list.Extras.Count);
        Assert.Equal(photo, list.Extras.Single(x => x.ResultKind == AssetCountScanResults.Unlabeled).PhotoAttachmentId);
        Assert.Equal(2, (await Send(new GetAssetCountScanScope())).Single(s => s.AssetCountId == draft.Id).Found);

        // Validarea lotului: bunul fara eticheta are nevoie de descriere.
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new RecordAssetCountScans(draft.Id, [Scan(room, null)])));
        Assert.Contains(invalid.Errors.Keys, k => k.Contains("description", StringComparison.OrdinalIgnoreCase));

        await Send(new CancelAssetCount(draft.Id, (await Send(new GetAssetCount(draft.Id))).RowVersion));
        Assert.Equal("FA_COUNT_NOT_RUNNING",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new RecordAssetCountScans(draft.Id, [Scan(room, projectorLabel)])))).Code);
        Assert.Equal(65852, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => Send(new SearchAssetCountLines(draft.Id, "laptop")))).Number);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A1")]
    public async Task A_component_is_shown_under_its_principal_counts_in_the_totals_and_its_label_does_not_mark_the_principal_found()
    {
        // Sesiunea 5, T4 (decizia: afisare informativa sub bunul principal, fara scanare proprie).
        Grant();
        var admin = await Admin();
        var room = await Location("SCAN-COMP", "Sala componentelor");
        var press = await Asset("Presă hidraulică", 40_000m, admin, room);
        var componentLabel = "C-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var component = await Query<long>("""
            INSERT INTO fa.Asset (CompanyId, InventoryNumber, Name, AssetGroupId, AcquisitionModeId, Status, IntakeDate, CommissioningDate, ParentAssetId,
                                  ComponentNo, CreatedBy)
            SELECT p.CompanyId, @Label, N'Motor presă', p.AssetGroupId, p.AcquisitionModeId, 2, '2026-11-20', '2026-11-20', p.Id, 1, 1
            FROM fa.Asset AS p WHERE p.Id = @Parent;
            DECLARE @Id bigint = SCOPE_IDENTITY();
            INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DocumentType, DocumentId, GrossDelta, CreatedBy)
            VALUES (@Id, 'BOOK', '2026-11-01', 'INTAKE', 'TEST', 1, 2500, 1);
            SELECT @Id;
            """, new { Label = componentLabel, Parent = press });

        var draft = await Send(new SaveAssetCount(null, await Transaction("INV-ANUAL"), CountDate, new DateOnly(2026, 12, 31), true, false, false,
            "Decizia 24/2026", null, [room], [], [new AssetCountCommitteeInput(1, "Comisia componentelor", true, [new AssetCountMemberInput(admin, true)], [room])],
            null));
        await Send(new StartAssetCount(draft.Id, draft.RowVersion));

        // Componenta nu are linie proprie: apare sub bunul principal, cu valoarea ei, inclusa in totaluri.
        var lines = await Send(new GetAssetCountLines(draft.Id));
        Assert.DoesNotContain(lines, l => l.AssetId == component);
        var principal = lines.Single(l => l.AssetId == press);
        var shown = Assert.Single(principal.Components!);
        Assert.Equal((component, componentLabel, "2500.00"), (shown.AssetId, shown.InventoryNumber, shown.BookValue));
        var count = await Send(new GetAssetCount(draft.Id));
        var principalBook = decimal.Parse(principal.BookValue, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(FaAmounts.Money(principalBook + 2_500m), count.BookValue);
        Assert.Equal(FaAmounts.Money(principalBook + 2_500m), count.Progress.Single(p => p.LocationId == room).BookValue);

        // Eticheta componentei: „componenta a MF ...”, nu bun extra, si principalul ramane neconstatat.
        var scanned = Assert.Single(await Send(new RecordAssetCountScans(draft.Id, [Scan(room, componentLabel.ToLowerInvariant(), minute: 1)])));
        Assert.Equal(AssetCountScanResults.Component, scanned.ResultKind);
        Assert.Null(scanned.LineId);
        Assert.Equal((principal.LabelCode, "Motor presă"), (scanned.LabelCode, scanned.Name));
        Assert.Null((await Send(new GetAssetCountLines(draft.Id))).Single(l => l.AssetId == press).FoundQuantity);
        Assert.Empty((await Send(new GetAssetCountScanList(draft.Id, room))).Extras);

        // Principalul gasit: componenta are valoarea de inventar a ei.
        await Send(new RecordAssetCountScans(draft.Id, [Scan(room, principal.LabelCode, minute: 2)]));
        // Regulile valorii lucreaza pe randurile interne cu decimal (raspunsul are textul; plan 5.1, E19b).
        IReadOnlyList<AssetCountLineData> data = [];
        await InTransaction(async sp => data = await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<IAssetCountStore>(sp).LinesAsync(Database.CompanyId, draft.Id, null, null, Ct));
        var found = data.Single(l => l.AssetId == press);
        Assert.Equal(2_500m, AssetCountValuation.ComponentInventoryValue(found, found.Components!.Single()));
        Assert.Equal(found.BookValue + 2_500m, AssetCountValuation.BookValueWithComponents(found));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-A2")]
    public async Task Finishing_a_location_is_reopened_by_a_new_scan_and_a_damaged_label_goes_to_the_renewal_queue_until_printed()
    {
        Grant();
        var admin = await Admin();
        var other = await Employee("scan.radu", "Radu", "Ilie");
        var store = await Location("SCAN-DEP", "Depozit Turda");
        var hall = await Location("SCAN-HOL", "Hol Turda");
        var forklift = await Asset("Transpalet electric Jungheinrich", 9_800m, admin, store);
        var scale = await Asset("Cântar platformă 600 kg", 3_200m, admin, store);
        await Asset("Vitrină frigorifică", 4_100m, admin, hall);

        var draft = await Send(new SaveAssetCount(null, await Transaction("INV-ANUAL"), CountDate, new DateOnly(2026, 12, 31), true, true, false,
            "Decizia 24/2026", null, [store, hall], [], [
                new AssetCountCommitteeInput(1, "Comisia centrală", true, [new AssetCountMemberInput(other, true)], []),
                new AssetCountCommitteeInput(2, "Comisia depozitului", false, [new AssetCountMemberInput(admin, true)], [store])], null));
        await Send(new StartAssetCount(draft.Id, draft.RowVersion));
        var lines = await Send(new GetAssetCountLines(draft.Id));
        var forkliftLabel = lines.Single(l => l.AssetId == forklift).LabelCode;

        // Incheierea locatiei: liniile asteptate, gasite si lipsa; holul nu e al comisiei (65853).
        var finished = await Send(new FinishAssetCountLocation(draft.Id, store));
        Assert.Equal((2, 0, 2), (finished.Expected, finished.Found, finished.Missing));
        Assert.NotNull((await Send(new GetAssetCountScanScope())).Single(s => s.AssetCountId == draft.Id).FinishedAt);
        Assert.NotNull((await Send(new GetAssetCount(draft.Id))).Progress.Single(p => p.LocationId == store).FinishedAt);
        Assert.Equal("FA_COUNT_LOCATION_NOT_ASSIGNED",
            (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new FinishAssetCountLocation(draft.Id, hall)))).Code);

        // Transpaletul are eticheta deteriorata: gasit dupa denumire pe telefon si marcat; scanarea redeschide locatia.
        await Send(new RecordAssetCountScans(draft.Id, [Scan(store, forkliftLabel, minute: 10) with { LabelRenewal = true }]));
        Assert.Null((await Send(new GetAssetCountScanScope())).Single(s => s.AssetCountId == draft.Id).FinishedAt);
        var list = await Send(new GetAssetCountScanList(draft.Id, store));
        Assert.True(list.Lines.Single(l => l.LabelCode == forkliftLabel).LabelRenewal);
        Assert.False(list.Lines.Single(l => l.LabelCode != forkliftLabel).LabelRenewal);
        Assert.True(await Query<bool>("SELECT LabelRenewal FROM fa.AssetCountScan WHERE AssetCountId = @Id", new { draft.Id }));

        var queue = await Send(new GetAssetLabelRenewals(draft.Id));
        Assert.Equal([forklift], queue.Select(q => q.AssetId));
        Assert.Equal(("Depozit Turda", (await Send(new GetAssetCount(draft.Id))).Number), (queue[0].LocationName, queue[0].CountNumber));

        // Eticheta tiparita dupa scanare scoate bunul din coada.
        await Execute("""
            INSERT INTO fa.AssetLabelPrint (CompanyId, AssetId, LabelFormatId, OutputKind, Copies, IsReprint, PrintedBy)
            SELECT @CompanyId, @Asset, (SELECT TOP (1) Id FROM fa.LabelFormat ORDER BY Id), 1, 1, 1, @User
            """, new { Database.CompanyId, Asset = forklift, User = Database.AdminId });
        Assert.Empty(await Send(new GetAssetLabelRenewals(draft.Id)));

        // Marcajul cere un cod (bunul de pe lista); a doua incheiere actualizeaza progresul.
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new RecordAssetCountScans(draft.Id, [Scan(store, null, description: "Raft", minute: 11) with { LabelRenewal = true }])));
        Assert.Contains(invalid.Errors.Keys, k => k.Contains("labelRenewal", StringComparison.OrdinalIgnoreCase));
        finished = await Send(new FinishAssetCountLocation(draft.Id, store));
        Assert.Equal((2, 1, 1), (finished.Expected, finished.Found, finished.Missing));
        Assert.Contains(scale, lines.Select(l => l.AssetId ?? 0));

        await Send(new CancelAssetCount(draft.Id, (await Send(new GetAssetCount(draft.Id))).RowVersion));
        Assert.Equal("FA_COUNT_NOT_RUNNING", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new FinishAssetCountLocation(draft.Id, store)))).Code);
    }
}
