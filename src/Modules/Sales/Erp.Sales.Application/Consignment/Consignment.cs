using Erp.Core.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Consignment;

// Vanzari V4.2 (02.03, V4 3.10, decizia 8): rapoartele de consum ale clientilor cu consignatie (seria RCS) si stocul ramas la client. Raportul validat e sursa
// facturii FV-CSG (V5), care scoate marfa din gestiunea clientului; pana atunci, cantitatea raportata se scade din stocul disponibil de raportat.

public enum ConsignmentReportStatus : byte
{
    Draft = 1,
    Validated = 3,
    Invoiced = 4,
    Cancelled = 9,
}

public sealed record ConsignmentReportRow(long Id, string? Number, DateOnly DocDate, int PartnerId, string PartnerName, int ConsignmentWarehouseId,
    DateOnly PeriodFrom, DateOnly PeriodTo, ConsignmentReportStatus Status, byte Source, int LineCount, decimal TotalQtyBase);

public sealed record ConsignmentReportHeaderDto(long Id, string? Number, DateOnly DocDate, int PartnerId, string PartnerName, int ConsignmentWarehouseId,
    DateOnly PeriodFrom, DateOnly PeriodTo, ConsignmentReportStatus Status, byte Source, string? Note, DateTime? ValidatedAt, DateTime CreatedAt,
    byte[] RowVersion);

public sealed record ConsignmentReportLineDto(long Id, short LineNo, int ItemVariantId, string VariantCode, string VariantName, string UomCode, decimal QtyBase);

public sealed record ConsignmentReportDetail(ConsignmentReportHeaderDto Header, IReadOnlyList<ConsignmentReportLineDto> Lines);

/// <summary>Stocul unei variante la client: soldul gestiunii de consignatie, raportat si nefacturat, ramas de raportat.</summary>
public sealed record ConsignmentStockDto(int ItemVariantId, string VariantCode, string VariantName, string UomCode, decimal OnHandQtyBase, decimal ReportedQtyBase,
    decimal AvailableQtyBase);

/// <summary>Un articol al gestiunii de consignatie, cu codul, denumirea si UM-ul de baza.</summary>
public sealed record ConsignmentVariantRow(int ItemVariantId, string VariantCode, string VariantName, string UomCode);

public sealed record ConsignmentReportLineInput(int ItemVariantId, decimal QtyBase);

public interface IConsignmentStore
{
    Task<IReadOnlyList<ConsignmentReportRow>> ListAsync(int companyId, int? partnerId, ConsignmentReportStatus? status, CancellationToken ct);

    Task<ConsignmentReportDetail?> GetAsync(int companyId, long id, CancellationToken ct);

    Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, SaveConsignmentReport report, int userId, CancellationToken ct);

    Task<byte[]> ValidateAsync(int companyId, long id, string number, byte[] rowVersion, int userId, CancellationToken ct);

    Task DeleteAsync(int companyId, long id, byte[] rowVersion, CancellationToken ct);

    /// <summary>Articolele trimise in gestiunea de consignatie, din rapoartele ei si cele cerute.</summary>
    Task<IReadOnlyList<ConsignmentVariantRow>> VariantsAsync(int companyId, int warehouseId, IReadOnlyCollection<int>? variantIds, CancellationToken ct);

    /// <summary>Cantitatile din rapoartele validate si inca nefacturate ale gestiunii (fara raportul dat); blocheaza rapoartele gestiunii.</summary>
    Task<IReadOnlyDictionary<int, decimal>> PendingAsync(int companyId, int warehouseId, long? excludeId, CancellationToken ct);
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetConsignmentReports(int? PartnerId = null, ConsignmentReportStatus? Status = null) : IQuery<IReadOnlyList<ConsignmentReportRow>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetConsignmentReport(long Id) : IQuery<ConsignmentReportDetail>;

/// <summary>Stocul ramas la client in gestiunea de consignatie, pe variante.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetConsignmentStock(int ConsignmentWarehouseId, DateOnly? OnDate = null) : IQuery<IReadOnlyList<ConsignmentStockDto>>;

/// <summary>Ciorna raportului de consum: clientul, gestiunea lui de consignatie (52361), perioada si cantitatile vandute, cate o linie pe varianta.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ConsignmentManage)]
[Audited("Sales.ConsignmentReport.Save")]
public sealed record SaveConsignmentReport(long? Id, DateOnly DocDate, int PartnerId, int ConsignmentWarehouseId, DateOnly PeriodFrom, DateOnly PeriodTo,
    byte Source, string? Note, IReadOnlyList<ConsignmentReportLineInput> Lines, byte[]? RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Validarea raportului (numarul RCS): cantitatile nu depasesc stocul ramas la client (soldul minus rapoartele nefacturate, 52362).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ConsignmentManage)]
[Audited("Sales.ConsignmentReport.Validate")]
public sealed record ValidateConsignmentReport(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ConsignmentManage)]
[Audited("Sales.ConsignmentReport.Delete")]
public sealed record DeleteConsignmentReport(long Id, byte[] RowVersion) : ICommand<bool>;

public sealed class SaveConsignmentReportValidator : AbstractValidator<SaveConsignmentReport>
{
    public SaveConsignmentReportValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0);
        RuleFor(x => x.ConsignmentWarehouseId).GreaterThan(0);
        RuleFor(x => x.PeriodTo).GreaterThanOrEqualTo(x => x.PeriodFrom);
        RuleFor(x => x.Source).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Raportul are cel puțin o linie.");
        RuleFor(x => x.Lines).Must(l => l.Select(x => x.ItemVariantId).Distinct().Count() == l.Count).WithMessage("Câte o linie pe articol.");
        RuleForEach(x => x.Lines).Must(l => l.QtyBase > 0m).WithMessage("Cantitatea raportată trebuie să fie pozitivă.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class GetConsignmentReportsHandler(IConsignmentStore store, ICurrentContext context)
    : IQueryHandler<GetConsignmentReports, IReadOnlyList<ConsignmentReportRow>>
{
    public Task<IReadOnlyList<ConsignmentReportRow>> Handle(GetConsignmentReports request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.PartnerId, request.Status, cancellationToken);
}

internal sealed class GetConsignmentReportHandler(IConsignmentStore store, ICurrentContext context) : IQueryHandler<GetConsignmentReport, ConsignmentReportDetail>
{
    public async Task<ConsignmentReportDetail> Handle(GetConsignmentReport request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Raportul de consum nu există în firmă.");
}

/// <summary>Stocul la client: soldul gestiunii (Stocuri) minus rapoartele validate si nefacturate.</summary>
public sealed class ConsignmentStock(IConsignmentStore store, IStockLedger ledger, ICurrentContext context)
{
    public async Task<IReadOnlyList<ConsignmentStockDto>> GetAsync(int warehouseId, IReadOnlyCollection<int>? variantIds, DateOnly onDate, long? excludeReportId,
        CancellationToken ct)
    {
        var pending = await store.PendingAsync(context.CompanyId, warehouseId, excludeReportId, ct).ConfigureAwait(false);
        var variants = await store.VariantsAsync(context.CompanyId, warehouseId, variantIds, ct).ConfigureAwait(false);
        var ids = variants.Select(v => v.ItemVariantId).ToList();
        var onHand = ledger.IsEnabled
            ? (await ledger.GetAvailabilityAsync(context.CompanyId, null, warehouseId, ids, onDate, ct).ConfigureAwait(false))
                .GroupBy(a => a.ItemVariantId).ToDictionary(g => g.Key, g => g.Sum(a => a.OnHand))
            : [];
        return [.. variants.Select(v =>
        {
            var stock = onHand.GetValueOrDefault(v.ItemVariantId);
            var reported = pending.GetValueOrDefault(v.ItemVariantId);
            return new ConsignmentStockDto(v.ItemVariantId, v.VariantCode, v.VariantName, v.UomCode.Trim(), stock, reported, stock - reported);
        })];
    }
}

internal sealed class GetConsignmentStockHandler(ConsignmentStock stock, TimeProvider time)
    : IQueryHandler<GetConsignmentStock, IReadOnlyList<ConsignmentStockDto>>
{
    public Task<IReadOnlyList<ConsignmentStockDto>> Handle(GetConsignmentStock request, CancellationToken cancellationToken) =>
        stock.GetAsync(request.ConsignmentWarehouseId, null, request.OnDate ?? SalesDays.Today(time), null, cancellationToken);
}

internal sealed class SaveConsignmentReportHandler(IConsignmentStore store, DeliveryNoteBuilder builder, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveConsignmentReport, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SaveConsignmentReport request, CancellationToken cancellationToken)
    {
        await builder.EnsureConsignmentWarehouseAsync(request.ConsignmentWarehouseId, request.PartnerId, 0, cancellationToken).ConfigureAwait(false);
        var (id, rowVersion) = await store.SaveAsync(context.CompanyId, request with { Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim() },
            context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.ConsignmentReport", id, new { request.PartnerId, request.ConsignmentWarehouseId, Lines = request.Lines.Count });
        return new SalesDocumentSaved(id, rowVersion, []);
    }
}

internal sealed class ValidateConsignmentReportHandler(IConsignmentStore store, ConsignmentStock stock, DeliveryNoteBuilder builder,
    INumberSeriesService numbers, IStockLedger ledger, ICurrentContext context, IAuditScope audit) : ICommandHandler<ValidateConsignmentReport, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ValidateConsignmentReport request, CancellationToken cancellationToken)
    {
        var report = await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Raportul de consum nu există în firmă.");
        var h = report.Header;
        if (h.Status != ConsignmentReportStatus.Draft)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_DN_VALIDATED_LOCKED", "Raportul a fost deja validat.");
        }

        await builder.EnsureConsignmentWarehouseAsync(h.ConsignmentWarehouseId, h.PartnerId, 0, cancellationToken).ConfigureAwait(false);
        if (ledger.IsEnabled)
        {
            var available = (await stock.GetAsync(h.ConsignmentWarehouseId, [.. report.Lines.Select(l => l.ItemVariantId)], h.PeriodTo, h.Id, cancellationToken)
                .ConfigureAwait(false)).ToDictionary(s => s.ItemVariantId);
            if (report.Lines.FirstOrDefault(l => l.QtyBase > (available.GetValueOrDefault(l.ItemVariantId)?.AvailableQtyBase ?? 0m)) is { } over)
            {
                throw new ErpException(ErpErrorKind.Conflict, "SALES_CONSIGNMENT_OVER_STOCK",
                    $"{over.VariantCode}: raportat {over.QtyBase:0.###}, dar la client au rămas {available.GetValueOrDefault(over.ItemVariantId)?.AvailableQtyBase ?? 0m:0.###}.");
            }
        }

        var number = (await numbers.NextAsync(context.CompanyId, SalesDocumentTypes.ConsignmentReport, h.DocDate, cancellationToken,
            choice: new NumberSeriesChoice(UserId: context.UserId)).ConfigureAwait(false)).Formatted;
        var rowVersion = await store.ValidateAsync(context.CompanyId, h.Id, number, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.ConsignmentReport", h.Id, new { Number = number, Lines = report.Lines.Count });
        return new SalesDocumentSaved(h.Id, rowVersion, []);
    }
}

internal sealed class DeleteConsignmentReportHandler(IConsignmentStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<DeleteConsignmentReport, bool>
{
    public async Task<bool> Handle(DeleteConsignmentReport request, CancellationToken cancellationToken)
    {
        await store.DeleteAsync(context.CompanyId, request.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.ConsignmentReport", request.Id, new { Deleted = true });
        return true;
    }
}
