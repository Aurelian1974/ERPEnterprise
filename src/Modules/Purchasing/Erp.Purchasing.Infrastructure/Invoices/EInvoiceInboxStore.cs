using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Infrastructure.Invoices;

/// <summary>Inbox-ul e-Factura prin purch.usp_EInvoiceInbox_* (A5 3.1, 7).</summary>
public sealed class EInvoiceInboxStore(IDbSession session) : IEInvoiceInboxStore
{
    public async Task<(long Id, bool Duplicate)> InsertAsync(int companyId, UblFile file, UblInvoice invoice, int userId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<InsertedRow>(session.Proc("purch.usp_EInvoiceInbox_Insert", new
        {
            CompanyId = companyId, SpvIndexNo = file.IndexNo, invoice.SupplierFiscalCode, invoice.SupplierName, invoice.InvoiceNo,
            IssueDate = invoice.IssueDate, DueDate = invoice.DueDate, invoice.InvoiceTypeCode, invoice.CurrencyCode,
            invoice.NetAmount, invoice.VatAmount, invoice.TotalAmount, invoice.OrderReference, invoice.DespatchReference, invoice.BillingReference, file.Xml,
            Lines = JsonSerializer.Serialize(invoice.Lines), ActorId = userId,
        }, ct)).ConfigureAwait(false);
        return (row.Id, row.Duplicate);
    }

    public async Task<IReadOnlyList<InboxItemRow>> ListAsync(int companyId, InboxStatus? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<HeaderRow>(session.Proc("purch.usp_EInvoiceInbox_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status,
        }, ct)).ConfigureAwait(false)).Select(Row)];

    public Task<InboxItemDetail?> GetAsync(int companyId, long id, CancellationToken ct) => ReadAsync(companyId, id, false, ct);

    public Task<InboxItemDetail?> GetForUpdateAsync(int companyId, long id, CancellationToken ct) => ReadAsync(companyId, id, true, ct);

    private async Task<InboxItemDetail?> ReadAsync(int companyId, long id, bool forUpdate, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(session.Proc("purch.usp_EInvoiceInbox_Get",
            new { CompanyId = companyId, Id = id, ForUpdate = forUpdate }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<DetailRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<InboxLineDto>().ConfigureAwait(false)).ToList();
        return h is null
            ? null
            : new InboxItemDetail(Row(h.ToHeader()), h.OrderReference, h.DespatchReference, h.BillingReference, h.NetAmount, h.VatAmount,
                h.DueDate, h.StatusReason, h.RememberMatches, h.CanReceive, lines);
    }

    public async Task<(int? PartnerId, long? InvoiceId)> LookupAsync(int companyId, string? fiscalCode, int? partnerId, string invoiceNo, SupplierInvoiceKind kind,
        CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<LookupRow>(session.Proc("purch.usp_EInvoiceInbox_Lookup", new
        {
            CompanyId = companyId, FiscalCode = fiscalCode, PartnerId = partnerId, InvoiceNo = invoiceNo, DocKind = (byte)kind,
        }, ct)).ConfigureAwait(false);
        return (row.PartnerId, row.InvoiceId);
    }

    public Task SaveMatchAsync(int companyId, long id, int? partnerId, InboxStatus status, IReadOnlyList<InboxLineMatch> lines, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_EInvoiceInbox_SaveMatch", new
        {
            CompanyId = companyId, Id = id, PartnerId = partnerId, Status = (byte)status, Lines = JsonSerializer.Serialize(lines), ActorId = userId,
        }, ct));

    public async Task<IReadOnlyList<InboxSourceProposal>> ProposeSourcesAsync(int companyId, long id, int partnerId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<InboxSourceProposal>(session.Proc("purch.usp_EInvoiceInbox_ProposeSources", new
        {
            CompanyId = companyId, Id = id, PartnerId = partnerId,
        }, ct)).ConfigureAwait(false)];

    public Task SetStatusAsync(int companyId, long id, InboxStatus status, string? reason, long? invoiceId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("purch.usp_EInvoiceInbox_SetStatus", new
        {
            CompanyId = companyId, Id = id, Status = (byte)status, Reason = reason, InvoiceId = invoiceId, ActorId = userId,
        }, ct));

    public async Task<IReadOnlyList<long>> ReopenForInvoiceAsync(int companyId, long invoiceId, int userId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<long>(session.Proc("purch.usp_EInvoiceInbox_ReopenByInvoice", new { CompanyId = companyId, InvoiceId = invoiceId, ActorId = userId }, ct))
            .ConfigureAwait(false)];

    public async Task<IReadOnlyList<EInvoiceVatRate>> GetVatRatesAsync(CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<EInvoiceVatRate>(session.Sql("SELECT Id, [Percent], Category, ValidFrom, ValidTo FROM core.VatRate", null, ct))
            .ConfigureAwait(false)];

    private static InboxItemRow Row(HeaderRow r) =>
        new(r.Id, r.SpvIndexNo, r.InvoiceNo, r.IssueDate, r.SupplierFiscalCode, r.SupplierName, r.PartnerId, r.PartnerName, r.CurrencyCode.Trim(),
            r.TotalAmount, r.InvoiceTypeCode.Trim(), (InboxStatus)r.Status, r.InvoiceId, r.InvoiceNumber, r.ReceivedAt);

    private sealed record InsertedRow(long Id, bool Duplicate);

    private sealed record LookupRow(int? PartnerId, long? InvoiceId);

    private sealed record HeaderRow(long Id, string SpvIndexNo, string InvoiceNo, DateOnly IssueDate, string? SupplierFiscalCode, string? SupplierName, int? PartnerId,
        string? PartnerName, string CurrencyCode, decimal TotalAmount, string InvoiceTypeCode, byte Status, long? InvoiceId, string? InvoiceNumber, DateTime ReceivedAt);

    private sealed record DetailRow(long Id, string SpvIndexNo, string InvoiceNo, DateOnly IssueDate, string? SupplierFiscalCode, string? SupplierName, int? PartnerId,
        string? PartnerName, string CurrencyCode, decimal TotalAmount, string InvoiceTypeCode, byte Status, long? InvoiceId, string? InvoiceNumber, DateTime ReceivedAt,
        string? OrderReference, string? DespatchReference, string? BillingReference, decimal NetAmount, decimal VatAmount, DateOnly? DueDate, string? StatusReason,
        byte[] RowVersion, bool RememberMatches, bool CanReceive)
    {
        public HeaderRow ToHeader() => new(Id, SpvIndexNo, InvoiceNo, IssueDate, SupplierFiscalCode, SupplierName, PartnerId, PartnerName, CurrencyCode, TotalAmount,
            InvoiceTypeCode, Status, InvoiceId, InvoiceNumber, ReceivedAt);
    }
}
