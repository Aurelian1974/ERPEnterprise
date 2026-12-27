using Dapper;
using Erp.Core.Application.Organization;
using Erp.Core.Application.Reports;
using Erp.Core.Contracts;
using Erp.Data;

namespace Erp.Core.Infrastructure.Reports;

/// <summary>Vizualizarile salvate prin procedurile core.usp_ReportView_* (NET-06), in tranzactia cererii.</summary>
public sealed class ReportViewStore(IDbSession session) : IReportViewStore
{
    public async Task<IReadOnlyList<ReportViewDto>> ListAsync(int userId, int companyId, string? reportCode, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<Row>(session.Proc("core.usp_ReportView_List", new { UserId = userId, CompanyId = companyId, ReportCode = reportCode }, ct))
            .ConfigureAwait(false)).Select(r => new ReportViewDto(r.Id, r.ReportCode, r.Name, r.FiltersJson, r.ColumnsJson, r.SortJson, r.SharedWithRoleId, r.IsDefault,
                r.IsOwner, r.OwnerName, Convert.ToBase64String(r.RowVersion)))];

    public async Task<ReportViewSaved> SaveAsync(int userId, int companyId, SaveReportView view, CancellationToken ct)
    {
        var saved = await session.Connection.QuerySingleAsync<SavedRow>(session.Proc("core.usp_ReportView_Save", new
        {
            UserId = userId, CompanyId = companyId, view.Id, view.ReportCode, view.Name, view.FiltersJson, view.ColumnsJson, view.SortJson, view.SharedWithRoleId,
            view.IsDefault, RowVersion = view.RowVersion is null ? null : Convert.FromBase64String(view.RowVersion),
        }, ct)).ConfigureAwait(false);
        return new ReportViewSaved(saved.Id, saved.RowVersion,
            saved is { FormerDefaultId: { } former, FormerDefaultRowVersion: { } version } ? new SavedEntity(former, version) : null);
    }

    public Task DeleteAsync(int userId, int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("core.usp_ReportView_Delete", new { UserId = userId, CompanyId = companyId, Id = id }, ct));

    private sealed record SavedRow(int Id, byte[] RowVersion, int? FormerDefaultId, byte[]? FormerDefaultRowVersion);

    private sealed record Row(int Id, string ReportCode, string Name, string? FiltersJson, string? ColumnsJson, string? SortJson, int? SharedWithRoleId, bool IsDefault,
        bool IsOwner, string OwnerName, byte[] RowVersion);
}
