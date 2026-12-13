using System.Globalization;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Reporting;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.InUse;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using MediatR;

namespace Erp.FixedAssets.Application.Reports;

// Registrele si fisa tipizata (02.15 M7 3.5, M6 10; pasul M7.4): balanta pe grupe concordata cu balanta contabila (m7-05, M7-A5), registrul numerelor
// de inventar (m7-06), situatia amortizarii, raportul grupat „Obiecte in folosinta” si fisa mijlocului fix tipizata (m7-04, Cod 14-2-2). Totul din
// jurnalele fa.AssetLedger si fa.InUseMovement, set-based (M7-A8). Sumele pleaca spre client ca text invariant.

public sealed record AssetGroupBalanceRow(int AssetGroupId, string AssetGroupCode, string AssetGroupName, byte Nature, string AssetAccountCode,
    string? DepreciationAccountCode, string? ImpairmentAccountCode, decimal GrossOpening, decimal GrossIncrease, decimal GrossDecrease, decimal GrossClosing,
    decimal DepreciationOpening, decimal DepreciationIncrease, decimal DepreciationDecrease, decimal DepreciationClosing, decimal ImpairmentOpening,
    decimal ImpairmentIncrease, decimal ImpairmentDecrease, decimal ImpairmentClosing, int Assets);

public sealed record DepreciationStatementRow(long AssetId, string InventoryNumber, string Name, int AssetGroupId, string AssetGroupCode, string AssetGroupName,
    DateOnly? CommissioningDate, decimal GrossValue, decimal MonthAmount, decimal YearAmount, decimal Accumulated, decimal NetValue);

public sealed record NumberRegisterRow(long AssetId, string InventoryNumber, string Name, DateOnly IntakeDate, byte Status, DateOnly? DisposalDate,
    long? ParentAssetId, string? ParentInventoryNumber, string AssetGroupCode, long? IntakeId, string? IntakeNumber, string? IntakeTransactionCode,
    int TotalCount, DateOnly AllocatedOn, string? ClassificationCode, string? LocationName, string? SerialNumber);

public sealed record NumberRegisterSummary(string? LastNumber, int Numbers, int DisposedThisYear, int Cancelled);

public sealed record InUseGroupedRow(long? KeyId, string? KeyCode, string? KeyName, int Positions, decimal Quantity, decimal Value, int AverageAgeDays);

public sealed record AssetSheetHeader(long AssetId, string InventoryNumber, string Name, byte Status, string AssetGroupCode, string AssetAccountCode,
    string? ClassificationCode, string? ClassificationName, DateOnly IntakeDate, DateOnly? CommissioningDate, DateOnly? DisposalDate, string? SerialNumber,
    short? ManufactureYear, string? IntakeNumber, DateOnly? IntakeAccountingDate, string? IntakeSourceRef, string? SupplierName, string? CommissioningNumber,
    short? UsefulLifeMonths, string? DepreciationProfileName, byte? DepreciationMethod, decimal IntakeValue, string? LocationName, string? ResponsibleName);

public sealed record AssetSheetComponent(string InventoryNumber, string Name, byte Status);

public sealed record AssetSheetMovement(DateOnly PeriodDate, string MovementType, string DocumentType, long DocumentId, string? DocumentNumber,
    DateOnly DocumentDate, decimal GrossDelta, decimal DepreciationDelta, decimal ImpairmentDelta, long FirstId);

public sealed record AssetSheetData(AssetSheetHeader Header, IReadOnlyList<AssetSheetComponent> Components, IReadOnlyList<AssetSheetMovement> Movements);

/// <summary>Un rand al fisei tipizate: o operatie (amortizarea lunara adunata pe an) cu valoarea, amortizarea si valoarea ramasa dupa ea.</summary>
public sealed record AssetSheetLine(DateOnly Date, string? Document, string Operation, decimal Gross, decimal Depreciation, decimal Remaining);

public sealed record AssetGroupBalanceRowDto(int AssetGroupId, string Code, string Name, string AssetAccountCode, string? DepreciationAccountCode,
    string? ImpairmentAccountCode, int Assets, string GrossOpening, string GrossIncrease, string GrossDecrease, string GrossClosing, string DepreciationOpening,
    string DepreciationIncrease, string DepreciationDecrease, string DepreciationClosing, string ImpairmentOpening, string ImpairmentIncrease,
    string ImpairmentDecrease, string ImpairmentClosing);

/// <summary>Concordanta pe cont (C3): Kind 1 brut (21x), 2 amortizare (28xx), 3 depreciere (29xx); Difference = registru − balanta.</summary>
public sealed record AssetGroupBalanceCheckDto(string AccountCode, byte Kind, string Register, string Ledger, string Difference);

public sealed record AssetGroupBalanceDto(DateOnly FromMonth, DateOnly ToMonth, string BookCode, IReadOnlyList<AssetGroupBalanceRowDto> Rows, AssetGroupBalanceRowDto Total,
    IReadOnlyList<AssetGroupBalanceCheckDto> Checks, bool Concordant);

public sealed record DepreciationStatementRowDto(long AssetId, string InventoryNumber, string Name, int AssetGroupId, string AssetGroupCode,
    DateOnly? CommissioningDate, string GrossValue, string MonthAmount, string YearAmount, string Accumulated, string NetValue);

public sealed record DepreciationStatementGroupDto(int AssetGroupId, string Code, string Name, int Assets, string MonthAmount, string YearAmount,
    string Accumulated);

public sealed record DepreciationStatementDto(DateOnly PeriodMonth, string BookCode, IReadOnlyList<DepreciationStatementRowDto> Rows,
    IReadOnlyList<DepreciationStatementGroupDto> Groups, string MonthAmount, string YearAmount, string Accumulated);

public sealed record NumberRegisterRowDto(long AssetId, string InventoryNumber, string Name, DateOnly IntakeDate, byte Status, DateOnly? DisposalDate,
    string? ParentInventoryNumber, string AssetGroupCode, long? IntakeId, string? IntakeDocument, DateOnly AllocatedOn, string? ClassificationCode,
    string? LocationName);

public sealed record NumberRegisterDto(IReadOnlyList<NumberRegisterRowDto> Rows, int TotalCount, string? LastNumber, int Numbers, int DisposedThisYear,
    int Cancelled);

public sealed record InUseGroupedRowDto(long? KeyId, string? KeyCode, string? KeyName, int Positions, string Quantity, string Value, int AverageAgeDays);

public sealed record InUseGroupedDto(DateOnly AsOf, byte GroupBy, IReadOnlyList<InUseGroupedRowDto> Rows, int Positions, string Value);

/// <summary>Portul rapoartelor M7.4 (fa.usp_AssetReport_GroupBalance, _DepreciationStatement, _NumberRegister, _Sheet, fa.usp_InUseReport_Grouped).</summary>
public interface IRegisterReportStore
{
    Task<IReadOnlyList<AssetGroupBalanceRow>> GroupBalanceAsync(int companyId, string bookCode, DateOnly fromMonth, DateOnly toMonth, CancellationToken ct);

    Task<IReadOnlyList<DepreciationStatementRow>> DepreciationStatementAsync(int companyId, string bookCode, DateOnly month, int? assetGroupId,
        CancellationToken ct);

    Task<(IReadOnlyList<NumberRegisterRow> Rows, NumberRegisterSummary Summary)> NumberRegisterAsync(int companyId, string? search, bool includeDisposed,
        bool includeCancelled, bool includeComponents, int offset, int take, int year, CancellationToken ct);

    Task<IReadOnlyList<InUseGroupedRow>> InUseGroupedAsync(int companyId, DateOnly asOf, byte groupBy, CancellationToken ct);

    Task<AssetSheetData?> SheetAsync(int companyId, long assetId, string bookCode, CancellationToken ct);
}

/// <summary>Randul registrului numerelor tiparit (formularul 14-2-1): coloanele 1-5.</summary>
public sealed record NumberRegisterFormLine(string InventoryNumber, string? ClassificationCode, string Description, string? LocationName, string Remarks);

/// <summary>Tiparirea registrului numerelor de inventar (QuestPDF, Infrastructure).</summary>
public interface INumberRegisterPrinter
{
    byte[] Print(IReadOnlyList<NumberRegisterFormLine> lines, CompanySnapshotDto company);
}

/// <summary>Tiparirea fisei mijlocului fix (QuestPDF, Infrastructure).</summary>
public interface IAssetSheetPrinter
{
    byte[] Print(AssetSheetHeader header, IReadOnlyList<AssetSheetComponent> components, IReadOnlyList<AssetSheetLine> lines, CompanySnapshotDto company,
        string bookCode);
}

public static class RegisterReportCodes
{
    public const string GroupBalance = "group-balance";
    public const string DepreciationStatement = "depreciation-statement";
    public const string NumberRegister = "number-register";
    public const string InUseGrouped = "in-use-grouped";

    /// <summary>Lista bunurilor tertilor din m6-05 (pasul 5.1, sesiunea 6 E6), cu filtrele ecranului: Status, PartnerId (proprietarul), Days (expira in).</summary>
    public const string ThirdParty = "third-party";
}

/// <summary>Gruparea raportului „Obiecte in folosinta”: 1 grupa articolului, 2 locatia, 3 centrul de cost, 4 vechimea darii, 5 articolul.</summary>
public static class InUseGroupings
{
    public const byte ItemGroup = 1;
    public const byte Location = 2;
    public const byte CostCenter = 3;
    public const byte Age = 4;
    public const byte Item = 5;
}

/// <summary>Balanta pe grupe pe lunile FromMonth..ToMonth (prima zi a lunii; implicit ianuarie..luna curenta), cu concordanta pe regimul contabil.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetAssetGroupBalance(DateOnly? FromMonth = null, DateOnly? ToMonth = null, string BookCode = AssetBooks.Book) : IQuery<AssetGroupBalanceDto>;

/// <summary>Situatia amortizarii la luna PeriodMonth: pe fisa si grupa, amortizarea lunii, a anului si cumulata.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.DepreciationView)]
public sealed record GetDepreciationStatement(DateOnly PeriodMonth, string BookCode = AssetBooks.Book, int? AssetGroupId = null)
    : IQuery<DepreciationStatementDto>;

/// <summary>Registrul numerelor de inventar, paginat pe server (Take cel mult 500).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetInventoryNumberRegister(string? Search = null, bool IncludeDisposed = true, bool IncludeCancelled = true, bool IncludeComponents = true,
    int Offset = 0, int Take = 100) : IQuery<NumberRegisterDto>;

/// <summary>Obiectele de inventar in folosinta la o data (implicit azi), grupate (InUseGroupings).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetInUseGroupedReport(DateOnly? AsOf = null, byte GroupBy = InUseGroupings.ItemGroup) : IQuery<InUseGroupedDto>;

/// <summary>Fisa mijlocului fix tipizata (PDF) pe un regim.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record PrintAssetSheet(long AssetId, string BookCode = AssetBooks.Book) : IQuery<ExportedFile>;

/// <summary>Registrul numerelor de inventar tiparit (formularul 14-2-1, PDF), cu filtrele ecranului; toate numerele, nu o pagina (plan 5.1, E7).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record PrintInventoryNumberRegister(string? Search = null, bool IncludeDisposed = true, bool IncludeCancelled = true,
    bool IncludeComponents = true) : IQuery<ExportedFile>;

internal static class RegisterReportRules
{
    private static readonly Dictionary<string, string> Operations = new(StringComparer.Ordinal)
    {
        ["INTAKE"] = "Intrare", ["ADJUST"] = "Ajustare de valoare", ["IMPROVEMENT"] = "Modernizare", ["IMPAIRMENT"] = "Depreciere",
        ["IMPAIRMENT_REVERSAL"] = "Reluarea deprecierii", ["REVALUATION"] = "Reevaluare", ["REVALUATION_TRANSFER"] = "Transferul rezervei",
        ["DISPOSAL"] = "Ieșire", ["RECLASS"] = "Reclasificare", ["RECLASS_OUT"] = "Reclasificare (ieșire din grupă)",
        ["RECLASS_IN"] = "Reclasificare (intrare în grupă)", ["TRANSFER"] = "Transfer", ["COMPOSE"] = "Compunere", ["MERGE_OUT"] = "Comasare (ieșire)",
        ["MERGE_IN"] = "Comasare (intrare)", ["SPLIT_OUT"] = "Divizare (ieșire)", ["SPLIT_IN"] = "Divizare (intrare)",
    };

    public static string Money(decimal value) => RegisterMoney.Text(value, true)!;

    /// <summary>Randul formularului 14-2-1: denumirea cu seria; in „Alte mentiuni” data alocarii, documentul de intrare, componenta si situatia.</summary>
    public static NumberRegisterFormLine FormLine(NumberRegisterRow r)
    {
        var remarks = new List<string> { $"alocat {ReportText.Day(r.AllocatedOn)}" };
        if (r.IntakeTransactionCode is not null)
        {
            remarks.Add(r.IntakeNumber is null ? r.IntakeTransactionCode : $"{r.IntakeTransactionCode} {r.IntakeNumber}");
        }

        if (r.ParentInventoryNumber is not null)
        {
            remarks.Add($"componentă a {r.ParentInventoryNumber}");
        }

        remarks.Add(r.DisposalDate is { } d ? $"{RegisterReportTables.Status(r.Status)} {ReportText.Day(d)}" : RegisterReportTables.Status(r.Status));
        return new NumberRegisterFormLine(r.InventoryNumber, r.ClassificationCode, r.SerialNumber is null ? r.Name : $"{r.Name}, seria {r.SerialNumber}",
            r.LocationName, string.Join(" · ", remarks));
    }

    /// <summary>
    /// Randurile fisei tipizate: o operatie pe document, in ordinea jurnalului; amortizarea lunara se aduna pe an („Amortizare 2026 (9 luni)”), datata la
    /// ultima luna. Valoarea ramasa = brut − amortizare − depreciere dupa fiecare rand.
    /// </summary>
    public static IReadOnlyList<AssetSheetLine> SheetLines(IReadOnlyList<AssetSheetMovement> movements)
    {
        var lines = new List<AssetSheetLine>();
        decimal gross = 0m, depreciation = 0m, impairment = 0m;
        foreach (var group in Chunks(movements))
        {
            gross += group.Sum(m => m.GrossDelta);
            depreciation += group.Sum(m => m.DepreciationDelta);
            impairment += group.Sum(m => m.ImpairmentDelta);
            var first = group[0];
            var last = group[^1];
            var operation = first.MovementType == AssetMovementTypes.Depreciation
                ? string.Create(CultureInfo.InvariantCulture, $"Amortizare {first.PeriodDate.Year} ({group.Count} {(group.Count == 1 ? "lună" : "luni")})")
                : Operations.GetValueOrDefault(first.MovementType, first.MovementType);
            var document = first.MovementType == AssetMovementTypes.Depreciation
                ? (group.Count == 1 ? first.DocumentNumber : $"{first.DocumentNumber}…{last.DocumentNumber}")
                : first.DocumentNumber;
            lines.Add(new AssetSheetLine(last.DocumentDate, document, operation, group.Sum(m => m.GrossDelta), group.Sum(m => m.DepreciationDelta),
                gross - depreciation - impairment));
        }

        return lines;
    }

    /// <summary>Grupeaza amortizarile consecutive din acelasi an; celelalte miscari raman cate una.</summary>
    private static IEnumerable<List<AssetSheetMovement>> Chunks(IReadOnlyList<AssetSheetMovement> movements)
    {
        List<AssetSheetMovement>? current = null;
        foreach (var m in movements)
        {
            var depreciation = m.MovementType == AssetMovementTypes.Depreciation;
            if (current is not null && depreciation && current[0].MovementType == AssetMovementTypes.Depreciation
                && current[0].PeriodDate.Year == m.PeriodDate.Year)
            {
                current.Add(m);
                continue;
            }

            if (current is not null)
            {
                yield return current;
            }

            current = [m];
        }

        if (current is not null)
        {
            yield return current;
        }
    }

    /// <summary>Soldul de inchidere al contului si al analiticelor lui, pe partea lui fireasca (debit pentru 21x, credit pentru 28xx/29xx).</summary>
    public static decimal Closing(IReadOnlyList<BalanceRow> rows, string account, bool debit)
    {
        var net = rows.Where(r => r.AccountCode == account || r.AccountCode.StartsWith(account + ".", StringComparison.Ordinal))
            .Sum(r => r.ClosingDebit - r.ClosingCredit);
        return debit ? net : -net;
    }

    public static AssetGroupBalanceRowDto Dto(int id, string code, string name, string account, string? depreciationAccount, string? impairmentAccount, int assets,
        IReadOnlyList<AssetGroupBalanceRow> rows) => new(id, code, name, account, depreciationAccount, impairmentAccount, assets,
        Money(rows.Sum(r => r.GrossOpening)), Money(rows.Sum(r => r.GrossIncrease)), Money(rows.Sum(r => r.GrossDecrease)), Money(rows.Sum(r => r.GrossClosing)),
        Money(rows.Sum(r => r.DepreciationOpening)), Money(rows.Sum(r => r.DepreciationIncrease)), Money(rows.Sum(r => r.DepreciationDecrease)),
        Money(rows.Sum(r => r.DepreciationClosing)), Money(rows.Sum(r => r.ImpairmentOpening)), Money(rows.Sum(r => r.ImpairmentIncrease)),
        Money(rows.Sum(r => r.ImpairmentDecrease)), Money(rows.Sum(r => r.ImpairmentClosing)));
}

internal sealed class RegisterReportHandlers(IRegisterReportStore store, IBalanceQuery balances, IAssetSheetPrinter printer, ICompanyDirectory companies,
    INumberRegisterPrinter numberPrinter, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetAssetGroupBalance, AssetGroupBalanceDto>, IQueryHandler<GetDepreciationStatement, DepreciationStatementDto>,
    IQueryHandler<GetInventoryNumberRegister, NumberRegisterDto>, IQueryHandler<GetInUseGroupedReport, InUseGroupedDto>,
    IQueryHandler<PrintAssetSheet, ExportedFile>, IQueryHandler<PrintInventoryNumberRegister, ExportedFile>
{
    public async Task<AssetGroupBalanceDto> Handle(GetAssetGroupBalance request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var to = request.ToMonth ?? new DateOnly(today.Year, today.Month, 1);
        var from = request.FromMonth ?? new DateOnly(to.Year, 1, 1);
        ReportChecks.Require(from.Day == 1 && to.Day == 1, "fromMonth", "Lunile se dau prin prima zi a lunii.");
        ReportChecks.Require(from <= to, "toMonth", "Sfârșitul perioadei este înaintea începutului.");
        ReportChecks.Require(from.Year == to.Year, "toMonth", "Perioada este într-un singur an.");
        DepreciationReportChecks.Book(request.BookCode);
        var rows = await store.GroupBalanceAsync(context.CompanyId, request.BookCode, from, to, cancellationToken).ConfigureAwait(false);

        var checks = new List<AssetGroupBalanceCheckDto>();
        if (request.BookCode == AssetBooks.Book)
        {
            // Concordanta C3 (M7-A5): soldul final al fiecarui cont al grupelor fata de balanta contabila la sfarsitul lunii ToMonth (21x debitor,
            // 28xx si 29xx creditoare). Balanta are perioada in anul raportului.
            var ledger = await balances.GetBalanceAsync(new BalanceRequest(context.CompanyId, null, from, to.AddMonths(1).AddDays(-1), 3, false, null, false,
                false, false), cancellationToken).ConfigureAwait(false);
            var parts = rows.SelectMany(r => new (string? Account, byte Kind, decimal Amount)[]
            {
                (r.AssetAccountCode, 1, r.GrossClosing), (r.DepreciationAccountCode, 2, r.DepreciationClosing), (r.ImpairmentAccountCode, 3, r.ImpairmentClosing),
            }).Where(p => p.Account is not null && (p.Amount != 0m || p.Kind == 1));
            foreach (var account in parts.GroupBy(p => (p.Account!, p.Kind)).OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Item1, StringComparer.Ordinal))
            {
                var register = account.Sum(p => p.Amount);
                var amount = RegisterReportRules.Closing(ledger, account.Key.Item1, account.Key.Kind == 1);
                checks.Add(new AssetGroupBalanceCheckDto(account.Key.Item1, account.Key.Kind, RegisterReportRules.Money(register), RegisterReportRules.Money(amount),
                    RegisterReportRules.Money(register - amount)));
            }
        }

        return new AssetGroupBalanceDto(from, to, request.BookCode,
            [.. rows.Select(r => RegisterReportRules.Dto(r.AssetGroupId, r.AssetGroupCode, r.AssetGroupName, r.AssetAccountCode, r.DepreciationAccountCode,
                r.ImpairmentAccountCode, r.Assets, [r]))],
            RegisterReportRules.Dto(0, "Total", "Total", string.Empty, null, null, rows.Sum(r => r.Assets), rows),
            checks, checks.All(c => c.Difference == "0.00"));
    }

    public async Task<DepreciationStatementDto> Handle(GetDepreciationStatement request, CancellationToken cancellationToken)
    {
        ReportChecks.Require(request.PeriodMonth.Day == 1, "periodMonth", "Luna se dă prin prima zi a lunii.");
        DepreciationReportChecks.Book(request.BookCode);
        var rows = await store.DepreciationStatementAsync(context.CompanyId, request.BookCode, request.PeriodMonth, request.AssetGroupId, cancellationToken)
            .ConfigureAwait(false);
        static string Money(decimal v) => RegisterReportRules.Money(v);
        return new DepreciationStatementDto(request.PeriodMonth, request.BookCode,
            [.. rows.Select(r => new DepreciationStatementRowDto(r.AssetId, r.InventoryNumber, r.Name, r.AssetGroupId, r.AssetGroupCode, r.CommissioningDate,
                Money(r.GrossValue), Money(r.MonthAmount), Money(r.YearAmount), Money(r.Accumulated), Money(r.NetValue)))],
            [.. rows.GroupBy(r => (r.AssetGroupId, r.AssetGroupCode, r.AssetGroupName)).Select(g => new DepreciationStatementGroupDto(g.Key.AssetGroupId,
                g.Key.AssetGroupCode, g.Key.AssetGroupName, g.Count(), Money(g.Sum(r => r.MonthAmount)), Money(g.Sum(r => r.YearAmount)),
                Money(g.Sum(r => r.Accumulated))))],
            Money(rows.Sum(r => r.MonthAmount)), Money(rows.Sum(r => r.YearAmount)), Money(rows.Sum(r => r.Accumulated)));
    }

    public async Task<NumberRegisterDto> Handle(GetInventoryNumberRegister request, CancellationToken cancellationToken)
    {
        ReportChecks.Require(request.Offset >= 0, "offset", "Poziția de început nu poate fi negativă.");
        ReportChecks.Require(request.Take is >= 1 and <= 500, "take", "Pagina are între 1 și 500 de rânduri.");
        ReportChecks.Require(request.Search is null || request.Search.Length <= 100, "search", "Căutarea are cel mult 100 de caractere.");
        var (rows, summary) = await store.NumberRegisterAsync(context.CompanyId, request.Search, request.IncludeDisposed, request.IncludeCancelled,
            request.IncludeComponents, request.Offset, request.Take, BusinessDay.Today(time).Year, cancellationToken).ConfigureAwait(false);
        return new NumberRegisterDto(
            [.. rows.Select(r => new NumberRegisterRowDto(r.AssetId, r.InventoryNumber, r.Name, r.IntakeDate, r.Status, r.DisposalDate, r.ParentInventoryNumber,
                r.AssetGroupCode, r.IntakeId, r.IntakeNumber is null ? r.IntakeTransactionCode : $"{r.IntakeTransactionCode} {r.IntakeNumber}",
                r.AllocatedOn, r.ClassificationCode, r.LocationName))],
            rows.Count == 0 ? 0 : rows[0].TotalCount, summary.LastNumber, summary.Numbers, summary.DisposedThisYear, summary.Cancelled);
    }

    public async Task<InUseGroupedDto> Handle(GetInUseGroupedReport request, CancellationToken cancellationToken)
    {
        ReportChecks.Require(request.GroupBy is >= InUseGroupings.ItemGroup and <= InUseGroupings.Item, "groupBy", "Alegeți gruparea.");
        var asOf = request.AsOf ?? BusinessDay.Today(time);
        var rows = await store.InUseGroupedAsync(context.CompanyId, asOf, request.GroupBy, cancellationToken).ConfigureAwait(false);
        return new InUseGroupedDto(asOf, request.GroupBy,
            [.. rows.Select(r => new InUseGroupedRowDto(r.KeyId, r.KeyCode, r.KeyName, r.Positions, r.Quantity.ToString("0.######", CultureInfo.InvariantCulture),
                RegisterReportRules.Money(r.Value), r.AverageAgeDays))],
            rows.Sum(r => r.Positions), RegisterReportRules.Money(rows.Sum(r => r.Value)));
    }

    public async Task<ExportedFile> Handle(PrintInventoryNumberRegister request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var rows = new List<NumberRegisterRow>();
        while (true)
        {
            var (page, _) = await store.NumberRegisterAsync(context.CompanyId, request.Search, request.IncludeDisposed, request.IncludeCancelled,
                request.IncludeComponents, rows.Count, 500, today.Year, cancellationToken).ConfigureAwait(false);
            rows.AddRange(page);
            if (page.Count < 500 || rows.Count >= page[0].TotalCount)
            {
                break;
            }
        }

        var company = await companies.GetAtAsync(context.CompanyId, today, cancellationToken).ConfigureAwait(false);
        var content = numberPrinter.Print([.. rows.Select(RegisterReportRules.FormLine)], company);
        return new ExportedFile($"registru-numere-{today:yyyyMMdd}.pdf", "application/pdf", content);
    }

    public async Task<ExportedFile> Handle(PrintAssetSheet request, CancellationToken cancellationToken)
    {
        DepreciationReportChecks.Book(request.BookCode);
        var data = await store.SheetAsync(context.CompanyId, request.AssetId, request.BookCode, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Fișa nu există în firma curentă.");
        var company = await companies.GetAtAsync(context.CompanyId, BusinessDay.Today(time), cancellationToken).ConfigureAwait(false);
        var content = printer.Print(data.Header, data.Components, RegisterReportRules.SheetLines(data.Movements), company, request.BookCode);
        return new ExportedFile($"fisa-mf-{data.Header.InventoryNumber.Replace(' ', '-')}.pdf", "application/pdf", content);
    }
}

/// <summary>Tabelele de export ale rapoartelor M7.4 (apelate din ExportFixedAssetReport).</summary>
internal static class RegisterReportTables
{
    private static readonly string[] Statuses = ["ciornă", "fără PIF", "în evidență", "conservare", "amortizat complet", "", "", "compus", "ieșit", "anulat"];

    private static readonly string[] Groupings = ["", "Grupa articolului", "Locația", "Centrul de cost", "Vechimea dării", "Articolul"];

    private static readonly string[] Ages = ["", "sub 1 an", "1–3 ani", "peste 3 ani"];

    public static string Status(byte status) => status < Statuses.Length ? Statuses[status] : status.ToString(CultureInfo.InvariantCulture);

    public static string AgeBucket(long? key) => key is >= 1 and <= 3 ? Ages[key.Value] : "—";

    public static bool Handles(string code) => code is RegisterReportCodes.GroupBalance or RegisterReportCodes.DepreciationStatement
        or RegisterReportCodes.NumberRegister or RegisterReportCodes.InUseGrouped or RegisterReportCodes.ThirdParty;

    public static async Task<(ReportTable Table, string FileName)> BuildAsync(ISender sender, ExportFixedAssetReport request, DateOnly today,
        CancellationToken ct)
    {
        var book = request.BookCode ?? AssetBooks.Book;
        switch (request.Code)
        {
            case RegisterReportCodes.GroupBalance:
                {
                    var report = await sender.Send(new GetAssetGroupBalance(request.From, request.To, book), ct).ConfigureAwait(false);
                    var rows = report.Rows.Append(report.Total).Select(r => (IReadOnlyList<string?>)[r.Code, r.AssetAccountCode, ReportText.Money(r.GrossOpening),
                        ReportText.Money(r.GrossIncrease), ReportText.Money(r.GrossDecrease), ReportText.Money(r.GrossClosing),
                        ReportText.Money(r.DepreciationOpening), ReportText.Money(r.DepreciationIncrease), ReportText.Money(r.DepreciationDecrease),
                        ReportText.Money(r.DepreciationClosing), ReportText.Money(r.ImpairmentClosing)]).ToList();
                    var notes = new List<string> { $"Regimul {book}, lunile {report.FromMonth:MM.yyyy}–{report.ToMonth:MM.yyyy}, din jurnalul de valori" };
                    notes.AddRange(report.Checks.Select(c =>
                        $"Contul {c.AccountCode}: registru {ReportText.Money(c.Register)}, balanță {ReportText.Money(c.Ledger)}, diferență {ReportText.Money(c.Difference)}"));
                    return (new ReportTable("Balanța pe grupe", "Balanta pe grupe", [
                            new("group", "Grupa"), new("account", "Contul"), new("grossOpening", "Brut inițial", true), new("grossIn", "Intrări", true),
                            new("grossOut", "Ieșiri", true), new("grossClosing", "Brut final", true), new("depOpening", "Amortizare inițială", true),
                            new("depIn", "Amortizare în perioadă", true), new("depOut", "Amortizare ieșită", true), new("depClosing", "Amortizare finală", true),
                            new("impairment", "Depreciere finală", true),
                        ], rows, notes), $"balanta-grupe-{report.ToMonth:yyyyMM}");
                }

            case RegisterReportCodes.DepreciationStatement:
                {
                    var month = request.PeriodMonth ?? new DateOnly(today.Year, today.Month, 1);
                    var report = await sender.Send(new GetDepreciationStatement(month, book, request.AssetGroupId), ct).ConfigureAwait(false);
                    return (new ReportTable($"Situația amortizării {month:MM.yyyy}", "Situatia amortizarii", [
                            new("number", "Nr. inventar"), new("name", "Denumire"), new("group", "Grupa"), new("gross", "Valoare brută", true),
                            new("month", "Amortizarea lunii", true), new("year", "Amortizarea anului", true), new("accumulated", "Amortizare cumulată", true),
                            new("net", "Valoare netă", true),
                        ],
                        [.. report.Rows.Select(r => (IReadOnlyList<string?>)[r.InventoryNumber, r.Name, r.AssetGroupCode, ReportText.Money(r.GrossValue),
                            ReportText.Money(r.MonthAmount), ReportText.Money(r.YearAmount), ReportText.Money(r.Accumulated), ReportText.Money(r.NetValue)])],
                        [$"Regimul {book}; total luna {ReportText.Money(report.MonthAmount)}, anul {ReportText.Money(report.YearAmount)}, cumulat {ReportText.Money(report.Accumulated)}"]),
                        $"situatia-amortizarii-{month:yyyyMM}");
                }

            case RegisterReportCodes.NumberRegister:
                {
                    var rows = new List<NumberRegisterRowDto>();
                    NumberRegisterDto page;
                    do
                    {
                        page = await sender.Send(new GetInventoryNumberRegister(Offset: rows.Count, Take: 500), ct).ConfigureAwait(false);
                        rows.AddRange(page.Rows);
                    }
                    while (page.Rows.Count == 500 && rows.Count < page.TotalCount);

                    return (new ReportTable("Registrul numerelor de inventar", "Registru numere", [
                            new("number", "Nr. inventar"), new("date", "Data alocării"), new("intake", "Data intrării"), new("name", "Denumire"),
                            new("classification", "Cod de clasificare"), new("document", "Document"), new("group", "Grupa"), new("location", "Locul"),
                            new("status", "Situație"), new("disposal", "Data ieșirii"),
                        ],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.InventoryNumber, ReportText.Day(r.AllocatedOn), ReportText.Day(r.IntakeDate), r.Name,
                            r.ClassificationCode, r.IntakeDocument, r.AssetGroupCode, r.LocationName, Status(r.Status), r.DisposalDate is { } d ? ReportText.Day(d) : null])],
                        [$"Ultimul număr alocat {page.LastNumber}; {page.Numbers} numere; ieșite în {today.Year}: {page.DisposedThisYear}; anulate: {page.Cancelled}"]),
                        $"registru-numere-{today:yyyyMMdd}");
                }

            case RegisterReportCodes.ThirdParty:
                {
                    var rows = await sender.Send(new GetThirdPartyAssets(request.Status, request.PartnerId, request.EmployeeId, request.Days), ct)
                        .ConfigureAwait(false);
                    var notes = new List<string> { $"Bunurile terților la {ReportText.Day(today)}: {rows.Count}, valoarea declarată {ReportText.Money(rows.Sum(r => r.DeclaredValue))}" };
                    notes.AddRange(rows.GroupBy(r => r.OffBalanceAccountCode).OrderBy(g => g.Key, StringComparer.Ordinal)
                        .Select(g => $"Contul {g.Key}: {ReportText.Money(g.Sum(r => r.DeclaredValue))}"));
                    return (new ReportTable("Bunurile terților", "Bunurile tertilor", [
                            new("number", "Nr. inventar"), new("name", "Denumire"), new("kind", "Felul"), new("account", "Cont"), new("owner", "Proprietar"),
                            new("contract", "Contract"), new("start", "De la"), new("end", "Până la"), new("value", "Valoare declarată", true),
                            new("location", "Locația"), new("person", "Persoana"), new("received", "Primit la"), new("status", "Starea"),
                        ],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.InventoryNumber, r.Name, r.Kind == ThirdPartyKinds.Rented ? "chirie / leasing" : "custodie",
                            r.OffBalanceAccountCode, r.OwnerName, r.ContractNumber, r.ContractStart is { } cs ? ReportText.Day(cs) : null,
                            r.ContractEnd is { } ce ? ReportText.Day(ce) : null,
                            ReportText.Money(r.DeclaredValue), r.LocationName, r.EmployeeName, ReportText.Day(r.ReceivedOn),
                            r.Status switch { 1 => "activ", 2 => "restituit", _ => "anulat" }])],
                        notes), $"bunuri-terti-{today:yyyyMMdd}");
                }

            default:
                {
                    var groupBy = (byte)(request.Days ?? InUseGroupings.ItemGroup);
                    var asOf = request.To ?? today;
                    var report = await sender.Send(new GetInUseGroupedReport(asOf, groupBy), ct).ConfigureAwait(false);
                    return (new ReportTable("Obiecte în folosință", "Obiecte in folosinta", [
                            new("key", groupBy < Groupings.Length ? Groupings[groupBy] : "Cheia"), new("positions", "Poziții", true),
                            new("quantity", "Cantitate", true), new("value", "Valoare", true), new("age", "Vechime medie (zile)", true),
                        ],
                        [.. report.Rows.Select(r => (IReadOnlyList<string?>)[groupBy == InUseGroupings.Age ? AgeBucket(r.KeyId)
                                : r.KeyName is null ? "—" : $"{r.KeyCode} {r.KeyName}".Trim(),
                            r.Positions.ToString(CultureInfo.InvariantCulture), r.Quantity.Replace('.', ','), ReportText.Money(r.Value),
                            r.AverageAgeDays.ToString(CultureInfo.InvariantCulture)])],
                        [$"Pozițiile în folosință la {ReportText.Day(asOf)}: {report.Positions}; valoarea (8035) {ReportText.Money(report.Value)}"]),
                        $"obiecte-folosinta-{asOf:yyyyMMdd}");
                }
        }
    }
}
