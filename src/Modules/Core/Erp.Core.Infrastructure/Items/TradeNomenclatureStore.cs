using System.Data;
using Dapper;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Items;

/// <summary>Nomenclatoarele INS si loturile lor de import prin procedurile core.usp_* (NET-06), pe conexiunea si tranzactia cererii.</summary>
public sealed class TradeNomenclatureStore(IDbSession session) : ITradeNomenclatureStore, ITradeNomenclatureQuery
{
    public async Task<IReadOnlyList<CnCodeDto>> SearchCnAsync(string? query, string? parentKey, bool onlyNc8, int top, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<CnRow>(Command("core.usp_CnCode_Search",
                new { Query = query, ParentKey = parentKey, OnlyNc8 = onlyNc8, Top = top }, ct)).ConfigureAwait(false))
            .Select(r => new CnCodeDto(r.Key, r.Code, r.Kind, r.ParentKey, r.DashLevel, r.NameRo, r.NameEn, r.SupplementaryUom,
                DateOnly.FromDateTime(r.ValidFrom), r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, r.HasChildren))];

    public async Task<IReadOnlyList<CnCodeVersionDto>> GetCnHistoryAsync(string key, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<VersionRow>(Command("core.usp_CnCode_History", new { Key = key }, ct)).ConfigureAwait(false))
            .Select(r => new CnCodeVersionDto(r.Code, r.NameRo, r.NameEn, r.SupplementaryUom, DateOnly.FromDateTime(r.ValidFrom),
                r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, r.SourceVersion))];

    public async Task<TradeNomenclaturesDto> GetTradeNomenclaturesAsync(CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_TradeNomenclature_List", null, ct)).ConfigureAwait(false);
        var terms = (await grid.ReadAsync<DeliveryTermDto>().ConfigureAwait(false)).ToList();
        var natures = (await grid.ReadAsync<TradeCodeDto>().ConfigureAwait(false)).ToList();
        var modes = (await grid.ReadAsync<TradeCodeDto>().ConfigureAwait(false)).ToList();
        return new TradeNomenclaturesDto(terms, natures, modes);
    }

    public Task SaveDeliveryTermFlagsAsync(string code, bool mainCarriage, bool insurance, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_DeliveryTerm_SaveFlags",
            new { Code = code, MainCarriagePaidBySeller = mainCarriage, InsurancePaidBySeller = insurance, UserId = userId }, ct));

    public async Task<IReadOnlyList<InsCnRow>> ListActiveCnAsync(CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<InsCnRow>(Command("core.usp_CnCode_ListActive", null, ct)).ConfigureAwait(false)];

    public Task<int> CreateImportBatchAsync(short year, byte sourceKind, string fileName, string nomenclatures, IReadOnlyList<NomenclatureProposal> lines,
        int userId, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("Nomenclature", typeof(string));
        table.Columns.Add("ChangeKind", typeof(byte));
        table.Columns.Add("Key", typeof(string));
        table.Columns.Add("Code", typeof(string));
        table.Columns.Add("Kind", typeof(byte));
        table.Columns.Add("ParentKey", typeof(string));
        table.Columns.Add("DashLevel", typeof(byte));
        table.Columns.Add("SortOrder", typeof(int));
        table.Columns.Add("OldNameRo", typeof(string));
        table.Columns.Add("NewNameRo", typeof(string));
        table.Columns.Add("NewNameEn", typeof(string));
        table.Columns.Add("OldSupplementaryUom", typeof(string));
        table.Columns.Add("NewSupplementaryUom", typeof(string));
        table.Columns.Add("OldParentKey", typeof(string));
        table.Columns.Add("Replacements", typeof(string));
        table.Columns.Add("ReplacementCode", typeof(string));
        foreach (var l in lines)
        {
            table.Rows.Add(l.Nomenclature, l.ChangeKind, l.Key, Db(l.Code), Db(l.Kind), Db(l.ParentKey), Db(l.DashLevel), Db(l.SortOrder), Db(l.OldNameRo),
                Db(l.NewNameRo), Db(l.NewNameEn), Db(l.OldSupplementaryUom), Db(l.NewSupplementaryUom), Db(l.OldParentKey), Db(l.Replacements),
                Db(l.ReplacementCode));
        }

        var parameters = new DynamicParameters(new { Year = year, SourceKind = sourceKind, FileName = fileName, Nomenclatures = nomenclatures, UserId = userId });
        parameters.Add("Lines", table.AsTableValuedParameter("core.NomenclatureImportLineList"));
        return session.Connection.ExecuteScalarAsync<int>(Command("core.usp_NomenclatureImport_Create", parameters, ct, 300));
    }

    public async Task<NomenclatureImportBatchDto?> GetImportBatchAsync(int batchId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("core.usp_NomenclatureImport_Get", new { BatchId = batchId }, ct, 300))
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
        session.Connection.ExecuteScalarAsync<int>(Command("core.usp_NomenclatureImport_Decide", new
        {
            request.BatchId, request.LineId, request.Nomenclature, request.ChangeKind, request.Decision, request.Reason, request.ReplacementCode,
            request.ReviewItems, UserId = userId,
        }, ct));

    public Task ApplyImportAsync(int batchId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_NomenclatureImport_Apply", new { BatchId = batchId, UserId = userId }, ct, 300));

    public Task<int> SetVariantCnCodeAsync(int variantId, string? cnCode, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("core.usp_ItemVariant_SetCnCode", new { VariantId = variantId, CnCode = cnCode, UserId = userId }, ct));

    public async Task<IReadOnlyList<CnReviewRowDto>> ListCnReviewAsync(int userId, int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<CnReviewRowDto>(Command("core.usp_CnCode_ReviewList", new { UserId = userId, CompanyId = companyId }, ct))
            .ConfigureAwait(false)];

    public async Task<IReadOnlyDictionary<int, EffectiveCnCode>> GetEffectiveCnCodesAsync(IReadOnlyCollection<int> variantIds, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        foreach (var id in variantIds.Distinct())
        {
            table.Rows.Add(id);
        }

        var parameters = new DynamicParameters();
        parameters.Add("VariantIds", table.AsTableValuedParameter("core.IdList"));
        return (await session.Connection.QueryAsync<EffectiveRow>(Command("core.usp_CnCode_Effective", parameters, ct)).ConfigureAwait(false))
            .ToDictionary(r => r.VariantId, r => new EffectiveCnCode(r.CnCode, r.IsValid, r.SupplementaryUom));
    }

    public Task<bool> IsValidCnCodeAsync(string code, DateOnly date, CancellationToken ct) =>
        session.Connection.ExecuteScalarAsync<bool>(Command("core.usp_CnCode_IsValid", new { Code = code, Date = date.ToDateTime(TimeOnly.MinValue) }, ct));

    public async Task<CnCodeAtDate?> GetCnCodeAtDateAsync(string code, DateOnly date, CancellationToken ct) =>
        (await session.Connection.QueryAsync<AtDateRow>(Command("core.usp_CnCode_AtDate", new { Code = code, Date = date.ToDateTime(TimeOnly.MinValue) }, ct))
            .ConfigureAwait(false))
            .Select(r => new CnCodeAtDate(r.Code, r.NameRo, r.NameEn, r.SupplementaryUom, DateOnly.FromDateTime(r.ValidFrom),
                r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null))
            .FirstOrDefault();

    public async Task<DeliveryTermInfo?> GetDeliveryTermAsync(string code, CancellationToken ct) =>
        (await GetTradeNomenclaturesAsync(ct).ConfigureAwait(false)).DeliveryTerms.Where(t => t.Code == code)
            .Select(t => new DeliveryTermInfo(t.Code, t.MainCarriagePaidBySeller, t.InsurancePaidBySeller, t.IsActive)).FirstOrDefault();

    private static object Db(object? value) => value ?? DBNull.Value;

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct, int? timeout = null) =>
        new(procedure, parameters, session.Transaction, timeout, CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record CnRow(string Key, string? Code, byte Kind, string? ParentKey, byte? DashLevel, string NameRo, string NameEn, string? SupplementaryUom,
        DateTime ValidFrom, DateTime? ValidTo, bool HasChildren);

    private sealed record VersionRow(string? Code, string NameRo, string NameEn, string? SupplementaryUom, DateTime ValidFrom, DateTime? ValidTo,
        short SourceVersion);

    private sealed record AtDateRow(string Code, string NameRo, string NameEn, string? SupplementaryUom, DateTime ValidFrom, DateTime? ValidTo);

    private sealed record BatchRow(int Id, short Year, byte SourceKind, string FileName, string Nomenclatures, byte Status, DateTime CreatedAt);

    private sealed record EffectiveRow(int VariantId, string? CnCode, bool IsValid, string? SupplementaryUom);
}
