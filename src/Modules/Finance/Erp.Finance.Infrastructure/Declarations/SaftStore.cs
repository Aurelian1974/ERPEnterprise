using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>Citirile D406 prin fin.usp_Saft_* (NET-06, paginate).</summary>
public sealed class SaftStore(IDbSession session) : ISaftStore
{
    public Task<SaftSummary> SummaryAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SaftSummary>(Command("fin.usp_Saft_Summary", Period(companyId, from, to), ct));

    public async Task<IReadOnlyList<SaftIssueDto>> CheckAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SaftIssueDto>(Command("fin.usp_Saft_Check", Period(companyId, from, to), ct)).ConfigureAwait(false)).ToList();

    public async Task<SaftMasterData> MasterDataAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fin.usp_Saft_ReadMasterData", Period(companyId, from, to), ct)).ConfigureAwait(false);
        var accounts = (await grid.ReadAsync<SaftAccount>().ConfigureAwait(false)).ToList();
        var partners = (await grid.ReadAsync<SaftPartner>().ConfigureAwait(false)).ToList();
        var rates = (await grid.ReadAsync<SaftVatRate>().ConfigureAwait(false)).ToList();
        var journals = (await grid.ReadAsync<SaftJournal>().ConfigureAwait(false)).ToList();
        var products = (await grid.ReadAsync<SaftProduct>().ConfigureAwait(false)).ToList();
        return new SaftMasterData(accounts, partners, rates, journals, products);
    }

    public async Task<IReadOnlyList<SaftLedgerLine>> LedgerPageAsync(int companyId, int journalId, DateOnly from, DateOnly to, long afterEntryId, int afterLine,
        int take, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SaftLedgerLine>(Command("fin.usp_Saft_ReadGeneralLedger", new
        {
            CompanyId = companyId, JournalId = journalId, From = D(from), To = D(to), AfterEntryId = afterEntryId, AfterLine = afterLine, Take = take,
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<SaftInvoiceRow>> InvoicePageAsync(int companyId, byte direction, DateOnly from, DateOnly to, long afterId, int take,
        CancellationToken ct) =>
        (await session.Connection.QueryAsync<SaftInvoiceRow>(Command("fin.usp_Saft_ReadInvoices", new
        {
            CompanyId = companyId, Direction = direction, From = D(from), To = D(to), AfterId = afterId, Take = take,
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<SaftSegmentPart>> SegmentsAsync(int companyId, DateOnly from, DateOnly to, int segmentLines, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SaftSegmentPart>(Command("fin.usp_Saft_Segments", new
        {
            CompanyId = companyId, From = D(from), To = D(to), SegmentLines = segmentLines,
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<SaftInvoiceItem>> InvoiceItemsAsync(int companyId, IReadOnlyCollection<(string DocumentType, long DocumentId)> documents,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var json = JsonSerializer.Serialize(documents.Select(d => new { type = d.DocumentType, id = d.DocumentId }));
        return (await session.Connection.QueryAsync<SaftInvoiceItem>(Command("fin.usp_Saft_ReadInvoiceItems", new { CompanyId = companyId, Documents = json }, ct))
            .ConfigureAwait(false)).ToList();
    }

    public async Task<IReadOnlyList<SaftPaymentLine>> PaymentPageAsync(int companyId, DateOnly from, DateOnly to, long afterEntryId, int afterLine, int take,
        CancellationToken ct) =>
        (await session.Connection.QueryAsync<SaftPaymentLine>(Command("fin.usp_Saft_ReadPayments", new
        {
            CompanyId = companyId, From = D(from), To = D(to), AfterEntryId = afterEntryId, AfterLine = afterLine, Take = take,
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<SaftCompanyContact> CompanyContactAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fin.usp_Saft_ReadCompanyContact", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        var company = await grid.ReadSingleOrDefaultAsync<(string? Phone, string? Email)>().ConfigureAwait(false);
        var ibans = (await grid.ReadAsync<string>().ConfigureAwait(false)).ToList();
        return new SaftCompanyContact(company.Phone, company.Email, ibans);
    }

    public async Task<IReadOnlyDictionary<(string DocumentType, long DocumentId), string>> SourceEntriesAsync(int companyId, string documentTypePrefix,
        CancellationToken ct) =>
        (await session.Connection.QueryAsync<(string SourceDocumentType, long SourceDocumentId, string EntryNumber)>(Command("fin.usp_Saft_ReadSourceEntries",
            new { CompanyId = companyId, DocumentTypePrefix = documentTypePrefix }, ct)).ConfigureAwait(false))
            .ToDictionary(r => (r.SourceDocumentType, r.SourceDocumentId), r => r.EntryNumber);

    private static object Period(int companyId, DateOnly from, DateOnly to) => new { CompanyId = companyId, From = D(from), To = D(to) };

    private static DateTime D(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private CommandDefinition Command(string name, object? parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct, commandTimeout: 0);
}
