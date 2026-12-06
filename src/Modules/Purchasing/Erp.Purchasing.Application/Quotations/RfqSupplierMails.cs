using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Quotations;

/// <summary>
/// Emailurile optionale catre furnizorii unei cereri de oferta (A2 3.5.1 pasul 3 si starea „Anulata”): multumirea celor respinsi la atribuire si
/// anularea cererii. Pleaca prin outbox, in limba furnizorului, la primul email cunoscut (contactul cererii, emailul de comenzi, emailul partenerului);
/// furnizorii fara email se sar. Intorc numarul de emailuri puse in coada.
/// </summary>
public sealed class RfqSupplierMails(IRfqStore store, ISupplierTermsStore terms, IEmailOutbox email, ICompanyDirectory companies, ICurrentContext context, TimeProvider time)
{
    private static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");

    public async Task<int> ThankRejectedAsync(long rfqId, IReadOnlyCollection<int> rejectedPartnerIds, CancellationToken ct) =>
        await SendAsync(rfqId, s => rejectedPartnerIds.Contains(s.PartnerId), (rfq, company, s) => s.Language == "en"
            ? ($"Request for quotation {rfq.Number} · {company}", $"""
                Dear partners,

                Thank you for the quotation you sent us for request {rfq.Number}. After comparing all offers we have decided to award this request to another supplier. We appreciate your time and look forward to working with you in the future.

                Best regards,
                {rfq.Buyer}
                {company}
                """)
            : ($"Cerere de ofertă {rfq.Number} · {company}", $"""
                Stimați parteneri,

                Vă mulțumim pentru oferta transmisă la cererea {rfq.Number}. După compararea ofertelor primite, am atribuit cererea altui furnizor. Apreciem timpul acordat și sperăm într-o colaborare viitoare.

                Cu stimă,
                {rfq.Buyer}
                {company}
                """), ct).ConfigureAwait(false);

    public async Task<int> NotifyCancelledAsync(long rfqId, string reason, CancellationToken ct) =>
        await SendAsync(rfqId, s => s.Status is RfqSupplierStatus.Sent or RfqSupplierStatus.Responded or RfqSupplierStatus.NoResponse, (rfq, company, s) => s.Language == "en"
            ? ($"Request for quotation {rfq.Number} cancelled · {company}", $"""
                Dear partners,

                We are cancelling request for quotation {rfq.Number}; please disregard it and do not send an offer. Reason: {reason}

                Best regards,
                {rfq.Buyer}
                {company}
                """)
            : ($"Cerere de ofertă {rfq.Number} anulată · {company}", $"""
                Stimați parteneri,

                Anulăm cererea de ofertă {rfq.Number}; vă rugăm să o ignorați și să nu mai trimiteți oferta. Motiv: {reason}

                Cu stimă,
                {rfq.Buyer}
                {company}
                """), ct).ConfigureAwait(false);

    private async Task<int> SendAsync(long rfqId, Func<RfqSupplierDto, bool> select, Func<(string Number, string Buyer), string, RfqSupplierDto, (string Subject, string Body)> compose,
        CancellationToken ct)
    {
        var rfq = await store.GetAsync(context.CompanyId, rfqId, ct).ConfigureAwait(false);
        if (rfq?.Header.Number is not { } number)
        {
            return 0;
        }

        var company = await companies.GetAtAsync(context.CompanyId, OrderDays.Today(time), ct).ConfigureAwait(false);
        var sent = 0;
        foreach (var supplier in rfq.Suppliers.Where(select))
        {
            var detail = await terms.GetAsync(context.CompanyId, supplier.PartnerId, ct).ConfigureAwait(false);
            var recipient = new[] { supplier.ContactEmail, detail.OrderEmail, detail.PartnerEmail }.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e));
            if (recipient is null)
            {
                continue;
            }

            var (subject, body) = compose((number, rfq.Header.BuyerName ?? company.Name), company.Name, supplier);
            await email.EnqueueAsync(new EmailRequest(recipient.Trim(), null, subject, body, false, [], PurchaseDocumentTypes.RequestForQuotation, rfq.Header.Id), ct).ConfigureAwait(false);
            sent++;
        }

        return sent;
    }
}
