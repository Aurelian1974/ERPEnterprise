using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Integrations.Contracts;
using Erp.Integrations.Domain;

namespace Erp.Integrations.Infrastructure.Inbox;

/// <summary>
/// Facturile e-Factura din SPV ale unei perioade pentru Finante (02.14, 4.6; I5): mesajele P sau T descarcate, cu antetul citit din ZIP-ul pastrat ca
/// atasament. Fereastra mesajelor e de la o zi inainte de inceputul perioadei pana la un an dupa sfarsitul ei (o factura se poate incarca tarziu);
/// data emiterii din XML decide perioada. Arhivele care nu contin o factura UBL se ignora.
/// </summary>
public sealed class EInvoiceSpvQueries(IDbSession session, IAttachmentStore attachments) : IEInvoiceSpvQueries
{
    public async Task<IReadOnlyList<SpvInvoiceDto>> ListAsync(int companyId, DateOnly from, DateOnly to, SpvDirection direction, CancellationToken ct)
    {
        var kind = direction == SpvDirection.Received ? "P" : "T";
        var windowFrom = from.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var windowTo = to.AddYears(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var rows = (await session.Connection.QueryAsync<Row>(new CommandDefinition("intg.usp_AnafMessage_SpvInvoices",
            new { CompanyId = companyId, Kind = kind, From = windowFrom, To = windowTo }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false)).ToList();

        var result = new List<SpvInvoiceDto>();
        foreach (var row in rows)
        {
            byte[] content;
            await using (var stream = await attachments.OpenAsync(row.ZipAttachmentId, ct).ConfigureAwait(false))
            {
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
                content = buffer.ToArray();
            }

            if (SpvInvoiceReader.Read(content) is not { } h || h.IssueDate < from || h.IssueDate > to)
            {
                continue;
            }

            var received = direction == SpvDirection.Received;
            result.Add(new SpvInvoiceDto(row.Id, row.AnafId, row.UploadIndex, direction, received ? h.SupplierFiscalCode : h.BuyerFiscalCode,
                received ? h.SupplierName : h.BuyerName, h.InvoiceNumber, h.IssueDate, h.CurrencyCode, h.TaxExclusiveAmount, h.VatAmount, h.TotalAmount,
                h.IsCreditNote));
        }

        return [.. result.OrderBy(i => i.IssueDate).ThenBy(i => i.PartnerFiscalCode, StringComparer.Ordinal).ThenBy(i => i.InvoiceNumber, StringComparer.Ordinal)];
    }

    private sealed record Row(long Id, long AnafId, long? UploadIndex, int ZipAttachmentId);
}
