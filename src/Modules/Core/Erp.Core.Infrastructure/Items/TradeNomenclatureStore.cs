using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Items;

/// <summary>Nomenclatoarele INS si loturile lor de import prin procedurile core.usp_* (NET-06), pe conexiunea si tranzactia cererii.</summary>
public sealed class TradeNomenclatureStore(IDbSession session) : ITradeNomenclatureStore, ITradeNomenclatureQuery
{
    public async Task<IReadOnlyList<CnCodeDto>> SearchCnAsync(string? query, string? parentKey, bool onlyNc8, int top, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<CnRow>(session.Proc("core.usp_CnCode_Search",
                new { Query = query, ParentKey = parentKey, OnlyNc8 = onlyNc8, Top = top }, ct)).ConfigureAwait(false))
            .Select(r => new CnCodeDto(r.Key, r.Code, r.Kind, r.ParentKey, r.DashLevel, r.NameRo, r.NameEn, r.SupplementaryUom,
                DateOnly.FromDateTime(r.ValidFrom), r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, r.HasChildren))];

    public async Task<IReadOnlyList<CnCodeVersionDto>> GetCnHistoryAsync(string key, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<VersionRow>(session.Proc("core.usp_CnCode_History", new { Key = key }, ct)).ConfigureAwait(false))
            .Select(r => new CnCodeVersionDto(r.Code, r.NameRo, r.NameEn, r.SupplementaryUom, DateOnly.FromDateTime(r.ValidFrom),
                r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, r.SourceVersion))];

    public async Task<TradeNomenclaturesDto> GetTradeNomenclaturesAsync(CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("core.usp_TradeNomenclature_List", null, ct)).ConfigureAwait(false);
        var terms = (await grid.ReadAsync<DeliveryTermDto>().ConfigureAwait(false)).ToList();
        var natures = (await grid.ReadAsync<TradeCodeDto>().ConfigureAwait(false)).ToList();
        var modes = (await grid.ReadAsync<TradeCodeDto>().ConfigureAwait(false)).ToList();
        return new TradeNomenclaturesDto(terms, natures, modes);
    }

    public Task SaveDeliveryTermFlagsAsync(string code, bool mainCarriage, bool insurance, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_DeliveryTerm_SaveFlags",
            new { Code = code, MainCarriagePaidBySeller = mainCarriage, InsurancePaidBySeller = insurance, UserId = userId }, ct));

    public async Task<IReadOnlyList<InsCnRow>> ListActiveCnAsync(CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<InsCnRow>(session.Proc("core.usp_CnCode_ListActive", null, ct)).ConfigureAwait(false)];

    public Task<int> CreateImportBatchAsync(short year, byte sourceKind, string fileName, string nomenclatures, IReadOnlyList<NomenclatureProposal> lines,
        int userId, CancellationToken ct)
    {
        var table = Tvp.Create(("Nomenclature", typeof(string)), ("ChangeKind", typeof(byte)), ("Key", typeof(string)), ("Code", typeof(string)),
            ("Kind", typeof(byte)), ("ParentKey", typeof(string)), ("DashLevel", typeof(byte)), ("SortOrder", typeof(int)),
            ("OldNameRo", typeof(string)), ("NewNameRo", typeof(string)), ("NewNameEn", typeof(string)), ("OldSupplementaryUom", typeof(string)),
            ("NewSupplementaryUom", typeof(string)), ("OldParentKey", typeof(string)), ("Replacements", typeof(string)),
            ("ReplacementCode", typeof(string)));
        foreach (var l in lines)
        {
            table.AddRow(l.Nomenclature, l.ChangeKind, l.Key, l.Code, l.Kind, l.ParentKey, l.DashLevel, l.SortOrder, l.OldNameRo,
                l.NewNameRo, l.NewNameEn, l.OldSupplementaryUom, l.NewSupplementaryUom, l.OldParentKey, l.Replacements,
                l.ReplacementCode);
        }

        var parameters = new DynamicParameters(new { Year = year, SourceKind = sourceKind, FileName = fileName, Nomenclatures = nomenclatures, UserId = userId });
        parameters.Add("Lines", table.AsTableValuedParameter("core.NomenclatureImportLineList"));
        return session.Connection.ExecuteScalarAsync<int>(session.Proc("core.usp_NomenclatureImport_Create", parameters, ct, 300));
    }

    public async Task<NomenclatureImportBatchDto?> GetImportBatchAsync(int batchId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("core.usp_NomenclatureImport_Get", new { BatchId = batchId }, ct, 300))
            .ConfigureAwait(false);
        var batch = await grid.ReadSingleOrDefaultAsync<BatchRow>().ConfigureAwait(false);
        if (batch is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<NomenclatureImportLineDto>().ConfigureAwait(false)).ToList();
        return new NomenclatureImportBatchDto(batch.Id, batch.Year, batch.SourceKind, batch.FileName, batch.Nomenclatures, batch.Status, batch.CreatedAt, lines);
    }

    public Task<int> DecideImportLinesAsync(DecideNomenclatureImport request, int userId, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<int>(session.Proc("core.usp_NomenclatureImport_Decide", new
        {
            request.BatchId, request.LineId, request.Nomenclature, request.ChangeKind, request.Decision, request.Reason, request.ReplacementCode,
            request.ReviewItems, UserId = userId,
        }, ct));

    public Task ApplyImportAsync(int batchId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_NomenclatureImport_Apply", new { BatchId = batchId, UserId = userId }, ct, 300));

    public Task<int> SetVariantCnCodeAsync(int variantId, string? cnCode, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(session.Proc("core.usp_ItemVariant_SetCnCode", new { VariantId = variantId, CnCode = cnCode, UserId = userId }, ct));

    public async Task<IReadOnlyList<CnReviewRowDto>> ListCnReviewAsync(int userId, int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<CnReviewRowDto>(session.Proc("core.usp_CnCode_ReviewList", new { UserId = userId, CompanyId = companyId }, ct))
            .ConfigureAwait(false)];

    public async Task<IReadOnlyDictionary<int, EffectiveCnCode>> GetEffectiveCnCodesAsync(IReadOnlyCollection<int> variantIds, CancellationToken ct)
    {
        var parameters = new DynamicParameters();
        parameters.Add("VariantIds", Tvp.Ids(variantIds, "core.IdList"));
        return (await session.Connection.QueryAsync<EffectiveRow>(session.Proc("core.usp_CnCode_Effective", parameters, ct)).ConfigureAwait(false))
            .ToDictionary(r => r.VariantId, r => new EffectiveCnCode(r.CnCode, r.IsValid, r.SupplementaryUom));
    }

    public Task<bool> IsValidCnCodeAsync(string code, DateOnly date, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<bool>(session.Proc("core.usp_CnCode_IsValid", new { Code = code, Date = date.ToDateTime(TimeOnly.MinValue) }, ct));

    public async Task<CnCodeAtDate?> GetCnCodeAtDateAsync(string code, DateOnly date, CancellationToken ct) =>
        (await session.Connection.QueryAsync<AtDateRow>(session.Proc("core.usp_CnCode_AtDate", new { Code = code, Date = date.ToDateTime(TimeOnly.MinValue) }, ct))
            .ConfigureAwait(false))
            .Select(r => new CnCodeAtDate(r.Code, r.NameRo, r.NameEn, r.SupplementaryUom, DateOnly.FromDateTime(r.ValidFrom),
                r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null))
            .FirstOrDefault();

    public async Task<DeliveryTermInfo?> GetDeliveryTermAsync(string code, CancellationToken ct) =>
        (await GetTradeNomenclaturesAsync(ct).ConfigureAwait(false)).DeliveryTerms.Where(t => t.Code == code)
            .Select(t => new DeliveryTermInfo(t.Code, t.MainCarriagePaidBySeller, t.InsurancePaidBySeller, t.IsActive)).FirstOrDefault();

    private sealed record CnRow(string Key, string? Code, byte Kind, string? ParentKey, byte? DashLevel, string NameRo, string NameEn, string? SupplementaryUom,
        DateTime ValidFrom, DateTime? ValidTo, bool HasChildren);

    private sealed record VersionRow(string? Code, string NameRo, string NameEn, string? SupplementaryUom, DateTime ValidFrom, DateTime? ValidTo,
        short SourceVersion);

    private sealed record AtDateRow(string Code, string NameRo, string NameEn, string? SupplementaryUom, DateTime ValidFrom, DateTime? ValidTo);

    private sealed record BatchRow(int Id, short Year, byte SourceKind, string FileName, string Nomenclatures, byte Status, DateTime CreatedAt);

    private sealed record EffectiveRow(int VariantId, string? CnCode, bool IsValid, string? SupplementaryUom);
}
