using Erp.Core.Contracts;
using Erp.Inventory.Application.Lots;
using Erp.Inventory.Application.Movements;
using Erp.Inventory.Contracts;
using Erp.Inventory.Domain;
using FluentValidation;

namespace Erp.Inventory.Application.Counting;

public sealed record CountFinalized(long Id, string Number, byte[] RowVersion, string? DifferenceNumber, string? LotChangeNumber, DateOnly AccountingDate,
    string? Warning);

/// <summary>Antetul finalizarii: gestiunea (tipul ei), depozitul, data de referinta, tipul inventarului si predarea.</summary>
public sealed record FinalizeHeader(long Id, string Number, int WarehouseId, byte WarehouseKind, int? DepotId, DateOnly ReferenceDate, InventoryCountType CountType,
    int? HandoverId);

/// <summary>O diferenta de inregistrat, cu partile ei stabilite.</summary>
public sealed record FinalizeLine(long Id, int ItemVariantId, int? LotId, string? NewLotCode, DateOnly? NewExpiryDate, int? SerialId, decimal DiffQty,
    decimal UnitCost, decimal CompensatedQty, decimal LotCorrectionQty, decimal ShrinkageQty, decimal ChargeableQty, decimal NonChargeableQty);

/// <summary>O corectie de lot (linia documentului SL).</summary>
public sealed record FinalizeLotCorrection(int Id, int ItemVariantId, int FromLotId, int? ToLotId, string? NewLotCode, DateOnly? NewExpiryDate, decimal Qty);

public sealed record FinalizePlan(FinalizeHeader Header, IReadOnlyList<FinalizeLine> Lines, IReadOnlyList<FinalizeLotCorrection> LotCorrections,
    IReadOnlyDictionary<string, int> Reasons);

public sealed record FinalizeResult(long Id, string Number, byte[] RowVersion, IReadOnlyList<DepreciationProposalLine> Depreciation);

/// <summary>Accesul la date al finalizarii (inv.usp_InventoryCount_FinalizeBegin, _FinalizeEnd, _SetFile, inv.usp_InventoryDifference_SetDepreciation).</summary>
public interface IInventoryFinalizeStore
{
    Task<InventoryCountSaved> SetFileAsync(int companyId, long id, byte kind, int attachmentId, int userId, CancellationToken ct);

    Task<DifferenceSettled> SetDepreciationAsync(int companyId, long countId, long id, bool isProposal, decimal? pct, string? reason, int userId,
        CancellationToken ct);

    Task<FinalizePlan> BeginAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    Task LinkLotChangeAsync(int companyId, int lotChangeId, long countId, int userId, CancellationToken ct);

    Task<FinalizeResult> EndAsync(int companyId, long id, string? differenceNumber, DateOnly accountingDate, int? lotChangeId,
        IReadOnlyList<(long DifferenceId, long MovementId)> movements, int userId, CancellationToken ct);
}

/// <summary>Un document al inventarului, ca atasament: 1 decizia de inventariere, 2 procesul-verbal semnat (S6 3.9, 54663).</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountManage)]
[Audited("Inv.Count.AttachDocument")]
public sealed record AttachInventoryDocument(long Id, byte Kind, string FileName, string ContentType, string FileBase64) : ICommand<InventoryCountSaved>;

/// <summary>Propunerea de depreciere a unei linii (S6 3.8): procentul si motivul, sau renuntarea la ea.</summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountSettle)]
[Audited("Inv.Count.Depreciation")]
public sealed record SetDepreciationProposal(long InventoryCountId, long Id, bool IsProposal, string? Percent, string? Reason) : ICommand<DifferenceSettled>;

/// <summary>
/// Finalizarea (S6 3.9): documentul SL al corectiilor de lot, documentul DI cu miscarile COUNT_PLUS / COUNT_MINUS pe moduri, la data de referinta
/// (contabil in prima luna deschisa), evenimentele InventarFinalizat, ImputareInventar si PropunereDepreciere.
/// </summary>
[Module(InventoryModule.Code)]
[RequiresPermission(InventoryPermissions.CountFinalize)]
[Audited("Inv.Count.Finalize")]
public sealed record FinalizeInventoryCount(long Id, byte[] RowVersion) : ICommand<CountFinalized>;

internal sealed class AttachInventoryDocumentValidator : AbstractValidator<AttachInventoryDocument>
{
    public AttachInventoryDocumentValidator()
    {
        RuleFor(x => x.Kind).InclusiveBetween((byte)1, (byte)2).WithMessage("Documentul e decizia sau procesul-verbal semnat.");
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255).WithMessage("Numele fișierului este obligatoriu.");
        RuleFor(x => x.ContentType).NotEmpty().MaximumLength(100).WithMessage("Tipul fișierului este obligatoriu.");
        RuleFor(x => x.FileBase64).Must(b => !string.IsNullOrWhiteSpace(b) && Convert.TryFromBase64String(b, new byte[b.Length], out var n) && n > 0)
            .WithMessage("Fișierul lipsește sau nu e codat Base64.");
    }
}

internal sealed class SetDepreciationProposalValidator : AbstractValidator<SetDepreciationProposal>
{
    public SetDepreciationProposalValidator()
    {
        RuleFor(x => x.Percent).Must(p => Quantity.ParseOptional(p) is > 0 and <= 100).When(x => x.IsProposal)
            .WithMessage("Procentul propus e între 0 și 100.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(400).When(x => x.IsProposal).WithMessage("Motivul deprecierii este obligatoriu.");
    }
}

internal sealed class InventoryFinalizeHandler(IInventoryFinalizeStore store, IInventoryCountStore counts, IInventorySettlementStore settlements,
    ILotDocumentStore lotDocuments, StockLedger ledger, INumberSeriesService numbers, IAttachmentStore attachments, IOutbox outbox, IPeriodLock periods,
    ICurrentContext context, TimeProvider time, IAuditScope audit)
    : ICommandHandler<AttachInventoryDocument, InventoryCountSaved>, ICommandHandler<SetDepreciationProposal, DifferenceSettled>,
    ICommandHandler<FinalizeInventoryCount, CountFinalized>
{
    public const string DifferenceSeries = "Inventory.CountDifference";
    public const string MinutesEntity = "Inv.InventoryCount";

    private async Task<InventoryCountDto> EnsureAsync(long id, string permission, CancellationToken ct) =>
        await counts.GetAsync(context.CompanyId, id, ct).ConfigureAwait(false) is { } count
            && context.HasPermission(permission, new DimensionRef(DimensionTypes.Warehouse, count.WarehouseDimensionId))
            ? count
            : throw ErpException.NotFound("INV_COUNT_NOT_FOUND", "Inventarul nu există în firma curentă sau în gestiunile dumneavoastră.");

    public async Task<InventoryCountSaved> Handle(AttachInventoryDocument request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.Id, InventoryPermissions.CountManage, cancellationToken).ConfigureAwait(false);
        using var content = new MemoryStream(Convert.FromBase64String(request.FileBase64));
        var attachmentId = await attachments.SaveAsync(MinutesEntity, request.Id, request.FileName.Trim(), request.ContentType.Trim(), content, cancellationToken)
            .ConfigureAwait(false);
        var saved = await store.SetFileAsync(context.CompanyId, request.Id, request.Kind, attachmentId, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", request.Id, new { request.Kind, Attachment = attachmentId, request.FileName });
        return saved;
    }

    public async Task<DifferenceSettled> Handle(SetDepreciationProposal request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.InventoryCountId, InventoryPermissions.CountSettle, cancellationToken).ConfigureAwait(false);
        var saved = await store.SetDepreciationAsync(context.CompanyId, request.InventoryCountId, request.Id, request.IsProposal,
            request.IsProposal ? Quantity.ParseOptional(request.Percent) : null, request.IsProposal ? request.Reason?.Trim() : null, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Inv.InventoryDifference", request.Id, new { request.IsProposal, request.Percent, request.Reason });
        return saved;
    }

    public async Task<CountFinalized> Handle(FinalizeInventoryCount request, CancellationToken cancellationToken)
    {
        await EnsureAsync(request.Id, InventoryPermissions.CountFinalize, cancellationToken).ConfigureAwait(false);
        var plan = await store.BeginAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        var header = plan.Header;
        var (accountingDate, warning) = await AccountingDateAsync(header.ReferenceDate, cancellationToken).ConfigureAwait(false);

        string? lotChangeNumber = null, differenceNumber = null;
        int? lotChangeId = null;
        var links = new List<(long DifferenceId, long MovementId)>();
        // Custodia (S6 3.8): bunurile altora nu primesc miscari proprii; diferentele se comunica proprietarului prin procesul-verbal.
        if (header.WarehouseKind != 4)
        {
            if (plan.LotCorrections.Count > 0)
            {
                (lotChangeId, lotChangeNumber) = await PostLotChangeAsync(header, plan.LotCorrections, accountingDate, cancellationToken).ConfigureAwait(false);
            }

            var lines = Movements(header, plan).ToList();
            if (lines.Count > 0)
            {
                differenceNumber = (await numbers.NextAsync(context.CompanyId, DifferenceSeries, header.ReferenceDate, cancellationToken).ConfigureAwait(false))
                    .Formatted;
                var outcome = await ledger.PostWithOutcomeAsync(new StockPostingRequest(context.CompanyId, "inv", "DI", header.Id, differenceNumber,
                    header.ReferenceDate, accountingDate, null, false, lines), null, cancellationToken).ConfigureAwait(false);
                links.AddRange(outcome.Movements.Select(m => (m.SourceLineId / 10, m.MovementId)));
            }
        }

        var result = await store.EndAsync(context.CompanyId, header.Id, differenceNumber, accountingDate, lotChangeId, links, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        await PublishAsync(header, differenceNumber, lotChangeNumber, accountingDate, result, cancellationToken).ConfigureAwait(false);
        audit.Describe("Inv.InventoryCount", header.Id, new { differenceNumber, lotChangeNumber, accountingDate, Movements = links.Count });
        return new CountFinalized(result.Id, result.Number, result.RowVersion, differenceNumber, lotChangeNumber, accountingDate, warning);
    }

    /// <summary>Data contabila (S6 regula 8): data de referinta sau, daca luna ei e inchisa, prima zi a primei luni deschise, cu avertisment.</summary>
    private async Task<(DateOnly Date, string? Warning)> AccountingDateAsync(DateOnly reference, CancellationToken ct)
    {
        var date = reference;
        var today = BusinessDay.Today(time);
        while (await periods.IsClosedAsync(context.CompanyId, date, ct).ConfigureAwait(false))
        {
            date = new DateOnly(date.Year, date.Month, 1).AddMonths(1);
            if (date > today)
            {
                throw ErpException.Conflict("INV_COUNT_PERIOD_CLOSED", "Nu există o lună deschisă după data de referință a inventarului.");
            }
        }

        return (date, date == reference ? null : $"Luna datei de referință {reference:dd.MM.yyyy} este închisă; diferențele intră contabil pe {date:dd.MM.yyyy}.");
    }

    private async Task<(int Id, string Number)> PostLotChangeAsync(FinalizeHeader header, IReadOnlyList<FinalizeLotCorrection> corrections, DateOnly accountingDate,
        CancellationToken ct)
    {
        var saved = await lotDocuments.SaveLotChangeAsync(context.CompanyId, null, header.WarehouseId, header.DepotId, header.ReferenceDate,
            $"Corecții de lot din inventarul {header.Number}",
            corrections.Select(c => (c.ItemVariantId, c.FromLotId, c.ToLotId, c.NewLotCode, c.NewExpiryDate, c.Qty)).ToList(), null, context.UserId, ct)
            .ConfigureAwait(false);
        var document = await lotDocuments.GetLotChangeAsync(context.CompanyId, saved.Id, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Documentul SL al inventarului lipsește.");
        await lotDocuments.SetLotChangeStatusAsync(context.CompanyId, saved.Id, 2, null, saved.RowVersion, true, context.UserId, ct).ConfigureAwait(false);
        await store.LinkLotChangeAsync(context.CompanyId, saved.Id, header.Id, context.UserId, ct).ConfigureAwait(false);
        var number = await numbers.NextAsync(context.CompanyId, "Inventory.LotChange", header.ReferenceDate, ct).ConfigureAwait(false);
        var lines = document.Lines.SelectMany(l => new[]
        {
            new StockMovementRequest(l.LineId, 1, "LOT_CHANGE_OUT", header.DepotId, header.WarehouseId, l.ItemVariantId, -(Quantity.ParseOptional(l.QtyBase) ?? 0),
                null, l.FromLotId, null, null, null, null, null, null),
            new StockMovementRequest(l.LineId, 2, "LOT_CHANGE_IN", header.DepotId, header.WarehouseId, l.ItemVariantId, Quantity.ParseOptional(l.QtyBase) ?? 0,
                null, l.ToLotId, l.NewLotCode, l.NewExpiryDate, null, null, null, null) { ConfirmNewExpiry = true },
        }).ToList();
        await ledger.PostWithOutcomeAsync(new StockPostingRequest(context.CompanyId, "inv", "SL", saved.Id, number.Formatted, header.ReferenceDate, accountingDate,
            null, false, lines), null, ct).ConfigureAwait(false);
        await lotDocuments.SetLotChangeStatusAsync(context.CompanyId, saved.Id, 2, number.Formatted, saved.RowVersion, false, context.UserId, ct).ConfigureAwait(false);
        return (saved.Id, number.Formatted);
    }

    /// <summary>Miscarile documentului DI: pe fiecare diferenta, cate o linie pe mod (SourceLineId = diferenta × 10 + modul), fara corectiile de lot.</summary>
    private static IEnumerable<StockMovementRequest> Movements(FinalizeHeader header, FinalizePlan plan)
    {
        StockMovementRequest Line(FinalizeLine d, int mode, string type, decimal qty, string reason) =>
            new(d.Id * 10 + mode, 1, type, header.DepotId, header.WarehouseId, d.ItemVariantId, type == "COUNT_PLUS" ? qty : -qty,
                type == "COUNT_PLUS" ? d.UnitCost : null, d.LotId, type == "COUNT_PLUS" && d.LotId is null ? d.NewLotCode : null,
                type == "COUNT_PLUS" && d.LotId is null ? d.NewExpiryDate : null, d.SerialId, null, null, plan.Reasons[reason])
            {
                ConfirmNewExpiry = type == "COUNT_PLUS" && d.NewLotCode is not null,
            };

        foreach (var d in plan.Lines)
        {
            if (d.DiffQty < 0)
            {
                var parts = new (int Mode, decimal Qty, string Reason)[]
                {
                    (1, d.CompensatedQty, "COUNT_COMPENSATION_OUT"), (2, d.ShrinkageQty, "COUNT_SHRINKAGE"), (3, d.ChargeableQty, "COUNT_CHARGEABLE"),
                    (4, d.NonChargeableQty, "COUNT_NON_CHARGEABLE"),
                };
                foreach (var (mode, qty, reason) in parts.Where(p => p.Qty > 0))
                {
                    yield return Line(d, mode, "COUNT_MINUS", qty, reason);
                }
            }
            else
            {
                if (d.CompensatedQty > 0)
                {
                    yield return Line(d, 5, "COUNT_PLUS", d.CompensatedQty, "COUNT_COMPENSATION_IN");
                }

                var surplus = d.DiffQty - d.CompensatedQty - d.LotCorrectionQty;
                if (surplus > 0)
                {
                    yield return Line(d, 6, "COUNT_PLUS", surplus, "COUNT_SURPLUS");
                }
            }
        }
    }

    private async Task PublishAsync(FinalizeHeader header, string? differenceNumber, string? lotChangeNumber, DateOnly accountingDate, FinalizeResult result,
        CancellationToken ct)
    {
        var settlement = await settlements.GetAsync(context.CompanyId, header.Id, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Stabilirea inventarului lipsește.");
        static decimal D(string? value) => Quantity.ParseOptional(value) ?? 0;
        var s = settlement.Summary;
        await outbox.EnqueueAsync(new InventarFinalizat(header.Id, header.Number, header.WarehouseId, header.CountType, header.HandoverId, differenceNumber,
            lotChangeNumber, header.ReferenceDate, accountingDate, D(s.PlusValue), D(s.MinusValue), D(s.ShrinkageValue), D(s.CompensatedValue),
            D(s.LotCorrectionValue), D(s.ChargeableValue), D(s.NonChargeableValue)) { CompanyId = context.CompanyId }, ct).ConfigureAwait(false);

        foreach (var person in settlement.Imputations.GroupBy(i => (i.EmployeeId, i.PartnerId)))
        {
            await outbox.EnqueueAsync(new ImputareInventar(header.Id, header.Number, header.WarehouseId, person.Key.EmployeeId, person.Key.PartnerId,
                person.Sum(i => D(i.Amount)), person.Sum(i => D(i.VatAmount)), $"Lipsuri la inventarul {header.Number}") { CompanyId = context.CompanyId }, ct)
                .ConfigureAwait(false);
        }

        if (result.Depreciation.Count > 0)
        {
            await outbox.EnqueueAsync(new PropunereDepreciere(1, header.Id, header.Number, header.WarehouseId, result.Depreciation) { CompanyId = context.CompanyId },
                ct).ConfigureAwait(false);
        }
    }
}
