
using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Receipts;

// Avizul furnizorului (02.04, A4 3.1, 4.1): modelul de citire, comenzile, interogarile si accesul la date. Handlerele sunt in DeliveryNoteHandlers.cs.

public sealed record DeliveryNoteRow(long Id, string Number, int PartnerId, string PartnerName, int WarehouseId, string SupplierDocNo, DateOnly SupplierDocDate, DateTime ArrivedAt,
    DeliveryNoteStatus Status, string? TransportUit, decimal QtyBase, decimal ReceivedBase, byte[] RowVersion);

public sealed record DeliveryNoteHeaderDto(long Id, string Number, int TransactionTypeId, string TransactionCode, int PartnerId, string PartnerName, int? DepotId, int WarehouseId,
    string SupplierDocNo, DateOnly SupplierDocDate, DateTime ArrivedAt, string? VehicleNo, string? DriverName, int? CarrierPartnerId, string? TransportUit, DeliveryNoteStatus Status,
    string? Notes, int CreatedBy, byte[] RowVersion);

/// <summary>Linia avizului: ReceivedBase = ce s-a primit deja pe NIR-uri validate, DraftBase = ce e in NIR-uri in ciorna, OrderLineId = linia de comanda din care vine.</summary>
public sealed record DeliveryNoteLineDto(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal Qty, decimal QtyBase,
    string? SupplierItemCode, string? DeclaredLotCode, DateOnly? DeclaredExpiryDate, decimal? UnitPrice, decimal ReceivedBase, decimal DraftBase, long? OrderLineId);

public sealed record DeliveryNoteOrderRef(long OrderId, string Number);

public sealed record DeliveryNoteReceiptRef(long ReceiptId, string? Number, GoodsReceiptStatus Status);

public sealed record DeliveryNoteDetail(DeliveryNoteHeaderDto Header, IReadOnlyList<DeliveryNoteLineDto> Lines, IReadOnlyList<DeliveryNoteOrderRef> Orders,
    IReadOnlyList<DeliveryNoteReceiptRef> Receipts);

public sealed record DeliveryNoteSaved(long Id, string Number, byte[] RowVersion);

/// <summary>O linie de salvat; UomId gol = UM de baza a articolului. Cantitatea din UM a liniei, convertita de handler prin setul de UM al articolului.</summary>
public sealed record DeliveryNoteLineInput(int ItemVariantId, int? UomId, decimal Qty, string? SupplierItemCode, string? DeclaredLotCode, DateOnly? DeclaredExpiryDate,
    decimal? UnitPrice);

public sealed record DeliveryNoteLineSave(int LineNumber, int ItemVariantId, int UomId, decimal Qty, decimal QtyBase, string? SupplierItemCode, string? DeclaredLotCode,
    DateOnly? DeclaredExpiryDate, decimal? UnitPrice);

public sealed record DeliveryNoteSave(long? Id, int? TransactionTypeId, string? Number, int PartnerId, int? DepotId, int WarehouseId, string SupplierDocNo, DateOnly SupplierDocDate,
    DateTime ArrivedAt, string? VehicleNo, string? DriverName, int? CarrierPartnerId, string? TransportUit, string? Notes, IReadOnlyList<DeliveryNoteLineSave>? Lines, byte[]? RowVersion);

/// <summary>Rezultatul salvarii in SQL: Id-ul, versiunea si Id-urile liniilor, dupa numarul lor, pentru legaturile DELIVER.</summary>
public sealed record DeliveryNoteWritten(long Id, byte[] RowVersion, IReadOnlyDictionary<int, long> LineIds);

public interface ISupplierDeliveryNoteStore
{
    Task<IReadOnlyList<DeliveryNoteRow>> ListAsync(int companyId, DeliveryNoteStatus? status, int? partnerId, bool onlyPending, CancellationToken ct);

    Task<DeliveryNoteDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<DeliveryNoteWritten> SaveAsync(int companyId, DeliveryNoteSave note, int userId, CancellationToken ct);

    /// <summary>Anuleaza avizul si intoarce comenzile din care venea.</summary>
    Task<IReadOnlyList<long>> CancelAsync(int companyId, long id, int userId, CancellationToken ct);

    Task RefreshStatesAsync(int companyId, IReadOnlyCollection<long> ids, int userId, CancellationToken ct);
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record ListSupplierDeliveryNotes(DeliveryNoteStatus? Status = null, int? PartnerId = null, bool OnlyPending = false) : IQuery<IReadOnlyList<DeliveryNoteRow>>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetSupplierDeliveryNote(long Id) : IQuery<DeliveryNoteDetail>;

/// <summary>
/// Inregistreaza (Id gol) sau modifica un aviz manual (AV-MAN): numarul si data avizului furnizorului, masina, soferul, UIT-ul si liniile. Numarul intern vine din seria AV.
/// La modificare, liniile (Lines gol = rămân neschimbate) se inlocuiesc doar cat nu exista NIR legat (53317). Avizul pe aceeasi cheie (numar fara spatii, majuscule) in acelasi an
/// la acelasi furnizor e refuzat (53316).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.DeliveryNoteManage)]
[Audited("Purch.SupplierDeliveryNote.Save")]
public sealed record SaveSupplierDeliveryNote(long? Id, int? TransactionTypeId, int PartnerId, int? DepotId, int WarehouseId, string SupplierDocNo, DateOnly SupplierDocDate,
    DateTime? ArrivedAt, string? VehicleNo, string? DriverName, int? CarrierPartnerId, string? TransportUit, string? Notes, IReadOnlyList<DeliveryNoteLineInput>? Lines,
    byte[]? RowVersion) : ICommand<DeliveryNoteSaved>;

/// <summary>
/// Avizul furnizorului din comanda (AV-CF): asistentul de generare alege liniile de comanda si cantitatile de pe aviz (in UM de baza), iar avizul le preia cu legaturile DELIVER.
/// Furnizorul si gestiunea vin din comanda; gestiunea se poate schimba cu <paramref name="WarehouseId"/>.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.DeliveryNoteManage)]
[Audited("Purch.SupplierDeliveryNote.Generate")]
public sealed record GenerateSupplierDeliveryNote(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks, string SupplierDocNo, DateOnly SupplierDocDate, DateTime? ArrivedAt,
    int? WarehouseId, string? VehicleNo, string? DriverName, int? CarrierPartnerId, string? TransportUit, string? Notes)
    : GenerateFromSourcesCommand<DeliveryNoteSaved>(TransactionTypeId, Picks);

/// <summary>Anuleaza un aviz fara NIR legat; cantitatea redevine disponibila pe comanda (A4 3.1).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.DeliveryNoteManage)]
[Audited("Purch.SupplierDeliveryNote.Cancel")]
public sealed record CancelSupplierDeliveryNote(long Id) : ICommand<bool>;

internal sealed class SaveSupplierDeliveryNoteValidator : AbstractValidator<SaveSupplierDeliveryNote>
{
    public SaveSupplierDeliveryNoteValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.WarehouseId).GreaterThan(0).WithMessage("Alegeți gestiunea.");
        RuleFor(x => x.SupplierDocNo).NotEmpty().MaximumLength(40).WithMessage("Numărul avizului furnizorului este obligatoriu (cel mult 40 de caractere).");
        RuleFor(x => x.VehicleNo).MaximumLength(20).WithMessage("Numărul mașinii are cel mult 20 de caractere.");
        RuleFor(x => x.DriverName).MaximumLength(100).WithMessage("Numele șoferului are cel mult 100 de caractere.");
        RuleFor(x => x.TransportUit).MaximumLength(20).WithMessage("Codul UIT are cel mult 20 de caractere.");
        RuleFor(x => x.Notes).MaximumLength(500).WithMessage("Nota are cel mult 500 de caractere.");
        RuleFor(x => x.Lines).NotEmpty().When(x => x.Id is null).WithMessage("Avizul trebuie să aibă cel puțin o linie.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemVariantId).GreaterThan(0).WithMessage("Alegeți varianta articolului.");
            line.RuleFor(l => l.Qty).GreaterThan(0m).WithMessage("Cantitatea trebuie să fie pozitivă.");
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0m).When(l => l.UnitPrice is not null).WithMessage("Prețul nu poate fi negativ.");
        });
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GenerateSupplierDeliveryNoteValidator : AbstractValidator<GenerateSupplierDeliveryNote>
{
    public GenerateSupplierDeliveryNoteValidator()
    {
        RuleFor(x => x.Picks).NotEmpty().WithMessage("Alegeți cel puțin o linie de comandă.");
        RuleFor(x => x.SupplierDocNo).NotEmpty().MaximumLength(40).WithMessage("Numărul avizului furnizorului este obligatoriu (cel mult 40 de caractere).");
        RuleFor(x => x.VehicleNo).MaximumLength(20).WithMessage("Numărul mașinii are cel mult 20 de caractere.");
        RuleFor(x => x.DriverName).MaximumLength(100).WithMessage("Numele șoferului are cel mult 100 de caractere.");
        RuleFor(x => x.TransportUit).MaximumLength(20).WithMessage("Codul UIT are cel mult 20 de caractere.");
        RuleFor(x => x.Notes).MaximumLength(500).WithMessage("Nota are cel mult 500 de caractere.");
    }
}
