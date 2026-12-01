using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Reservations;
using Erp.Inventory.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Erp.Inventory.Infrastructure.Movements.StockMovementStore;

namespace Erp.Inventory.Infrastructure.Reservations;

/// <summary>Disponibilul proiectat si publicarea disponibilului (inv.usp_Availability_Projected, inv.usp_AvailabilityPublish_Scan, NET-06).</summary>
public sealed class AvailabilityStore(IDbSession session) : IAvailabilityStore
{
    private static readonly InventorySqlErrors Errors = new();

    public async Task<ProjectedCalculation> ProjectedAsync(int companyId, int warehouseId, int? depotId, int itemVariantId, DateOnly from, int days,
        IReadOnlyList<ProjectedFlow> external, CancellationToken ct)
    {
        var table = Table(("RowNo", typeof(int)), ("FlowDate", typeof(DateTime)), ("Incoming", typeof(decimal)), ("Outgoing", typeof(decimal)), ("Kind", typeof(byte)),
            ("Reference", typeof(string)), ("IsFlagged", typeof(bool)));
        var row = 0;
        foreach (var f in external)
        {
            table.Rows.Add(++row, f.Date.ToDateTime(TimeOnly.MinValue), f.Incoming, f.Outgoing, (byte)f.Kind,
                f.Reference is { Length: > 100 } r ? r[..100] : (object?)f.Reference ?? DBNull.Value, f.IsFlagged);
        }

        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("inv.usp_Availability_Projected", new
        {
            CompanyId = companyId, WarehouseId = warehouseId, DepotId = depotId, ItemVariantId = itemVariantId, From = from.ToDateTime(TimeOnly.MinValue),
            Days = days, External = table.AsTableValuedParameter("inv.tt_ProjectedFlow"),
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var dayRows = (await grid.ReadAsync<(DateTime Day, decimal Incoming, decimal Outgoing, decimal Projected)>().ConfigureAwait(false))
            .Select(d => new ProjectedAvailabilityDto(DateOnly.FromDateTime(d.Day), d.Incoming, d.Outgoing, d.Projected)).ToList();
        var flows = (await grid.ReadAsync<(DateTime FlowDate, byte Kind, string? Reference, decimal Incoming, decimal Outgoing, bool IsFlagged)>().ConfigureAwait(false))
            .Select(f => new ProjectedFlow(DateOnly.FromDateTime(f.FlowDate), f.Incoming, f.Outgoing, (ProjectedFlowKind)f.Kind, f.Reference, f.IsFlagged)).ToList();
        var available = await grid.ReadSingleAsync<decimal>().ConfigureAwait(false);
        return new ProjectedCalculation(available, dayRows, flows);
    }

    public async Task<IReadOnlyList<(int ItemVariantId, int WarehouseId, decimal Available)>> PublishScanAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(int ItemVariantId, int WarehouseId, decimal Available)>(new CommandDefinition("inv.usp_AvailabilityPublish_Scan",
            new { CompanyId = companyId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)).ToList();

    public async Task<InventorySaved> SetPublishesAvailabilityAsync(int companyId, int warehouseId, bool publishes, byte[] rowVersion, int userId,
        CancellationToken ct)
    {
        try
        {
            return await session.Connection.QuerySingleAsync<InventorySaved>(new CommandDefinition("inv.usp_Warehouse_SetPublishesAvailability", new
            {
                CompanyId = companyId, Id = warehouseId, PublishesAvailability = publishes, RowVersion = rowVersion, UserId = userId,
            }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        }
        catch (SqlException e) when (Errors.Errors.TryGetValue(e.Number, out var error))
        {
            throw new ErpException(error.Kind, error.Code, e.Message, e);
        }
    }
}

/// <summary>
/// Jobul de publicare a disponibilului (02.05, S5 5.1; la 5 minute): pentru fiecare firma initializata in Stocuri, comanda
/// PublishAvailabilityChanges in contextul de sistem, in tranzactia proprie.
/// </summary>
public sealed class AvailabilityPublishJob(IServiceScopeFactory scopes, ILogger<AvailabilityPublishJob> log)
{
    public const string JobId = "inv-availability-publish";

    public const string Schedule = "*/5 * * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition("""
                SELECT DISTINCT s.CompanyId FROM inv.StockSettings AS s
                WHERE EXISTS (SELECT 1 FROM inv.Warehouse AS w WHERE w.CompanyId = s.CompanyId AND w.PublishesAvailability = 1)
                   OR EXISTS (SELECT 1 FROM inv.PublishedAvailability AS p JOIN inv.Warehouse AS w ON w.Id = p.WarehouseId WHERE w.CompanyId = s.CompanyId AND p.Available <> 0)
                """, transaction: session.Transaction, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var published = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            published += await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new PublishAvailabilityChanges(), ct).ConfigureAwait(false);
        }

        if (published > 0)
        {
            log.LogInformation("Disponibilul public: {Count} SKU-uri schimbate.", published);
        }

        return published;
    }
}
