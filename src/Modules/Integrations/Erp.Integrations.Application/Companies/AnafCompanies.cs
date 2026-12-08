using Erp.Core.Contracts;

namespace Erp.Integrations.Application.Companies;

/// <summary>Firma si serviciile ANAF pornite (02.14, 3.2). Fara conexiune = fluxul manual (incarcare in SPV, UIT introdus de mana).</summary>
public sealed record AnafServedCompanyDto(int CompanyId, string CompanyName, string FiscalCode, int? ConnectionId, string? ConnectionName, bool EInvoiceSendEnabled,
    bool EInvoiceInboxEnabled, bool ETransportEnabled, DateTime? InboxSyncedUntil, byte[]? RowVersion);

/// <summary>Accesul la firmele deservite (intg.usp_AnafCompany_*).</summary>
public interface IAnafCompanyStore
{
    Task<IReadOnlyList<AnafServedCompanyDto>> ListAsync(CancellationToken ct);

    Task SaveAsync(int companyId, SaveAnafCompany company, int userId, CancellationToken ct);
}

[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionView)]
public sealed record ListAnafCompanies : IQuery<IReadOnlyList<AnafServedCompanyDto>>;

/// <summary>
/// Conexiunea si serviciile ANAF ale firmei curente (antetul cererii): drepturile se verifica in firma pe care o modifica. ConnectionId null = firma iese din
/// integrare. Conexiune inexistenta: 55001; versiune diferita: 55006.
/// </summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionManage)]
[Audited("Intg.AnafCompany.Save")]
public sealed record SaveAnafCompany(int? ConnectionId, bool EInvoiceSendEnabled, bool EInvoiceInboxEnabled, bool ETransportEnabled, byte[]? RowVersion)
    : ICommand<AnafServedCompanyDto>;

internal sealed class ListAnafCompaniesHandler(IAnafCompanyStore store) : IQueryHandler<ListAnafCompanies, IReadOnlyList<AnafServedCompanyDto>>
{
    public Task<IReadOnlyList<AnafServedCompanyDto>> Handle(ListAnafCompanies request, CancellationToken cancellationToken) => store.ListAsync(cancellationToken);
}

internal sealed class SaveAnafCompanyHandler(IAnafCompanyStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveAnafCompany, AnafServedCompanyDto>
{
    public async Task<AnafServedCompanyDto> Handle(SaveAnafCompany request, CancellationToken cancellationToken)
    {
        await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Intg.AnafCompany", context.CompanyId, new
        {
            request.ConnectionId, request.EInvoiceSendEnabled, request.EInvoiceInboxEnabled, request.ETransportEnabled,
        });
        return (await store.ListAsync(cancellationToken).ConfigureAwait(false)).First(c => c.CompanyId == context.CompanyId);
    }
}
