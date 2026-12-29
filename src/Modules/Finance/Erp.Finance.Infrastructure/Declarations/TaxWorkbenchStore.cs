using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Domain;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Detaliile ecranelor de declaratii (C4.7b) prin fin.usp_TaxCalendar_Group, fin.usp_TaxReturn_RowDocuments, fin.usp_PostingQueue_Waiting, fin.usp_GlAccount_TaxTreatments, _SetTaxTreatment.</summary>
public sealed class TaxWorkbenchStore(IDbSession session) : ITaxWorkbenchStore
{
    public async Task<IReadOnlyList<GroupTaxCalendarItemDto>> GroupCalendarAsync(int userId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<CalendarRow>(session.Proc("fin.usp_TaxCalendar_Group", new { UserId = userId, From = from, To = to }, ct))
            .ConfigureAwait(false))
        .Select(r => new GroupTaxCalendarItemDto(r.CompanyId, r.CompanyCode, r.CompanyName, r.FormCode, r.FormName, r.PeriodFrom,
            r.PeriodTo, r.DueDate, r.ReturnId, r.Status, r.NeedsReview, r.AmountDue is { } a ? Money.Format(a) : null))
        .ToList();

    public async Task<IReadOnlyList<TaxRowDocumentDto>> RowDocumentsAsync(int companyId, int returnId, string rowCode, CancellationToken ct) =>
        (await session.Connection.QueryAsync<DocumentRow>(session.Proc("fin.usp_TaxReturn_RowDocuments", new { CompanyId = companyId, ReturnId = returnId, RowCode = rowCode },
            ct)).ConfigureAwait(false))
        .Select(r => new TaxRowDocumentDto(r.EntryId, r.JournalCode is { } journal ? JournalEntryNumbers.Display(journal, r.EntryNumber) : null, r.SourceDocumentType, r.DocumentNumber,
            r.DocumentDate, r.PartnerName, r.PartnerFiscalCode, r.OperationTypeCode, Money.Format(r.BaseRon), Money.Format(r.VatRon)))
        .ToList();

    public async Task<IReadOnlyList<WaitingDocumentDto>> WaitingDocumentsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<WaitingRow>(session.Proc("fin.usp_PostingQueue_Waiting", new { CompanyId = companyId, From = from, To = to }, ct))
            .ConfigureAwait(false))
        .Select(r => new WaitingDocumentDto(r.Id, r.EventType, r.SourceDocumentType, r.SourceDocumentId, r.SourceDocumentNumber, r.AccountingDate))
        .ToList();

    public async Task<IReadOnlyList<TaxTreatmentAccountDto>> TreatmentAccountsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<TaxTreatmentAccountDto>(session.Proc("fin.usp_GlAccount_TaxTreatments", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false)).ToList();

    public Task<byte[]> SetTreatmentAsync(int companyId, int accountId, byte treatment, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(session.Proc("fin.usp_GlAccount_SetTaxTreatment", new
        {
            CompanyId = companyId, Id = accountId, TaxTreatment = treatment, RowVersion = rowVersion, UserId = userId,
        }, ct));

    private sealed record CalendarRow(int CompanyId, string CompanyCode, string CompanyName, string FormCode, string FormName, DateOnly PeriodFrom, DateOnly PeriodTo,
        DateOnly DueDate, int? ReturnId, byte? Status, bool NeedsReview, decimal? AmountDue);

    private sealed record DocumentRow(long? EntryId, int? EntryNumber, string? JournalCode, string SourceDocumentType, string DocumentNumber, DateOnly DocumentDate,
        string? PartnerName, string? PartnerFiscalCode, string OperationTypeCode, decimal BaseRon, decimal VatRon);

    private sealed record WaitingRow(long Id, string EventType, string? SourceDocumentType, long? SourceDocumentId, string? SourceDocumentNumber, DateOnly AccountingDate);
}
