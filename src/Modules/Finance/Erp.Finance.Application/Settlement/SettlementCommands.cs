using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Application.Treasury;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Declarations;
using Erp.Finance.Domain.Settlement;
using FluentValidation;

namespace Erp.Finance.Application.Settlement;

/// <summary>
/// Factura primita prin eveniment devine partida deschisa (F3 4.1), idempotent pe document; apoi storno pe factura stornata si platile
/// nealocate pe factura (FIFO). Apelata de consumatorii FacturaEmisa si FacturaFurnizorValidata, in tranzactia lor. Factura cu total 0 nu are
/// partida: RegisterAsync intoarce 0.
/// </summary>
public sealed class InvoiceOpenItems(ISettlementStore store, SettlementService settlement, IPenaltyStore penalties, PaymentBlocks blocks, IPostingStore posting,
    ICurrentContext context)
{
    public async Task<long> RegisterAsync(FacturaEmisa evt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var penalty = evt.IsReversal ? null : evt.PenaltyCalculationId;
        var id = await RegisterAsync(CompanyOf(evt), PartnerRole.Customer, "Sales", FacturaEmisa.DocumentType, evt.InvoiceId, evt.PartnerId, evt.Number,
            evt.DocumentDate, evt.AccountingDate, evt.CurrencyCode, evt.ExchangeRate, evt.TotalAmount, evt.TotalAmountRon, evt.VatAmount, evt.VatAmountRon,
            evt.IsVatOnCollection, evt.IsReversal, evt.ReversedInvoiceId, evt.IsAdvanceInvoice, evt.DueDates, evt.CostCenterId, evt.ProjectId, evt.EInvoiceStatus,
            evt.EInvoiceIndexNo, evt.IndexCurrencyCode, evt.IndexedAmount, ct, penalty is not null, vatDetails: evt.Accounting is null ? null : PostingAdapters.SalesInvoice(evt))
            .ConfigureAwait(false);
        if (penalty is { } calculation)
        {
            // Factura de penalitati (F3 4.7 pasul 3): calculul trece in Facturat cand toti partenerii lui au factura.
            await penalties.InvoicedAsync(CompanyOf(evt), calculation, evt.PartnerId, evt.CurrencyCode, id, context.UserId, ct).ConfigureAwait(false);
        }

        return id;
    }

    public Task<long> RegisterAsync(FacturaFurnizorValidata evt, CancellationToken ct) =>
        RegisterAsync(CompanyOf(evt), PartnerRole.Supplier, "Purchasing", FacturaFurnizorValidata.DocumentType, evt.InvoiceId, evt.PartnerId, evt.Number,
            evt.DocumentDate, evt.AccountingDate, evt.CurrencyCode, evt.ExchangeRate, evt.TotalAmount, evt.TotalAmountRon, evt.VatAmount, evt.VatAmountRon,
            evt.IsVatOnCollection, evt.IsReversal, evt.ReversedInvoiceId, evt.IsAdvanceInvoice, evt.DueDates, evt.CostCenterId, evt.ProjectId, evt.EInvoiceStatus,
            evt.EInvoiceIndexNo, evt.IndexCurrencyCode, evt.IndexedAmount, ct, vatOnCollectionRon: evt.VatOnCollectionAmountRon, supplierDocNo: evt.SupplierDocNo,
            vatDetails: evt.VatLines is null ? null : PostingAdapters.SupplierInvoice(evt));

    // Firma din anvelopa evenimentului; procesatorul outbox-ului o pune si in context (cand publicatorul nu a completat-o in eveniment).
    private int CompanyOf(IntegrationEvent evt) => evt.CompanyId != 0 ? evt.CompanyId : context.CompanyId;

    private async Task<long> RegisterAsync(int companyId, PartnerRole role, string module, string documentType, long invoiceId, int partnerId, string number,
        DateOnly documentDate, DateOnly accountingDate, string currencyCode, decimal exchangeRate, decimal total, decimal totalRon, decimal vat, decimal vatRon,
        bool vatOnCollection, bool isReversal, long? reversedInvoiceId, bool isAdvance, IReadOnlyList<InvoiceDueDate> dueDates, int? costCenterId, int? projectId,
        EInvoiceStatus eInvoiceStatus, string? eInvoiceIndexNo, string? indexCurrencyCode, decimal? indexedAmount, CancellationToken ct, bool isPenalty = false,
        decimal? vatOnCollectionRon = null, string? supplierDocNo = null, PostingRequest? vatDetails = null)
    {
        if (total == 0m)
        {
            // Factura cu total 0 (avansul regularizat integral, R208) nu are ce deconta, deci nu are partida; nota contabila si jurnalul de TVA le
            // scrie consumatorul contabil. Cu TVA la incasare, TVA-ul ei e exigibil la data facturii (PostingService, R207): nu exista incasare care sa-l faca.
            // Factura de penalitati isi inchide calculul prin partida ei (F3 4.7): fara partida, calculul ar ramane nefacturat in tacere.
            if (isPenalty)
            {
                throw new ErpException(ErpErrorKind.Validation, "FIN_INVALID_REFERENCE", $"Factura de penalități {number} are totalul 0.");
            }

            return 0;
        }

        var isCustomer = role == PartnerRole.Customer;
        var sign = SettlementRules.InvoiceSign(isCustomer);
        SourceOpenItem? original = null;
        if (isReversal && reversedInvoiceId is { } reversed)
        {
            original = await store.FindBySourceAsync(documentType, reversed, role, ct).ConfigureAwait(false);
        }

        // TVA la incasare pe cote (R207): nota unei facturi fara randuri pe cote ramane, ca ea, la calculul proportional.
        var byRate = vatOnCollection && vatDetails is not null && original is not { IsProportional: true };
        var vatRates = byRate ? await VatRatesAsync(companyId, role, vatDetails!, ct).ConfigureAwait(false) : [];
        var onCollectionRon = byRate ? vatRates.Sum(r => r.Amounts.OnCollection) : vatOnCollectionRon;
        var schedules = dueDates.Count > 1 ? dueDates.Select(d => d with { Amount = sign * d.Amount }).ToArray() : [];
        var due = dueDates.Count == 0 ? documentDate : dueDates.Min(d => d.DueDate);
        var created = await store.CreateItemAsync(new OpenItemRecord(companyId, partnerId, role, SettlementRules.InvoiceKind(isReversal, isAdvance, isPenalty), module,
            documentType, invoiceId, "", number, documentDate, accountingDate, due, currencyCode, exchangeRate, sign * total, sign * totalRon, sign * vat,
            sign * vatRon, vatOnCollection, SettlementRules.InvoiceGlAccount(isCustomer), eInvoiceStatus, eInvoiceIndexNo, costCenterId, projectId, original?.Id,
            schedules) { VatOnCollectionAmountRon = sign * onCollectionRon, SupplierDocNo = supplierDocNo, VatRates = vatRates }, context.UserId, ct).ConfigureAwait(false);
        var isIndexed = currencyCode == "RON" && !string.IsNullOrWhiteSpace(indexCurrencyCode) && indexedAmount is > 0;
        if (created.Created && isIndexed)
        {
            await store.SetIndexAsync(companyId, created.Id, indexCurrencyCode!.Trim().ToUpperInvariant(), indexedAmount!.Value, ct).ConfigureAwait(false);
        }

        if (created.Created)
        {
            var blocked = created.IsPartnerPaymentBlocked || (!isCustomer && await blocks.ReasonAsync(partnerId, ct).ConfigureAwait(false) is not null);
            await settlement.AllocateNewInvoiceAsync(companyId, partnerId, role, created.Id, sign * total, currencyCode, original?.Id, created.Mode,
                blocked, ct, isIndexed, vatRates.Count > 0).ConfigureAwait(false);
        }

        return created.Id;
    }

    /// <summary>Randurile amanate la incasare ale facturii, aceleasi pe care contarea le scrie in registrul de TVA (C4 3.1), adunate pe cheie.</summary>
    private async Task<IReadOnlyList<VatRateAmounts>> VatRatesAsync(int companyId, PartnerRole role, PostingRequest request, CancellationToken ct)
    {
        var p = request.Payload;
        var data = await posting.LoadContextAsync(companyId, p.AccountingDate, p.PartnerId is { } partner ? [partner] : [], [], [], ct).ConfigureAwait(false);
        return [.. InvoiceVatRows.Build(role == PartnerRole.Customer ? VatRegister.Sales : VatRegister.Purchases, request, data)
            .Where(r => r.IsVatOnCollection == true)
            .GroupBy(r => new VatRateKey(r.OperationTypeCode, r.VatRateCode, r.VatRatePercent))
            .Select(g => new VatRateAmounts(g.Key, new VatAmounts(g.Sum(r => r.BaseRon), g.Sum(r => r.VatRon), g.Sum(r => r.DeductibleVatRon ?? r.VatRon))))];
    }
}

// ---------- Solduri si partide (F3 6; ecranele f3-01..f3-03) ----------

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
[PartnerScoped]
public sealed record GetPartnerBalance(int PartnerId, PartnerRole? Role = null, DateOnly? AsOf = null) : IQuery<IReadOnlyList<PartnerBalanceDto>>;

internal sealed class GetPartnerBalanceHandler(ISettlementStore store, ICurrentContext context, TimeProvider time, PartnerBalanceScope scope)
    : IQueryHandler<GetPartnerBalance, IReadOnlyList<PartnerBalanceDto>>
{
    public async Task<IReadOnlyList<PartnerBalanceDto>> Handle(GetPartnerBalance request, CancellationToken cancellationToken) =>
        await store.BalanceAsync(context.CompanyId, request.PartnerId, await scope.RoleAsync(request.PartnerId, request.Role, cancellationToken).ConfigureAwait(false),
            request.AsOf ?? BusinessDay.Today(time), cancellationToken).ConfigureAwait(false);
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
[PartnerScoped]
public sealed record GetOpenItems(int PartnerId, PartnerRole? Role = null, bool OnlyOpen = true, DateOnly? From = null, DateOnly? To = null)
    : IQuery<IReadOnlyList<OpenItemListDto>>;

internal sealed class GetOpenItemsHandler(ISettlementStore store, ICurrentContext context, PartnerBalanceScope scope) : IQueryHandler<GetOpenItems, IReadOnlyList<OpenItemListDto>>
{
    public async Task<IReadOnlyList<OpenItemListDto>> Handle(GetOpenItems request, CancellationToken cancellationToken) =>
        await store.ListOpenAsync(context.CompanyId, request.PartnerId, await scope.RoleAsync(request.PartnerId, request.Role, cancellationToken).ConfigureAwait(false),
            cancellationToken, request.OnlyOpen, request.From, request.To).ConfigureAwait(false);
}

/// <summary>Soldurile partenerilor la o data, cu restantele, vechimea si totalurile firmei (F3 10, macheta f3-01).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
[PartnerScoped]
public sealed record GetPartnerBalances(DateOnly? AsOf = null, PartnerRole? Role = null, string? Search = null, bool OnlyOverdue = false,
    bool OnlyUnallocated = false, bool BothRoles = false) : IQuery<PartnerBalanceListDto>;

internal sealed class GetPartnerBalancesHandler(ISettlementStore store, ICurrentContext context, TimeProvider time, PartnerBalanceScope scope)
    : IQueryHandler<GetPartnerBalances, PartnerBalanceListDto>
{
    public async Task<PartnerBalanceListDto> Handle(GetPartnerBalances request, CancellationToken cancellationToken)
    {
        // Utilizatorul restrictionat (agentul de vanzari, F3 8): doar clientii lui, pe rolul de client, iar totalurile tot pe ei.
        var visible = await scope.RestrictionAsync(cancellationToken).ConfigureAwait(false);
        return await store.ListBalancesAsync(context.CompanyId, new PartnerBalanceFilter(request.AsOf ?? BusinessDay.Today(time),
            visible is null ? request.Role : PartnerRole.Customer, string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(), request.OnlyOverdue,
            request.OnlyUnallocated, visible is null && request.BothRoles) { PartnerIds = visible }, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Scadentarul pe zile, cu restantele (F3 10, macheta f3-04); implicit urmatoarele 14 zile, cel mult 92.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
public sealed record GetDueSchedule(DateOnly? From = null, DateOnly? To = null) : IQuery<DueScheduleDto>;

internal sealed class GetDueScheduleHandler(ISettlementStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetDueSchedule, DueScheduleDto>
{
    public async Task<DueScheduleDto> Handle(GetDueSchedule request, CancellationToken cancellationToken)
    {
        var from = request.From ?? BusinessDay.Today(time);
        var to = request.To ?? from.AddDays(13);
        if (to < from || to.DayNumber - from.DayNumber > 92)
        {
            throw SettlementErrors.Invalid("to", "Intervalul scadențarului are cel mult 92 de zile.");
        }

        return new DueScheduleDto(from, to, await store.DueScheduleAsync(context.CompanyId, from, to, cancellationToken).ConfigureAwait(false));
    }
}

/// <summary>Coloanele exportului scadentarului (f3-04): o partida scadenta pe rand, incasari si plati, cu restantele.</summary>
internal static class DueScheduleSheet
{
    public const string SheetName = "Scadențar";

    public static readonly IReadOnlyList<SpreadsheetColumn> Columns =
    [
        new("due", "Scadență", true, "16.11.2026"), new("role", "Tip", true, "Plată"), new("partner", "Partener", true, "Furnizor SRL"),
        new("document", "Document", true, "FF-1001"), new("documentDate", "Data documentului", true, "01.11.2026"), new("currency", "Monedă", true, "RON"),
        new("open", "Rest de plată", true, "1190.00"), new("openRon", "Rest în lei", true, "1190.00"), new("notes", "Observații", false, "litigiu"),
    ];
}

/// <summary>
/// Exportul in Excel al scadentarului (F3 10; macheta f3-04): partidele scadente din interval, incasari si plati, plus restantele (cele dinaintea
/// primei zile). Intervalul are cel mult 92 de zile, ca scadentarul.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
public sealed record ExportDueSchedule(DateOnly? From = null, DateOnly? To = null) : IQuery<DownloadedFile>;

internal sealed class ExportDueScheduleHandler(ISettlementStore store, PaymentBlocks blocks, ISpreadsheetFiles files, ICurrentContext context, TimeProvider time)
    : IQueryHandler<ExportDueSchedule, DownloadedFile>
{
    public async Task<DownloadedFile> Handle(ExportDueSchedule request, CancellationToken cancellationToken)
    {
        var from = request.From ?? BusinessDay.Today(time);
        var to = request.To ?? from.AddDays(13);
        if (to < from || to.DayNumber - from.DayNumber > 92)
        {
            throw SettlementErrors.Invalid("to", "Intervalul scadențarului are cel mult 92 de zile.");
        }

        var days = await store.DueScheduleAsync(context.CompanyId, from, to, cancellationToken).ConfigureAwait(false);
        var rows = new List<IReadOnlyList<string?>>();
        foreach (var day in days)
        {
            foreach (var role in new[] { PartnerRole.Customer, PartnerRole.Supplier })
            {
                if ((role == PartnerRole.Customer ? day.ReceivableCount : day.PayableCount) == 0)
                {
                    continue;
                }

                var items = await blocks.MarkAsync(role, await store.DueItemsAsync(context.CompanyId, role, day.Day ?? from, day.Day is null ? from : null,
                    cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                rows.AddRange(items.Select(i => (IReadOnlyList<string?>)
                [
                    i.DueDate.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), role == PartnerRole.Customer ? "Încasare" : "Plată", i.PartnerName,
                    i.DocumentNo, i.DocumentDate.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), i.CurrencyCode, i.OpenAmount, i.OpenRon,
                    string.Join(", ", new[] { i.IsDisputed ? "litigiu" : null, i.IsBlockedForPayment ? "blocată la plată" : null, i.PartnerBlocked ? "partener blocat" : null,
                        i.AnafInactive ? "inactiv ANAF" : null }.Where(n => n is not null)),
                ]));
            }
        }

        return new DownloadedFile($"Scadențar {from:yyyy-MM-dd} - {to:yyyy-MM-dd}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            files.Write(DueScheduleSheet.SheetName, DueScheduleSheet.Columns, rows, []));
    }
}

/// <summary>Partidele scadente intr-o zi sau restante (Overdue, inainte de Day), pe rol (detaliul zilei din f3-04).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
public sealed record GetDueItems(PartnerRole Role, DateOnly Day, bool Overdue = false) : IQuery<IReadOnlyList<DueItemDto>>;

internal sealed class GetDueItemsHandler(ISettlementStore store, PaymentBlocks blocks, ICurrentContext context) : IQueryHandler<GetDueItems, IReadOnlyList<DueItemDto>>
{
    public async Task<IReadOnlyList<DueItemDto>> Handle(GetDueItems request, CancellationToken cancellationToken) =>
        await blocks.MarkAsync(request.Role, await store.DueItemsAsync(context.CompanyId, request.Role, request.Overdue ? null : request.Day,
            request.Overdue ? request.Day : null, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
}

/// <summary>Alocarile unui partener, cele mai noi intai (F3 3.3; tab-ul Alocari din f3-02).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
[PartnerScoped]
public sealed record GetPartnerAllocations(int PartnerId, PartnerRole? Role = null) : IQuery<IReadOnlyList<PartnerAllocationDto>>;

internal sealed class GetPartnerAllocationsHandler(ISettlementStore store, ICurrentContext context, PartnerBalanceScope scope)
    : IQueryHandler<GetPartnerAllocations, IReadOnlyList<PartnerAllocationDto>>
{
    public async Task<IReadOnlyList<PartnerAllocationDto>> Handle(GetPartnerAllocations request, CancellationToken cancellationToken) =>
        await store.ListAllocationsAsync(context.CompanyId, request.PartnerId, await scope.RoleAsync(request.PartnerId, request.Role, cancellationToken)
            .ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
}

// ---------- Alocarea manuala si desfacerea (F3 3.3, 4.3) ----------

/// <summary>O pereche de alocat; intre monede diferite Amount e in moneda platii, iar CrossRate optional e cursul ales de operator (F4 3.3).</summary>
public sealed record AllocationPairInput(long DebitOpenItemId, long CreditOpenItemId, string Amount, string? CrossRate = null);

public sealed record AllocationsCreatedDto(IReadOnlyList<long> AllocationIds, IReadOnlyList<long> ClosedOpenItemIds);

/// <summary>Alocarea manuala (F3 4.3): perechi debit / credit ale aceluiasi partener si rol; litigiul si factura neprimita in SPV cer confirmare.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AllocationManage)]
[Audited("Fin.Allocation.Create")]
public sealed record AllocateManually(int PartnerId, PartnerRole Role, IReadOnlyList<AllocationPairInput> Pairs, bool ConfirmWarnings = false)
    : ICommand<AllocationsCreatedDto>;

internal sealed class AllocateManuallyValidator : AbstractValidator<AllocateManually>
{
    public AllocateManuallyValidator()
    {
        RuleFor(x => x.Role).IsInEnum();
        RuleFor(x => x.Pairs).NotEmpty().WithMessage("Alegeți cel puțin o pereche de partide.").Must(p => p.Count <= 500).WithMessage("Cel mult 500 de perechi.");
        RuleForEach(x => x.Pairs).ChildRules(p =>
        {
            p.RuleFor(x => x.Amount).Must(a => Money.TryParse(a, out var v) && v > 0).WithMessage("Suma alocată trebuie să fie pozitivă.");
            p.RuleFor(x => x).Must(x => x.DebitOpenItemId != x.CreditOpenItemId).WithMessage("O partidă nu se alocă pe ea însăși.");
            p.RuleFor(x => x.CrossRate).Must(r => CrossRateText.Parse(r) is > 0).When(x => x.CrossRate is not null)
                .WithMessage("Cursul încrucișat este un număr pozitiv, cu cel mult 6 zecimale.");
        });
    }
}

internal sealed class AllocateManuallyHandler(SettlementService settlement, ICurrentContext context, IPeriodLock periods, TimeProvider time, IAuditScope audit)
    : ICommandHandler<AllocateManually, AllocationsCreatedDto>
{
    public async Task<AllocationsCreatedDto> Handle(AllocateManually request, CancellationToken cancellationToken)
    {
        await CashAccess.EnsureOpenPeriodAsync(periods, context.CompanyId, BusinessDay.Today(time), cancellationToken).ConfigureAwait(false);
        if (request.Pairs.Any(p => p.CrossRate is not null) && !context.HasPermission(FinancePermissions.FxManualCrossRate))
        {
            throw new ErpException(ErpErrorKind.Forbidden, "FIN_FX_MANUAL_RATE_FORBIDDEN", "Nu aveți dreptul să alegeți cursul încrucișat.");
        }

        var pairs = request.Pairs.Select(p => new AllocationRequest(p.DebitOpenItemId, p.CreditOpenItemId, Money.ParseOptional(p.Amount) ?? 0, null,
            AllocationSource.Manual) { CrossRate = CrossRateText.Parse(p.CrossRate) }).ToList();
        var outcome = await settlement.AllocateManuallyAsync(context.CompanyId, request.PartnerId, request.Role, pairs, request.ConfirmWarnings, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Fin.Allocation", null, new
        {
            request.PartnerId, request.Role, Allocations = outcome.Allocations.Select(a => a.AllocationId), ConfirmedInvoices = outcome.ConfirmedWarnings,
        });
        return new AllocationsCreatedDto(outcome.Allocations.Select(a => a.AllocationId).ToList(), outcome.ChangedItems.Select(i => i.Id).ToList());
    }
}

/// <summary>Desfacerea unei alocari (F3 3.3): refuzata intr-o perioada inchisa si pentru alocarile din documentele F3 (se storneaza documentul).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.AllocationUndo)]
[Audited("Fin.Allocation.Undo")]
public sealed record UndoAllocation(long AllocationId, string Reason) : ICommand<bool>;

internal sealed class UndoAllocationValidator : AbstractValidator<UndoAllocation>
{
    public UndoAllocationValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Motivul desfacerii este obligatoriu.").MaximumLength(500);
}

internal sealed class UndoAllocationHandler(ISettlementStore store, SettlementService settlement, ICurrentContext context, IPeriodLock periods, TimeProvider time,
    IAuditScope audit) : ICommandHandler<UndoAllocation, bool>
{
    public async Task<bool> Handle(UndoAllocation request, CancellationToken cancellationToken)
    {
        var date = await store.AllocationDateAsync(context.CompanyId, request.AllocationId, cancellationToken).ConfigureAwait(false)
            ?? throw ErpException.Conflict("FIN_ALLOCATION_UNDO_NOT_ALLOWED", "Alocarea nu există.");
        await CashAccess.EnsureOpenPeriodAsync(periods, context.CompanyId, date, cancellationToken).ConfigureAwait(false);
        await settlement.UndoAsync(context.CompanyId, [request.AllocationId], request.Reason.Trim(), false, BusinessDay.Today(time), cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.Allocation", request.AllocationId, new { Reason = request.Reason.Trim() });
        return true;
    }
}

// ---------- Litigiu, blocare la plata, profil (F3 2 regula 7, 3.1, 3.2) ----------

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.OpenItemSetDispute)]
[Audited("Fin.OpenItem.SetDispute")]
public sealed record SetOpenItemDispute(long OpenItemId, bool IsDisputed, string? Note, byte[] RowVersion) : ICommand<byte[]>;

internal sealed class SetOpenItemDisputeValidator : AbstractValidator<SetOpenItemDispute>
{
    public SetOpenItemDisputeValidator()
    {
        RuleFor(x => x.Note).NotEmpty().When(x => x.IsDisputed).WithMessage("Descrieți litigiul.").MaximumLength(500);
        RuleFor(x => x.RowVersion).NotNull().WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SetOpenItemDisputeHandler(ISettlementStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SetOpenItemDispute, byte[]>
{
    public async Task<byte[]> Handle(SetOpenItemDispute request, CancellationToken cancellationToken)
    {
        var version = await store.SetFlagsAsync(context.CompanyId, request.OpenItemId, request.IsDisputed, request.Note?.Trim(), null, request.RowVersion,
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.OpenItem", request.OpenItemId, new { request.IsDisputed });
        return version;
    }
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.OpenItemBlockPayment)]
[Audited("Fin.OpenItem.BlockPayment")]
public sealed record SetOpenItemPaymentBlock(long OpenItemId, bool IsBlocked, byte[] RowVersion) : ICommand<byte[]>;

internal sealed class SetOpenItemPaymentBlockHandler(ISettlementStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetOpenItemPaymentBlock, byte[]>
{
    public async Task<byte[]> Handle(SetOpenItemPaymentBlock request, CancellationToken cancellationToken)
    {
        var version = await store.SetFlagsAsync(context.CompanyId, request.OpenItemId, null, null, request.IsBlocked, request.RowVersion, context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Fin.OpenItem", request.OpenItemId, new { request.IsBlocked });
        return version;
    }
}

[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
[PartnerScoped]
public sealed record GetPartnerFinanceProfile(int PartnerId, PartnerRole Role) : IQuery<PartnerFinanceProfileDto>;

internal sealed class GetPartnerFinanceProfileHandler(ISettlementStore store, ICurrentContext context, PartnerBalanceScope scope)
    : IQueryHandler<GetPartnerFinanceProfile, PartnerFinanceProfileDto>
{
    public async Task<PartnerFinanceProfileDto> Handle(GetPartnerFinanceProfile request, CancellationToken cancellationToken)
    {
        await scope.RoleAsync(request.PartnerId, request.Role, cancellationToken).ConfigureAwait(false);
        return await store.GetProfileAsync(context.CompanyId, request.PartnerId, request.Role, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Profilul financiar (F3 3.2): modul de alocare, penalitatile din contract, blocarea furnizorului la plata (cere Fin.OpenItem.BlockPayment).</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerProfileManage)]
[Audited("Fin.PartnerProfile.Save")]
public sealed record SavePartnerFinanceProfile(int PartnerId, PartnerRole Role, AutoAllocationMode AutoAllocationMode, string PenaltyRatePerDay, int PenaltyGraceDays,
    bool PenaltyCapAtPrincipal, bool ApplyFixedRecoveryCost, bool IsPaymentBlocked, string? BlockReason, string? BalanceConfirmationEmail, byte[]? RowVersion)
    : ICommand<byte[]>;

internal sealed class SavePartnerFinanceProfileValidator : AbstractValidator<SavePartnerFinanceProfile>
{
    public SavePartnerFinanceProfileValidator()
    {
        RuleFor(x => x.Role).IsInEnum();
        RuleFor(x => x.AutoAllocationMode).IsInEnum();
        RuleFor(x => x.PenaltyRatePerDay).Must(r => decimal.TryParse(r, System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 10).WithMessage("Rata pe zi este un procent între 0 și 10.");
        RuleFor(x => x.PenaltyGraceDays).InclusiveBetween(0, 365);
        RuleFor(x => x.BlockReason).NotEmpty().When(x => x.IsPaymentBlocked).WithMessage("Motivul blocării este obligatoriu.").MaximumLength(500);
        RuleFor(x => x.BalanceConfirmationEmail).Must(EmailAddresses.IsValid).When(x => !string.IsNullOrWhiteSpace(x.BalanceConfirmationEmail))
            .WithMessage("Adresa de email nu este validă.").MaximumLength(200);
    }
}

internal sealed class SavePartnerFinanceProfileHandler(ISettlementStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SavePartnerFinanceProfile, byte[]>
{
    public async Task<byte[]> Handle(SavePartnerFinanceProfile request, CancellationToken cancellationToken)
    {
        var current = await store.GetProfileAsync(context.CompanyId, request.PartnerId, request.Role, cancellationToken).ConfigureAwait(false);
        if (current.IsPaymentBlocked != request.IsPaymentBlocked && !context.HasPermission(FinancePermissions.OpenItemBlockPayment))
        {
            throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Blocarea la plată cere permisiunea Fin.OpenItem.BlockPayment.");
        }

        var version = await store.SaveProfileAsync(context.CompanyId, new PartnerFinanceProfileRecord(request.PartnerId, request.Role, request.AutoAllocationMode,
            decimal.Parse(request.PenaltyRatePerDay, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture),
            request.PenaltyGraceDays, request.PenaltyCapAtPrincipal, request.ApplyFixedRecoveryCost, request.IsPaymentBlocked, request.BlockReason?.Trim(),
            string.IsNullOrWhiteSpace(request.BalanceConfirmationEmail) ? null : request.BalanceConfirmationEmail.Trim(), request.RowVersion), context.UserId,
            cancellationToken).ConfigureAwait(false);
        // Profilul unui partener unit e al celui efectiv (N5.6): auditul se scrie pe partenerul al carui profil s-a schimbat.
        audit.Describe("Fin.PartnerProfile", current.PartnerId, new { request.Role, request.AutoAllocationMode, request.IsPaymentBlocked });
        return version;
    }
}

// ---------- Ajustarea diferentelor mici (F3 3.6, 4.8) ----------

public sealed record WriteOffInput(long OpenItemId, string? Amount);

/// <summary>
/// Ajusteaza diferentele mici ramase pe partide (F3 3.6, 4.8): pentru fiecare, un document de ajustare cu partida lui de tip 9 si alocarea
/// (Source = 6), cu TVA-ul la incasare si evenimentele; suma implicita e tot restul. Peste pragul Fin.WriteOff.MaxAmountRon cere
/// Fin.WriteOff.AboveThreshold (FIN_WRITEOFF_ABOVE_THRESHOLD); perioada datei trebuie sa fie deschisa.
/// </summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.WriteOffCreate)]
[Audited("Fin.WriteOff.Create")]
public sealed record CreateWriteOffs(IReadOnlyList<WriteOffInput> Items, WriteOffReason Reason, string? Note = null, DateOnly? DocumentDate = null)
    : ICommand<IReadOnlyList<int>>;

internal sealed class CreateWriteOffsValidator : AbstractValidator<CreateWriteOffs>
{
    public CreateWriteOffsValidator()
    {
        RuleFor(x => x.Items).NotEmpty().WithMessage("Alegeți cel puțin o partidă.")
            .Must(i => i.Count <= 500 && i.Select(x => x.OpenItemId).Distinct().Count() == i.Count).WithMessage("Cel mult 500 de partide, fiecare o singură dată.");
        RuleForEach(x => x.Items).ChildRules(i =>
            i.RuleFor(x => x.Amount).Must(a => a is null || Money.TryParse(a, out var v) && v > 0).WithMessage("Suma ajustată trebuie să fie pozitivă."));
        RuleFor(x => x.Reason).IsInEnum();
        RuleFor(x => x.Note).MaximumLength(500);
    }
}

internal sealed class CreateWriteOffsHandler(ISettlementStore store, SettlementService settlement, Bank.IFinanceSettings settings, ICurrentContext context,
    IPeriodLock periods, TimeProvider time, IAuditScope audit) : ICommandHandler<CreateWriteOffs, IReadOnlyList<int>>
{
    public async Task<IReadOnlyList<int>> Handle(CreateWriteOffs request, CancellationToken cancellationToken)
    {
        var date = request.DocumentDate ?? BusinessDay.Today(time);
        await CashAccess.EnsureOpenPeriodAsync(periods, context.CompanyId, date, cancellationToken).ConfigureAwait(false);
        var threshold = await settings.WriteOffMaxAmountRonAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var above = context.HasPermission(FinancePermissions.WriteOffAboveThreshold);
        var created = new List<int>();
        foreach (var item in request.Items)
        {
            var w = await store.CreateWriteOffAsync(context.CompanyId, item.OpenItemId, Money.ParseOptional(item.Amount), request.Reason,
                string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(), date, threshold, above, context.UserId, cancellationToken).ConfigureAwait(false);
            var pair = w.ItemIsDebit
                ? new AllocationRequest(item.OpenItemId, w.WriteOffOpenItemId, w.Amount, date, AllocationSource.WriteOff) { WriteOffId = w.WriteOffId }
                : new AllocationRequest(w.WriteOffOpenItemId, item.OpenItemId, w.Amount, date, AllocationSource.WriteOff) { WriteOffId = w.WriteOffId };
            await settlement.AllocateAsync(context.CompanyId, [pair], cancellationToken).ConfigureAwait(false);
            created.Add(w.WriteOffId);
        }

        audit.Describe("Fin.WriteOff", null, new { request.Reason, WriteOffs = created, Items = request.Items.Select(i => i.OpenItemId) });
        return created;
    }
}

/// <summary>Pragul ajustarii diferentelor mici, in lei (Fin.WriteOff.MaxAmountRon, implicit 5), pentru ecranul Alocare.</summary>
[Module(FinanceModule.Code)]
[RequiresPermission(FinancePermissions.PartnerBalanceView)]
public sealed record GetWriteOffThreshold : IQuery<string>;

internal sealed class GetWriteOffThresholdHandler(Bank.IFinanceSettings settings, ICurrentContext context) : IQueryHandler<GetWriteOffThreshold, string>
{
    public async Task<string> Handle(GetWriteOffThreshold request, CancellationToken cancellationToken) =>
        Money.Format(await settings.WriteOffMaxAmountRonAsync(context.CompanyId, cancellationToken).ConfigureAwait(false));
}

/// <summary>Cursul incrucisat tastat: pozitiv, cu punct sau virgula zecimala, cel mult 6 zecimale (SQL-07).</summary>
internal static class CrossRateText
{
    public static decimal? Parse(string? value) =>
        decimal.TryParse(value?.Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture,
            out var rate) && rate > 0 && DecimalScale.Fits(rate, 6) ? rate : null;
}
