using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain;

namespace Erp.Finance.Infrastructure.Accounting;

/// <summary>Registrul-jurnal si contextul fisei notei prin fin.usp_JournalRegister_Get si fin.usp_JournalEntry_Context (NET-06).</summary>
public sealed class JournalContextStore(IDbSession session) : IJournalContextStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<JournalRegisterLine>> RegisterAsync(int companyId, DateOnly from, DateOnly to, int? journalId, int maxLines, CancellationToken ct) =>
        (await session.Connection.QueryAsync<RegisterRow>(new CommandDefinition("fin.usp_JournalRegister_Get", new
        {
            CompanyId = companyId, From = Day(from), To = Day(to), JournalId = journalId, MaxLines = maxLines,
        }, session.Transaction, 300, CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false))
        .Select(r => new JournalRegisterLine(DateOnly.FromDateTime(r.AccountingDate), r.JournalCode, r.Number, r.SourceDocumentType, r.SourceDocumentNumber,
            r.Description, r.AccountCode, r.AccountName, r.Side, r.AmountRon)).ToList();

    public async Task<JournalEntryContextDto> ContextAsync(int companyId, long entryId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fin.usp_JournalEntry_Context", new { CompanyId = companyId, EntryId = entryId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var source = (await grid.ReadAsync<(string EventType, string Payload)>().ConfigureAwait(false)).Select(s => Source(s.EventType, s.Payload)).FirstOrDefault();
        var related = (await grid.ReadAsync<RelatedRow>().ConfigureAwait(false)).Select(r => new RelatedEntryDto(r.Id, JournalEntryNumbers.Display(r.JournalCode, r.Number),
            r.JournalCode, DateOnly.FromDateTime(r.AccountingDate), (EntrySourceKind)r.SourceKind, r.Status, r.SourceDocumentType, r.SourceDocumentNumber, r.Description,
            Money.Format(r.TotalRon), (byte)r.Relation)).ToList();
        var mappings = (await grid.ReadAsync<MappingRow>().ConfigureAwait(false)).Select(m => new EntryAltMappingDto(m.ChartCode, m.ChartName, m.LineNumber,
            m.SourceCode, m.Side, m.TargetCode, m.TargetName, m.PercentShare?.ToString("0.######", CultureInfo.InvariantCulture), Money.Format(m.AmountRon))).ToList();
        return new JournalEntryContextDto(source, related, mappings);
    }

    private static EntrySourceEventDto? Source(string eventType, string json)
    {
        var p = JsonSerializer.Deserialize<AccountingPayload>(json, Json);
        return p is null ? null : new EntrySourceEventDto(eventType, p.SourceModule, p.DocumentType, p.DocumentNumber, p.DocumentDate, p.CurrencyCode,
            p.Components.Select(c => new EntrySourceComponentDto(c.Component, Money.Format(c.Amount), Money.Format(c.AmountRon))).ToList());
    }

    private static DateTime Day(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    private sealed record RegisterRow(DateTime AccountingDate, string JournalCode, int? Number, string? SourceDocumentType, string? SourceDocumentNumber,
        string? Description, string AccountCode, string AccountName, byte Side, decimal AmountRon);

    private sealed record RelatedRow(long Id, string JournalCode, int? Number, DateTime AccountingDate, byte SourceKind, byte Status, string? SourceDocumentType,
        string? SourceDocumentNumber, string? Description, decimal TotalRon, int Relation);

    private sealed record MappingRow(string ChartCode, string ChartName, int LineNumber, string SourceCode, byte Side, string? TargetCode, string? TargetName,
        decimal? PercentShare, decimal AmountRon);
}
