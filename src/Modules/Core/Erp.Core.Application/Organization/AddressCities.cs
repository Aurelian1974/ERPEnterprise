using Erp.Core.Contracts;

namespace Erp.Core.Application.Organization;

/// <summary>Tipul unei adrese din lista „Adrese fără localitate SIRUTA” (PLAN-NUCLEU N1.8).</summary>
public enum AddressCityKind : byte
{
    Company = 1,
    CompanyAddress = 2,
    Branch = 3,
    Location = 4,
    Partner = 5,
    PartnerAddress = 6,
}

public sealed record CityProposalDto(int SirutaCode, string Name);

/// <summary>O adresa din Romania fara localitate SIRUTA: proprietarul (firma sau partenerul), adresa si propunerile din judet.</summary>
public sealed record UnresolvedAddressDto(AddressCityKind Kind, int Id, int OwnerId, string? OwnerCode, string OwnerName, string? Label, string? Address,
    string? CountyCode, string? City, IReadOnlyList<CityProposalDto> Proposals);

public interface IAddressCityStore
{
    Task<IReadOnlyList<UnresolvedAddressDto>> ListUnresolvedAsync(byte area, int userId, int companyId, CancellationToken ct);

    Task SetCityAsync(AddressCityKind kind, int id, int? partnerId, int citySirutaCode, int companyId, int userId, CancellationToken ct);
}

/// <summary>Adresele organizarii firmei curente (sediul, adresele firmei, punctele de lucru, locatiile) fara localitate SIRUTA.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.CompanyManage)]
public sealed record ListUnresolvedOrganizationAddresses : IQuery<IReadOnlyList<UnresolvedAddressDto>>;

/// <summary>Sediul si adresele partenerilor pe care utilizatorul ii poate modifica, fara localitate SIRUTA.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.PartnerManage)]
public sealed record ListUnresolvedPartnerAddresses : IQuery<IReadOnlyList<UnresolvedAddressDto>>;

/// <summary>Localitatea aleasa pentru o adresa a organizarii firmei curente (Kind 1-4).</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.CompanyManage)]
[Audited("Core.Address.SetCity")]
public sealed record SetOrganizationAddressCity(AddressCityKind Kind, int Id, int CitySirutaCode) : ICommand<int>;

/// <summary>Localitatea aleasa pentru sediul unui partener (AddressId null) sau pentru o adresa a lui.</summary>
[Module("Core")]
[RequiresPermission(CorePermissions.PartnerManage)]
[Audited("Core.Address.SetCity")]
public sealed record SetPartnerAddressCity(int PartnerId, int? AddressId, int CitySirutaCode) : ICommand<int>;

internal sealed class ListUnresolvedOrganizationAddressesHandler(IAddressCityStore store, ICurrentContext context)
    : IQueryHandler<ListUnresolvedOrganizationAddresses, IReadOnlyList<UnresolvedAddressDto>>
{
    public Task<IReadOnlyList<UnresolvedAddressDto>> Handle(ListUnresolvedOrganizationAddresses request, CancellationToken cancellationToken) =>
        store.ListUnresolvedAsync(1, context.UserId, context.CompanyId, cancellationToken);
}

internal sealed class ListUnresolvedPartnerAddressesHandler(IAddressCityStore store, ICurrentContext context)
    : IQueryHandler<ListUnresolvedPartnerAddresses, IReadOnlyList<UnresolvedAddressDto>>
{
    public Task<IReadOnlyList<UnresolvedAddressDto>> Handle(ListUnresolvedPartnerAddresses request, CancellationToken cancellationToken) =>
        store.ListUnresolvedAsync(2, context.UserId, context.CompanyId, cancellationToken);
}

internal sealed class SetOrganizationAddressCityHandler(IAddressCityStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetOrganizationAddressCity, int>
{
    public async Task<int> Handle(SetOrganizationAddressCity request, CancellationToken cancellationToken)
    {
        if (request.Kind is not (AddressCityKind.Company or AddressCityKind.CompanyAddress or AddressCityKind.Branch or AddressCityKind.Location))
        {
            throw new ErpValidationException(new Dictionary<string, string[]> { ["kind"] = ["Adresa nu ține de organizarea firmei."] });
        }

        await store.SetCityAsync(request.Kind, request.Id, null, request.CitySirutaCode, context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core." + request.Kind, request.Id, new { request.CitySirutaCode });
        return request.Id;
    }
}

internal sealed class SetPartnerAddressCityHandler(IAddressCityStore store, ICurrentContext context, IAuditScope audit, IOwnerAccess owners)
    : ICommandHandler<SetPartnerAddressCity, int>
{
    public async Task<int> Handle(SetPartnerAddressCity request, CancellationToken cancellationToken)
    {
        await owners.EnsureManageAsync(OwnedEntities.Partner, request.PartnerId, null, CorePermissions.PartnerManage, cancellationToken).ConfigureAwait(false);
        var (kind, id) = request.AddressId is { } address ? (AddressCityKind.PartnerAddress, address) : (AddressCityKind.Partner, request.PartnerId);
        await store.SetCityAsync(kind, id, request.PartnerId, request.CitySirutaCode, context.CompanyId, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Core." + kind, id, new { request.PartnerId, request.CitySirutaCode });
        return id;
    }
}
