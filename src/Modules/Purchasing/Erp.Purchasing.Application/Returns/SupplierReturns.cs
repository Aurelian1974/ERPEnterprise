using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Returns;

// Returul la furnizor (02.04, A4 3.5, 4.11; pasul A4.3): din NIR (RT-NIR), cu lotul, pretul si costul liniei NIR-ului, sau manual (RT-MAN).

public sealed record SupplierReturnRow(long Id, string? Number, int PartnerId, string PartnerName, int WarehouseId, DateOnly ReturnDate, SupplierReturnStatus Status,
    string CurrencyCode, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon, bool ExpectCreditNote, byte[] RowVersion)
{
    /// <summary>Returul pe care îl stornează; null la un retur obișnuit.</summary>
    public long? ReversalOfId { get; init; }
}

public sealed record SupplierReturnHeaderDto(long Id, string? Number, int TransactionTypeId, string TransactionCode, TransactionMode TransactionMode, int PartnerId,
    string PartnerName, int? DepotId, int WarehouseId, DateOnly ReturnDate, string CurrencyCode, decimal ExchangeRate, int? ReasonId, string? Reason, bool ExpectCreditNote,
    string? TransportUit, string? VehicleNo, string? DriverName, SupplierReturnStatus Status, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon,
    decimal CostAmountRon, DateTime? ValidatedAt, string? Notes, byte[] RowVersion)
{
    /// <summary>Returul pe care îl stornează; null la un retur obișnuit.</summary>
    public long? ReversalOfId { get; init; }

    public string? ReversalOfNumber { get; init; }

    /// <summary>Stornarea returului; null cât e valabil.</summary>
    public long? ReversedById { get; init; }

    public string? ReversedByNumber { get; init; }
}

public sealed record SupplierReturnLineDto(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal UomFactor,
    decimal Qty, decimal QtyBase, int? LotId, string? LotCode, int? SerialId, string? SerialNo, long? SourceReceiptLineId, long? SourceTrackingId, long? SourceReceiptId,
    string? SourceReceiptNumber, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal NetAmount, decimal NetAmountRon, decimal VatAmountRon,
    decimal? UnitCostRon, decimal? CostAmountRon, int? CostCenterId, int? ProjectId, long? StockMovementId, decimal? InvoicedQtyBase);

public sealed record SupplierReturnDetail(SupplierReturnHeaderDto Header, IReadOnlyList<SupplierReturnLineDto> Lines);

public sealed record SupplierReturnSaved(long Id, byte[] RowVersion);

public sealed record SupplierReturnValidated(long Id, string Number, decimal NetAmountRon, decimal CostAmountRon, IReadOnlyList<long> StockMovementIds, byte[] RowVersion);

public sealed record SupplierReturnReversed(long ReversalId, string Number, IReadOnlyList<long> StockMovementIds, byte[] RowVersion);

// ---------- Accesul la date ----------

public sealed record ReturnLineSave(short LineNumber, int ItemVariantId, int UomId, decimal UomFactor, decimal Qty, decimal QtyBase, int? LotId, string? LotCode, int? SerialId,
    string? SerialNo, long? SourceReceiptLineId, long? SourceTrackingId, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal NetAmount, decimal NetAmountRon,
    decimal VatAmountRon, decimal? UnitCostRon, decimal? CostAmountRon, int? CostCenterId, int? ProjectId);

public sealed record ReturnSave(long? Id, int TransactionTypeId, int PartnerId, int? DepotId, int WarehouseId, DateOnly ReturnDate, string CurrencyCode, decimal ExchangeRate,
    int? ReasonId, string? Reason, bool ExpectCreditNote, string? TransportUit, string? VehicleNo, string? DriverName, string? Notes, decimal NetAmount, decimal NetAmountRon,
    decimal VatAmountRon, decimal CostAmountRon, IReadOnlyList<ReturnLineSave> Lines, byte[]? RowVersion);

public sealed record ReturnWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<int, long> LineIds);

/// <summary>
/// Un rând de urmărire al unei linii de NIR, cu ce trebuie returului: prețul, costul, TVA-ul, lotul, cât s-a returnat deja, cât s-a returnat ca nefacturat
/// (<c>LineReturnedUninvoicedBase</c>, pe retururi validate) și cât s-a facturat.
/// </summary>
public sealed record ReturnReceiptLine(long ReceiptId, string ReceiptNumber, int PartnerId, int? DepotId, int WarehouseId, string CurrencyCode, decimal ExchangeRate, long LineId,
    int ItemVariantId, int UomId, decimal UomFactor, decimal AcceptedQtyBase, decimal UnitPrice, decimal DiscountPct, int VatRateId, decimal VatPercent, decimal UnitCostRon,
    int? CostCenterId, int? ProjectId, long TrackingId, short Seq, decimal TrackingQtyBase, int? LotId, string? LotCode, int? SerialId, string? SerialNo, decimal ReturnedBase,
    decimal LineReturnedUninvoicedBase, decimal InvoicedBase, decimal? EntryCostRon, decimal EntryReturnedBase, decimal EntryReturnedCostRon);

/// <summary>Mișcarea și costul unei linii (prima mișcare și suma costurilor, când linia iese din mai multe loturi); InvoicedQtyBase = cât s-a contat ca marfă deja facturată (null la linia fără NIR și la stornare).</summary>
public sealed record ReturnMovement(long LineId, long StockMovementId, decimal CostAmountRon, decimal? InvoicedQtyBase = null);

/// <summary>Stornarea scrisă: documentul nou și linia lui pentru fiecare linie a originalului.</summary>
public sealed record ReturnReversalWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<long, long> LineMap);

public interface ISupplierReturnStore
{
    Task<IReadOnlyList<SupplierReturnRow>> ListAsync(int companyId, SupplierReturnStatus? status, int? partnerId, long? receiptId, CancellationToken ct);

    Task<SupplierReturnDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<ReturnReceiptLine>> GetReceiptLinesAsync(int companyId, IReadOnlyCollection<long> receiptLineIds, CancellationToken ct);

    Task<ReturnWritten> SaveAsync(int companyId, ReturnSave save, int userId, CancellationToken ct);

    Task<byte[]> ValidateAsync(int companyId, long id, string number, DateOnly today, int userId, CancellationToken ct);

    Task SetMovementsAsync(int companyId, long id, IReadOnlyList<ReturnMovement> movements, CancellationToken ct);

    Task CancelAsync(int companyId, long id, int userId, CancellationToken ct);

    Task<ReturnReversalWritten> ReverseAsync(int companyId, long id, string number, DateOnly date, DateOnly today, string reason, int userId, CancellationToken ct);
}

// ---------- Cereri ----------

/// <summary>Retururile firmei, din gestiunile permise utilizatorului; filtrabile pe stare, furnizor sau NIR-ul sursă.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record ListSupplierReturns(SupplierReturnStatus? Status = null, int? PartnerId = null, long? ReceiptId = null) : IQuery<IReadOnlyList<SupplierReturnRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetSupplierReturn(long Id) : IQuery<SupplierReturnDetail>;

/// <summary>
/// Returul din NIR (RT-NIR, A4 4.11 pasul 1): asistentul alege liniile NIR-urilor validate și cantitățile (UM de bază, sau UM-ul liniei NIR-ului
/// cu QtyInReceiptUom, pe care îl transformă serverul); cantitatea se împarte pe loturile liniei, în
/// ordinea lor, din ce n-a fost încă returnat. Furnizorul, gestiunea și moneda sunt aceleași pe toate liniile (53321). Legăturile RETURN rămân în ciornă până la validare.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReturnEdit)]
[Audited("Purch.SupplierReturn.Generate")]
public sealed record GenerateSupplierReturn(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, DateOnly? ReturnDate, int? ReasonId, string? Reason,
    bool ExpectCreditNote = true, string? Notes = null, bool QtyInReceiptUom = false)
    : GenerateFromSourcesCommand<SupplierReturnSaved>(TransactionTypeId, Picks), IGenerateFromSources
{
    bool IGenerateFromSources.PicksInSourceUom => QtyInReceiptUom;
}

/// <summary>
/// O linie de retur: din NIR (SourceTrackingId, rândul de urmărire al liniei NIR-ului; prețul și costul vin din NIR) sau manuală (varianta, UM-ul, lotul, prețul și TVA-ul
/// introduse; doar cu Purch.Return.Manual și pe o tranzacție care permite linii manuale).
/// </summary>
public sealed record SupplierReturnLineInput(long? SourceTrackingId, int ItemVariantId, int? UomId, decimal Qty, int? LotId, int? SerialId, decimal? UnitPrice, int? VatRateId);

/// <summary>Salvează ciorna returului (Id gol = retur manual nou, RT-MAN). Liniile se înlocuiesc; ale unui retur din NIR păstrează legăturile RETURN în ciornă.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReturnEdit)]
[Audited("Purch.SupplierReturn.Save")]
public sealed record SaveSupplierReturn(long? Id, int? TransactionTypeId, int PartnerId, int WarehouseId, DateOnly ReturnDate, string? CurrencyCode, int? ReasonId, string? Reason,
    bool ExpectCreditNote, string? TransportUit, string? VehicleNo, string? DriverName, string? Notes, IReadOnlyList<SupplierReturnLineInput> Lines, byte[]? RowVersion)
    : ICommand<SupplierReturnSaved>;

/// <summary>
/// Validează returul într-o singură tranzacție (A4 4.11 pasul 4): numărul din seria RT, mișcarea RETURN_TO_SUPPLIER la costul liniei NIR-ului (cost impus, Stocuri S3 3.2),
/// legăturile RETURN active, ReturFurnizorValidat în outbox cu blocul contabil. Luna închisă e refuzată și fără Stocuri licențiate.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReturnValidate)]
[Audited("Purch.SupplierReturn.Validate")]
public sealed record ValidateSupplierReturn(long Id) : ICommand<SupplierReturnValidated>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReturnEdit)]
[Audited("Purch.SupplierReturn.Cancel")]
public sealed record CancelSupplierReturn(long Id) : ICommand<bool>;

/// <summary>
/// Stornarea unui retur validat, întreg (A4 4.11; R216): retur nou cu număr din seria RT, mișcările stornate la costul lor, legăturile RETURN dezactivate (marfa se poate
/// returna din nou) și ReturFurnizorStornat, după care nota returului se inversează cu sumele ei. Returul cu notă de credit (FS-RT), și în ciornă, e refuzat (53324).
/// Data implicită e azi.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReturnValidate)]
[Audited("Purch.SupplierReturn.Reverse")]
public sealed record ReverseSupplierReturn(long Id, DateOnly? ReversalDate, string? Reason) : ICommand<SupplierReturnReversed>;

internal sealed class ReverseSupplierReturnValidator : AbstractValidator<ReverseSupplierReturn>
{
    public ReverseSupplierReturnValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Stornarea returului cere un motiv.").MaximumLength(500).WithMessage("Motivul are cel mult 500 de caractere.");
    }
}

internal sealed class GenerateSupplierReturnValidator : AbstractValidator<GenerateSupplierReturn>
{
    public GenerateSupplierReturnValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie de NIR de returnat.");
        RuleForEach(x => x.Picks).Must(p => p.SourceDocumentType == PurchaseDocumentTypes.GoodsReceipt && p.SourceLineId is not null && p.Qty is > 0m)
            .WithMessage("Returul preia linii de NIR, cu cantitate pozitivă.");
        // În UM-ul NIR-ului, cantitatea se înmulțește cu factorul înaintea comparării cu disponibilul: fără limită ar depăși tipul decimal (500 în loc de 400, NET-10).
        RuleForEach(x => x.Picks).Must(p => p.Qty is not { } qty || PreviewLimits.Accepts(qty)).When(x => x.QtyInReceiptUom)
            .WithMessage("Cantitatea returnată e prea mare sau are mai mult de șase zecimale.");
        RuleFor(x => x).Must(x => x.ReasonId is not null || !string.IsNullOrWhiteSpace(x.Reason)).WithMessage("Returul la furnizor cere un motiv.")
            .OverridePropertyName("Reason");
        RuleFor(x => x.Reason).MaximumLength(500).WithMessage("Motivul are cel mult 500 de caractere.");
    }
}

internal sealed class SaveSupplierReturnValidator : AbstractValidator<SaveSupplierReturn>
{
    public SaveSupplierReturnValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Returul are cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.Qty).GreaterThan(0m).WithMessage("Cantitatea returnată trebuie să fie pozitivă.");
            // Cantitatea se înmulțește cu factorul și cu prețul: fără limită ar depăși tipul decimal (500 în loc de 400, NET-10).
            l.RuleFor(x => x.Qty).Must(PreviewLimits.Accepts).When(x => x.Qty > 0m).WithMessage("Cantitatea returnată e prea mare sau are mai mult de șase zecimale.");
            l.RuleFor(x => x.UnitPrice).Must(p => PreviewLimits.Accepts(p!.Value)).When(x => x.UnitPrice is >= 0m)
                .WithMessage("Prețul e prea mare sau are mai mult de șase zecimale.");
            l.RuleFor(x => x.UnitPrice).NotNull().GreaterThanOrEqualTo(0m).When(x => x.SourceTrackingId is null)
                .WithMessage("Linia manuală cere prețul cerut furnizorului.");
        });
        RuleFor(x => x).Must(x => x.ReasonId is not null || !string.IsNullOrWhiteSpace(x.Reason)).WithMessage("Returul la furnizor cere un motiv.")
            .OverridePropertyName("Reason");
        RuleFor(x => x.Reason).MaximumLength(500).WithMessage("Motivul are cel mult 500 de caractere.");
        RuleFor(x => x.TransportUit).MaximumLength(40).WithMessage("Codul UIT are cel mult 40 de caractere.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal static class ReturnErrors
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Returul nu există.");

    /// <summary>Cantitatea și prețul sunt în limite, dar rezultatul lor nu încape în coloane.</summary>
    public static ErpException TooLarge(int line) => new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [string.Create(CultureInfo.InvariantCulture, $"lines[{line - 1}].qty")] = ["Cantitatea sau valoarea liniei este prea mare."],
    });

    public static ErpException TotalTooLarge() => new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["lines"] = ["Valoarea totală a returului este prea mare."],
    });

    public static ErpException TrackingMismatch(string message) => new(ErpErrorKind.Conflict, PurchaseReturnErrorCodes.ReturnTrackingMismatch, message);
}
