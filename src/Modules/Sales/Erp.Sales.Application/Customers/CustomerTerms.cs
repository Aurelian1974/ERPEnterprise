using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Customers;

/// <summary>
/// Conditiile clientului in firma (V1 3.4), salvate si efective (precedenta client -> grupa -> firma), pentru tab-ul Vanzari din fisa partenerului.
/// Clientul fara rand primeste valorile implicite si RowVersion gol (nu se scrie nimic pana la prima salvare).
/// </summary>
public sealed record CustomerTermsDetail(int PartnerId, string PartnerName, string? FiscalCode, bool IsCustomer, byte PartnerType, int? CustomerGroupId,
    int? SalesChannelId, int? PriceListId, string CurrencyCode, short? PaymentTermDays, int? PaymentMethodId, decimal? CreditLimitAmount,
    CreditCheckMode? CreditCheckMode, short? OverdueBlockDays, bool CashOnly, int? PayerPartnerId, int? SalesAgentId, int? SalesZoneId, int? ShippingMethodId,
    int? DefaultWarehouseId, InvoiceGrouping InvoiceGrouping, bool RequiresCustomerOrderRef, bool RequiresCustomerItemCodes, bool PrintCustomerNames,
    bool PrintValuesOnDeliveryNote, bool AllowPartialDelivery, byte ReservationPriority, decimal? RequiredAdvancePct, byte? ConsignmentReportFrequency,
    string? Incoterm, string? IncotermPlace, string? TransportModeCode, string? TransactionNatureCode, int? DefaultQuoteTransactionTypeId,
    int? DefaultOrderTransactionTypeId, int? DefaultDeliveryTransactionTypeId, int? DefaultInvoiceTransactionTypeId, int? ReturnPolicyId,
    bool? EmailOnValidation, string? InvoiceEmail, bool IsBlocked, string? BlockReason, string? Notes, byte[]? RowVersion, int? GroupPriceListId,
    short EffectivePaymentTermDays, int? EffectivePaymentMethodId, CreditCheckMode EffectiveCreditCheckMode, short EffectiveOverdueBlockDays,
    short MaxPaymentTermDays, string? InvoiceSplitDays = null, int? PaymentScheduleTemplateId = null);

/// <summary>Un client din lista conditiilor salvate in firma.</summary>
public sealed record CustomerTermsListItem(int PartnerId, string PartnerCode, string PartnerName, string? FiscalCode, int CustomerGroupId, string CustomerGroupName,
    int? SalesChannelId, int? SalesAgentId, string? SalesAgentName, int? SalesZoneId, string CurrencyCode, short? PaymentTermDays, decimal? CreditLimitAmount,
    CreditCheckMode? CreditCheckMode, bool CashOnly, int? PayerPartnerId, bool IsBlocked, string? BlockReason, byte[] RowVersion);

public interface ICustomerTermsStore
{
    Task<CustomerTermsDetail> GetAsync(int companyId, int partnerId, CancellationToken ct);

    Task<IReadOnlyList<CustomerTermsListItem>> ListAsync(int companyId, bool onlyBlocked, int? agentId, int userId, DateOnly onDate, CancellationToken ct);

    /// <summary>Din clientii dati, cei vizibili utilizatorului (V1 3.7) care nu au limita de credit in conditii.</summary>
    Task<IReadOnlyList<int>> WithoutLimitAsync(int companyId, IReadOnlyCollection<int> partnerIds, int userId, DateOnly onDate, CancellationToken ct);

    Task<SalesSaved> SaveAsync(int companyId, SaveCustomerTerms terms, DateOnly today, int userId, CancellationToken ct);
}

/// <summary>Conditiile unui client in firma curenta.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsView)]
public sealed record GetCustomerTerms(int PartnerId) : IQuery<CustomerTermsDetail>;

/// <summary>Clientii cu conditii salvate in firma curenta (optional doar cei blocati sau doar ai unui agent).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsView)]
public sealed record GetCustomerTermsList(bool OnlyBlocked = false, int? AgentId = null) : IQuery<IReadOnlyList<CustomerTermsListItem>>;

/// <summary>
/// Limitele de credit ramase pe fisa partenerului (Nucleu, pana la 17.12.2026), pentru clientii fara limita in conditii. Nu se copiaza automat:
/// utilizatorul completeaza limita in conditiile clientului, iar clientul iese din lista.
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsManage)]
public sealed record GetFormerCreditLimits : IQuery<IReadOnlyList<FormerCreditLimit>>;

/// <summary>
/// Salveaza conditiile clientului (RowVersion gol = prima salvare). Blocarea si deblocarea cer Sales.Customer.Block; blocarea cere motiv (52013).
/// Agentul principal se scrie si in portofoliu (V1 3.7). Avertizare cand termenul de plata trece de pragul firmei (Legea 72/2013).
/// </summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsManage)]
[Audited("Sales.CustomerTerms.Save")]
public sealed record SaveCustomerTerms(int PartnerId, int CustomerGroupId, int? SalesChannelId, string CurrencyCode, short? PaymentTermDays, int? PaymentMethodId,
    decimal? CreditLimitAmount, CreditCheckMode? CreditCheckMode, short? OverdueBlockDays, bool CashOnly, int? PayerPartnerId, int? SalesAgentId, int? SalesZoneId,
    int? ShippingMethodId, int? DefaultWarehouseId, InvoiceGrouping InvoiceGrouping, bool RequiresCustomerOrderRef, bool RequiresCustomerItemCodes,
    bool PrintCustomerNames, bool PrintValuesOnDeliveryNote, bool AllowPartialDelivery, byte ReservationPriority, decimal? RequiredAdvancePct,
    byte? ConsignmentReportFrequency, string? Incoterm, string? IncotermPlace, string? TransportModeCode, string? TransactionNatureCode,
    int? DefaultQuoteTransactionTypeId, int? DefaultOrderTransactionTypeId, int? DefaultDeliveryTransactionTypeId, int? DefaultInvoiceTransactionTypeId,
    bool? EmailOnValidation, string? InvoiceEmail, bool IsBlocked, string? BlockReason, string? Notes, byte[]? RowVersion, string? InvoiceSplitDays = null,
    int? PaymentScheduleTemplateId = null) : ICommand<SalesSavedWithWarnings>;

internal sealed class SaveCustomerTermsValidator : AbstractValidator<SaveCustomerTerms>
{
    public SaveCustomerTermsValidator()
    {
        RuleFor(x => x.PartnerId).GreaterThan(0).WithMessage("Alegeți clientul.");
        RuleFor(x => x.CustomerGroupId).GreaterThan(0).WithMessage("Alegeți grupa comercială.");
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3).WithMessage("Alegeți moneda clientului.");
        RuleFor(x => x.PaymentTermDays).InclusiveBetween((short)0, (short)365).When(x => x.PaymentTermDays is not null)
            .WithMessage("Termenul de plată este între 0 și 365 de zile.");
        RuleFor(x => x.CreditLimitAmount).GreaterThanOrEqualTo(0m).When(x => x.CreditLimitAmount is not null).WithMessage("Limita de credit nu poate fi negativă.");
        RuleFor(x => x.CreditCheckMode).IsInEnum().When(x => x.CreditCheckMode is not null).WithMessage("Alegeți modul de verificare a creditului.");
        RuleFor(x => x.OverdueBlockDays).GreaterThanOrEqualTo((short)0).When(x => x.OverdueBlockDays is not null).WithMessage("Pragul restanțelor nu poate fi negativ.");
        RuleFor(x => x.PayerPartnerId).NotEqual(x => x.PartnerId).When(x => x.PayerPartnerId is not null).WithMessage("Plătitorul este alt client.");
        RuleFor(x => x.InvoiceGrouping).IsInEnum().WithMessage("Alegeți gruparea facturilor.");
        RuleFor(x => x.InvoiceSplitDays).MaximumLength(20)
            .Must(v => string.IsNullOrWhiteSpace(v) || v.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
                .All(d => int.TryParse(d, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 27))
            .WithMessage("Zilele de împărțire a lunii sunt numere între 1 și 27, separate prin virgulă (de exemplu 10,20).");
        RuleFor(x => x.ReservationPriority).InclusiveBetween((byte)1, (byte)9).WithMessage("Prioritatea rezervărilor este între 1 și 9.");
        RuleFor(x => x.RequiredAdvancePct).InclusiveBetween(0m, 100m).When(x => x.RequiredAdvancePct is not null).WithMessage("Avansul cerut este între 0 și 100%.");
        RuleFor(x => x.ConsignmentReportFrequency).InclusiveBetween((byte)1, (byte)2).When(x => x.ConsignmentReportFrequency is not null)
            .WithMessage("Raportarea consignației este săptămânală sau lunară.");
        RuleFor(x => x.Incoterm).Length(3).When(x => !string.IsNullOrEmpty(x.Incoterm)).WithMessage("Incoterm are 3 litere.");
        RuleFor(x => x.InvoiceEmail).Must(EmailAddresses.IsValid).WithMessage("Adresa de email nu este validă.")
            .MaximumLength(200).WithMessage("Adresa de email are cel mult 200 de caractere.").When(x => !string.IsNullOrWhiteSpace(x.InvoiceEmail));
        RuleFor(x => x.BlockReason).NotEmpty().When(x => x.IsBlocked).WithMessage("Motivul blocării este obligatoriu.");
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

internal sealed class GetCustomerTermsHandler(ICustomerTermsStore store, ICurrentContext context) : IQueryHandler<GetCustomerTerms, CustomerTermsDetail>
{
    public Task<CustomerTermsDetail> Handle(GetCustomerTerms request, CancellationToken cancellationToken) =>
        store.GetAsync(context.CompanyId, request.PartnerId, cancellationToken);
}

internal sealed class GetCustomerTermsListHandler(ICustomerTermsStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetCustomerTermsList, IReadOnlyList<CustomerTermsListItem>>
{
    // Vizibilitatea pe portofoliu (V1 3.7) se aplica in procedura, dupa utilizatorul curent.
    public Task<IReadOnlyList<CustomerTermsListItem>> Handle(GetCustomerTermsList request, CancellationToken cancellationToken) =>
        store.ListAsync(context.CompanyId, request.OnlyBlocked, request.AgentId, context.UserId, SalesDays.Today(time), cancellationToken);
}

internal sealed class GetFormerCreditLimitsHandler(IFormerCreditLimits former, ICustomerTermsStore store, ICurrentContext context, TimeProvider time)
    : IQueryHandler<GetFormerCreditLimits, IReadOnlyList<FormerCreditLimit>>
{
    public async Task<IReadOnlyList<FormerCreditLimit>> Handle(GetFormerCreditLimits request, CancellationToken cancellationToken)
    {
        var limits = await former.ListAsync(context.CompanyId, cancellationToken).ConfigureAwait(false);
        if (limits.Count == 0)
        {
            return limits;
        }

        var open = (await store.WithoutLimitAsync(context.CompanyId, [.. limits.Select(l => l.PartnerId)], context.UserId, SalesDays.Today(time),
            cancellationToken).ConfigureAwait(false)).ToHashSet();
        return [.. limits.Where(l => open.Contains(l.PartnerId))];
    }
}

internal sealed class SaveCustomerTermsHandler(ICustomerTermsStore store, IWarehouseLookup warehouses, ICurrentContext context, IAuditScope audit, IOutbox outbox,
    TimeProvider time) : ICommandHandler<SaveCustomerTerms, SalesSavedWithWarnings>
{
    public async Task<SalesSavedWithWarnings> Handle(SaveCustomerTerms request, CancellationToken cancellationToken)
    {
        var before = await store.GetAsync(context.CompanyId, request.PartnerId, cancellationToken).ConfigureAwait(false);

        // Blocarea si deblocarea sunt un drept separat (V1 3.4 si 8): se schimba doar cu Sales.Customer.Block.
        if (before.IsBlocked != request.IsBlocked && !context.HasPermission(SalesPermissions.CustomerBlock))
        {
            throw new ErpException(ErpErrorKind.Forbidden, CoreErrorCodes.Forbidden, "Blocarea sau deblocarea clientului cere dreptul Sales.Customer.Block.");
        }

        await SalesWarehouses.EnsureAsync(warehouses, request.DefaultWarehouseId, context.CompanyId, "Gestiunea de livrare a clientului", cancellationToken)
            .ConfigureAwait(false);

        var terms = request with
        {
            CurrencyCode = request.CurrencyCode.Trim().ToUpperInvariant(),
            Incoterm = string.IsNullOrWhiteSpace(request.Incoterm) ? null : request.Incoterm.Trim().ToUpperInvariant(),
            InvoiceEmail = string.IsNullOrWhiteSpace(request.InvoiceEmail) ? null : request.InvoiceEmail.Trim(),
            BlockReason = request.IsBlocked ? request.BlockReason?.Trim() : null,
            // Clientul „doar cu plata pe loc” primeste termen 0 (V1 3.4).
            PaymentTermDays = request.CashOnly ? (short)0 : request.PaymentTermDays,
        };
        var saved = await store.SaveAsync(context.CompanyId, terms, SalesDays.Today(time), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.CustomerTerms", saved.Id, new { Before = before with { RowVersion = null }, After = terms with { RowVersion = null } });

        await outbox.EnqueueAsync(new ConditiiClientModificate(terms.PartnerId, terms.CustomerGroupId, before.PriceListId, terms.PaymentTermDays,
            terms.CreditLimitAmount, terms.SalesAgentId, terms.IsBlocked) { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId },
            cancellationToken).ConfigureAwait(false);
        if (before.IsBlocked != terms.IsBlocked)
        {
            await outbox.EnqueueAsync(new ClientBlocat(terms.PartnerId, terms.IsBlocked, terms.BlockReason)
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        if (before.SalesAgentId != terms.SalesAgentId && terms.SalesAgentId is { } agentId)
        {
            await outbox.EnqueueAsync(new PortofoliuAgentModificat(agentId, terms.PartnerId, null, null, SalesDays.Today(time))
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        var warnings = new List<string>();
        var effectiveTerm = terms.PaymentTermDays ?? before.EffectivePaymentTermDays;
        if (terms.PaymentTermDays is not null && effectiveTerm > before.MaxPaymentTermDays)
        {
            warnings.Add($"Termenul de plată de {effectiveTerm} de zile depășește {before.MaxPaymentTermDays} de zile: trebuie stabilit expres în contract (Legea 72/2013).");
        }

        return new SalesSavedWithWarnings(saved.Id, saved.RowVersion, warnings);
    }
}

/// <summary>
/// Blocarea clientului la vanzare pe un document nou: cea din conditiile firmei sau cea de pe fisa partenerului, comuna tuturor firmelor
/// (Nucleu, 02.01, 6). Conditiile salvate raman numai cu blocarea firmei.
/// </summary>
internal static class CustomerBlocks
{
    /// <returns>Blocat sau nu si motivul; blocarea firmei trece inainte.</returns>
    public static async Task<(bool IsBlocked, string? Reason)> ResolveAsync(IMasterDataBlockCheck blocks, CustomerTermsDetail terms, CancellationToken ct)
    {
        if (terms.IsBlocked)
        {
            return (true, terms.BlockReason);
        }

        var reason = await blocks.GetPartnerBlockAsync(terms.PartnerId, BlockPurpose.Sales, ct).ConfigureAwait(false);
        return (reason is not null, reason);
    }
}

/// <summary>Conditiile efective pentru celelalte parti (V3–V6), fara verificarea drepturilor utilizatorului.</summary>
public sealed class CustomerTermsProvider(ICustomerTermsStore store, IMasterDataBlockCheck blocks) : ICustomerTermsProvider
{
    public async Task<EffectiveCustomerTerms> GetEffectiveAsync(int companyId, int partnerId, CancellationToken ct)
    {
        var t = await store.GetAsync(companyId, partnerId, ct).ConfigureAwait(false);
        var (isBlocked, blockReason) = await CustomerBlocks.ResolveAsync(blocks, t, ct).ConfigureAwait(false);
        return new EffectiveCustomerTerms(t.PartnerId, t.RowVersion is not null, t.CustomerGroupId, t.PriceListId ?? t.GroupPriceListId, t.CurrencyCode,
            t.EffectivePaymentTermDays, t.EffectivePaymentMethodId, t.CreditLimitAmount, t.EffectiveCreditCheckMode, t.EffectiveOverdueBlockDays, t.CashOnly,
            t.PayerPartnerId, t.SalesAgentId, t.SalesZoneId, t.ShippingMethodId, t.DefaultWarehouseId, t.InvoiceGrouping, t.RequiresCustomerOrderRef,
            t.RequiresCustomerItemCodes, t.AllowPartialDelivery, isBlocked, blockReason);
    }
}
