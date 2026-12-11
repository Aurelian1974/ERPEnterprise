using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Application.Register;
using Erp.FixedAssets.Domain;
using MediatR;

namespace Erp.FixedAssets.Application.Reports;

// Rapoartele partii M4 (02.15 M4 10; pasul M4.9): bunuri pe responsabil, miscari in perioada, modernizari si reevaluari, deprecieri active, bunuri in
// conservare. Sumele pleaca spre client ca text invariant; coloanele de valori lipsesc fara dreptul de valori. Exportul trece prin ExportFixedAssetReport.

/// <summary>Un bun al responsabilului: Kind „MF” (fisa, valoarea bruta BOOK) sau „OB” (obiectul de inventar in folosinta, M6.5: Id = pozitia,
/// InventoryNumber = numarul individual sau codul articolului, cantitatea si valoarea pozitiei).</summary>
public sealed record AssetByResponsibleDto(long Id, string InventoryNumber, string Name, string AssetGroupCode, string? SerialNumber, string? LocationName,
    DateOnly Since, string? BookGross, string Kind, string Quantity);

public sealed record AssetMovementDto(long TransferId, string? Number, string TransactionCode, DateOnly DocumentDate, long AssetId, string InventoryNumber,
    string Name, string? FromLocationName, string? FromResponsibleName, string? ToLocationName, string? ToResponsibleName, bool AwaitingReceipt);

public sealed record AssetValueChangeReportDto(long DocumentId, string? Number, string TransactionCode, string ChangeKind, DateOnly DocumentDate, long AssetId,
    string InventoryNumber, string Name, string AssetGroupCode, string GrossDelta, string DepreciationDelta, string ReserveDelta, string ReserveRemaining);

public sealed record ActiveImpairmentDto(long Id, string InventoryNumber, string Name, string AssetGroupCode, string GrossValue, string AccumulatedDepreciation,
    string Impairment, string NetValue, string? LastNumber, string? LastTransactionCode, DateOnly? LastDate, string? LastRecoverableValue);

/// <summary>Un bun in conservare: regimurile suspendate (BOOK, TAX, IFRS) si lunile suspendate pana in luna curenta.</summary>
public sealed record ConservedAssetReportDto(long Id, string InventoryNumber, string Name, string AssetGroupCode, long ConservationId, string? Number,
    DateOnly DocumentDate, string? ReasonName, DateOnly? SuspendedFrom, IReadOnlyList<string> SuspendedBooks, int SuspendedMonths, DateOnly? ExpectedEndDate,
    string? BookGross);

public sealed record AssetByResponsibleRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, string? SerialNumber, string? LocationName,
    DateOnly Since, decimal BookGross, string Kind, decimal Quantity);

public sealed record AssetValueChangeReportRow(long DocumentId, string? Number, string TransactionCode, string ChangeKind, DateOnly DocumentDate, long AssetId,
    string InventoryNumber, string Name, string AssetGroupCode, decimal GrossDelta, decimal DepreciationDelta, decimal ReserveDelta, decimal ReserveRemaining);

public sealed record ActiveImpairmentRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, decimal GrossValue, decimal AccumulatedDepreciation,
    decimal Impairment, decimal NetValue, string? LastNumber, string? LastTransactionCode, DateOnly? LastDate, decimal? LastRecoverableValue);

public sealed record ConservedAssetReportRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, long ConservationId, string? Number,
    DateOnly DocumentDate, string? ReasonName, DateOnly? SuspendedFrom, byte SuspendedBooks, int SuspendedMonths, DateOnly? ExpectedEndDate, decimal BookGross);

/// <summary>Portul rapoartelor M4 (fa.usp_AssetReport_ByResponsible, _Movements, _ValueChanges, _Impairments, _Conservations).</summary>
public interface IOperationReportStore
{
    Task<IReadOnlyList<AssetByResponsibleRow>> ByResponsibleAsync(int companyId, int employeeId, DateOnly atDate, CancellationToken ct);

    Task<IReadOnlyList<AssetMovementDto>> MovementsAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<IReadOnlyList<AssetValueChangeReportRow>> ValueChangesAsync(int companyId, int year, int? assetGroupId, CancellationToken ct);

    Task<IReadOnlyList<ActiveImpairmentRow>> ImpairmentsAsync(int companyId, CancellationToken ct);

    Task<IReadOnlyList<ConservedAssetReportRow>> ConservationsAsync(int companyId, DateOnly month, CancellationToken ct);
}

public static class OperationReportCodes
{
    public const string ByResponsible = "by-responsible";
    public const string Movements = "movements";
    public const string ValueChanges = "value-changes";
    public const string Impairments = "impairments";
    public const string Conservations = "conservations";
}

/// <summary>Bunurile unei persoane la o data (implicit azi).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetsByResponsible(int EmployeeId, DateOnly? AtDate = null) : IQuery<IReadOnlyList<AssetByResponsibleDto>>;

/// <summary>Liniile bonurilor de miscare validate in perioada (implicit luna curenta).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetAssetMovements(DateOnly? From = null, DateOnly? To = null) : IQuery<IReadOnlyList<AssetMovementDto>>;

/// <summary>Modernizarile si reevaluarile anului (implicit anul curent), optional pe o grupa.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetValueChangeReport(int? Year = null, int? AssetGroupId = null) : IQuery<IReadOnlyList<AssetValueChangeReportDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetViewValues)]
public sealed record GetActiveImpairments : IQuery<IReadOnlyList<ActiveImpairmentDto>>;

[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.AssetView)]
public sealed record GetConservedAssets : IQuery<IReadOnlyList<ConservedAssetReportDto>>;

internal sealed class OperationReportHandlers(IOperationReportStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetAssetsByResponsible, IReadOnlyList<AssetByResponsibleDto>>, IQueryHandler<GetAssetMovements, IReadOnlyList<AssetMovementDto>>,
    IQueryHandler<GetValueChangeReport, IReadOnlyList<AssetValueChangeReportDto>>, IQueryHandler<GetActiveImpairments, IReadOnlyList<ActiveImpairmentDto>>,
    IQueryHandler<GetConservedAssets, IReadOnlyList<ConservedAssetReportDto>>
{
    public async Task<IReadOnlyList<AssetByResponsibleDto>> Handle(GetAssetsByResponsible request, CancellationToken cancellationToken)
    {
        ReportChecks.Require(request.EmployeeId > 0, "employeeId", "Alegeți responsabilul.");
        var visible = context.HasPermission(FixedAssetsPermissions.AssetViewValues);
        var rows = await store.ByResponsibleAsync(context.CompanyId, request.EmployeeId, request.AtDate ?? BusinessDay.Today(time), cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(r => new AssetByResponsibleDto(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.SerialNumber, r.LocationName, r.Since,
            RegisterMoney.Text(r.BookGross, visible), r.Kind, r.Quantity.ToString("0.######", CultureInfo.InvariantCulture)))];
    }

    public Task<IReadOnlyList<AssetMovementDto>> Handle(GetAssetMovements request, CancellationToken cancellationToken)
    {
        var (from, to) = ReportText.Period(request.From, request.To, BusinessDay.Today(time));
        ReportChecks.Require(from <= to, "to", "Sfârșitul perioadei este înaintea începutului.");
        ReportChecks.Require(to.DayNumber - from.DayNumber <= 3660, "to", "Perioada are cel mult 10 ani.");
        return store.MovementsAsync(context.CompanyId, from, to, cancellationToken);
    }

    public async Task<IReadOnlyList<AssetValueChangeReportDto>> Handle(GetValueChangeReport request, CancellationToken cancellationToken)
    {
        var year = request.Year ?? BusinessDay.Today(time).Year;
        ReportChecks.Require(year is >= 2000 and <= 2100, "year", "Anul este între 2000 și 2100.");
        var rows = await store.ValueChangesAsync(context.CompanyId, year, request.AssetGroupId, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetValueChangeReportDto(r.DocumentId, r.Number, r.TransactionCode, r.ChangeKind, r.DocumentDate, r.AssetId,
            r.InventoryNumber, r.Name, r.AssetGroupCode, Money(r.GrossDelta), Money(r.DepreciationDelta), Money(r.ReserveDelta), Money(r.ReserveRemaining)))];
    }

    public async Task<IReadOnlyList<ActiveImpairmentDto>> Handle(GetActiveImpairments request, CancellationToken cancellationToken)
    {
        var rows = await store.ImpairmentsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new ActiveImpairmentDto(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, Money(r.GrossValue), Money(r.AccumulatedDepreciation),
            Money(r.Impairment), Money(r.NetValue), r.LastNumber, r.LastTransactionCode, r.LastDate, RegisterMoney.Text(r.LastRecoverableValue, true)))];
    }

    public async Task<IReadOnlyList<ConservedAssetReportDto>> Handle(GetConservedAssets request, CancellationToken cancellationToken)
    {
        var today = BusinessDay.Today(time);
        var visible = context.HasPermission(FixedAssetsPermissions.AssetViewValues);
        var rows = await store.ConservationsAsync(context.CompanyId, new DateOnly(today.Year, today.Month, 1), cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(r => new ConservedAssetReportDto(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.ConservationId, r.Number, r.DocumentDate,
            r.ReasonName, r.SuspendedFrom, ConservationKinds.Books(r.SuspendedBooks), r.SuspendedMonths, r.ExpectedEndDate, RegisterMoney.Text(r.BookGross, visible)))];
    }

    private static string Money(decimal value) => RegisterMoney.Text(value, true)!;
}

/// <summary>Tabelele de export ale rapoartelor M4 (apelate din ExportFixedAssetReport).</summary>
internal static class OperationReportTables
{
    private static readonly Dictionary<string, string> Kinds = new(StringComparer.Ordinal)
    {
        ["IMPROVEMENT"] = "Modernizare", ["REVALUATION"] = "Reevaluare", ["IMPAIRMENT"] = "Depreciere", ["IMPAIRMENT_REVERSAL"] = "Reluare",
    };

    private static readonly Dictionary<string, string> Books = new(StringComparer.Ordinal) { ["BOOK"] = "Contabil", ["TAX"] = "Fiscal", ["IFRS"] = "IFRS" };

    public static bool Handles(string code) => code is OperationReportCodes.ByResponsible or OperationReportCodes.Movements or OperationReportCodes.ValueChanges
        or OperationReportCodes.Impairments or OperationReportCodes.Conservations;

    public static async Task<(ReportTable Table, string FileName)> BuildAsync(ISender sender, ExportFixedAssetReport request, DateOnly today,
        CancellationToken ct)
    {
        switch (request.Code)
        {
            case OperationReportCodes.ByResponsible:
                {
                    var at = request.To ?? today;
                    var rows = await sender.Send(new GetAssetsByResponsible(request.EmployeeId ?? 0, at), ct).ConfigureAwait(false);
                    var values = rows.Any(r => r.BookGross is not null);
                    List<ReportColumn> columns =
                    [
                        new("kind", "Fel"), new("number", "Nr. inventar"), new("name", "Denumire"), new("group", "Grupa"), new("serial", "Seria"),
                        new("location", "Locația"), new("since", "De la"), new("quantity", "Cantitate", true),
                    ];
                    if (values)
                    {
                        columns.Add(new("value", "Valoare contabilă", true));
                    }

                    var lines = rows.Select(r =>
                    {
                        List<string?> line = [r.Kind, r.InventoryNumber, r.Name, r.AssetGroupCode, r.SerialNumber, r.LocationName, ReportText.Day(r.Since),
                            r.Quantity.Replace('.', ',')];
                        if (values)
                        {
                            line.Add(ReportText.Money(r.BookGross));
                        }

                        return (IReadOnlyList<string?>)line;
                    }).ToList();
                    return (new ReportTable("Bunuri pe responsabil", "Pe responsabil", columns, lines,
                        [$"Mijloacele fixe în grija responsabilului la {ReportText.Day(at)}: {rows.Count(r => r.Kind == "MF")}; obiectele de inventar în folosință: {rows.Count(r => r.Kind == "OB")}"]), $"bunuri-responsabil-{at:yyyyMMdd}");
                }

            case OperationReportCodes.Movements:
                {
                    var (from, to) = ReportText.Period(request.From, request.To, today);
                    var rows = await sender.Send(new GetAssetMovements(from, to), ct).ConfigureAwait(false);
                    return (new ReportTable("Mișcări în perioadă", "Miscari", [
                            new("document", "Bonul"), new("date", "Data"), new("number", "Nr. inventar"), new("name", "Denumire"), new("from", "De la"),
                            new("fromResponsible", "Predă"), new("to", "La"), new("toResponsible", "Primește"), new("pending", "Neconfirmat"),
                        ],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[$"{r.TransactionCode} {r.Number}", ReportText.Day(r.DocumentDate), r.InventoryNumber, r.Name,
                            r.FromLocationName, r.FromResponsibleName, r.ToLocationName, r.ToResponsibleName, r.AwaitingReceipt ? "da" : null])],
                        [$"Bonurile de mișcare validate între {ReportText.Day(from)} și {ReportText.Day(to)}; neconfirmate: {rows.Count(r => r.AwaitingReceipt)}"]),
                        $"miscari-mf-{from:yyyyMMdd}-{to:yyyyMMdd}");
                }

            case OperationReportCodes.ValueChanges:
                {
                    var year = request.Year ?? today.Year;
                    var rows = await sender.Send(new GetValueChangeReport(year, request.AssetGroupId), ct).ConfigureAwait(false);
                    return (new ReportTable($"Modernizări și reevaluări {year}", "Modernizari si reevaluari", [
                            new("document", "Documentul"), new("kind", "Felul"), new("date", "Data"), new("number", "Nr. inventar"), new("name", "Denumire"),
                            new("group", "Grupa"), new("gross", "Brut", true), new("depreciation", "Amortizare", true), new("reserve", "Rezervă", true),
                            new("remaining", "Rezervă rămasă", true),
                        ],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[$"{r.TransactionCode} {r.Number}", Kinds.GetValueOrDefault(r.ChangeKind, r.ChangeKind),
                            ReportText.Day(r.DocumentDate), r.InventoryNumber, r.Name, r.AssetGroupCode, ReportText.Money(r.GrossDelta),
                            ReportText.Money(r.DepreciationDelta), ReportText.Money(r.ReserveDelta), ReportText.Money(r.ReserveRemaining)])],
                        [$"Documentele validate în {year}, efectul pe regimul contabil; rezerva rămasă este cea de acum"]), $"modernizari-reevaluari-{year}");
                }

            case OperationReportCodes.Impairments:
                {
                    var rows = await sender.Send(new GetActiveImpairments(), ct).ConfigureAwait(false);
                    return (new ReportTable("Deprecieri active", "Deprecieri", [
                            new("number", "Nr. inventar"), new("name", "Denumire"), new("group", "Grupa"), new("gross", "Brut", true),
                            new("depreciation", "Amortizare", true), new("impairment", "Depreciere", true), new("net", "Valoare netă", true),
                            new("last", "Ultima evaluare"), new("lastDate", "Data"), new("recoverable", "Valoare recuperabilă", true),
                        ],
                        [.. rows.Select(r => (IReadOnlyList<string?>)[r.InventoryNumber, r.Name, r.AssetGroupCode, ReportText.Money(r.GrossValue),
                            ReportText.Money(r.AccumulatedDepreciation), ReportText.Money(r.Impairment), ReportText.Money(r.NetValue),
                            r.LastNumber is null ? null : $"{r.LastTransactionCode} {r.LastNumber}", r.LastDate is { } d ? ReportText.Day(d) : null,
                            ReportText.Money(r.LastRecoverableValue)])],
                        [$"Fișele cu ajustarea pentru depreciere (29xx) deschisă, la {ReportText.Day(today)}"]), $"deprecieri-active-{today:yyyyMMdd}");
                }

            default:
                {
                    var rows = await sender.Send(new GetConservedAssets(), ct).ConfigureAwait(false);
                    var values = rows.Any(r => r.BookGross is not null);
                    List<ReportColumn> columns =
                    [
                        new("number", "Nr. inventar"), new("name", "Denumire"), new("group", "Grupa"), new("document", "Punerea"), new("reason", "Motivul"),
                        new("from", "Suspendat din"), new("books", "Regimuri suspendate"), new("months", "Luni suspendate", true), new("expected", "Repunere estimată"),
                    ];
                    if (values)
                    {
                        columns.Add(new("value", "Valoare contabilă", true));
                    }

                    var lines = rows.Select(r =>
                    {
                        List<string?> line =
                        [
                            r.InventoryNumber, r.Name, r.AssetGroupCode, r.Number, r.ReasonName,
                            r.SuspendedFrom is { } f ? f.ToString("MM.yyyy", CultureInfo.InvariantCulture) : null,
                            string.Join(", ", r.SuspendedBooks.Select(b => Books.GetValueOrDefault(b, b))), r.SuspendedMonths.ToString(CultureInfo.InvariantCulture),
                            r.ExpectedEndDate is { } e ? ReportText.Day(e) : null,
                        ];
                        if (values)
                        {
                            line.Add(ReportText.Money(r.BookGross));
                        }

                        return (IReadOnlyList<string?>)line;
                    }).ToList();
                    return (new ReportTable("Bunuri în conservare", "Conservare", columns, lines,
                        [$"Bunurile în conservare la {ReportText.Day(today)}; lunile suspendate prelungesc durata la repunere"]), $"conservare-{today:yyyyMMdd}");
                }
        }
    }
}
