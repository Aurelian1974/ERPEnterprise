using System.Collections.Concurrent;
using System.Reflection;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Application.Treasury;
using MediatR;

namespace Erp.Finance.Application.Settlement;

/// <summary>
/// Interogarea pe partener restransa de el insusi la partenerii vizibili (PartnerBalanceScope); celelalte interogari cu Fin.PartnerBalance.View sunt refuzate
/// unui utilizator restrictionat (PartnerBalanceScopeBehavior).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PartnerScopedAttribute : Attribute;

/// <summary>
/// Vizibilitatea soldurilor (F3 8): utilizatorul restrictionat (agentul de vanzari, scopul din Vanzari) vede doar clientii lui, doar pe rolul de client.
/// </summary>
public sealed class PartnerBalanceScope(IPartnerVisibility visibility, ICurrentContext context, TimeProvider time)
{
    private bool loaded;
    private IReadOnlyCollection<int>? visible;

    /// <summary>Clientii vizibili, sau null cand utilizatorul nu e restrictionat.</summary>
    public async Task<IReadOnlyCollection<int>?> RestrictionAsync(CancellationToken ct)
    {
        if (!loaded)
        {
            visible = await visibility.VisibleCustomersAsync(context.CompanyId, context.UserId, BusinessDay.Today(time), ct).ConfigureAwait(false);
            loaded = true;
        }

        return visible;
    }

    /// <summary>Rolul de interogat pe un partener: neschimbat fara restrictie; altfel doar clientul vizibil, pe rolul de client.</summary>
    public async Task<PartnerRole?> RoleAsync(int partnerId, PartnerRole? role, CancellationToken ct)
    {
        if (await RestrictionAsync(ct).ConfigureAwait(false) is not { } partners)
        {
            return role;
        }

        if (!partners.Contains(partnerId) || role == PartnerRole.Supplier)
        {
            throw Denied();
        }

        return PartnerRole.Customer;
    }

    public static ErpException Denied() =>
        new(ErpErrorKind.Forbidden, "FIN_PARTNER_SCOPE_DENIED", "Partenerul nu este în portofoliul dumneavoastră.");
}

/// <summary>
/// Refuza unui utilizator restrictionat (F3 8, agentul de vanzari) interogarile cu Fin.PartnerBalance.View care nu sunt restranse pe partener
/// (scadentarul, compensarile, efectele, penalitatile, confirmarile): ele arata partenerii intregii firme.
/// </summary>
public sealed class PartnerBalanceScopeBehavior<TRequest, TResponse>(PartnerBalanceScope scope) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly ConcurrentDictionary<Type, bool> Guarded = new();

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);
        var guarded = Guarded.GetOrAdd(typeof(TRequest), static t =>
            t.GetCustomAttribute<RequiresPermissionAttribute>()?.Permission == FinancePermissions.PartnerBalanceView && t.GetCustomAttribute<PartnerScopedAttribute>() is null);
        if (guarded && await scope.RestrictionAsync(cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new ErpException(ErpErrorKind.Forbidden, "FIN_PARTNER_SCOPE_DENIED", "Lista cere vizibilitatea tuturor partenerilor firmei.");
        }

        return await next(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Fara Vanzari: niciun utilizator nu e restrictionat.</summary>
public sealed class AllPartnersVisible : IPartnerVisibility
{
    public Task<IReadOnlyCollection<int>?> VisibleCustomersAsync(int companyId, int userId, DateOnly onDate, CancellationToken ct) =>
        Task.FromResult<IReadOnlyCollection<int>?>(null);
}
