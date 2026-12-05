using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Nomenclatures;
using Erp.Sales.Application.Settings;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.Settings;

/// <summary>Setarile de vanzari ale firmei prin sales.usp_SalesSettings_* (V1 3.9).</summary>
public sealed class SalesSettingsStore(IDbSession session) : ISalesSettingsStore
{
    public async Task<SalesSettingsDto> GetAsync(int companyId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<Row>(new CommandDefinition("sales.usp_SalesSettings_Get", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return new SalesSettingsDto(r.AllowInvoiceWithDelivery, r.AllowAdvanceInvoices, r.DeliveryTolerancePct, r.UnderDeliveryAutoClosePct, r.ReserveOnConfirm,
            r.ReservationExpiryDays, (CreditCheckMode)r.CreditCheckMode, (CreditCheckPoint)r.CreditCheckPoints, r.CreditExposureIncludesOrders,
            r.OverdueBlockDays, r.CreditReleaseValidHours, r.QuoteValidityDays, r.RequiresCustomerOrderRef, (InvoiceGrouping)r.DefaultInvoiceGrouping,
            r.UninvoicedDeliveryAlertDays, r.MaxPaymentTermDays, r.DefaultDeliveryWarehouseId, r.DefaultPaymentMethodId, r.EInvoiceSendDeadlineDays,
            r.EInvoiceDeadlineKind, r.EInvoiceCreditNoteFormat, r.RowVersion, (PriceDateBasis)r.PriceDateBasis);
    }

    public Task EnsureAsync(int companyId, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(new CommandDefinition("sales.usp_SalesSettings_Ensure",
            new { CompanyId = companyId, UserId = userId == 0 ? 1 : userId }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct));

    public Task<SalesSaved> SaveAsync(int companyId, SaveSalesSettings s, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(new CommandDefinition("sales.usp_SalesSettings_Save", new
        {
            CompanyId = companyId, s.AllowInvoiceWithDelivery, s.AllowAdvanceInvoices, s.DeliveryTolerancePct, s.UnderDeliveryAutoClosePct, s.ReserveOnConfirm,
            s.ReservationExpiryDays, CreditCheckMode = (byte)s.CreditCheckMode, CreditCheckPoints = (byte)s.CreditCheckPoints, s.CreditExposureIncludesOrders,
            s.OverdueBlockDays, s.CreditReleaseValidHours, s.QuoteValidityDays, s.RequiresCustomerOrderRef, DefaultInvoiceGrouping = (byte)s.DefaultInvoiceGrouping,
            s.UninvoicedDeliveryAlertDays, s.MaxPaymentTermDays, s.DefaultDeliveryWarehouseId, s.DefaultPaymentMethodId, s.EInvoiceSendDeadlineDays,
            s.EInvoiceDeadlineKind, s.EInvoiceCreditNoteFormat, s.RowVersion, PriceDateBasis = (byte)s.PriceDateBasis, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record Row(bool AllowInvoiceWithDelivery, bool AllowAdvanceInvoices, decimal DeliveryTolerancePct, decimal UnderDeliveryAutoClosePct,
        bool ReserveOnConfirm, short ReservationExpiryDays, byte CreditCheckMode, byte CreditCheckPoints, bool CreditExposureIncludesOrders,
        short OverdueBlockDays, short CreditReleaseValidHours, short QuoteValidityDays, bool RequiresCustomerOrderRef, byte DefaultInvoiceGrouping,
        short UninvoicedDeliveryAlertDays, short MaxPaymentTermDays, int? DefaultDeliveryWarehouseId, int? DefaultPaymentMethodId,
        byte EInvoiceSendDeadlineDays, byte EInvoiceDeadlineKind, short EInvoiceCreditNoteFormat, byte[] RowVersion, byte PriceDateBasis);
}

/// <summary>Setarile firmei pentru celelalte parti si module (V1 6): citire fara scriere, cu valorile implicite pentru firma neactivata.</summary>
public sealed class SalesSettingsProvider(ISalesSettingsStore store) : ISalesSettingsProvider
{
    public Task<SalesSettingsDto> GetAsync(int companyId, CancellationToken ct) => store.GetAsync(companyId, ct);
}

/// <summary>Nomenclatoarele vanzarilor prin sales.usp_SalesNomenclature_* (V1 3.8).</summary>
public sealed class SalesNomenclatureStore(IDbSession session) : ISalesNomenclatureStore
{
    public async Task<IReadOnlyList<SalesNomenclatureRow>> ListAsync(SalesNomenclatureKind kind, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<Row>(new CommandDefinition("sales.usp_SalesNomenclature_List", new { Kind = (byte)kind },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(r => new SalesNomenclatureRow(r.Id, (SalesNomenclatureKind)r.Kind, r.Code, r.Name, r.IsSystem, r.IsActive,
            (ReasonKind?)r.ReasonKind, r.RequiresNote, (ShippingKind?)r.ShippingKind, r.RequiresVehicle, r.PaymentTermDays, (CreditCheckMode?)r.CreditCheckMode,
            r.PaymentMethodId, r.IsUsed, r.RowVersion)).ToList();
    }

    public Task<SalesSaved> SaveAsync(SaveSalesNomenclature v, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(new CommandDefinition("sales.usp_SalesNomenclature_Save", new
        {
            Kind = (byte)v.Kind, v.Id, v.Code, v.Name, v.IsActive, ReasonKind = (byte?)v.ReasonKind, v.RequiresNote, ShippingKind = (byte?)v.ShippingKind,
            v.RequiresVehicle, v.PaymentTermDays, CreditCheckMode = (byte?)v.CreditCheckMode, v.PaymentMethodId, v.RowVersion, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record Row(int Id, byte Kind, string Code, string Name, bool IsSystem, bool IsActive, byte? ReasonKind, bool? RequiresNote,
        byte? ShippingKind, bool? RequiresVehicle, short? PaymentTermDays, byte? CreditCheckMode, int? PaymentMethodId, bool IsUsed, byte[] RowVersion);
}

/// <summary>Setarile ofertelor si comenzilor prin sales.usp_SalesDocumentSettings_* (V3 3.12).</summary>
public sealed class SalesDocumentSettingsStore(IDbSession session) : ISalesDocumentSettingsStore
{
    public Task<SalesDocumentSettingsDto> GetAsync(int companyId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesDocumentSettingsDto>(new CommandDefinition("sales.usp_SalesDocumentSettings_Get", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    public Task<SalesSaved> SaveAsync(int companyId, SaveSalesDocumentSettings s, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(new CommandDefinition("sales.usp_SalesDocumentSettings_Save", new
        {
            CompanyId = companyId, s.QuoteValidityDays, s.QuoteMaxValidityDays, s.QuoteSendOnApproval, s.QuoteFollowUpDays, s.QuoteExpiryReminderDays,
            s.ReservationHorizonDays, s.PromiseHorizonDays, s.PickLeadDays, s.PromiseMode, s.DuplicateCustomerRefAction, s.OrderValueApproval,
            s.ReapprovalTolerancePct, s.OrderConfirmationSendMode, s.AutoProformaOnAdvance, s.NewCustomerAdvancePct, s.ProformaDueDays, s.ImportAutoConfirm,
            s.ImportPriceTolerancePct, s.RowVersion, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}

/// <summary>Setarile livrarii prin sales.usp_SalesDeliverySettings_* (V4 3.11).</summary>
public sealed class SalesDeliverySettingsStore(IDbSession session) : ISalesDeliverySettingsStore
{
    public Task<SalesDeliverySettingsDto> GetAsync(int companyId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesDeliverySettingsDto>(new CommandDefinition("sales.usp_SalesDeliverySettings_Get", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    public Task<SalesSaved> SaveAsync(int companyId, SaveSalesDeliverySettings s, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(s);
        return session.Connection.QuerySingleAsync<SalesSaved>(new CommandDefinition("sales.usp_SalesDeliverySettings_Save", new
        {
            CompanyId = companyId, s.PickingDocument, s.ShortPickAction, s.TrackDispatchAndPod, s.PodRequiredForInvoice, s.ETransportCheck, s.ETransportRequestAt,
            s.RowVersion, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }
}

/// <summary>Setarile facturarii prin sales.usp_SalesInvoicingSettings_* (V5 3.10).</summary>
public sealed class SalesInvoicingSettingsStore(IDbSession session) : Application.Settings.ISalesInvoicingSettingsStore
{
    public Task<Application.Settings.SalesInvoicingSettingsDto> GetAsync(int companyId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<Application.Settings.SalesInvoicingSettingsDto>(new CommandDefinition("sales.usp_SalesInvoicingSettings_Get",
            new { CompanyId = companyId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    public Task<SalesSaved> SaveAsync(int companyId, Application.Settings.SaveSalesInvoicingSettings s, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(s);
        return session.Connection.QuerySingleAsync<SalesSaved>(new CommandDefinition("sales.usp_SalesInvoicingSettings_Save", new
        {
            CompanyId = companyId, s.MassInvoicingMode, MassInvoicingTime = TimeOnly.ParseExact(s.MassInvoicingTime, "HH:mm").ToTimeSpan(),
            s.MassInvoicingAutoValidate, s.EmailOnValidation, s.EInvoiceSendMode, s.EInvoiceSendTimes, s.EInvoiceForeignPartners, s.EInvoiceAttachPdf,
            s.EInvoiceSendDeadlineDays, s.UninvoicedVatAtMonthEnd, s.PublicAuthorityMaxTermDays, s.CashPaymentLimitCheck, s.CashPaymentLimitAmount, s.RowVersion,
            UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }
}

/// <summary>Regulile e-Factura si sabloanele de scadente prin sales.usp_EInvoiceScopeRule_*, usp_PaymentScheduleTemplate_* (V5.5).</summary>
public sealed class InvoicingNomenclatureStore(IDbSession session) : Application.Settings.IInvoicingNomenclatureStore
{
    public async Task<IReadOnlyList<Application.Settings.EInvoiceScopeRuleDto>> ListRulesAsync(int companyId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<RuleRow>(Command("sales.usp_EInvoiceScopeRule_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false))
            .Select(r => new Application.Settings.EInvoiceScopeRuleDto(r.Id, r.Code, r.Name, r.PartnerScope, r.Mode, DateOnly.FromDateTime(r.ValidFrom),
                r.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, r.LegalBasis, r.IsActive, r.IsSystem, r.RowVersion))];

    public Task<SalesSaved> SaveRuleAsync(int companyId, Application.Settings.SaveEInvoiceScopeRule rule, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_EInvoiceScopeRule_Save", new
        {
            CompanyId = companyId, rule.Id, Code = rule.Code.Trim(), Name = rule.Name.Trim(), rule.PartnerScope, rule.Mode,
            ValidFrom = rule.ValidFrom.ToDateTime(TimeOnly.MinValue), ValidTo = rule.ValidTo?.ToDateTime(TimeOnly.MinValue),
            LegalBasis = string.IsNullOrWhiteSpace(rule.LegalBasis) ? null : rule.LegalBasis.Trim(), rule.IsActive, rule.RowVersion, UserId = userId,
        }, ct));
    }

    public async Task<IReadOnlyList<Application.Settings.PaymentScheduleTemplateDto>> ListTemplatesAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("sales.usp_PaymentScheduleTemplate_List", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        var heads = (await grid.ReadAsync<TemplateRow>().ConfigureAwait(false)).ToList();
        var lines = (await grid.ReadAsync<TemplateLineRow>().ConfigureAwait(false)).ToLookup(l => l.TemplateId);
        return [.. heads.Select(h => new Application.Settings.PaymentScheduleTemplateDto(h.Id, h.Code, h.Name, h.IsActive, h.IsSystem, h.CustomerCount,
            [.. lines[h.Id].OrderBy(l => l.Seq).Select(l => new Application.Settings.PaymentScheduleLineDto(l.Pct, l.DaysAfter))], h.RowVersion))];
    }

    public Task<SalesSaved> SaveTemplateAsync(int companyId, Application.Settings.SavePaymentScheduleTemplate template, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(template);
        return session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_PaymentScheduleTemplate_Save", new
        {
            CompanyId = companyId, template.Id, Code = template.Code.Trim(), Name = template.Name.Trim(), template.IsActive,
            Lines = System.Text.Json.JsonSerializer.Serialize(template.Lines.Select(l => new { pct = l.Pct, daysAfter = l.DaysAfter })),
            template.RowVersion, UserId = userId,
        }, ct));
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record RuleRow(int Id, string Code, string Name, byte PartnerScope, byte Mode, DateTime ValidFrom, DateTime? ValidTo, string? LegalBasis,
        bool IsActive, bool IsSystem, byte[] RowVersion);

    private sealed record TemplateRow(int Id, string Code, string Name, bool IsActive, bool IsSystem, byte[] RowVersion, int CustomerCount);

    private sealed record TemplateLineRow(int TemplateId, byte Seq, decimal Pct, short DaysAfter);
}
