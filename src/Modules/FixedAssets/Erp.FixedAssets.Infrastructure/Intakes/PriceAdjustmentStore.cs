using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Intakes;

/// <summary>Ajustarea de pret NIR -> factura (02.15 M2.4b): fisele din linia sursa, valoarea ciornelor si documentul MFI-ADJ, in tranzactia sesiunii.</summary>
public sealed class PriceAdjustmentStore(IDbSession session) : IAssetPriceAdjustmentStore
{
    public async Task<IReadOnlyList<SourcedAsset>> GetSourcedAssetsAsync(int companyId, string sourceDocumentType, long sourceLineId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<SourcedAsset>(Command("fa.usp_AssetIntake_SourceAssets",
            new { CompanyId = companyId, SourceDocumentType = sourceDocumentType, SourceLineId = sourceLineId }, ct)).ConfigureAwait(false)];

    public Task AdjustDraftLinesAsync(int companyId, int userId, IReadOnlyList<(long IntakeLineId, decimal Amount)> lines, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fa.usp_AssetIntakeLine_AdjustValue", new
        {
            CompanyId = companyId, UserId = userId, Lines = JsonSerializer.Serialize(lines.Select(l => new { l.IntakeLineId, l.Amount })),
        }, ct));

    public async Task<PostedPriceAdjustment> SaveAsync(PriceAdjustmentRecord adjustment, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(adjustment);
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetIntake_PriceAdjust", new
        {
            adjustment.CompanyId, UserId = userId, adjustment.TransactionTypeId, adjustment.Number,
            DocumentDate = adjustment.DocumentDate.ToDateTime(TimeOnly.MinValue), adjustment.PartnerId, adjustment.SourceDocumentRef,
            Lines = JsonSerializer.Serialize(adjustment.Lines),
        }, ct)).ConfigureAwait(false);
        var header = await grid.ReadSingleAsync<HeaderRow>().ConfigureAwait(false);
        var assets = (await grid.ReadAsync<AssetRow>().ConfigureAwait(false)).ToList();
        var books = (await grid.ReadAsync<BookRow>().ConfigureAwait(false)).ToLookup(b => b.AssetId);
        return new PostedPriceAdjustment(header.Id, header.AcquisitionModeCode,
            [.. assets.Select(a => new PostedIntakeAsset(a.AssetId, 0, a.InventoryNumber, a.AssetGroupId, a.ClassificationId, a.ParentAssetId, a.CostCenterId,
                [.. books[a.AssetId].Select(b => new AssetBookAmount(b.BookCode, b.GrossValue, b.PriorDepreciation))]))]);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record HeaderRow(long Id, string AcquisitionModeCode);

    private sealed record AssetRow(long AssetId, string InventoryNumber, int AssetGroupId, int? ClassificationId, long? ParentAssetId, int? CostCenterId);

    private sealed record BookRow(long AssetId, string BookCode, decimal GrossValue, decimal PriorDepreciation);
}
