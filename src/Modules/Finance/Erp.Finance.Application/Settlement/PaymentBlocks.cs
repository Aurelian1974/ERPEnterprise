using Erp.Core.Contracts;
using Erp.Finance.Application.Planning;
using Erp.Finance.Contracts.Settlement;

namespace Erp.Finance.Application.Settlement;

/// <summary>
/// Blocarea la plati de pe fisa partenerului, comuna tuturor firmelor (Nucleu, 02.01, 6), aplicata in aceleasi locuri ca blocarea furnizorului din
/// profilul firmei (fin.PartnerFinanceProfile.IsPaymentBlocked). Priveste numai platile catre furnizori: incasarile si restituirile raman permise.
/// </summary>
public sealed class PaymentBlocks(IMasterDataBlockCheck blocks)
{
    /// <returns>Motivul; null = neblocat la plati pe fisa partenerului.</returns>
    public Task<string?> ReasonAsync(int partnerId, CancellationToken ct) => blocks.GetPartnerBlockAsync(partnerId, BlockPurpose.Payments, ct);

    public async Task<IReadOnlyList<InvoiceToPay>> MarkAsync(IReadOnlyList<InvoiceToPay> invoices, CancellationToken ct)
    {
        var blocked = await BlockedAsync(invoices.Select(i => i.PartnerId), ct).ConfigureAwait(false);
        return [.. invoices.Select(i => i with { PartnerBlocked = i.PartnerBlocked || blocked.ContainsKey(i.PartnerId) })];
    }

    public async Task<IReadOnlyList<DueItemDto>> MarkAsync(PartnerRole role, IReadOnlyList<DueItemDto> items, CancellationToken ct)
    {
        if (role != PartnerRole.Supplier)
        {
            return items;
        }

        var blocked = await BlockedAsync(items.Select(i => i.PartnerId), ct).ConfigureAwait(false);
        return [.. items.Select(i => i with { PartnerBlocked = i.PartnerBlocked || blocked.ContainsKey(i.PartnerId) })];
    }

    /// <summary>Candidatii unei propuneri de plata, fara furnizorii blocati (procedura i-a scos deja pe cei blocati in firma).</summary>
    public async Task<IReadOnlyList<PayableCandidate>> WithoutBlockedAsync(IReadOnlyList<PayableCandidate> candidates, CancellationToken ct)
    {
        var blocked = await BlockedAsync(candidates.Select(c => c.PartnerId), ct).ConfigureAwait(false);
        return [.. candidates.Where(c => !blocked.ContainsKey(c.PartnerId))];
    }

    private Task<IReadOnlyDictionary<int, string>> BlockedAsync(IEnumerable<int> partnerIds, CancellationToken ct) =>
        blocks.GetBlockedPartnersAsync([.. partnerIds.Distinct()], BlockPurpose.Payments, ct);
}
