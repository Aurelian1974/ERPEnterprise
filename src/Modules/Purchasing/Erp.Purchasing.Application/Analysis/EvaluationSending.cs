using System.Globalization;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Analysis;

/// <summary>Rezultatul trimiterii evaluarii: adresa folosita si atasamentul PDF.</summary>
public sealed record SupplierEvaluationSent(string To, int AttachmentId);

/// <summary>
/// Trimiterea evaluarii validate catre furnizor ca PDF (A7 3.3: „fisa de performanta si decizia”, la cererea utilizatorului): PDF-ul din motorul comun de rapoarte
/// (antetul firmei, A4.2), salvat ca atasament al evaluarii si trimis prin outbox-ul de email la adresa de comenzi a furnizorului.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.EvaluationEdit)]
[Audited("Purch.SupplierEvaluation.Send")]
public sealed record SendSupplierEvaluation(long Id) : ICommand<SupplierEvaluationSent>;

/// <summary>Fisa de performanta trimisa furnizorului: indicatorii, criteriile notate si decizia, fara date interne (achizitorul, comentariul de returnare).</summary>
public static class EvaluationSheet
{
    private static readonly CultureInfo Ro = CultureInfo.GetCultureInfo("ro-RO");

    private static string N(decimal? v, string suffix = "") => v is { } x ? x.ToString("#,##0.##", Ro) + suffix : "—";

    public static string ClassText(byte cls) => cls switch { 1 => "A", 2 => "B", 3 => "C", _ => "date insuficiente" };

    public static string DecisionText(byte? decision) => decision switch
    {
        (byte)EvaluationDecision.Approved => "Aprobat",
        (byte)EvaluationDecision.ConditionallyApproved => "Aprobat condiționat",
        (byte)EvaluationDecision.NotApproved => "Neaprobat",
        _ => "—",
    };

    public static ReportTable Table(SupplierEvaluationDetail evaluation, string companyName)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        var h = evaluation.Header;
        var rows = new List<IReadOnlyList<string?>>
        {
            new[] { "Livrări în perioadă", h.Deliveries.ToString(Ro) },
            new[] { "Livrări la timp (OTD)", N(h.OtdPct, " %") },
            new[] { "Livrări complete (IF)", N(h.InFullPct, " %") },
            new[] { "La timp și complete (OTIF)", N(h.OtifPct, " %") },
            new[] { "Probleme de calitate", N(h.QualityIssuePct, " %") },
            new[] { "Abaterea de preț", N(h.PriceDeviationPct, " %") },
            new[] { "Facturi potrivite", N(h.InvoiceMatchPct, " %") },
            new[] { "Răspuns la cererile de ofertă", N(h.RfqResponsePct, " %") },
            new[] { "Termenul real de livrare (zile)", N(h.ActualLeadTimeDays) },
            new[] { "Scor calculat", $"{N(h.CalculatedScore)} (clasa {ClassText(h.CalculatedClass)})" },
            new[] { "Scor final", $"{N(h.FinalScore)} (clasa {ClassText(h.FinalClass)})" },
        };
        rows.AddRange(evaluation.Criteria.Select(c => (IReadOnlyList<string?>)new[] { $"Criteriu: {c.Name}", c.Rating is { } r ? $"{r} din 5" : "—" }));
        rows.Add(["Decizia", DecisionText(h.Decision) + (string.IsNullOrWhiteSpace(h.DecisionReason) ? string.Empty : $" · {h.DecisionReason}")]);
        if (h.NextEvaluationDate is { } next)
        {
            rows.Add(["Următoarea evaluare", next.ToString("dd.MM.yyyy", Ro)]);
        }

        rows.AddRange(evaluation.Actions.Select(a => (IReadOnlyList<string?>)new[] { $"Acțiune până la {a.DueDate.ToString("dd.MM.yyyy", Ro)}", a.Description }));
        return new ReportTable($"Evaluarea furnizorului {h.Number} · {h.PartnerName}", "Evaluare", [new("item", "Indicator"), new("value", "Valoare")], rows,
            [$"Perioada evaluată: {h.PeriodFrom.ToString("dd.MM.yyyy", Ro)} – {h.PeriodTo.ToString("dd.MM.yyyy", Ro)}", $"Emisă de {companyName}"]);
    }
}

internal sealed class SendSupplierEvaluationHandler(ISupplierEvaluationStore store, ISupplierTermsStore terms, IReportExporter exporter, IAttachmentStore attachments,
    IEmailOutbox email, ICompanyDirectory companies, ICurrentContext context, TimeProvider time, IAuditScope audit) : ICommandHandler<SendSupplierEvaluation, SupplierEvaluationSent>
{
    public async Task<SupplierEvaluationSent> Handle(SendSupplierEvaluation request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var evaluation = await store.GetAsync(companyId, request.Id, cancellationToken).ConfigureAwait(false) ?? throw EvaluationErrors.NotFound();
        var h = evaluation.Header;
        if (h.Status != EvaluationStatus.Validated || h.Number is null)
        {
            throw EvaluationErrors.Code(ErpErrorKind.Conflict, "PURCH_EVALUATION_NOT_VALIDATED", "Doar evaluarea validată se trimite furnizorului.");
        }

        var recipient = (await terms.GetAsync(companyId, h.PartnerId, cancellationToken).ConfigureAwait(false)).OrderEmail;
        if (string.IsNullOrWhiteSpace(recipient))
        {
            throw EvaluationErrors.Code(ErpErrorKind.Conflict, "PURCH_EVALUATION_NO_RECIPIENT", "Furnizorul nu are adresă de email pentru comenzi; completați-o în fișa lui.");
        }

        var today = OrderDays.Today(time);
        var companyName = (await companies.GetAtAsync(companyId, today, cancellationToken).ConfigureAwait(false)).Name;
        var pdf = await exporter.ExportAsync(EvaluationSheet.Table(evaluation, companyName), ReportFormat.Pdf, $"Evaluare {h.Number.Replace('/', '-')}", today, cancellationToken)
            .ConfigureAwait(false);
        int attachmentId;
        using (var content = new MemoryStream(pdf.Content, writable: false))
        {
            attachmentId = await attachments.SaveAsync(PurchaseDocumentTypes.SupplierEvaluation, h.Id, pdf.FileName, pdf.ContentType, content, cancellationToken)
                .ConfigureAwait(false);
        }

        var body = $"""
            Stimați parteneri,

            Vă transmitem atașat rezultatul evaluării {h.Number} pentru perioada {h.PeriodFrom.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)} – {h.PeriodTo.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}: indicatorii de performanță, criteriile notate și decizia ({EvaluationSheet.DecisionText(h.Decision)}).

            Cu stimă,
            {companyName}
            """;
        var to = recipient.Trim();
        await email.EnqueueAsync(new EmailRequest(to, null, $"Evaluarea furnizorului {h.Number} – {companyName}", body, false, [attachmentId],
            PurchaseDocumentTypes.SupplierEvaluation, h.Id), cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.SupplierEvaluation", h.Id, new { h.Number, SentTo = to, AttachmentId = attachmentId });
        return new SupplierEvaluationSent(to, attachmentId);
    }
}
