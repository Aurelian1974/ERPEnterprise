using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Application.DeliveryNotes;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.ETransport;

// Vanzari V4.2 (02.03, V4 3.7, decizia 6): regulile e-Transport (sistem si ale firmei), evaluarea avizului (documentul sau incarcatura vehiculului),
// declaratia, cererea codului UIT prin IETransportGateway (Integrari 02.14) si raspunsul asincron (ETransportRaspuns).

public sealed record ETransportRuleDto(int Id, int? CompanyId, string Code, string Name, byte Scope, string? CnCodePrefixes, decimal MinGrossWeightKg,
    decimal MinValueRon, byte ThresholdBasis, DateOnly ValidFrom, DateOnly? ValidTo, bool IsActive, bool IsSystem, byte[] RowVersion);

/// <summary>O linie de marfa pentru evaluare: codul NC, masa bruta si valoarea in lei (avizul sau incarcatura vehiculului).</summary>
public sealed record ETransportGoods(long DeliveryNoteId, string? CnCode, decimal GrossWeightKg, decimal ValueRon);

public sealed record ETransportDeclarationRow(long Id, short Seq, int? RuleId, string? RuleCode, string OperationTypeCode, string OperationTypeName,
    string PurposeCode, string PurposeName, byte Status, Guid? RequestId, string? Uit, DateOnly? UitValidUntil, string? Errors, string? VehicleNo,
    string? TrailerNo, DateOnly TransportDate, decimal GrossWeightKg, decimal ValueRon, DateTime? SubmittedAt, DateTime? RespondedAt);

/// <summary>Datele declaratiei citite din aviz: partenerul, locurile, transportatorul, destinatia in UE si liniile.</summary>
public sealed record ETransportNoteData(ETransportPartyDto Partner, ETransportPlaceDto? Loading, ETransportPlaceDto Unloading, ETransportPartyDto? Carrier,
    bool DestinationIsEu, IReadOnlyList<ETransportLineDto> Lines);

/// <summary>Scrierea declaratiei (sales.usp_ETransport_Upsert): starea 0 = nu e cazul, 1 necesara, 2 ceruta, 5 anulata.</summary>
public sealed record ETransportUpsert(long DeliveryNoteId, byte Status, int? RuleId, string? OperationTypeCode, string? PurposeCode, Guid? RequestId,
    string? VehicleNo, string? TrailerNo, DateOnly? TransportDate, decimal GrossWeightKg, decimal ValueRon);

public sealed record ETransportResponseRow(long Id, int CompanyId, long DeliveryNoteId, byte Status, string? Uit, DateOnly? UitValidUntil, string? Errors);

public interface IETransportStore
{
    Task<IReadOnlyList<ETransportRuleDto>> ListRulesAsync(int companyId, DateOnly? onDate, bool activeOnly, CancellationToken ct);

    Task<SalesSaved> SaveRuleAsync(int companyId, SaveETransportRule rule, int userId, CancellationToken ct);

    Task<byte> UpsertAsync(int companyId, ETransportUpsert upsert, int userId, CancellationToken ct);

    Task<ETransportResponseRow?> SaveResponseAsync(ETransportRaspuns response, CancellationToken ct);

    Task<IReadOnlyList<ETransportDeclarationRow>> ListAsync(int companyId, long deliveryNoteId, CancellationToken ct);

    Task<ETransportNoteData?> GetDataAsync(int companyId, long deliveryNoteId, int? loadingLocationId, int? consignmentLocationId, CancellationToken ct);

    /// <summary>Marfa avizelor (validate, nestornate, neanulate) ale unui plan de livrare: incarcatura vehiculului pe cursa.</summary>
    Task<IReadOnlyList<ETransportGoods>> GetPlanGoodsAsync(int companyId, long deliveryPlanId, CancellationToken ct);
}

/// <summary>
/// Evaluarea regulilor (V4 3.7): o regula se aplica daca e activa la data transportului si are domeniul transportului. Intracomunitar si import / export:
/// mereu (pragurile 0). National: doar marfa cu cod NC din lista regulii (fara lista, toata marfa), iar pragul de masa bruta sau de valoare e depasit pe
/// baza regulii (1 incarcatura vehiculului pe cursa, 2 documentul). Regula fara praguri se aplica la orice cantitate.
/// </summary>
public static class ETransportEvaluator
{
    public static byte ScopeOf(string? destinationCountryCode, bool destinationIsEu) =>
        string.IsNullOrWhiteSpace(destinationCountryCode) || string.Equals(destinationCountryCode.Trim(), "RO", StringComparison.OrdinalIgnoreCase)
            ? (byte)1
            : destinationIsEu ? (byte)2 : (byte)3;

    public static ETransportRuleDto? Evaluate(IReadOnlyList<ETransportRuleDto> rules, byte scope, DateOnly date, IReadOnlyList<ETransportGoods> document,
        IReadOnlyList<ETransportGoods>? vehicle)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(document);
        foreach (var rule in rules.Where(r => r.IsActive && r.Scope == scope && r.ValidFrom <= date && (r.ValidTo is null || r.ValidTo >= date))
                     .OrderByDescending(r => r.CompanyId is not null).ThenBy(r => r.Id))
        {
            var prefixes = Prefixes(rule.CnCodePrefixes);
            bool Matches(ETransportGoods g) => prefixes.Count == 0 || (g.CnCode is { } cn && prefixes.Any(p => cn.Replace(" ", "", StringComparison.Ordinal)
                .StartsWith(p, StringComparison.Ordinal)));

            if (!document.Any(Matches))
            {
                continue;
            }

            var basis = rule.ThresholdBasis == 1 && vehicle is { Count: > 0 } ? vehicle : document;
            var matched = basis.Where(Matches).ToList();
            var kg = matched.Sum(g => g.GrossWeightKg);
            var value = matched.Sum(g => g.ValueRon);
            if ((rule.MinGrossWeightKg == 0m && rule.MinValueRon == 0m) || (rule.MinGrossWeightKg > 0m && kg > rule.MinGrossWeightKg)
                || (rule.MinValueRon > 0m && value > rule.MinValueRon))
            {
                return rule;
            }
        }

        return null;
    }

    /// <summary>Tipul operatiunii si scopul (nomenclatoarele ANAF din Nucleu): national 30 (101 comercializare, 705 consignatie), UE 20/101, export 50/9999.</summary>
    public static (string Operation, string Purpose) Classify(byte scope, bool consignment) => scope switch
    {
        2 => ("20", "101"),
        3 => ("50", "9999"),
        _ => ("30", consignment ? "705" : "101"),
    };

    private static List<string> Prefixes(string? list) =>
        string.IsNullOrWhiteSpace(list)
            ? []
            : [.. list.Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}

/// <summary>Evaluarea si declaratia avizului, cererea UIT si verificarea la plecare (52356, 52357).</summary>
public sealed class ETransportService(IETransportStore store, IETransportGateway gateway, DeliverySettingsReader settings, IWarehouseLookup warehouses,
    ICurrentContext context)
{
    public const byte None = 0;
    public const byte Needed = 1;
    public const byte Requested = 2;
    public const byte Obtained = 3;
    public const byte Rejected = 4;

    /// <summary>
    /// Evalueaza avizul (la validare sau la plecarea planului, cu incarcatura vehiculului) si scrie declaratia necesara sau o sterge. Un UIT cerut sau obtinut
    /// ramane; cu ETransportRequestAt = 1 si integrarea instalata, declaratia necesara se trimite imediat. Intoarce starea e-Transport a avizului.
    /// </summary>
    private async Task<ETransportNoteData> DataAsync(SalesDeliveryNoteHeaderDto h, CancellationToken ct)
    {
        var loading = (await warehouses.GetAsync(h.WarehouseId, ct).ConfigureAwait(false))?.LocationId;
        var consignment = h.ConsignmentWarehouseId is { } cw ? (await warehouses.GetAsync(cw, ct).ConfigureAwait(false))?.LocationId : null;
        return await store.GetDataAsync(context.CompanyId, h.Id, loading, consignment, ct).ConfigureAwait(false) ?? throw DeliveryNoteErrors.NotFound();
    }

    public async Task<byte> EvaluateAsync(SalesDeliveryNoteDetail note, DateOnly transportDate, IReadOnlyList<ETransportGoods>? vehicleLoad, bool autoSubmit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var h = note.Header;
        if (h.ETransportStatus is Requested or Obtained)
        {
            return h.ETransportStatus;
        }

        var data = await DataAsync(h, ct).ConfigureAwait(false);
        var scope = ETransportEvaluator.ScopeOf(data.Unloading.CountryCode, data.DestinationIsEu);
        var goods = data.Lines.Select(l => new ETransportGoods(h.Id, l.CnCode, l.GrossWeightKg, l.ValueRon)).ToList();
        var rules = await store.ListRulesAsync(context.CompanyId, transportDate, true, ct).ConfigureAwait(false);
        var rule = ETransportEvaluator.Evaluate(rules, scope, transportDate, goods, vehicleLoad);
        if (rule is null)
        {
            return await store.UpsertAsync(context.CompanyId, new ETransportUpsert(h.Id, None, null, null, null, null, null, null, null, 0m, 0m), context.UserId, ct)
                .ConfigureAwait(false);
        }

        var (operation, purpose) = ETransportEvaluator.Classify(scope, h.IsConsignment);
        var status = await store.UpsertAsync(context.CompanyId, new ETransportUpsert(h.Id, Needed, rule.Id, operation, purpose, null, h.VehicleNo, h.TrailerNo,
            transportDate, goods.Sum(g => g.GrossWeightKg), goods.Sum(g => g.ValueRon)), context.UserId, ct).ConfigureAwait(false);
        if (autoSubmit && await gateway.IsEnabledAsync(context.CompanyId, ct).ConfigureAwait(false) && (await settings.GetAsync(ct).ConfigureAwait(false)).ETransportRequestAt == 1)
        {
            status = await SubmitAsync(note, transportDate, operation, purpose, rule.Id, data, ct).ConfigureAwait(false);
        }

        return status;
    }

    /// <summary>„Cere UIT”: trimite declaratia avizului prin integrare (fara integrare: SALES_ETRANSPORT_NOT_CONFIGURED, codul se introduce manual).</summary>
    public async Task<byte> RequestAsync(SalesDeliveryNoteDetail note, DateOnly transportDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var h = note.Header;
        if (h.ETransportStatus is Requested or Obtained)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_ETRANSPORT_ALREADY_REQUESTED", "Codul UIT al avizului a fost deja cerut sau obținut.");
        }

        var data = await DataAsync(h, ct).ConfigureAwait(false);
        var scope = ETransportEvaluator.ScopeOf(data.Unloading.CountryCode, data.DestinationIsEu);
        var (operation, purpose) = ETransportEvaluator.Classify(scope, h.IsConsignment);
        var rule = (await store.ListAsync(context.CompanyId, h.Id, ct).ConfigureAwait(false)).LastOrDefault()?.RuleId;
        return await SubmitAsync(note, transportDate, operation, purpose, rule, data, ct).ConfigureAwait(false);
    }

    /// <summary>Codul UIT obtinut manual din SPV (fara integrare), cu valabilitatea lui.</summary>
    public async Task RecordManualAsync(SalesDeliveryNoteDetail note, string uit, DateOnly validUntil, DateOnly transportDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        var h = note.Header;
        var data = await DataAsync(h, ct).ConfigureAwait(false);
        var scope = ETransportEvaluator.ScopeOf(data.Unloading.CountryCode, data.DestinationIsEu);
        var (operation, purpose) = ETransportEvaluator.Classify(scope, h.IsConsignment);
        var requestId = Guid.NewGuid();
        await store.UpsertAsync(context.CompanyId, new ETransportUpsert(h.Id, Requested, null, operation, purpose, requestId, h.VehicleNo, h.TrailerNo,
            transportDate, data.Lines.Sum(l => l.GrossWeightKg), data.Lines.Sum(l => l.ValueRon)), context.UserId, ct).ConfigureAwait(false);
        await store.SaveResponseAsync(new ETransportRaspuns(requestId, uit.Trim().ToUpperInvariant(), validUntil, null), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Plecarea avizului (V4 decizia 6): cu UIT necesar si neobtinut, 52356 cand ETransportCheck = 2 (altfel avertizare); UIT expirat la data plecarii, 52357.
    /// </summary>
    public async Task<string?> EnsureDispatchableAsync(SalesDeliveryNoteHeaderDto note, DateOnly dispatchDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (note.ETransportStatus == Obtained && note.UitValidUntil is { } until && until < dispatchDate)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_ETRANSPORT_UIT_EXPIRED",
                $"Codul UIT al avizului {note.Number} a expirat pe {until:dd.MM.yyyy}; cereți o declarație nouă.");
        }

        if (note.ETransportStatus is not (Needed or Requested or Rejected))
        {
            return null;
        }

        var message = $"Avizul {note.Number} cere cod UIT e-Transport valabil, încă neobținut.";
        if ((await settings.GetAsync(ct).ConfigureAwait(false)).ETransportCheck == 2)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_ETRANSPORT_UIT_REQUIRED", message);
        }

        return message;
    }

    /// <summary>Datele de transport schimbate dupa obtinerea codului: corectia declaratiei (CorrectAsync), daca integrarea e instalata.</summary>
    public async Task CorrectAsync(SalesDeliveryNoteHeaderDto note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (note.ETransportStatus == Obtained && note.Uit is { } uit && await gateway.IsEnabledAsync(context.CompanyId, ct).ConfigureAwait(false))
        {
            await gateway.CorrectAsync(uit, new ETransportCorrectionDto(note.VehicleNo, note.TrailerNo, null), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Stornarea integrala a avizului cu UIT: declaratia se anuleaza (CancelAsync, daca integrarea e instalata).</summary>
    public async Task CancelAsync(SalesDeliveryNoteHeaderDto note, string reason, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (note.ETransportStatus is not (Needed or Requested or Obtained or Rejected))
        {
            return;
        }

        Guid? requestId = null;
        if (note.Uit is { } uit && await gateway.IsEnabledAsync(context.CompanyId, ct).ConfigureAwait(false))
        {
            requestId = await gateway.CancelAsync(uit, reason, ct).ConfigureAwait(false);
        }

        await store.UpsertAsync(context.CompanyId, new ETransportUpsert(note.Id, 5, null, null, null, requestId, note.VehicleNo, note.TrailerNo, null, 0m, 0m),
            context.UserId, ct).ConfigureAwait(false);
    }

    private async Task<byte> SubmitAsync(SalesDeliveryNoteDetail note, DateOnly transportDate, string operation, string purpose, int? ruleId, ETransportNoteData data,
        CancellationToken ct)
    {
        if (!await gateway.IsEnabledAsync(context.CompanyId, ct).ConfigureAwait(false))
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_ETRANSPORT_NOT_CONFIGURED",
                "Integrarea e-Transport nu este configurată; cereți codul UIT din SPV și introduceți-l pe aviz.");
        }

        var h = note.Header;
        var requestId = await gateway.SubmitAsync(new ETransportDeclarationDto(context.CompanyId, SalesDocumentTypes.Module, SalesDocumentTypes.DeliveryNote, h.Id,
            operation, purpose, data.Partner, data.Loading, data.Unloading, h.VehicleNo, h.TrailerNo, data.Carrier, transportDate, data.Lines, h.Number, h.DocDate), ct)
            .ConfigureAwait(false);
        return await store.UpsertAsync(context.CompanyId, new ETransportUpsert(h.Id, Requested, ruleId, operation, purpose, requestId, h.VehicleNo, h.TrailerNo,
            transportDate, data.Lines.Sum(l => l.GrossWeightKg), data.Lines.Sum(l => l.ValueRon)), context.UserId, ct).ConfigureAwait(false);
    }
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetETransportRules(DateOnly? OnDate = null, bool ActiveOnly = false) : IQuery<IReadOnlyList<ETransportRuleDto>>;

/// <summary>
/// Regula e-Transport a firmei (noua sau modificata); la regulile sistemului se schimba doar activarea (52014). Cod duplicat: 52021; valori invalide: 52019.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ETransportManage)]
[Audited("Sales.ETransportRule.Save")]
public sealed record SaveETransportRule(int? Id, string Code, string Name, byte Scope, string? CnCodePrefixes, decimal MinGrossWeightKg, decimal MinValueRon,
    byte ThresholdBasis, DateOnly ValidFrom, DateOnly? ValidTo, bool IsActive, byte[]? RowVersion) : ICommand<SalesSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DeliveryNoteView)]
public sealed record GetETransportDeclarations(long DeliveryNoteId) : IQuery<IReadOnlyList<ETransportDeclarationRow>>;

/// <summary>„Cere UIT” pentru aviz (din ciorna, inainte de transport, sau dupa validare): declaratia se trimite prin integrare.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ETransportManage)]
[Audited("Sales.ETransport.Request")]
public sealed record RequestETransportUit(long DeliveryNoteId, DateOnly? TransportDate = null) : ICommand<byte>;

/// <summary>Codul UIT obtinut din SPV, fara integrare, cu valabilitatea (de regula 5 zile de la transport).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.ETransportManage)]
[Audited("Sales.ETransport.Record")]
public sealed record RecordETransportUit(long DeliveryNoteId, string Uit, DateOnly ValidUntil, DateOnly? TransportDate = null) : ICommand<byte>;

public sealed class SaveETransportRuleValidator : AbstractValidator<SaveETransportRule>
{
    public SaveETransportRuleValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Scope).InclusiveBetween((byte)1, (byte)3);
        RuleFor(x => x.ThresholdBasis).InclusiveBetween((byte)1, (byte)2);
        RuleFor(x => x.MinGrossWeightKg).GreaterThanOrEqualTo(0m);
        RuleFor(x => x.MinValueRon).GreaterThanOrEqualTo(0m);
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidTo is not null);
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

public sealed class RecordETransportUitValidator : AbstractValidator<RecordETransportUit>
{
    public RecordETransportUitValidator()
    {
        RuleFor(x => x.Uit).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9]+$").WithMessage("Codul UIT are doar litere și cifre.");
    }
}

internal sealed class GetETransportRulesHandler(IETransportStore store, ICurrentContext context)
    : IQueryHandler<GetETransportRules, IReadOnlyList<ETransportRuleDto>>
{
    public Task<IReadOnlyList<ETransportRuleDto>> Handle(GetETransportRules request, CancellationToken cancellationToken) =>
        store.ListRulesAsync(context.CompanyId, request.OnDate, request.ActiveOnly, cancellationToken);
}

internal sealed class SaveETransportRuleHandler(IETransportStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveETransportRule, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveETransportRule request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveRuleAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.ETransportRule", saved.Id, request with { RowVersion = null });
        return saved;
    }
}

internal sealed class GetETransportDeclarationsHandler(IETransportStore store, ICurrentContext context)
    : IQueryHandler<GetETransportDeclarations, IReadOnlyList<ETransportDeclarationRow>>
{
    public Task<IReadOnlyList<ETransportDeclarationRow>> Handle(GetETransportDeclarations request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.DeliveryNoteId, cancellationToken);
}

internal sealed class RequestETransportUitHandler(IDeliveryNoteStore notes, ETransportService etransport, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<RequestETransportUit, byte>
{
    public async Task<byte> Handle(RequestETransportUit request, CancellationToken cancellationToken)
    {
        var today = SalesDays.Today(time);
        var note = await notes.GetAsync(context.CompanyId, request.DeliveryNoteId, context.UserId, today, cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        if (note.Header.IsReversal || note.Header.Status is SalesDeliveryNoteStatus.Cancelled or SalesDeliveryNoteStatus.Reversed)
        {
            throw DeliveryNoteErrors.Locked();
        }

        var status = await etransport.RequestAsync(note, request.TransportDate ?? note.Header.DocDate, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", note.Header.Id, new { ETransportRequested = true });
        return status;
    }
}

internal sealed class RecordETransportUitHandler(IDeliveryNoteStore notes, ETransportService etransport, ICurrentContext context, IAuditScope audit,
    TimeProvider time) : ICommandHandler<RecordETransportUit, byte>
{
    public async Task<byte> Handle(RecordETransportUit request, CancellationToken cancellationToken)
    {
        var today = SalesDays.Today(time);
        var note = await notes.GetAsync(context.CompanyId, request.DeliveryNoteId, context.UserId, today, cancellationToken).ConfigureAwait(false)
            ?? throw DeliveryNoteErrors.NotFound();
        if (note.Header.IsReversal || note.Header.Status is SalesDeliveryNoteStatus.Cancelled or SalesDeliveryNoteStatus.Reversed)
        {
            throw DeliveryNoteErrors.Locked();
        }

        var transportDate = request.TransportDate ?? note.Header.DocDate;
        if (request.ValidUntil < transportDate)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_INVALID_DATA", "Valabilitatea codului UIT nu poate fi înaintea datei transportului.");
        }

        await etransport.RecordManualAsync(note, request.Uit, request.ValidUntil, transportDate, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.DeliveryNote", note.Header.Id, new { Uit = request.Uit.Trim().ToUpperInvariant(), request.ValidUntil });
        return ETransportService.Obtained;
    }
}
