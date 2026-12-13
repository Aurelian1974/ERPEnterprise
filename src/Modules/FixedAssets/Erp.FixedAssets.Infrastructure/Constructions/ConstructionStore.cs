using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Constructions;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Constructions;

/// <summary>Investitiile in curs si costurile lor (fa.usp_Construction_*), in tranzactia sesiunii.</summary>
public sealed class ConstructionStore(IDbSession session) : IConstructionStore
{
    public async Task<IReadOnlyList<ConstructionListItemDto>> ListAsync(int companyId, byte? status, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_Construction_List", new { CompanyId = companyId, Status = status }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new ConstructionListItemDto(r.Id, r.Number, r.Name, DateOnly.FromDateTime(r.StartDate), r.AssetGroupCode, r.ProjectCode,
            FaAmounts.Money(r.Budget), FaAmounts.Money(r.AccumulatedAmount), FaAmounts.Money(r.SettledAmount), FaAmounts.Money(r.RemainingAmount), r.Status))];
    }

    public async Task<ConstructionData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_Construction_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var costs = await grid.ReadAsync<CostRow>().ConfigureAwait(false);
        return new ConstructionData(h.Id, h.TransactionTypeId, h.TransactionCode, h.Number, h.Name, DateOnly.FromDateTime(h.StartDate), h.AssetGroupId,
            h.AssetGroupCode, h.ProjectId, h.ProjectCode, h.ProjectName, h.TargetAssetGroupId, h.TargetAssetGroupCode, h.TargetClassificationId,
            h.TargetClassificationCode, h.Budget, h.AccumulatedAmount, h.SettledAmount, h.Status, h.Notes, h.CreatedAt, h.CreatedBy,
            [.. costs.Select(c => new ConstructionCostData(c.Id, c.TransactionTypeId, c.TransactionCode, c.CostKind, DateOnly.FromDateTime(c.CostDate), c.Amount, c.Qty,
                c.Description, c.PartnerId, c.PartnerName, c.CostCenterId, c.SourceDocumentType, c.SourceDocumentId, c.SourceLineId, c.SourceDocumentRef, c.Status,
                c.ReversalDate is { } r ? DateOnly.FromDateTime(r) : null, c.ReversalReason, c.IfrsOnly))],
            h.RowVersion, h.IfrsOnlyAmount, h.IfrsOnlySettled);
    }

    public Task<SavedConstruction> SaveAsync(ConstructionRecord construction, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(construction);
        return session.Connection.QuerySingleAsync<SavedConstruction>(Command("fa.usp_Construction_Save", new
        {
            construction.CompanyId, UserId = userId, construction.Id, construction.TransactionTypeId, construction.Number, construction.Name,
            StartDate = construction.StartDate.ToDateTime(TimeOnly.MinValue), construction.AssetGroupId, construction.ProjectId, construction.TargetAssetGroupId,
            construction.TargetClassificationId, construction.Budget, construction.Notes, construction.RowVersion,
        }, ct));
    }

    public Task<SavedConstruction> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedConstruction>(Command("fa.usp_Construction_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct));

    public Task<AddedConstructionCost> AddCostAsync(ConstructionCostRecord cost, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cost);
        return session.Connection.QuerySingleAsync<AddedConstructionCost>(Command("fa.usp_Construction_AddCost", new
        {
            cost.CompanyId, UserId = userId, cost.ConstructionId, cost.TransactionTypeId, CostKind = (byte)cost.Kind,
            CostDate = cost.CostDate.ToDateTime(TimeOnly.MinValue), cost.Amount, cost.Qty, cost.Description, cost.PartnerId, cost.CostCenterId,
            cost.SourceDocumentType, cost.SourceDocumentId, cost.SourceLineId, cost.SourceDocumentRef, cost.IfrsOnly,
        }, ct));
    }

    public Task SetIfrsExtraAsync(int companyId, long intakeId, IReadOnlyDictionary<long, decimal> lines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return session.Connection.ExecuteAsync(Command("fa.usp_AssetIntakeLine_SetIfrsExtra", new
        {
            CompanyId = companyId, IntakeId = intakeId,
            Lines = JsonSerializer.Serialize(lines.Select(l => new { IntakeLineId = l.Key, Amount = l.Value })),
        }, ct));
    }

    public Task<SavedConstruction> ReverseCostAsync(int companyId, int userId, long costId, DateOnly reversalDate, string reason, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedConstruction>(Command("fa.usp_Construction_ReverseCost", new
        {
            CompanyId = companyId, UserId = userId, CostId = costId, ReversalDate = reversalDate.ToDateTime(TimeOnly.MinValue), Reason = reason,
        }, ct));

    public Task RefreshAsync(int companyId, long id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fa.usp_Construction_Refresh", new { CompanyId = companyId, Id = id }, ct));

    public Task<long?> ConstructionOfCostAsync(int companyId, long costId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<long?>(Command("fa.usp_ConstructionCost_Lookup",
            new { CompanyId = companyId, Mode = (byte)1, CostId = costId }, ct));

    public Task<decimal> SourceLineTotalAsync(int companyId, string sourceDocumentType, long sourceLineId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<decimal>(Command("fa.usp_ConstructionCost_Lookup", new
        {
            CompanyId = companyId, Mode = (byte)2, SourceDocumentType = new DbString { Value = sourceDocumentType, IsAnsi = true, Length = 40 },
            SourceLineId = sourceLineId,
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ListRow(long Id, string Number, string Name, DateTime StartDate, string AssetGroupCode, string ProjectCode, decimal? Budget,
        decimal AccumulatedAmount, decimal SettledAmount, decimal RemainingAmount, byte Status);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string Number, string Name, DateTime StartDate, int AssetGroupId,
        string AssetGroupCode, int ProjectId, string ProjectCode, string ProjectName, int? TargetAssetGroupId, string? TargetAssetGroupCode,
        int? TargetClassificationId, string? TargetClassificationCode, decimal? Budget, decimal AccumulatedAmount, decimal SettledAmount, decimal IfrsOnlyAmount,
        decimal IfrsOnlySettled, byte Status, string? Notes, DateTime CreatedAt, int CreatedBy, byte[] RowVersion);

    private sealed record CostRow(long Id, int TransactionTypeId, string TransactionCode, byte CostKind, DateTime CostDate, decimal Amount, decimal? Qty,
        string? Description, int? PartnerId, string? PartnerName, int? CostCenterId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId,
        string? SourceDocumentRef, byte Status, DateTime? ReversalDate, string? ReversalReason, bool IfrsOnly);
}

/// <summary>
/// Investitia in curs ca document sursa (Nucleu 3.6.2; 02.15 M2.5a): decontarea MFI-INC o consuma pe antet, pe valoare (SETTLE_CIP); totalul = acumulatul.
/// </summary>
public sealed class ConstructionLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => FixedAssetDocumentTypes.Module;

    public string DocumentType => FixedAssetDocumentTypes.ConstructionInProgress;

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(Command(new { query.CompanyId, Mode = (byte)1, Statuses = JsonSerializer.Serialize(query.Statuses) }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number, DateOnly.FromDateTime(r.DocDate), r.Status, null, null, "RON"))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(Command(new { CompanyId = companyId, Mode = (byte)2, Ids = JsonSerializer.Serialize(documentIds) }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, null, r.DocumentStatus, null, r.Amount, r.Amount, r.Label, "lei"))];
    }

    private CommandDefinition Command(object parameters, CancellationToken ct) =>
        new("fa.usp_Construction_Source", parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record FindRow(long DocumentId, string Number, DateTime DocDate, byte Status);

    private sealed record LineRow(long DocumentId, byte DocumentStatus, decimal Amount, string Label);
}

/// <summary>Proiectele investitiilor in curs deschise (02.15 M2.5b), pentru contarea bonului de consum pe 231.INV in Stocuri.</summary>
public sealed class ConstructionProjectCheck(IDbSession session) : Erp.Inventory.Contracts.IConstructionProjectCheck
{
    public async Task<IReadOnlySet<int>> OpenConstructionProjectsAsync(int companyId, IReadOnlyCollection<int> projectIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(projectIds);
        if (projectIds.Count == 0)
        {
            return new HashSet<int>();
        }

        var rows = await session.Connection.QueryAsync<int>(new CommandDefinition("fa.usp_Construction_OpenProjects",
            new { CompanyId = companyId, ProjectIds = JsonSerializer.Serialize(projectIds) }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        return rows.ToHashSet();
    }
}
