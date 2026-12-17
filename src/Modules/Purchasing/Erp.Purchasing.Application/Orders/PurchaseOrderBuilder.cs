using System.Globalization;
using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Application.Orders;

/// <summary>Comanda calculata de server din intrarea utilizatorului (liniile, preturile, valorile) si avertizarile care nu blocheaza.</summary>
public sealed record OrderBuild(OrderSave Order, IReadOnlyList<string> Warnings);

/// <summary>
/// Construieste comanda de salvat din cererea utilizatorului (A3 3.3, 4.1), comuna salvarii ciornei si reviziei: UM-ul liniei, cantitatea de baza, pretul propus
/// de ISupplierPriceProvider, cota de TVA, valorile rotunjite prin IPrecisionService si NetAmountRon la cursul zilei comenzii (SP-13).
/// </summary>
public sealed class PurchaseOrderBuilder(IPurchaseOrderStore store, ISupplierPriceProvider prices, IExchangeRateProvider rates, IPrecisionService precision,
    IWarehouseLookup warehouses, Suppliers.SupplierBlockGuard blocks, ICurrentContext context)
{
    /// <param name="keepLineNumbers">true la revizie: liniile pastreaza LineNumber-ul lor (cele noi au unul dat de apelant); false la salvare: renumerotare 1..n.</param>
    public async Task<OrderBuild> BuildAsync(SavePurchaseOrder request, bool keepLineNumbers, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        // Gestiunea e optionala (NIR-urile din comanda o aleg fiecare); aleasa, se verifica la salvarea ciornei; o comanda deja trimisa isi pastreaza gestiunea
        // chiar daca intre timp a fost blocata (A3 4.9).
        var warehouse = keepLineNumbers || request.DeliveryWarehouseId is not int warehouseId ? null
            : await warehouses.GetAsync(warehouseId, cancellationToken).ConfigureAwait(false);
        if (!keepLineNumbers && request.DeliveryWarehouseId is not null && (warehouse is null || warehouse.CompanyId != companyId || !warehouse.IsActive || warehouse.IsBlocked))
        {
            throw new ErpException(ErpErrorKind.Conflict, "PURCH_ORDER_WAREHOUSE_INVALID", "Gestiunea de livrare nu există în firmă, este inactivă sau blocată.");
        }

        if (!keepLineNumbers)
        {
            // La revizie blocarea opreste numai cresterea valorii (A3 4.9): o verifica PurchaseOrderReviser, dupa calcul.
            await blocks.EnsureNotBlockedAsync(request.PartnerId, cancellationToken).ConfigureAwait(false);
        }

        var data = await store.LoadLineDataAsync(companyId, request.PartnerId, [.. request.Lines.Select(l => new OrderItemKey(l.ItemVariantId, l.UomId)).Distinct()],
            cancellationToken).ConfigureAwait(false);
        var terms = data.Terms;
        var currency = (request.CurrencyCode ?? terms?.CurrencyCode ?? "RON").ToUpperInvariant();
        // Data de livrare: data comenzii + termenul de livrare al furnizorului (conditiile lui, tab-ul Achizitii al partenerului); fara conditii, chiar data comenzii.
        var deliveryDate = request.DocDate.AddDays(terms?.LeadTimeDays ?? 0);
        var requestedDate = request.RequestedDate ?? deliveryDate;
        var items = data.Items.ToDictionary(i => (i.ItemVariantId, i.RequestedUomId));
        var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);

        var resolved = new List<(OrderLineInput Line, OrderItemData Item, decimal QtyBase)>();
        foreach (var line in request.Lines)
        {
            if (!items.TryGetValue((line.ItemVariantId, line.UomId), out var item))
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie are o variantă de articol inexistentă.");
            }

            if (item.FactorToBase is not { } factor || factor <= 0)
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_UOM_NOT_IN_ITEM_SET", "O linie are o unitate de măsură care nu face parte din setul articolului.");
            }

            resolved.Add((line, item, precision.RoundQuantity(line.Qty * factor, info)));
        }

        var proposals = await prices.ProposeAsync(companyId, request.PartnerId, request.DocDate, currency,
            [.. resolved.Select(r => (r.Line.ItemVariantId, r.Item.UomId, r.Line.Qty))], cancellationToken).ConfigureAwait(false);

        var warnings = new List<string>();
        var saved = new List<OrderLineSave>();
        decimal net = 0m, vat = 0m;
        for (var i = 0; i < resolved.Count; i++)
        {
            var (line, item, qtyBase) = resolved[i];
            var proposed = proposals.TryGetValue(i, out var p) ? p : null;
            var (unitPrice, discount, source, proposedPrice) = PurchaseOrderRules.ChoosePrice(line.UnitPrice, line.DiscountPct, proposed);
            if (line.UnitPrice is null && proposed is null)
            {
                warnings.Add($"Linia {i + 1} ({item.VariantCode}) nu are preț propus; introduceți prețul.");
            }

            var vatRateId = line.VatRateId ?? item.VatRateId;
            decimal vatPercent;
            if (vatRateId == item.VatRateId)
            {
                vatPercent = item.VatPercent;
            }
            else if (!context.HasPermission(PurchasingPermissions.OrderEditVat))
            {
                throw new ErpException(ErpErrorKind.Forbidden, "PURCH_ORDER_VAT_NOT_ALLOWED", "Schimbarea cotei de TVA pe linie cere dreptul Purch.Order.EditVat.");
            }
            else if (!data.VatPercents.TryGetValue(vatRateId, out vatPercent))
            {
                throw new ErpException(ErpErrorKind.Validation, "PURCH_INVALID_REFERENCE", "O linie are o cotă de TVA inexistentă.");
            }

            var lineNet = PurchaseOrderRules.LineNet(precision, info, line.Qty, unitPrice, discount);
            net += lineNet;
            vat += precision.RoundAmount(lineNet * vatPercent / 100m, info);

            if (item.MinOrderQty is { } min && item.CatalogUomId == item.UomId && line.Qty < min)
            {
                warnings.Add($"Linia {i + 1} ({item.VariantCode}): cantitatea este sub minimul furnizorului ({min.ToString("0.######", CultureInfo.InvariantCulture)}).");
            }

            if (item.OrderMultiple is { } multiple && item.CatalogUomId == item.UomId && multiple > 0 && line.Qty % multiple != 0)
            {
                warnings.Add($"Linia {i + 1} ({item.VariantCode}): cantitatea nu este multiplu de {multiple.ToString("0.######", CultureInfo.InvariantCulture)}.");
            }

            IReadOnlyList<OrderScheduleInput> schedules = line.Schedules is { Count: > 0 }
                ? [.. line.Schedules.Select((s, n) => s with { Seq = (short)(n + 1) })]
                : [new OrderScheduleInput(1, requestedDate, line.Qty)];
            saved.Add(new OrderLineSave(keepLineNumbers ? line.LineNumber ?? (i + 1) : i + 1, line.ItemVariantId, item.UomId, line.Qty, qtyBase, unitPrice, discount, (byte)source, null, proposedPrice, line.PriceReason?.Trim(),
                vatRateId, lineNet, item.SupplierItemCode, line.CostCenterId, line.ProjectId, schedules));
        }

        var rate = currency == "RON" ? 1m : (await rates.GetRateAsync(currency, request.DocDate, cancellationToken).ConfigureAwait(false)).PerUnit;
        var netRon = precision.RoundAmount(net * rate, info);
        var paymentDays = request.PaymentTermDays ?? terms?.PaymentTermDays ?? 30;
        if (paymentDays > 60)
        {
            warnings.Add("Termenul de plată depășește 60 de zile (Legea 72/2013).");
        }

        if (terms?.MinOrderAmount is { } minAmount && terms.CurrencyCode == currency && net < minAmount)
        {
            warnings.Add($"Valoarea comenzii este sub valoarea minimă a furnizorului ({minAmount.ToString("N2", CultureInfo.GetCultureInfo("ro-RO"))} {currency}).");
        }

        var order = new OrderSave(request.Id, request.TransactionTypeId, request.DocDate, request.PartnerId, request.BuyerUserId ?? terms?.BuyerUserId ?? context.UserId, currency,
            paymentDays, request.AdvancePct ?? 0m, request.Incoterm ?? terms?.Incoterm, request.IncotermPlace ?? terms?.IncotermPlace,
            request.TransportModeCode ?? terms?.TransportModeCode, request.DeliveryWarehouseId, requestedDate, deliveryDate, request.SupplierEmail ?? terms?.OrderEmail,
            request.Language ?? "ro", request.NoteToSupplier, request.InternalNote, terms?.ConfirmationRequired ?? data.Settings.ConfirmationRequired, net, vat, net + vat, netRon,
            saved, request.RowVersion);
        return new OrderBuild(order, warnings);
    }
}

internal sealed class SavePurchaseOrderHandler(IPurchaseOrderStore store, PurchaseOrderBuilder builder, ITransactionTypeService transactions, ICurrentContext context,
    IAuditScope audit) : ICommandHandler<SavePurchaseOrder, PurchaseOrderSaved>
{
    public async Task<PurchaseOrderSaved> Handle(SavePurchaseOrder request, CancellationToken cancellationToken)
    {
        // Tranzactia se fixeaza la creare: manuala, a firmei si permisa rolurilor utilizatorului (Nucleu 3.6); la modificare ramane cea a comenzii.
        if (request.Id is null)
        {
            var transaction = await ManualTransactions.RequireAsync(transactions, context.CompanyId, request.TransactionTypeId, PurchaseDocumentTypes.PurchaseOrder,
                cancellationToken).ConfigureAwait(false);
            request = request with { TransactionTypeId = transaction.Id };
        }

        var build = await builder.BuildAsync(request, keepLineNumbers: false, cancellationToken).ConfigureAwait(false);
        var order = build.Order;
        var (id, rowVersion) = await store.SaveAsync(context.CompanyId, order, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.PurchaseOrder", id, new { order.PartnerId, Currency = order.CurrencyCode, order.NetAmount, order.NetAmountRon, Lines = order.Lines.Count });
        return new PurchaseOrderSaved(id, rowVersion, build.Warnings);
    }
}

