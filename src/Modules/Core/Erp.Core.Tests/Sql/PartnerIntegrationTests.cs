using System.Text;
using Dapper;
using Erp.Core.Api;
using Erp.Core.Application;
using Erp.Core.Application.Anaf;
using Erp.Core.Application.NumberSeries;
using Erp.Core.Application.Organization;
using Erp.Core.Application.Partners;
using Erp.Core.Application.Properties;
using Erp.Core.Application.Settings;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using MediatR;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>Baza ERP_IT_PARTNER: un administrator la nivelul instalarii si o firma cu seria de coduri „Core.Partner”.</summary>
public sealed class PartnerDatabase(SqlServerFixture sql) : IAsyncLifetime
{
    public string ConnectionString { get; private set; } = string.Empty;

    public int AdminId { get; private set; }

    public int CompanyId { get; private set; }

    /// <summary>Acelasi inel de chei pentru toate cererile testului (ca inelul din baza in productie).</summary>
    public IDataProtectionProvider DataProtection { get; } = new EphemeralDataProtectionProvider();

    public async ValueTask InitializeAsync()
    {
        ConnectionString = await sql.CreateErpDatabaseAsync($"ERP_IT_PARTNER_{Guid.NewGuid():N}"[..23].ToUpperInvariant(), CancellationToken.None);
        await using var connection = new SqlConnection(ConnectionString);
        AdminId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, CreatedBy)
            VALUES (NEWID(), N'admin.partner', N'Admin Parteneri', 1, 1, 1);
            DECLARE @Id int = SCOPE_IDENTITY();
            INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
            SELECT @Id, r.Id, NULL, 1 FROM core.Role AS r WHERE r.Code = N'ADMIN';
            SELECT @Id;
            """);
        CompanyId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'PFIRMA', N'Firma parteneri', N'18547290', 1, 0, N'J40/1234/2015', N'Str. 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// Partenerii pe SQL Server real (02.01, 3.2): CUI invalid sau duplicat refuzat (A9), cod unic fara majuscule (A21) sau alocat din
/// serie, CNP criptat si citit doar cu permisiune, jurnalizat (A13), proprietati configurabile, cautare fara diacritice, istoric.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class PartnerIntegrationTests(PartnerDatabase database) : IClassFixture<PartnerDatabase>
{
    private const string Cnp = "1800101221144";

    private readonly FakeAnaf anaf = new();

    /// <summary>Ceasul testului; null = ceasul inregistrat de Nucleu.</summary>
    private TimeProvider? clock;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<T> Send<T>(IRequest<T> request, int? companyId = null, params string[] without)
    {
        using var provider = Services(companyId, without);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    /// <summary>Un serviciu al Nucleului (de exemplu IMasterDataBlockCheck), cu acelasi context ca Send, in tranzactia lui: in aplicatie
    /// serviciile ruleaza mereu in tranzactia pipeline-ului sau a dispecerului, deci si ramurile lor cu eroare se probeaza asa.</summary>
    private async Task<T> Use<TService, T>(Func<TService, Task<T>> action) where TService : notnull
    {
        using var provider = Services(null, []);
        await using var scope = provider.CreateAsyncScope();
        var unit = scope.ServiceProvider.GetRequiredService<Erp.Core.Application.Abstractions.IUnitOfWork>();
        await unit.BeginAsync(Ct);
        var result = await action(scope.ServiceProvider.GetRequiredService<TService>());
        await unit.CommitAsync(Ct);
        return result;
    }

    private ServiceProvider Services(int? companyId, string[] without)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(PartnerIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton<IPersonalDataProtector>(new PersonalDataProtector(database.DataProtection));
        services.AddSingleton<IAnafVatRegistry>(anaf);
        if (clock is not null)
        {
            services.AddSingleton(clock);
        }

        var context = new FakeContext { UserId = database.AdminId, CompanyId = companyId ?? database.CompanyId };
        context.Permissions.UnionWith([CorePermissions.PartnerView, CorePermissions.PartnerManage, CorePermissions.PartnerViewPersonalData, CorePermissions.PartnerExport,
            CorePermissions.NomenclatureManage, CorePermissions.NumberSeriesManage, CorePermissions.SettingsManage, CorePermissions.PropertyManage,
            CorePermissions.ImportRun, CorePermissions.ItemView, CorePermissions.ItemManage, CorePermissions.ItemFamilyManage]);
        context.Permissions.ExceptWith(without);
        services.AddSingleton<ICurrentContext>(context);
        services.AddSingleton<Erp.Core.Application.Me.ICurrentUserProfile>(context);
        services.AddScoped<HandlerCalls>();
        return services.BuildServiceProvider();
    }

    private static int nextFiscal = 300;

    private static string NewFiscalCode()
    {
        for (var body = Interlocked.Increment(ref nextFiscal) * 1000; ; body++)
        {
            for (var control = 0; control <= 9; control++)
            {
                var candidate = $"{body}{control}";
                if (Erp.Core.Domain.RomanianFiscalCode.IsValid(candidate))
                {
                    return candidate;
                }
            }
        }
    }

    private static string Code() => "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static SavePartner Legal(string? code, string name, string fiscalCode, bool customer = true, bool supplier = false,
        IReadOnlyList<PartnerPropertyValue>? properties = null) =>
        new(null, code, name, 1, fiscalCode, customer, supplier, null, true, false, false, "J33/567/2012", "Str. Gării nr. 21", "Suceava", "SV", "RO",
            "720004", null, null, null, true, null, Properties: properties);

    private async Task<PartnerLookupsDto> Lookups() => await Send(new GetPartnerLookups());

    [Fact]
    [Trait("Criteriu", "02.01-N1.8")]
    public async Task A_romanian_address_without_a_siruta_city_is_listed_with_proposals_and_resolved_in_place()
    {
        // O adresa veche, cu localitatea scrisa gresit, ramane fara cod (inainte de N1.9 se putea salva asa): direct in tabel.
        var saved = await Send(Legal(null, "Adresă veche SRL", NewFiscalCode()));
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.ExecuteAsync("UPDATE core.Partner SET City = N'Suceva', CitySirutaCode = NULL WHERE Id = @id;", new { id = saved.Id });
        }

        var unresolved = await Send(new ListUnresolvedPartnerAddresses());
        var row = Assert.Single(unresolved, r => r.Kind == AddressCityKind.Partner && r.Id == saved.Id);
        var suceava = (await Send(new SearchCities("SV", "Suceava"))).First(c => c.Name == "Suceava");
        Assert.Contains(row.Proposals, p => p.SirutaCode == suceava.SirutaCode);

        // O localitate din alt judet e refuzata; cea aleasa din judet devine localitatea adresei, cu numele oficial.
        var cluj = (await Send(new SearchCities("CJ", "Cluj-Napoca"))).First();
        var wrong = await Assert.ThrowsAsync<ErpException>(() => Send(new SetPartnerAddressCity(saved.Id, null, cluj.SirutaCode)));
        Assert.Equal("CORE_INVALID_ADDRESS", wrong.Code);
        await Send(new SetPartnerAddressCity(saved.Id, null, suceava.SirutaCode));

        var partner = await Send(new GetPartner(saved.Id));
        Assert.Equal(("Suceava", suceava.SirutaCode), (partner.City, partner.CitySirutaCode));
        Assert.DoesNotContain(await Send(new ListUnresolvedPartnerAddresses()), r => r.Kind == AddressCityKind.Partner && r.Id == saved.Id);
    }

    [Fact]
    [Trait("Criteriu", "02.01-N1.9")]
    public async Task Romanian_address_with_a_city_missing_from_siruta_is_refused_and_an_old_unresolved_one_must_be_chosen_on_edit()
    {
        var unknown = await Assert.ThrowsAsync<ErpException>(() => Send(Legal(null, "Localitate necunoscută SRL", NewFiscalCode()) with { City = "Suceva" }));
        Assert.Equal("CORE_CITY_REQUIRED", unknown.Code);

        // Adresa veche nerezolvata: orice salvare a partenerului cere alegerea localitatii; cu localitatea aleasa trece.
        var saved = await Send(Legal(null, "Adresă veche de editat SRL", NewFiscalCode()));
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.ExecuteAsync("UPDATE core.Partner SET City = N'Suceva', CitySirutaCode = NULL WHERE Id = @id;", new { id = saved.Id });
        }

        var detail = await Send(new GetPartner(saved.Id));
        var edit = Legal(detail.Code, "Adresă veche editată SRL", detail.FiscalCode!) with { Id = saved.Id, RowVersion = detail.RowVersion, City = detail.City! };
        Assert.Equal("CORE_CITY_REQUIRED", (await Assert.ThrowsAsync<ErpException>(() => Send(edit))).Code);
        var suceava = (await Send(new SearchCities("SV", "Suceava"))).First(c => c.Name == "Suceava");
        await Send(edit with { CitySirutaCode = suceava.SirutaCode });
        Assert.Equal(suceava.SirutaCode, (await Send(new GetPartner(saved.Id))).CitySirutaCode);
    }


    private async Task<int> PropertyId(string code) => (await Lookups()).Properties.Single(p => p.Code == code).Id;

    private async Task<IReadOnlyList<PartnerPropertyValue>> Segment(string option = "RETAIL")
    {
        var lookups = await Lookups();
        var segment = lookups.Properties.Single(p => p.Code == "SEGMENT");
        return [new(segment.Id, ValueOptionId: lookups.Options.Single(o => o.PropertyDefinitionId == segment.Id && o.Code == option).Id)];
    }

    [Fact]
    [Trait("Criteriu", "02.01-A9")]
    [Trait("Criteriu", "R222")]
    public async Task Invalid_or_duplicate_fiscal_code_and_duplicate_code_are_refused()
    {
        var code = Code();
        var cui = NewFiscalCode();
        var saved = await Send(Legal(code, "Agro Nord Distribuție SRL", "RO" + cui, properties: await Segment()));
        var detail = await Send(new GetPartner(saved.Id));
        Assert.Equal((code, cui, (byte)1), (detail.Code, detail.FiscalCode, detail.PartnerType));

        var duplicateFiscal = await Assert.ThrowsAsync<ErpException>(async () => await Send(Legal(Code(), "Alt partener", cui, properties: await Segment())));
        Assert.Equal("CORE_PARTNER_DUPLICATE_FISCAL_CODE", duplicateFiscal.Code);

        // R222: numele cu „%” ajunge neschimbat in mesaj (THROW il citeste ca format).
        var (cottonCode, cottonCui) = (Code(), NewFiscalCode());
        await Send(Legal(cottonCode, "Bumbac 100% Natural SRL", cottonCui, properties: await Segment()));
        var cotton = await Assert.ThrowsAsync<ErpException>(async () => await Send(Legal(Code(), "Alt partener", cottonCui, properties: await Segment())));
        Assert.StartsWith($"Partenerul „Bumbac 100% Natural SRL” (cod {cottonCode}) cu acest CUI există deja", cotton.Message, StringComparison.Ordinal);

        var duplicateCode = await Assert.ThrowsAsync<ErpException>(async () =>
            await Send(Legal(code.ToLowerInvariant(), "Alt partener", NewFiscalCode(), properties: await Segment())));
        Assert.Equal("CORE_PARTNER_DUPLICATE_CODE", duplicateCode.Code);

        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(Legal(Code(), "Invalid", "RO12345679", supplier: true, customer: false)));
        Assert.Contains("fiscalCode", invalid.Errors.Keys);

        var noRole = await Assert.ThrowsAsync<ErpValidationException>(() => Send(Legal(Code(), "Fara rol", NewFiscalCode(), customer: false)));
        Assert.Contains("isCustomer", noRole.Errors.Keys);
    }

    [Fact]
    public async Task Empty_code_is_allocated_from_the_partner_series_of_the_current_company()
    {
        var year = (short)RomaniaTime.Today(TimeProvider.System).Year;
        await Send(new SaveNumberSeries(null, database.CompanyId, null, "Core.Partner", "PART", year, 1, 5, false, true, true, null));

        var first = await Send(Legal(null, "Furnizor Ambalaje SRL", NewFiscalCode(), customer: false, supplier: true));
        var second = await Send(Legal("  ", "Furnizor Doi SRL", NewFiscalCode(), customer: false, supplier: true));
        Assert.Equal($"PART-{year}-00001", (await Send(new GetPartner(first.Id))).Code);
        Assert.Equal($"PART-{year}-00002", (await Send(new GetPartner(second.Id))).Code);

        var installation = await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(Legal(null, "Fara firma", NewFiscalCode(), customer: false, supplier: true), companyId: 0));
        Assert.Contains("code", installation.Errors.Keys);
    }

    [Fact]
    public async Task Without_a_partner_series_the_first_partner_without_code_creates_the_default_series()
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        var companyId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'FARASERIE', N'Firma fara serie', N'14080700', 1, 0, N'J40/1/2015', N'Str. 1', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        var year = RomaniaTime.Today(TimeProvider.System).Year;

        var first = await Send(Legal(null, "Primul fara cod", NewFiscalCode(), customer: false, supplier: true), companyId);
        var second = await Send(Legal(null, "Al doilea fara cod", NewFiscalCode(), customer: false, supplier: true), companyId);

        // Codurile sunt unice in instalare, seriile pe firma: un numar luat deja (de alta firma cu seria „P” sau manual) se sare.
        var codes = new[] { (await Send(new GetPartner(first.Id), companyId)).Code, (await Send(new GetPartner(second.Id), companyId)).Code };
        Assert.All(codes, c => Assert.Matches($"^P-{year}-[0-9]{{6}}$", c));
        Assert.NotEqual(codes[0], codes[1]);
        var series = Assert.Single(await Send(new ListNumberSeries(companyId, (short)year), companyId));
        Assert.Equal(("Core.Partner", false, true, true), (series.DocumentTypeCode, series.IsFiscal, series.IsDefault, series.AutoRollover));
        var audit = await connection.ExecuteScalarAsync<string>(
            "SELECT Changes FROM core.AuditEntry WHERE EntityType = N'Core.Partner' AND EntityId = @Id;", new { first.Id });
        Assert.Contains("\"codeSeriesCreated\":true", audit, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_code_already_taken_is_skipped_when_allocating_from_the_series()
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        var year = RomaniaTime.Today(TimeProvider.System).Year;
        var companyId = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Company (Code, Name, FiscalCode, VatPayer, VatOnCollection, TradeRegisterNo, Address, City, CountyCode, CountryCode,
                DefaultPrecisionPolicyId, IncludeInConsolidation, IsActive, CreatedBy)
            SELECT N'COLIZIUNE', N'Firma coliziune', N'2816464', 1, 0, N'J40/2/2015', N'Str. 2', N'București', N'B', 'RO', Id, 1, 1, 1
            FROM core.PrecisionPolicy WHERE Code = N'STANDARD';
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """);
        // Primul numar al seriei noi a firmei e deja folosit (de alta firma sau introdus manual).
        if (!await connection.ExecuteScalarAsync<bool>("SELECT CAST(COUNT(*) AS bit) FROM core.Partner WHERE Code = @Code;", new { Code = $"P-{year}-000001" }))
        {
            await Send(Legal($"P-{year}-000001", "Cod luat", NewFiscalCode(), customer: false, supplier: true));
        }

        var saved = await Send(Legal(null, "Cod sărit", NewFiscalCode(), customer: false, supplier: true), companyId);
        Assert.NotEqual($"P-{year}-000001", (await Send(new GetPartner(saved.Id), companyId)).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.01-A13")]
    public async Task Personal_id_is_encrypted_kept_on_update_and_revealed_only_with_permission_and_audited()
    {
        var create = new SavePartner(null, Code(), "Popescu Maria", 4, null, false, true, null, false, false, false, null, "Str. Florilor 3",
            "Iași", "IS", "RO", null, "0722 123 456", null, null, true, null, ChangePersonalId: true, PersonalId: Cnp);
        var saved = await Send(create);

        await using var connection = new SqlConnection(database.ConnectionString);
        var stored = await connection.ExecuteScalarAsync<byte[]>("SELECT PersonalIdEncrypted FROM core.Partner WHERE Id = @Id;", new { saved.Id });
        Assert.NotNull(stored);
        Assert.Equal(-1, stored.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Cnp)));

        var detail = await Send(new GetPartner(saved.Id));
        Assert.True(detail.HasPersonalId);

        // Modificarea fara ChangePersonalId pastreaza CNP-ul.
        var updated = await Send(create with { Id = saved.Id, Name = "Popescu Maria Ioana", RowVersion = detail.RowVersion, PersonalId = null, ChangePersonalId = false });
        Assert.True((await Send(new GetPartner(updated.Id))).HasPersonalId);

        var forbidden = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new RevealPartnerPersonalId(saved.Id), without: CorePermissions.PartnerViewPersonalData));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);

        Assert.Equal(Cnp, (await Send(new RevealPartnerPersonalId(saved.Id))).PersonalId);

        var audit = (await connection.QueryAsync<(string Action, string? Changes)>(
            "SELECT Action, Changes FROM core.AuditEntry WHERE EntityType = N'Core.Partner' AND EntityId = @Id ORDER BY Id;", new { saved.Id })).ToList();
        Assert.Equal(["Core.Partner.Save", "Core.Partner.Save", "Core.Partner.ViewPersonalData"], audit.Select(a => a.Action));
        Assert.All(audit, a => Assert.DoesNotContain(Cnp, a.Changes ?? string.Empty, StringComparison.Ordinal));
        Assert.All(audit, a => Assert.DoesNotContain("Popescu", a.Changes ?? string.Empty, StringComparison.Ordinal));

        var invalidCnp = await Assert.ThrowsAsync<ErpValidationException>(() => Send(create with { Code = Code(), PersonalId = "1800101221145" }));
        Assert.Contains("personalId", invalidCnp.Errors.Keys);
    }

    [Fact]
    public async Task Stale_row_version_is_a_concurrency_conflict()
    {
        var saved = await Send(Legal(Code(), "Energo Serv SRL", NewFiscalCode(), properties: await Segment()));
        var detail = await Send(new GetPartner(saved.Id));
        var request = Legal(detail.Code, "Energo Serv SA", detail.FiscalCode!) with { Id = saved.Id, RowVersion = detail.RowVersion };
        await Send(request);

        var conflict = await Assert.ThrowsAsync<ErpException>(() => Send(request with { Name = "Altceva" }));
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, conflict.Code);
    }

    [Fact]
    public async Task Properties_are_validated_by_type_and_role_saved_and_filterable()
    {
        var segmentId = await PropertyId("SEGMENT");
        var missing = await Assert.ThrowsAsync<ErpValidationException>(() => Send(Legal(Code(), "Fara segment", NewFiscalCode(), properties: [])));
        Assert.Contains($"properties.{segmentId}", missing.Errors.Keys);

        // Segmentul obligatoriu se aplica doar clientilor: un furnizor se salveaza fara el.
        await Send(Legal(Code(), "Doar furnizor", NewFiscalCode(), customer: false, supplier: true, properties: []));

        var rating = await PropertyId("SUPPLIER_RATING");
        var badNumber = await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(Legal(Code(), "Rating gresit", NewFiscalCode(), customer: false, supplier: true, properties: [new(rating, ValueNumber: "patru")])));
        Assert.Contains($"properties.{rating}", badNumber.Errors.Keys);

        var lookups = await Lookups();
        var days = lookups.Properties.Single(p => p.Code == "DELIVERY_DAYS").Id;
        var dayOptions = lookups.Options.Where(o => o.PropertyDefinitionId == days).Take(2).Select(o => o.Id).ToList();
        var horeca = (await Segment("HORECA")).Single();
        var saved = await Send(Legal(Code(), "Mega Retail SA", NewFiscalCode(), customer: true, supplier: true, properties:
        [
            horeca, new(days, ValueOptionId: dayOptions[0]), new(days, ValueOptionId: dayOptions[1]),
            new(rating, ValueNumber: "4"), new(await PropertyId("ISO_9001_UNTIL"), ValueDate: new DateOnly(2027, 6, 30)),
            new(await PropertyId("APPROVED"), ValueBool: true),
        ]));

        var detail = await Send(new GetPartner(saved.Id));
        Assert.Equal(6, detail.Properties.Count);
        Assert.Contains(detail.Properties, p => p.PropertyDefinitionId == rating && p.ValueNumber == "4");

        var filtered = await Send(new SearchPartners(PropertyDefinitionId: segmentId, PropertyOptionId: horeca.ValueOptionId));
        Assert.Contains(filtered.Items, i => i.Id == saved.Id);
        Assert.All(filtered.Items, i => Assert.True(i.IsCustomer));

        // Properties = null lasa valorile neschimbate; o lista goala pentru un furnizor le sterge.
        await Send(Legal(detail.Code, detail.Name, detail.FiscalCode!, customer: true, supplier: true) with { Id = saved.Id, RowVersion = detail.RowVersion });
        Assert.Equal(6, (await Send(new GetPartner(saved.Id))).Properties.Count);
    }

    [Fact]
    public async Task Search_ignores_case_and_diacritics_and_filters_by_role_and_type()
    {
        var prefix = "Z" + Guid.NewGuid().ToString("N")[..6];
        var customer = await Send(Legal(Code(), prefix + " Brașov Construcții SRL", NewFiscalCode(), properties: await Segment()));
        var supplier = await Send(Legal(Code(), prefix + " Brașov Furnizor SRL", NewFiscalCode(), customer: false, supplier: true));

        var all = await Send(new SearchPartners(prefix.ToLowerInvariant() + " brasov"));
        Assert.Equal(2, all.Total);
        Assert.True(all.ActiveCount >= 2);

        var suppliers = await Send(new SearchPartners(prefix, Role: 2));
        Assert.Equal([supplier.Id], suppliers.Items.Select(i => i.Id));

        var detail = await Send(new GetPartner(customer.Id));
        var byCui = await Send(new SearchPartners("RO" + detail.FiscalCode));
        Assert.Equal([customer.Id], byCui.Items.Select(i => i.Id));

        var page = await Send(new SearchPartners(prefix, PageSize: 1, Page: 2));
        Assert.Single(page.Items);
        Assert.Equal(2, page.Total);
    }

    [Fact]
    public async Task Existing_partner_address_cannot_move_to_an_inactive_type_but_keeps_its_own()
    {
        var partner = await Send(Legal(Code(), "Adrese Inactive SRL", NewFiscalCode(), properties: await Segment()));
        var delivery = (await Send(new GetOrgLookups())).AddressTypes.Single(t => t.Code == "DELIVERY").Id;
        // Tipul se configureaza cu Core.Company.Manage (alt context de test): direct in tabel.
        await using var connection = new SqlConnection(database.ConnectionString);
        var typeId = await connection.ExecuteScalarAsync<int>(
            "INSERT INTO core.AddressType (Code, Name, SortOrder, IsActive) OUTPUT INSERTED.Id VALUES (@Code, N'Punct de ridicare', 50, 1);",
            new { Code = $"TIP_{Guid.NewGuid():N}"[..20].ToUpperInvariant() });
        var onType = await Send(new SavePartnerAddress(null, partner.Id, typeId, null, "Str. 1", "Cluj-Napoca", "CJ", "RO", null, null, null, false, true, null));
        var onDelivery = await Send(new SavePartnerAddress(null, partner.Id, delivery, null, "Str. 2", "Cluj-Napoca", "CJ", "RO", null, null, null, false, true, null));
        await connection.ExecuteAsync("UPDATE core.AddressType SET IsActive = 0 WHERE Id = @typeId;", new { typeId });

        // Adresa de pe tipul dezactivat se poate edita in continuare; alta adresa nu poate trece pe el.
        await Send(new SavePartnerAddress(onType.Id, partner.Id, typeId, null, "Str. 1A", "Cluj-Napoca", "CJ", "RO", null, null, null, false, true, onType.RowVersion));
        var moved = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SavePartnerAddress(onDelivery.Id, partner.Id, typeId, null, "Str. 2", "Cluj-Napoca", "CJ", "RO", null, null, null, false, true, onDelivery.RowVersion)));
        Assert.Equal("CORE_INVALID_REFERENCE", moved.Code);
    }

    [Fact]
    public async Task Addresses_bank_accounts_and_contacts_keep_one_default_and_appear_in_history()
    {
        var partner = await Send(Legal(Code(), "Transport Rapid SRL", NewFiscalCode(), properties: await Segment()));
        var types = (await Send(new GetOrgLookups())).AddressTypes;
        var delivery = types.Single(t => t.Code == "DELIVERY").Id;

        var first = await Send(new SavePartnerAddress(null, partner.Id, delivery, "Depozit", "Str. 1", "Cluj-Napoca", "CJ", "RO", null, null, null, true, true, null));
        await Send(new SavePartnerAddress(null, partner.Id, delivery, "Depozit 2", "Str. 2", "Cluj-Napoca", "CJ", "RO", null, null, null, true, true, null));
        var noCounty = await Assert.ThrowsAsync<ErpValidationException>(() =>
            Send(new SavePartnerAddress(null, partner.Id, delivery, null, "Str. 3", "Cluj", null, "RO", null, null, null, false, true, null)));
        Assert.Contains("countyCode", noCounty.Errors.Keys);

        await Send(new SavePartnerBankAccount(null, partner.Id, "RO49 AAAA 1B31 0075 9384 0000", "Banca", "RON", true, true, null));
        var duplicateIban = await Assert.ThrowsAsync<ErpException>(() =>
            Send(new SavePartnerBankAccount(null, partner.Id, "RO49AAAA1B31007593840000", "Banca", "RON", false, true, null)));
        Assert.Equal("CORE_BANK_ACCOUNT_DUPLICATE_IBAN", duplicateIban.Code);

        await Send(new SavePartnerContact(null, partner.Id, "Ion Ionescu", "Achiziții", null, "ion@example.com", null, true, null));

        var detail = await Send(new GetPartner(partner.Id));
        Assert.Equal(1, detail.Addresses.Count(a => a.IsDefault));
        Assert.False(detail.Addresses.Single(a => a.Id == first.Id).IsDefault);
        Assert.Equal("RO49AAAA1B31007593840000", Assert.Single(detail.BankAccounts).Iban);
        Assert.Single(detail.Contacts);

        var history = await Send(new GetPartnerHistory(partner.Id));
        Assert.Equal(["Core.PartnerContact", "Core.PartnerBankAccount", "Core.PartnerAddress", "Core.PartnerAddress", "Core.Partner"],
            history.Select(h => h.EntityType));
        Assert.All(history, h => Assert.DoesNotContain("ion@example.com", h.Changes ?? string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Partner_groups_have_unique_codes_and_are_used_by_partners()
    {
        var code = "G" + Guid.NewGuid().ToString("N")[..6];
        var group = await Send(new SavePartnerGroup(null, code, "Distribuitori", 10, true, null));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(new SavePartnerGroup(null, code.ToLowerInvariant(), "Alta", 20, true, null)));
        Assert.Equal("CORE_DUPLICATE_CODE", duplicate.Code);

        var partner = await Send(Legal(Code(), "Office Line SRL", NewFiscalCode(), properties: await Segment()) with { PartnerGroupId = group.Id });
        Assert.Equal(group.Id, (await Send(new GetPartner(partner.Id))).PartnerGroupId);

        var lookups = await Lookups();
        var saved = lookups.Groups.Single(g => g.Id == group.Id);
        var inUse = await Assert.ThrowsAsync<ErpException>(() => Send(new SavePartnerGroup(group.Id, code, "Distribuitori", 10, false, saved.RowVersion)));
        Assert.Equal("CORE_ENTITY_IN_USE", inUse.Code);
    }

    [Fact]
    public async Task Anaf_address_is_an_installation_setting_with_the_v9_default_and_optimistic_concurrency()
    {
        var current = await Send(new GetInstallationSettings());
        Assert.Equal(SettingKeys.DefaultAnafVatRegistryUrl, current.AnafVatRegistryUrl);
        Assert.NotNull(current.RowVersion); // livrata de seed-ul 04_Settings

        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new SaveInstallationSettings("http://webservicesp.anaf.ro/tva", current.RowVersion)));
        Assert.Contains("anafVatRegistryUrl", invalid.Errors.Keys);

        var saved = await Send(new SaveInstallationSettings(" https://webservicesp.anaf.ro/api/PlatitorTvaRest/v10/tva ", current.RowVersion));
        Assert.Equal("https://webservicesp.anaf.ro/api/PlatitorTvaRest/v10/tva", (await Send(new GetInstallationSettings())).AnafVatRegistryUrl);

        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveInstallationSettings(SettingKeys.DefaultAnafVatRegistryUrl, current.RowVersion)));
        Assert.Equal(CoreErrorCodes.ConcurrencyConflict, stale.Code);

        await Send(new SaveInstallationSettings(SettingKeys.DefaultAnafVatRegistryUrl, saved.RowVersion));
        var forbidden = await Assert.ThrowsAsync<ErpException>(() => Send(new GetInstallationSettings(), without: CorePermissions.SettingsManage));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);
    }

    [Fact]
    [Trait("Criteriu", "02.01-N1.10")]
    public async Task Anaf_lookup_checks_the_cui_reports_unknown_cuis_and_the_check_time_is_saved_with_the_partner()
    {
        var invalid = await Assert.ThrowsAsync<ErpValidationException>(() => Send(new LookupAnafCompany("RO12345679")));
        Assert.Contains("fiscalCode", invalid.Errors.Keys);

        var unknown = await Assert.ThrowsAsync<ErpException>(() => Send(new LookupAnafCompany(NewFiscalCode())));
        Assert.Equal((ErpErrorKind.NotFound, AnafErrorCodes.NotFound), (unknown.Kind, unknown.Code));

        var cui = NewFiscalCode();
        var checkedAt = new DateTime(2026, 11, 20, 8, 30, 0, DateTimeKind.Utc);
        anaf.Companies[cui] = new AnafCompanyDto(cui, "Agro Nord Distribuție SRL", "J33/567/2012", true, true, false, false, true, null,
            "Str. Gării nr. 21", "Mun. Suceava", "SV", "720004", null, checkedAt);
        var company = await Send(new LookupAnafCompany("RO " + cui));
        Assert.Equal(cui, company.FiscalCode);
        // N1.10: localitatea ANAF unica in judet vine legata de SIRUTA, cu numele oficial; cea ambigua ramane de ales in formular.
        Assert.Equal("Suceava", company.City);
        Assert.NotNull(company.CitySirutaCode);
        var other = NewFiscalCode();
        anaf.Companies[other] = anaf.Companies[cui] with { FiscalCode = other, City = "Avrămești", CountyCode = "AB" };
        var ambiguous = await Send(new LookupAnafCompany(other));
        Assert.Equal(("Avrămești", (int?)null), (ambiguous.City, ambiguous.CitySirutaCode));

        var saved = await Send(Legal(Code(), company.Name, company.FiscalCode, properties: await Segment()) with
        {
            VatPayer = company.VatPayer, VatOnCollection = company.VatOnCollection, AnafCheckedAt = company.CheckedAt,
        });
        var detail = await Send(new GetPartner(saved.Id));
        Assert.Equal(checkedAt, detail.AnafCheckedAt);

        // O salvare fara date ANAF pastreaza data verificarii; una din viitor e adusa la momentul salvarii.
        var kept = await Send(Legal(detail.Code, detail.Name, cui) with { Id = saved.Id, RowVersion = detail.RowVersion, VatPayer = true, VatOnCollection = true });
        var reloaded = await Send(new GetPartner(kept.Id));
        Assert.Equal(checkedAt, reloaded.AnafCheckedAt);
        await Send(Legal(detail.Code, detail.Name, cui) with { Id = saved.Id, RowVersion = reloaded.RowVersion, VatPayer = true, AnafCheckedAt = DateTime.UtcNow.AddDays(3) });
        Assert.True((await Send(new GetPartner(saved.Id))).AnafCheckedAt <= DateTime.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task Property_definitions_keep_code_and_used_type_and_their_options_feed_the_partner_card()
    {
        var code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var definition = new SavePropertyDefinition(null, PropertyEntityTypes.Partner, code, "Regiune", 5, 3, "Comercial", 70, false, true, null, true,
            [new(null, "nord", "Nord", 10, true), new(null, "SUD", "Sud", 20, true)], null);
        var saved = await Send(definition);

        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(definition with { Options = [new(null, "X", "X", 1, true)] }));
        Assert.Equal("CORE_DUPLICATE_CODE", duplicate.Code);
        var noOptions = await Assert.ThrowsAsync<ErpValidationException>(() => Send(definition with { Code = code + "X", Options = [] }));
        Assert.Contains("options", noOptions.Errors.Keys);

        var listed = (await Send(new ListPropertyDefinitions(PropertyEntityTypes.Partner))).Single(d => d.Id == saved.Id);
        Assert.Equal(["NORD", "SUD"], listed.Options.Select(o => o.Code));
        var north = listed.Options[0];

        // Folosita pe un partener: tipul nu se mai schimba; codul nu se schimba niciodata.
        await Send(Legal(Code(), "Cu regiune", NewFiscalCode(), customer: false, supplier: true, properties: [new(saved.Id, ValueOptionId: north.Id)]));
        var used = (await Send(new ListPropertyDefinitions(PropertyEntityTypes.Partner))).Single(d => d.Id == saved.Id);
        Assert.Equal(1, used.UsageCount);
        var typeChange = await Assert.ThrowsAsync<ErpException>(() => Send(definition with
        {
            Id = saved.Id, DataType = 1, IsFilterable = false, Options = [], RowVersion = used.RowVersion,
        }));
        Assert.Equal("CORE_ENTITY_IN_USE", typeChange.Code);
        var codeChange = await Assert.ThrowsAsync<ErpException>(() => Send(definition with { Id = saved.Id, Code = code + "Y", RowVersion = used.RowVersion }));
        Assert.Equal("CORE_INVALID_REFERENCE", codeChange.Code);

        // Nici codul unei optiuni existente nu se schimba.
        var optionCode = await Assert.ThrowsAsync<ErpException>(() => Send(definition with
        {
            Id = saved.Id, RowVersion = used.RowVersion,
            Options = [new(north.Id, "NORDVEST", north.Label, north.SortOrder, true), new(used.Options[1].Id, "SUD", "Sud", 20, true)],
        }));
        Assert.Equal("CORE_INVALID_REFERENCE", optionCode.Code);

        // O optiune dezactivata si una noua; definitia dezactivata dispare din fisa partenerului.
        var updated = await Send(definition with
        {
            Id = saved.Id, Name = "Regiune comercială", RowVersion = used.RowVersion,
            Options = [new(north.Id, north.Code, north.Label, north.SortOrder, false), new(used.Options[1].Id, "SUD", "Sud", 20, true), new(null, "EST", "Est", 30, true)],
        });
        var after = (await Send(new ListPropertyDefinitions(PropertyEntityTypes.Partner))).Single(d => d.Id == saved.Id);
        Assert.Equal(("Regiune comercială", 3, 2), (after.Name, after.Options.Count, after.Options.Count(o => o.IsActive)));
        Assert.Contains((await Lookups()).Properties, p => p.Id == saved.Id);

        await Send(definition with { Id = saved.Id, IsActive = false, RowVersion = updated.RowVersion, Options = [.. after.Options.Select(o => new PropertyOptionInput(o.Id, o.Code, o.Label, o.SortOrder, o.IsActive))] });
        Assert.DoesNotContain((await Lookups()).Properties, p => p.Id == saved.Id);
    }

    private sealed class FakeAnaf : IAnafVatRegistry
    {
        public Dictionary<string, AnafCompanyDto> Companies { get; } = [];

        public Task<AnafCompanyDto?> LookupAsync(string fiscalCode, DateOnly date, CancellationToken ct) =>
            Task.FromResult(Companies.GetValueOrDefault(fiscalCode));

        public Task<IReadOnlyDictionary<string, AnafCompanyDto>> LookupManyAsync(IReadOnlyCollection<string> fiscalCodes, DateOnly date, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, AnafCompanyDto>>(fiscalCodes.Where(Companies.ContainsKey).ToDictionary(c => c, c => Companies[c]));
    }
}
