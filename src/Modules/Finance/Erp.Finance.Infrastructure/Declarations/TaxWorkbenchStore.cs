using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Domain;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Detaliile ecranelor de declaratii (C4.7b) prin fin.usp_TaxCalendar_Group, fin.usp_TaxReturn_RowDocuments, fin.usp_PostingQueue_Waiting, fin.usp_GlAccount_TaxTreatments, _SetTaxTreatment.</summary>
public sealed class TaxWorkbenchStore(IDbSession session) : ITaxWorkbenchStore
{
    public async Task<IReadOnlyList<GroupTaxCalendarItemDto>> GroupCalendarAsync(int userId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<CalendarRow>(Command("fin.usp_TaxCalendar_Group", new { UserId = userId, From = Day(from), To = Day(to) }, ct))
            .ConfigureAwait(false))
        .Select(r => new GroupTaxCalendarItemDto(r.CompanyId, r.CompanyCode, r.CompanyName, r.FormCode, r.FormName, DateOnly.FromDateTime(r.PeriodFrom),
            DateOnly.FromDateTime(r.PeriodTo), DateOnly.FromDateTime(r.DueDate), r.ReturnId, r.Status, r.NeedsReview, r.AmountDue is { } a ? Money.Format(a) : null))
        .ToList();

    public async Task<IReadOnlyList<TaxRowDocumentDto>> RowDocumentsAsync(int companyId, int returnId, string rowCode, CancellationToken ct) =>
        (await session.Connection.QueryAsync<DocumentRow>(Command("fin.usp_TaxReturn_RowDocuments", new { CompanyId = companyId, ReturnId = returnId, RowCode = rowCode },
            ct)).ConfigureAwait(false))
        .Select(r => new TaxRowDocumentDto(r.EntryId, JournalEntryNumbers.Display(r.JournalCode, r.EntryNumber) ?? string.Empty, r.SourceDocumentType, r.DocumentNumber,
            DateOnly.FromDateTime(r.DocumentDate), r.PartnerName, r.PartnerFiscalCode, r.OperationTypeCode, Money.Format(r.BaseRon), Money.Format(r.VatRon)))
        .ToList();

    public async Task<IReadOnlyList<WaitingDocumentDto>> WaitingDocumentsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<WaitingRow>(Command("fin.usp_PostingQueue_Waiting", new { CompanyId = companyId, From = Day(from), To = Day(to) }, ct))
            .ConfigureAwait(false))
        .Select(r => new WaitingDocumentDto(r.Id, r.EventType, r.SourceDocumentType, r.SourceDocumentId, r.SourceDocumentNumber, DateOnly.FromDateTime(r.AccountingDate)))
        .ToList();

    public async Task<IReadOnlyList<TaxTreatmentAccountDto>> TreatmentAccountsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<TaxTreatmentAccountDto>(Command("fin.usp_GlAccount_TaxTreatments", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false)).ToList();

    public Task<byte[]> SetTreatmentAsync(int companyId, int accountId, byte treatment, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fin.usp_GlAccount_SetTaxTreatment", new
        {
            CompanyId = companyId, Id = accountId, TaxTreatment = treatment, RowVersion = rowVersion, UserId = userId,
        }, ct));

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private CommandDefinition Command(string name, object? parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record CalendarRow(int CompanyId, string CompanyCode, string CompanyName, string FormCode, string FormName, DateTime PeriodFrom, DateTime PeriodTo,
        DateTime DueDate, int? ReturnId, byte? Status, bool NeedsReview, decimal? AmountDue);

    private sealed record DocumentRow(long EntryId, int? EntryNumber, string JournalCode, string SourceDocumentType, string DocumentNumber, DateTime DocumentDate,
        string? PartnerName, string? PartnerFiscalCode, string OperationTypeCode, decimal BaseRon, decimal VatRon);

    private sealed record WaitingRow(long Id, string EventType, string? SourceDocumentType, long? SourceDocumentId, string? SourceDocumentNumber, DateTime AccountingDate);
}
