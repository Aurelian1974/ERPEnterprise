using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Commissioning;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Predarea la plecare (02.15 M6 3.5, 4.3; pasul M6.6, M6-A4): deschiderea cu mijlocul fix si obiectele de inventar ale persoanei (65761 a doua),
/// rezolvarea fiecarei pozitii cu documentul potrivit (65762 altfel), inchiderea refuzata cat timp documentele nu sunt validate (65760) si, dupa
/// validare, suma de retinut din imputari (fara TVA, ca la M5.6 si M6.3), evenimentul PredareLaPlecareInchisa si fisa tiparita.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EmployeeHandoverIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Issue = new(2026, 12, 1);
    private static readonly DateOnly Exit = new(2026, 12, 15);

    /// <summary>Data plecarii: dupa ziua rularii, fiindca predarea se deschide azi si plecarea nu poate fi inaintea deschiderii (65756).</summary>
    private static readonly DateOnly Leaving = Erp.FixedAssets.Domain.BusinessDay.Today(TimeProvider.System).AddDays(30);

    private Task<int> Transaction(string code) => Query<int>("SELECT Id FROM core.TransactionType WHERE Code = @Code AND CompanyId IS NULL", new { Code = code });

    private Task<int> Admin() => Query<int>("SELECT EmployeeId FROM core.[User] WHERE Id = @Id", new { Id = Database.AdminId });

    private Task<int> Employee(string no, string first, string last) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No)
            INSERT INTO core.Employee (CompanyId, EmployeeNo, FirstName, LastName, HireDate, IsActive, CreatedBy)
            VALUES (@CompanyId, @No, @First, @Last, '2020-01-01', 1, 1);
        SELECT Id FROM core.Employee WHERE CompanyId = @CompanyId AND EmployeeNo = @No;
        """, new { Database.CompanyId, No = no, First = first, Last = last });

    private Task<int> Location(string code, string name, bool storage) => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code)
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, IsInUseStorage, CreatedBy) VALUES (@CompanyId, @Code, @Name, 1, @Storage, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = @Code;
        """, new { Database.CompanyId, Code = code, Name = name, Storage = storage });

    private Task<int> Item(string name) => Query<int>("""
        DECLARE @Set int, @Uom int, @Vat int = (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = 21 ORDER BY Id);
        SELECT TOP (1) @Set = l.UomSetId, @Uom = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
        INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
        VALUES (@Code, @Name, 9, @Set, @Uom, @Vat, 1, 1);
        DECLARE @Item int = SCOPE_IDENTITY();
        INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@Item, @Uom, 1);
        SELECT @Item;
        """, new { Code = "PLP-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Name = name });

    private async Task<long> Issued(string name, decimal unit, int employee)
    {
        var saved = await Send(new CreateInUseIssue(await Transaction("OBF-INI"), Issue, null,
            [new InUseIssueLineInput(1, null, await Item(name), null, 1m, unit, employee, null, null, null)]));
        await Send(new ValidateInUseIssue(saved.Id, saved.RowVersion, "Fără balanță de deschidere în test"));
        return (await Send(new GetInUseIssue(saved.Id))).Records.Single().Id;
    }

    /// <summary>Videoproiectorul (mijloc fix) cu persoana responsabila, pus in functiune pe 20.11.2026.</summary>
    private async Task<long> Asset(string name, decimal value, int employee)
    {
        var group = await Query<int>("SELECT Id FROM fa.AssetGroup WHERE CompanyId = @CompanyId AND Code = N'AUTO'", new { Database.CompanyId });
        var location = await Location("PLP-BIR", "Birou Cluj, etaj 2", storage: false);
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

    private async Task<long> Operation(string transaction, InUseOperationLineInput line, int? member = null) =>
        (await Send(new CreateInUseOperation(await Transaction(transaction), Exit, "Plecare", null, [line],
            member is null ? null : [new DisposalMemberInput(member.Value, true, "Președinte")]))).Id;

    private async Task ValidateOperation(long id) =>
        await Send(new ValidateInUseOperation(id, (await Send(new GetInUseOperation(id))).RowVersion));

    private async Task<EmployeeHandoverDto> Resolve(long id, long itemId, byte resolution, string type, long documentId)
    {
        var current = await Send(new GetEmployeeHandover(id));
        await Send(new ResolveEmployeeHandoverItem(id, itemId, resolution, type, documentId, current.RowVersion));
        return await Send(new GetEmployeeHandover(id));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A4")]
    public async Task An_item_given_after_opening_is_added_to_the_open_handover_and_blocks_closing_until_added()
    {
        Permissions.UnionWith([FixedAssetsPermissions.AssetView, FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue,
            FixedAssetsPermissions.InUseReturn, FixedAssetsPermissions.HandoverManage]);
        var radu = await Employee("plp.radu", "Radu", "Ilie");
        var storage = await Location("PLP-MAG", "Magazie obiecte folosite Cluj", storage: true);
        var office = await Location("PLP-BIR", "Birou Cluj, etaj 2", storage: false);
        var lamp = await Issued("Lampă de birou", 120m, radu);

        // Locatiile de restituire se filtreaza dupa marcajul de depozitare.
        var locations = (await Send(new Erp.FixedAssets.Application.Register.GetFixedAssetDocumentLookups())).Locations;
        Assert.True(locations.Single(l => l.Id == storage).IsInUseStorage);
        Assert.False(locations.Single(l => l.Id == office).IsInUseStorage);

        var opened = await Send(new OpenEmployeeHandover(radu, Leaving, null, "Încetare"));
        Assert.Single((await Send(new GetEmployeeHandover(opened.Id))).Items);

        // O dare dupa deschidere: inchiderea e refuzata (65765) pana la adaugare; adaugarea nu dubleaza pozitiile.
        var mouse = await Issued("Mouse wireless", 80m, radu);
        var handover = await Send(new GetEmployeeHandover(opened.Id));
        Assert.Equal("FA_HANDOVER_NEW_ITEMS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CloseEmployeeHandover(opened.Id, handover.RowVersion)))).Code);
        var refreshed = await Send(new RefreshEmployeeHandover(opened.Id, handover.RowVersion));
        Assert.Equal(1, refreshed.Added);
        Assert.Equal(0, (await Send(new RefreshEmployeeHandover(opened.Id, refreshed.RowVersion))).Added);
        handover = await Send(new GetEmployeeHandover(opened.Id));
        Assert.Equal([lamp, mouse], handover.Items.Select(i => i.InUseRecordId!.Value).Order());
        Assert.Equal("80.00", handover.Items.Single(i => i.InUseRecordId == mouse).Value);

        // Pozitiile rezolvate cu documentul validat nu se mai adauga; apoi predarea se inchide.
        foreach (var record in new[] { lamp, mouse })
        {
            var back = await Operation("OBR-MAN", new InUseOperationLineInput(1, record, 1m, ToLocationId: storage, Condition: 1));
            await Resolve(opened.Id, handover.Items.Single(i => i.InUseRecordId == record).Id, HandoverResolutions.Returned,
                FixedAssetDocumentTypes.InUseReturn, back);
            await ValidateOperation(back);
        }

        handover = await Send(new GetEmployeeHandover(opened.Id));
        Assert.Equal(0, (await Send(new RefreshEmployeeHandover(opened.Id, handover.RowVersion))).Added);
        await Send(new CloseEmployeeHandover(opened.Id, (await Send(new GetEmployeeHandover(opened.Id))).RowVersion));
        Assert.Equal((byte)3, (await Send(new GetEmployeeHandover(opened.Id))).Status);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-A4")]
    public async Task The_handover_closes_only_after_all_documents_are_validated_and_sums_the_charges()
    {
        Permissions.UnionWith([FixedAssetsPermissions.IntakeCreate, FixedAssetsPermissions.IntakeValidate, FixedAssetsPermissions.AssetView,
            FixedAssetsPermissions.AssetViewValues, FixedAssetsPermissions.CommissioningManage, FixedAssetsPermissions.DisposalCreate,
            FixedAssetsPermissions.DisposalValidate, FixedAssetsPermissions.InUseView, FixedAssetsPermissions.InUseIssue,
            FixedAssetsPermissions.InUseTransfer, FixedAssetsPermissions.InUseReturn, FixedAssetsPermissions.InUseWriteOff,
            FixedAssetsPermissions.HandoverManage]);
        var mihnea = await Employee("plp.mihnea", "Mihnea", "Pavel");
        var ana = await Employee("plp.ana", "Ana", "Dobre");
        var storage = await Location("PLP-MAG", "Magazie obiecte folosite Cluj", storage: true);
        var office = await Location("PLP-BIR", "Birou Cluj, etaj 2", storage: false);
        var monitor = await Issued("Monitor Dell P2425", 1_240m, mihnea);
        var phone = await Issued("Telefon Samsung A55", 1_100m, mihnea);
        var chair = await Issued("Scaun ergonomic", 650m, mihnea);
        var headset = await Issued("Căști Jabra Evolve2", 300m, mihnea);
        var bag = await Issued("Geantă de laptop", 150m, mihnea);
        var projector = await Asset("Videoproiector", 2_100m, mihnea);

        var opened = await Send(new OpenEmployeeHandover(mihnea, Leaving, ana, "Încetare"));
        Assert.Equal("FA_HANDOVER_EXISTS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new OpenEmployeeHandover(mihnea, Leaving, null, null)))).Code);
        var handover = await Send(new GetEmployeeHandover(opened.Id));
        Assert.StartsWith("PLP", handover.Number, StringComparison.Ordinal);
        Assert.Equal(6, handover.Items.Count);
        long Item(long? asset, long? record) => handover.Items.Single(i => i.AssetId == asset && i.InUseRecordId == record).Id;

        // Documentele pozitiilor: transfer la Ana, restituire, ramane pe locatie, lipsa imputata 320, casare cu comisia, lipsa MF imputata 2.100.
        var toAna = await Operation("OBT-MAN", new InUseOperationLineInput(1, monitor, 1m, ToEmployeeId: ana));
        var back = await Operation("OBR-MAN", new InUseOperationLineInput(1, phone, 1m, ToLocationId: storage, Condition: 1));
        var stays = await Operation("OBT-MAN", new InUseOperationLineInput(1, chair, 1m, ToLocationId: office));
        var lost = await Operation("OBC-LIP", new InUseOperationLineInput(1, headset, 1m, Treatment: 1, ChargeEmployeeId: mihnea, ChargeAmount: 320m,
            DecisionRef: "Decizia 30/2026"));
        var scrapped = await Operation("OBC-MAN", new InUseOperationLineInput(1, bag, 1m), member: mihnea);
        var shortage = await Send(new CreateAssetDisposal(await Transaction("IMF-LIP"), Exit, null, null, "Lipsă la predare",
            [new AssetDisposalLineInput(projector)], null,
            Charges: [new AssetDisposalChargeInput(projector, ShortageTreatments.Imputed, mihnea, Amount: 2_100m, DueDate: Exit, DecisionRef: "Decizia 30/2026")]));

        // Un document care nu contine pozitia sau nu se potriveste rezolvarii e refuzat (65762).
        Assert.Equal("FA_HANDOVER_DOCUMENT_MISMATCH", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Resolve(opened.Id, Item(null, monitor), HandoverResolutions.Successor, FixedAssetDocumentTypes.InUseReturn, back))).Code);

        await Resolve(opened.Id, Item(null, monitor), HandoverResolutions.Successor, FixedAssetDocumentTypes.InUseTransfer, toAna);
        await Resolve(opened.Id, Item(null, phone), HandoverResolutions.Returned, FixedAssetDocumentTypes.InUseReturn, back);
        await Resolve(opened.Id, Item(null, chair), HandoverResolutions.StaysOnLocation, FixedAssetDocumentTypes.InUseTransfer, stays);
        await Resolve(opened.Id, Item(null, headset), HandoverResolutions.Shortage, FixedAssetDocumentTypes.InUseWriteOff, lost);
        await Resolve(opened.Id, Item(null, bag), HandoverResolutions.WriteOff, FixedAssetDocumentTypes.InUseWriteOff, scrapped);
        handover = await Resolve(opened.Id, Item(projector, null), HandoverResolutions.Shortage, FixedAssetDocumentTypes.AssetDisposal, shortage.Id);
        Assert.All(handover.Items, i => Assert.Equal((byte)1, i.DocumentStatus));

        // Inchiderea cu documentele in ciorna e refuzata (65760); dupa validarea tuturor, suma de retinut e 2.420,00 (fara TVA).
        Assert.Equal("FA_HANDOVER_OPEN_ITEMS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CloseEmployeeHandover(opened.Id, handover.RowVersion)))).Code);
        foreach (var id in new[] { toAna, back, stays, lost, scrapped })
        {
            await ValidateOperation(id);
        }

        Assert.Equal("FA_HANDOVER_OPEN_ITEMS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CloseEmployeeHandover(opened.Id, handover.RowVersion)))).Code);
        await Send(new ValidateAssetDisposal(shortage.Id, (await Send(new GetAssetDisposal(shortage.Id))).RowVersion));

        handover = await Send(new GetEmployeeHandover(opened.Id));
        Assert.All(handover.Items, i => Assert.Equal((byte)3, i.DocumentStatus));
        // Plan 5.3, punctul 1 (D1): cu sume imputate, temeiul retinerii e obligatoriu; acordul scris se ataseaza; plafonul e de 5 salarii minime brute
        // de la data plecarii (aici 5 x 400,00 = 2.000,00 sub suma imputata de 2.420,00).
        Assert.Equal("FA_HANDOVER_WITHHOLDING_BASIS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CloseEmployeeHandover(opened.Id, handover.RowVersion)))).Code);
        Assert.Equal("FA_HANDOVER_AGREEMENT_MISSING", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CloseEmployeeHandover(opened.Id, handover.RowVersion, HandoverWithholdingBases.Agreement)))).Code);
        await Send(new AttachHandoverDocument(opened.Id, "acord-retinere.pdf", "%PDF-1.4 acord"u8.ToArray()));
        Assert.Equal("acord-retinere.pdf", (await Send(new GetHandoverAttachments(opened.Id))).Single().FileName);
        handover = await Send(new GetEmployeeHandover(opened.Id));
        Assert.Equal("FA_MINIMUM_WAGE_MISSING", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CloseEmployeeHandover(opened.Id, handover.RowVersion, HandoverWithholdingBases.Agreement)))).Code);
        Permissions.UnionWith([FixedAssetsPermissions.ConfigurationView, FixedAssetsPermissions.ConfigurationManage]);
        await Send(new AddMinimumGrossWage(new DateOnly(2026, 1, 1), 400m, "Valoare de test"));
        Assert.Equal("FA_MINIMUM_WAGE_DATE_CONFLICT", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new AddMinimumGrossWage(new DateOnly(2026, 1, 1), 500m, "Valoare de test")))).Code);
        Assert.Equal("400.00", (await Send(new GetMinimumGrossWages())).Single().Amount);
        var closed = await Send(new CloseEmployeeHandover(opened.Id, handover.RowVersion, HandoverWithholdingBases.Agreement));
        Assert.Equal((2_420m, (decimal?)2_000m), (closed.ChargeTotal, closed.WithholdingAmount));
        var closedView = await Send(new GetEmployeeHandover(opened.Id));
        Assert.Equal(((byte?)1, "2000.00"), (closedView.WithholdingBasis, closedView.WithholdingAmount));
        Assert.Equal((byte)3, (await Send(new GetEmployeeHandover(opened.Id))).Status);

        var evt = JsonSerializer.Deserialize<PredareLaPlecareInchisa>(await Query<string>(
            "SELECT TOP (1) Payload FROM core.Outbox WHERE EventType LIKE N'%.PredareLaPlecareInchisa' AND Payload LIKE @Id ORDER BY Id",
            new { Id = $"%\"employeeHandoverId\":{opened.Id},%" }), Json)!;
        Assert.Equal((mihnea, 2_420m, 6, (decimal?)2_000m, (byte?)1), (evt.EmployeeId, evt.ChargeTotal, evt.Positions.Count, evt.WithholdingAmount, evt.WithholdingBasis));

        // Dupa inchidere se poate deschide o predare noua; fisa tiparita.
        Erp.Pdf.PdfSetup.Configure(null);
        var pdf = await Send(new PrintEmployeeHandover(opened.Id));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.True(pdf.Content.Length > 1000);
        Assert.Contains(await Send(new GetEmployeeHandovers()), h => h.Id == opened.Id && h.Resolved == 6 && h.ChargeTotal == "2420.00");
    }
}
