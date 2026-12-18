using Erp.Core.Contracts;
using Erp.Sales.Application.Analysis;
using Erp.Sales.Application.Credits;
using Erp.Sales.Application.Invoices;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Pricing;

// Vanzari V2.2 (02.03, V2 3.11, V6 3.5): acordurile de rabat pe rulaj, estimarea zilnica, decontul perioadei incheiate si nota de reducere FS-RED din decont.

/// <summary>Ultima estimare a jobului zilnic: rulajul perioadei curente (valoare in lei sau cantitate, dupa baza), pragul atins si urmatorul prag.</summary>
public sealed record RebateAccrualDto(DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly AccrualDate, decimal Turnover, decimal TierPct, decimal RebateAmount,
    decimal? NextThreshold);

public sealed record RebateAgreementListItem(int Id, string Code, string Name, int PartnerId, string PartnerName, RebatePeriodKind PeriodKind, RebateBasis Basis,
    bool IsRetroactive, DateOnly ValidFrom, DateOnly ValidTo, RebateAgreementStatus Status, RebateAccrualDto? Accrual);

public sealed record RebateAgreementDto(int Id, string Code, string Name, int PartnerId, string PartnerName, RebatePeriodKind PeriodKind, RebateBasis Basis,
    bool IsRetroactive, DateOnly ValidFrom, DateOnly ValidTo, RebateAgreementStatus Status, string? Notes, byte[] RowVersion,
    IReadOnlyList<DiscountTargetDto> Targets, IReadOnlyList<DiscountTier> Tiers, RebateAccrualDto? Accrual);

/// <summary>Un acord activ pentru joburi: pragurile lui si inceputurile perioadelor care au deja decont.</summary>
public sealed record ActiveRebateAgreement(int Id, string Code, int PartnerId, RebatePeriodKind PeriodKind, RebateBasis Basis, bool IsRetroactive,
    DateOnly ValidFrom, DateOnly ValidTo, IReadOnlyList<DiscountTier> Tiers, IReadOnlySet<DateOnly> SettledPeriods);

public sealed record ActiveRebates(byte SettlementDay, IReadOnlyList<ActiveRebateAgreement> Agreements);

/// <summary>Rulajul unui acord intr-o perioada: valoarea neta in lei, cantitatea in UM de baza, rabaturile deja acordate si baza pe cote de TVA.</summary>
public sealed record RebateTurnover(decimal NetAmountRon, decimal QtyBase, decimal AlreadyGranted, IReadOnlyList<CreditPeriodBase> Bases);

public sealed record RebateVatDto(int VatRateId, decimal VatPercent, string VatCategoryCode, int? VatExemptionReasonId, decimal BaseAmount, decimal RebateAmount)
{
    /// <summary>TVA-ul rabatului pe cota, rotunjit ca pe nota de reducere (precizia firmei); completat la calcul si la citirea decontului.</summary>
    public decimal VatAmount { get; init; }

    public decimal TotalAmount => RebateAmount + VatAmount;

    /// <summary>Partea cotei din rulaj, in procente; completata la citirea decontului.</summary>
    public decimal? SharePct { get; init; }
}

public sealed record RebateSettlementDto(long Id, int AgreementId, string AgreementCode, string AgreementName, int PartnerId, string PartnerName, RebateBasis Basis,
    DateOnly PeriodFrom, DateOnly PeriodTo, decimal TurnoverNet, decimal TierPct, decimal RebateAmount, decimal AlreadyGranted, decimal ToGrant,
    RebateSettlementStatus Status, DateTime? ApprovedAt, string? ApprovedByName, long? CreditNoteId, string? CreditNoteNumber, byte[] RowVersion,
    IReadOnlyList<RebateVatDto> Vat)
{
    /// <summary>Decontul cu partea fiecarei cote din rulajul pe cote si TVA-ul ei, rotunjit cu precizia firmei ca pe nota de reducere.</summary>
    public RebateSettlementDto WithShares(PrecisionInfo amounts)
    {
        var total = Vat.Sum(v => v.BaseAmount);
        return this with
        {
            Vat = [.. Vat.Select(v => v with
            {
                SharePct = AnalysisMath.Pct(v.BaseAmount, total), VatAmount = InvoiceCalculator.Money(v.RebateAmount * v.VatPercent / 100m, amounts),
            })],
        };
    }
}

/// <summary>Rabatul calculat al unei perioade: masura (valoare sau cantitate), procentul pragului atins, suma si repartizarea pe cote.</summary>
public sealed record RebateComputation(decimal Measure, decimal TierPct, decimal RebateAmount, decimal ToGrant, decimal? NextThreshold, IReadOnlyList<RebateVatDto> Vat);

/// <summary>Accesul la date al rabaturilor (sales.usp_RebateAgreement_*, usp_Rebate_Turnover, usp_RebateAccrual_Write, usp_RebateSettlement_*).</summary>
public interface IRebateStore
{
    Task<IReadOnlyList<RebateAgreementListItem>> ListAsync(int companyId, int? partnerId, RebateAgreementStatus? status, CancellationToken ct);

    Task<RebateAgreementDto?> GetAsync(int companyId, int id, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SaveRebateAgreement agreement, int userId, CancellationToken ct);

    Task<SalesSaved> SetStatusAsync(int companyId, int id, RebateAgreementStatus status, byte[] rowVersion, int userId, CancellationToken ct);

    Task<ActiveRebates> ActiveAsync(int companyId, CancellationToken ct);

    Task<RebateTurnover> TurnoverAsync(int companyId, int agreementId, DateOnly from, DateOnly to, CancellationToken ct);

    Task WriteAccrualAsync(int companyId, int agreementId, RebateAccrualDto accrual, CancellationToken ct);

    /// <summary>Scrie decontul; perioada neincheiata: 52730; al doilea decont al perioadei: 52731.</summary>
    Task<SalesDocumentSaved> CalculateAsync(int companyId, int agreementId, DateOnly from, DateOnly to, DateOnly today, RebateTurnover turnover,
        RebateComputation computed, int userId, CancellationToken ct);

    Task<IReadOnlyList<RebateSettlementDto>> ListSettlementsAsync(int companyId, RebateSettlementStatus? status, int? agreementId, CancellationToken ct);

    Task<RebateSettlementDto?> GetSettlementAsync(int companyId, long id, CancellationToken ct);

    Task<SalesDocumentSaved> ApproveAsync(int companyId, long id, byte[] rowVersion, int userId, CancellationToken ct);

    /// <summary>Leaga nota de decont si intoarce versiunea noua a notei.</summary>
    Task<byte[]> SetCreditNoteAsync(int companyId, long id, long creditNoteId, byte[] rowVersion, CancellationToken ct);
}

/// <summary>Perioadele calendaristice ale unui acord (luna, trimestru, an), taiate la valabilitatea lui.</summary>
public static class RebatePeriods
{
    /// <summary>Perioada care contine ziua; null in afara valabilitatii acordului.</summary>
    public static (DateOnly From, DateOnly To)? Containing(DateOnly day, RebatePeriodKind kind, DateOnly validFrom, DateOnly validTo)
    {
        if (day < validFrom || day > validTo)
        {
            return null;
        }

        var start = kind switch
        {
            RebatePeriodKind.Month => new DateOnly(day.Year, day.Month, 1),
            RebatePeriodKind.Quarter => new DateOnly(day.Year, ((day.Month - 1) / 3 * 3) + 1, 1),
            _ => new DateOnly(day.Year, 1, 1),
        };
        var end = start.AddMonths(kind switch { RebatePeriodKind.Month => 1, RebatePeriodKind.Quarter => 3, _ => 12 }).AddDays(-1);
        return (start < validFrom ? validFrom : start, end > validTo ? validTo : end);
    }

    /// <summary>Perioadele incheiate inainte de ziua data, de la inceputul acordului.</summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> Ended(DateOnly today, RebatePeriodKind kind, DateOnly validFrom, DateOnly validTo)
    {
        var periods = new List<(DateOnly, DateOnly)>();
        var day = validFrom;
        while (day <= validTo && Containing(day, kind, validFrom, validTo) is { } p && p.To < today)
        {
            periods.Add(p);
            day = p.To.AddDays(1);
        }

        return periods;
    }

    /// <summary>Ziua de la care se calculeaza decontul: ziua data a lunii de dupa perioada (V6 3.5).</summary>
    public static DateOnly SettlementDue(DateOnly periodTo, byte settlementDay)
    {
        var next = periodTo.AddDays(1);
        return new DateOnly(next.Year, next.Month, 1).AddMonths(next.Day == 1 ? 0 : 1).AddDays(Math.Clamp((int)settlementDay, 1, 28) - 1);
    }
}

/// <summary>
/// Calculul rabatului unei perioade (V2 3.11, V6 3.5): pragul se atinge pe masura bazei (valoarea neta in lei sau cantitatea), procentul se aplica valorii
/// nete; in trepte (neretroactiv) doar partii de peste fiecare prag. Rabatul de acordat (fara cel deja acordat) se repartizeaza pe cotele de TVA dupa baza.
/// </summary>
public static class RebateCalculator
{
    public static RebateComputation Compute(RebateBasis basis, bool retroactive, IReadOnlyList<DiscountTier> tiers, RebateTurnover turnover,
        PrecisionInfo amounts)
    {
        ArgumentNullException.ThrowIfNull(tiers);
        ArgumentNullException.ThrowIfNull(turnover);
        ArgumentNullException.ThrowIfNull(amounts);
        var (decimals, rounding) = (amounts.AmountDecimals, amounts.Rounding);
        var net = Math.Max(0m, turnover.NetAmountRon);
        var measure = Math.Max(0m, basis == RebateBasis.Quantity ? turnover.QtyBase : turnover.NetAmountRon);
        decimal pct, amount;
        if (retroactive || measure == 0m)
        {
            (pct, _) = DiscountCalculator.Rebate(measure, tiers, true, decimals, rounding);
            amount = PrecisionRounding.Round(net * pct / 100m, decimals, rounding);
        }
        else
        {
            (pct, var stepped) = DiscountCalculator.Rebate(measure, tiers, false, 6, rounding);
            amount = PrecisionRounding.Round(stepped * net / measure, decimals, rounding);
        }

        var toGrant = Math.Max(0m, amount - turnover.AlreadyGranted);
        var parts = CreditCalculator.Split(toGrant, [.. turnover.Bases.Select(b => b.NetAmount)], amounts);
        var vat = turnover.Bases.Select((b, i) => new RebateVatDto(b.VatRateId, b.VatPercent, b.VatCategoryCode.Trim(), b.VatExemptionReasonId, b.NetAmount, parts[i])
        {
            VatAmount = InvoiceCalculator.Money(parts[i] * b.VatPercent / 100m, amounts),
        })
            .Where(v => v.RebateAmount > 0m).ToList();
        var next = tiers.Where(t => t.Threshold > measure).OrderBy(t => t.Threshold).Select(t => (decimal?)t.Threshold).FirstOrDefault();
        return new RebateComputation(measure, pct, amount, vat.Sum(v => v.RebateAmount), next, vat);
    }
}

// ---------- Cereri ----------

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountView)]
public sealed record GetRebateAgreements(int? PartnerId = null, RebateAgreementStatus? Status = null) : IQuery<IReadOnlyList<RebateAgreementListItem>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountView)]
public sealed record GetRebateAgreement(int Id) : IQuery<RebateAgreementDto>;

/// <summary>
/// Acordul de rabat (V2 3.11): antetul, conditiile pe articol (9, 10, 13) si pragurile se scriu impreuna; acordul nou e ciorna. Date invalide: 52117; cod
/// duplicat: 52021; versiune diferita: 52017.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.RebateManage)]
[Audited("Sales.RebateAgreement.Save")]
public sealed record SaveRebateAgreement(int? Id, string Code, string Name, int PartnerId, RebatePeriodKind PeriodKind, RebateBasis Basis, bool IsRetroactive,
    DateOnly ValidFrom, DateOnly ValidTo, string? Notes, IReadOnlyList<DiscountTargetDto>? Targets, IReadOnlyList<DiscountTier> Tiers, byte[]? RowVersion)
    : ICommand<SalesSaved>;

/// <summary>Activeaza (2) sau incheie (3) acordul.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.RebateManage)]
[Audited("Sales.RebateAgreement.SetStatus")]
public sealed record SetRebateAgreementStatus(int Id, RebateAgreementStatus Status, byte[] RowVersion) : ICommand<SalesSaved>;

/// <summary>Jobul zilnic al unei firme, in contextul de sistem: rulajul si rabatul estimat al perioadei curente, pe acordurile active (V2 3.11).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.RebateManage)]
public sealed record AccrueRebates(DateOnly Today) : ICommand<int>;

/// <summary>
/// Jobul deconturilor al unei firme, in contextul de sistem (V6 3.5): perioadele incheiate fara decont, din ziua RebateSettlementDay a lunii de dupa
/// perioada. Publica DecontRabatCalculat.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.RebateSettle)]
public sealed record CalculateRebateSettlements(DateOnly Today) : ICommand<int>;

/// <summary>Decontul unei perioade incheiate, calculat la cerere (fara a astepta jobul). Perioada neincheiata: 52730; decont existent: 52731.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.RebateSettle)]
[Audited("Sales.RebateSettlement.Calculate")]
public sealed record CalculateRebateSettlement(int AgreementId, DateOnly PeriodFrom, DateOnly PeriodTo) : ICommand<SalesDocumentSaved>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountView)]
public sealed record GetRebateSettlements(RebateSettlementStatus? Status = null, int? AgreementId = null) : IQuery<IReadOnlyList<RebateSettlementDto>>;

[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.DiscountView)]
public sealed record GetRebateSettlement(long Id) : IQuery<RebateSettlementDto>;

/// <summary>Aprobarea decontului de catre seful de vanzari (V6 3.5).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.RebateSettle)]
[Audited("Sales.RebateSettlement.Approve")]
public sealed record ApproveRebateSettlement(long Id, byte[] RowVersion) : ICommand<SalesDocumentSaved>;

/// <summary>
/// Nota de reducere FS-RED din decontul aprobat (V6 3.5): o linie pe fiecare cota de TVA, cu perioada decontului ca referinta (BG-14); decontul trece in
/// „Nota emisa”. Nota ramane ciorna si se valideaza ca orice nota de credit.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditNoteEdit)]
[Audited("Sales.CreditNote.Rebate")]
public sealed record CreateRebateCredit(long SettlementId, int ReasonId, string? ReasonNote, byte[] RowVersion, DateOnly? DocDate = null)
    : ICommand<SalesDocumentSaved>;

internal sealed class SaveRebateAgreementValidator : AbstractValidator<SaveRebateAgreement>
{
    public SaveRebateAgreementValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PeriodKind).IsInEnum();
        RuleFor(x => x.Basis).IsInEnum();
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).WithMessage("Sfârșitul valabilității e după început.");
        RuleFor(x => x.Tiers).NotEmpty().WithMessage("Acordul are cel puțin un prag.");
        RuleFor(x => x.Tiers).Must(t => t is null || t.Select(x => x.Threshold).Distinct().Count() == t.Count).WithMessage("Pragurile sunt unice.");
        RuleForEach(x => x.Tiers).Must(t => t.Threshold >= 0m && t.Value is >= 0m and <= 100m).WithMessage("Pragul e de la zero în sus, iar procentul între 0 și 100.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null);
    }
}

internal sealed class CreateRebateCreditValidator : AbstractValidator<CreateRebateCredit>
{
    public CreateRebateCreditValidator()
    {
        RuleFor(x => x.ReasonId).GreaterThan(0);
        RuleFor(x => x.ReasonNote).MaximumLength(500);
        RuleFor(x => x.RowVersion).NotEmpty();
    }
}

internal sealed class GetRebateAgreementsHandler(IRebateStore store, ICurrentContext context)
    : IQueryHandler<GetRebateAgreements, IReadOnlyList<RebateAgreementListItem>>
{
    public Task<IReadOnlyList<RebateAgreementListItem>> Handle(GetRebateAgreements request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.PartnerId, request.Status, cancellationToken);
}

internal sealed class GetRebateAgreementHandler(IRebateStore store, ICurrentContext context) : IQueryHandler<GetRebateAgreement, RebateAgreementDto>
{
    public async Task<RebateAgreementDto> Handle(GetRebateAgreement request, CancellationToken cancellationToken) =>
        await store.GetAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
        ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Acordul de rabat nu există.");
}

internal sealed class SaveRebateAgreementHandler(IRebateStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveRebateAgreement, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveRebateAgreement request, CancellationToken cancellationToken)
    {
        var saved = await store.SaveAsync(context.CompanyId, request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.RebateAgreement", saved.Id, new
        {
            request.Code, request.PartnerId, request.PeriodKind, request.Basis, request.IsRetroactive, request.ValidFrom, request.ValidTo, request.Tiers,
        });
        return saved;
    }
}

internal sealed class SetRebateAgreementStatusHandler(IRebateStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetRebateAgreementStatus, SalesSaved>
{
    public async Task<SalesSaved> Handle(SetRebateAgreementStatus request, CancellationToken cancellationToken)
    {
        var saved = await store.SetStatusAsync(context.CompanyId, request.Id, request.Status, request.RowVersion, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.RebateAgreement", saved.Id, new { Status = request.Status.ToString() });
        return saved;
    }
}

internal sealed class AccrueRebatesHandler(IRebateStore store, IPrecisionService precision, ICurrentContext context) : ICommandHandler<AccrueRebates, int>
{
    public async Task<int> Handle(AccrueRebates request, CancellationToken cancellationToken)
    {
        var active = await store.ActiveAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var written = 0;
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        foreach (var a in active.Agreements)
        {
            if (RebatePeriods.Containing(request.Today, a.PeriodKind, a.ValidFrom, a.ValidTo) is not { } period)
            {
                continue;
            }

            var turnover = await store.TurnoverAsync(context.CompanyId, a.Id, period.From, period.To, cancellationToken).ConfigureAwait(false);
            var c = RebateCalculator.Compute(a.Basis, a.IsRetroactive, a.Tiers, turnover, amounts);
            await store.WriteAccrualAsync(context.CompanyId, a.Id,
                new RebateAccrualDto(period.From, period.To, request.Today, c.Measure, c.TierPct, c.RebateAmount, c.NextThreshold), cancellationToken)
                .ConfigureAwait(false);
            written++;
        }

        return written;
    }
}

/// <summary>Calculul si scrierea unui decont, comun jobului si cererii directe.</summary>
public sealed class RebateSettler(IRebateStore store, IOutbox outbox, IPrecisionService precision, ICurrentContext context)
{
    public async Task<SalesDocumentSaved> SettleAsync(int agreementId, int partnerId, RebateBasis basis, bool retroactive, IReadOnlyList<DiscountTier> tiers,
        DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        var turnover = await store.TurnoverAsync(context.CompanyId, agreementId, from, to, ct).ConfigureAwait(false);
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, ct).ConfigureAwait(false);
        var computed = RebateCalculator.Compute(basis, retroactive, tiers, turnover, amounts);
        var saved = await store.CalculateAsync(context.CompanyId, agreementId, from, to, today, turnover, computed, context.UserId, ct).ConfigureAwait(false);
        await outbox.EnqueueAsync(new DecontRabatCalculat(saved.Id, agreementId, partnerId, from, to, computed.ToGrant)
        {
            CompanyId = context.CompanyId, CorrelationId = context.CorrelationId,
        }, ct).ConfigureAwait(false);
        return saved;
    }
}

internal sealed class CalculateRebateSettlementsHandler(IRebateStore store, RebateSettler settler, ICurrentContext context)
    : ICommandHandler<CalculateRebateSettlements, int>
{
    public async Task<int> Handle(CalculateRebateSettlements request, CancellationToken cancellationToken)
    {
        var active = await store.ActiveAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        var count = 0;
        foreach (var a in active.Agreements)
        {
            foreach (var (from, to) in RebatePeriods.Ended(request.Today, a.PeriodKind, a.ValidFrom, a.ValidTo))
            {
                if (a.SettledPeriods.Contains(from) || request.Today < RebatePeriods.SettlementDue(to, active.SettlementDay))
                {
                    continue;
                }

                await settler.SettleAsync(a.Id, a.PartnerId, a.Basis, a.IsRetroactive, a.Tiers, from, to, request.Today, cancellationToken).ConfigureAwait(false);
                count++;
            }
        }

        return count;
    }
}

internal sealed class CalculateRebateSettlementHandler(IRebateStore store, RebateSettler settler, ICurrentContext context, IAuditScope audit, TimeProvider time)
    : ICommandHandler<CalculateRebateSettlement, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CalculateRebateSettlement request, CancellationToken cancellationToken)
    {
        var a = await store.GetAsync(context.CompanyId, request.AgreementId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Acordul de rabat nu există.");
        if (RebatePeriods.Containing(request.PeriodFrom, a.PeriodKind, a.ValidFrom, a.ValidTo) is not { } period || period.From != request.PeriodFrom
            || period.To != request.PeriodTo)
        {
            throw new ErpException(ErpErrorKind.Validation, "SALES_REBATE_INVALID", "Perioada nu este o perioadă a acordului.");
        }

        var saved = await settler.SettleAsync(a.Id, a.PartnerId, a.Basis, a.IsRetroactive, a.Tiers, period.From, period.To, SalesDays.Today(time), cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Sales.RebateSettlement", saved.Id, new { a.Code, request.PeriodFrom, request.PeriodTo });
        return saved;
    }
}

internal sealed class GetRebateSettlementsHandler(IRebateStore store, ICurrentContext context)
    : IQueryHandler<GetRebateSettlements, IReadOnlyList<RebateSettlementDto>>
{
    public Task<IReadOnlyList<RebateSettlementDto>> Handle(GetRebateSettlements request, CancellationToken cancellationToken) =>
        store.ListSettlementsAsync(context.CompanyId, request.Status, request.AgreementId, cancellationToken);
}

internal sealed class GetRebateSettlementHandler(IRebateStore store, IPrecisionService precision, ICurrentContext context)
    : IQueryHandler<GetRebateSettlement, RebateSettlementDto>
{
    public async Task<RebateSettlementDto> Handle(GetRebateSettlement request, CancellationToken cancellationToken)
    {
        var settlement = await store.GetSettlementAsync(context.CompanyId, request.Id, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Decontul de rabat nu există.");
        var amounts = await precision.ResolveAsync(context.CompanyId, null, null, cancellationToken).ConfigureAwait(false);
        return settlement.WithShares(amounts);
    }
}

internal sealed class ApproveRebateSettlementHandler(IRebateStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<ApproveRebateSettlement, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(ApproveRebateSettlement request, CancellationToken cancellationToken)
    {
        var saved = await store.ApproveAsync(context.CompanyId, request.Id, request.RowVersion, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.RebateSettlement", saved.Id, new { Approved = true });
        return saved;
    }
}

internal sealed class CreateRebateCreditHandler(IRebateStore store, CreditNoteBuilder builder, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<CreateRebateCredit, SalesDocumentSaved>
{
    public async Task<SalesDocumentSaved> Handle(CreateRebateCredit request, CancellationToken cancellationToken)
    {
        var s = await store.GetSettlementAsync(context.CompanyId, request.SettlementId, cancellationToken).ConfigureAwait(false)
            ?? throw new ErpException(ErpErrorKind.NotFound, "SALES_NOT_FOUND", "Decontul de rabat nu există.");
        if (s.Status != RebateSettlementStatus.Approved)
        {
            throw new ErpException(ErpErrorKind.Conflict, "SALES_REBATE_ALREADY_SETTLED", "Nota de reducere se emite o singură dată, din decontul aprobat.");
        }

        var written = await builder.RebateAsync(s, request.ReasonId, request.ReasonNote, request.DocDate, cancellationToken).ConfigureAwait(false);
        var rowVersion = await store.SetCreditNoteAsync(context.CompanyId, s.Id, written.Id, request.RowVersion, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Invoice", written.Id, new { CreditNote = true, Rebate = s.ToGrant, s.AgreementCode, s.PeriodFrom, s.PeriodTo, request.ReasonId });
        return new SalesDocumentSaved(written.Id, rowVersion, []);
    }
}
