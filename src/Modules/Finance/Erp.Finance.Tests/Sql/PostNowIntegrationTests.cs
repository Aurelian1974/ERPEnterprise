using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;
using Erp.Finance.Domain.Accounting;
using Erp.Finance.Infrastructure.Events;
using Microsoft.Data.SqlClient;

namespace Erp.Finance.Tests.Sql;

/// <summary>
/// „Contează acum” (02.02, C2 4.1): documentele validate pe care Worker-ul nu le-a preluat se conteaza pe loc, o singura data; Worker-ul le
/// sare apoi (core.InboxProcessed pe consumatorul contabil), iar inchiderea lunii nu le mai considera in tranzit.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostNowIntegrationTests : FinanceTestBase, IClassFixture<FinanceDatabase>
{
    private static readonly DateOnly Day = new(2026, 11, 13);

    public PostNowIntegrationTests(FinanceDatabase database) : base(database) =>
        Permissions.UnionWith([FinancePermissions.JournalEntryView, FinancePermissions.PostingRetry]);

    [Fact]
    public async Task Post_now_writes_the_waiting_entries_once_and_the_worker_skips_them()
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        var center = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.DimensionValue (CompanyId, DimensionType, Code, Name, IsActive, CreatedBy) VALUES (@Company, 'COST_CENTER', @Code, N'Vânzări', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Company = Database.CompanyId, Code = Unique("VZ") });
        await connection.ExecuteAsync("INSERT INTO fin.CompanySetting (CompanyId, Code, Value, ModifiedBy) VALUES (@Company, @Code, @Value, 1);",
            new { Company = Database.CompanyId, Code = PostingService.DefaultCostCenterSetting, Value = center.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        var partner = await connection.ExecuteScalarAsync<int>("""
            INSERT INTO core.Partner (Code, Name, PartnerType, FiscalCode, IsCustomer, IsSupplier, VatPayer, Address, City, CountyCode, CountryCode, IsActive, CreatedBy)
            VALUES (@Code, N'Ergofila SRL', 1, N'12345678', 1, 0, 1, N'Str. Mare 1', N'Cluj-Napoca', N'CJ', 'RO', 1, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { Code = Unique("EG-") });

        // Doua documente validate, cu evenimentele inca in outbox: o factura care se conteaza si o chitanta din casa fara cont (in coada).
        var sale = new FacturaEmisa(900_101, partner, "FV 1", Day, Day, "RON", 1m, 119m, 119m, 19m, 19m, false, false, null, false,
            [new InvoiceDueDate(Day.AddDays(30), 119m)], null, null, EInvoiceStatus.Accepted, null) { CompanyId = Database.CompanyId };
        var receipt = new IncasareInregistrata(987_001, TreasuryAccountKind.Cash, "Finance.Receipt", 1, "CH 1", Day, partner, null, "RON", 1m, 100m, 100m,
            [new TreasuryMovementLine(1, "INC-DIVERSE", 100m, 100m, null, null)]) { CompanyId = Database.CompanyId };
        foreach (var evt in new IntegrationEvent[] { sale, receipt })
        {
            await connection.ExecuteAsync("""
                INSERT INTO core.Outbox (EventId, EventType, EventVersion, CompanyId, CorrelationId, Payload, OccurredAt)
                VALUES (@EventId, @EventType, 1, @Company, NEWID(), @Payload, SYSUTCDATETIME());
                """, new { evt.EventId, EventType = evt.GetType().FullName, Company = Database.CompanyId,
                Payload = JsonSerializer.Serialize(evt, evt.GetType(), new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        }

        Assert.Equal(2, (await Send(new GetPostingInTransit())).Count);

        var result = await Send(new PostInTransitNow());
        Assert.Equal(new PostNowDto(1, 1, 0), result);
        Assert.Equal(1, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM fin.JournalEntry WHERE SourceEventId = @Id", new { Id = sale.EventId }));
        // Autorul notei e cel care a apasat butonul, nu utilizatorul „system” (NET-23).
        Assert.NotEqual(SystemUser.Id, Database.AdminId);
        Assert.Equal(Database.AdminId, await connection.ExecuteScalarAsync<int>("SELECT CreatedBy FROM fin.JournalEntry WHERE SourceEventId = @Id", new { Id = sale.EventId }));
        Assert.Equal((byte)PostingFailureReason.AccountNotFound,
            await connection.ExecuteScalarAsync<byte>("SELECT Reason FROM fin.PostingQueue WHERE EventId = @Id", new { Id = receipt.EventId }));
        Assert.Equal(0, (await Send(new GetPostingInTransit())).Count);

        // A doua apasare nu mai gaseste nimic; Worker-ul gaseste evenimentele deja tratate de consumatorul contabil si nu le conteaza din nou.
        Assert.Equal(new PostNowDto(0, 0, 0), await Send(new PostInTransitNow()));
        foreach (var id in new[] { sale.EventId, receipt.EventId })
        {
            Assert.False(await connection.ExecuteScalarAsync<bool>("core.usp_InboxProcessed_Claim", new { EventId = id, Consumer = PostEvents.ConsumerName },
                commandType: System.Data.CommandType.StoredProcedure));
        }

        // Inchiderea lunii nu le mai vede in tranzit (nota scrisa, respectiv randul din coada, au pasii lor).
        Assert.Empty(await connection.QueryAsync<string>("fin.usp_PeriodClose_Check",
            new { CompanyId = Database.CompanyId, Code = "EVENTS_IN_TRANSIT", Start = new DateTime(2026, 11, 1), End = new DateTime(2026, 11, 30) },
            commandType: System.Data.CommandType.StoredProcedure));
    }
}
