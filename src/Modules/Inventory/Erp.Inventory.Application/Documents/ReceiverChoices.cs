using Erp.Core.Contracts;

namespace Erp.Inventory.Application.Documents;

/// <summary>Primitorii si locatiile primitoare propuse pe liniile bonului de consum cu obiecte de inventar.</summary>
public sealed record ReceiverChoicesDto(IReadOnlyList<EmployeeChoice> Employees, IReadOnlyList<LocationChoice> Locations);

/// <summary>
/// Listele primitorilor bonului de consum (02.15 M6.2): angajatii activi (cautare prefix, cel mult 20) si locatiile active ale firmei curente, din
/// Nucleu prin IOrganizationChoices. Cer dreptul de editare a bonului, nu drepturile Nucleului, ca gestionarul sa poata alege primitorul.
/// </summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.ConsumptionEdit)]
public sealed record GetReceiverChoices(string? Search = null) : IQuery<ReceiverChoicesDto>;

internal sealed class GetReceiverChoicesHandler(IOrganizationChoices choices, ICurrentContext context) : IQueryHandler<GetReceiverChoices, ReceiverChoicesDto>
{
    private const int Take = 20;

    public async Task<ReceiverChoicesDto> Handle(GetReceiverChoices request, CancellationToken cancellationToken)
    {
        var employees = await choices.SearchEmployeesAsync(context.CompanyId, request.Search, Take, cancellationToken).ConfigureAwait(false);
        var locations = await choices.ActiveLocationsAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        return new ReceiverChoicesDto(employees, locations);
    }
}
