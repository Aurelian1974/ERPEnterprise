using Erp.Core.Contracts;
using Erp.Finance.Contracts.Settlement;
using Erp.Sales.Application.Customers;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Credit;

/// <summary>Vizibilitatea utilizatorului in firma (V1 3.7): scopul, agentul lui si daca vede clientul cerut.</summary>
public sealed record SalesVisibility(SalesDataScope Scope, int? AgentId, bool SeesPartner);

/// <summary>Partea din expunere care sta in vanzari: avizele nefacturate si restul comenzilor confirmate, in lei cu TVA.</summary>
public sealed record SalesOpenAmounts(decimal UninvoicedDeliveriesRon, decimal OpenOrdersRon);

/// <summary>O deblocare unica a creditului, cu starea ei.</summary>
public sealed record CreditReleaseDto(long Id, int PartnerId, string PartnerName, string? DocumentType, long? DocumentId, string? DocumentRef, decimal Amount,
    DateTime ValidUntil, int ReasonCodeId, string ReasonCode, string? Note, int GrantedBy, string GrantedByName, DateTime GrantedAt, DateTime? ConsumedAt,
    string? ConsumedDocumentType, long? ConsumedDocumentId, DateTime? RevokedAt, CreditReleaseState State);

public interface ISalesCreditStore
{
    Task<SalesVisibility> GetVisibilityAsync(int companyId, int userId, DateOnly onDate, int? partnerId, CancellationToken ct);

    Task<SalesOpenAmounts> GetOpenAmountsAsync(int companyId, int partnerId, CancellationToken ct);

    Task<long> GrantAsync(int companyId, GrantCreditRelease release, DateTime validUntil, int userId, CancellationToken ct);

    Task<int> RevokeAsync(int companyId, long id, string? note, int userId, CancellationToken ct);

    Task<IReadOnlyList<CreditReleaseDto>> ListAsync(int companyId, int? partnerId, bool onlyOpen, DateTime now, int userId, DateOnly onDate, CancellationToken ct);

    Task<long?> FindReleaseAsync(int companyId, int partnerId, string documentType, long documentId, decimal amount, DateTime now, bool consume, CancellationToken ct);
}

/// <summary>Expunerea clientului (sold F3, avize nefacturate, comenzi deschise) cu limita si modul efectiv; agentii o vad doar pe portofoliul lor.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditViewExposure)]
public sealed record GetCustomerExposure(int PartnerId) : IQuery<CreditExposure>;

/// <summary>Deblocarile creditului din firma (pe portofoliul vizibil), optional ale unui client sau doar cele deschise.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditViewExposure)]
public sealed record GetCreditReleases(int? PartnerId = null, bool OnlyOpen = false) : IQuery<IReadOnlyList<CreditReleaseDto>>;

/// <summary>
/// Acorda o deblocare unica (V1 4.3): pe un document anume sau pe client, pentru o suma, valabila CreditReleaseValidHours ore (implicit 48), cu motiv
/// de tipul 5. Deblocarea nu schimba limita; se consuma la prima validare care o foloseste.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditRelease)]
[Audited("Sales.CreditRelease.Grant")]
public sealed record GrantCreditRelease(int PartnerId, decimal Amount, int ReasonCodeId, string? Note, string? DocumentType = null, long? DocumentId = null,
    string? DocumentRef = null) : ICommand<long>;

/// <summary>Revoca o deblocare neconsumata.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CreditRelease)]
[Audited("Sales.CreditRelease.Revoke")]
public sealed record RevokeCreditRelease(long Id, string? Note) : ICommand<long>;

internal sealed class GrantCreditReleaseValidator : AbstractValidator<GrantCreditRelease>
{
    public GrantCreditReleaseValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți clientul.");
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Suma deblocării este pozitivă.");
        RuleFor(x => x.ReasonCodeId).GreaterThan(0).WithMessage("Alegeți motivul deblocării.");
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.DocumentId).NotNull().When(x => !string.IsNullOrWhiteSpace(x.DocumentType)).WithMessage("Alegeți documentul deblocat.");
        RuleFor(x => x.DocumentType).NotEmpty().When(x => x.DocumentId is not null).WithMessage("Alegeți tipul documentului deblocat.");
    }
}

internal sealed class GetCustomerExposureHandler(ICreditCheck credit, ISalesCreditStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetCustomerExposure, CreditExposure>
{
    public async Task<CreditExposure> Handle(GetCustomerExposure request, CancellationToken cancellationToken)
    {
        await SalesVisibilityGuard.EnsureSeesAsync(store, context, request.PartnerId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false);
        return await credit.GetExposureAsync(context.CompanyId, request.PartnerId, 0m, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class GetCreditReleasesHandler(ISalesCreditStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetCreditReleases, IReadOnlyList<CreditReleaseDto>>
{
    public Task<IReadOnlyList<CreditReleaseDto>> Handle(GetCreditReleases request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.PartnerId, request.OnlyOpen, time.GetUtcNow().UtcDateTime, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GrantCreditReleaseHandler(ISalesCreditStore store, ISalesSettingsStore settings, ICurrentContext context, IAuditScope audit, IOutbox outbox,
    TimeProvider time, ISalesExceptionWriter? exceptions = null) : ICommandHandler<GrantCreditRelease, long>
{
    public async Task<long> Handle(GrantCreditRelease request, CancellationToken cancellationToken)
    {
        await SalesVisibilityGuard.EnsureSeesAsync(store, context, request.PartnerId, SalesDays.Today(time), cancellationToken).ConfigureAwait(false);
        var hours = (await settings.GetAsync(context.CompanyId, cancellationToken).ConfigureAwait(false)).CreditReleaseValidHours;
        var validUntil = time.GetUtcNow().UtcDateTime.AddHours(hours);
        validUntil = validUntil.AddTicks(-(validUntil.Ticks % TimeSpan.TicksPerSecond));
        var release = request with { Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim() };
        var id = await store.GrantAsync(context.CompanyId, release, validUntil, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CreditRelease", id, new { release, ValidUntil = validUntil });
        var reason = (await store.ListAsync(context.CompanyId, release.PartnerId, false, time.GetUtcNow().UtcDateTime, context.UserId, SalesDays.Today(time),
            cancellationToken).ConfigureAwait(false)).Single(r => r.Id == id).ReasonCode;
        await outbox.EnqueueAsync(new DeblocareCreditAcordata(release.PartnerId, release.DocumentRef, release.Amount, validUntil, reason, context.UserId, false)
            { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        if (exceptions is not null)
        {
            // Jurnalul de exceptii (V7 3.7): deblocarea de credit, pe documentul ei sau pe deblocare.
            await exceptions.WriteAsync(new SalesExceptionDto(context.CompanyId, SalesExceptionCodes.CreditRelease, release.DocumentType ?? "Sales.CreditRelease",
                release.DocumentId ?? id, null, release.PartnerId, null, release.Amount, null, context.UserId, context.UserId,
                release.Note is null ? reason : $"{reason}: {release.Note}"), cancellationToken).ConfigureAwait(false);
        }

        return id;
    }
}

internal sealed class RevokeCreditReleaseHandler(ISalesCreditStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<RevokeCreditRelease, long>
{
    public async Task<long> Handle(RevokeCreditRelease request, CancellationToken cancellationToken)
    {
        var partnerId = await store.RevokeAsync(context.CompanyId, request.Id, request.Note, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CreditRelease", request.Id, new { Revoked = true, partnerId, request.Note });
        return request.Id;
    }
}

/// <summary>Un agent cu scop 2 sau 3 lucreaza doar cu clientii portofoliului (echipei) lui (V1 3.7): altfel 403.</summary>
internal static class SalesVisibilityGuard
{
    public static async Task EnsureSeesAsync(ISalesCreditStore store, ICurrentContext context, int partnerId, DateOnly today, CancellationToken ct)
    {
        var visibility = await store.GetVisibilityAsync(context.CompanyId, context.UserId, today, partnerId, ct).ConfigureAwait(false);
        if (!visibility.SeesPartner)
        {
            throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Clientul nu este în portofoliul dumneavoastră.");
        }
    }
}

/// <summary>
/// Expunerea clientului pentru limita de credit a Nucleului (02.01, 6): aceeasi expunere ca la verificarea creditului (V1 4.3), fara document curent
/// (pe acela il adauga Nucleul).
/// </summary>
public sealed class SalesPartnerExposure(ICreditCheck credit) : IPartnerExposureProvider
{
    public async Task<decimal> GetExposureAsync(int companyId, int partnerId, CancellationToken ct) =>
        (await credit.GetExposureAsync(companyId, partnerId, 0m, ct).ConfigureAwait(false)).TotalRon;
}

/// <summary>
/// Verificarea creditului (V1 4.3). Clientul blocat se opreste mereu (52004). In punctele bifate in setari, cu modul efectiv: limita depasita (52005)
/// sau o factura restanta peste prag (52006) dau avertizare (modul 1) sau oprire (modul 2), afara de cazul in care o deblocare valabila acopera documentul.
/// </summary>
public sealed class CreditCheckService(ICustomerTermsStore terms, ISalesSettingsStore settings, ISalesCreditStore store, IPartnerBalanceQueries balances,
    TimeProvider time) : ICreditCheck
{
    public async Task<CreditExposure> GetExposureAsync(int companyId, int partnerId, decimal currentDocumentRon, CancellationToken ct)
    {
        var t = await terms.GetAsync(companyId, partnerId, ct).ConfigureAwait(false);
        var s = await settings.GetAsync(companyId, ct).ConfigureAwait(false);
        var balance = (await balances.GetBalanceAsync(companyId, partnerId, PartnerRole.Customer, SalesDays.Today(time), ct).ConfigureAwait(false))
            .Where(b => b.Role == PartnerRole.Customer).ToList();
        var open = await store.GetOpenAmountsAsync(companyId, partnerId, ct).ConfigureAwait(false);
        var orders = s.CreditExposureIncludesOrders ? open.OpenOrdersRon : 0m;
        var balanceRon = balance.Sum(b => b.BalanceRon);
        return new CreditExposure(partnerId, balanceRon, balance.Sum(b => b.OverdueRon), balance.Count == 0 ? 0 : balance.Max(b => b.MaxOverdueDays),
            open.UninvoicedDeliveriesRon, orders, currentDocumentRon, balanceRon + open.UninvoicedDeliveriesRon + orders + currentDocumentRon, t.CreditLimitAmount,
            t.EffectiveCreditCheckMode, t.EffectiveOverdueBlockDays, t.IsBlocked, t.BlockReason);
    }

    public async Task<CreditCheckResult> CheckAsync(int companyId, CreditCheckRequest request, CancellationToken ct)
    {
        var exposure = await GetExposureAsync(companyId, request.PartnerId, request.AmountAlreadyInExposure ? 0m : request.DocumentAmountRon, ct).ConfigureAwait(false);
        if (exposure.IsBlocked)
        {
            return new CreditCheckResult(CreditCheckOutcome.Hold, exposure, [$"Clientul este blocat: {exposure.BlockReason}"], "SALES_CUSTOMER_BLOCKED", null);
        }

        var s = await settings.GetAsync(companyId, ct).ConfigureAwait(false);
        if (exposure.Mode == CreditCheckMode.None || (s.CreditCheckPoints & request.Point) == 0)
        {
            return new CreditCheckResult(CreditCheckOutcome.Passed, exposure, [], null, null);
        }

        var reasons = new List<string>();
        string? code = null;
        if (exposure.CreditLimitAmount is { } limit && exposure.TotalRon > limit)
        {
            reasons.Add(string.Create(System.Globalization.CultureInfo.GetCultureInfo("ro-RO"), $"Expunerea de {exposure.TotalRon:N2} lei depășește limita de credit de {limit:N2} lei."));
            code = "SALES_CREDIT_LIMIT_EXCEEDED";
        }

        if (exposure.OverdueBlockDays > 0 && exposure.MaxOverdueDays > exposure.OverdueBlockDays)
        {
            reasons.Add($"Clientul are o factură restantă de {exposure.MaxOverdueDays} de zile (pragul este {exposure.OverdueBlockDays}).");
            code ??= "SALES_CREDIT_OVERDUE";
        }

        if (reasons.Count == 0)
        {
            return new CreditCheckResult(CreditCheckOutcome.Passed, exposure, [], null, null);
        }

        if (exposure.Mode == CreditCheckMode.Warn)
        {
            return new CreditCheckResult(CreditCheckOutcome.Warning, exposure, reasons, null, null);
        }

        var release = await store.FindReleaseAsync(companyId, request.PartnerId, request.DocumentType, request.DocumentId, request.DocumentAmountRon,
            time.GetUtcNow().UtcDateTime, request.ConsumeRelease, ct).ConfigureAwait(false);
        return release is { } id
            ? new CreditCheckResult(CreditCheckOutcome.Passed, exposure, reasons, null, id)
            : new CreditCheckResult(CreditCheckOutcome.Hold, exposure, reasons, code, null);
    }
}
