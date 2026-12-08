using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Prices;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Quotations;

/// <summary>
/// Lista de preturi din oferta acceptata (02.04 A2 4.5 pasul 4; A1 3.6, SourceQuotationId): o ciorna a furnizorului, in moneda ofertei, cu liniile acceptate
/// si codificate (varianta, UM-ul, pragul, pretul si reducerea), valabila implicit de azi pana la valabilitatea ofertei. Se activeaza din ecranul listelor, cu
/// regulile obisnuite (inlocuirea listei vechi, 53004 la alta suprapunere).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.PriceListManage)]
[Audited("Purch.SupplierQuotation.CreatePriceList")]
public sealed record CreatePriceListFromQuotation(long QuotationId, string Code, string Name, DateOnly? ValidFrom = null, DateOnly? ValidTo = null) : ICommand<PurchasingSaved>;

internal sealed class CreatePriceListFromQuotationValidator : AbstractValidator<CreatePriceListFromQuotation>
{
    public CreatePriceListFromQuotationValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30).WithMessage("Codul listei este obligatoriu (cel mult 30 de caractere).");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200).WithMessage("Denumirea listei este obligatorie (cel mult 200 de caractere).");
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidFrom is not null && x.ValidTo is not null)
            .WithMessage("Sfârșitul valabilității nu poate fi înaintea începutului.");
    }
}

internal sealed class CreatePriceListFromQuotationHandler(IQuotationStore quotations, ISupplierPriceStore prices, ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<CreatePriceListFromQuotation, PurchasingSaved>
{
    public async Task<PurchasingSaved> Handle(CreatePriceListFromQuotation request, CancellationToken cancellationToken)
    {
        var quotation = await quotations.GetAsync(context.CompanyId, request.QuotationId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Oferta nu există.");
        var h = quotation.Header;
        if (h.Status is not (QuotationStatus.Accepted or QuotationStatus.Closed))
        {
            throw new ErpException(ErpErrorKind.Conflict, QuotationErrorCodes.NotAccepted, "Lista de prețuri se creează doar dintr-o ofertă acceptată.");
        }

        // Doar liniile acceptate si codificate: lista de preturi sta pe varianta (A1 3.6); alternativa necodificata se codifica intai.
        var lines = quotation.Lines.Where(l => l.Decision == 1 && l.ItemVariantId is not null)
            .Select(l => new PriceLineInput(l.ItemVariantId!.Value, l.UomId, l.MinQty, l.UnitPrice, l.DiscountPct, null, null)).ToList();
        if (lines.Count == 0)
        {
            throw new ErpException(ErpErrorKind.Conflict, QuotationErrorCodes.NotAccepted, "Oferta nu are linii acceptate și codificate pentru o listă de prețuri.");
        }

        var validFrom = request.ValidFrom ?? OrderDays.Today(time);
        var validTo = request.ValidTo ?? h.ValidUntil;
        if (validTo < validFrom)
        {
            throw new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["validTo"] = ["Oferta nu mai este valabilă la data de început a listei."] });
        }

        // SourceQuotationId e int in lista de preturi (A1.2); identificatorii ofertelor nu depasesc int in practica, dar conversia e verificata.
        var source = h.Id <= int.MaxValue ? (int)h.Id : throw new ErpException(ErpErrorKind.Conflict, "PURCH_INVALID_DATA", "Identificatorul ofertei nu încape în listă.");
        var saved = await prices.SaveAsync(context.CompanyId, new SaveSupplierPriceList(null, h.PartnerId, request.Code.Trim(), request.Name.Trim(),
            h.CurrencyCode.ToUpperInvariant(), false, validFrom, validTo, source, $"Din oferta {h.Number ?? h.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)}", lines, null),
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierPriceList", saved.Id, new { request.QuotationId, request.Code, h.CurrencyCode, validFrom, validTo, Lines = lines.Count });
        return saved;
    }
}
