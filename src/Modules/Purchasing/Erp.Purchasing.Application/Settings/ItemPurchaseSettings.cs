using Erp.Core.Contracts;
using Erp.Purchasing.Application.Invoices;
using FluentValidation;

namespace Erp.Purchasing.Application.Settings;

/// <summary>
/// Marcajul de achizitie al articolului (A5 regula 3, A6 4.3; decizia din 08.12.2026): felul liniei propus pe factura pentru un serviciu nestocabil
/// (cost de achizitie sau taxe vamale refacturate). Null = serviciu obisnuit; articolele stocabile sunt mereu marfa.
/// </summary>
public sealed record ItemPurchaseSettingsDto(int ItemId, bool IsStockable, InvoiceLineKind? InvoiceLineKind, byte[]? RowVersion);

/// <summary>Accesul la date pentru marcaj (purch.usp_ItemPurchaseSettings_*).</summary>
public interface IItemPurchaseSettingsStore
{
    Task<ItemPurchaseSettingsDto?> GetAsync(int itemId, CancellationToken ct);

    Task SaveAsync(SaveItemPurchaseSettings settings, int userId, CancellationToken ct);
}

[Module(PurchasingModule.Code)]
[AuthenticatedUser]
public sealed record GetItemPurchaseSettings(int ItemId) : IQuery<ItemPurchaseSettingsDto>;

/// <summary>Salveaza marcajul; articol stocabil sau fel nepermis: 53016, versiune diferita: 53014.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.SettingsManage)]
[Audited("Purch.ItemPurchaseSettings.Save")]
public sealed record SaveItemPurchaseSettings(int ItemId, InvoiceLineKind? InvoiceLineKind, byte[]? RowVersion) : ICommand<ItemPurchaseSettingsDto>;

/// <summary>Felul liniei de factura propus pentru o varianta, din articol (A5 regula 3): marfa daca e stocabil, altfel marcajul articolului sau serviciu.</summary>
public static class ItemLineKinds
{
    /// <summary>Taxele refacturate nu au TVA (usp_SupplierInvoiceLine_SetKind, 53667): cu o cota diferita de 0 linia ramane serviciu, de marcat dupa schimbarea cotei.</summary>
    public static InvoiceLineKind Propose(bool isStockable, byte? marked, decimal vatPercent) => isStockable ? InvoiceLineKind.Goods : marked switch
    {
        (byte)InvoiceLineKind.LandedCost => InvoiceLineKind.LandedCost,
        (byte)InvoiceLineKind.CustomsReinvoice when vatPercent == 0m => InvoiceLineKind.CustomsReinvoice,
        _ => InvoiceLineKind.Service,
    };

    /// <summary>Serviciul obisnuit, costul de achizitie si taxele refacturate sunt servicii pentru tipul de operatiune TVA propus.</summary>
    public static bool IsService(InvoiceLineKind kind) => kind is InvoiceLineKind.Service or InvoiceLineKind.LandedCost or InvoiceLineKind.CustomsReinvoice;
}

internal sealed class SaveItemPurchaseSettingsValidator : AbstractValidator<SaveItemPurchaseSettings>
{
    public SaveItemPurchaseSettingsValidator()
    {
        RuleFor(x => x.ItemId).GreaterThan(0);
        RuleFor(x => x.InvoiceLineKind).Must(k => k is null or InvoiceLineKind.LandedCost or InvoiceLineKind.CustomsReinvoice)
            .WithMessage("Felul liniei poate fi doar cost de achiziție sau taxe vamale refacturate.");
    }
}

internal sealed class GetItemPurchaseSettingsHandler(IItemPurchaseSettingsStore store) : IQueryHandler<GetItemPurchaseSettings, ItemPurchaseSettingsDto>
{
    public async Task<ItemPurchaseSettingsDto> Handle(GetItemPurchaseSettings request, CancellationToken cancellationToken) =>
        await store.GetAsync(request.ItemId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Articolul nu există.");
}

internal sealed class SaveItemPurchaseSettingsHandler(IItemPurchaseSettingsStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveItemPurchaseSettings, ItemPurchaseSettingsDto>
{
    public async Task<ItemPurchaseSettingsDto> Handle(SaveItemPurchaseSettings request, CancellationToken cancellationToken)
    {
        var before = await store.GetAsync(request.ItemId, cancellationToken).ConfigureAwait(false);
        await store.SaveAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core.Item", request.ItemId, new { Before = before?.InvoiceLineKind, After = request.InvoiceLineKind });
        return await store.GetAsync(request.ItemId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Articolul nu există.");
    }
}
