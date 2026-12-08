using Erp.Core.Contracts;
using Erp.Finance.Domain;
using Erp.Integrations.Contracts;

namespace Erp.Finance.Application.Declarations;

// RO e-TVA (C4 3.4, decizia 5; 02.14 4.6, I5): facturile care explica diferentele fata de P300. Facturile primite in SPV (mesajele P) fara factura
// inregistrata in registrul de TVA (achizitii) si facturile emise ale perioadei fara raspuns valid in SPV (mesajele T).

/// <summary>O factura primita in SPV si neinregistrata: furnizorul, numarul, data si valorile din XML (sume ca text, in moneda facturii).</summary>
public sealed record SpvUnregisteredInvoiceDto(long MessageId, long? UploadIndex, string? PartnerFiscalCode, string? PartnerName, string InvoiceNumber,
    DateOnly IssueDate, string CurrencyCode, string TaxExclusiveAmount, string VatAmount, string TotalAmount, bool IsCreditNote);

/// <summary>O factura emisa a perioadei, din registrul de TVA, fara mesaj T in SPV (baza si TVA in lei).</summary>
public sealed record SpvMissingIssuedInvoiceDto(long SourceDocumentId, string DocumentNumber, DateOnly DocumentDate, string? PartnerFiscalCode, string? PartnerName,
    string BaseRon, string VatRon);

/// <summary>Facturile din SPV langa comparatia P300: cate facturi primite si trimise are SPV in perioada si listele care explica diferentele.</summary>
public sealed record TaxSpvInvoicesDto(int ReceivedCount, int SentCount, IReadOnlyList<SpvUnregisteredInvoiceDto> ReceivedNotRegistered,
    IReadOnlyList<SpvMissingIssuedInvoiceDto> IssuedNotInSpv);

/// <summary>Factura de achizitie din registrul de TVA (cheia potrivirii cu SPV).</summary>
public sealed record RegisteredPurchaseKey(string? PartnerFiscalCode, string DocumentNumber);

/// <summary>O factura emisa din registrul de TVA a perioadei (fin.usp_VatRegister_EInvoiceKeys).</summary>
public sealed record RegisteredSalesInvoice(long SourceDocumentId, string DocumentNumber, DateOnly DocumentDate, string? PartnerFiscalCode, string? PartnerName,
    decimal BaseRon, decimal VatRon);

/// <summary>Facturile din registrul de TVA pentru potrivirea cu SPV (fin.usp_VatRegister_EInvoiceKeys).</summary>
public interface ITaxSpvStore
{
    /// <summary>Achizitiile cu data documentului intre un an inainte si un an dupa perioada; facturile emise ale perioadei (in Romania, neanulate).</summary>
    Task<(IReadOnlyList<RegisteredPurchaseKey> Purchases, IReadOnlyList<RegisteredSalesInvoice> Sales)> ListAsync(int companyId, DateOnly from, DateOnly to,
        CancellationToken ct);
}

/// <summary>Facturile din SPV care explica diferentele P300 ale declaratiei (perioada ei); fara modulul Integrari, listele sunt goale.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.TaxView)]
public sealed record GetTaxReturnSpvInvoices(int Id) : IQuery<TaxSpvInvoicesDto>;

/// <summary>
/// Potrivirea facturilor SPV cu registrul de TVA: primite pe CIF-ul furnizorului (fara RO) si numar, emise pe numar; numarul se compara fara spatii,
/// fara separatorii - / . _ si fara diferente de majuscule (furnizorii scriu seria diferit).
/// </summary>
public static class SpvInvoiceMatching
{
    public static string Key(string? fiscalCode, string number) => $"{FiscalCode(fiscalCode)}|{Number(number)}";

    public static string FiscalCode(string? value)
    {
        var clean = (value ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();
        return clean.StartsWith("RO", StringComparison.Ordinal) ? clean[2..] : clean;
    }

    public static string Number(string value) =>
        new([.. (value ?? string.Empty).ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '/' or '.' or '_'))]);

    public static IReadOnlyList<SpvInvoiceDto> ReceivedNotRegistered(IEnumerable<SpvInvoiceDto> received, IEnumerable<RegisteredPurchaseKey> purchases)
    {
        var keys = purchases.Select(p => Key(p.PartnerFiscalCode, p.DocumentNumber)).ToHashSet(StringComparer.Ordinal);
        return [.. received.Where(r => !keys.Contains(Key(r.PartnerFiscalCode, r.InvoiceNumber)))];
    }

    public static IReadOnlyList<RegisteredSalesInvoice> IssuedNotInSpv(IEnumerable<RegisteredSalesInvoice> sales, IEnumerable<SpvInvoiceDto> sent)
    {
        var numbers = sent.Select(s => Number(s.InvoiceNumber)).ToHashSet(StringComparer.Ordinal);
        return [.. sales.Where(s => !numbers.Contains(Number(s.DocumentNumber)))];
    }
}

internal sealed class GetTaxReturnSpvInvoicesHandler(ITaxReturnStore returns, ITaxSpvStore store, IEInvoiceSpvQueries spv, ICurrentContext context)
    : IQueryHandler<GetTaxReturnSpvInvoices, TaxSpvInvoicesDto>
{
    public async Task<TaxSpvInvoicesDto> Handle(GetTaxReturnSpvInvoices request, CancellationToken cancellationToken)
    {
        var taxReturn = await returns.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "FIN_TAX_RETURN_NOT_FOUND", "Declarația nu există.");
        var (from, to) = (taxReturn.PeriodFrom, taxReturn.PeriodTo);
        var received = await spv.ListAsync(context.CompanyId, from, to, SpvDirection.Received, cancellationToken).ConfigureAwait(false);
        var sent = await spv.ListAsync(context.CompanyId, from, to, SpvDirection.Sent, cancellationToken).ConfigureAwait(false);
        var (purchases, sales) = await store.ListAsync(context.CompanyId, from, to, cancellationToken).ConfigureAwait(false);

        var unregistered = SpvInvoiceMatching.ReceivedNotRegistered(received, purchases).Select(r => new SpvUnregisteredInvoiceDto(r.MessageId, r.UploadIndex,
            r.PartnerFiscalCode, r.PartnerName, r.InvoiceNumber, r.IssueDate, r.CurrencyCode, Money.Format(r.TaxExclusiveAmount), Money.Format(r.VatAmount),
            Money.Format(r.TotalAmount), r.IsCreditNote));

        // Fara facturi T in SPV pentru perioada (modul neinstalat sau firma fara serviciul e-Factura), lista emiselor lipsa nu spune nimic: ramane goala.
        var missing = sent.Count == 0 && received.Count == 0 ? [] : SpvInvoiceMatching.IssuedNotInSpv(sales, sent);
        return new TaxSpvInvoicesDto(received.Count, sent.Count, [.. unregistered],
            [.. missing.Select(s => new SpvMissingIssuedInvoiceDto(s.SourceDocumentId, s.DocumentNumber, s.DocumentDate, s.PartnerFiscalCode, s.PartnerName,
                Money.Format(s.BaseRon), Money.Format(s.VatRon)))]);
    }
}
