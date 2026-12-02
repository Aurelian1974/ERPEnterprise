using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Suppliers;

/// <summary>Conditiile comerciale ale furnizorilor prin purch.usp_SupplierTerms_* (A1 3.4).</summary>
public sealed class SupplierTermsStore(IDbSession session) : ISupplierTermsStore
{
    public async Task<SupplierTermsDetail> GetAsync(int companyId, int partnerId, CancellationToken ct) =>
        Map(await session.Connection.QuerySingleAsync<Row>(new CommandDefinition("purch.usp_SupplierTerms_Get",
            new { CompanyId = companyId, PartnerId = partnerId }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false));

    public async Task<IReadOnlyList<SupplierTermsDetail>> ListAsync(int companyId, bool onlyBlocked, CancellationToken ct) =>
        (await session.Connection.QueryAsync<Row>(new CommandDefinition("purch.usp_SupplierTerms_List",
            new { CompanyId = companyId, OnlyBlocked = onlyBlocked }, session.Transaction, commandType: CommandType.StoredProcedure,
            cancellationToken: ct)).ConfigureAwait(false)).Select(Map).ToList();

    public Task<PurchasingSaved> SaveAsync(int companyId, SaveSupplierTerms t, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<PurchasingSaved>(new CommandDefinition("purch.usp_SupplierTerms_Save", new
        {
            CompanyId = companyId, t.PartnerId, t.CurrencyCode, t.PaymentTermDays, t.PaymentMethodId, t.LeadTimeDays, t.MinOrderAmount,
            t.Incoterm, t.IncotermPlace, t.TransportModeCode, t.TransactionNatureCode, t.DefaultWarehouseId, t.BuyerUserId,
            t.DefaultOrderTransactionTypeId, t.DefaultReceiptTransactionTypeId, t.DefaultInvoiceTransactionTypeId, t.OrderChannel,
            t.OrderEmail, RequiresOrder = (byte?)t.RequiresOrder, t.ReceiptTolerancePct, t.ReceiptMinShelfLifePct, t.IsBlocked, t.BlockReason,
            t.IsCritical, t.Rating, t.Notes, t.RowVersion, ActorId = userId, t.ConfirmationRequired, t.AutoEmailSupplier,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private static SupplierTermsDetail Map(Row r) => new(r.PartnerId, r.PartnerName, r.CurrencyCode, r.PaymentTermDays, r.PaymentMethodId, r.LeadTimeDays,
        r.MinOrderAmount, r.Incoterm, r.IncotermPlace, r.TransportModeCode, r.TransactionNatureCode, r.DefaultWarehouseId, r.BuyerUserId,
        r.DefaultOrderTransactionTypeId, r.DefaultReceiptTransactionTypeId, r.DefaultInvoiceTransactionTypeId, r.OrderChannel, r.OrderEmail,
        r.RequiresOrder is { } ro ? (RequiresOrderPolicy)ro : null, r.ReceiptTolerancePct, r.ReceiptMinShelfLifePct, r.IsBlocked, r.BlockReason,
        r.IsCritical, r.Rating, r.Notes, r.RowVersion, r.ConfirmationRequired, r.AutoEmailSupplier, r.PartnerEmail);

    private sealed record Row(int PartnerId, string PartnerName, string CurrencyCode, short PaymentTermDays, int? PaymentMethodId, short LeadTimeDays,
        decimal? MinOrderAmount, string? Incoterm, string? IncotermPlace, string? TransportModeCode, string? TransactionNatureCode, int? DefaultWarehouseId,
        int? BuyerUserId, int? DefaultOrderTransactionTypeId, int? DefaultReceiptTransactionTypeId, int? DefaultInvoiceTransactionTypeId, byte OrderChannel,
        string? OrderEmail, byte? RequiresOrder, decimal? ReceiptTolerancePct, decimal? ReceiptMinShelfLifePct, bool IsBlocked, string? BlockReason,
        bool IsCritical, byte? Rating, string? Notes, byte[]? RowVersion, bool? ConfirmationRequired, bool AutoEmailSupplier, string? PartnerEmail);
}
