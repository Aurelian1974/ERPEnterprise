using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Events;

/// <summary>
/// Consumatorul ComandaFurnizorEmisa (02.04, A2 5.2): solicitantii referatelor de pe drumul comenzii (prin legaturile Nucleului) afla ca s-a comandat.
/// Idempotent pe cheia de deduplicare a notificarii (02.01, 4.5).
/// </summary>
public sealed class NotifyRequestersOnOrderIssued(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<ComandaFurnizorEmisa>
{
    public async Task HandleAsync(ComandaFurnizorEmisa evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        await RequesterNotifier.NotifyAsync(session, notifications, evt.CompanyId, PurchaseDocumentTypes.PurchaseOrder, evt.OrderId, r => new NotificationDto(
            "Purch.RequestOrdered", $"Referatul {r.Number} a fost comandat", $"S-a emis comanda {evt.Number} către furnizor pentru articole din referatul dumneavoastră.",
            $"/achizitii/referate/{r.RequestId}", PurchaseDocumentTypes.PurchaseRequest, r.RequestId, $"request-ordered:{r.RequestId}:{evt.OrderId}"), ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Consumatorul ReceptieNIRValidata (02.04, A2 5.2): solicitantii referatelor de pe drumul NIR-ului afla ca marfa a intrat in gestiune.
/// Idempotent pe cheia de deduplicare a notificarii (02.01, 4.5).
/// </summary>
public sealed class NotifyRequestersOnReceipt(IDbSession session, INotificationService notifications) : IIntegrationEventHandler<ReceptieNIRValidata>
{
    public async Task HandleAsync(ReceptieNIRValidata evt, CancellationToken ct)
    {
        session.RequireTransaction();
        ArgumentNullException.ThrowIfNull(evt);
        await RequesterNotifier.NotifyAsync(session, notifications, evt.CompanyId, PurchaseDocumentTypes.GoodsReceipt, evt.ReceiptId, r => new NotificationDto(
            "Purch.RequestReceived", $"Articole din referatul {r.Number} au fost recepționate", $"NIR-ul {evt.Number} a fost validat; marfa se află în gestiune.",
            $"/achizitii/referate/{r.RequestId}", PurchaseDocumentTypes.PurchaseRequest, r.RequestId, $"request-received:{r.RequestId}:{evt.ReceiptId}"), ct).ConfigureAwait(false);
    }
}

internal static class RequesterNotifier
{
    public static async Task NotifyAsync(IDbSession session, INotificationService notifications, int companyId, string documentType, long documentId,
        Func<RequestRow, NotificationDto> build, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<RequestRow>(new CommandDefinition("purch.usp_PurchaseRequest_RequestersOf",
            new { CompanyId = companyId, DocumentType = documentType, DocumentId = documentId }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        foreach (var r in rows)
        {
            await notifications.NotifyUsersInCompanyAsync(companyId, [r.RequesterUserId], build(r), ct).ConfigureAwait(false);
        }
    }
}

internal sealed record RequestRow(long RequestId, string? Number, int RequesterUserId);
