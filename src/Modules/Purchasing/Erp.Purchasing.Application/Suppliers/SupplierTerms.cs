using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Suppliers;

/// <summary>
/// Conditiile comerciale ale furnizorului in firma (A1 3.4), complete, pentru fisa partenerului (tab-ul Achizitii). Furnizorul fara rand primeste
/// valorile implicite si RowVersion gol (nu se scrie nimic pana la prima salvare).
/// </summary>
public sealed record SupplierTermsDetail(int PartnerId, string PartnerName, string CurrencyCode, short PaymentTermDays, int? PaymentMethodId,
    short LeadTimeDays, decimal? MinOrderAmount, string? Incoterm, string? IncotermPlace, string? TransportModeCode, string? TransactionNatureCode,
    int? DefaultWarehouseId, int? BuyerUserId, int? DefaultOrderTransactionTypeId, int? DefaultReceiptTransactionTypeId,
    int? DefaultInvoiceTransactionTypeId, byte OrderChannel, string? OrderEmail, RequiresOrderPolicy? RequiresOrder, decimal? ReceiptTolerancePct,
    decimal? ReceiptMinShelfLifePct, bool IsBlocked, string? BlockReason, bool IsCritical, byte? Rating, string? Notes, byte[]? RowVersion,
    bool? ConfirmationRequired = null, bool AutoEmailSupplier = true, string? PartnerEmail = null, int? DefaultItemVariantId = null, string? DefaultItemLabel = null);

public interface ISupplierTermsStore
{
    Task<SupplierTermsDetail> GetAsync(int companyId, int partnerId, CancellationToken ct);

    Task<IReadOnlyList<SupplierTermsDetail>> ListAsync(int companyId, bool onlyBlocked, CancellationToken ct);

    Task<PurchasingSaved> SaveAsync(int companyId, SaveSupplierTerms terms, int userId, CancellationToken ct);
}

/// <summary>Conditiile unui furnizor in firma curenta.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierTermsView)]
public sealed record GetSupplierTerms(int PartnerId) : IQuery<SupplierTermsDetail>;

/// <summary>Furnizorii cu conditii salvate in firma curenta (optional doar cei blocati).</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierTermsView)]
public sealed record GetSupplierTermsList(bool OnlyBlocked = false) : IQuery<IReadOnlyList<SupplierTermsDetail>>;

/// <summary>
/// Salveaza conditiile furnizorului (RowVersion gol = prima salvare). Blocarea si deblocarea cer Purch.Supplier.Block; blocarea cere motiv.
/// Partenerul trebuie sa fie furnizor (53002). DefaultItemVariantId = articolul nestocabil al liniilor necunoscute din e-Factura (A1 4.3 pasul 9; stocabil: 53016).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SupplierTermsManage)]
[Audited("Purch.SupplierTerms.Save")]
public sealed record SaveSupplierTerms(int PartnerId, string CurrencyCode, short PaymentTermDays, int? PaymentMethodId, short LeadTimeDays,
    decimal? MinOrderAmount, string? Incoterm, string? IncotermPlace, string? TransportModeCode, string? TransactionNatureCode, int? DefaultWarehouseId,
    int? BuyerUserId, int? DefaultOrderTransactionTypeId, int? DefaultReceiptTransactionTypeId, int? DefaultInvoiceTransactionTypeId, byte OrderChannel,
    string? OrderEmail, RequiresOrderPolicy? RequiresOrder, decimal? ReceiptTolerancePct, decimal? ReceiptMinShelfLifePct, bool IsBlocked,
    string? BlockReason, bool IsCritical, byte? Rating, string? Notes, byte[]? RowVersion, bool? ConfirmationRequired = null,
    bool AutoEmailSupplier = true, int? DefaultItemVariantId = null) : ICommand<PurchasingSaved>;

internal sealed class SaveSupplierTermsValidator : AbstractValidator<SaveSupplierTerms>
{
    public SaveSupplierTermsValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți furnizorul.");
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3).WithMessage("Alegeți moneda furnizorului.");
        RuleFor(x => x.PaymentTermDays).InclusiveBetween((short)0, (short)730).WithMessage("Termenul de plată este între 0 și 730 de zile.");
        RuleFor(x => x.LeadTimeDays).InclusiveBetween((short)0, (short)730).WithMessage("Termenul de livrare este între 0 și 730 de zile.");
        RuleFor(x => x.MinOrderAmount).GreaterThanOrEqualTo(0m).When(x => x.MinOrderAmount is not null).WithMessage("Valoarea minimă a comenzii nu poate fi negativă.");
        RuleFor(x => x.Incoterm).Length(3).When(x => !string.IsNullOrEmpty(x.Incoterm)).WithMessage("Incoterm are 3 litere.");
        RuleFor(x => x.OrderChannel).InclusiveBetween((byte)1, (byte)3).WithMessage("Alegeți canalul de comandă.");
        RuleFor(x => x.OrderEmail).OptionalEmail();
        RuleFor(x => x.RequiresOrder).IsInEnum().When(x => x.RequiresOrder is not null).WithMessage("Alegeți dacă se cere comanda.");
        RuleFor(x => x.ReceiptTolerancePct).InclusiveBetween(0m, 100m).When(x => x.ReceiptTolerancePct is not null).WithMessage("Toleranța de recepție este între 0 și 100%.");
        RuleFor(x => x.ReceiptMinShelfLifePct).InclusiveBetween(0m, 100m).When(x => x.ReceiptMinShelfLifePct is not null).WithMessage("Pragul de termen rămas este între 0 și 100%.");
        RuleFor(x => x.Rating).InclusiveBetween((byte)1, (byte)5).When(x => x.Rating is not null).WithMessage("Ratingul este între 1 și 5.");
        RuleFor(x => x.BlockReason).NotEmpty().When(x => x.IsBlocked).WithMessage("Motivul blocării este obligatoriu.");
    }
}

internal sealed class GetSupplierTermsHandler(ISupplierTermsStore store, ICurrentContext context) : IQueryHandler<GetSupplierTerms, SupplierTermsDetail>
{
    public Task<SupplierTermsDetail> Handle(GetSupplierTerms request, CancellationToken cancellationToken) =>
        store.GetAsync(context.CompanyId, request.PartnerId, cancellationToken);
}

internal sealed class GetSupplierTermsListHandler(ISupplierTermsStore store, ICurrentContext context)
    : IQueryHandler<GetSupplierTermsList, IReadOnlyList<SupplierTermsDetail>>
{
    public Task<IReadOnlyList<SupplierTermsDetail>> Handle(GetSupplierTermsList request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.OnlyBlocked, cancellationToken);
}

internal sealed class SaveSupplierTermsHandler(ISupplierTermsStore store, IPurchaseExceptionWriter exceptions, Erp.Inventory.Contracts.IWarehouseLookup warehouses,
    ICurrentContext context, IAuditScope audit, IOutbox outbox)
    : ICommandHandler<SaveSupplierTerms, PurchasingSaved>
{
    public async Task<PurchasingSaved> Handle(SaveSupplierTerms request, CancellationToken cancellationToken)
    {
        // Blocarea si deblocarea sunt un drept separat (A1 3.4): se schimba doar cu Purch.Supplier.Block.
        var before = await store.GetAsync(context.CompanyId, request.PartnerId, cancellationToken).ConfigureAwait(false);
        if (before.IsBlocked != request.IsBlocked && !context.HasPermission(PurchasingPermissions.SupplierBlock))
        {
            throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Blocarea sau deblocarea furnizorului cere dreptul Purch.Supplier.Block.");
        }

        await Receipts.ReceiptWarehouses.EnsureOfCompanyAsync(warehouses, context.CompanyId, [request.DefaultWarehouseId], cancellationToken).ConfigureAwait(false);
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierTerms", saved.Id, new { Before = before with { RowVersion = null }, After = request with { RowVersion = null } });
        if (before.IsBlocked != request.IsBlocked)
        {
            await outbox.EnqueueAsync(new FurnizorBlocat(request.PartnerId, request.IsBlocked, request.IsBlocked ? request.BlockReason : null)
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
            if (!request.IsBlocked)
            {
                // Deblocarea (A7 3.5, precizarea la A1 3.3): in jurnalul de exceptii, cu motivul blocarii anterioare si observatia data.
                await exceptions.WriteAsync(new PurchaseExceptionDto(context.CompanyId, PurchaseExceptionCodes.SupplierUnblocked, "Purchasing.SupplierTerms", request.PartnerId, null,
                    request.PartnerId, null, System.Text.Json.JsonSerializer.Serialize(new { PreviousReason = before.BlockReason }), context.UserId, context.UserId,
                    string.IsNullOrWhiteSpace(request.BlockReason) ? "Furnizor deblocat" : request.BlockReason.Trim()), cancellationToken).ConfigureAwait(false);
            }
        }

        return saved;
    }
}
