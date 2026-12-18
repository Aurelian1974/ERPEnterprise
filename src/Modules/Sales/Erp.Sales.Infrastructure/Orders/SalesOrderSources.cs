using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Inventory.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Orders;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Sales.Infrastructure.Orders;

/// <summary>
/// Oferta si comanda ca documente sursa pentru legaturi (02.03, V3 4.4; Nucleu 3.6.2): comanda consuma oferta (grupul ORDER), iar dispozitiile, avizele si
/// facturile din V4–V5 consuma comanda. Masura este cantitatea de baza a liniei; liniile se citesc doar din firma ceruta (sales.usp_SalesDocument_Source).
/// </summary>
public abstract class SalesLinkSource(IDbSession session, byte documentType) : ILinkableDocumentSource
{
    public string Module => SalesDocumentTypes.Module;

    public abstract string DocumentType { get; }

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(Command(new
        {
            CompanyId = query.CompanyId, DocumentType = documentType, Mode = (byte)1, Statuses = JsonSerializer.Serialize(query.Statuses), query.PartnerId,
            query.WarehouseId, query.CurrencyCode,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number, DateOnly.FromDateTime(r.DocDate), r.Status, r.PartnerId, r.PartnerName,
            r.CurrencyCode.Trim()))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(Command(new
        {
            CompanyId = companyId, DocumentType = documentType, Mode = (byte)2, Ids = JsonSerializer.Serialize(documentIds),
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit))];
    }

    /// <summary>Cate documente au fost create cu o tranzactie: o tranzactie folosita nu-si schimba comportamentul (Nucleu 3.6.1, 50047).</summary>
    public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command(new
        {
            CompanyId = 0, DocumentType = documentType, Mode = (byte)3, Ids = transactionTypeId.ToString(CultureInfo.InvariantCulture),
        }, ct));

    private CommandDefinition Command(object parameters, CancellationToken ct) =>
        new("sales.usp_SalesDocument_Source", parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record FindRow(long DocumentId, string Number, DateTime DocDate, byte Status, int PartnerId, string PartnerName, string CurrencyCode);

    private sealed record LineRow(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

public sealed class QuoteLinkSource(IDbSession session) : SalesLinkSource(session, 1), ITransactionUsageProbe
{
    public override string DocumentType => SalesDocumentTypes.Quote;
}

public sealed class SalesOrderLinkSource(IDbSession session) : SalesLinkSource(session, 2), ITransactionUsageProbe
{
    public override string DocumentType => SalesDocumentTypes.Order;
}

/// <summary>
/// Cererea deschisa a comenzilor confirmate pentru celelalte module (V3 6; SQL-16): ISalesOrderDemand (Stocuri, MRP), ISalesOrderQueries (dispozitiile V4)
/// si fluxurile de iesire ale disponibilului proiectat (S5 3.4): livrarile din afara orizontului de rezervare, la data ceruta, marcate cand comanda e oprita
/// pentru credit. Livrarile din orizont sunt deja rezervari si nu se numara de doua ori.
/// </summary>
public sealed class SalesOrderDemand(IDbSession session) : ISalesOrderDemand, ISalesOrderQueries, IProjectedFlowSource
{
    public async Task<IReadOnlyList<SalesDemandRow>> GetOpenDemandAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, int? warehouseId,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(itemVariantIds);
        if (itemVariantIds.Count == 0)
        {
            return [];
        }

        var rows = await session.Connection.QueryAsync<DemandRow>(Command(new
        {
            CompanyId = companyId, Mode = (byte)1, ItemVariantIds = JsonSerializer.Serialize(itemVariantIds), WarehouseId = warehouseId,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SalesDemandRow(r.SalesOrderId, r.Number, r.ScheduleId, r.PartnerId, r.ItemVariantId, r.WarehouseId, r.OpenQtyBase,
            DateOnly.FromDateTime(r.RequiredDate), r.IsReserved, r.IsOnCreditHold))];
    }

    public async Task<IReadOnlyList<OpenOrderLineDto>> GetOpenLinesAsync(int companyId, int warehouseId, DateOnly promisedUpTo, int? partnerId, bool includeOnHold,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<OpenLineRow>(Command(new
        {
            CompanyId = companyId, Mode = (byte)2, WarehouseId = warehouseId, PromisedUpTo = promisedUpTo.ToDateTime(TimeOnly.MinValue), PartnerId = partnerId,
            IncludeOnHold = includeOnHold,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new OpenOrderLineDto(r.SalesOrderId, r.Number, r.LineId, r.ScheduleId, r.PartnerId, r.DeliveryPointId, r.ItemVariantId,
            r.UomId, r.OpenQty, r.OpenQtyBase, DateOnly.FromDateTime(r.RequestedDate), r.PromisedDate is { } p ? DateOnly.FromDateTime(p) : null,
            r.MinShelfLifeDays, r.CreditHold, r.AdvanceHold, r.Priority))];
    }

    public async Task<SalesOrderSummaryDto?> GetAsync(int companyId, long salesOrderId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<SummaryRow>(Command(new { CompanyId = companyId, Mode = (byte)3, Id = salesOrderId }, ct))
            .ConfigureAwait(false);
        return r is null
            ? null
            : new SalesOrderSummaryDto(r.Id, r.CompanyId, r.Number, (SalesOrderStatus)r.Status, r.PartnerId, r.DeliveryPointId, r.WarehouseId, r.CurrencyCode.Trim(),
                r.CustomerOrderRef, r.CustomerOrderDate is { } d ? DateOnly.FromDateTime(d) : null, r.PaymentTermDays, r.CreditHold, r.AdvanceHold,
                r.NoteToWarehouse);
    }

    public async Task<IReadOnlyList<ProjectedFlow>> GetFlowsAsync(int companyId, int warehouseId, int? depotId, int itemVariantId, DateOnly from, DateOnly to,
        CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<FlowRow>(Command(new
        {
            CompanyId = companyId, Mode = (byte)4, WarehouseId = warehouseId, ItemVariantId = itemVariantId, From = from.ToDateTime(TimeOnly.MinValue),
            To = to.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new ProjectedFlow(DateOnly.FromDateTime(r.Date), r.Incoming, r.Outgoing, ProjectedFlowKind.SalesOrder, r.Reference, r.IsFlagged))];
    }

    private CommandDefinition Command(object parameters, CancellationToken ct) =>
        new("sales.usp_SalesOrder_Demand", parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record DemandRow(long SalesOrderId, string Number, long ScheduleId, int PartnerId, int ItemVariantId, int WarehouseId, decimal OpenQtyBase,
        DateTime RequiredDate, bool IsReserved, bool IsOnCreditHold);

    private sealed record OpenLineRow(long SalesOrderId, string Number, long LineId, long ScheduleId, int PartnerId, int? DeliveryPointId, int ItemVariantId,
        int UomId, decimal OpenQty, decimal OpenQtyBase, DateTime RequestedDate, DateTime? PromisedDate, short? MinShelfLifeDays, bool CreditHold, bool AdvanceHold,
        byte Priority);

    private sealed record SummaryRow(long Id, int CompanyId, string? Number, byte Status, int PartnerId, int? DeliveryPointId, int WarehouseId, string CurrencyCode,
        string? CustomerOrderRef, DateTime? CustomerOrderDate, short PaymentTermDays, bool CreditHold, bool AdvanceHold, string? NoteToWarehouse);

    private sealed record FlowRow(DateTime Date, decimal Incoming, decimal Outgoing, string? Reference, bool IsFlagged);
}

/// <summary>
/// Rezervarea pe orizont (V3 3.9), zilnic la 06:00 ora Romaniei: pe fiecare firma cu vanzari initializate, ReserveHorizon in contextul de sistem (livrarile
/// comenzilor confirmate intrate in orizont se rezerva ferm).
/// </summary>
public sealed class ReserveHorizonJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<ReserveHorizonJob> log)
{
    public const string JobId = "sales-reserve-horizon";

    public const string Schedule = "0 6 * * *";

    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<int> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
            companies = (await session.Connection.QueryAsync<int>(new CommandDefinition("SELECT CompanyId FROM sales.SalesSettings", transaction: session.Transaction,
                cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }

        var today = SalesDays.Today(time);
        var orders = 0;
        foreach (var company in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ISystemContextScope>().Enter(company);
            orders += await scope.ServiceProvider.GetRequiredService<MediatR.ISender>().Send(new ReserveHorizon(today), ct).ConfigureAwait(false);
        }

        log.LogInformation("Rezervarea pe orizont: {Count} comenzi de vânzare actualizate.", orders);
        return orders;
    }
}

/// <summary>
/// Consumatorul FacturaAchitata (V3 5.2): la incasarea unei facturi de client se reverifica creditul comenzilor lui oprite; cele care trec isi pierd
/// CreditHold (ComandaVanzareModificata). In contextul de sistem al firmei mesajului.
/// </summary>
public sealed class RecheckCreditOnPayment(IDbSession session, CreditHoldRechecker rechecker) : IIntegrationEventHandler<FacturaAchitata>
{
    public async Task HandleAsync(FacturaAchitata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.Role != PartnerRole.Customer || evt.IsReopened)
        {
            return;
        }

        await rechecker.RecheckAsync(evt.PartnerId, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Data de risc la schimbarile de rezervare ale Stocurilor (V3 3.9, tabelul de evenimente; V3.5): o rezervare a unei linii de comanda ramasa fara marfa
/// (RezervareNeacoperita), alocata dupa o intrare (RezervareAlocata) sau modificata cu cantitate in asteptare (RezervareModificata) recalculeaza data de
/// risc a livrarilor comenzii. Data promisa nu se schimba: comanda apare „in risc”, iar agentul decide daca trimite o confirmare revizuita.
/// </summary>
public sealed class RecalculateRiskOnReservation(IDbSession session, OrderRisk risk, TimeProvider time)
    : IIntegrationEventHandler<RezervareNeacoperita>, IIntegrationEventHandler<RezervareAlocata>, IIntegrationEventHandler<RezervareModificata>
{
    public Task HandleAsync(RezervareNeacoperita evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return RecalculateAsync(evt.SourceModule, evt.SourceDocumentType, evt.SourceDocumentId, ct);
    }

    public Task HandleAsync(RezervareAlocata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return RecalculateAsync(evt.SourceModule, evt.SourceDocumentType, evt.SourceDocumentId, ct);
    }

    public Task HandleAsync(RezervareModificata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        return evt.QtyWaiting > 0 ? RecalculateAsync(evt.SourceModule, evt.SourceDocumentType, evt.SourceDocumentId, ct) : Task.CompletedTask;
    }

    /// <summary>Doar rezervarile comenzilor (modulul sales); cele provizorii ale ofertelor (sales-quote) nu au data promisa.</summary>
    public static bool IsOrderReservation(string sourceModule, string sourceDocumentType) =>
        sourceModule == SalesDocumentTypes.Module && sourceDocumentType == SalesDocumentTypes.Order;

    private async Task RecalculateAsync(string sourceModule, string sourceDocumentType, long orderId, CancellationToken ct)
    {
        if (IsOrderReservation(sourceModule, sourceDocumentType))
        {
            await risk.RecalculateAsync(orderId, SalesDays.Today(time), ct).ConfigureAwait(false);
        }
    }
}
