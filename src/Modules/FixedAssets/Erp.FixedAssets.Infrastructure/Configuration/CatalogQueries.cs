using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Infrastructure.Configuration;

/// <summary>
/// Propunerea de incadrare pentru Achizitii (A5) si Stocuri (02.15 M1 3.10, 6): datele vin din fa.usp_AssetThreshold_Context, regula din
/// <see cref="ThresholdRules"/>. Grupa de natura investitie in curs propune investitia; o necorporala cu prag propriu sub el e cheltuiala.
/// </summary>
public sealed class AssetThresholdPolicy(IDbSession session) : IAssetThresholdPolicy
{
    public async Task<decimal?> GetThresholdAsync(int companyId, DateOnly date, CancellationToken ct) =>
        (await ContextAsync(companyId, date, null, ct).ConfigureAwait(false)).Threshold;

    public async Task<AssetClassificationProposalDto> ProposeAsync(AssetClassificationRequestDto request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var c = await ContextAsync(request.CompanyId, request.DocumentDate, request.AssetGroupId, ct, request.ItemId).ConfigureAwait(false);
        var nature = c.Nature is { } n ? (AssetNature)n : (AssetNature?)null;
        if (nature == AssetNature.Construction)
        {
            return new(AssetProposalKind.Construction, c.AssetGroupId, c.DefaultClassificationId, c.Threshold, false, "CONSTRUCTION_GROUP");
        }

        if (nature == AssetNature.Intangible && c.MinCapitalizationAmount is { } own && request.UnitValueRon < own)
        {
            return new(AssetProposalKind.Expense, c.AssetGroupId, null, own, false, ThresholdRules.BelowThresholdReason);
        }

        var policy = c.BelowThresholdPolicy is { } p ? (BelowThresholdPolicy)p : BelowThresholdPolicy.InventoryObject;
        var decision = ThresholdRules.Propose(request.UnitValueRon, c.Threshold, request.UsefulLifeMonthsHint, policy, c.AllowBelowThreshold ?? false,
            nature == AssetNature.Intangible);
        var kind = decision.Outcome == ThresholdOutcome.FixedAsset ? AssetProposalKind.FixedAsset : AssetProposalKind.InventoryObject;
        // Grupa propusa ramane numai daca se potriveste cu incadrarea (o grupa de obiecte de inventar nu e propusa pentru un mijloc fix).
        var groupFits = nature is not null && (nature == AssetNature.InventoryObject) == (kind == AssetProposalKind.InventoryObject);
        return new(kind, groupFits ? c.AssetGroupId : null, groupFits ? c.DefaultClassificationId : null, c.Threshold, decision.BelowThreshold,
            decision.Reason);
    }

    // Fara grupa data, grupa (si clasa) vin din profilul de imobilizare al articolului (M2.4b).
    private Task<ContextRow> ContextAsync(int companyId, DateOnly date, int? assetGroupId, CancellationToken ct, int? itemId = null) =>
        session.Connection.QuerySingleAsync<ContextRow>(new CommandDefinition("fa.usp_AssetThreshold_Context",
            new { CompanyId = companyId, Date = date.ToDateTime(TimeOnly.MinValue), AssetGroupId = assetGroupId, ItemId = itemId }, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record ContextRow(decimal? Threshold, byte? BelowThresholdPolicy, int? AssetGroupId, byte? Nature, bool? AllowBelowThreshold,
        decimal? MinCapitalizationAmount, int? DefaultClassificationId);
}

/// <summary>Grupele firmei si clasele catalogului pentru ecranele altor module (02.15 M1 6).</summary>
public sealed class AssetCatalogQueries(IDbSession session) : IAssetCatalogQueries
{
    public async Task<IReadOnlyList<AssetGroupDto>> GetGroupsAsync(int companyId, bool activeOnly, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fa.usp_AssetCatalog_Get",
            new { CompanyId = companyId, ActiveOnly = activeOnly }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        return [.. await grid.ReadAsync<AssetGroupDto>().ConfigureAwait(false)];
    }

    public async Task<ClassificationDto?> GetClassificationAsync(int classificationId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fa.usp_AssetCatalog_Get",
            new { ClassificationId = classificationId }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        await grid.ReadAsync<AssetGroupDto>().ConfigureAwait(false);
        var row = await grid.ReadSingleOrDefaultAsync<ClassificationRow>().ConfigureAwait(false);
        return row is null
            ? null
            : new ClassificationDto(row.Id, row.Code, row.Name, row.MinLifeYears, row.MaxLifeYears, row.FiscalCategory, row.IsSelectable,
                row.ValidTo is { } to ? DateOnly.FromDateTime(to) : null);
    }

    private sealed record ClassificationRow(int Id, string Code, string Name, decimal? MinLifeYears, decimal? MaxLifeYears, byte FiscalCategory,
        bool IsSelectable, DateTime? ValidTo);
}
