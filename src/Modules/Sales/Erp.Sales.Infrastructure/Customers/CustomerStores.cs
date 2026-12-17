using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Catalog;
using Erp.Sales.Application.Customers;
using Erp.Sales.Contracts;

namespace Erp.Sales.Infrastructure.Customers;

internal static class Dates
{
    public static DateOnly? Of(DateTime? value) => value is { } v ? DateOnly.FromDateTime(v) : null;

    public static DateTime? To(DateOnly? value) => value?.ToDateTime(TimeOnly.MinValue);
}

/// <summary>Zonele, agentii, portofoliile si propunerea agentului prin sales.usp_SalesZone_*, usp_SalesAgent_*, usp_AgentPortfolio_*, usp_Agent_Propose (V1 3.7).</summary>
public sealed class SalesAgentStore(IDbSession session) : ISalesAgentStore
{
    public async Task<IReadOnlyList<SalesZoneDto>> ListZonesAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<SalesZoneDto>(Command("sales.usp_SalesZone_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false)).ToList();

    public Task<SalesSaved> SaveZoneAsync(int companyId, SaveSalesZone z, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_SalesZone_Save", new
        {
            CompanyId = companyId, z.Id, z.Code, z.Name, z.ParentZoneId, z.CountyCode, z.IsActive, z.RowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<SalesAgentDto>> ListAgentsAsync(int companyId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<AgentRow>(Command("sales.usp_SalesAgent_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false);
        return rows.Select(r => new SalesAgentDto(r.Id, r.Code, r.Name, r.UserId, r.UserName, r.EmployeeId, r.PartnerId, r.PartnerName, (AgentKind)r.AgentKind,
            r.ManagerAgentId, r.ManagerName, r.DefaultWarehouseId, r.MaxDiscountPct, r.CommissionSchemeId, DateOnly.FromDateTime(r.ValidFrom), Dates.Of(r.ValidTo),
            r.IsActive, r.OpenPortfolioRows, r.IsUsed, r.RowVersion)).ToList();
    }

    public Task<SalesSaved> SaveAgentAsync(int companyId, SaveSalesAgent a, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_SalesAgent_Save", new
        {
            CompanyId = companyId, a.Id, a.Code, a.Name, a.UserId, a.EmployeeId, a.PartnerId, AgentKind = (byte)a.AgentKind, a.ManagerAgentId,
            a.DefaultWarehouseId, a.MaxDiscountPct, a.CommissionSchemeId, ValidFrom = a.ValidFrom.ToDateTime(TimeOnly.MinValue), ValidTo = Dates.To(a.ValidTo),
            a.IsActive, a.RowVersion, ActorId = userId,
        }, ct));

    public async Task<IReadOnlyList<AgentPortfolioDto>> ListPortfolioAsync(int companyId, int? agentId, int? partnerId, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<PortfolioRow>(Command("sales.usp_AgentPortfolio_List",
            new { CompanyId = companyId, AgentId = agentId, PartnerId = partnerId }, ct)).ConfigureAwait(false);
        return rows.Select(r => new AgentPortfolioDto(r.Id, r.AgentId, r.AgentCode, r.AgentName, r.PartnerId, r.PartnerName, r.SalesZoneId, r.SalesZoneName,
            r.CustomerGroupId, r.CustomerGroupName, r.IsPrimary, r.SubstituteAgentId, r.SubstituteAgentName, Dates.Of(r.SubstituteFrom), Dates.Of(r.SubstituteTo),
            DateOnly.FromDateTime(r.ValidFrom), Dates.Of(r.ValidTo), r.RowVersion)).ToList();
    }

    public Task<SalesSaved> SavePortfolioAsync(int companyId, SaveAgentPortfolio p, DateOnly today, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_AgentPortfolio_Save", new
        {
            CompanyId = companyId, p.Id, p.AgentId, p.PartnerId, p.SalesZoneId, p.CustomerGroupId, p.IsPrimary, p.SubstituteAgentId,
            SubstituteFrom = Dates.To(p.SubstituteFrom), SubstituteTo = Dates.To(p.SubstituteTo), ValidFrom = p.ValidFrom.ToDateTime(TimeOnly.MinValue),
            ValidTo = Dates.To(p.ValidTo), p.RowVersion, Today = today.ToDateTime(TimeOnly.MinValue), ActorId = userId,
        }, ct));

    public Task<int> ReassignAsync(int companyId, int fromAgentId, int toAgentId, DateOnly onDate, DateOnly today, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("sales.usp_AgentPortfolio_Reassign", new
        {
            CompanyId = companyId, FromAgentId = fromAgentId, ToAgentId = toAgentId, OnDate = onDate.ToDateTime(TimeOnly.MinValue),
            Today = today.ToDateTime(TimeOnly.MinValue), ActorId = userId,
        }, ct));

    public async Task<AgentProposal> ProposeAsync(int companyId, int partnerId, int? deliveryPointId, int? userId, DateOnly onDate, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<ProposalRow>(Command("sales.usp_Agent_Propose", new
        {
            CompanyId = companyId, PartnerId = partnerId, DeliveryPointId = deliveryPointId, UserId = userId, OnDate = onDate.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false);
        return new AgentProposal(r.AgentId, r.HandledByAgentId, (AgentProposalSource)r.Source);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record AgentRow(int Id, string Code, string Name, int? UserId, string? UserName, int? EmployeeId, int? PartnerId, string? PartnerName,
        byte AgentKind, int? ManagerAgentId, string? ManagerName, int? DefaultWarehouseId, decimal? MaxDiscountPct, int? CommissionSchemeId, DateTime ValidFrom,
        DateTime? ValidTo, bool IsActive, int OpenPortfolioRows, bool IsUsed, byte[] RowVersion);

    private sealed record PortfolioRow(int Id, int AgentId, string AgentCode, string AgentName, int? PartnerId, string? PartnerName, int? SalesZoneId,
        string? SalesZoneName, int? CustomerGroupId, string? CustomerGroupName, bool IsPrimary, int? SubstituteAgentId, string? SubstituteAgentName,
        DateTime? SubstituteFrom, DateTime? SubstituteTo, DateTime ValidFrom, DateTime? ValidTo, byte[] RowVersion);

    private sealed record ProposalRow(int? AgentId, int? HandledByAgentId, byte Source);
}

/// <summary>Conditiile clientului prin sales.usp_CustomerTerms_* (V1 3.4).</summary>
public sealed class CustomerTermsStore(IDbSession session) : ICustomerTermsStore
{
    public async Task<CustomerTermsDetail> GetAsync(int companyId, int partnerId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<TermsRow>(new CommandDefinition("sales.usp_CustomerTerms_Get",
            new { CompanyId = companyId, PartnerId = partnerId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return new CustomerTermsDetail(r.PartnerId, r.PartnerName, r.FiscalCode, r.IsCustomer, r.PartnerType, r.CustomerGroupId, r.SalesChannelId, r.PriceListId,
            r.CurrencyCode, r.PaymentTermDays, r.PaymentMethodId, r.CreditLimitAmount, (CreditCheckMode?)r.CreditCheckMode, r.OverdueBlockDays, r.CashOnly,
            r.PayerPartnerId, r.SalesAgentId, r.SalesZoneId, r.ShippingMethodId, r.DefaultWarehouseId, (InvoiceGrouping)r.InvoiceGrouping,
            r.RequiresCustomerOrderRef, r.RequiresCustomerItemCodes, r.PrintCustomerNames, r.PrintValuesOnDeliveryNote, r.AllowPartialDelivery,
            r.ReservationPriority, r.RequiredAdvancePct, r.ConsignmentReportFrequency, r.Incoterm, r.IncotermPlace, r.TransportModeCode, r.TransactionNatureCode,
            r.DefaultQuoteTransactionTypeId, r.DefaultOrderTransactionTypeId, r.DefaultDeliveryTransactionTypeId, r.DefaultInvoiceTransactionTypeId,
            r.ReturnPolicyId, r.EmailOnValidation, r.InvoiceEmail, r.IsBlocked, r.BlockReason, r.Notes, r.RowVersion, r.GroupPriceListId,
            r.EffectivePaymentTermDays, r.EffectivePaymentMethodId, (CreditCheckMode)r.EffectiveCreditCheckMode, r.EffectiveOverdueBlockDays, r.MaxPaymentTermDays, r.InvoiceSplitDays,
            r.PaymentScheduleTemplateId);
    }

    public async Task<IReadOnlyList<CustomerTermsListItem>> ListAsync(int companyId, bool onlyBlocked, int? agentId, int userId, DateOnly onDate, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(new CommandDefinition("sales.usp_CustomerTerms_List",
            new { CompanyId = companyId, OnlyBlocked = onlyBlocked, AgentId = agentId, UserId = userId, OnDate = onDate.ToDateTime(TimeOnly.MinValue) }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(r => new CustomerTermsListItem(r.PartnerId, r.PartnerCode, r.PartnerName, r.FiscalCode, r.CustomerGroupId, r.CustomerGroupName,
            r.SalesChannelId, r.SalesAgentId, r.SalesAgentName, r.SalesZoneId, r.CurrencyCode, r.PaymentTermDays, r.CreditLimitAmount,
            (CreditCheckMode?)r.CreditCheckMode, r.CashOnly, r.PayerPartnerId, r.IsBlocked, r.BlockReason, r.RowVersion)).ToList();
    }

    public async Task<IReadOnlyList<int>> WithoutLimitAsync(int companyId, IReadOnlyCollection<int> partnerIds, int userId, DateOnly onDate, CancellationToken ct)
    {
        using var ids = new DataTable();
        ids.Columns.Add("Id", typeof(int));
        foreach (var id in partnerIds)
        {
            ids.Rows.Add(id);
        }

        return [.. await session.Connection.QueryAsync<int>(new CommandDefinition("sales.usp_CustomerTerms_WithoutLimit",
            new { CompanyId = companyId, PartnerIds = ids.AsTableValuedParameter("core.IdList"), UserId = userId, OnDate = onDate.ToDateTime(TimeOnly.MinValue) },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false)];
    }

    public Task<SalesSaved> SaveAsync(int companyId, SaveCustomerTerms t, DateOnly today, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(new CommandDefinition("sales.usp_CustomerTerms_Save", new
        {
            CompanyId = companyId, t.PartnerId, t.CustomerGroupId, t.SalesChannelId, t.CurrencyCode, t.PaymentTermDays, t.PaymentMethodId, t.CreditLimitAmount,
            CreditCheckMode = (byte?)t.CreditCheckMode, t.OverdueBlockDays, t.CashOnly, t.PayerPartnerId, t.SalesAgentId, t.SalesZoneId, t.ShippingMethodId,
            t.DefaultWarehouseId, InvoiceGrouping = (byte)t.InvoiceGrouping, t.RequiresCustomerOrderRef, t.RequiresCustomerItemCodes, t.PrintCustomerNames,
            t.PrintValuesOnDeliveryNote, t.AllowPartialDelivery, t.ReservationPriority, t.RequiredAdvancePct, t.ConsignmentReportFrequency, t.Incoterm,
            t.IncotermPlace, t.TransportModeCode, t.TransactionNatureCode, t.DefaultQuoteTransactionTypeId, t.DefaultOrderTransactionTypeId,
            t.DefaultDeliveryTransactionTypeId, t.DefaultInvoiceTransactionTypeId, t.EmailOnValidation, t.InvoiceEmail, t.IsBlocked, t.BlockReason, t.Notes,
            t.RowVersion, t.InvoiceSplitDays, t.PaymentScheduleTemplateId, Today = today.ToDateTime(TimeOnly.MinValue), ActorId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record TermsRow(int PartnerId, string PartnerName, string? FiscalCode, bool IsCustomer, byte PartnerType, int? CustomerGroupId,
        int? SalesChannelId, int? PriceListId, string CurrencyCode, short? PaymentTermDays, int? PaymentMethodId, decimal? CreditLimitAmount, byte? CreditCheckMode,
        short? OverdueBlockDays, bool CashOnly, int? PayerPartnerId, int? SalesAgentId, int? SalesZoneId, int? ShippingMethodId, int? DefaultWarehouseId,
        byte InvoiceGrouping, bool RequiresCustomerOrderRef, bool RequiresCustomerItemCodes, bool PrintCustomerNames, bool PrintValuesOnDeliveryNote,
        bool AllowPartialDelivery, byte ReservationPriority, decimal? RequiredAdvancePct, byte? ConsignmentReportFrequency, string? Incoterm, string? IncotermPlace,
        string? TransportModeCode, string? TransactionNatureCode, int? DefaultQuoteTransactionTypeId, int? DefaultOrderTransactionTypeId,
        int? DefaultDeliveryTransactionTypeId, int? DefaultInvoiceTransactionTypeId, int? ReturnPolicyId, bool? EmailOnValidation, string? InvoiceEmail,
        bool IsBlocked, string? BlockReason, string? Notes, byte[]? RowVersion, int? GroupPriceListId, short EffectivePaymentTermDays,
        int? EffectivePaymentMethodId, byte EffectiveCreditCheckMode, short EffectiveOverdueBlockDays, short MaxPaymentTermDays, string? InvoiceSplitDays,
        int? PaymentScheduleTemplateId);

    private sealed record ListRow(int PartnerId, string PartnerCode, string PartnerName, string? FiscalCode, int CustomerGroupId, string CustomerGroupName,
        int? SalesChannelId, int? SalesAgentId, string? SalesAgentName, int? SalesZoneId, string CurrencyCode, short? PaymentTermDays, decimal? CreditLimitAmount,
        byte? CreditCheckMode, bool CashOnly, int? PayerPartnerId, bool IsBlocked, string? BlockReason, byte[] RowVersion);
}

/// <summary>Punctele de livrare prin sales.usp_DeliveryPoint_* (V1 3.5).</summary>
public sealed class DeliveryPointStore(IDbSession session) : IDeliveryPointStore
{
    public async Task<IReadOnlyList<DeliveryPointDto>> ListAsync(int companyId, int partnerId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<DeliveryPointDto>(new CommandDefinition("sales.usp_DeliveryPoint_List",
            new { CompanyId = companyId, PartnerId = partnerId }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct))
            .ConfigureAwait(false)).ToList();

    public Task<SalesSaved> SaveAsync(int companyId, SaveDeliveryPoint p, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(new CommandDefinition("sales.usp_DeliveryPoint_Save", new
        {
            CompanyId = companyId, p.Id, p.PartnerId, p.PartnerAddressId, p.Code, p.SalesZoneId, p.DeliveryWindow, p.DefaultWarehouseId, p.ShippingMethodId,
            p.ContactId, p.Instructions, p.IsDefault, p.IsActive, p.RowVersion, ActorId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
}

/// <summary>Catalogul clientului si datele potrivirii prin sales.usp_CustomerItem_*, usp_CustomerMatch_Load (V1 3.6, 4.4).</summary>
public sealed class CustomerCatalogStore(IDbSession session) : ICustomerCatalogStore
{
    public async Task<IReadOnlyList<CustomerItemDto>> ListAsync(int companyId, int? partnerId, int? itemVariantId, bool onlyListed, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ItemRow>(Command("sales.usp_CustomerItem_List",
            new { CompanyId = companyId, PartnerId = partnerId, ItemVariantId = itemVariantId, OnlyListed = onlyListed }, ct)).ConfigureAwait(false);
        return rows.Select(r => new CustomerItemDto(r.Id, r.CompanyId, r.PartnerId, r.PartnerName, r.ItemVariantId, r.VariantCode, r.VariantName, r.CustomerCode,
            r.CustomerName, r.OrderUomId, r.OrderUomCode, r.OrderMultiple, r.IsListed, Dates.Of(r.ListedFrom), Dates.Of(r.ListedTo), (CustomerItemSource)r.Source,
            r.IsActive, r.RowVersion)).ToList();
    }

    public Task<SalesSaved> SaveAsync(int companyId, SaveCustomerItem i, string? nameSearch, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SalesSaved>(Command("sales.usp_CustomerItem_Save", new
        {
            i.Id, CompanyId = companyId, i.AllCompanies, i.PartnerId, i.ItemVariantId, i.CustomerCode, i.CustomerName, CustomerNameSearch = nameSearch,
            i.OrderUomId, i.OrderMultiple, i.IsListed, ListedFrom = Dates.To(i.ListedFrom), ListedTo = Dates.To(i.ListedTo), Source = (byte)i.Source, i.IsActive,
            i.RowVersion, ActorId = userId,
        }, ct));

    public Task<CustomerItemLearned> LearnAsync(int companyId, LearnCustomerItem i, string? nameSearch, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<CustomerItemLearned>(Command("sales.usp_CustomerItem_Learn", new
        {
            CompanyId = companyId, i.PartnerId, i.CustomerCode, i.CustomerName, CustomerNameSearch = nameSearch, i.ItemVariantId, i.UomId, ActorId = userId,
        }, ct));

    public async Task<CustomerMatchData> LoadMatchDataAsync(int companyId, int partnerId, IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("sales.usp_CustomerMatch_Load",
            new { CompanyId = companyId, PartnerId = partnerId, Codes = JsonSerializer.Serialize(codes) }, ct)).ConfigureAwait(false);
        var catalog = (await sets.ReadAsync<CustomerCatalogRow>().ConfigureAwait(false)).ToList();
        var uoms = (await sets.ReadAsync<UomCodeRow>().ConfigureAwait(false)).ToList();
        var variantCodes = (await sets.ReadAsync<CodeVariantRow>().ConfigureAwait(false)).ToList();
        var barcodes = (await sets.ReadAsync<CodeVariantRow>().ConfigureAwait(false)).ToList();
        return new CustomerMatchData(catalog, uoms, variantCodes, barcodes);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ItemRow(int Id, int? CompanyId, int PartnerId, string PartnerName, int ItemVariantId, string VariantCode, string VariantName,
        string? CustomerCode, string? CustomerName, int OrderUomId, string OrderUomCode, decimal? OrderMultiple, bool IsListed, DateTime? ListedFrom,
        DateTime? ListedTo, byte Source, bool IsActive, byte[] RowVersion);
}
