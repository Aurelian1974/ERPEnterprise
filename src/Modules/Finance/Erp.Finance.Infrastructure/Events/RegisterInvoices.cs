using System.Data;
using Dapper;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Core.Contracts;

namespace Erp.Finance.Infrastructure.Events;

/// <summary>
/// Consumatorii facturilor (02.02, F3 4.1, 5.2): FacturaEmisa (Vanzari) si FacturaFurnizorValidata (Achizitii) devin partide deschise, idempotent pe
/// document (si pe EventId, prin core.InboxProcessed), apoi storno pe factura stornata si platile nealocate pe factura noua. Factura de furnizor validata cu
/// diferente nedecise sau aprobare in curs (Achizitii A5 4.4, 4.5) isi creeaza partida blocata la plata.
/// </summary>
public sealed class RegisterInvoices(InvoiceOpenItems invoices, IDbSession session, ICurrentContext context)
    : IIntegrationEventHandler<FacturaEmisa>, IIntegrationEventHandler<FacturaFurnizorValidata>, IIntegrationEventHandler<PlataFacturiiFurnizorBlocata>
{
    public Task HandleAsync(FacturaEmisa evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return invoices.RegisterAsync(evt, ct);
    }

    public async Task HandleAsync(FacturaFurnizorValidata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        await invoices.RegisterAsync(evt, ct).ConfigureAwait(false);
        if (evt.IsBlockedForPayment)
        {
            await SetBlockAsync(evt.CompanyId, evt.InvoiceId, true, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Blocarea sau deblocarea ulterioară (decizia pe diferențe, nota de credit așteptată), pe partida facturii.</summary>
    public Task HandleAsync(PlataFacturiiFurnizorBlocata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        return SetBlockAsync(evt.CompanyId, evt.InvoiceId, evt.IsBlocked, ct);
    }

    private Task SetBlockAsync(int companyId, long invoiceId, bool blocked, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("fin.usp_OpenItem_SetPaymentBlockBySource", new
        {
            CompanyId = companyId != 0 ? companyId : context.CompanyId, SourceDocumentType = FacturaFurnizorValidata.DocumentType, SourceDocumentId = invoiceId,
            Role = (byte)PartnerRole.Supplier, IsBlocked = blocked, UserId = context.UserId == 0 ? 1 : context.UserId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}
