using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;
using Erp.Finance.Contracts.Reporting;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>
/// Fisierul D406 SAF-T lunar sau trimestrial (C4 3.5, 4.3; C4.5b): verificarile (conturile cu rulaj au cont SAF-T, 51951; partenerii au cod fiscal si,
/// in UE, cod de TVA, 51952), apoi antetul, nomenclatoarele (conturile cu soldurile din balanta, clientii, furnizorii, cotele, produsele), registrul
/// pe jurnale, facturile emise si primite (pe articole cand modulul emitent le-a trimis la contare, altfel pe randurile registrului de TVA) si platile
/// (contrapartidele notelor de casa si banca). Se scrie in flux (XmlWriter in fisiere temporare, citire paginata, NET-12), pe segmente de cel mult
/// Fin.Saft.SegmentLines linii de nota (o nota nu se rupe): primul segment are nomenclatoarele, ultimul documentele sursa. Progresul se raporteaza
/// pe parcurs. Validarea cu DUKIntegrator vine de la Integrari (02.14).
/// </summary>
public sealed class SaftFileGenerator(ISaftStore store, IBalanceQuery balances, ICompanyDirectory companies, IVatSettingsStore settings, TimeProvider time) : IStreamingTaxFileGenerator
{
    public const string Namespace = "mfp:anaf:dgti:d406:declaratie:v1";

    /// <summary>Numarul maxim de linii de nota dintr-un segment (setarea firmei; implicit 1.000.000).</summary>
    public const string SegmentLinesSetting = "Fin.Saft.SegmentLines";

    public const int DefaultSegmentLines = 1_000_000;

    private const int PageSize = 5000;
    private static readonly string[] CashDocuments = ["Finance.Receipt", "Finance.CashIn", "Finance.Payment"];

    public string FormCode => "D406";

    public async Task CheckAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        var issues = await store.CheckAsync(companyId, taxReturn.PeriodFrom, taxReturn.PeriodTo, ct).ConfigureAwait(false);
        if (issues.FirstOrDefault(i => i.Category is 1 or 2) is { } issue)
        {
            throw new ErpException(ErpErrorKind.Validation, issue.Code, $"{issue.Message} ({issues.Count(i => i.Category is 1 or 2)} probleme de rezolvat înainte de D406)");
        }
    }

    public async Task<IReadOnlyList<GeneratedTaxFile>> WriteAsync(int companyId, TaxReturnDto taxReturn, string directory, Func<byte, string, Task> progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        ArgumentNullException.ThrowIfNull(progress);
        var (from, to) = (taxReturn.PeriodFrom, taxReturn.PeriodTo);
        var company = await companies.GetAtAsync(companyId, to, ct).ConfigureAwait(false);
        var setting = await settings.GetAsync(companyId, SegmentLinesSetting, ct).ConfigureAwait(false);
        var segmentLines = int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var configured) && configured > 0 ? configured : DefaultSegmentLines;
        await progress(1, "Nomenclatoarele").ConfigureAwait(false);
        var context = new WriteContext(companyId, company, from, to, progress)
        {
            Master = await store.MasterDataAsync(companyId, from, to, ct).ConfigureAwait(false),
            Summary = await store.SummaryAsync(companyId, from, to, ct).ConfigureAwait(false),
            Segments = await store.SegmentsAsync(companyId, from, to, segmentLines, ct).ConfigureAwait(false),
            Balance = (await balances.GetBalanceAsync(new BalanceRequest(companyId, null, from, to, 3, true, null, false, false, false), ct).ConfigureAwait(false))
                .ToDictionary(r => r.AccountCode, StringComparer.Ordinal),
        };
        var total = context.Segments.Count == 0 ? 1 : context.Segments.Max(s => s.Segment);
        var files = new List<GeneratedTaxFile>();
        for (var segment = 1; segment <= total; segment++)
        {
            var name = total == 1 ? $"D406_{company.FiscalCode}_{from:yyyy-MM}.xml"
                : string.Create(CultureInfo.InvariantCulture, $"D406_{company.FiscalCode}_{from:yyyy-MM}_{segment}din{total}.xml");
            var path = Path.Combine(directory, name);
            await using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await WriteSegmentAsync(file, context, segment, total, ct).ConfigureAwait(false);
            }

            files.Add(new GeneratedTaxFile(name, path));
        }

        await progress(99, "Fișierul e scris").ConfigureAwait(false);
        return files;
    }

    /// <summary>Un fisier D406 intr-un singur segment, in fluxul dat (testele si fisierele mici).</summary>
    public async Task WriteAsync(Stream output, int companyId, CompanySnapshotDto company, DateOnly from, DateOnly to, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(company);
        var context = new WriteContext(companyId, company, from, to, (_, _) => Task.CompletedTask)
        {
            Master = await store.MasterDataAsync(companyId, from, to, ct).ConfigureAwait(false),
            Summary = await store.SummaryAsync(companyId, from, to, ct).ConfigureAwait(false),
            Segments = await store.SegmentsAsync(companyId, from, to, int.MaxValue, ct).ConfigureAwait(false),
            Balance = (await balances.GetBalanceAsync(new BalanceRequest(companyId, null, from, to, 3, true, null, false, false, false), ct).ConfigureAwait(false))
                .ToDictionary(r => r.AccountCode, StringComparer.Ordinal),
        };
        await WriteSegmentAsync(output, context, 1, 1, ct).ConfigureAwait(false);
    }

    private async Task WriteSegmentAsync(Stream output, WriteContext c, int segment, int total, CancellationToken ct)
    {
        using var xml = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, Async = false });
        xml.WriteStartDocument();
        xml.WriteStartElement("AuditFile", Namespace);
        WriteHeader(xml, c.Company, c.From, c.To, segment, total, Today(time));
        if (segment == 1)
        {
            WriteMasterFiles(xml, c);
        }

        var parts = c.Segments.Where(s => s.Segment == segment).ToList();
        if (parts.Count > 0 || segment == 1)
        {
            xml.WriteStartElement("GeneralLedgerEntries", Namespace);
            Element(xml, "NumberOfEntries", parts.Sum(p => p.Entries).ToString(CultureInfo.InvariantCulture));
            Element(xml, "TotalDebit", Amount(parts.Sum(p => p.TotalDebit)));
            Element(xml, "TotalCredit", Amount(parts.Sum(p => p.TotalCredit)));
            foreach (var part in parts)
            {
                var journal = c.Master.Journals.Single(j => j.Id == part.JournalId);
                xml.WriteStartElement("Journal", Namespace);
                Element(xml, "JournalID", journal.Code);
                Element(xml, "Description", journal.Name);
                Element(xml, "Type", journal.Code);
                await WriteJournalAsync(xml, c, part, ct).ConfigureAwait(false);
                xml.WriteEndElement();
                xml.Flush();
            }

            xml.WriteEndElement();
        }

        if (segment == total)
        {
            xml.WriteStartElement("SourceDocuments", Namespace);
            await c.Progress(Progress(c, 0), "Facturile").ConfigureAwait(false);
            await WriteInvoicesAsync(xml, c, 1, ct).ConfigureAwait(false);
            await WriteInvoicesAsync(xml, c, 2, ct).ConfigureAwait(false);
            await c.Progress(Progress(c, 0), "Plățile").ConfigureAwait(false);
            await WritePaymentsAsync(xml, c, ct).ConfigureAwait(false);
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        xml.WriteEndDocument();
        xml.Flush();
    }

    /// <summary>Ziua crearii fisierului (AuditFileDateCreated): ziua de lucru din Romania, din ceasul injectat (NET-15).</summary>
    internal static DateOnly Today(TimeProvider time) => Application.Treasury.BusinessDay.Today(time);

    /// <summary>
    /// Antetul D406; comment = tipul declaratiei (L lunara, T trimestriala, A anuala), implicit dupa lungimea perioadei; contact = persoana de contact,
    /// telefonul si conturile bancare ale firmei (Contact si BankAccount, cerute de schema 2.4.9; D406 active le scrie, D406 lunar inca nu, RAMAS 4.3).
    /// </summary>
    internal static void WriteHeader(XmlWriter xml, CompanySnapshotDto company, DateOnly from, DateOnly to, int segment, int total, DateOnly created,
        string? comment = null,
        (string Person, SaftCompanyContact Company)? contact = null)
    {
        var months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
        xml.WriteStartElement("Header", Namespace);
        Element(xml, "AuditFileVersion", "2.4.8");
        Element(xml, "AuditFileCountry", "RO");
        Element(xml, "AuditFileDateCreated", created.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Element(xml, "SoftwareCompanyName", "ERPEnterprise");
        Element(xml, "SoftwareID", "ERPEnterprise");
        Element(xml, "SoftwareVersion", "1.0");
        xml.WriteStartElement("Company", Namespace);
        Element(xml, "RegistrationNumber", company.FiscalCode);
        Element(xml, "Name", company.Name);
        WriteAddress(xml, company.Address, company.City, company.CountryCode);
        if (contact is { } c)
        {
            xml.WriteStartElement("Contact", Namespace);
            xml.WriteStartElement("ContactPerson", Namespace);
            Element(xml, "FirstName", "NotUsed");
            Element(xml, "LastName", c.Person);
            xml.WriteEndElement();
            Element(xml, "Telephone", c.Company.Phone ?? "-");
            if (!string.IsNullOrWhiteSpace(c.Company.Email))
            {
                Element(xml, "Email", c.Company.Email);
            }

            xml.WriteEndElement();
            foreach (var iban in c.Company.Ibans)
            {
                xml.WriteStartElement("BankAccount", Namespace);
                Element(xml, "IBANNumber", iban);
                xml.WriteEndElement();
            }
        }

        xml.WriteEndElement();
        Element(xml, "DefaultCurrencyCode", "RON");
        xml.WriteStartElement("SelectionCriteria", Namespace);
        Element(xml, "PeriodStart", from.Month.ToString(CultureInfo.InvariantCulture));
        Element(xml, "PeriodStartYear", from.Year.ToString(CultureInfo.InvariantCulture));
        Element(xml, "PeriodEnd", to.Month.ToString(CultureInfo.InvariantCulture));
        Element(xml, "PeriodEndYear", to.Year.ToString(CultureInfo.InvariantCulture));
        xml.WriteEndElement();
        Element(xml, "HeaderComment", comment ?? (months == 1 ? "L" : "T"));
        Element(xml, "SegmentIndex", segment.ToString(CultureInfo.InvariantCulture));
        Element(xml, "TotalSegmentsInsequence", total.ToString(CultureInfo.InvariantCulture));
        Element(xml, "TaxAccountingBasis", "A");
        xml.WriteEndElement();
    }

    private static void WriteMasterFiles(XmlWriter xml, WriteContext c)
    {
        xml.WriteStartElement("MasterFiles", Namespace);
        xml.WriteStartElement("GeneralLedgerAccounts", Namespace);
        foreach (var a in c.Master.Accounts.Where(a => c.Balance.ContainsKey(a.Code)).OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var b = c.Balance[a.Code];
            var opening = b.OpeningDebit + b.PriorDebit - b.OpeningCredit - b.PriorCredit;
            var closing = b.ClosingDebit - b.ClosingCredit;
            xml.WriteStartElement("Account", Namespace);
            Element(xml, "AccountID", a.Code);
            Element(xml, "AccountDescription", a.Name);
            Element(xml, "StandardAccountID", a.SaftAccountCode ?? a.Code);
            Element(xml, "AccountType", "Bifunctional");
            Element(xml, opening >= 0 ? "OpeningDebitBalance" : "OpeningCreditBalance", Amount(Math.Abs(opening)));
            Element(xml, closing >= 0 ? "ClosingDebitBalance" : "ClosingCreditBalance", Amount(Math.Abs(closing)));
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        WriteParties(xml, "Customers", "Customer", "CustomerID", c.Master.Partners.Where(p => p.IsCustomer || !p.IsSupplier));
        WriteParties(xml, "Suppliers", "Supplier", "SupplierID", c.Master.Partners.Where(p => p.IsSupplier));
        xml.WriteStartElement("TaxTable", Namespace);
        xml.WriteStartElement("TaxTableEntry", Namespace);
        Element(xml, "TaxType", "300");
        Element(xml, "Description", "Taxa pe valoarea adaugata");
        foreach (var r in c.Master.VatRates)
        {
            xml.WriteStartElement("TaxCodeDetails", Namespace);
            Element(xml, "TaxCode", r.Code);
            Element(xml, "EffectiveDate", r.ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            Element(xml, "Description", $"{r.Category} {r.Percent.ToString("0.##", CultureInfo.InvariantCulture)}%");
            Element(xml, "TaxPercentage", r.Percent.ToString("0.00", CultureInfo.InvariantCulture));
            Element(xml, "Country", "RO");
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
        if (c.Master.Products.Count > 0)
        {
            xml.WriteStartElement("Products", Namespace);
            foreach (var p in c.Master.Products)
            {
                xml.WriteStartElement("Product", Namespace);
                Element(xml, "ProductCode", p.Code);
                Element(xml, "Description", p.Description);
                Element(xml, "ProductCommodityCode", "0");
                Element(xml, "UOMBase", p.UomCode);
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private static void WriteParties(XmlWriter xml, string list, string item, string idElement, IEnumerable<SaftPartner> partners)
    {
        xml.WriteStartElement(list, Namespace);
        foreach (var p in partners)
        {
            xml.WriteStartElement(item, Namespace);
            xml.WriteStartElement("CompanyStructure", Namespace);
            Element(xml, "RegistrationNumber", PartyCode(p));
            Element(xml, "Name", p.Name);
            WriteAddress(xml, p.Address, p.City, p.CountryCode);
            xml.WriteEndElement();
            Element(xml, idElement, p.Code);
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private async Task WriteJournalAsync(XmlWriter xml, WriteContext c, SaftSegmentPart part, CancellationToken ct)
    {
        // Cheia de pornire: toate liniile notei dinaintea primei note a partii (o nota precedenta a jurnalului nu se repeta).
        var (afterEntry, afterLine) = (part.FirstEntryId - 1, int.MaxValue);
        long open = -1;
        var reachedEnd = false;
        while (!reachedEnd)
        {
            var page = await store.LedgerPageAsync(c.CompanyId, part.JournalId, c.From, c.To, afterEntry, afterLine, PageSize, ct).ConfigureAwait(false);
            foreach (var l in page)
            {
                if (l.EntryId > part.LastEntryId)
                {
                    reachedEnd = true;
                    break;
                }

                if (l.EntryId != open)
                {
                    if (open != -1)
                    {
                        xml.WriteEndElement();
                    }

                    open = l.EntryId;
                    xml.WriteStartElement("Transaction", Namespace);
                    Element(xml, "TransactionID", l.Number?.ToString(CultureInfo.InvariantCulture) ?? l.EntryId.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "Period", l.AccountingDate.Month.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "PeriodYear", l.AccountingDate.Year.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "TransactionDate", l.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    Element(xml, "SourceID", l.CreatedBy.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "TransactionType", l.SourceKind.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "Description", l.EntryDescription ?? l.SourceDocumentNumber ?? "-");
                    Element(xml, "SystemEntryDate", l.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    Element(xml, "GLPostingDate", l.AccountingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                }

                xml.WriteStartElement("TransactionLine", Namespace);
                Element(xml, "RecordID", l.LineNumber.ToString(CultureInfo.InvariantCulture));
                Element(xml, "AccountID", l.AccountCode);
                WriteParty(xml, c, l.PartnerId);
                Element(xml, "Description", l.Description ?? l.EntryDescription ?? "-");
                WriteAmount(xml, l.Side == 1 ? "DebitAmount" : "CreditAmount", l.AmountRon, l.CurrencyCode, l.AmountCurrency);
                xml.WriteEndElement();
                c.Done++;
            }

            if (page.Count < PageSize)
            {
                break;
            }

            (afterEntry, afterLine) = (page[^1].EntryId, page[^1].LineNumber);
            xml.Flush();
            await c.Progress(Progress(c, 0), "Registrul jurnal").ConfigureAwait(false);
        }

        if (open != -1)
        {
            xml.WriteEndElement();
        }
    }

    private async Task WriteInvoicesAsync(XmlWriter xml, WriteContext c, byte direction, CancellationToken ct)
    {
        xml.WriteStartElement(direction == 1 ? "SalesInvoices" : "PurchaseInvoices", Namespace);
        long after = 0;
        string? open = null;
        var withItems = false;
        var lineNo = 0;
        while (true)
        {
            var page = await store.InvoicePageAsync(c.CompanyId, direction, c.From, c.To, after, PageSize, ct).ConfigureAwait(false);
            var keys = page.Select(r => (r.SourceDocumentType, r.SourceDocumentId)).Distinct().ToList();
            var items = (keys.Count == 0 ? [] : await store.InvoiceItemsAsync(c.CompanyId, keys, ct).ConfigureAwait(false))
                .ToLookup(i => (i.SourceDocumentType, i.SourceDocumentId));
            foreach (var r in page)
            {
                var key = $"{r.SourceDocumentType}|{r.SourceDocumentId}";
                if (key != open)
                {
                    if (open is not null)
                    {
                        xml.WriteEndElement();
                    }

                    open = key;
                    lineNo = 0;
                    c.Done++;
                    xml.WriteStartElement("Invoice", Namespace);
                    Element(xml, "InvoiceNo", r.DocumentNumber);
                    if (r.PartnerId is { } partnerId && c.Partners.TryGetValue(partnerId, out var partner))
                    {
                        xml.WriteStartElement(direction == 1 ? "CustomerInfo" : "SupplierInfo", Namespace);
                        Element(xml, direction == 1 ? "CustomerID" : "SupplierID", partner.Code);
                        xml.WriteEndElement();
                    }

                    Element(xml, "InvoiceDate", r.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    Element(xml, "InvoiceType", r.IsReversal ? "381" : "380");
                    var lines = items[(r.SourceDocumentType, r.SourceDocumentId)].ToList();
                    withItems = lines.Count > 0;
                    foreach (var item in lines)
                    {
                        WriteItemLine(xml, direction, ++lineNo, item);
                    }
                }

                if (!withItems)
                {
                    WriteVatLine(xml, direction, ++lineNo, r);
                }
            }

            if (page.Count < PageSize)
            {
                break;
            }

            after = page[^1].Id;
            xml.Flush();
            await c.Progress(Progress(c, 0), "Facturile").ConfigureAwait(false);
        }

        if (open is not null)
        {
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private static void WriteItemLine(XmlWriter xml, byte direction, int lineNo, SaftInvoiceItem item)
    {
        xml.WriteStartElement("Line", Namespace);
        Element(xml, "LineNumber", lineNo.ToString(CultureInfo.InvariantCulture));
        if (item.ItemCode is { } code)
        {
            Element(xml, "ProductCode", code);
        }

        Element(xml, "ProductDescription", item.Description);
        Element(xml, "Quantity", item.Quantity.ToString("0.######", CultureInfo.InvariantCulture));
        Element(xml, "InvoiceUOM", item.UomCode);
        Element(xml, "UnitPrice", item.UnitPrice.ToString("0.######", CultureInfo.InvariantCulture));
        Element(xml, "Description", item.Description);
        xml.WriteStartElement("InvoiceLineAmount", Namespace);
        Element(xml, "Amount", Amount(item.AmountRon));
        xml.WriteEndElement();
        Element(xml, "DebitCreditIndicator", direction == 1 ? "C" : "D");
        WriteTax(xml, item.VatRateCode ?? string.Empty, item.VatPercent, item.AmountRon, item.VatAmountRon);
        xml.WriteEndElement();
    }

    private static void WriteVatLine(XmlWriter xml, byte direction, int lineNo, SaftInvoiceRow r)
    {
        xml.WriteStartElement("Line", Namespace);
        Element(xml, "LineNumber", lineNo.ToString(CultureInfo.InvariantCulture));
        Element(xml, "Description", r.OperationTypeCode);
        xml.WriteStartElement("InvoiceLineAmount", Namespace);
        Element(xml, "Amount", Amount(r.BaseRon));
        xml.WriteEndElement();
        Element(xml, "DebitCreditIndicator", direction == 1 ? "C" : "D");
        WriteTax(xml, r.VatRateCode, r.VatRatePercent, r.BaseRon, r.VatRon);
        xml.WriteEndElement();
    }

    private static void WriteTax(XmlWriter xml, string code, decimal percent, decimal baseRon, decimal vatRon)
    {
        xml.WriteStartElement("TaxInformation", Namespace);
        Element(xml, "TaxType", "300");
        Element(xml, "TaxCode", code);
        Element(xml, "TaxPercentage", percent.ToString("0.00", CultureInfo.InvariantCulture));
        Element(xml, "TaxBase", Amount(baseRon));
        xml.WriteStartElement("TaxAmount", Namespace);
        Element(xml, "Amount", Amount(vatRon));
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private async Task WritePaymentsAsync(XmlWriter xml, WriteContext c, CancellationToken ct)
    {
        var s = c.Summary;
        xml.WriteStartElement("Payments", Namespace);
        Element(xml, "NumberOfEntries", s.PaymentEntries.ToString(CultureInfo.InvariantCulture));
        Element(xml, "TotalDebit", Amount(s.PaymentDebit));
        Element(xml, "TotalCredit", Amount(s.PaymentCredit));
        var (afterEntry, afterLine) = (0L, 0);
        long open = -1;
        var gross = 0m;
        while (true)
        {
            var page = await store.PaymentPageAsync(c.CompanyId, c.From, c.To, afterEntry, afterLine, PageSize, ct).ConfigureAwait(false);
            foreach (var l in page)
            {
                if (l.EntryId != open)
                {
                    if (open != -1)
                    {
                        WriteTotals(xml, gross);
                    }

                    open = l.EntryId;
                    gross = 0m;
                    xml.WriteStartElement("Payment", Namespace);
                    Element(xml, "PaymentRefNo", l.SourceDocumentNumber ?? l.EntryId.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "Period", l.AccountingDate.Month.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "PeriodYear", l.AccountingDate.Year.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "TransactionID", l.Number?.ToString(CultureInfo.InvariantCulture) ?? l.EntryId.ToString(CultureInfo.InvariantCulture));
                    Element(xml, "TransactionDate", l.AccountingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    Element(xml, "PaymentMethod", CashDocuments.Contains(l.SourceDocumentType, StringComparer.Ordinal) ? "01" : "03");
                    Element(xml, "Description", l.EntryDescription ?? l.SourceDocumentNumber ?? "-");
                }

                xml.WriteStartElement("PaymentLine", Namespace);
                Element(xml, "LineNumber", l.LineNumber.ToString(CultureInfo.InvariantCulture));
                Element(xml, "SourceDocumentID", l.SourceDocumentNumber ?? "-");
                Element(xml, "AccountID", l.AccountCode);
                WriteParty(xml, c, l.PartnerId);
                Element(xml, "Description", l.Description ?? l.EntryDescription ?? "-");
                Element(xml, "DebitCreditIndicator", l.Side == 1 ? "D" : "C");
                WriteAmount(xml, "PaymentLineAmount", l.AmountRon, l.CurrencyCode, l.AmountCurrency);
                xml.WriteEndElement();
                gross += l.AmountRon;
                c.Done++;
            }

            if (page.Count < PageSize)
            {
                break;
            }

            (afterEntry, afterLine) = (page[^1].EntryId, page[^1].LineNumber);
            xml.Flush();
            await c.Progress(Progress(c, 0), "Plățile").ConfigureAwait(false);
        }

        if (open != -1)
        {
            WriteTotals(xml, gross);
        }

        xml.WriteEndElement();

        static void WriteTotals(XmlWriter xml, decimal gross)
        {
            xml.WriteStartElement("DocumentTotals", Namespace);
            Element(xml, "TaxPayable", Amount(0m));
            Element(xml, "NetTotal", Amount(gross));
            Element(xml, "GrossTotal", Amount(gross));
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }

    private static void WriteParty(XmlWriter xml, WriteContext c, int? partnerId)
    {
        if (partnerId is { } id && c.Partners.TryGetValue(id, out var partner))
        {
            Element(xml, partner.IsSupplier && !partner.IsCustomer ? "SupplierID" : "CustomerID", partner.Code);
        }
    }

    private static void WriteAmount(XmlWriter xml, string element, decimal amountRon, string? currency, decimal? amountCurrency)
    {
        xml.WriteStartElement(element, Namespace);
        Element(xml, "Amount", Amount(amountRon));
        if (currency is not null && amountCurrency is { } value)
        {
            Element(xml, "CurrencyCode", currency);
            Element(xml, "CurrencyAmount", Amount(value));
        }

        xml.WriteEndElement();
    }

    /// <summary>Progresul (1-98): liniile de nota, facturile si liniile de plata scrise din totalul perioadei.</summary>
    private static byte Progress(WriteContext c, int extra)
    {
        var total = Math.Max(1, c.Summary.Lines + c.Summary.Invoices + c.Summary.PaymentLines);
        return (byte)Math.Clamp(1 + (c.Done + extra) * 97L / total, 1, 98);
    }

    private static string PartyCode(SaftPartner p) =>
        p.PartnerType == 4 && string.IsNullOrWhiteSpace(p.FiscalCode) ? "0000000000000" : p.FiscalCode ?? string.Empty;

    private static void WriteAddress(XmlWriter xml, string? street, string? city, string country)
    {
        xml.WriteStartElement("Address", Namespace);
        Element(xml, "StreetName", street ?? "-");
        Element(xml, "City", city ?? "-");
        Element(xml, "Country", country);
        xml.WriteEndElement();
    }

    internal static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    internal static void Element(XmlWriter xml, string name, string value) => xml.WriteElementString(name, Namespace, value);

    private sealed class WriteContext(int companyId, CompanySnapshotDto company, DateOnly from, DateOnly to, Func<byte, string, Task> progress)
    {
        private Dictionary<int, SaftPartner>? partners;

        public int CompanyId { get; } = companyId;

        public CompanySnapshotDto Company { get; } = company;

        public DateOnly From { get; } = from;

        public DateOnly To { get; } = to;

        public Func<byte, string, Task> Progress { get; } = progress;

        public required SaftMasterData Master { get; init; }

        public required SaftSummary Summary { get; init; }

        public required IReadOnlyList<SaftSegmentPart> Segments { get; init; }

        public required Dictionary<string, BalanceRow> Balance { get; init; }

        public Dictionary<int, SaftPartner> Partners => partners ??= Master.Partners.ToDictionary(p => p.Id);

        public long Done { get; set; }
    }
}
