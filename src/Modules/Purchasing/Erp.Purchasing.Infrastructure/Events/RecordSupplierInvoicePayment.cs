using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Consumatorul FacturaAchitata (F3 5.1; 02.04 A7 3.7, „Termenul mediu de plata”): data la care factura de furnizor a ajuns la rest zero, sau NULL la redeschidere.
/// Doar partidele de furnizor ale facturilor din Achizitii; idempotent.
/// </summary>
public sealed class RecordSupplierInvoicePayment(IDbSession session) : IIntegrationEventHandler<FacturaAchitata>
{
    public async Task HandleAsync(FacturaAchitata evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.Role != PartnerRole.Supplier || !string.Equals(evt.SourceDocumentType, PurchaseDocumentTypes.SupplierInvoice, StringComparison.Ordinal))
        {
            return;
        }

        await session.Connection.ExecuteAsync(new CommandDefinition("purch.usp_SupplierInvoice_SetPaid",
            new { InvoiceId = evt.SourceDocumentId, PaidAt = evt.IsReopened || evt.ClosedAt is not { } paid ? (DateTime?)null : paid.ToDateTime(TimeOnly.MinValue) },
            session.RequireTransaction(), commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
    }
}
