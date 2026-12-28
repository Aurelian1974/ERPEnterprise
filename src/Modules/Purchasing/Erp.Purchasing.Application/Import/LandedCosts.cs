using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Application.Receipts;
using Erp.Purchasing.Application.Settings;
using Erp.Purchasing.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Import;

// Costul complet al marfii importate (02.04 A6 3.2, 4.4, 4.5; pasul A6.3): componentele pe linia NIR-ului de import (marfa la cursul vamal, taxele din DVI, facturile
// auxiliare) si repartizarea costurilor sosite dupa receptie (CA-NIR) prin documentul CA al Stocurilor (S3).

/// <summary>O linie de cost aleasa: linia facturii auxiliare (LineKind 3), componenta ei si, optional, baza de repartizare.</summary>
public sealed record LandedCostPick(long InvoiceLineId, LandedCostComponent Component, AllocationBasis? Basis = null);

/// <summary>Linia NIR-ului de import cu linia facturii de import din spatele ei.</summary>
public sealed record ImportReceiptLine(long ReceiptLineId, int ItemVariantId, decimal AcceptedQtyBase, long? InvoiceLineId, decimal InvoiceQtyBase, decimal InvoiceNetAmount,
    decimal InvoiceNetAmountRon, decimal? WeightKg, decimal? VolumeM3);

/// <summary>O linie DVI care acopera o linie a facturii, cu taxele ei (taxa vamala + antidumping + acciza + altele) si ponderea liniei facturii in DVI.</summary>
public sealed record ImportDutyShare(long DeclarationLineId, long InvoiceLineId, decimal TaxesRon, decimal InvoiceLineNetAmountRon, decimal DeclarationLineNetAmountRon);

/// <summary>O linie de cost a unei facturi (auxiliare sau de cost), cu starea facturii.</summary>
public sealed record CostSourceLine(long InvoiceLineId, long InvoiceId, byte LineKind, byte InvoiceStatus, decimal NetAmountRon);

public sealed record ImportCostData(long ReceiptId, byte ReceiptStatus, IReadOnlyList<ImportReceiptLine> Lines, long? DeclarationId, byte? DeclarationStatus,
    decimal? CustomsExchangeRate, IReadOnlyList<ImportDutyShare> Duties, IReadOnlyList<CostSourceLine> CostLines);

/// <summary>O componenta de scris pe linia NIR-ului; InvoiceValueRon = valoarea facturii in lei, pentru diferenta de curs (doar la marfa).</summary>
public sealed record ReceiptCostSave(long ReceiptLineId, LandedCostComponent Component, string SourceType, long SourceLineId, decimal AmountRon, AllocationBasis? Basis,
    decimal? InvoiceValueRon);

public sealed record LandedCostTargetData(long ReceiptId, long ReceiptLineId, byte ReceiptStatus, bool IsReversed, int ItemVariantId, decimal AcceptedQtyBase,
    decimal NetAmountRon, decimal? WeightKg, decimal? VolumeM3, IReadOnlyList<long> TrackingIds);

public sealed record LandedCostAllocationDto(long Id, long SourceInvoiceId, DateOnly AllocationDate, AllocationBasis Basis, LandedCostComponent Component, decimal AmountRon,
    byte Status, int? StockAdjustmentId, IReadOnlyList<LandedCostTargetDto> Targets);

public sealed record LandedCostTargetDto(long ReceiptLineId, long ReceiptId, decimal BasisValue, decimal AmountRon);

public sealed record ImportShipmentDto(long Id, string Number, int PartnerId, string PartnerName, string? Incoterm, string? IncotermPlace, string? TransportModeCode,
    string? ContainerOrVehicleNo, string? Uit, DateOnly? Etd, DateOnly? Eta, DateOnly? ArrivedAt, ImportShipmentStatus Status, string? Notes,
    IReadOnlyList<ShipmentDocumentDto> Documents, IReadOnlyList<ShipmentExpectedCostDto> ExpectedCosts, byte[] RowVersion);

public sealed record ShipmentDocumentDto(string DocumentType, long DocumentId, string? Number, byte? Status);

public sealed record ShipmentExpectedCostDto(long? Id, LandedCostComponent Component, string Description, decimal? EstimatedRon, long? InvoiceId);

public interface ILandedCostStore
{
    Task<ImportCostData?> GetImportCostDataAsync(int companyId, long receiptId, long? declarationId, IReadOnlyCollection<long> costLineIds, CancellationToken ct);

    /// <summary>Rescrie componentele NIR-ului si consumul liniilor de cost (53655), apoi costul unitar al liniilor = Σ componente / cantitatea acceptata.</summary>
    Task SaveImportCostsAsync(long receiptId, IReadOnlyList<ReceiptCostSave> costs, CancellationToken ct);

    /// <summary>Reface costul unitar al liniilor NIR-ului din componente; intoarce diferenta de curs (marfa la cursul NIR-ului − valoarea facturii) si DVI-urile folosite.</summary>
    Task<(bool HasCosts, decimal FxDifferenceRon, IReadOnlyList<byte> DeclarationStatuses)> RefreshReceiptCostsAsync(long receiptId, CancellationToken ct);

    Task<IReadOnlyList<LandedCostTargetData>> GetTargetsAsync(int companyId, IReadOnlyCollection<long> receiptIds, CancellationToken ct);

    Task<long> SaveAllocationAsync(int companyId, int transactionTypeId, long invoiceId, DateOnly date, AllocationBasis basis, LandedCostComponent component, decimal amountRon,
        IReadOnlyList<(long InvoiceLineId, decimal AmountRon)> sources, IReadOnlyList<(long ReceiptLineId, decimal BasisValue, decimal AmountRon)> targets, int userId,
        CancellationToken ct);

    Task SetAllocationValidatedAsync(long id, int? stockAdjustmentId, int userId, CancellationToken ct);

    Task<LandedCostAllocationDto?> GetAllocationAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<ReceiptLineCostDto>> GetReceiptLineCostsAsync(int companyId, long receiptId, CancellationToken ct);

    /// <summary>Gestiunile NIR-urilor cerute care exista in firma.</summary>
    Task<IReadOnlyList<(long ReceiptId, int WarehouseId)>> GetReceiptWarehousesAsync(int companyId, IReadOnlyCollection<long> receiptIds, CancellationToken ct);

    Task<long> SaveShipmentAsync(int companyId, SaveImportShipment save, int userId, CancellationToken ct);

    Task<ImportShipmentDto?> GetShipmentAsync(int companyId, long id, CancellationToken ct);

    Task<IReadOnlyList<ImportShipmentDto>> ListShipmentsAsync(int companyId, bool openOnly, bool all, CancellationToken ct);
}

/// <summary>
/// Costurile NIR-ului de import la validare (A6 4.4 pasii 4–5): costul unitar refacut din componente, DVI-ul validat (53654) si diferenta de curs dintre marfa
/// la cursul vamal si factura, inchisa pe 765 / 665.
/// </summary>
public sealed class ImportReceiptCosts(ILandedCostStore store)
{
    public async Task<decimal?> PrepareAsync(long receiptId, CancellationToken ct)
    {
        var (hasCosts, fx, declarations) = await store.RefreshReceiptCostsAsync(receiptId, ct).ConfigureAwait(false);
        if (!hasCosts)
        {
            return null;
        }

        if (declarations.Any(s => s != 3))
        {
            throw new ErpException(ErpErrorKind.Conflict, ImportErrorCodes.CustomsNotValidated, "NIR-ul de import folosește un DVI nevalidat.");
        }

        return fx;
    }

    /// <summary>Adauga diferenta de curs la contarea NIR-ului: castig „408 = 765” (ImportFxGain), pierdere „665 = 408” (ImportFxLoss).</summary>
    public static AccountingPayload? WithFx(AccountingPayload? accounting, GoodsReceiptDetail receipt, string number, decimal fx)
    {
        if (fx == 0m)
        {
            return accounting;
        }

        var h = receipt.Header;
        var component = new AccountingComponent(fx > 0m ? "ImportFxGain" : "ImportFxLoss", Math.Abs(fx), Math.Abs(fx)) { PartnerId = h.PartnerId };
        return accounting is null
            ? new AccountingPayload("Purchasing.GoodsReceipt", number, h.ReceiptDate, h.AccountingDate, "RON", 1m, [], [component])
            {
                SourceModule = "Purchasing", DocumentId = h.Id, PartnerId = h.PartnerId,
            }
            : accounting with { Components = [.. accounting.Components, component] };
    }
}

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetReceiptLineCosts(long ReceiptId) : IQuery<IReadOnlyList<ReceiptLineCostDto>>;

/// <summary>
/// Costul complet pe NIR-ul de import in ciorna (A6 4.4 pasul 3): marfa la cursul ales (ImportCostRate: vamal din DVI sau BNR al NIR-ului), taxele din DVI pe liniile
/// facturii, costurile auxiliare repartizate dupa baza (3.4). O linie de cost se consuma o singura data (53655).
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptEdit)]
[Audited("Purch.GoodsReceipt.ImportCosts")]
public sealed record ApplyImportCosts(long ReceiptId, long? DeclarationId, IReadOnlyList<LandedCostPick> CostLines) : ICommand<IReadOnlyList<ReceiptLineCostDto>>;

/// <summary>
/// CA-NIR (A6 4.5): liniile de cost ale unei facturi validate repartizate pe liniile NIR-urilor validate, dupa baza propusa sau aleasa (manual: suma pe linii, 53656).
/// Sub LandedCostAutoValidateBelowRon documentul CA al Stocurilor se valideaza imediat; peste prag ramane la contabilul de stocuri.
/// </summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.LandedCostEdit)]
[Audited("Purch.LandedCost.Allocate")]
public sealed record AllocateLandedCost(long InvoiceId, IReadOnlyList<long> InvoiceLineIds, IReadOnlyList<long> ReceiptIds, LandedCostComponent Component,
    AllocationBasis? Basis, IReadOnlyList<ManualLandedAmount>? ManualAmounts, DateOnly? AllocationDate) : ICommand<LandedCostAllocationDto>;

public sealed record ManualLandedAmount(long ReceiptLineId, decimal AmountRon);

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ReceiptView)]
public sealed record GetLandedCostAllocation(long Id) : IQuery<LandedCostAllocationDto>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ImportShipmentManage)]
[Audited("Purch.ImportShipment.Save")]
public sealed record SaveImportShipment(long? Id, string? Number, int PartnerId, string? Incoterm, string? IncotermPlace, string? TransportModeCode,
    string? ContainerOrVehicleNo, string? Uit, DateOnly? Etd, DateOnly? Eta, DateOnly? ArrivedAt, ImportShipmentStatus Status, string? Notes,
    IReadOnlyList<ShipmentDocumentDto> Documents, IReadOnlyList<ShipmentExpectedCostDto> ExpectedCosts, byte[]? RowVersion) : ICommand<long>;

[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ImportShipmentManage)]
public sealed record GetImportShipment(long Id) : IQuery<ImportShipmentDto>;

/// <summary>Importurile deschise (A6 4.6): dosarele pana la „Costuri complete”, cu documentele si costurile asteptate.</summary>
[Module(PurchasingModule.Code)]
[RequiresPermission(PurchasingPermissions.ImportShipmentManage)]
public sealed record ListImportShipments(bool OpenOnly = true, bool All = false) : IQuery<IReadOnlyList<ImportShipmentDto>>;

/// <summary>Costurile ating numai NIR-uri din firma curenta si din gestiunile utilizatorului (A4 8); un NIR nepermis se trateaza ca unul inexistent.</summary>
public sealed class LandedCostReceiptAccess(ILandedCostStore store, ReceiptWarehouseAccess access, ICurrentContext context)
{
    public async Task<bool> CanSeeAllAsync(IEnumerable<long> receiptIds, CancellationToken ct)
    {
        var ids = receiptIds.Distinct().ToList();
        var found = await store.GetReceiptWarehousesAsync(context.CompanyId, ids, ct).ConfigureAwait(false);
        return found.Count == ids.Count && (await access.FilterAsync(found, r => r.WarehouseId, ct).ConfigureAwait(false)).Count == ids.Count;
    }

    public async Task EnsureAsync(long receiptId, CancellationToken ct)
    {
        if (!await CanSeeAllAsync([receiptId], ct).ConfigureAwait(false))
        {
            throw ReceiptErrors.NotFound();
        }
    }
}

internal sealed class GetReceiptLineCostsHandler(ILandedCostStore store, LandedCostReceiptAccess access, ICurrentContext context)
    : IQueryHandler<GetReceiptLineCosts, IReadOnlyList<ReceiptLineCostDto>>
{
    public async Task<IReadOnlyList<ReceiptLineCostDto>> Handle(GetReceiptLineCosts request, CancellationToken cancellationToken)
    {
        await access.EnsureAsync(request.ReceiptId, cancellationToken).ConfigureAwait(false);
        return await store.GetReceiptLineCostsAsync(context.CompanyId, request.ReceiptId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class ApplyImportCostsValidator : AbstractValidator<ApplyImportCosts>
{
    public ApplyImportCostsValidator()
    {
        RuleFor(x => x.CostLines).NotNull();
        RuleFor(x => x.CostLines).Must((x, lines) => lines is null || x.DeclarationId is not null || lines.Count > 0)
            .WithMessage("Alege DVI-ul sau cel puțin o linie de cost.");
        RuleForEach(x => x.CostLines).ChildRules(pick => pick.RuleFor(p => p.Component).Must(LandedCostRules.IsCost).WithMessage("Componenta costului nu e validă."));
    }
}

internal sealed class AllocateLandedCostValidator : AbstractValidator<AllocateLandedCost>
{
    public AllocateLandedCostValidator()
    {
        RuleFor(x => x.InvoiceId).GreaterThan(0).WithMessage("Alege factura de cost.");
        RuleFor(x => x.InvoiceLineIds).NotEmpty().WithMessage("Alege cel puțin o linie de cost.");
        RuleFor(x => x.ReceiptIds).NotEmpty().WithMessage("Alege cel puțin un NIR.");
        RuleFor(x => x.Component).Must(LandedCostRules.IsCost).WithMessage("Componenta costului nu e validă.");
        RuleFor(x => x.Basis).IsInEnum();
    }
}

internal static class LandedCostRules
{
    /// <summary>Valoarea marfii vine din liniile NIR-ului, nu dintr-o linie de cost.</summary>
    public static bool IsCost(LandedCostComponent component) => component != LandedCostComponent.GoodsValue && Enum.IsDefined(component);
}

internal sealed class ApplyImportCostsHandler(ILandedCostStore store, IGoodsReceiptStore receipts, IPurchaseSettingsProvider settings, IPrecisionService precision,
    LandedCostReceiptAccess access, ICurrentContext context, IAuditScope audit) : ICommandHandler<ApplyImportCosts, IReadOnlyList<ReceiptLineCostDto>>
{
    public async Task<IReadOnlyList<ReceiptLineCostDto>> Handle(ApplyImportCosts request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        await access.EnsureAsync(request.ReceiptId, cancellationToken).ConfigureAwait(false);
        var data = await store.GetImportCostDataAsync(companyId, request.ReceiptId, request.DeclarationId, [.. request.CostLines.Select(c => c.InvoiceLineId)],
            cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        if (data.ReceiptStatus is not (1 or 2))
        {
            throw ReceiptErrors.NotEditable();
        }

        if (request.DeclarationId is not null && data.DeclarationStatus != 3)
        {
            throw new ErpException(ErpErrorKind.Conflict, ImportErrorCodes.CustomsNotValidated, "DVI-ul ales nu e validat.");
        }

        if (data.CostLines.Count != request.CostLines.Count || data.CostLines.Any(c => c.InvoiceStatus != (byte)SupplierInvoiceStatus.Validated
            || c.LineKind != (byte)InvoiceLineKind.LandedCost))
        {
            throw ReceiptErrors.Reference("O linie de cost aleasă nu e o linie de cost de achiziție a unei facturi validate.");
        }

        var receipt = await receipts.GetAsync(companyId, request.ReceiptId, cancellationToken).ConfigureAwait(false) ?? throw ReceiptErrors.NotFound();
        var info = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var useCustoms = (await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false)).ImportCostRate == 1 && data.CustomsExchangeRate is not null;
        var rate = useCustoms ? data.CustomsExchangeRate!.Value : receipt.Header.ExchangeRate;
        var lines = data.Lines.Where(l => l.InvoiceLineId is not null && l.AcceptedQtyBase > 0m).ToList();
        var costs = new List<ReceiptCostSave>();
        var goods = new Dictionary<long, decimal>();
        foreach (var l in lines)
        {
            var share = l.InvoiceQtyBase == 0m ? 1m : l.AcceptedQtyBase / l.InvoiceQtyBase;
            var value = precision.RoundAmount(l.InvoiceNetAmount * share * rate, info);
            goods[l.ReceiptLineId] = value;
            costs.Add(new ReceiptCostSave(l.ReceiptLineId, LandedCostComponent.GoodsValue, "SupplierInvoiceLine", l.InvoiceLineId!.Value, value, null,
                precision.RoundAmount(l.InvoiceNetAmountRon * share, info)));
            foreach (var duty in data.Duties.Where(d => d.InvoiceLineId == l.InvoiceLineId))
            {
                var part = duty.DeclarationLineNetAmountRon == 0m ? duty.TaxesRon : duty.TaxesRon * duty.InvoiceLineNetAmountRon / duty.DeclarationLineNetAmountRon;
                var amount = precision.RoundAmount(part * share, info);
                if (amount != 0m)
                {
                    costs.Add(new ReceiptCostSave(l.ReceiptLineId, LandedCostComponent.CustomsDuty, "CustomsDeclarationLine", duty.DeclarationLineId, amount, null, null));
                }
            }
        }

        foreach (var pick in request.CostLines)
        {
            var source = data.CostLines.Single(c => c.InvoiceLineId == pick.InvoiceLineId);
            var basis = pick.Basis ?? ImportCostRules.ProposedBasis((byte)pick.Component, lines.All(l => l.WeightKg is > 0m));
            var weights = LandedCostBasis.Values(basis, lines.Select(l => (l.AcceptedQtyBase, goods[l.ReceiptLineId], l.WeightKg, l.VolumeM3)).ToList());
            var split = ImportCostRules.Split(source.NetAmountRon, weights, amounts);
            for (var i = 0; i < lines.Count; i++)
            {
                costs.Add(new ReceiptCostSave(lines[i].ReceiptLineId, pick.Component, "SupplierInvoiceLine", pick.InvoiceLineId, split[i], basis, null));
            }
        }

        await store.SaveImportCostsAsync(request.ReceiptId, costs, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.GoodsReceipt", request.ReceiptId, new { request.DeclarationId, CostLines = request.CostLines.Count, Total = costs.Sum(c => c.AmountRon) });
        return await store.GetReceiptLineCostsAsync(companyId, request.ReceiptId, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Valorile bazei de repartizare pe linii (A6 3.4); greutatea sau volumul lipsa pe o linie opresc repartizarea (53657).</summary>
public static class LandedCostBasis
{
    public static IReadOnlyList<decimal> Values(AllocationBasis basis, IReadOnlyList<(decimal Qty, decimal Value, decimal? WeightKg, decimal? VolumeM3)> lines) => basis switch
    {
        AllocationBasis.Quantity => [.. lines.Select(l => l.Qty)],
        AllocationBasis.Weight => [.. lines.Select(l => l.WeightKg is > 0m ? l.WeightKg.Value * l.Qty : throw NoBasis("greutate"))],
        AllocationBasis.Volume => [.. lines.Select(l => l.VolumeM3 is > 0m ? l.VolumeM3.Value * l.Qty : throw NoBasis("volum"))],
        _ => [.. lines.Select(l => l.Value)],
    };

    private static ErpException NoBasis(string what) =>
        new(ErpErrorKind.Conflict, ImportErrorCodes.LandedCostNoBasis, $"Baza „{what}” cere {what} pe toate liniile; o linie nu are {what}.");
}

internal sealed class AllocateLandedCostHandler(ILandedCostStore store, ISupplierInvoiceStore invoices, IStockLedger ledger, IPurchaseSettingsProvider settings,
    ITransactionTypeService transactions, IPeriodLock periods, IOutbox outbox, LandedCostReceiptAccess access, IPrecisionService precision, ICurrentContext context, TimeProvider time,
    IAuditScope audit) : ICommandHandler<AllocateLandedCost, LandedCostAllocationDto>
{
    public async Task<LandedCostAllocationDto> Handle(AllocateLandedCost request, CancellationToken cancellationToken)
    {
        var companyId = context.CompanyId;
        var amounts = await precision.ResolveAsync(companyId, null, null, cancellationToken).ConfigureAwait(false);
        var invoice = await invoices.GetAsync(companyId, request.InvoiceId, cancellationToken).ConfigureAwait(false) ?? throw InvoiceErrors.NotFound();
        if (invoice.Header.Status != SupplierInvoiceStatus.Validated)
        {
            throw InvoiceErrors.Conflict("PURCH_INVALID_DATA", "Costurile se repartizează dintr-o factură validată.");
        }

        var sourceLines = invoice.Lines.Where(l => request.InvoiceLineIds.Contains(l.Id)).ToList();
        if (sourceLines.Count != request.InvoiceLineIds.Count || sourceLines.Any(l => l.LineKind != InvoiceLineKind.LandedCost))
        {
            throw InvoiceErrors.Conflict("PURCH_INVALID_REFERENCE", "O linie aleasă nu e o linie de cost de achiziție a facturii.");
        }

        var targets = await store.GetTargetsAsync(companyId, request.ReceiptIds, cancellationToken).ConfigureAwait(false);
        if (targets.Count == 0 || targets.Any(t => t.ReceiptStatus != 3 || t.IsReversed) || targets.Select(t => t.ReceiptId).Distinct().Count() != request.ReceiptIds.Count
            || !await access.CanSeeAllAsync(request.ReceiptIds, cancellationToken).ConfigureAwait(false))
        {
            throw new ErpException(ErpErrorKind.Conflict, ImportErrorCodes.LandedCostTargetInvalid, "Țintele sunt doar NIR-uri validate și nestornate.");
        }

        var amount = sourceLines.Sum(l => l.NetAmountRon);
        var basis = request.ManualAmounts is { Count: > 0 } ? AllocationBasis.Manual
            : request.Basis ?? ImportCostRules.ProposedBasis((byte)request.Component, targets.All(t => t.WeightKg is > 0m));
        IReadOnlyList<decimal> split;
        IReadOnlyList<decimal> basisValues;
        if (basis == AllocationBasis.Manual)
        {
            var manual = request.ManualAmounts ?? [];
            split = [.. targets.Select(t => manual.FirstOrDefault(m => m.ReceiptLineId == t.ReceiptLineId)?.AmountRon ?? 0m)];
            basisValues = split;
            if (split.Sum() != amount)
            {
                throw new ErpException(ErpErrorKind.Validation, ImportErrorCodes.LandedCostSumMismatch,
                    string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Repartizarea manuală dă {split.Sum():N2}, iar liniile de cost {amount:N2}."));
            }
        }
        else
        {
            basisValues = LandedCostBasis.Values(basis, [.. targets.Select(t => (t.AcceptedQtyBase, t.NetAmountRon, t.WeightKg, t.VolumeM3))]);
            split = ImportCostRules.Split(amount, basisValues, amounts);
        }

        var date = request.AllocationDate ?? OrderDays.Today(time);
        for (var i = 0; i < 24 && await periods.IsClosedAsync(companyId, date, cancellationToken).ConfigureAwait(false); i++)
        {
            date = new DateOnly(date.Year, date.Month, 1).AddMonths(1);
        }

        var transaction = (await transactions.ListForUserAsync(companyId, PurchaseDocumentTypes.LandedCostAllocation, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(t => t.Code == "CA-NIR") ?? throw InvoiceErrors.Conflict("PURCH_INVALID_DATA", "Tranzacția CA-NIR nu e activă în firmă.");
        var id = await store.SaveAllocationAsync(companyId, transaction.Id, request.InvoiceId, date, basis, request.Component, amount,
            [.. sourceLines.Select(l => (l.Id, l.NetAmountRon))], [.. targets.Select((t, i) => (t.ReceiptLineId, basisValues[i], split[i]))], context.UserId,
            cancellationToken).ConfigureAwait(false);

        // Stocurile (S3): partea in stoc corecteaza straturile, partea iesita merge pe 607; sub prag se valideaza imediat (decizia 8).
        var auto = amount < (await settings.GetAsync(companyId, cancellationToken).ConfigureAwait(false)).LandedCostAutoValidateBelowRon;
        int? adjustment = null;
        if (ledger.IsEnabled)
        {
            adjustment = await ledger.AdjustInboundCostAsync(new InboundCostAdjustmentRequest(companyId, InboundCostSourceKind.ServiceInvoice, request.InvoiceId, date, amount,
                AllocationBasis.Manual, [.. targets.SelectMany((t, i) => TrackingAmounts(t, split[i], amounts))], auto), cancellationToken).ConfigureAwait(false);
        }

        await store.SetAllocationValidatedAsync(id, adjustment, context.UserId, cancellationToken).ConfigureAwait(false);
        await outbox.EnqueueAsync(new CostAchizitieRepartizat(id, request.InvoiceId, request.Component, amount,
            [.. targets.Select((t, i) => new LandedCostEventTarget(t.ReceiptId, t.ReceiptLineId, split[i]))])
        {
            CompanyId = companyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Purch.LandedCostAllocation", id, new { request.InvoiceId, basis, amount, Targets = targets.Count, AutoValidated = auto });
        return (await store.GetAllocationAsync(companyId, id, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Suma liniei NIR-ului impartita pe randurile ei de urmarire dupa cantitate (tinta corectiei e randul de urmarire, A4 regula 3).</summary>
    private static IEnumerable<InboundCostTarget> TrackingAmounts(LandedCostTargetData target, decimal amount, PrecisionInfo amounts)
    {
        var parts = ImportCostRules.Split(amount, [.. target.TrackingIds.Select(_ => 1m)], amounts);
        return target.TrackingIds.Select((id, i) => new InboundCostTarget(PurchaseDocumentTypes.Module, id, parts[i]));
    }
}

internal sealed class GetLandedCostAllocationHandler(ILandedCostStore store, LandedCostReceiptAccess access, ICurrentContext context)
    : IQueryHandler<GetLandedCostAllocation, LandedCostAllocationDto>
{
    public async Task<LandedCostAllocationDto> Handle(GetLandedCostAllocation request, CancellationToken cancellationToken)
    {
        // Repartizarea se vede intreaga sau deloc: fara tintele nepermise, sumele ei nu ar mai inchide.
        var allocation = await store.GetAllocationAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false);
        return allocation is not null && await access.CanSeeAllAsync(allocation.Targets.Select(t => t.ReceiptId), cancellationToken).ConfigureAwait(false)
            ? allocation
            : throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Repartizarea nu există.");
    }
}

internal sealed class SaveImportShipmentValidator : AbstractValidator<SaveImportShipment>
{
    public SaveImportShipmentValidator()
    {
        RuleFor(x => x.Number).MaximumLength(30);
        RuleFor(x => x.ContainerOrVehicleNo).MaximumLength(40);
        RuleFor(x => x.Uit).MaximumLength(20);
        RuleFor(x => x.Eta).Must((x, eta) => eta is null || x.Etd is null || eta >= x.Etd).WithMessage("Sosirea estimată e după plecare.");
        RuleFor(x => x.Status).IsInEnum();
    }
}

internal sealed class SaveImportShipmentHandler(ILandedCostStore store, ICurrentContext context) : ICommandHandler<SaveImportShipment, long>
{
    public Task<long> Handle(SaveImportShipment request, CancellationToken cancellationToken) =>
        store.SaveShipmentAsync(context.CompanyId, request with
        {
            Incoterm = request.Incoterm?.Trim().ToUpperInvariant(), TransportModeCode = request.TransportModeCode?.Trim(), Number = request.Number?.Trim(),
        }, context.UserId, cancellationToken);
}

internal sealed class GetImportShipmentHandler(ILandedCostStore store, ICurrentContext context) : IQueryHandler<GetImportShipment, ImportShipmentDto>
{
    public async Task<ImportShipmentDto> Handle(GetImportShipment request, CancellationToken cancellationToken) =>
        await store.GetShipmentAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Dosarul de import nu există.");
}

internal sealed class ListImportShipmentsHandler(ILandedCostStore store, ICurrentContext context) : IQueryHandler<ListImportShipments, IReadOnlyList<ImportShipmentDto>>
{
    public Task<IReadOnlyList<ImportShipmentDto>> Handle(ListImportShipments request, CancellationToken cancellationToken) =>
        store.ListShipmentsAsync(context.CompanyId, request.OpenOnly, request.All, cancellationToken);
}
