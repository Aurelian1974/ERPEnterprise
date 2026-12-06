using System.Data;
using Dapper;
using Erp.Core.Application.Reports;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Reports;

/// <summary>Vizualizarile salvate prin procedurile core.usp_ReportView_* (NET-06), in tranzactia cererii.</summary>
public sealed class ReportViewStore(IDbSession session) : IReportViewStore
{
    public async Task<IReadOnlyList<ReportViewDto>> ListAsync(int userId, int companyId, string? reportCode, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<Row>(Command("core.usp_ReportView_List", new { UserId = userId, CompanyId = companyId, ReportCode = reportCode }, ct))
            .ConfigureAwait(false)).Select(r => new ReportViewDto(r.Id, r.ReportCode, r.Name, r.FiltersJson, r.ColumnsJson, r.SortJson, r.SharedWithRoleId, r.IsDefault,
                r.IsOwner, r.OwnerName, Convert.ToBase64String(r.RowVersion)))];

    public Task<int> SaveAsync(int userId, int companyId, SaveReportView view, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("core.usp_ReportView_Save", new
        {
            UserId = userId, CompanyId = companyId, view.Id, view.ReportCode, view.Name, view.FiltersJson, view.ColumnsJson, view.SortJson, view.SharedWithRoleId,
            view.IsDefault, RowVersion = view.RowVersion is null ? null : Convert.FromBase64String(view.RowVersion),
        }, ct));

    public Task DeleteAsync(int userId, int companyId, int id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("core.usp_ReportView_Delete", new { UserId = userId, CompanyId = companyId, Id = id }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Row(int Id, string ReportCode, string Name, string? FiltersJson, string? ColumnsJson, string? SortJson, int? SharedWithRoleId, bool IsDefault,
        bool IsOwner, string OwnerName, byte[] RowVersion);
}
