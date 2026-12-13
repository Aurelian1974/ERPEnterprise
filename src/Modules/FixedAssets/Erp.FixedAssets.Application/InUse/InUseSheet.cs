using System.Globalization;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Reports;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;
using FluentValidation;

namespace Erp.FixedAssets.Application.InUse;

// Fisa obiectelor de inventar pe persoana si pe locatie la o data si „Bunurile mele” cu confirmarea primirii (02.15 M6 3.4, decizia 8; pasul M6.5;
// ecranul m6-03; M6-A7). Pozitiile si miscarile vin din jurnal (fa.usp_InUseSheet); mijloacele fixe ale persoanei, optional, din raportul pe
// responsabil (M4). Sumele pleaca spre client ca text invariant; valorile lipsesc fara dreptul de valori sau cand fisa se cere fara ele.

/// <summary>O pozitie pe fisa la data: articolul, numarul individual, cantitatea, valorile, data darii, documentul si ultima confirmare a primirii.</summary>
public sealed record InUseSheetPositionDto(long Id, int ItemId, string ItemCode, string ItemName, string UomCode, string? IndividualNumber, string Quantity,
    string? UnitValue, string? Value, DateOnly IssuedOn, DateOnly PlacedOn, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
    string? IssueNumber, string TransactionCode, DateOnly? LastConfirmedOn);

/// <summary>O miscare a pozitiilor persoanei sau locatiei in perioada fisei (ISSUE, TRANSFER_OUT/IN, RETURN_OUT/IN, WRITE_OFF, REVERSAL).</summary>
public sealed record InUseSheetMovementDto(DateOnly MovementDate, string MovementType, long InUseRecordId, string ItemName, string? IndividualNumber,
    string Quantity, string? Value, string? DocumentNumber, string? TransactionCode);

/// <summary>Un mijloc fix al persoanei pe fisa (optional): numarul de inventar, denumirea, locul, de cand si valoarea bruta BOOK.</summary>
public sealed record InUseSheetAssetDto(long Id, string InventoryNumber, string Name, string? LocationName, DateOnly Since, string? BookGross);

/// <summary>
/// Un bun al tertilor pe fisa (optional, „Include bunurile tertilor”, m6-03; pasul M7.7b): primit pana la data fisei si nerestituit la ea, in grija
/// persoanei (sau pe locatie, la fisa locatiei); contul extrabilantier, proprietarul, contractul si valoarea declarata.
/// </summary>
public sealed record InUseSheetThirdPartyDto(long Id, string? InventoryNumber, string Name, string OffBalanceAccountCode, string OwnerName,
    string? ContractNumber, DateOnly? ContractEnd, string LocationName, DateOnly ReceivedOn, string? DeclaredValue);

/// <summary>
/// O miscare a unui bun al tertilor in perioada fisei (plan 5.1, sesiunea 6 E10): primirea (Received = true, la ReceivedOn) sau restituirea proprietarului
/// (la ReturnedOn). Persoana si locatia sunt cele curente ale bunului: mutarea intre persoane nu are istoric.
/// </summary>
public sealed record InUseSheetThirdPartyMovementDto(DateOnly Date, bool Received, long Id, string? InventoryNumber, string Name, string OwnerName,
    string? DeclaredValue);

/// <summary>Fisa la data: antetul, pozitiile, miscarile din perioada, mijloacele fixe si bunurile tertilor (optional), valoarea totala si ultima confirmare.</summary>
public sealed record InUseSheetDto(DateOnly Date, DateOnly? FromDate, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
    IReadOnlyList<InUseSheetPositionDto> Positions, IReadOnlyList<InUseSheetMovementDto> Movements, IReadOnlyList<InUseSheetAssetDto>? Assets,
    string? Value, DateOnly? LastConfirmedOn, IReadOnlyList<InUseSheetThirdPartyDto>? ThirdParty = null,
    IReadOnlyList<InUseSheetThirdPartyMovementDto>? ThirdPartyMovements = null);

public sealed record InUseSheetPositionRow(long Id, int ItemId, string ItemCode, string ItemName, string UomCode, string? IndividualNumber, decimal Quantity,
    decimal UnitValue, decimal Value, DateOnly IssuedOn, DateOnly PlacedOn, int? EmployeeId, string? EmployeeName, int? LocationId, string? LocationName,
    string? IssueNumber, string TransactionCode, DateOnly? LastConfirmedOn);

public sealed record InUseSheetMovementRow(DateOnly MovementDate, string MovementType, long InUseRecordId, string ItemName, string? IndividualNumber,
    decimal Quantity, decimal Value, string? DocumentNumber, string? TransactionCode);

public sealed record InUseSheetData(string? EmployeeName, string? LocationName, IReadOnlyList<InUseSheetPositionRow> Positions,
    IReadOnlyList<InUseSheetMovementRow> Movements);

/// <summary>O persoana cu pozitii in folosinta neconfirmate in anul datei (pasul 5.1): pozitiile, cele neconfirmate si ultima ei confirmare.</summary>
public sealed record UnconfirmedReceiptDto(int EmployeeId, string EmployeeNo, string EmployeeName, int Positions, int Unconfirmed, DateOnly? LastConfirmedOn);

/// <summary>Rezultatul confirmarii: cate pozitii au fost confirmate acum (cele deja confirmate in anul datei raman).</summary>
public sealed record InUseReceiptConfirmed(int Confirmed);

/// <summary>Portul fisei si al confirmarii (fa.usp_InUseSheet, fa.usp_InUseReceipt_Confirm, fa.usp_User_Employee).</summary>
public interface IInUseSheetStore
{
    Task<InUseSheetData> SheetAsync(int companyId, int? employeeId, int? locationId, DateOnly atDate, DateOnly? fromDate, CancellationToken ct);

    Task<int?> EmployeeOfUserAsync(int userId, CancellationToken ct);

    Task<int> ConfirmAsync(int companyId, int userId, DateOnly atDate, IReadOnlyCollection<long> recordIds, CancellationToken ct);

    Task<IReadOnlyList<UnconfirmedReceiptDto>> UnconfirmedAsync(int companyId, DateOnly atDate, CancellationToken ct);
}

/// <summary>Fisa pe persoana (EmployeeId) sau pe locatie (LocationId) la data (implicit azi); From = inceputul miscarilor (implicit 1 ianuarie).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetInUseSheet(int? EmployeeId, int? LocationId, DateOnly? Date = null, DateOnly? From = null, bool IncludeAssets = false,
    bool ShowValues = true, bool IncludeThirdParty = false) : IQuery<InUseSheetDto>;

/// <summary>Persoanele care nu au confirmat primirea in anul datei (implicit azi): lista din spatele randului „De facut” al tabloului de bord.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record GetUnconfirmedReceipts(DateOnly? Date = null) : IQuery<IReadOnlyList<UnconfirmedReceiptDto>>;

/// <summary>Fisa tiparita (PDF, cu randurile de semnatura).</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseView)]
public sealed record PrintInUseSheet(int? EmployeeId, int? LocationId, DateOnly? Date = null, DateOnly? From = null, bool IncludeAssets = false,
    bool ShowValues = true, bool IncludeThirdParty = false) : IQuery<ExportedFile>;

/// <summary>„Bunurile mele”: fisa angajatului utilizatorului la azi, cu mijloacele fixe; 404 FA_INUSE_NO_EMPLOYEE fara angajat.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseConfirmReceipt)]
public sealed record GetMyInUseItems : IQuery<InUseSheetDto>;

/// <summary>Confirmarea primirii pozitiilor alese (toate, fara lista) de catre angajatul utilizatorului, la azi.</summary>
[Module(FixedAssetsModule.Code)]
[RequiresPermission(FixedAssetsPermissions.InUseConfirmReceipt)]
[Audited("FixedAssets.InUse.ConfirmReceipt")]
public sealed record ConfirmInUseReceipt(IReadOnlyList<long>? RecordIds) : ICommand<InUseReceiptConfirmed>;

public sealed class GetInUseSheetValidator : AbstractValidator<GetInUseSheet>
{
    public GetInUseSheetValidator()
    {
        RuleFor(x => x).Must(x => x.EmployeeId is > 0 || x.LocationId is > 0).WithName("employeeId").WithMessage("Alegeți persoana sau locația.");
        RuleFor(x => x).Must(x => x.From is null || x.Date is null || x.From <= x.Date).WithName("from")
            .WithMessage("Începutul perioadei este după data fișei.");
    }
}

public sealed class PrintInUseSheetValidator : AbstractValidator<PrintInUseSheet>
{
    public PrintInUseSheetValidator()
    {
        RuleFor(x => x).Must(x => x.EmployeeId is > 0 || x.LocationId is > 0).WithName("employeeId").WithMessage("Alegeți persoana sau locația.");
        RuleFor(x => x).Must(x => x.From is null || x.Date is null || x.From <= x.Date).WithName("from")
            .WithMessage("Începutul perioadei este după data fișei.");
    }
}

public sealed class ConfirmInUseReceiptValidator : AbstractValidator<ConfirmInUseReceipt>
{
    public ConfirmInUseReceiptValidator() =>
        RuleFor(x => x.RecordIds).Must(ids => ids is null || ids.Count <= 1000).WithMessage("Cel mult 1.000 de poziții pe confirmare.");
}

/// <summary>Formularul tiparit al fisei (QuestPDF, in Infrastructure).</summary>
public interface IInUseSheetPrinter
{
    byte[] Print(InUseSheetDto sheet, CompanySnapshotDto company);
}

internal sealed class InUseSheetHandlers(IInUseSheetStore store, IOperationReportStore reports, IThirdPartyAssetStore thirdParty, IInUseSheetPrinter printer,
    ICompanyDirectory companies, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetInUseSheet, InUseSheetDto>, IQueryHandler<PrintInUseSheet, ExportedFile>, IQueryHandler<GetMyInUseItems, InUseSheetDto>,
    ICommandHandler<ConfirmInUseReceipt, InUseReceiptConfirmed>, IQueryHandler<GetUnconfirmedReceipts, IReadOnlyList<UnconfirmedReceiptDto>>
{
    public const string NoEmployee = "FA_INUSE_NO_EMPLOYEE";

    public Task<IReadOnlyList<UnconfirmedReceiptDto>> Handle(GetUnconfirmedReceipts request, CancellationToken cancellationToken) =>
        store.UnconfirmedAsync(context.CompanyId, request.Date ?? BusinessDay.Today(time), cancellationToken);

    public Task<InUseSheetDto> Handle(GetInUseSheet request, CancellationToken cancellationToken) =>
        SheetAsync(request.EmployeeId, request.LocationId, request.Date, request.From, request.IncludeAssets, request.ShowValues, cancellationToken,
            includeThirdParty: request.IncludeThirdParty);

    public async Task<ExportedFile> Handle(PrintInUseSheet request, CancellationToken cancellationToken)
    {
        var sheet = await SheetAsync(request.EmployeeId, request.LocationId, request.Date, request.From, request.IncludeAssets, request.ShowValues,
            cancellationToken, includeThirdParty: request.IncludeThirdParty).ConfigureAwait(false);
        var company = await companies.GetAtAsync(context.CompanyId, sheet.Date, cancellationToken).ConfigureAwait(false);
        var who = request.EmployeeId is > 0 ? $"persoana-{request.EmployeeId}" : $"locatia-{request.LocationId}";
        return new ExportedFile($"fisa-obiecte-inventar-{who}-{sheet.Date:yyyyMMdd}.pdf", "application/pdf", printer.Print(sheet, company));
    }

    public async Task<InUseSheetDto> Handle(GetMyInUseItems request, CancellationToken cancellationToken)
    {
        var employeeId = await store.EmployeeOfUserAsync(context.UserId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.NotFound(NoEmployee, "Utilizatorul nu este legat de un angajat: nu are bunuri în folosință.");
        return await SheetAsync(employeeId, null, null, null, true, true, cancellationToken, own: true, includeThirdParty: true).ConfigureAwait(false);
    }

    public async Task<InUseReceiptConfirmed> Handle(ConfirmInUseReceipt request, CancellationToken cancellationToken)
    {
        var confirmed = await store.ConfirmAsync(context.CompanyId, context.UserId, BusinessDay.Today(time), request.RecordIds ?? [], cancellationToken)
            .ConfigureAwait(false);
        return new InUseReceiptConfirmed(confirmed);
    }

    private async Task<InUseSheetDto> SheetAsync(int? employeeId, int? locationId, DateOnly? date, DateOnly? from, bool includeAssets, bool showValues,
        CancellationToken ct, bool own = false, bool includeThirdParty = false)
    {
        var at = date ?? BusinessDay.Today(time);
        var start = from ?? new DateOnly(at.Year, 1, 1);
        // Persoana isi vede valorile proprii; altfel valorile cer dreptul de valori al obiectelor de inventar (vederea, M6.1) si optiunea fisei.
        var values = showValues && (own || context.HasPermission(FixedAssetsPermissions.InUseView));
        var data = await store.SheetAsync(context.CompanyId, employeeId is > 0 ? employeeId : null, locationId is > 0 ? locationId : null, at, start, ct)
            .ConfigureAwait(false);

        IReadOnlyList<InUseSheetAssetDto>? assets = null;
        if (includeAssets && employeeId is > 0)
        {
            var rows = await reports.ByResponsibleAsync(context.CompanyId, employeeId.Value, at, ct).ConfigureAwait(false);
            var assetValues = values && (own || context.HasPermission(FixedAssetsPermissions.AssetViewValues));
            assets = [.. rows.Where(r => r.Kind == "MF").Select(r => new InUseSheetAssetDto(r.Id, r.InventoryNumber, r.Name, r.LocationName, r.Since,
                assetValues ? Text(r.BookGross) : null))];
        }

        IReadOnlyList<InUseSheetThirdPartyDto>? goods = null;
        IReadOnlyList<InUseSheetThirdPartyMovementDto>? goodsMoves = null;
        if (includeThirdParty)
        {
            // Bunurile primite pana la data si nerestituite la ea; persoana si locatia sunt cele curente ale fisei bunului (fara istoric).
            var rows = (await thirdParty.ListAsync(context.CompanyId, null, null, employeeId is > 0 ? employeeId : null, null, null, ct).ConfigureAwait(false))
                .Where(r => r.Status != 9 && (employeeId is > 0 || r.LocationId == locationId)).ToList();
            // Plan 5.1 (E10): primirile si restituirile din perioada fisei, in ordinea datei.
            goodsMoves = [.. rows.Where(r => r.ReceivedOn >= start && r.ReceivedOn <= at).Select(r => (Date: r.ReceivedOn, Received: true, Row: r))
                .Concat(rows.Where(r => r.ReturnedOn is { } back && back >= start && back <= at).Select(r => (Date: r.ReturnedOn!.Value, Received: false, Row: r)))
                .OrderBy(m => m.Date).ThenBy(m => m.Row.Id)
                .Select(m => new InUseSheetThirdPartyMovementDto(m.Date, m.Received, m.Row.Id, m.Row.InventoryNumber, m.Row.Name, m.Row.OwnerName,
                    values ? Text(m.Row.DeclaredValue) : null))];
            goods = [.. rows.Where(r => r.ReceivedOn <= at && (r.ReturnedOn is null || r.ReturnedOn > at))
                .Select(r => new InUseSheetThirdPartyDto(r.Id, r.InventoryNumber, r.Name, r.OffBalanceAccountCode, r.OwnerName, r.ContractNumber, r.ContractEnd,
                    r.LocationName, r.ReceivedOn, values ? Text(r.DeclaredValue) : null))];
        }

        return new InUseSheetDto(at, start, employeeId, data.EmployeeName, locationId, data.LocationName,
            [.. data.Positions.Select(p => new InUseSheetPositionDto(p.Id, p.ItemId, p.ItemCode, p.ItemName, p.UomCode, p.IndividualNumber, Qty(p.Quantity),
                values ? Price(p.UnitValue) : null, values ? Text(p.Value) : null, p.IssuedOn, p.PlacedOn, p.EmployeeId, p.EmployeeName, p.LocationId,
                p.LocationName, p.IssueNumber, p.TransactionCode, p.LastConfirmedOn))],
            [.. data.Movements.Select(m => new InUseSheetMovementDto(m.MovementDate, m.MovementType, m.InUseRecordId, m.ItemName, m.IndividualNumber,
                Qty(m.Quantity), values ? Text(m.Value) : null, m.DocumentNumber, m.TransactionCode))],
            assets, values ? Text(data.Positions.Sum(p => p.Value)) : null,
            data.Positions.Count == 0 ? null : data.Positions.Any(p => p.LastConfirmedOn is null) ? null : data.Positions.Min(p => p.LastConfirmedOn),
            goods, goodsMoves);
    }

    private static string Text(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Price(decimal v) => v.ToString("0.00####", CultureInfo.InvariantCulture);

    private static string Qty(decimal v) => v.ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>IInUseQuery pentru celelalte module (HR, M7): pozitiile persoanei la data, din aceeasi procedura ca fisa.</summary>
public sealed class InUseQuery(IInUseSheetStore store) : IInUseQuery
{
    public async Task<IReadOnlyList<InUsePositionDto>> GetByEmployeeAsync(int companyId, int employeeId, DateOnly date, CancellationToken ct)
    {
        var data = await store.SheetAsync(companyId, employeeId, null, date, date, ct).ConfigureAwait(false);
        return [.. data.Positions.Select(p => new InUsePositionDto(p.Id, p.IndividualNumber, p.ItemId, p.ItemName, p.Quantity, p.UnitValue, p.LocationId,
            p.IssuedOn))];
    }
}
