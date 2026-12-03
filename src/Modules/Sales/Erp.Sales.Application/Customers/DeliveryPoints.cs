using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Customers;

/// <summary>
/// O adresa de livrare a clientului (Nucleu) cu datele de vanzare in firma (V1 3.5). Adresa fara punct are Id gol: devine punct la prima salvare.
/// GLN-ul sta pe adresa din Nucleu; aici doar se afiseaza.
/// </summary>
public sealed record DeliveryPointDto(int? Id, int PartnerId, int PartnerAddressId, string? AddressName, string Address, string City, string? CountyCode,
    string CountryCode, string? Gln, bool AddressIsActive, string? Code, int? SalesZoneId, string? DeliveryWindow, int? DefaultWarehouseId, int? ShippingMethodId,
    int? ContactId, string? Instructions, bool IsDefault, bool IsActive, byte[]? RowVersion);

public interface IDeliveryPointStore
{
    Task<IReadOnlyList<DeliveryPointDto>> ListAsync(int companyId, int partnerId, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SaveDeliveryPoint point, int userId, CancellationToken ct);
}

/// <summary>Adresele de livrare ale clientului, cu punctele lui de livrare in firma curenta.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsView)]
public sealed record GetDeliveryPoints(int PartnerId) : IQuery<IReadOnlyList<DeliveryPointDto>>;

/// <summary>Salveaza un punct de livrare (o singura adresa pe punct, un singur punct implicit pe client si firma).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsManage)]
[Audited("Sales.DeliveryPoint.Save")]
public sealed record SaveDeliveryPoint(int? Id, int PartnerId, int PartnerAddressId, string? Code, int? SalesZoneId, string? DeliveryWindow, int? DefaultWarehouseId,
    int? ShippingMethodId, int? ContactId, string? Instructions, bool IsDefault, bool IsActive, byte[]? RowVersion) : ICommand<SalesSaved>;

internal sealed class SaveDeliveryPointValidator : AbstractValidator<SaveDeliveryPoint>
{
    public SaveDeliveryPointValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți clientul.");
        RuleFor(x => x.PartnerAddressId).GreaterThan(0).WithMessage("Alegeți adresa de livrare.");
        RuleFor(x => x.Code).MaximumLength(30).WithMessage("Codul punctului are cel mult 30 de caractere.");
        RuleFor(x => x.DeliveryWindow).MaximumLength(100);
        RuleFor(x => x.Instructions).MaximumLength(500);
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetDeliveryPointsHandler(IDeliveryPointStore store, ICurrentContext context) : IQueryHandler<GetDeliveryPoints, IReadOnlyList<DeliveryPointDto>>
{
    public Task<IReadOnlyList<DeliveryPointDto>> Handle(GetDeliveryPoints request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.PartnerId, cancellationToken);
}

internal sealed class SaveDeliveryPointHandler(IDeliveryPointStore store, IWarehouseLookup warehouses, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveDeliveryPoint, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveDeliveryPoint request, CancellationToken cancellationToken)
    {
        await SalesWarehouses.EnsureAsync(warehouses, request.DefaultWarehouseId, context.CompanyId, "Gestiunea punctului de livrare", cancellationToken)
            .ConfigureAwait(false);
        var point = request with
        {
            Code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim(),
            DeliveryWindow = string.IsNullOrWhiteSpace(request.DeliveryWindow) ? null : request.DeliveryWindow.Trim(),
            Instructions = string.IsNullOrWhiteSpace(request.Instructions) ? null : request.Instructions.Trim(),
        };
        var saved = await store.SaveAsync(context.CompanyId, point, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryPoint", saved.Id, point with { RowVersion = null });
        return saved;
    }
}
