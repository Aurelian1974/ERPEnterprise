using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Counts;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Counts;

/// <summary>Diferentele, rezolvarile, validarea si inchiderea inventarului (fa.usp_AssetCount_Differences/Resolve/Validate/Close; pasul M7.3).</summary>
public sealed class AssetCountResolutionStore(IDbSession session) : IAssetCountResolutionStore
{
    public async Task<IReadOnlyList<AssetCountDifferenceData>> DifferencesAsync(int companyId, long id, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AssetCountDifferenceData>(Command("fa.usp_AssetCount_Differences", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false)];

    public async Task<byte[]> ResolveAsync(int companyId, int userId, long id, IReadOnlyList<AssetCountResolutionInput> resolutions, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("AssetCountLineId", typeof(long));
        table.Columns.Add("AssetCountScanId", typeof(long));
        table.Columns.Add("DifferenceKind", typeof(byte));
        table.Columns.Add("ResolutionKind", typeof(byte));
        table.Columns.Add("ChargeEmployeeId", typeof(int));
        table.Columns.Add("ChargeAmount", typeof(decimal));
        table.Columns.Add("FairValue", typeof(decimal));
        table.Columns.Add("AssetGroupId", typeof(int));
        table.Columns.Add("Reason", typeof(string));
        foreach (var r in resolutions)
        {
            table.Rows.Add(Db(r.AssetCountLineId), Db(r.AssetCountScanId), r.DifferenceKind, r.ResolutionKind, Db(r.ChargeEmployeeId), Db(r.ChargeAmount),
                Db(r.FairValue), Db(r.AssetGroupId), Db(r.Reason));
        }

        return await session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_AssetCount_Resolve",
            new { CompanyId = companyId, UserId = userId, Id = id, Resolutions = table.AsTableValuedParameter("fa.AssetCountResolutionList") }, ct))
            .ConfigureAwait(false);
    }

    public async Task<(IReadOnlyList<AssetCountResolutionToGenerate> ToGenerate, byte[] RowVersion)> ValidateAsync(int companyId, int userId, long id,
        byte[] rowVersion, string? unfinishedReason, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetCount_Validate",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, UnfinishedReason = unfinishedReason }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<AssetCountResolutionToGenerate>().ConfigureAwait(false)).ToList();
        var version = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return (rows, version);
    }

    public Task LinkAsync(int companyId, long id, IReadOnlyList<AssetCountDocumentLink> links, CancellationToken ct)
    {
        if (links.Count == 0)
        {
            return Task.CompletedTask;
        }

        var table = new DataTable();
        table.Columns.Add("ResolutionId", typeof(long));
        table.Columns.Add("DocumentType", typeof(string));
        table.Columns.Add("DocumentId", typeof(long));
        foreach (var l in links)
        {
            table.Rows.Add(l.ResolutionId, l.DocumentType, l.DocumentId);
        }

        return session.Connection.ExecuteAsync(Command("fa.usp_AssetCount_LinkDocuments",
            new { CompanyId = companyId, Id = id, Links = table.AsTableValuedParameter("fa.AssetCountDocumentLinkList") }, ct));
    }

    public Task<byte[]> CloseAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_AssetCount_Close",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct));

    public async Task<IReadOnlyList<AssetCountAccountRowDto>> ResultAsync(int companyId, long id, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AssetCountAccountRowDto>(Command("fa.usp_AssetCount_Result", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false)];

    public Task<AssetCountYearStatus> YearStatusAsync(int companyId, int year, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<AssetCountYearStatus>(Command("fa.usp_AssetCount_YearStatus", new { CompanyId = companyId, Year = year }, ct));

    private static object Db(object? value) => value ?? DBNull.Value;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);
}

/// <summary>Rezultatul inventarului pe conturi pentru registrul-inventar al Finantelor (02.15 M7 6; pasul M7.3), in firma curenta.</summary>
public sealed class AssetCountResultQuery(IAssetCountResolutionStore store, ICurrentContext context) : IAssetCountResultQuery
{
    public Task<IReadOnlyList<AssetCountAccountRowDto>> GetByAccountAsync(long assetCountId, CancellationToken ct) =>
        store.ResultAsync(context.CompanyId, assetCountId, ct);
}
