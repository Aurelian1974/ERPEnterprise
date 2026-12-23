using Erp.Core.Contracts;

namespace Erp.Purchasing.Application.Suppliers;

/// <summary>
/// Blocarea la achizitie de pe fisa partenerului, comuna tuturor firmelor (Nucleu, 02.01, 6). Opreste documentele in aceleasi locuri ca blocarea
/// din conditiile firmei (purch.SupplierTerms.IsBlocked, verificata de proceduri) si cu acelasi cod (53010, 02.04 A1 3.4).
/// </summary>
public sealed class SupplierBlockGuard(IMasterDataBlockCheck blocks)
{
    /// <summary>Furnizorii blocati dintre cei dati, cu motivul.</summary>
    public Task<IReadOnlyDictionary<int, string>> BlockedAsync(IEnumerable<int> partnerIds, CancellationToken ct) =>
        blocks.GetBlockedPartnersAsync([.. partnerIds.Distinct()], BlockPurpose.Purchases, ct);

    /// <summary>Motivul blocarii la achizitie de pe fisa partenerului; null daca furnizorul nu e blocat.</summary>
    public Task<string?> GetBlockReasonAsync(int partnerId, CancellationToken ct) => blocks.GetPartnerBlockAsync(partnerId, BlockPurpose.Purchases, ct);

    /// <summary>Refuzul 53010 pentru furnizorul blocat pe fisa partenerului, cu motivul dat.</summary>
    public static ErpException SupplierBlocked(string reason) => Blocked($"Furnizorul este blocat: {reason}.");

    public async Task EnsureNotBlockedAsync(int partnerId, CancellationToken ct)
    {
        if (await GetBlockReasonAsync(partnerId, ct).ConfigureAwait(false) is { } reason)
        {
            throw SupplierBlocked(reason);
        }
    }

    /// <summary>Furnizorii invitati la o cerere de oferta: se refuza daca unul e blocat.</summary>
    public async Task EnsureNoneBlockedAsync(IEnumerable<int> partnerIds, CancellationToken ct)
    {
        var blocked = await BlockedAsync(partnerIds, ct).ConfigureAwait(false);
        if (blocked.Count > 0)
        {
            throw Blocked($"Un furnizor invitat este blocat: {blocked.Values.First()}.");
        }
    }

    private static ErpException Blocked(string message) => new(ErpErrorKind.Conflict, "PURCH_SUPPLIER_BLOCKED", message);
}
