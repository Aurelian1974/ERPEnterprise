using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Purchasing.Application.Orders;
using Erp.Purchasing.Contracts;

namespace Erp.Purchasing.Infrastructure.Orders;

/// <summary>Comenzile la furnizor, aprobarile si „de primit” prin purch.usp_PurchaseOrder*, usp_PurchaseApproval* si usp_PurchaseOrderSupply_Open (A3 7).</summary>
public sealed class PurchaseOrderStore(IDbSession session) : IPurchaseOrderStore
{
    public async Task<IReadOnlyList<PurchaseOrderRow>> ListAsync(int companyId, OrderListView view, int? partnerId, int? buyerUserId, DateOnly today, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ListRow>(Command("purch.usp_PurchaseOrder_List", new
        {
            CompanyId = companyId, View = (byte)view, PartnerId = partnerId, BuyerUserId = buyerUserId, Today = today.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false)).Select(r => r.ToRow())];

    public async Task<PurchaseOrderDetail?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_PurchaseOrder_Get", new { CompanyId = companyId, Id = id }, ct)).ConfigureAwait(false);
        var header = await sets.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var lines = (await sets.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var schedules = (await sets.ReadAsync<ScheduleRow>().ConfigureAwait(false)).ToLookup(s => s.LineId);
        var approvals = (await sets.ReadAsync<ApprovalRow>().ConfigureAwait(false))
            .Select(a => new PurchaseOrderApprovalDto(a.Id, a.Level, a.UserId, a.UserName, (ApprovalDecision)a.Decision, a.DecidedAt, a.Comment)).ToList();
        if (header is null)
        {
            return null;
        }

        var dtos = lines.Select(l =>
        {
            var factor = l.QtyBase == 0 ? 1m : l.Qty / l.QtyBase;
            var received = l.ReceivedBase * factor;
            var plan = PurchaseOrderRules.AllocateReceived([.. schedules[l.Id].Select(s => s.ToDto())], received);
            return new PurchaseOrderLineDto(l.Id, l.LineNumber, l.ItemVariantId, l.VariantCode, l.VariantName, l.UomId, l.UomCode, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct,
                (OrderPriceSource)l.PriceSource, l.PriceListLineId, l.ProposedUnitPrice, l.PriceReason, l.VatRateId, l.VatPercent, l.NetAmount, l.SupplierItemCode, l.CostCenterId,
                l.ProjectId, l.ConfirmedUnitPrice, (OrderLineConfirmation)l.ConfirmationState, l.IsClosed, received, l.InvoicedBase * factor, l.ClosedBase * factor, plan);
        }).ToList();
        return new PurchaseOrderDetail(header.ToDto(), dtos, approvals);
    }

    public async Task<OrderLineData> LoadLineDataAsync(int companyId, int partnerId, IReadOnlyCollection<OrderItemKey> items, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_PurchaseOrder_LineData", new
        {
            CompanyId = companyId, PartnerId = partnerId, Items = JsonSerializer.Serialize(items),
        }, ct)).ConfigureAwait(false);
        var rows = (await sets.ReadAsync<ItemRow>().ConfigureAwait(false)).Select(r => new OrderItemData(r.ItemVariantId, r.RequestedUomId, r.VariantCode, r.ItemId, r.IsStockable,
            r.VatRateId, r.VatPercent, r.UomId, r.FactorToBase, r.SupplierItemCode, r.LeadTimeDays, r.MinOrderQty, r.OrderMultiple, r.CatalogUomId)).ToList();
        var t = await sets.ReadSingleOrDefaultAsync<TermsRow>().ConfigureAwait(false);
        var s = await sets.ReadSingleOrDefaultAsync<SettingsRow>().ConfigureAwait(false);
        var vat = (await sets.ReadAsync<VatRow>().ConfigureAwait(false)).ToDictionary(v => v.Id, v => v.Percent);
        return new OrderLineData(rows,
            t is null ? null : new OrderSupplierTerms(t.PaymentTermDays, t.CurrencyCode.Trim(), t.LeadTimeDays, t.Incoterm?.Trim(), t.IncotermPlace, t.TransportModeCode?.Trim(), t.OrderEmail,
                t.OrderChannel, t.MinOrderAmount, t.ConfirmationRequired, t.AutoEmailSupplier, t.IsBlocked, t.BuyerUserId, t.DefaultWarehouseId),
            s is null ? new OrderSettings(false, 1, 0m, 0m) : new OrderSettings(s.OrderConfirmationRequired, s.OrderSendMode, s.OrderReapprovalTolerancePct, s.PriceVarianceTolerancePct),
            vat);
    }

    public async Task<(long Id, byte[] RowVersion)> SaveAsync(int companyId, OrderSave o, int userId, CancellationToken ct)
    {
        var saved = await session.Connection.QuerySingleAsync<SavedRow>(Command("purch.usp_PurchaseOrder_Save", new
        {
            o.Id, CompanyId = companyId, o.TransactionTypeId, DocDate = o.DocDate.ToDateTime(TimeOnly.MinValue), o.PartnerId, o.BuyerUserId, o.CurrencyCode, o.PaymentTermDays,
            o.AdvancePct, o.Incoterm, o.IncotermPlace, o.TransportModeCode, o.DeliveryWarehouseId, RequestedDate = o.RequestedDate.ToDateTime(TimeOnly.MinValue), o.SupplierEmail,
            o.Language, o.NoteToSupplier, o.InternalNote, o.ConfirmationRequired, o.NetAmount, o.VatAmount, o.TotalAmount, o.NetAmountRon, Lines = JsonSerializer.Serialize(o.Lines),
            o.RowVersion, ActorId = userId,
        }, ct)).ConfigureAwait(false);
        return (saved.Id, saved.RowVersion);
    }

    public async Task<PurchaseOrderSubmitted> SubmitAsync(int companyId, long id, string? number, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SubmittedRow>(Command("purch.usp_PurchaseOrder_Submit",
            new { CompanyId = companyId, Id = id, Number = number, ActorId = userId }, ct)).ConfigureAwait(false);
        return new PurchaseOrderSubmitted(r.Id, r.Number, (PurchaseOrderStatus)r.Status, r.RequiredLevel, r.CurrentLevel, r.NetAmountRon, r.PartnerId, r.RowVersion);
    }

    public async Task<PurchaseOrderWithdrawn> WithdrawAsync(int companyId, long id, string? reason, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<WithdrawnRow>(Command("purch.usp_PurchaseOrder_Withdraw",
            new { CompanyId = companyId, Id = id, Reason = reason, ActorId = userId }, ct)).ConfigureAwait(false);
        return new PurchaseOrderWithdrawn(r.Id, r.Number, (PurchaseOrderStatus)r.Status, r.RowVersion);
    }

    public Task DeleteAsync(int companyId, long id, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("purch.usp_PurchaseOrder_Delete", new { CompanyId = companyId, Id = id }, ct));

    public async Task<ApprovalDecided> DecideAsync(int companyId, string documentType, long documentId, int userId, ApprovalDecision decision, string? comment, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<DecidedRow>(Command("purch.usp_PurchaseApproval_Decide", new
        {
            CompanyId = companyId, DocumentType = documentType, DocumentId = documentId, UserId = userId, Decision = (byte)decision, Comment = comment,
        }, ct)).ConfigureAwait(false);
        return new ApprovalDecided(r.Id, r.Number, (PurchaseOrderStatus)r.Status, r.CurrentLevel, r.RequiredLevel, r.LevelDone, r.PartnerId, r.RowVersion);
    }

    public async Task<PurchaseOrderSent> SendAsync(int companyId, long id, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<SentRow>(Command("purch.usp_PurchaseOrder_Send", new { CompanyId = companyId, Id = id, ActorId = userId }, ct))
            .ConfigureAwait(false);
        return new PurchaseOrderSent(r.Id, r.Number, (PurchaseOrderStatus)r.Status, r.Revision, r.PartnerId, r.CurrencyCode.Trim(), r.NetAmount, r.NetAmountRon, r.DeliveryWarehouseId,
            r.RowVersion);
    }

    public async Task<IReadOnlyList<PurchaseSupplyRow>> GetOpenSupplyAsync(int companyId, IReadOnlyCollection<int> itemVariantIds, int? warehouseId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<SupplyRow>(Command("purch.usp_PurchaseOrderSupply_Open", new
        {
            CompanyId = companyId, Variants = itemVariantIds.Count == 0 ? null : JsonSerializer.Serialize(itemVariantIds), WarehouseId = warehouseId,
        }, ct)).ConfigureAwait(false)).Select(r => new PurchaseSupplyRow(r.PurchaseOrderId, r.Number, r.PartnerId, r.ItemVariantId, r.WarehouseId, r.OpenQtyBase,
            DateOnly.FromDateTime(r.ExpectedDate), r.IsConfirmed))];

    public async Task<ApprovalPlan> PlanAsync(int companyId, string documentType, long documentId, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_PurchaseApproval_Plan",
            new { CompanyId = companyId, DocumentType = documentType, DocumentId = documentId }, ct)).ConfigureAwait(false);
        var head = await sets.ReadSingleOrDefaultAsync<PlanRow>().ConfigureAwait(false);
        var steps = (await sets.ReadAsync<StepRow>().ConfigureAwait(false)).ToList();
        var users = (await sets.ReadAsync<StepUserRow>().ConfigureAwait(false)).ToLookup(u => u.Level, u => u.UserId);
        if (head is null)
        {
            throw new ErpException(ErpErrorKind.NotFound, "PURCH_NOT_FOUND", "Documentul nu există.");
        }

        return new ApprovalPlan(head.RequiredLevel, head.BasisValueRon,
            [.. steps.Select(s => new ApprovalStep(s.Level, (ApproverKind)s.ApproverKind, s.ApproverRoleId, [.. users[s.Level]], s.MinApprovers))]);
    }

    public async Task<IReadOnlyList<PendingApprovalDto>> ListPendingAsync(int companyId, int userId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<PendingRow>(Command("purch.usp_PurchaseApproval_Pending", new { CompanyId = companyId, UserId = userId }, ct)).ConfigureAwait(false))
            .Select(r => new PendingApprovalDto(r.DocumentType, r.DocumentId, r.Number, r.AuthorUserId, r.ValueRon, r.Level, r.SubmittedAt, r.IsSubstitute))];

    public async Task<IReadOnlyList<ApprovalRuleDto>> ListRulesAsync(int companyId, string documentType, CancellationToken ct)
    {
        using var sets = await session.Connection.QueryMultipleAsync(Command("purch.usp_PurchaseApprovalRule_List",
            new { CompanyId = companyId, DocumentType = documentType }, ct)).ConfigureAwait(false);
        var rules = (await sets.ReadAsync<RuleRow>().ConfigureAwait(false)).ToList();
        var users = (await sets.ReadAsync<RuleUserRow>().ConfigureAwait(false)).ToLookup(u => u.RuleId, u => new ApprovalRuleUserDto(u.UserId, u.UserName));
        return [.. rules.Select(r => new ApprovalRuleDto(r.Id, r.Level, r.ThresholdRon, r.Basis, r.CostCenterId, (ApproverKind)r.ApproverKind, r.ApproverRoleId, r.ApproverRoleName,
            r.MinApprovers, [.. users[r.Id]]))];
    }

    public Task<int> SaveRulesAsync(int companyId, string documentType, IReadOnlyList<ApprovalRuleInput> rules, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("purch.usp_PurchaseApprovalRule_Save", new
        {
            CompanyId = companyId, DocumentType = documentType, Rules = JsonSerializer.Serialize(rules), ActorId = userId,
        }, ct));

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateOnly? Date(DateTime? value) => value is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record ListRow(long Id, string? Number, DateTime DocDate, int PartnerId, string PartnerName, int BuyerUserId, string CurrencyCode, byte Status, short Revision,
        bool ConfirmationRequired, decimal NetAmount, decimal NetAmountRon, decimal TotalAmount, DateTime? SentAt, byte RequiredLevel, byte CurrentLevel, DateTime? NextExpectedDate,
        decimal ReceivedPct, decimal InvoicedPct, bool IsOverdue, byte[] RowVersion)
    {
        public PurchaseOrderRow ToRow() => new(Id, Number, DateOnly.FromDateTime(DocDate), PartnerId, PartnerName, BuyerUserId, CurrencyCode.Trim(), (PurchaseOrderStatus)Status, Revision,
            ConfirmationRequired, NetAmount, NetAmountRon, TotalAmount, SentAt, RequiredLevel, CurrentLevel, Date(NextExpectedDate), ReceivedPct, InvoicedPct, IsOverdue, RowVersion);
    }

    private sealed record HeaderRow(long Id, string? Number, DateTime DocDate, int TransactionTypeId, string TransactionCode, int PartnerId, string PartnerName, int BuyerUserId,
        string BuyerName, string CurrencyCode, short PaymentTermDays, decimal AdvancePct, string? Incoterm, string? IncotermPlace, string? TransportModeCode, int DeliveryWarehouseId,
        DateTime RequestedDate, string? SupplierEmail, string Language, string? NoteToSupplier, string? InternalNote, byte Status, short Revision, bool ConfirmationRequired,
        string? SupplierConfirmationRef, DateTime? ConfirmedAt, decimal NetAmount, decimal VatAmount, decimal TotalAmount, decimal NetAmountRon, decimal? ApprovedNetAmountRon,
        byte RequiredLevel, byte CurrentLevel, DateTime? SubmittedAt, int? SubmittedBy, DateTime? SentAt, int? SentBy, DateTime? ClosedAt, DateTime? CancelledAt, string? CancelReason,
        int CreatedBy, byte[] RowVersion)
    {
        public PurchaseOrderHeaderDto ToDto() => new(Id, Number, DateOnly.FromDateTime(DocDate), TransactionTypeId, TransactionCode, PartnerId, PartnerName, BuyerUserId, BuyerName,
            CurrencyCode.Trim(), PaymentTermDays, AdvancePct, Incoterm?.Trim(), IncotermPlace, TransportModeCode?.Trim(), DeliveryWarehouseId, DateOnly.FromDateTime(RequestedDate),
            SupplierEmail, Language.Trim(), NoteToSupplier, InternalNote, (PurchaseOrderStatus)Status, Revision, ConfirmationRequired, SupplierConfirmationRef, ConfirmedAt, NetAmount,
            VatAmount, TotalAmount, NetAmountRon, ApprovedNetAmountRon, RequiredLevel, CurrentLevel, SubmittedAt, SubmittedBy, SentAt, SentBy, ClosedAt, CancelledAt, CancelReason,
            CreatedBy, RowVersion);
    }

    private sealed record LineRow(long Id, short LineNumber, int ItemVariantId, string VariantCode, string VariantName, int UomId, string UomCode, decimal Qty, decimal QtyBase,
        decimal UnitPrice, decimal DiscountPct, byte PriceSource, int? PriceListLineId, decimal? ProposedUnitPrice, string? PriceReason, int VatRateId, decimal VatPercent,
        decimal NetAmount, string? SupplierItemCode, int? CostCenterId, int? ProjectId, decimal? ConfirmedUnitPrice, byte ConfirmationState, bool IsClosed, decimal ReceivedBase,
        decimal InvoicedBase, decimal ClosedBase);

    private sealed record ScheduleRow(long Id, long LineId, short Seq, DateTime RequestedDate, decimal Qty, DateTime? ConfirmedDate, decimal? ConfirmedQty, DateTime ExpectedDate,
        bool IsOpen)
    {
        public PurchaseOrderScheduleDto ToDto() => new(Id, Seq, DateOnly.FromDateTime(RequestedDate), Qty, Date(ConfirmedDate), ConfirmedQty, DateOnly.FromDateTime(ExpectedDate), IsOpen, 0m);
    }

    private sealed record ApprovalRow(long Id, byte Level, int UserId, string UserName, byte Decision, DateTime DecidedAt, string? Comment);

    private sealed record ItemRow(int ItemVariantId, int? RequestedUomId, string VariantCode, int ItemId, bool IsStockable, int VatRateId, decimal VatPercent, int UomId,
        decimal? FactorToBase, string? SupplierItemCode, short? LeadTimeDays, decimal? MinOrderQty, decimal? OrderMultiple, int? CatalogUomId);

    private sealed record TermsRow(short PaymentTermDays, string CurrencyCode, short LeadTimeDays, string? Incoterm, string? IncotermPlace, string? TransportModeCode, string? OrderEmail,
        byte OrderChannel, decimal? MinOrderAmount, bool? ConfirmationRequired, bool AutoEmailSupplier, bool IsBlocked, int? BuyerUserId, int? DefaultWarehouseId);

    private sealed record SettingsRow(bool OrderConfirmationRequired, byte OrderSendMode, decimal OrderReapprovalTolerancePct, decimal PriceVarianceTolerancePct);

    private sealed record VatRow(int Id, decimal Percent);

    private sealed record SubmittedRow(long Id, string Number, byte Status, byte RequiredLevel, byte CurrentLevel, decimal NetAmountRon, int PartnerId, byte[] RowVersion);

    private sealed record WithdrawnRow(long Id, string? Number, byte Status, byte[] RowVersion);

    private sealed record DecidedRow(long Id, string Number, byte Status, byte CurrentLevel, byte RequiredLevel, bool LevelDone, int PartnerId, byte[] RowVersion);

    private sealed record SentRow(long Id, string Number, byte Status, short Revision, int PartnerId, string CurrencyCode, decimal NetAmount, decimal NetAmountRon,
        int DeliveryWarehouseId, byte[] RowVersion);

    private sealed record SupplyRow(long PurchaseOrderId, string Number, int PartnerId, int ItemVariantId, int WarehouseId, decimal OpenQtyBase, DateTime ExpectedDate, bool IsConfirmed);

    private sealed record PlanRow(byte RequiredLevel, decimal BasisValueRon);

    private sealed record StepRow(byte Level, byte ApproverKind, int? ApproverRoleId, byte MinApprovers);

    private sealed record StepUserRow(byte Level, int UserId);

    private sealed record PendingRow(string DocumentType, long DocumentId, string Number, int AuthorUserId, decimal ValueRon, byte Level, DateTime SubmittedAt, bool IsSubstitute);

    private sealed record RuleRow(int Id, byte Level, decimal ThresholdRon, byte Basis, int? CostCenterId, byte ApproverKind, int? ApproverRoleId, string? ApproverRoleName,
        byte MinApprovers);

    private sealed record RuleUserRow(int RuleId, int UserId, string UserName);
}
