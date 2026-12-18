using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Invoices;

// Factura FV-MF de vanzare a mijloacelor fixe (02.03 V1, V5, V6, precizarile din 02.15; 02.15 M5 3.2; pasul M5.3): fara sursa, doar linii cu articolul
// tehnic MF-VANZARE legate de o fisa (AssetId, cantitatea 1, denumirea fisei), cu dreptul Sales.Invoice.AssetLine. Ciorna rezerva fisele prin
// IAssetDisposalPort (65603 pe alta factura); validarea, in aceeasi tranzactie, creeaza iesirea IMF-VZ; nota de credit integrala o storneaza. Venitul
// liniei se conteaza pe 7583 (componenta AssetSale, cu centrul de cost al fisei).

/// <summary>Fisa de pe linia FV-MF (cautarea din factura).</summary>
public sealed record InvoiceAssetDto(long AssetId, string InventoryNumber, string Name);

/// <summary>Panoul fisei din factura (m5-01): valorile estimate la data facturii si rezultatul estimat fata de pretul fara TVA.</summary>
public sealed record InvoiceAssetPreviewDto(long AssetId, string InventoryNumber, decimal GrossBook, decimal AccumulatedBook, decimal ExitMonthDepreciation,
    decimal NetBook, decimal NetTax, decimal RevaluationReserve, decimal EstimatedGainLoss, string? PropertyVatRegime = null);

/// <summary>Linia FV-MF validata fara iesire (concordanta ASSET_SALES; trebuie sa nu existe niciuna).</summary>
public sealed record AssetSaleGapDto(long InvoiceId, string Number, DateOnly DocDate, long LineId, long AssetId, string InventoryNumber, decimal NetAmountRon);

/// <summary>Linia FV-MF validata (sales.usp_Invoice_AssetSaleLines).</summary>
public sealed record AssetSaleLineRow(long InvoiceId, string Number, DateOnly DocDate, long LineId, long AssetId, string InventoryNumber, decimal NetAmountRon);

/// <summary>Fisele pentru linia facturii FV-MF, dupa prefixul numarului de inventar sau al denumirii (InvoiceId: ciorna editata, ale carei fise raman vizibile).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAssetLine)]
public sealed record GetInvoiceAssets(string? Search = null, long? InvoiceId = null) : IQuery<IReadOnlyList<InvoiceAssetDto>>;

/// <summary>
/// Valorile estimate ale fisei la data facturii, pentru pretul fara TVA dat. Cu DiscountPct, pretul net e cel al liniei salvate (pretul minus discountul,
/// rotunjit ca pe factura; 02.15 M5, pasul M5.3; plan 5.1, E14).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceAssetLine)]
public sealed record GetInvoiceAssetPreview(long AssetId, DateOnly DocDate, decimal NetPrice, decimal? DiscountPct = null) : IQuery<InvoiceAssetPreviewDto>;

internal sealed class GetInvoiceAssetPreviewValidator : AbstractValidator<GetInvoiceAssetPreview>
{
    public GetInvoiceAssetPreviewValidator()
    {
        RuleFor(x => x.NetPrice).GreaterThanOrEqualTo(0m).WithName("netPrice").WithMessage("Prețul fără TVA este cel puțin zero.");
        // Vine din adresă, deci nu trece prin limita comună a zecimalelor din corpul cererii (DecimalText).
        RuleFor(x => x.NetPrice).Must(PreviewLimits.Fits).WithName("netPrice").WithMessage("Prețul este prea mare.");
        RuleFor(x => x.DiscountPct).Must(d => d is null or (>= 0m and < 100m)).WithName("discountPct").WithMessage("Discountul este sub 100%.");
    }
}

/// <summary>Concordanta ASSET_SALES (C3): liniile FV-MF validate in interval fara iesirea IMF-VZ (linia facturii neconsumata pe DISPOSE).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.InvoiceView)]
public sealed record GetAssetSalesCheck(DateOnly From, DateOnly To) : IQuery<IReadOnlyList<AssetSaleGapDto>>;

/// <summary>Logica facturii FV-MF folosita de salvarea, stergerea, validarea si stornarea facturii.</summary>
public sealed class AssetSaleInvoicing(IInvoiceStore store, IEnumerable<IAssetDisposalPort> ports, IPrecisionService precision, ICurrentContext context)
{
    public const string Behavior = "Invoice.AssetSale";

    public const string ConsumptionGroup = "DISPOSE";

    public static bool IsAssetSale(string behavior) => behavior == Behavior;

    /// <summary>Liniile ciornei: fiecare cu fisa ei, o singura data, cantitatea 1, pretul fara TVA si cota (implicit cota articolului MF-VANZARE).</summary>
    public async Task<IReadOnlyList<InvoiceLineSave>> BuildLinesAsync(SaveInvoice request, IReadOnlyList<InvoiceVatRateInfo> vatRates, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(vatRates);
        EnsureRight();
        var inputs = request.Lines ?? [];
        if (inputs.Count == 0)
        {
            throw SalesErrors.InvalidReference("Factura de vânzare a mijloacelor fixe are cel puțin o fișă.");
        }

        if (inputs.Any(l => l.AssetId is null || l.SalesOrderLineId is not null))
        {
            throw SalesErrors.InvalidReference("Pe factura de vânzare a mijloacelor fixe fiecare linie are o fișă de mijloc fix; alte articole se facturează separat.");
        }

        if (inputs.Select(l => l.AssetId).Distinct().Count() != inputs.Count)
        {
            throw SalesErrors.InvalidReference("O fișă apare de două ori pe factură.");
        }

        if (inputs.Any(l => l.UnitPrice is not >= 0m || l.Qty != 1m || l.DiscountPct is < 0m or >= 100m))
        {
            throw SalesErrors.InvalidReference("Linia cu fișă are cantitatea 1, prețul fără TVA cel puțin zero și discountul sub 100%.");
        }

        var item = await store.GetAssetSaleItemAsync(ct).ConfigureAwait(false)
            ?? throw ErpException.Conflict("SALES_ASSET_ITEM_MISSING", "Lipsește articolul tehnic MF-VANZARE (activ, nestocabil) al facturii de vânzare a mijloacelor fixe.");
        var assets = (await Port().GetAsync(context.CompanyId, [.. inputs.Select(l => l.AssetId!.Value)], request.DocDate, ct).ConfigureAwait(false))
            .ToDictionary(a => a.AssetId);
        var lines = new List<InvoiceLineSave>();
        foreach (var input in inputs)
        {
            var asset = assets.GetValueOrDefault(input.AssetId!.Value)
                ?? throw SalesErrors.InvalidReference("O fișă aleasă nu există în firma curentă.");
            var rateId = input.VatRateId ?? item.VatRateId;
            var rate = vatRates.FirstOrDefault(r => r.Id == rateId && r.IsValidAt(request.DocDate))
                ?? throw SalesErrors.InvalidReference("Cota de TVA a liniei nu este valabilă la data facturii.");
            var discount = input.DiscountPct ?? 0m;
            var net = NetPrice(input.UnitPrice!.Value, discount, amounts);
            lines.Add(new InvoiceLineSave(0, SalesInvoiceLineSource.Manual, null, null, item.VariantId, Name(asset), item.UomId, 1m, 1m, null,
                input.UnitPrice.Value, discount, rate.Id, rate.Percent, "S", null, net, InvoiceCalculator.Money(net * rate.Percent / 100m, amounts), 0m, 0m, null, null,
                request.DeliveryPointId, null, null, null, AssetId: asset.AssetId, AssetInventoryNumber: asset.InventoryNumber));
        }

        return lines;
    }

    /// <summary>Rezerva fisele liniilor pe ciorna salvata (lista goala elibereaza).</summary>
    public async Task ReserveAsync(long invoiceId, IEnumerable<InvoiceLineSave> lines, CancellationToken ct)
    {
        var assets = lines.Where(l => l.AssetId is not null).Select(l => l.AssetId!.Value).ToList();
        if (ports.FirstOrDefault() is { } port)
        {
            await port.ReserveAsync(context.CompanyId, invoiceId, assets, ct).ConfigureAwait(false);
        }
        else if (assets.Count > 0)
        {
            throw Inactive();
        }
    }

    /// <summary>Iesirea IMF-VZ a facturii validate (valoarea fara TVA in lei a fiecarei linii); intoarce centrul de cost al fiecarei fise pentru venit.</summary>
    public async Task<IReadOnlyDictionary<long, int?>> DisposeAsync(SalesInvoiceDetail invoice, string number, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(invoice);
        var h = invoice.Header;
        var sold = invoice.Lines.Where(l => l.AssetId is not null).ToList();
        if (sold.Count == 0)
        {
            throw SalesErrors.InvalidReference("Factura de vânzare a mijloacelor fixe nu are nicio fișă.");
        }

        var port = Port();
        var assets = await port.GetAsync(context.CompanyId, [.. sold.Select(l => l.AssetId!.Value)], h.DocDate, ct).ConfigureAwait(false);
        await port.DisposeAsync(new AssetSaleDisposalRequest(context.CompanyId, h.Id, number, h.DocDate, h.PartnerId,
            [.. sold.Select(l => new AssetSaleLine(l.Id, l.AssetId!.Value, InvoiceCalculator.Money(l.NetAmountRon, amounts)))]), ct).ConfigureAwait(false);
        return assets.ToDictionary(a => a.AssetId, a => a.CostCenterId);
    }

    /// <summary>Nota de credit integrala a unei facturi FV-MF storneaza iesirea ei (nimic la alte facturi); intoarce avertismentul stornarii cu luna
    /// iesirii inchisa (02.15 M5 4.5), daca e cazul.</summary>
    public async Task<string?> ReverseAsync(long invoiceId, DateOnly date, CancellationToken ct) =>
        ports.FirstOrDefault() is { } port
            ? await port.ReverseAsync(context.CompanyId, invoiceId, date, ct).ConfigureAwait(false)
            : null;

    /// <summary>Diferenta de pret pe liniile cu fisa ale notei de credit (decizia D4): ajusteaza venitul vanzarii fiecarei facturi creditate; intoarce
    /// centrul de cost al fiecarei fise pentru 7583.</summary>
    public async Task<IReadOnlyDictionary<long, int?>> AdjustIncomeAsync(SalesInvoiceDetail note, CancellationToken ct)
    {
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(note);
        var port = Port();
        var lines = note.Lines.Where(l => l.AssetId is not null).ToList();
        if (lines.Any(l => l.OriginalInvoiceId is null))
        {
            throw SalesErrors.InvalidReference("Linia cu fișă a notei de credit nu are factura creditată.");
        }

        foreach (var invoice in lines.GroupBy(l => l.OriginalInvoiceId!.Value))
        {
            await port.AdjustSaleIncomeAsync(new AssetSaleIncomeAdjustment(context.CompanyId, invoice.Key, note.Header.Id, note.Header.DocDate,
                [.. invoice.Select(l => new AssetSaleIncomeAdjustmentLine(l.Id, l.AssetId!.Value, InvoiceCalculator.Money(l.NetAmountRon, amounts)))]), ct)
                .ConfigureAwait(false);
        }

        var assets = await port.GetAsync(context.CompanyId, [.. lines.Select(l => l.AssetId!.Value).Distinct()], note.Header.DocDate, ct).ConfigureAwait(false);
        return assets.ToDictionary(a => a.AssetId, a => a.CostCenterId);
    }

    public async Task<IReadOnlyList<InvoiceAssetDto>> SearchAsync(string? search, long? invoiceId, CancellationToken ct) =>
        ports.FirstOrDefault() is { } port
            ? [.. (await port.SearchAsync(context.CompanyId, search, invoiceId, ct).ConfigureAwait(false))
                .Select(a => new InvoiceAssetDto(a.AssetId, a.InventoryNumber, a.Name))]
            : [];

    public async Task<InvoiceAssetPreviewDto> PreviewAsync(long assetId, DateOnly date, decimal netPrice, CancellationToken ct)
    {
        var p = await Port().PreviewAsync(context.CompanyId, assetId, date, netPrice, ct).ConfigureAwait(false);
        return new InvoiceAssetPreviewDto(p.AssetId, p.InventoryNumber, p.GrossBook, p.AccumulatedBook, p.ExitMonthDepreciation, p.NetBook, p.NetTax,
            p.RevaluationReserve, p.EstimatedGainLoss, p.PropertyVatRegime);
    }

    /// <summary>Pretul net al liniei cu fisa: pretul minus discountul, rotunjit ca valoarea liniei (acelasi calcul la salvare si la previzualizare).</summary>
    public static decimal NetPrice(decimal unitPrice, decimal discountPct, PrecisionInfo amounts) => InvoiceCalculator.Money(unitPrice * (1m - (discountPct / 100m)), amounts);

    /// <summary>Precizia valorii a firmei curente, pentru pretul net al liniei cu fisa.</summary>
    public Task<PrecisionInfo> AmountsAsync(CancellationToken ct) => precision.ResolveAsync(context.CompanyId, null, null, ct);

    private static string Name(SaleableAssetDto asset) => asset.Name.Length <= 300 ? asset.Name : asset.Name[..300];

    private void EnsureRight()
    {
        if (!context.HasPermission(SalesPermissions.InvoiceAssetLine))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "SALES_INV_ASSET_LINE_FORBIDDEN", "Nu aveți dreptul de a factura mijloace fixe (linia cu fișă).");
        }
    }

    private IAssetDisposalPort Port() => ports.FirstOrDefault() ?? throw Inactive();

    private static ErpException Inactive() => new(ErpErrorKind.Validation, "FA_MODULE_INACTIVE",
        "Vânzarea mijloacelor fixe cere modulul Mijloace fixe; scoateți liniile cu fișă din factură.");
}

internal sealed class AssetSaleInvoiceQueries(AssetSaleInvoicing invoicing, IInvoiceStore store, IDocumentLinkService links, ICurrentContext context)
    : IQueryHandler<GetInvoiceAssets, IReadOnlyList<InvoiceAssetDto>>, IQueryHandler<GetInvoiceAssetPreview, InvoiceAssetPreviewDto>,
    IQueryHandler<GetAssetSalesCheck, IReadOnlyList<AssetSaleGapDto>>
{
    public Task<IReadOnlyList<InvoiceAssetDto>> Handle(GetInvoiceAssets request, CancellationToken cancellationToken) =>
        invoicing.SearchAsync(request.Search, request.InvoiceId, cancellationToken);

    public async Task<InvoiceAssetPreviewDto> Handle(GetInvoiceAssetPreview request, CancellationToken cancellationToken)
    {
        var amounts = await invoicing.AmountsAsync(cancellationToken).ConfigureAwait(false);
        return await invoicing.PreviewAsync(request.AssetId, request.DocDate, AssetSaleInvoicing.NetPrice(request.NetPrice, request.DiscountPct ?? 0m, amounts),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AssetSaleGapDto>> Handle(GetAssetSalesCheck request, CancellationToken cancellationToken)
    {
        var lines = await store.GetAssetSaleLinesAsync(context.CompanyId, request.From, request.To, cancellationToken).ConfigureAwait(false);
        if (lines.Count == 0)
        {
            return [];
        }

        var available = (await links.GetAvailableAsync([.. lines.Select(Key)], cancellationToken).ConfigureAwait(false))
            .ToDictionary(a => a.Line.LineId ?? 0, a => a.Available);
        return [.. lines.Where(l => available.GetValueOrDefault(l.LineId) > 0m)
            .Select(l => new AssetSaleGapDto(l.InvoiceId, l.Number, l.DocDate, l.LineId, l.AssetId, l.InventoryNumber, l.NetAmountRon))];
    }

    private static SourceLineKey Key(AssetSaleLineRow line) =>
        new(SalesDocumentTypes.Module, SalesDocumentTypes.Invoice, line.InvoiceId, line.LineId, AssetSaleInvoicing.ConsumptionGroup);
}
