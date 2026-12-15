using System.Globalization;
using System.Text;
using System.Xml;
using Erp.Core.Contracts;
using Erp.Finance.Application.Declarations;
using Erp.FixedAssets.Contracts;
using static Erp.Finance.Infrastructure.Declarations.SaftFileGenerator;

namespace Erp.Finance.Infrastructure.Declarations;

/// <summary>
/// D406 active (SAF-T Active, anuala; 02.15 M7 3.4, 6; pasul M7.6): un fisier separat de D406 lunar/trimestrial, pe exercitiul financiar, cu antetul
/// „A” (declaratie anuala), sectiunile obligatorii ale schemei ANAF goale, MasterFiles/Assets si SourceDocuments/AssetTransactions din Mijloace fixe
/// (ISaftAssetsQuery). Fiecare tranzactie trimite la nota contabila a documentului (TransactionID = numarul notei din GeneralLedgerEntries, ca in D406
/// lunar); un document fara nota validata (de exemplu soldurile de preluare) poarta numarul documentului. Termenul: data situatiilor financiare
/// (clarificarea ANAF din 14.11.2022). Antetul are persoana de contact (setarea Fin.Saft.ContactPerson), telefonul si conturile IBAN ale firmei, cerute
/// de schema; lipsa lor opreste generarea (FIN_SAFT_CONTACT_MISSING).
/// </summary>
public sealed class SaftAssetsFileGenerator(ISaftStore store, IEnumerable<ISaftAssetsQuery> assets, ICompanyDirectory companies, IVatSettingsStore settings,
    TimeProvider time)
    : IStreamingTaxFileGenerator
{
    public const string Code = "D406A";

    /// <summary>Persoana de contact din antetul SAF-T (numele complet).</summary>
    public const string ContactPersonSetting = VatSettings.SaftContactPersonSetting;

    public const string ContactMissing = "FIN_SAFT_CONTACT_MISSING";

    /// <summary>Tipul evaluarii (exemplele ANAF de imobilizari): regimul contabil.</summary>
    public const string ValuationType = "contabil";

    public string FormCode => Code;

    public async Task CheckAsync(int companyId, TaxReturnDto taxReturn, CancellationToken ct)
    {
        _ = Query();
        _ = await ContactAsync(companyId, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<GeneratedTaxFile>> WriteAsync(int companyId, TaxReturnDto taxReturn, string directory, Func<byte, string, Task> progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taxReturn);
        ArgumentNullException.ThrowIfNull(progress);
        var company = await companies.GetAtAsync(companyId, taxReturn.PeriodTo, ct).ConfigureAwait(false);
        await progress(1, "Mijloacele fixe").ConfigureAwait(false);
        var name = $"D406A_{company.FiscalCode}_{taxReturn.PeriodFrom:yyyy-MM}_{taxReturn.PeriodTo:yyyy-MM}.xml";
        var path = Path.Combine(directory, name);
        await using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
        {
            await WriteAsync(file, companyId, company, taxReturn.PeriodFrom, taxReturn.PeriodTo, ct).ConfigureAwait(false);
        }

        await progress(99, "Fișierul e scris").ConfigureAwait(false);
        return [new GeneratedTaxFile(name, path)];
    }

    /// <summary>Fisierul D406 active al perioadei, in fluxul dat.</summary>
    public async Task WriteAsync(Stream output, int companyId, CompanySnapshotDto company, DateOnly from, DateOnly to, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(company);
        var query = Query();
        var contact = await ContactAsync(companyId, ct).ConfigureAwait(false);
        var data = await query.GetAsync(companyId, from, to, ct).ConfigureAwait(false);
        var entries = await store.SourceEntriesAsync(companyId, "FixedAssets.", ct).ConfigureAwait(false);
        using var xml = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true });
        xml.WriteStartDocument();
        xml.WriteStartElement("AuditFile", Namespace);
        WriteHeader(xml, company, from, to, 1, 1, Today(time), "A", contact);
        xml.WriteStartElement("MasterFiles", Namespace);
        foreach (var empty in (string[])["GeneralLedgerAccounts", "Customers", "Suppliers", "TaxTable", "UOMTable", "AnalysisTypeTable", "MovementTypeTable",
            "Products", "Owners"])
        {
            xml.WriteElementString(empty, Namespace, null);
        }

        xml.WriteStartElement("Assets", Namespace);
        foreach (var a in data.Assets)
        {
            WriteAsset(xml, a);
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
        // Sectiunile cerute de schema, dar fara date in declaratia anuala, se scriu goale: DUKIntegrator (D406Validator J2.2.18) refuza numarul de inregistrari
        // in ele la tipul „A” (verificat la 13.12.2026, plan MF 5.4).
        xml.WriteStartElement("GeneralLedgerEntries", Namespace);
        xml.WriteEndElement();
        xml.WriteStartElement("SourceDocuments", Namespace);
        foreach (var empty in (string[])["SalesInvoices", "PurchaseInvoices", "Payments", "MovementOfGoods"])
        {
            xml.WriteStartElement(empty, Namespace);
            xml.WriteEndElement();
        }

        xml.WriteStartElement("AssetTransactions", Namespace);
        Element(xml, "NumberOfAssetTransactions", data.Transactions.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var t in data.Transactions)
        {
            WriteTransaction(xml, t, entries.TryGetValue((t.DocumentType, t.DocumentId), out var entry) ? entry : t.DocumentNumber ?? t.DocumentId.ToString(CultureInfo.InvariantCulture));
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndDocument();
        xml.Flush();
    }

    private async Task<(string Person, SaftCompanyContact Company)> ContactAsync(int companyId, CancellationToken ct)
    {
        var person = await settings.GetAsync(companyId, ContactPersonSetting, ct).ConfigureAwait(false);
        var company = await store.CompanyContactAsync(companyId, ct).ConfigureAwait(false);
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(person))
        {
            missing.Add($"persoana de contact (Declarații › Setări TVA, „Persoana de contact SAF-T”)");
        }

        if (string.IsNullOrWhiteSpace(company.Phone))
        {
            missing.Add("telefonul firmei");
        }

        if (company.Ibans.Count == 0)
        {
            missing.Add("un cont bancar activ al firmei");
        }

        return missing.Count == 0 ? (person!.Trim(), company)
            : throw new ErpException(ErpErrorKind.Validation, ContactMissing, $"Antetul SAF-T cere {string.Join(", ", missing)}.");
    }

    private ISaftAssetsQuery Query() => assets.FirstOrDefault()
        ?? throw new ErpException(ErpErrorKind.Conflict, "FIN_TAX_FORM_VERSION_MISSING", "D406 active cere modulul Mijloace fixe.");

    /// <summary>
    /// SupplierID in formatul cerut de DUKIntegrator (verificat la 13.12.2026, D406Validator J2.2.18, plan MF 5.4): „00” + CUI-ul fara „RO” pentru furnizorul
    /// din Romania, „01” + tara + cod pentru UE, „02” + tara + cod in rest. Null cand codul nu se poate forma (furnizorul, optional in schema, nu se scrie).
    /// </summary>
    internal static string? SupplierId(SaftAssetSupplierDto supplier)
    {
        var country = supplier.CountryCode.Trim().ToUpperInvariant();
        var code = string.Concat(supplier.Id.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        if (code.StartsWith(country, StringComparison.Ordinal) && code.Length > country.Length)
        {
            code = code[country.Length..];
        }

        if (country == "RO")
        {
            return code.Length is >= 2 and <= 10 && code.All(char.IsAsciiDigit) ? "00" + code : null;
        }

        return country.Length == 2 && code.Length > 0 && code.All(char.IsAsciiLetterOrDigit) ? (supplier.IsEu ? "01" : "02") + country + code : null;
    }

    private static void WriteAsset(XmlWriter xml, SaftAssetDto a)
    {
        xml.WriteStartElement("Asset", Namespace);
        Element(xml, "AssetID", a.InventoryNumber);
        Element(xml, "AccountID", a.AccountCode);
        Element(xml, "Description", a.Description);
        if (a.Supplier is { } supplier && SupplierId(supplier) is { } supplierId)
        {
            xml.WriteStartElement("AssetSupplier", Namespace);
            Element(xml, "SupplierName", supplier.Name);
            Element(xml, "SupplierID", supplierId);
            xml.WriteStartElement("PostalAddress", Namespace);
            Element(xml, "StreetName", string.IsNullOrWhiteSpace(supplier.Address) ? "-" : supplier.Address);
            Element(xml, "City", string.IsNullOrWhiteSpace(supplier.City) ? "-" : supplier.City);
            Element(xml, "Country", supplier.CountryCode);
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        Element(xml, "DateOfAcquisition", Day(a.AcquisitionDate));
        Element(xml, "StartUpDate", Day(a.StartUpDate));
        xml.WriteStartElement("Valuations", Namespace);
        xml.WriteStartElement("Valuation", Namespace);
        Element(xml, "AssetValuationType", ValuationType);
        Element(xml, "ValuationClass", a.ValuationClass);
        Element(xml, "AcquisitionAndProductionCostsBegin", Amount(a.GrossBegin));
        Element(xml, "AcquisitionAndProductionCostsEnd", Amount(a.GrossEnd));
        Element(xml, "InvestmentSupport", Amount(a.InvestmentSupport));
        Element(xml, "AssetLifeMonth", a.LifeMonths.ToString(CultureInfo.InvariantCulture));
        Element(xml, "AssetAddition", Amount(a.Additions));
        Element(xml, "Transfers", Amount(a.Transfers));
        Element(xml, "AssetDisposal", Amount(a.Disposals));
        Element(xml, "BookValueBegin", Amount(a.BookValueBegin));
        Element(xml, "DepreciationMethod", a.DepreciationMethod);
        Element(xml, "DepreciationPercentage", MonthlyRate(a.LifeMonths));
        Element(xml, "DepreciationForPeriod", Amount(a.DepreciationForPeriod));
        Element(xml, "AppreciationForPeriod", Amount(a.Appreciation));
        xml.WriteStartElement("ExtraordinaryDepreciationsForPeriod", Namespace);
        xml.WriteStartElement("ExtraordinaryDepreciationForPeriod", Namespace);
        Element(xml, "ExtraordinaryDepreciationMethod", "ajustare pentru depreciere");
        Element(xml, "ExtraordinaryDepreciationAmountForPeriod", Amount(a.Impairment));
        xml.WriteEndElement();
        xml.WriteEndElement();
        Element(xml, "AccumulatedDepreciation", Amount(a.AccumulatedDepreciation));
        Element(xml, "BookValueEnd", Amount(a.BookValueEnd));
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteTransaction(XmlWriter xml, SaftAssetTransactionDto t, string entry)
    {
        xml.WriteStartElement("AssetTransaction", Namespace);
        Element(xml, "AssetTransactionID", t.Id.ToString(CultureInfo.InvariantCulture));
        Element(xml, "AssetID", t.InventoryNumber);
        Element(xml, "AssetTransactionType", t.TypeCode);
        Element(xml, "Description", t.DocumentNumber is null ? t.Description : $"{t.Description} {t.DocumentNumber}");
        Element(xml, "AssetTransactionDate", Day(t.TransactionDate));
        Element(xml, "TransactionID", entry);
        xml.WriteStartElement("AssetTransactionValuations", Namespace);
        xml.WriteStartElement("AssetTransactionValuation", Namespace);
        Element(xml, "AssetValuationType", ValuationType);
        Element(xml, "AcquisitionAndProductionCostsOnTransaction", Amount(t.AcquisitionCost));
        Element(xml, "BookValueOnTransaction", Amount(t.BookValue));
        Element(xml, "AssetTransactionAmount", Amount(t.Amount));
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    /// <summary>Rata lunara a amortizarii liniare (100 / luni), cu 4 zecimale; 0 fara durata (bunuri neamortizabile).</summary>
    internal static string MonthlyRate(int months) =>
        months <= 0 ? "0" : Math.Round(100m / months, 4, MidpointRounding.AwayFromZero).ToString("0.####", CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
