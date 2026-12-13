using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;
using Erp.FixedAssets.Application.Operations;
using Erp.FixedAssets.Contracts;
using Erp.FixedAssets.Domain;

namespace Erp.FixedAssets.Application.Disposals;

/// <summary>
/// IAssetDisposalPort (02.15 M5 3.2, 6; pasul M5.3): vanzarea din factura FV-MF a Vanzarilor, in tranzactia facturii. Ciorna facturii rezerva fisele;
/// validarea facturii creeaza si valideaza iesirea IMF-VZ (venitul liniei = valoarea fara TVA in lei, linia sursa = linia facturii), consuma linia facturii
/// pe grupul DISPOSE (concordanta ASSET_SALES) si publica MijlocFixIesit; nota de credit integrala o storneaza. Catre o firma a grupului iesirea e
/// IMF-GRP (M5.4), cu ciorna MFI-GRP in firma primitoare (GroupTransferIntakes). Fara licenta: cautarea e goala, iar
/// liniile cu fisa sunt refuzate (FA_MODULE_INACTIVE).
/// </summary>
public sealed class AssetDisposalPort(IAssetDisposalStore store, INumberSeriesService numbers, IDocumentLinkService links, IOutbox outbox,
    OperationPeriodGuard periods, GroupTransferIntakes groupTransfers, ICurrentContext context, ILicenseInfo license, TimeProvider time) : IAssetDisposalPort
{
    /// <summary>Documentul sursa al iesirii: factura de vanzare (Vanzari, SalesDocumentTypes.Invoice).</summary>
    public const string SalesModule = "Sales";

    public const string SalesInvoice = "Sales.Invoice";

    public const string ConsumptionGroup = "DISPOSE";

    public async Task<IReadOnlyList<SaleableAssetDto>> SearchAsync(int companyId, string? search, long? salesInvoiceId, CancellationToken ct) =>
        Active
            ? await store.SearchSaleableAsync(companyId, search, salesInvoiceId, BusinessDay.Today(time), ct).ConfigureAwait(false)
            : [];

    public async Task<IReadOnlyList<SaleableAssetDto>> GetAsync(int companyId, IReadOnlyList<long> assetIds, DateOnly date, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        if (assetIds.Count == 0)
        {
            return [];
        }

        EnsureActive();
        return await store.GetSaleableAsync(companyId, assetIds, date, ct).ConfigureAwait(false);
    }

    public async Task<AssetDisposalPreviewDto> PreviewAsync(int companyId, long assetId, DateOnly invoiceDate, decimal salePrice, CancellationToken ct)
    {
        EnsureActive();
        var books = await store.PreviewSaleAsync(companyId, assetId, invoiceDate, ct).ConfigureAwait(false);
        var book = books.FirstOrDefault(b => b.BookCode == AssetBooks.Book)
            ?? throw ErpException.NotFound(FixedAssetErrorCodes.NotFound, "Fișa nu are valori pe regimul contabil.");
        var tax = books.FirstOrDefault(b => b.BookCode == AssetBooks.Tax);
        return new AssetDisposalPreviewDto(assetId, book.InventoryNumber, book.GrossValue, book.AccumulatedDepreciation, book.ExitDepreciation, book.NetValue,
            tax?.NetValue ?? book.NetValue, book.RevaluationReserve, salePrice - book.NetValue, book.PropertyVatClass, book.PropertyVatOption,
            PropertyVatRegimes.Of(book.PropertyVatClass, book.PropertyVatOption));
    }

    public async Task<IReadOnlyList<SaleableAssetDto>> ReserveAsync(int companyId, long salesInvoiceId, IReadOnlyList<long> assetIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(assetIds);
        if (!Active && assetIds.Count == 0)
        {
            return [];
        }

        EnsureActive();
        return await store.ReserveForSaleAsync(companyId, context.UserId, salesInvoiceId, BusinessDay.Today(time), assetIds, ct).ConfigureAwait(false);
    }

    public async Task<long> DisposeAsync(AssetSaleDisposalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureActive();
        var transaction = await store.SaleTransactionAsync(request.CompanyId, request.PartnerId, ct).ConfigureAwait(false)
            ?? throw ErpException.Conflict("FA_SALE_TRANSACTION_MISSING",
                "Nu există o tranzacție activă de ieșire prin vânzare (IMF-VZ) sau prin transfer în grup (IMF-GRP) în Mijloace fixe.");
        var transactionId = transaction.Id;
        await periods.EnsureOpenAsync(request.InvoiceDate, ct).ConfigureAwait(false);
        var saved = await store.SaveAsync(new AssetDisposalRecord(null, request.CompanyId, transactionId, transaction.DisposalKind, request.InvoiceDate, null,
            request.PartnerId, SalesInvoice, request.SalesInvoiceId, $"Factura {request.InvoiceNumber}",
            [.. request.Lines.Select(l => new AssetDisposalLineInput(l.AssetId, l.NetSaleAmount, l.SalesInvoiceLineId))], [], null), context.UserId, ct)
            .ConfigureAwait(false);
        var number = await numbers.NextAsync(request.CompanyId, FixedAssetDocumentTypes.AssetDisposal, request.InvoiceDate, ct).ConfigureAwait(false);
        var posted = await store.ValidateAsync(request.CompanyId, context.UserId, saved.Id, saved.RowVersion, number.Formatted, ct).ConfigureAwait(false);
        await store.ReserveForSaleAsync(request.CompanyId, context.UserId, request.SalesInvoiceId, request.InvoiceDate, [], ct).ConfigureAwait(false);

        var document = await store.GetAsync(request.CompanyId, saved.Id, ct).ConfigureAwait(false) ?? throw DisposalRules.NotFound();
        var sold = document.Lines.Where(l => l.SourceLineId is not null).ToList();
        await links.ConsumeAsync(request.CompanyId, Ref(saved.Id), transactionId,
            [.. sold.Select(l => new LinkRequest(new SourceLineKey(SalesModule, SalesInvoice, request.SalesInvoiceId, l.SourceLineId, ConsumptionGroup), l.Id,
                1m, null, null))], LinkState.Active, ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(DisposalAccounting.Event(document, posted, request.InvoiceDate, false, request.CompanyId, context.CorrelationId), ct)
            .ConfigureAwait(false);
        if (transaction.GroupCompanyId is { } target)
        {
            await groupTransfers.CreateAsync(saved.Id, target, request.InvoiceNumber, ct).ConfigureAwait(false);
        }

        return saved.Id;
    }

    public async Task<string?> ReverseAsync(int companyId, long salesInvoiceId, DateOnly reversalDate, CancellationToken ct)
    {
        if (!Active || await store.FindBySourceAsync(companyId, SalesInvoice, salesInvoiceId, ct).ConfigureAwait(false) is not { } id)
        {
            return null;
        }

        var document = await store.GetAsync(companyId, id, ct).ConfigureAwait(false) ?? throw DisposalRules.NotFound();
        await groupTransfers.ReverseAsync(id, ct).ConfigureAwait(false);
        await periods.EnsureOpenAsync(reversalDate, ct).ConfigureAwait(false);
        // Luna iesirii inchisa (M5 4.5): fisa se reface in luna stornarii cu valorile de la iesire; procedura alege acelasi drum si cand amortizarea
        // s-a validat dupa iesire.
        var late = !await periods.IsOpenAsync(document.DocumentDate, ct).ConfigureAwait(false);
        var posted = await store.ReverseAsync(companyId, context.UserId, id, null, reversalDate, $"Stornarea facturii de vânzare ({document.Notes})",
            fromInvoice: true, ct, late).ConfigureAwait(false);
        posted = SaleReversal.KeepExitDepreciation(posted);
        await links.DeactivateAsync(Ref(id), ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(DisposalAccounting.Event(document, posted, reversalDate, true, companyId, context.CorrelationId), ct).ConfigureAwait(false);
        return posted.IsLate ? SaleReversal.Warning(document, reversalDate) : null;
    }

    public async Task AdjustSaleIncomeAsync(AssetSaleIncomeAdjustment request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureActive();
        await store.AdjustIncomeAsync(request.CompanyId, context.UserId, SalesInvoice, request.SalesInvoiceId, request.CreditNoteId, request.Date,
            request.Lines, ct).ConfigureAwait(false);
    }

    private bool Active => license.IsModuleActive(FixedAssetsModule.Code);

    private static DocumentRef Ref(long id) => new(FixedAssetsModule.Code, FixedAssetDocumentTypes.AssetDisposal, id);

    private void EnsureActive()
    {
        if (!Active)
        {
            throw new ErpException(ErpErrorKind.Validation, "FA_MODULE_INACTIVE",
                "Vânzarea mijloacelor fixe cere modulul Mijloace fixe, care nu este licențiat; scoateți liniile cu fișă din factură.");
        }
    }
}

/// <summary>
/// Stornarea facturii FV-MF cu luna iesirii inchisa (02.15 M5 4.5): fisa revine in luna stornarii cu valorile de la iesire. Cota lunii iesirii
/// („6811 = 28xx”, inregistrata in luna inchisa) nu se storneaza: nota de stornare inverseaza numai scoaterea din evidenta, iar evenimentul nu mai
/// anuleaza amortizarea lunii iesirii.
/// </summary>
public static class SaleReversal
{
    public static PostedAssetDisposal KeepExitDepreciation(PostedAssetDisposal posted)
    {
        ArgumentNullException.ThrowIfNull(posted);
        return posted.IsLate
            ? posted with { Effects = [.. posted.Effects.Select(e => e with { ExitDepreciation = 0m, ExitMonths = 0 })] }
            : posted;
    }

    public static string Warning(AssetDisposalData document, DateOnly reversalDate)
    {
        ArgumentNullException.ThrowIfNull(document);
        var assets = string.Join(", ", document.Lines.Select(l => l.InventoryNumber));
        return $"Luna ieșirii ({document.DocumentDate:MM.yyyy}) este închisă: fișele {assets} revin în evidență în {reversalDate:MM.yyyy}, cu valorile de la "
            + "ieșire. Amortizarea lunii ieșirii rămâne; lunile dintre ieșire și stornare se recuperează la amortizarea lunii stornării.";
    }
}
