using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Invoices;

/// <summary>
/// Propunerea felului de imobilizare al unei linii nestocabile noi (02.15 M2.4b): o dau Mijloacele fixe (IAssetLineKindProposer), din profilul de imobilizare al articolului
/// și prag; fără modul (nicio implementare înregistrată) linia rămâne obișnuită. Se folosește numai când utilizatorul nu a ales singur felul.
/// </summary>
public sealed class AssetLineKinds(IEnumerable<IAssetLineKindProposer> proposers, ICurrentContext context)
{
    public async Task<byte> ProposeAsync(DateOnly date, int itemId, decimal unitValueRon, int? projectId, CancellationToken ct)
    {
        foreach (var proposer in proposers)
        {
            var kind = await proposer.ProposeAsync(context.CompanyId, date, itemId, unitValueRon, projectId, ct).ConfigureAwait(false);
            if (kind > 0)
            {
                return kind;
            }
        }

        return 0;
    }
}
