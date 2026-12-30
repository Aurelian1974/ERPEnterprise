using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Contracts.Treasury;

namespace Erp.Finance.Application.Accounting;

/// <summary>
/// Adaptoarele evenimentelor Finantelor (F1–F4) la contractul de contare (C2 3.1, decizia din C2.2): F1–F4 nu poarta bloc de contare, iar
/// adaptorul traduce evenimentul in componente. Facturile modulelor externe pot trimite blocul (IAccountable); lipsa lui, se conteaza pe
/// totaluri. Intoarce null pentru evenimentele care nu produc nota (diferenta de curs fara contrapartida, depunerea efectului).
/// </summary>
public static class PostingAdapters
{
    public const string FxRevaluationDocumentType = "Finance.FxRevaluation";
    public const string CommercialPaperDocumentType = "Finance.CommercialPaper";
    public const string CommercialPaperEndorsementDocumentType = "Finance.CommercialPaperEndorsement";

    public static PostingRequest SalesInvoice(FacturaEmisa e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var payload = e.Accounting ?? Invoice(FacturaEmisa.DocumentType, e.InvoiceId, e.PartnerId, e.Number,
            e.DocumentDate, e.AccountingDate, e.CurrencyCode, e.ExchangeRate, e.TotalAmount, e.TotalAmountRon, e.VatAmount, e.VatAmountRon, e.IsVatOnCollection,
            e.IsReversal, e.ReversedInvoiceId, e.CostCenterId, e.ProjectId, "Sales");
        return Request(e.EventId, nameof(FacturaEmisa), e.CompanyId, payload with
        {
            EInvoiceStatus = payload.EInvoiceStatus ?? EInvoice(e.EInvoiceStatus), CreditedInvoiceId = e.IsReversal ? e.ReversedInvoiceId : null,
            CreditedInvoices = e is { IsReversal: true, IsVatOnCollection: true } ? e.CreditedInvoices : null,
        });
    }

    public static PostingRequest SupplierInvoice(FacturaFurnizorValidata e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var payload = e.Accounting ?? Invoice(FacturaFurnizorValidata.DocumentType, e.InvoiceId,
            e.PartnerId, e.Number, e.DocumentDate, e.AccountingDate, e.CurrencyCode, e.ExchangeRate, e.TotalAmount, e.TotalAmountRon, e.VatAmount, e.VatAmountRon,
            e.IsVatOnCollection, e.IsReversal, e.ReversedInvoiceId, e.CostCenterId, e.ProjectId, "Purchasing");
        return Request(e.EventId, nameof(FacturaFurnizorValidata), e.CompanyId, payload with
        {
            EInvoiceStatus = payload.EInvoiceStatus ?? EInvoice(e.EInvoiceStatus), InvoiceVatLines = e.VatLines,
        });
    }

    /// <summary>Statusul e-Factura pentru registrul de TVA (C4.1b): trimisa, acceptata sau primita din SPV = in e-Factura; respinsa sau neprimita = lipsa.</summary>
    public static byte? EInvoice(EInvoiceStatus status) => status switch
    {
        EInvoiceStatus.Sent or EInvoiceStatus.Accepted or EInvoiceStatus.ReceivedFromSpv => 1,
        EInvoiceStatus.Rejected or EInvoiceStatus.NotReceivedFromSpv => 2,
        _ => null,
    };

    public static PostingRequest Receipt(IncasareInregistrata e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return Treasury(e, nameof(IncasareInregistrata), e.TreasuryAccountId, e.DocumentType, e.DocumentId, e.Number, e.DocumentDate,
            e.PartnerId, e.EmployeeId, e.CurrencyCode, e.ExchangeRate, e.Lines);
    }

    public static PostingRequest Payment(PlataInregistrata e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return Treasury(e, nameof(PlataInregistrata), e.TreasuryAccountId, e.DocumentType, e.DocumentId, e.Number, e.DocumentDate,
            e.PartnerId, e.EmployeeId, e.CurrencyCode, e.ExchangeRate, e.Lines);
    }

    /// <summary>TVA la incasare devenita exigibila (F3 3.7): 4428 → 4427 la client, 4426 → 4428 la furnizor.</summary>
    public static PostingRequest VatOnCollection(TvaLaIncasareExigibil e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var payload = new AccountingPayload(e.SourceDocumentType, $"{e.SourceDocumentType} {e.SourceDocumentId}", e.ExigibilityDate, e.ExigibilityDate, "RON", 1m,
            [e.Side == 1 ? "Customer" : "Supplier"], [new AccountingComponent("Vat", e.VatAmountRon, e.VatAmountRon), new AccountingComponent("Base", e.BaseAmountRon, e.BaseAmountRon)])
        {
            DocumentId = e.SourceDocumentId, PartnerId = e.PartnerId, IsReversal = e.IsReversal, InvoiceVatLines = e.Components,
        };
        return Request(e.EventId, nameof(TvaLaIncasareExigibil), e.CompanyId, payload);
    }

    /// <summary>
    /// Diferenta de curs la decontare (F4 4.3): castig sau pierdere dupa contul din eveniment (765 / 665), clientul sau furnizorul din rol.
    /// Stornarea vine cu suma negata si acelasi cont. Fara partener (schimb valutar, transfer intre conturi) nu produce nota inca.
    /// </summary>
    public static PostingRequest? FxDifference(DiferentaCursInregistrata e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.PartnerId is null || e.Role is null)
        {
            return FxDifferenceWithoutPartner(e);
        }

        var gain = e.GlAccountCode.StartsWith('7');
        var amount = Math.Abs(e.DifferenceRon) * (e.IsReversal ? -1 : 1);
        var payload = new AccountingPayload("Finance.FxDifference", $"DC {e.FxDifferenceId}", e.DifferenceDate, e.DifferenceDate, "RON", 1m,
            [e.Role == PartnerRole.Customer ? "Customer" : "Supplier", gain ? "Gain" : "Loss"],
            [new AccountingComponent("Difference", amount, amount) { GlAccountOverride = PostableFxAccount(e.GlAccountCode) }])
        {
            DocumentId = e.FxDifferenceId, PartnerId = e.PartnerId, IsReversal = e.IsReversal,
        };
        return Request(e.EventId, nameof(DiferentaCursInregistrata), e.CompanyId, payload);
    }

    /// <summary>
    /// Reevaluarea valutara lunara (F4 4.4): pe fiecare total (cont de diferenta, contrapartida, partener) o linie de debit si una de credit. Diferenta
    /// pozitiva = crestere a soldului contrapartidei (debit 4111 / 5124, credit 765 sau 768); negativa = scadere (debit 665 sau 668, credit contrapartida).
    /// Partenerul si rolul vin pe liniile din fin.FxRevaluationLine, ca 4111 si 401 sa se contabilizeze pe partener.
    /// </summary>
    public static PostingRequest FxRevaluation(ReevaluareValutaraValidata e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var components = new List<AccountingComponent>();
        foreach (var t in e.Totals.Where(t => t.DifferenceRon != 0))
        {
            var amount = Math.Abs(t.DifferenceRon);
            var counter = new AccountingComponent(t.DifferenceRon > 0 ? "Debit" : "Credit", amount, amount) { GlAccountOverride = t.CounterGlAccountCode, PartnerId = t.PartnerId };
            var result = new AccountingComponent(t.DifferenceRon > 0 ? "Credit" : "Debit", amount, amount) { GlAccountOverride = PostableFxAccount(t.GlAccountCode) };
            components.Add(counter);
            components.Add(result);
        }

        var number = $"RV {e.PeriodYear}-{e.PeriodMonth:00}";
        var payload = new AccountingPayload(FxRevaluationDocumentType, number, e.RevaluationDate, e.RevaluationDate, "RON", 1m, [], components) { DocumentId = e.RunId };
        return Request(e.EventId, nameof(ReevaluareValutaraValidata), e.CompanyId, payload);
    }

    /// <summary>Stornarea reevaluarii (F4 4.5): nota inversa a notei rularii, cu conturile ei, la data stornarii (C2 4.2).</summary>
    public static PostingRequest FxRevaluationReversal(ReevaluareValutaraStornata e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var payload = new AccountingPayload(FxRevaluationDocumentType, $"RV {e.PeriodYear}-{e.PeriodMonth:00}", e.ReversalDate, e.ReversalDate, "RON", 1m, [], [])
        {
            DocumentId = e.RunId, IsReversal = true, ReversedDocumentId = e.RunId,
        };
        return Request(e.EventId, nameof(ReevaluareValutaraStornata), e.CompanyId, payload);
    }

    /// <summary>
    /// Efectul comercial (F3 3.5, 4.5; C2 3.2): primit — 5113 = 4111 la inregistrare, 401 = 5113 la gir; emis — 401 = 403 la emitere. Refuzul si stornarea
    /// inverseaza nota inregistrarii (cu conturile ei). Depunerea nu are nota, iar incasarea o aduce linia de extras (5121 = 5113). Fara valoarea in lei
    /// (efect in valuta, gir) nu produce nota inca.
    /// </summary>
    public static PostingRequest? CommercialPaper(EfectComercialModificat e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var number = $"EF {e.CommercialPaperId}";
        if (e.Status is 4 or 6)
        {
            var reversal = new AccountingPayload(CommercialPaperDocumentType, number, e.EventDate, e.EventDate, "RON", 1m, [], [])
            {
                DocumentId = e.CommercialPaperId, IsReversal = true, ReversedDocumentId = e.CommercialPaperId,
            };
            return Request(e.EventId, nameof(EfectComercialModificat), e.CompanyId, reversal);
        }

        if (e.AmountRon is not { } ron || ron <= 0 || e.Status is not (1 or 5))
        {
            return null;
        }

        var received = e.Direction == 1;
        if (e.Status == 5)
        {
            if (!received || e.EndorsedToPartnerId is not { } supplier)
            {
                return null;
            }

            return Request(e.EventId, nameof(EfectComercialModificat), e.CompanyId, new AccountingPayload(CommercialPaperEndorsementDocumentType, number, e.EventDate,
                e.EventDate, "RON", 1m, [], [Event("Debit", ron, "401", supplier), Event("Credit", ron, "5113", null)]) { DocumentId = e.CommercialPaperId });
        }

        var components = received
            ? [Event("Debit", ron, "5113", null), Event("Credit", ron, "4111", e.PartnerId)]
            : new List<AccountingComponent> { Event("Debit", ron, "401", e.PartnerId), Event("Credit", ron, "403", null) };
        return Request(e.EventId, nameof(EfectComercialModificat), e.CompanyId,
            new AccountingPayload(CommercialPaperDocumentType, number, e.EventDate, e.EventDate, "RON", 1m, [], components) { DocumentId = e.CommercialPaperId });
    }

    /// <summary>
    /// Stornarea unui document de trezorerie (F1 5.1, F2): nota inversa a notei documentului original, cu conturile ei (C2 4.2). Documentul fara tip
    /// (nu s-a contat) nu produce nota; daca originalul nu are nota si nu asteapta in coada, nu e nimic de inversat. Linia de extras desfacuta ramane
    /// acelasi document si se poate valida din nou: stornarea ei poarta momentul desfacerii, ca sa inverseze nota de dinainte, nu pe cea noua.
    /// </summary>
    public static PostingRequest? TreasuryReversal(DocumentTrezorerieStornat e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.DocumentType is null)
        {
            return null;
        }

        var payload = new AccountingPayload(e.DocumentType, null, e.DocumentDate, e.DocumentDate, "RON", 1m, [], [])
        {
            DocumentId = e.ReversalDocumentId, IsReversal = true, ReversedDocumentId = e.OriginalDocumentId,
            OccurredAtUtc = e.ReversalDocumentId == e.OriginalDocumentId ? Occurred(e) : null,
        };
        return Request(e.EventId, nameof(DocumentTrezorerieStornat), e.CompanyId, payload);
    }

    private static AccountingComponent Event(string component, decimal amountRon, string account, int? partnerId) =>
        new(component, amountRon, amountRon) { GlAccountOverride = account, PartnerId = partnerId };

    /// <summary>
    /// Diferenta de curs fara partener (F4 3.4, 3.5): la schimbul valutar regularizeaza contul de virament intern (581), la iesirea din cont in valuta
    /// contul de trezorerie. Castig: debit contrapartida, credit 765; pierdere: debit 665, credit contrapartida. Stornarea vine cu suma negata.
    /// Fara contrapartida in eveniment (evenimente vechi) nu produce nota.
    /// </summary>
    private static PostingRequest? FxDifferenceWithoutPartner(DiferentaCursInregistrata e)
    {
        if (e.Source is not (2 or 3) || string.IsNullOrEmpty(e.CounterGlAccountCode) || e.DifferenceRon == 0)
        {
            return null;
        }

        var amount = Math.Abs(e.DifferenceRon) * (e.IsReversal ? -1 : 1);
        var gain = e.DifferenceRon > 0;
        var payload = new AccountingPayload("Finance.FxDifference", $"DC {e.FxDifferenceId}", e.DifferenceDate, e.DifferenceDate, "RON", 1m, ["NoPartner"],
            [Event(gain ? "Debit" : "Credit", amount, e.CounterGlAccountCode, null), Event(gain ? "Credit" : "Debit", amount, PostableFxAccount(e.GlAccountCode), null)])
        {
            DocumentId = e.FxDifferenceId, IsReversal = e.IsReversal,
        };
        return Request(e.EventId, nameof(DiferentaCursInregistrata), e.CompanyId, payload);
    }

    /// <summary>Compensarea (F3 3.5): datoria stinsa (401 debit) si creanta stinsa (4111 credit), fiecare pe partenerul ei.</summary>
    public static PostingRequest Compensation(CompensareValidata e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var components = e.Lines.Select(l => new AccountingComponent(l.Role == PartnerRole.Supplier ? "Payable" : "Receivable", Math.Abs(l.Amount), Math.Abs(l.Amount))
        {
            PartnerId = l.PartnerId, SourceLineRef = l.OpenItemId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }).ToList();
        var payload = new AccountingPayload("Finance.Compensation", e.Number, e.DocumentDate, e.DocumentDate, "RON", 1m, [], components) { DocumentId = e.CompensationId };
        return Request(e.EventId, nameof(CompensareValidata), e.CompanyId, payload);
    }

    /// <summary>
    /// Decontul de cheltuieli (F1 3.6): cheltuiala pe tipul ei (net, cu partea nedeductibila a TVA-ului la deducerea limitata), TVA deductibila,
    /// totalul pe 542 al angajatului; liniile cu TVA (bonuri, facturi fara partida) intra in registrul de TVA cu furnizorul lor (C4.1b). Liniile platite pe o factura
    /// de furnizor (contata la Achizitii) sting datoria fata de furnizor: 401 (pe furnizor) = 542, cu suma lor in totalul de pe 542.
    /// </summary>
    public static PostingRequest ExpenseReport(DecontCheltuieliValidat e, DateOnly accountingDate)
    {
        ArgumentNullException.ThrowIfNull(e);
        var lines = e.Lines.ToList();
        var components = new List<AccountingComponent>();
        foreach (var l in lines)
        {
            if (l.SupplierInvoiceId is not null)
            {
                // Factura de furnizor platita de angajat: datoria (401, pe furnizor) se stinge pe 542; cheltuiala si TVA vin din factura (Achizitii).
                components.Add(new AccountingComponent("SupplierPaid", l.Amount, l.Amount) { PartnerId = l.SupplierPartnerId });
                continue;
            }

            // Deducerea limitata (C4.1b): partea nedeductibila a TVA-ului ramane in cheltuiala tipului, doar partea deductibila merge pe 4426.
            // NET-14, exceptie: nota se deriva dintr-un decont deja validat; mod fix, ca fin.usp_VatRegister_Summary (ROUND), ca rezultatul sa nu depinda de politica zilei (R182)
            var deductible = Math.Round(l.VatAmount * l.VatDeductionPercent / 100m, 2, MidpointRounding.AwayFromZero);
            var expense = l.Amount - deductible;
            components.Add(new AccountingComponent("Net", expense, expense)
            {
                ExpenseTypeCode = l.ExpenseTypeCode, CostCenterId = l.CostCenterId, ProjectId = l.ProjectId,
            });
            if (deductible != 0)
            {
                components.Add(new AccountingComponent("Vat", deductible, deductible));
            }
        }

        var total = lines.Sum(l => l.Amount);
        components.Add(new AccountingComponent("Total", total, total));
        var payload = new AccountingPayload("Finance.ExpenseReport", $"DC {e.ExpenseReportId}", accountingDate, accountingDate, "RON", 1m, [], components)
        {
            DocumentId = e.ExpenseReportId, EmployeeId = e.EmployeeId,
            VatLines = [.. lines.Where(l => l.SupplierInvoiceId is null && l.VatAmount != 0)
                .Select(l => new VatDocumentLine(l.SupplierFiscalCode, l.DocumentNo, l.DocumentDate, l.Amount - l.VatAmount, l.VatAmount, l.VatDeductionPercent))],
        };
        return Request(e.EventId, nameof(DecontCheltuieliValidat), e.CompanyId, payload);
    }

    /// <summary>
    /// 765 si 665 sunt conturi sintetice cu analitice (7651 / 6651 pentru elementele monetare in valuta, 7652 / 6652 pentru investitia neta) si nu primesc
    /// note; diferentele de curs ale partidelor si ale conturilor de trezorerie se contabilizeaza pe analiticul elementelor monetare. 768 / 668 sunt postabile.
    /// </summary>
    private static string PostableFxAccount(string code) => code switch { "765" => "7651", "665" => "6651", _ => code };

    private static AccountingPayload Invoice(string documentType, long id, int partnerId, string number, DateOnly documentDate, DateOnly accountingDate,
        string currency, decimal rate, decimal total, decimal totalRon, decimal vat, decimal vatRon, bool vatOnCollection, bool isReversal, long? reversedId,
        int? costCenterId, int? projectId, string module)
    {
        var components = new List<AccountingComponent>
        {
            new("Total", total, totalRon),
            new("Net", total - vat, totalRon - vatRon) { CostCenterId = costCenterId, ProjectId = projectId },
        };
        if (vat != 0 || vatRon != 0)
        {
            components.Add(new AccountingComponent("Vat", vat, vatRon));
        }

        return new AccountingPayload(documentType, number, documentDate, accountingDate, currency, rate, vatOnCollection ? ["VatOnCollection"] : [], components)
        {
            SourceModule = module, DocumentId = id, PartnerId = partnerId, IsReversal = isReversal, ReversedDocumentId = reversedId,
        };
    }

    /// <summary>Momentul pus de outbox pe eveniment; un eveniment care nu a trecut prin outbox nu il are.</summary>
    private static DateTime? Occurred(IntegrationEvent e) => e.OccurredAtUtc == default ? null : e.OccurredAtUtc;

    private static PostingRequest Treasury(IntegrationEvent e, string eventType, int treasuryAccountId, string documentType, int documentId, string? number,
        DateOnly date, int? partnerId, int? employeeId, string currency, decimal rate, IReadOnlyList<TreasuryMovementLine> lines)
    {
        var components = lines.Select(l => new AccountingComponent("Amount", l.Amount, l.AmountRon)
        {
            TreasuryAccountId = treasuryAccountId, OperationTypeCode = l.OperationTypeCode, GlAccountOverride = l.GlAccountCode,
            CostCenterId = l.CostCenterId, ProjectId = l.ProjectId,
            SourceLineRef = l.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }).ToList();
        var payload = new AccountingPayload(documentType, number, date, date, currency, rate, [], components)
        {
            DocumentId = documentId, PartnerId = partnerId, EmployeeId = employeeId, OccurredAtUtc = Occurred(e),
        };
        return Request(e.EventId, eventType, e.CompanyId, payload);
    }

    private static PostingRequest Request(Guid eventId, string eventType, int companyId, AccountingPayload payload) =>
        new(eventId, eventType, companyId, payload);
}
