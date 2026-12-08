using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Needs;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Needs;

/// <summary>Necesarul de aprovizionare prin purch.usp_PurchaseNeed_* si purch.usp_MrpDemand_Upsert (02.04 A2 7).</summary>
public sealed class PurchaseNeedStore(IDbSession session) : IPurchaseNeedStore, IPurchaseNeedReader
{
    public async Task<NeedInputs> GetInputsAsync(int companyId, IReadOnlyCollection<int> warehouseIds, long? excludeNeedId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_PurchaseNeed_Inputs",
            new { CompanyId = companyId, WarehouseIds = JsonSerializer.Serialize(warehouseIds), ExcludeNeedId = excludeNeedId }, ct)).ConfigureAwait(false);
        var requests = (await grid.ReadAsync<RequestRow>().ConfigureAwait(false)).Select(r => new NeedRequestInput(r.RequestId, r.RequestLineId, r.ItemVariantId,
            r.Description, r.WarehouseId, DateOnly.FromDateTime(r.NeededBy), r.AvailableQtyBase, r.SuggestedPartnerId, r.Priority)).ToList();
        var variants = (await grid.ReadAsync<int>().ConfigureAwait(false)).ToList();
        var onOrder = (await grid.ReadAsync<NeedOnOrder>().ConfigureAwait(false)).ToList();
        var suppliers = (await grid.ReadAsync<NeedSupplier>().ConfigureAwait(false)).ToList();
        var mrp = (await grid.ReadAsync<MrpRow>().ConfigureAwait(false)).Select(m => new NeedMrpRow(m.Id, m.ItemVariantId, m.WarehouseId, m.QtyBase,
            DateOnly.FromDateTime(m.NeededBy))).ToList();
        return new NeedInputs(requests, variants, onOrder, suppliers, mrp);
    }

    public Task LockCalculationAsync(int companyId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_PurchaseNeed_Lock", new { CompanyId = companyId }, ct));

    public Task<long?> FindUserDraftAsync(int companyId, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<long?>(Command("purch.usp_PurchaseNeed_UserDraft", new { CompanyId = companyId, UserId = userId }, ct));

    public Task<long> SaveAsync(int companyId, int transactionTypeId, DateOnly docDate, DateOnly horizon, string paramsJson, IReadOnlyList<NeedLineSave> lines, int userId,
        CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<long>(Command("purch.usp_PurchaseNeed_Save", new
        {
            CompanyId = companyId, TransactionTypeId = transactionTypeId, DocDate = docDate.ToDateTime(TimeOnly.MinValue), HorizonDate = horizon.ToDateTime(TimeOnly.MinValue),
            ParamsJson = paramsJson, UserId = userId,
            Lines = JsonSerializer.Serialize(lines.Select(l => new
            {
                l.LineNumber, l.ItemVariantId, l.Description, l.WarehouseId, NeededBy = l.NeededBy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Origin = (byte)l.Origin,
                l.QtyBase, l.PurchaseUomId, l.UomFactor, l.ProjectedMinQty, l.ProjectedAtHorizonQty, l.MinQty, l.MaxQty, l.ReorderQty, l.OnOrderQty, l.PartnerId, l.UnitPrice,
                l.CurrencyCode, l.DiscountPct, l.PriceSource, l.BuyerUserId, Action = (byte)l.Action, l.MrpDemandId, l.Notes, l.Sources,
            })),
        }, ct, 120));

    public async Task<PurchaseNeedDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("purch.usp_PurchaseNeed_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).Select(l => new PurchaseNeedLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode,
            l.VariantName, l.Description, l.WarehouseId, DateOnly.FromDateTime(l.NeededBy), (NeedOrigin)l.Origin, l.QtyBase, l.PurchaseUomId, l.UomFactor, l.ProjectedMinQty,
            l.ProjectedAtHorizonQty, l.MinQty, l.MaxQty, l.ReorderQty, l.OnOrderQty, l.PartnerId, l.PartnerName, l.UnitPrice, l.CurrencyCode?.Trim(), l.DiscountPct,
            l.PriceSource, l.BuyerUserId, (NeedAction)l.Action, l.MrpDemandId, l.IsModified, l.IsOpen, l.Notes, l.VariantInactive)).ToList();
        var sources = (await grid.ReadAsync<(long NeedLineId, long RequestId, long RequestLineId, decimal QtyBase)>().ConfigureAwait(false))
            .Select(s => (s.NeedLineId, new NeedLineSource(s.RequestId, s.RequestLineId, s.QtyBase))).ToList();
        return new PurchaseNeedDetail(new PurchaseNeedHeaderDto(h.Id, h.Number, DateOnly.FromDateTime(h.DocDate), h.TransactionTypeId, DateOnly.FromDateTime(h.HorizonDate),
            h.ParamsJson, h.CalculatedAt, h.CalculatedBy, h.Status, h.RowVersion), lines, sources);
    }

    public async Task<IReadOnlyList<PurchaseNeedRow>> ListAsync(int companyId, byte? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_PurchaseNeed_List", new { CompanyId = companyId, Status = status }, ct)).ConfigureAwait(false))
            .Select(r => new PurchaseNeedRow(r.Id, r.Number, DateOnly.FromDateTime(r.DocDate), DateOnly.FromDateTime(r.HorizonDate), r.CalculatedBy, r.Status, r.LineCount,
                r.EstimatedValue))];

    public Task SaveLineAsync(int companyId, SavePurchaseNeedLine line, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_PurchaseNeed_SaveLine", new
        {
            CompanyId = companyId, line.LineId, line.ItemVariantId, line.QtyBase, line.PartnerId, line.UnitPrice, line.CurrencyCode, line.PurchaseUomId,
            UomFactor = line.UomFactor ?? 1m, Action = (byte)line.Action, line.Notes,
        }, ct));

    public Task<long> CodeLineAsync(int companyId, CodePurchaseNeedLine line, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<long>(Command("purch.usp_PurchaseNeedLine_Code", new
        {
            CompanyId = companyId, line.LineId, line.ItemVariantId, line.PurchaseUomId, line.UomFactor, UserId = userId,
        }, ct));

    public async Task<string> ValidateAsync(int companyId, long id, string number, int userId, CancellationToken ct) =>
        (await session.Connection.QuerySingleAsync<(string Number, byte[] RowVersion)>(Command("purch.usp_PurchaseNeed_Validate",
            new { CompanyId = companyId, Id = id, Number = number, UserId = userId }, ct)).ConfigureAwait(false)).Number;

    public Task SetStatusAsync(int companyId, long id, byte status, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_PurchaseNeed_SetStatus", new { CompanyId = companyId, Id = id, Status = status, UserId = userId }, ct));

    public Task RefreshOpenAsync(long id, CancellationToken ct) => session.Connection.ExecuteAsync(Command("purch.usp_PurchaseNeed_RefreshOpen", new { Id = id }, ct));

    public Task<int> UpsertMrpAsync(int companyId, Guid runId, DateTime runAt, IReadOnlyList<MrpDemandInput> rows, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(Command("purch.usp_MrpDemand_Upsert", new
        {
            CompanyId = companyId, MrpRunId = runId, RunAt = runAt,
            Rows = JsonSerializer.Serialize(rows.Select(r => new
            {
                r.ItemVariantId, r.WarehouseId, r.QtyBase, NeededBy = r.NeededBy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), r.PlannedOrderRef,
            })),
        }, ct));

    public async Task<IReadOnlyList<OpenNeedRow>> GetOpenNeedAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<OpenRow>(Command("purch.usp_PurchaseNeed_OpenLines",
                new { CompanyId = companyId, Variants = JsonSerializer.Serialize(itemVariantIds) }, ct)).ConfigureAwait(false))
            .Where(r => r.OpenQtyBase > 0m)
            .Select(r => new OpenNeedRow(r.NeedLineId, r.ItemVariantId, r.WarehouseId, r.OpenQtyBase, DateOnly.FromDateTime(r.NeededBy), r.Origin, r.Action))];

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct, int? timeout = null) =>
        new(procedure, parameters, session.Transaction, timeout, CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record RequestRow(long RequestId, long RequestLineId, int? ItemVariantId, string? Description, int? WarehouseId, DateTime NeededBy, decimal AvailableQtyBase,
        int? SuggestedPartnerId, byte Priority);

    private sealed record MrpRow(long Id, int ItemVariantId, int WarehouseId, decimal QtyBase, DateTime NeededBy);

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, int TransactionTypeId, DateTime HorizonDate, string? ParamsJson, DateTime CalculatedAt,
        int CalculatedBy, byte Status, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, int? ItemVariantId, string? VariantCode, string? VariantName, string? Description, int? WarehouseId,
        DateTime NeededBy, byte Origin, decimal QtyBase, int? PurchaseUomId, decimal UomFactor, decimal? ProjectedMinQty, decimal? ProjectedAtHorizonQty, decimal? MinQty,
        decimal? MaxQty, decimal? ReorderQty, decimal? OnOrderQty, int? PartnerId, string? PartnerName, decimal? UnitPrice, string? CurrencyCode, decimal DiscountPct,
        byte? PriceSource, int? BuyerUserId, byte Action, long? MrpDemandId, bool IsModified, bool IsOpen, string? Notes, bool VariantInactive);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, DateTime HorizonDate, int CalculatedBy, byte Status, int LineCount, decimal EstimatedValue);

    private sealed record OpenRow(long NeedLineId, int ItemVariantId, int WarehouseId, decimal OpenQtyBase, DateTime NeededBy, byte Origin, byte Action);
}

/// <summary>Referatele ca sursa a legaturilor NEED (Nucleu 3.6): liniile active, cantitatea aprobata in UM de baza.</summary>
public sealed class PurchaseRequestLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.PurchaseRequest;

    public Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct) => Task.FromResult<IReadOnlyList<SourceDocumentRow>>([]);

    public Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct) =>
        NeedSources.LinesAsync(session, companyId, 1, documentIds, ct);
}

/// <summary>Necesarul ca sursa a legaturilor ORDER (CF-NC) si RFQ (CO-NC): liniile, cantitatea in UM de baza.</summary>
public sealed class PurchaseNeedLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => PurchaseDocumentTypes.Module;

    public string DocumentType => PurchaseDocumentTypes.PurchaseNeed;

    public Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct) => Task.FromResult<IReadOnlyList<SourceDocumentRow>>([]);

    public Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct) =>
        NeedSources.LinesAsync(session, companyId, 2, documentIds, ct);
}

internal static class NeedSources
{
    public static async Task<IReadOnlyList<SourceLineRow>> LinesAsync(IDbSession session, int companyId, byte kind, IReadOnlyCollection<long> ids, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<(long DocumentId, long LineId, byte DocumentStatus, decimal Qty, string? Label, string Unit)>(new CommandDefinition(
                "purch.usp_PurchaseNeed_Source", new { CompanyId = companyId, Kind = kind, Ids = JsonSerializer.Serialize(ids) }, session.Transaction,
                commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false))
            .Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label ?? string.Empty, r.Unit))];
}
