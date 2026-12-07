using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Domain;
using Erp.Finance.Application.Settlement;
using FluentValidation;

namespace Erp.Finance.Application.Accounting;

/// <summary>O linie a registrului-jurnal (OMFP 2634/2015): nota, documentul, explicatia, contul si suma pe debit sau credit.</summary>
public sealed record JournalRegisterLine(DateOnly AccountingDate, string JournalCode, int? Number, string? DocumentType, string? DocumentNumber, string? Description,
    string AccountCode, string AccountName, byte Side, decimal AmountRon);

/// <summary>Evenimentul sursa pastrat al unei note automate (tab-ul Document sursa din c2-01): tipul, documentul si componentele cu sumele lor.</summary>
public sealed record EntrySourceEventDto(string EventType, string SourceModule, string DocumentType, string? DocumentNumber, DateOnly DocumentDate,
    string CurrencyCode, IReadOnlyList<EntrySourceComponentDto> Components);

public sealed record EntrySourceComponentDto(string Component, string Amount, string AmountRon);

/// <summary>O nota legata (tab-ul Note legate): 1 acelasi document sursa, 2 nota stornata de aceasta, 3 stornarea acestei note.</summary>
public sealed record RelatedEntryDto(long Id, string? DisplayNumber, string JournalCode, DateOnly AccountingDate, EntrySourceKind SourceKind, byte Status,
    string? SourceDocumentType, string? SourceDocumentNumber, string? Description, string TotalRon, byte Relation);

/// <summary>Maparea unei linii in planul alternativ (tab-ul Planuri alternative, C1 3.6); TargetCode NULL = nemapat.</summary>
public sealed record EntryAltMappingDto(string ChartCode, string ChartName, int LineNumber, string SourceCode, byte Side, string? TargetCode, string? TargetName,
    string? PercentShare, string AmountRon);

public sealed record JournalEntryContextDto(EntrySourceEventDto? Source, IReadOnlyList<RelatedEntryDto> Related, IReadOnlyList<EntryAltMappingDto> AltMappings);

/// <summary>Registrul-jurnal si contextul fisei notei prin fin.usp_JournalRegister_Get si fin.usp_JournalEntry_Context (NET-06).</summary>
public interface IJournalContextStore
{
    Task<IReadOnlyList<JournalRegisterLine>> RegisterAsync(int companyId, DateOnly from, DateOnly to, int? journalId, int maxLines, CancellationToken ct);

    Task<JournalEntryContextDto> ContextAsync(int companyId, long entryId, CancellationToken ct);
}

/// <summary>Registrul-jurnal in Excel (macheta c2-01, „Registrul jurnal”): notele validate din interval, cronologic, cate o linie pe rand.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.JournalEntryView)]
public sealed record ExportJournalRegister(DateOnly From, DateOnly To, int? JournalId = null) : IQuery<DownloadedFile>;

internal sealed class ExportJournalRegisterValidator : AbstractValidator<ExportJournalRegister>
{
    public ExportJournalRegisterValidator() => RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From)
        .Must((x, to) => to.DayNumber - x.From.DayNumber <= 366).WithMessage("Registrul-jurnal cuprinde cel mult un an.");
}

/// <summary>Tab-urile fisei notei (macheta c2-01): documentul sursa, notele legate si maparea in planurile alternative.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.JournalEntryView)]
public sealed record GetJournalEntryContext(long Id) : IQuery<JournalEntryContextDto>;

internal static class JournalRegisterSheet
{
    public const string SheetName = "Registrul-jurnal";

    /// <summary>Limita de randuri a foii Excel, cu antetul.</summary>
    public const int MaxLines = 1_048_000;

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("no", "Nr. crt.", true, "1"), new("date", "Data înregistrării", true, "13.11.2026"), new("entry", "Nota", true, "VZ 04812"),
        new("document", "Documentul (fel, număr)", false, "Factură FV 10241"), new("description", "Explicații", false, "Vânzare mărfuri"),
        new("debitAccount", "Cont debitor", false, "4111"), new("creditAccount", "Cont creditor", false, "707"), new("accountName", "Denumirea contului", true, "Clienți"),
        new("debit", "Sume debitoare", false, "1190.00"), new("credit", "Sume creditoare", false, "1190.00"),
    ];
}

internal sealed class JournalRegisterHandlers(IJournalContextStore store, ISpreadsheetFiles files, ICurrentContext context) :
    IQueryHandler<ExportJournalRegister, DownloadedFile>, IQueryHandler<GetJournalEntryContext, JournalEntryContextDto>
{
    public async Task<DownloadedFile> Handle(ExportJournalRegister request, CancellationToken cancellationToken)
    {
        var lines = await store.RegisterAsync(context.CompanyId, request.From, request.To, request.JournalId, JournalRegisterSheet.MaxLines, cancellationToken)
            .ConfigureAwait(false);
        var rows = new List<IReadOnlyList<string?>>(lines.Count);
        var no = 0;
        foreach (var l in lines)
        {
            var debit = l.Side == 1;
            rows.Add(
            [
                (++no).ToString(CultureInfo.InvariantCulture), l.AccountingDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                JournalEntryNumbers.Display(l.JournalCode, l.Number), string.Join(" ", new[] { l.DocumentType, l.DocumentNumber }.Where(x => !string.IsNullOrEmpty(x))),
                l.Description, debit ? l.AccountCode : null, debit ? null : l.AccountCode, l.AccountName,
                debit ? Money.Format(l.AmountRon) : null, debit ? null : Money.Format(l.AmountRon),
            ]);
        }

        return new DownloadedFile($"Registrul-jurnal {request.From:yyyy-MM-dd} - {request.To:yyyy-MM-dd}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", files.Write(JournalRegisterSheet.SheetName, JournalRegisterSheet.Columns, rows, []));
    }

    public Task<JournalEntryContextDto> Handle(GetJournalEntryContext request, CancellationToken cancellationToken) =>
        store.ContextAsync(context.CompanyId, request.Id, cancellationToken);
}
