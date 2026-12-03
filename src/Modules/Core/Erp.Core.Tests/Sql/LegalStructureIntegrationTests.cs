using Erp.Core.Application.Organization;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Data;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// Structura juridica (02.01, 3.1.1; structura-firma-handoff_v1 §3): sucursale si puncte de lucru, participatii si filiale,
/// statutul fiscal calculat al sediilor secundare pe structura „Carpatica”, cu pragul de salariati dupa data (5 pana in 2025, 1 din 2026).
/// </summary>
public sealed partial class OrganizationIntegrationTests
{
    // Localitatile SIRUTA (nivelul 3) din datele de test; UAT-ul rezulta din ele (sectoarele Bucurestiului sunt UAT-uri distincte).
    private const int Brasov = 40205, Ghimbav = 40223, Codlea = 40250, Sibiu = 143469, Cisnadie = 143744, ClujNapoca = 54984, Floresti = 57715,
        Sector1 = 179141, Sector3 = 179169;

    private static readonly DateOnly Today = new(2026, 12, 3);

    private async Task<SavedEntity> LegalCompanyAsync(string name, string city, string county, int siruta, string address = "Str. Principală 1") =>
        await Send(new SaveCompany(null, null, Code(), name, NewFiscalCode(), true, false, "J08/1234/2015", "200.00", address, city, county, "RO", null,
            await PolicyId(), true, true, null, CitySirutaCode: siruta));

    private Task<SavedEntity> SediuAsync(int companyId, string name, string city, string county, int siruta, int employees, byte kind = BranchKinds.WorkPoint,
        int? parent = null, bool designated = false, string? fiscalCode = null, string? tradeRegisterNo = null) =>
        Send(new SaveBranch(null, companyId, Code(), name, "Str. " + name, city, county, "RO", null, true, null, CitySirutaCode: siruta, BranchKind: kind,
            ParentBranchId: parent, FiscalCode: fiscalCode, TradeRegisterNo: tradeRegisterNo, EmployeeCount: employees, IsDesignatedSeat: designated), companyId);

    private Task<SavedEntity> SucursalaAsync(int companyId, string name, string city, string county, int siruta) =>
        SediuAsync(companyId, name, city, county, siruta, 0, BranchKinds.Subsidiary, fiscalCode: NewFiscalCode(), tradeRegisterNo: "J08/2000/2020");

    private Task<SavedEntity> ParticipatieAsync(int held, int? holder, string percent, string? external = null) =>
        Send(new SaveCompanyShareholding(null, held, holder, external, external is null ? null : "AT", null, percent, null), held);

    private async Task<OrgTreeDto> TreeAsync(DateOnly atDate)
    {
        await using var session = new DbSession(database.ConnectionString);
        return await new Infrastructure.Organization.OrganizationStore(session).GetTreeAsync(database.AdminId, atDate, Ct);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.1.1")]
    public async Task Carpatica_structure_gives_the_expected_fiscal_status_for_every_secondary_establishment()
    {
        var holding = await LegalCompanyAsync("Carpatica Holding SA", "Brașov", "BV", Brasov, "Str. A nr. 1");
        var distributie = await LegalCompanyAsync("Carpatica Distribuție SRL", "Sibiu", "SB", Sibiu);
        var logistic = await LegalCompanyAsync("Carpatica Logistic SRL", "Brașov", "BV", Brasov);
        var soft = await LegalCompanyAsync("Carpatica Soft SRL", "Brașov", "BV", Brasov, "Str. A nr. 1");
        var retail = await LegalCompanyAsync("Carpatica Retail SA", "Cluj-Napoca", "CJ", ClujNapoca);
        var energie = await LegalCompanyAsync("Energie Verde SRL", "Ghimbav", "BV", Ghimbav);

        var birou = await SediuAsync(holding.Id, "PL Birou", "Brașov", "BV", Brasov, 8);
        var depozitGhimbav = await SediuAsync(holding.Id, "PL Depozit Ghimbav", "Ghimbav", "BV", Ghimbav, 0);
        var sucursalaSibiu = await SucursalaAsync(holding.Id, "Sucursala Sibiu", "Sibiu", "SB", Sibiu);
        var depozitSibiu = await SediuAsync(holding.Id, "PL Depozit Sibiu", "Sibiu", "SB", Sibiu, 12, parent: sucursalaSibiu.Id);
        var cisnadie = await SediuAsync(holding.Id, "PL Cisnădie", "Cisnădie", "SB", Cisnadie, 2, parent: sucursalaSibiu.Id);
        var sucursalaBrasov = await SucursalaAsync(distributie.Id, "Sucursala Brașov", "Brașov", "BV", Brasov);
        var codlea = await SediuAsync(distributie.Id, "PL Codlea", "Codlea", "BV", Codlea, 1, parent: sucursalaBrasov.Id);
        var plGhimbav = await SediuAsync(logistic.Id, "PL Ghimbav", "Ghimbav", "BV", Ghimbav, 15);
        var centru = await SediuAsync(retail.Id, "Magazin Centru", "Cluj-Napoca", "CJ", ClujNapoca, 6);
        var floresti = await SediuAsync(retail.Id, "Magazin Florești", "Florești", "CJ", Floresti, 4);
        var s1a = await SediuAsync(retail.Id, "Magazin Sector 1 A", "Sectorul 1", "B", Sector1, 9, designated: true);
        var s1b = await SediuAsync(retail.Id, "Magazin Sector 1 B", "Sectorul 1", "B", Sector1, 3);
        var s3 = await SediuAsync(retail.Id, "Magazin Sector 3", "Sectorul 3", "B", Sector3, 7);

        await ParticipatieAsync(distributie.Id, holding.Id, "100");
        await ParticipatieAsync(retail.Id, holding.Id, "70");
        await ParticipatieAsync(retail.Id, null, "30", "Alpen Invest GmbH");
        await ParticipatieAsync(energie.Id, holding.Id, "50");
        await ParticipatieAsync(logistic.Id, distributie.Id, "60");
        await ParticipatieAsync(logistic.Id, retail.Id, "40");
        await ParticipatieAsync(soft.Id, distributie.Id, "100");

        var tree = await TreeAsync(Today);
        var status = tree.FiscalStatuses.ToDictionary(s => s.BranchId);

        Assert.Equal(new BranchFiscalStatusDto(birou.Id, 3, null, 40198, null, null, null), status[birou.Id]);
        Assert.Equal(2, status[depozitGhimbav.Id].Status);
        // (statusul, sediul al carui CIF se foloseste, data de la care are CIF propriu din regula curenta)
        (int, int?, DateOnly?) Of(int branchId) => (status[branchId].Status, status[branchId].CifBranchId, status[branchId].NewSince);
        DateOnly? none = null, since2026 = new DateOnly(2026, 1, 1);

        Assert.Equal((1, sucursalaSibiu.Id, none), Of(sucursalaSibiu.Id));
        // Fata de firma (Brasov): CIF propriu; fata de sucursala (Sibiu): pe CIF-ul sucursalei. Diferite = de clarificat.
        Assert.Equal((9, (int?)null, none), Of(depozitSibiu.Id));
        Assert.Equal(((byte?)5, (byte?)4), (status[depozitSibiu.Id].CompanyVariantStatus, status[depozitSibiu.Id].BranchVariantStatus));
        Assert.Equal((5, cisnadie.Id, since2026), Of(cisnadie.Id));
        Assert.Equal((1, sucursalaBrasov.Id, none), Of(sucursalaBrasov.Id));
        Assert.Equal((5, codlea.Id, since2026), Of(codlea.Id));
        Assert.Equal((5, plGhimbav.Id, none), Of(plGhimbav.Id));
        Assert.Equal((3, (int?)null, none), Of(centru.Id));
        Assert.Equal((5, floresti.Id, since2026), Of(floresti.Id));
        Assert.Equal((6, s1a.Id, none), Of(s1a.Id));
        Assert.Equal((7, s1a.Id, none), Of(s1b.Id));
        Assert.Equal((5, s3.Id, none), Of(s3.Id));

        // Participatiile ajung in arbore cu denumirile; filialele sunt cele peste 50%.
        var subsidiaries = tree.Shareholdings.Where(s => s.HolderCompanyId is not null && decimal.Parse(s.CapitalPercent, System.Globalization.CultureInfo.InvariantCulture) > 50)
            .Select(s => (s.HolderName, s.HeldCompanyName)).Where(s => s.HolderName.StartsWith("Carpatica", StringComparison.Ordinal)).ToHashSet();
        Assert.Equal(4, subsidiaries.Count);
        Assert.Contains(("Carpatica Distribuție SRL", "Carpatica Logistic SRL"), subsidiaries);
        var alpen = Assert.Single(tree.Shareholdings, s => s.HeldCompanyId == retail.Id && s.HolderCompanyId is null);
        Assert.Equal(("Alpen Invest GmbH", "AT", "30.00"), (alpen.HolderName, alpen.ExternalHolderCountryCode, alpen.CapitalPercent));

        // Inainte de 2026 pragul era de 5 salariati: Cisnadie (2) si Floresti (4) nu aveau CIF, iar S1 B (3) nu intra in grupul din S1.
        var before = (await TreeAsync(new DateOnly(2025, 6, 1))).FiscalStatuses.ToDictionary(s => s.BranchId);
        Assert.Equal(2, before[cisnadie.Id].Status);
        Assert.Equal(2, before[floresti.Id].Status);
        Assert.Equal(2, before[s1b.Id].Status);
        Assert.Equal((5, (DateOnly?)null), ((int)before[s1a.Id].Status, before[s1a.Id].NewSince));
        Assert.Equal(9, before[depozitSibiu.Id].Status);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.1.1")]
    public async Task Secondary_establishment_rules_parent_fiscal_code_and_designated_seat()
    {
        var company = await LegalCompanyAsync("Firma sedii", "Cluj-Napoca", "CJ", ClujNapoca);
        var point = await SediuAsync(company.Id, "Punct", "Florești", "CJ", Floresti, 3);

        // Parintele unui punct de lucru e o sucursala, nu alt punct de lucru.
        var parent = await Assert.ThrowsAsync<ErpException>(() => SediuAsync(company.Id, "Sub punct", "Florești", "CJ", Floresti, 1, parent: point.Id));
        Assert.Equal("CORE_BRANCH_PARENT_INVALID", parent.Code);

        // Sucursala fara CUI si numar ORC: erori pe campuri.
        var unregistered = await Assert.ThrowsAsync<ErpValidationException>(() =>
            SediuAsync(company.Id, "Sucursala", "Sibiu", "SB", Sibiu, 0, BranchKinds.Subsidiary));
        Assert.Contains("fiscalCode", unregistered.Errors.Keys);
        Assert.Contains("tradeRegisterNo", unregistered.Errors.Keys);

        // CUI-ul sucursalei nu poate fi CUI-ul unei firme.
        var detail = await Send(new GetCompany(company.Id));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => SediuAsync(company.Id, "Sucursala", "Sibiu", "SB", Sibiu, 0, BranchKinds.Subsidiary,
            fiscalCode: detail.FiscalCode, tradeRegisterNo: "J32/100/2020"));
        Assert.Equal("CORE_BRANCH_DUPLICATE_FISCAL_CODE", duplicate.Code);

        // Un singur sediu desemnat pe firma si UAT; fara sediu desemnat, doua puncte in aceeasi UAT asteapta desemnarea (status 8).
        var second = await SediuAsync(company.Id, "Punct 2", "Florești", "CJ", Floresti, 2);
        Assert.All((await TreeAsync(Today)).FiscalStatuses.Where(s => s.BranchId == point.Id || s.BranchId == second.Id), s => Assert.Equal(8, s.Status));
        await SediuAsync(company.Id, "Punct 3", "Florești", "CJ", Floresti, 1, designated: true);
        var designated = await Assert.ThrowsAsync<ErpException>(() => SediuAsync(company.Id, "Punct 4", "Florești", "CJ", Floresti, 1, designated: true));
        Assert.Equal("CORE_DESIGNATED_SEAT_DUPLICATE", designated.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.1.1")]
    public async Task Shareholdings_cannot_exceed_100_percent_repeat_a_holder_or_make_control_circular()
    {
        var mother = await LegalCompanyAsync("Mama", "Brașov", "BV", Brasov);
        var daughter = await LegalCompanyAsync("Fiica", "Brașov", "BV", Brasov);
        var granddaughter = await LegalCompanyAsync("Nepoata", "Brașov", "BV", Brasov);
        await ParticipatieAsync(daughter.Id, mother.Id, "70");
        await ParticipatieAsync(granddaughter.Id, daughter.Id, "51");

        var over = await Assert.ThrowsAsync<ErpException>(() => ParticipatieAsync(daughter.Id, null, "30.01", "Terț SRL"));
        Assert.Equal("CORE_SHAREHOLDING_OVER_100", over.Code);

        var repeated = await Assert.ThrowsAsync<ErpException>(() => ParticipatieAsync(daughter.Id, mother.Id, "10"));
        Assert.Equal("CORE_SHAREHOLDING_DUPLICATE", repeated.Code);

        // Nepoata e controlata (indirect) de mama: mama nu poate deveni filiala nepoatei; o participatie minoritara e permisa.
        var circular = await Assert.ThrowsAsync<ErpException>(() => ParticipatieAsync(mother.Id, granddaughter.Id, "60"));
        Assert.Equal("CORE_SHAREHOLDING_CIRCULAR_CONTROL", circular.Code);
        var minority = await ParticipatieAsync(mother.Id, granddaughter.Id, "10");

        await Send(new DeleteCompanyShareholding(minority.Id, mother.Id, minority.RowVersion), mother.Id);
        Assert.DoesNotContain((await TreeAsync(Today)).Shareholdings, s => s.Id == minority.Id);
    }
}
