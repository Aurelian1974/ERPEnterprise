using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Periods;
using Erp.Finance.Domain;

namespace Erp.Finance.Infrastructure.Periods;

/// <summary>Repartizarile profitului prin fin.usp_ProfitAppropriation_Data, _Save, _SetAttachment, _List (Fin 1.27).</summary>
public sealed class ProfitAppropriationStore(IDbSession session) : IProfitAppropriationStore
{
    public async Task<ProfitAppropriationData> DataAsync(int companyId, int year, DateOnly decisionDate, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fin.usp_ProfitAppropriation_Data", new
        {
            CompanyId = companyId, Year = (short)year, DecisionDate = decisionDate.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false);
        var h = await grid.ReadSingleAsync<Header>().ConfigureAwait(false);
        var accounts = (await grid.ReadAsync<(int Id, string Code, bool IsPostable, bool IsActive)>().ConfigureAwait(false))
            .ToDictionary(a => a.Id, a => (a.Code, a.IsPostable, a.IsActive));
        return new ProfitAppropriationData(h.FiscalYearId, h.YearEnd is { } end ? DateOnly.FromDateTime(end) : null, h.YearStatus, h.RetainedAccountId, h.Available,
            accounts);
    }

    public Task<int> SaveAsync(int companyId, int fiscalYearId, DateOnly decisionDate, string decisionNumber, decimal amount, long entryId, int userId,
        CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("fin.usp_ProfitAppropriation_Save", new
        {
            CompanyId = companyId, FiscalYearId = fiscalYearId, DecisionDate = decisionDate.ToDateTime(TimeOnly.MinValue), DecisionNumber = decisionNumber,
            AmountRon = amount, EntryId = entryId, UserId = userId,
        }, ct));

    public Task SetAttachmentAsync(int companyId, int id, int attachmentId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_ProfitAppropriation_SetAttachment", new
        {
            CompanyId = companyId, Id = id, AttachmentId = attachmentId, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<ProfitAppropriationDto>> ListAsync(int companyId, int year, CancellationToken ct) =>
        (await session.Connection.QueryAsync<Row>(Command("fin.usp_ProfitAppropriation_List", new { CompanyId = companyId, Year = (short)year }, ct))
            .ConfigureAwait(false))
        .Select(r => new ProfitAppropriationDto(r.Id, DateOnly.FromDateTime(r.DecisionDate), r.DecisionNumber, Money.Format(r.AmountRon), r.EntryId, r.EntryNumber,
            r.EntryStatus, r.AttachmentId, r.AttachmentName)).ToList();

    private CommandDefinition Command(string name, object parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record Header(int? FiscalYearId, DateTime? YearEnd, byte? YearStatus, int? RetainedAccountId, decimal Available);

    private sealed record Row(int Id, DateTime DecisionDate, string DecisionNumber, decimal AmountRon, long EntryId, int? EntryNumber, byte EntryStatus,
        int? AttachmentId, string? AttachmentName, DateTime CreatedAt);
}
