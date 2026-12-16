using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Requests;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Requests;

/// <summary>Referatele de necesitate prin purch.usp_PurchaseRequest_* (02.04 A2 7).</summary>
public sealed class PurchaseRequestStore(IDbSession session) : IPurchaseRequestStore
{
    public async Task<IReadOnlyList<PurchaseRequestRow>> ListAsync(int companyId, int? requesterUserId, PurchaseRequestStatus? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_PurchaseRequest_List",
                new { CompanyId = companyId, RequesterUserId = requesterUserId, Status = (byte?)status }, ct)).ConfigureAwait(false))
            .Select(r => new PurchaseRequestRow(r.Id, r.Number, DateOnly.FromDateTime(r.DocDate), r.RequesterUserId, r.RequesterName, r.CostCenterId,
                DateOnly.FromDateTime(r.NeededBy), r.Priority, (PurchaseRequestStatus)r.Status, r.EstimatedValueRon, r.RequiredLevel, r.CurrentLevel))];

    public async Task<PurchaseRequestDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_PurchaseRequest_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new PurchaseRequestLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode,
            l.VariantName, l.Description, l.ItemKind, l.UomId, l.UomCode, l.UomFactor, l.Qty, l.ApprovedQty, l.EstimatedUnitPrice, (EstimatedPriceSource)l.EstimatedPriceSource,
            l.SuggestedPartnerId, DateOnly.FromDateTime(l.NeededBy), l.WarehouseId, l.CostCenterId, l.ProjectId, l.LineStatus, l.RejectReason, l.Notes)).ToList();
        var approvals = (await grid.ReadAsync<ApprovalRow>().ConfigureAwait(false))
            .Select(a => new PurchaseOrderApprovalDto(a.Id, a.Level, a.UserId, a.UserName, (ApprovalDecision)a.Decision, a.DecidedAt, a.Comment)).ToList();
        return new PurchaseRequestDetail(new PurchaseRequestHeaderDto(h.Id, h.Number, DateOnly.FromDateTime(h.DocDate), h.TransactionTypeId, h.RequesterUserId,
            h.RequesterName, h.CostCenterId, h.ProjectId, h.WarehouseId, DateOnly.FromDateTime(h.NeededBy), h.Priority, h.Justification, (PurchaseRequestStatus)h.Status,
            h.EstimatedValueRon, h.RequiredLevel, h.CurrentLevel, h.SubmittedAt, h.ApprovedAt, h.CreatedBy, h.RowVersion), lines, approvals);
    }

    public async Task<IReadOnlyList<RequestItemData>> GetItemDataAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, CancellationToken ct)
    {
        if (itemVariantIds.Count == 0)
        {
            return [];
        }

        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        foreach (var id in itemVariantIds)
        {
            table.Rows.Add(id);
        }

        var parameters = new DynamicParameters(new { CompanyId = companyId });
        parameters.Add("VariantIds", table.AsTableValuedParameter("core.IdList"));
        return [.. await session.Connection.QueryAsync<RequestItemData>(Command("purch.usp_PurchaseRequest_ItemData", parameters, ct)).ConfigureAwait(false)];
    }

    public Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, PurchaseRequestSave save, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<(long, byte[])>(Command("purch.usp_PurchaseRequest_Save", new
        {
            save.Id, CompanyId = companyId, save.TransactionTypeId, save.RequesterUserId, DocDate = save.DocDate.ToDateTime(TimeOnly.MinValue), save.CostCenterId,
            save.ProjectId, save.WarehouseId, NeededBy = save.NeededBy.ToDateTime(TimeOnly.MinValue), save.Priority, save.Justification, save.EstimatedValueRon,
            Lines = JsonSerializer.Serialize(save.Lines.Select(l => new
            {
                l.LineNumber, l.ItemVariantId, l.Description, l.ItemKind, l.UomId, l.UomFactor, l.Qty, l.EstimatedUnitPrice, EstimatedPriceSource = (byte)l.EstimatedPriceSource,
                l.SuggestedPartnerId, NeededBy = l.NeededBy.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), l.WarehouseId, l.CostCenterId,
                l.ProjectId, l.Notes,
            })),
            save.RowVersion, UserId = userId,
        }, ct));

    public Task<PurchaseRequestDecided> SubmitAsync(int companyId, long id, string number, decimal value, decimal maxLine, byte[] rowVersion, int userId,
        CancellationToken ct) =>
        Decided("purch.usp_PurchaseRequest_Submit", new
        {
            CompanyId = companyId, Id = id, Number = number, Value = value, MaxLine = maxLine, RowVersion = rowVersion, UserId = userId,
        }, ct);

    public Task<byte[]> SetValueAsync(int companyId, long id, decimal value, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("purch.usp_PurchaseRequest_SetValue", new { CompanyId = companyId, Id = id, Value = value }, ct));

    public Task<PurchaseRequestDecided> WithdrawAsync(int companyId, long id, int userId, CancellationToken ct) =>
        Decided("purch.usp_PurchaseRequest_SetStatus", new { CompanyId = companyId, Id = id, Action = (byte)1, Reason = (string?)null, UserId = userId }, ct);

    public Task<PurchaseRequestDecided> DecideAsync(int companyId, long id, int userId, ApprovalDecision decision, string? comment, string? changedLinesJson, CancellationToken ct) =>
        Decided("purch.usp_PurchaseRequest_Decide", new
        {
            CompanyId = companyId, Id = id, UserId = userId, Decision = (byte)decision, Comment = comment, ChangedLines = changedLinesJson,
        }, ct);

    public Task<PurchaseRequestDecided> CancelAsync(int companyId, long id, string reason, int userId, CancellationToken ct) =>
        Decided("purch.usp_PurchaseRequest_SetStatus", new { CompanyId = companyId, Id = id, Action = (byte)2, Reason = reason, UserId = userId }, ct);

    public async Task<PurchaseRequestStatus> RefreshClosedAsync(int companyId, long id, string? reason, int userId, CancellationToken ct) =>
        (PurchaseRequestStatus)await session.Connection.QuerySingleAsync<byte>(Command("purch.usp_PurchaseRequest_RefreshClosed",
            new { CompanyId = companyId, Id = id, Reason = reason, UserId = userId }, ct)).ConfigureAwait(false);

    private async Task<PurchaseRequestDecided> Decided(string procedure, object parameters, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<DecidedRow>(Command(procedure, parameters, ct)).ConfigureAwait(false);
        return new PurchaseRequestDecided(r.Id, r.Number ?? string.Empty, (PurchaseRequestStatus)r.Status, r.CurrentLevel, r.RequiredLevel, r.EstimatedValueRon, r.RowVersion);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, int RequesterUserId, string RequesterName, int? CostCenterId, DateTime NeededBy, byte Priority,
        byte Status, decimal EstimatedValueRon, byte RequiredLevel, byte CurrentLevel);

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, int TransactionTypeId, int RequesterUserId, string RequesterName, int? CostCenterId,
        int? ProjectId, int? WarehouseId, DateTime NeededBy, byte Priority, string? Justification, byte Status, decimal EstimatedValueRon, byte RequiredLevel,
        byte CurrentLevel, DateTime? SubmittedAt, DateTime? ApprovedAt, int CreatedBy, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, int? ItemVariantId, string? VariantCode, string? VariantName, string? Description, byte ItemKind, int UomId,
        string UomCode, decimal UomFactor, decimal Qty, decimal? ApprovedQty, decimal EstimatedUnitPrice, byte EstimatedPriceSource, int? SuggestedPartnerId,
        DateTime NeededBy, int? WarehouseId, int? CostCenterId, int? ProjectId, byte LineStatus, string? RejectReason, string? Notes);

    private sealed record ApprovalRow(long Id, byte Level, int UserId, string UserName, byte Decision, DateTime DecidedAt, string? Comment);

    private sealed record DecidedRow(long Id, string? Number, byte Status, byte CurrentLevel, byte RequiredLevel, decimal EstimatedValueRon, byte[] RowVersion);
}
