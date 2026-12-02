using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Infrastructure.Invoices;

/// <summary>Inbox-ul e-Factura prin purch.usp_EInvoiceInbox_* (A5 3.1, 7).</summary>
public sealed class EInvoiceInboxStore(IDbSession session) : IEInvoiceInboxStore
{
    public async Task<(long Id, bool Duplicate)> InsertAsync(int companyId, UblFile file, UblInvoice invoice, int userId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<InsertedRow>(Command("purch.usp_EInvoiceInbox_Insert", new
        {
            CompanyId = companyId, SpvIndexNo = file.IndexNo, invoice.SupplierFiscalCode, invoice.SupplierName, invoice.InvoiceNo,
            IssueDate = invoice.IssueDate.ToDateTime(TimeOnly.MinValue), DueDate = invoice.DueDate?.ToDateTime(TimeOnly.MinValue), invoice.InvoiceTypeCode, invoice.CurrencyCode,
            invoice.NetAmount, invoice.VatAmount, invoice.TotalAmount, invoice.OrderReference, invoice.DespatchReference, invoice.BillingReference, file.Xml,
            Lines = JsonSerializer.Serialize(invoice.Lines), ActorId = userId,
        }, ct)).ConfigureAwait(false);
        return (row.Id, row.Duplicate);
    }

    public async Task<IReadOnlyList<InboxItemRow>> ListAsync(int companyId, InboxStatus? status, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<HeaderRow>(Command("purch.usp_EInvoiceInbox_List", new
        {
            CompanyId = companyId, Status = status is null ? (byte?)null : (byte)status,
        }, ct)).ConfigureAwait(false)).Select(Row)];

    public async Task<InboxItemDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_EInvoiceInbox_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var h = await sets.ReadSingleOrDefaultAsync<DetailRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<InboxLineDto>().ConfigureAwait(false)).ToList();
        return h is null
            ? null
            : new InboxItemDetail(Row(h.ToHeader()), h.OrderReference, h.DespatchReference, h.BillingReference, h.NetAmount, h.VatAmount,
                h.DueDate is { } due ? DateOnly.FromDateTime(due) : null, h.StatusReason, lines);
    }

    public async Task<(int? PartnerId, long? InvoiceId)> LookupAsync(int companyId, string? fiscalCode, int? partnerId, string invoiceNo, SupplierInvoiceKind kind,
        CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<LookupRow>(Command("purch.usp_EInvoiceInbox_Lookup", new
        {
            CompanyId = companyId, FiscalCode = fiscalCode, PartnerId = partnerId, InvoiceNo = invoiceNo, DocKind = (byte)kind,
        }, ct)).ConfigureAwait(false);
        return (row.PartnerId, row.InvoiceId);
    }

    public Task SaveMatchAsync(int companyId, long id, int? partnerId, InboxStatus status, IReadOnlyList<InboxLineMatch> lines, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_EInvoiceInbox_SaveMatch", new
        {
            CompanyId = companyId, Id = id, PartnerId = partnerId, Status = (byte)status, Lines = JsonSerializer.Serialize(lines), ActorId = userId,
        }, ct));

    public async Task<IReadOnlyList<InboxSourceProposal>> ProposeSourcesAsync(int companyId, long id, int partnerId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<InboxSourceProposal>(Command("purch.usp_EInvoiceInbox_ProposeSources", new
        {
            CompanyId = companyId, Id = id, PartnerId = partnerId,
        }, ct)).ConfigureAwait(false)];

    public Task SetStatusAsync(int companyId, long id, InboxStatus status, string? reason, long? invoiceId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_EInvoiceInbox_SetStatus", new
        {
            CompanyId = companyId, Id = id, Status = (byte)status, Reason = reason, InvoiceId = invoiceId, ActorId = userId,
        }, ct));

    public Task ReopenForInvoiceAsync(int companyId, long invoiceId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_EInvoiceInbox_ReopenByInvoice", new { CompanyId = companyId, InvoiceId = invoiceId, ActorId = userId }, ct));

    public Task<int?> FindVatRateIdAsync(decimal percent, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
            "SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] = @percent AND IsActive = 1 ORDER BY Id", new { percent }, session.Transaction, cancellationToken: ct));

    private static InboxItemRow Row(HeaderRow r) =>
        new(r.Id, r.SpvIndexNo, r.InvoiceNo, DateOnly.FromDateTime(r.IssueDate), r.SupplierFiscalCode, r.SupplierName, r.PartnerId, r.PartnerName, r.CurrencyCode.Trim(),
            r.TotalAmount, r.InvoiceTypeCode.Trim(), (InboxStatus)r.Status, r.InvoiceId, r.InvoiceNumber, r.ReceivedAt);

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record InsertedRow(long Id, bool Duplicate);

    private sealed record LookupRow(int? PartnerId, long? InvoiceId);

    private sealed record HeaderRow(long Id, string SpvIndexNo, string InvoiceNo, DateTime IssueDate, string? SupplierFiscalCode, string? SupplierName, int? PartnerId,
        string? PartnerName, string CurrencyCode, decimal TotalAmount, string InvoiceTypeCode, byte Status, long? InvoiceId, string? InvoiceNumber, DateTime ReceivedAt);

    private sealed record DetailRow(long Id, string SpvIndexNo, string InvoiceNo, DateTime IssueDate, string? SupplierFiscalCode, string? SupplierName, int? PartnerId,
        string? PartnerName, string CurrencyCode, decimal TotalAmount, string InvoiceTypeCode, byte Status, long? InvoiceId, string? InvoiceNumber, DateTime ReceivedAt,
        string? OrderReference, string? DespatchReference, string? BillingReference, decimal NetAmount, decimal VatAmount, DateTime? DueDate, string? StatusReason,
        byte[] RowVersion)
    {
        public HeaderRow ToHeader() => new(Id, SpvIndexNo, InvoiceNo, IssueDate, SupplierFiscalCode, SupplierName, PartnerId, PartnerName, CurrencyCode, TotalAmount,
            InvoiceTypeCode, Status, InvoiceId, InvoiceNumber, ReceivedAt);
    }
}
