using System.Text.Json;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Infrastructure.Events;
using Erp.Testing.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.FixedAssets.Tests.Sql;

/// <summary>
/// Bunurile tertilor (02.15 M6 3.6, 10; pasul M6.7): inregistrarea da nota „8031” (chirie) sau „8033” (custodie) debit in partida simpla, restituirea
/// credit, anularea suma cu semn opus; o inregistrare inchisa nu se mai modifica (65764); raportul expirarilor are numai contractele active care expira.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ThirdPartyAssetIntegrationTests(FixedAssetsDatabase database) : FixedAssetsTestBase(database), IClassFixture<FixedAssetsDatabase>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Received = new(2026, 12, 1);

    private Task<int> Owner() => Query<int>("""
        INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
        VALUES (@Code, N'Leasing Utilaje SRL', 1, @Fiscal, 0, 1, 1, N'Str. Exemplu 7', N'Brașov', N'BV', 'RO', 1, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), Fiscal = Random.Shared.Next(1000000, 9999999).ToString() });

    private Task<int> Location() => Query<int>("""
        IF NOT EXISTS (SELECT 1 FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BT-HALA')
            INSERT INTO core.Location (CompanyId, Code, Name, LocationType, CreatedBy) VALUES (@CompanyId, N'BT-HALA', N'Hala producție', 1, 1);
        SELECT Id FROM core.Location WHERE CompanyId = @CompanyId AND Code = N'BT-HALA';
        """, new { Database.CompanyId });

    private async Task<IReadOnlyList<(string Account, decimal Debit, decimal Credit)>> Posted(long id)
    {
        var payloads = await QueryList<string>("""
            SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%.BunTertMiscat' AND Payload LIKE @Id ORDER BY Id
            """, new { Id = $"%\"thirdPartyAssetId\":{id},%" });
        Assert.NotEmpty(payloads);
        foreach (var payload in payloads)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<PostFixedAssetEvents>(sp)
                .HandleAsync(JsonSerializer.Deserialize<BunTertMiscat>(payload, Json)!, Ct));
        }

        Assert.Empty(await QueryList<string>("""
            SELECT CONCAT(Reason, N': ', Details) FROM fin.PostingQueue WHERE SourceDocumentType = N'FixedAssets.ThirdPartyAsset' AND SourceDocumentId = @Id
            """, new { Id = id }));
        return await QueryList<(string, decimal, decimal)>("""
            SELECT g.Code, SUM(l.DebitRon), SUM(l.CreditRon)
            FROM fin.JournalLine AS l
            JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
            JOIN fin.GlAccount AS g ON g.Id = l.AccountId
            WHERE e.SourceDocumentType = N'FixedAssets.ThirdPartyAsset' AND e.SourceDocumentId = @Id
            GROUP BY g.Code ORDER BY g.Code
            """, new { Id = id });
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    public async Task Merging_partners_moves_the_owner_of_the_assets_still_held()
    {
        Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.ThirdPartyManage]);
        var kept = await Owner();
        var merged = await Owner();
        var hall = await Location();
        var held = await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Custody, null, "Rafturi distribuitor", merged, null, null, null, 1_200m, hall, null,
            Received, null, null));

        for (var i = 0; i < 2; i++)
        {
            await InTransaction(sp => ActivatorUtilities.CreateInstance<MergePartnerFixedAssets>(sp)
                .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));
        }

        Assert.Equal(kept, await Query<int>("SELECT OwnerPartnerId FROM fa.ThirdPartyAsset WHERE Id = @Id", new { held.Id }));
    }

    /// <summary>R151 (SQL-16c): unificarea cauta prin filtrul pe firme, deci randurile celorlalte firme trec si ele.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    [Trait("Criteriu", "R151")]
    public async Task Merging_partners_moves_the_assets_held_in_every_company_and_leaves_the_returned_ones()
    {
        var (kept, merged) = (await Owner(), await Owner());
        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            await Execute("""
                INSERT INTO fa.ThirdPartyAsset (CompanyId, Kind, Name, OwnerPartnerId, DeclaredValue, LocationId, ReceivedOn, ReturnedOn, Status, CreatedBy)
                VALUES (@Company, 2, N'In evidenta', @Partner, 100, @Location, @Day, NULL, 1, 1), (@Company, 2, N'Restituit', @Partner, 100, @Location, @Day, @Day, 2, 1);
                """, new { Company = company, Partner = merged, Location = await CompanyRows.LocationAsync(Database.ConnectionString, company), Day = Received });
        }

        await InTransaction(sp => ActivatorUtilities.CreateInstance<MergePartnerFixedAssets>(sp)
            .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));

        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            Assert.Equal([(kept, (byte)1), (merged, (byte)2)], await QueryList<(int, byte)>(
                "SELECT OwnerPartnerId, Status FROM fa.ThirdPartyAsset WHERE CompanyId = @company AND OwnerPartnerId IN (@kept, @merged) ORDER BY Status",
                new { company, kept, merged }));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-3.6")]
    public async Task Rented_and_custody_assets_post_8031_and_8033_and_closed_records_are_read_only()
    {
        Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.ThirdPartyManage]);
        var owner = await Owner();
        var hall = await Location();
        var today = RomaniaTime.Today(TimeProvider.System);

        // Chirie: nota „8031” debit 48.000; restituirea credit 48.000.
        var press = await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Rented, "BT-001", "Presă hidraulică", owner, "CT-12/2026", Received,
            today.AddDays(20), 48_000m, hall, null, Received, null, null));
        Assert.Equal([("8031", 48_000m, 0m)], await Posted(press.Id));

        // Custodie: „8033” debit 3.500; anularea inregistrarii gresite o readuce la zero.
        var pallets = await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Custody, null, "Paleți client", owner, null, null, today.AddDays(400),
            3_500m, hall, null, Received, null, null));
        Assert.Equal([("8033", 3_500m, 0m)], await Posted(pallets.Id));

        // Raportul expirarilor: in 30 de zile numai presa; filtrul pe proprietar le are pe amandoua.
        var expiring = await Send(new GetThirdPartyAssets(ExpiringDays: 30));
        Assert.Contains(expiring, a => a.Id == press.Id && a.OffBalanceAccountCode == "8031");
        Assert.DoesNotContain(expiring, a => a.Id == pallets.Id);
        Assert.Equal(new[] { press.Id, pallets.Id }.Order(), (await Send(new GetThirdPartyAssets(OwnerPartnerId: owner))).Select(a => a.Id).Order());

        // Modificarea fara miscare nu da nota noua; apoi restituirea presei.
        var edited = await Send(new SaveThirdPartyAsset(press.Id, ThirdPartyKinds.Rented, "BT-001", "Presă hidraulică 200 t", owner, "CT-12/2026", Received,
            today.AddDays(20), 48_000m, hall, null, Received, "Contract prelungit", press.RowVersion));
        var returned = await Send(new CloseThirdPartyAsset(press.Id, false, new DateOnly(2026, 12, 10), edited.RowVersion));
        Assert.Equal([("8031", 48_000m, 48_000m)], await Posted(press.Id));
        var cancelled = await Send(new CloseThirdPartyAsset(pallets.Id, true, null, pallets.RowVersion));
        var net = await Posted(pallets.Id);
        Assert.Equal("8033", Assert.Single(net).Account);
        Assert.Equal(0m, net.Sum(r => r.Debit - r.Credit));

        // Inregistrarile inchise nu se mai modifica (65764) si ies din raportul expirarilor.
        Assert.Equal("FA_THIRD_PARTY_STATUS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new CloseThirdPartyAsset(press.Id, true, null, returned.RowVersion)))).Code);
        Assert.Equal("FA_THIRD_PARTY_STATUS", (await Assert.ThrowsAnyAsync<ErpException>(() =>
            Send(new SaveThirdPartyAsset(pallets.Id, ThirdPartyKinds.Custody, null, "Paleți", owner, null, null, null, 3_500m, hall, null, Received, null,
                cancelled.RowVersion)))).Code);
        Assert.DoesNotContain(await Send(new GetThirdPartyAssets(ExpiringDays: 30)), a => a.Id == press.Id);
        var closed = await Send(new GetThirdPartyAssets(OwnerPartnerId: owner));
        Assert.Equal((byte)2, closed.Single(a => a.Id == press.Id).Status);
        Assert.Equal(new DateOnly(2026, 12, 10), closed.Single(a => a.Id == press.Id).ReturnedOn);
        Assert.Equal((byte)9, closed.Single(a => a.Id == pallets.Id).Status);

        // Exportul din m6-05 (plan 5.1, sesiunea 6 E6) ia aceleasi filtre ca lista: proprietarul, toate starile, in CSV.
        Permissions.Add(FixedAssetsPermissions.AssetView);
        var csv = System.Text.Encoding.UTF8.GetString((await Send(new ExportFixedAssetReport(RegisterReportCodes.ThirdParty, Format: ReportFormat.Csv,
            PartnerId: owner))).Content);
        Assert.Contains("Presă hidraulică 200 t", csv, StringComparison.Ordinal);
        Assert.Contains("restituit", csv, StringComparison.Ordinal);
        Assert.Contains("anulat", csv, StringComparison.Ordinal);

        // Plan 5.1 (E10): fisa locatiei arata primirea si restituirea presei din perioada; inregistrarea anulata nu apare.
        var sheet = await Send(new GetInUseSheet(null, hall, new DateOnly(2026, 12, 31), Received, IncludeThirdParty: true));
        var moves = sheet.ThirdPartyMovements!.Where(m => m.Id == press.Id).Select(m => (m.Date, m.Received)).ToList();
        Assert.Equal([(Received, true), (new DateOnly(2026, 12, 10), false)], moves);
        Assert.DoesNotContain(sheet.ThirdPartyMovements!, m => m.Id == pallets.Id);
    }
    [Fact]
    [Trait("Criteriu", "02.15-M6-3.6")]
    public async Task The_inventory_number_comes_from_the_in_use_series_and_a_typed_series_number_moves_the_series_on()
    {
        // Plan 5.1: numarul din seria implicita a obiectelor de inventar, nu doar text liber; un numar scris in forma seriei o avanseaza.
        Permissions.UnionWith([FixedAssetsPermissions.InUseView, FixedAssetsPermissions.ThirdPartyManage]);
        var owner = await Owner();
        var hall = await Location();
        var (prefix, next, padding) = await Query<(string, long, byte)>("""
            SELECT Prefix, NextNumber, Padding FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND Kind = 2 AND IsDefault = 1 AND IsActive = 1
            """, new { Database.CompanyId });
        string Format(long value) => $"{prefix} {value.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(padding, '0')}";

        var allocated = await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Custody, null, "Frigider distribuitor", owner, null, null, null, 0m, hall,
            null, Received, null, null, AllocateNumber: true));
        Assert.Equal(Format(next), (await Send(new GetThirdPartyAssets())).Single(a => a.Id == allocated.Id).InventoryNumber);

        await Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Custody, Format(next + 5), "Automat de cafea", owner, null, null, null, 0m, hall, null,
            Received, null, null));
        Assert.Equal(next + 6, await Query<long>(
            "SELECT NextNumber FROM fa.InventoryNumberSeries WHERE CompanyId = @CompanyId AND Kind = 2 AND IsDefault = 1", new { Database.CompanyId }));

        Assert.Equal("FA_INUSE_INVALID", (await Assert.ThrowsAnyAsync<ErpException>(() => Send(new SaveThirdPartyAsset(null, ThirdPartyKinds.Custody,
            Format(next).ToLowerInvariant(), "Dublură", owner, null, null, null, 0m, hall, null, Received, null, null)))).Code);
    }
}
