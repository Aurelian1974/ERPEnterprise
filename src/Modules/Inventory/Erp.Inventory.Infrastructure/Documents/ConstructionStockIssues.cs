using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;

namespace Erp.Inventory.Infrastructure.Documents;

/// <summary>Bonul de consum ca document sursa (Nucleu 3.6.2): INC-BC al Mijloacelor fixe (grupul CIP_IN, 02.15 M2.5b), prin inv.usp_Consumption_Source.</summary>
public sealed class ConsumptionLinkSource(IDbSession session) : ILinkableDocumentSource
{
    public string Module => ConstructionSource.Module;

    public string DocumentType => ConstructionSource.DocumentType;

    public async Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await session.Connection.QueryAsync<FindRow>(Command(new
        {
            query.CompanyId, Mode = (byte)1, Statuses = JsonSerializer.Serialize(query.Statuses), query.WarehouseId,
        }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new SourceDocumentRow(r.DocumentId, r.Number, DateOnly.FromDateTime(r.DocDate), r.Status, null, null, null))];
    }

    public async Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        var rows = await session.Connection.QueryAsync<LineRow>(Command(new { CompanyId = companyId, Mode = (byte)2, Ids = JsonSerializer.Serialize(documentIds) }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new SourceLineRow(r.DocumentId, r.LineId, r.DocumentStatus, r.Qty, null, null, r.Label, r.Unit))];
    }

    private CommandDefinition Command(object parameters, CancellationToken ct) =>
        new("inv.usp_Consumption_Source", parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record FindRow(int DocumentId, string Number, DateTime DocDate, byte Status);

    private sealed record LineRow(int DocumentId, long LineId, byte DocumentStatus, decimal Qty, string Label, string Unit);
}

/// <summary>Liniile de investitie ale bonurilor de consum validate (02.15 M2.5b), pentru Mijloace fixe.</summary>
public sealed class ConstructionStockIssueReader(IDbSession session) : IConstructionStockIssueReader
{
    public async Task<IReadOnlyList<ConstructionStockIssueLineDto>> ListAsync(int companyId, IReadOnlyCollection<long>? lineIds, int? projectId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<Row>(new CommandDefinition("inv.usp_Consumption_ConstructionLines",
            new { CompanyId = companyId, LineIds = lineIds is null ? null : JsonSerializer.Serialize(lineIds), ProjectId = projectId }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new ConstructionStockIssueLineDto(r.DocumentId, r.Number, DateOnly.FromDateTime(r.DocumentDate),
            DateOnly.FromDateTime(r.AccountingDate), r.LineId, r.LineNumber, r.ItemVariantId, r.VariantCode, r.ItemName, r.QtyBase, r.CostAmount, r.ProjectId,
            r.CostCenterId, r.WarehouseId, r.WarehouseCode))];
    }

    private sealed record Row(int DocumentId, string Number, DateTime DocumentDate, DateTime AccountingDate, long LineId, int LineNumber, int ItemVariantId,
        string VariantCode, string ItemName, decimal QtyBase, decimal CostAmount, int? ProjectId, int? CostCenterId, int? WarehouseId, string? WarehouseCode);
}
