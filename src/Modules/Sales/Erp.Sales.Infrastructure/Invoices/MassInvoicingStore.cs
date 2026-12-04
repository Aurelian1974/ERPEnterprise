using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.Invoices;

/// <summary>Facturarea in masa prin sales.usp_MassInvoicing_* (V5 3.5).</summary>
public sealed class MassInvoicingStore(IDbSession session) : IMassInvoicingStore
{
    public async Task<IReadOnlyList<MassInvoicingCandidate>> CandidatesAsync(int companyId, MassInvoicingFilter filter, int userId, DateOnly today,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return [.. (await session.Connection.QueryAsync<CandidateRow>(Command("sales.usp_MassInvoicing_Candidates", new
        {
            CompanyId = companyId, UpTo = Day(filter.UpTo), filter.WarehouseId, filter.SalesAgentId, filter.SalesZoneId, filter.PartnerId, UserId = userId,
            Today = Day(today),
        }, ct)).ConfigureAwait(false)).Select(r => new MassInvoicingCandidate(r.DeliveryNoteId, r.Number, DateOnly.FromDateTime(r.DocDate), r.PartnerId,
            r.PartnerName, r.PayerPartnerId, r.CurrencyCode.Trim(), r.SalesOrderId, (InvoiceGrouping)r.Grouping, r.SplitDays, r.FiscalCode, r.PartnerType,
            r.Delivered, r.PodRequired, r.HasInvoiceEmail, r.OpenAmount))];
    }

    public async Task<MassInvoicingRunStarted> StartAsync(int companyId, MassInvoicingFilter filter, bool? autoValidate, bool isAutomatic,
        IReadOnlyList<MassInvoicingProposal> proposals, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(proposals);
        var items = proposals.Select((p, i) => new
        {
            Seq = i + 1, p.GroupKey, p.PartnerId, p.CurrencyCode, p.NoteIds, NoteCount = p.NoteIds.Count, p.Amount,
        });
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_MassInvoicing_Start", new
        {
            CompanyId = companyId, UpTo = Day(filter.UpTo), Filters = JsonSerializer.Serialize(filter with { UpTo = filter.UpTo }), AutoValidate = autoValidate,
            IsAutomatic = isAutomatic, Items = JsonSerializer.Serialize(items), UserId = userId,
        }, ct)).ConfigureAwait(false);
        var runId = await grid.ReadSingleAsync<long>().ConfigureAwait(false);
        var ids = (await grid.ReadAsync<long>().ConfigureAwait(false)).ToList();
        return new MassInvoicingRunStarted(runId, ids);
    }

    public async Task<MassInvoicingItemState?> GetItemAsync(int companyId, long itemId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleOrDefaultAsync<ItemRow>(Command("sales.usp_MassInvoicing_Item",
            new { CompanyId = companyId, ItemId = itemId }, ct)).ConfigureAwait(false);
        return r is null
            ? null
            : new MassInvoicingItemState(r.Id, r.RunId, (MassInvoicingItemStatus)r.Status, JsonSerializer.Deserialize<List<long>>(r.NoteIds) ?? [], r.AutoValidate,
                r.InvoiceId);
    }

    public Task SetItemAsync(int companyId, long itemId, MassInvoicingItemStatus status, long? invoiceId, string? errorCode, string? errorMessage,
        CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_MassInvoicing_SetItem", new
        {
            CompanyId = companyId, ItemId = itemId, Status = (byte)status, InvoiceId = invoiceId, ErrorCode = errorCode, ErrorMessage = errorMessage,
        }, ct));

    public Task FinishAsync(int companyId, long runId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("sales.usp_MassInvoicing_Finish", new { CompanyId = companyId, RunId = runId }, ct));

    public async Task<IReadOnlyList<MassInvoicingRunDto>> ListAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_MassInvoicing_Get", new { CompanyId = companyId, RunId = (long?)null }, ct))
            .ConfigureAwait(false);
        return [.. (await grid.ReadAsync<RunRow>().ConfigureAwait(false)).Select(r => Run(r, []))];
    }

    public async Task<MassInvoicingRunDto?> GetAsync(int companyId, long runId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_MassInvoicing_Get", new { CompanyId = companyId, RunId = runId }, ct))
            .ConfigureAwait(false);
        var run = (await grid.ReadAsync<RunRow>().ConfigureAwait(false)).SingleOrDefault();
        if (run is null)
        {
            return null;
        }

        var items = (await grid.ReadAsync<RunItemRow>().ConfigureAwait(false)).Select(i => new MassInvoicingRunItemDto(i.Id, i.Seq, i.GroupKey, i.PartnerId,
            i.PartnerName, i.CurrencyCode.Trim(), i.NoteCount, i.Amount, i.InvoiceId, i.InvoiceNumber, (MassInvoicingItemStatus)i.Status, i.ErrorCode,
            i.ErrorMessage)).ToList();
        return Run(run, items);
    }

    private static MassInvoicingRunDto Run(RunRow r, IReadOnlyList<MassInvoicingRunItemDto> items) =>
        new(r.Id, DateOnly.FromDateTime(r.UpToDate), r.Filters, r.AutoValidate, r.IsAutomatic, r.IsFinished, r.InvoiceCount, r.FailedCount, r.TotalAmountRon,
            r.StartedAt, r.StartedByName, r.FinishedAt, items);

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record CandidateRow(long DeliveryNoteId, string? Number, DateTime DocDate, int PartnerId, string PartnerName, int? PayerPartnerId,
        string CurrencyCode, long? SalesOrderId, byte Grouping, string? SplitDays, string? FiscalCode, byte PartnerType, bool Delivered, bool PodRequired,
        bool HasInvoiceEmail, decimal OpenAmount);

    private sealed record ItemRow(long Id, long RunId, byte Status, string NoteIds, bool AutoValidate, long? InvoiceId);

    private sealed record RunRow(long Id, DateTime UpToDate, string? Filters, bool AutoValidate, bool IsAutomatic, bool IsFinished, int InvoiceCount,
        int FailedCount, decimal TotalAmountRon, DateTime StartedAt, string StartedByName, DateTime? FinishedAt);

    private sealed record RunItemRow(long Id, int Seq, string GroupKey, int PartnerId, string PartnerName, string CurrencyCode, int NoteCount, decimal Amount,
        long? InvoiceId, string? InvoiceNumber, byte Status, string? ErrorCode, string? ErrorMessage);
}
