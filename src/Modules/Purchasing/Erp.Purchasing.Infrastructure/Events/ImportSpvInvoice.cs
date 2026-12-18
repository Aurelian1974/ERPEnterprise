using Erp.Core.Contracts;
using Erp.Integrations.Contracts;
using Erp.Purchasing.Application.Invoices;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Factura primita descarcata din SPV de Integrari (FacturaDescarcataSPV, 02.14 4.4 pasul 3, decizia 5): ZIP-ul intra in inbox (A5) prin aceeasi prelucrare
/// ca incarcarea manuala, cu indexul SPV = id-ul mesajului (numele arhivei descarcate din SPV). Redescarcarea sau o incarcare manuala a aceleiasi arhive nu
/// dubleaza elementul (dublurile se ignora, fara eroare).
/// </summary>
public sealed class ImportSpvInvoice(IDbSession session, InboxImporter importer, IAttachmentStore attachments) : IIntegrationEventHandler<FacturaDescarcataSPV>
{
    public async Task HandleAsync(FacturaDescarcataSPV evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        await using var stream = await attachments.OpenAsync(evt.ZipAttachmentId, ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
        await importer.ImportAsync($"{evt.AnafId}.zip", buffer.ToArray(), ct).ConfigureAwait(false);
    }
}
