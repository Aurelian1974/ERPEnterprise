using Erp.Core.Contracts;
using Erp.Sales.Application.ETransport;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.DeliveryNotes;

// Vanzari V4.2 (02.03, V4 3.2, 3.7, 3.8, 3.9): plecarea avizului, confirmarea livrarii cu refuzul (AV-STO in ciorna), datele de transport dupa validare
// (corectia e-Transport) si avizele nefacturate.

/// <summary>Plecarea avizului validat (Validat -> Plecat), cu verificarea UIT (52356, 52357). Avizele unui plan pleaca odata cu planul.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteConfirm)]
[Audited("Sales.DeliveryNote.Dispatch")]
public sealed record DispatchDeliveryNote(long Id, DateTime? DispatchAt = null) : ICommand<DeliveryNoteState>;

/// <summary>Cantitatea primita de client pe o linie (implicit cea livrata) si motivul diferentei (tip 8).</summary>
public sealed record DeliveryReceiptInput(long LineId, decimal ReceivedQtyBase, int? ReasonId);

/// <summary>
/// Confirmarea livrarii (V4 3.8, 4.3): data si ora, cine a primit, avizul semnat scanat si cantitatile primite (implicit integral). O diferenta cere motiv
/// (52353) si creeaza stornarea in ciorna a refuzului (AV-STO), validata cand marfa ajunge inapoi; pe partea facturata, refuzul e retur (52364).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteConfirm)]
[Audited("Sales.DeliveryNote.Confirm")]
public sealed record ConfirmDeliveryNote(long Id, DateTime DeliveredAt, string? ReceivedByName, int? PodAttachmentId, IReadOnlyList<DeliveryReceiptInput>? Lines,
    byte[] RowVersion) : ICommand<DeliveryNoteState>;

/// <summary>
/// Datele de expeditie ale avizului in ciorna sau validat, inainte de plecare: vehiculul, remorca, soferul, delegatul, transportatorul (valorile si marfa nu se
/// schimba). Cu UIT obtinut, declaratia primeste corectia (CorrectAsync).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteEdit)]
[Audited("Sales.DeliveryNote.Transport")]
public sealed record SetDeliveryNoteTransport(long Id, int? CarrierPartnerId, string? VehicleNo, string? TrailerNo, string? DriverName, string? DelegateName,
    string? DelegateIdDocument, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>Avizele cu rest de facturat (V4 3.9): vechimea, valorile ramase, termenul legal si alerta.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetUninvoicedDeliveryNotes(int? PartnerId = null, DateOnly? UpToDate = null) : IQuery<IReadOnlyList<UninvoicedDeliveryDto>>;

public sealed class ConfirmDeliveryNoteValidator : AbstractValidator<ConfirmDeliveryNote>
{
    public ConfirmDeliveryNoteValidator()
    {
        RuleFor(x => x.ReceivedByName).MaximumLength(100);
        RuleForEach(x => x.Lines).Must(l => l.ReceivedQtyBase >= 0m).WithMessage("Cantitatea primită nu poate fi negativă.");
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

public sealed class SetDeliveryNoteTransportValidator : AbstractValidator<SetDeliveryNoteTransport>
{
    public SetDeliveryNoteTransportValidator()
    {
        RuleFor(x => x.VehicleNo).MaximumLength(15);
        RuleFor(x => x.TrailerNo).MaximumLength(15);
        RuleFor(x => x.DriverName).MaximumLength(100);
        RuleFor(x => x.DelegateName).MaximumLength(100);
        RuleFor(x => x.DelegateIdDocument).MaximumLength(30);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal static class DeliveryTracking
{
    public static async Task EnsureEnabledAsync(DeliverySettingsReader settings, CancellationToken ct)
    {
        if (!(await settings.GetAsync(ct).ConfigureAwait(false)).TrackDispatchAndPod)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_POD_TRACKING_OFF",
                "Firma nu urmărește plecarea și confirmarea livrării (setarea TrackDispatchAndPod).");
        }
    }
}

internal sealed class DispatchDeliveryNoteHandler(IDeliveryNoteStore store, ETransportService etransport, DeliverySettingsReader settings,
    ICurrentContext context, IAuditScope audit, TimeProvider time) : ICommandHandler<DispatchDeliveryNote, DeliveryNoteState>
{
    public async Task<DeliveryNoteState> Handle(DispatchDeliveryNote request, CancellationToken cancellationToken)
    {
        await DeliveryTracking.EnsureEnabledAsync(settings, cancellationToken).ConfigureAwait(false);
        var today = SalesDays.Today(time);
        var note = await store.GetAsync(context.CompanyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        var at = request.DispatchAt ?? time.GetUtcNow().UtcDateTime;
        var warning = await etransport.EnsureDispatchableAsync(note.Header, DateOnly.FromDateTime(at), cancellationToken).ConfigureAwait(false);
        await store.DispatchAsync(context.CompanyId, [request.Id], null, null, null, at, context.UserId, cancellationToken).ConfigureAwait(false);
        var after = await store.GetAsync(context.CompanyId, request.Id, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
        audit.Describe("Sales.DeliveryNote", request.Id, new { DispatchAt = at });
        return new DeliveryNoteState(request.Id, after.Header.Number, after.Header.Status, after.Header.RowVersion, warning is null ? [] : [warning]);
    }
}

internal sealed class ConfirmDeliveryNoteHandler(IDeliveryNoteStore store, DeliveryReversals reversals, ITransactionTypeService transactions,
    DeliverySettingsReader settings, IOutbox outbox, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<ConfirmDeliveryNote, DeliveryNoteState>
{
    public async Task<DeliveryNoteState> Handle(ConfirmDeliveryNote request, CancellationToken cancellationToken)
    {
        await DeliveryTracking.EnsureEnabledAsync(settings, cancellationToken).ConfigureAwait(false);
        var companyId = context.CompanyId;
        var today = SalesDays.Today(time);
        var note = await store.GetAsync(companyId, request.Id, context.UserId, today, cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        var lines = (request.Lines ?? []).GroupBy(l => l.LineId).Select(g => g.Last()).ToList();
        var refused = lines.Select(l => (Input: l, Line: note.Lines.FirstOrDefault(n => n.Id == l.LineId)))
            .Where(x => x.Line is not null && x.Input.ReceivedQtyBase < x.Line.QtyBase).Select(x => (x.Input, Line: x.Line!)).ToList();

        // Refuzul pe partea facturata e retur de la client (V6), nu stornare.
        if (refused.FirstOrDefault(x => x.Line.QtyBase - x.Input.ReceivedQtyBase > x.Line.ReversibleQtyBase) is { Line: { } invoiced })
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_REFUSAL_AFTER_INVOICE",
                $"Linia {invoiced.LineNo} e deja facturată; refuzul se înregistrează ca retur de la client (RC-AV).");
        }

        var rowVersion = await store.ConfirmAsync(companyId, request.Id, request.DeliveredAt, request.ReceivedByName?.Trim(), request.PodAttachmentId,
            [.. lines.Select(l => new DeliveryReceiptLine(l.LineId, l.ReceivedQtyBase, l.ReasonId))], request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);

        long? reversalId = null;
        if (refused.Count > 0)
        {
            var transaction = (await transactions.ListForUserAsync(companyId, SalesDocumentTypes.DeliveryNote, cancellationToken).ConfigureAwait(false))
                .Where(t => t.Behavior == DeliveryNoteBuilder.ReversalBehavior).OrderByDescending(t => t.IsDefault).FirstOrDefault()
                ?? throw new ErpException(ErpErrorKind.Conflict, "SALES_NO_ACTIVE_TRANSACTION", "Nu aveți o tranzacție activă de stornare a avizului.");
            var confirmed = await store.GetAsync(companyId, request.Id, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();

            // Ora livrarii vine in UTC: dupa miezul noptii ora Romaniei, data ei e ziua anterioara avizului; stornarea nu se dateaza inaintea avizului.
            static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
            var state = await reversals.CreateAsync(confirmed, [.. refused.Select(x => (x.Line.Id, x.Line.QtyBase - x.Input.ReceivedQtyBase))], transaction.Id,
                refused[0].Input.ReasonId!.Value, "Refuz la livrare", Max(DateOnly.FromDateTime(request.DeliveredAt), confirmed.Header.DocDate), true,
                cancellationToken).ConfigureAwait(false);
            reversalId = state.Id;
            rowVersion = (await store.GetAsync(companyId, request.Id, 0, today, cancellationToken).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound())
                .Header.RowVersion;
        }

        await outbox.EnqueueAsync(new LivrareConfirmata(request.Id, note.Header.Number!, note.Header.PartnerId, request.DeliveredAt,
            [.. refused.Select(x => new DeliveryReceiptDifference(x.Line.Id, x.Line.QtyBase, x.Input.ReceivedQtyBase, x.Input.ReasonId))])
        {
            CompanyId = companyId, CorrelationId = context.CorrelationId,
        }, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", request.Id, new { request.DeliveredAt, Refused = refused.Count, Reversal = reversalId });
        return new DeliveryNoteState(request.Id, note.Header.Number, SalesDeliveryNoteStatus.Delivered, rowVersion,
            reversalId is null ? [] : [$"Stornarea refuzului a fost creată în ciornă; validați-o când marfa ajunge înapoi în depozit."]);
    }
}

internal sealed class SetDeliveryNoteTransportHandler(IDeliveryNoteStore store, ETransportService etransport, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<SetDeliveryNoteTransport, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(SetDeliveryNoteTransport request, CancellationToken cancellationToken)
    {
        var normalized = request with
        {
            VehicleNo = Plate(request.VehicleNo), TrailerNo = Plate(request.TrailerNo), DriverName = Trim(request.DriverName),
            DelegateName = Trim(request.DelegateName), DelegateIdDocument = Trim(request.DelegateIdDocument),
        };
        var rowVersion = await store.SetTransportAsync(context.CompanyId, normalized, context.UserId, cancellationToken).ConfigureAwait(false);
        var note = await store.GetAsync(context.CompanyId, request.Id, 0, SalesDays.Today(time), cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        await etransport.CorrectAsync(note.Header, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", request.Id, new { normalized.VehicleNo, normalized.TrailerNo, normalized.CarrierPartnerId });
        return new SalesDocumentSaved(request.Id, rowVersion, []);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Plate(string? value) => Trim(value)?.ToUpperInvariant();
}

internal sealed class GetUninvoicedDeliveryNotesHandler(IDeliveryNoteStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetUninvoicedDeliveryNotes, IReadOnlyList<UninvoicedDeliveryDto>>
{
    public Task<IReadOnlyList<UninvoicedDeliveryDto>> Handle(GetUninvoicedDeliveryNotes request, CancellationToken cancellationToken)
    {
        var today = SalesDays.Today(time);
        return store.GetUninvoicedAsync(context.CompanyId, request.PartnerId, request.UpToDate ?? today, today, context.UserId, cancellationToken);
    }
}
