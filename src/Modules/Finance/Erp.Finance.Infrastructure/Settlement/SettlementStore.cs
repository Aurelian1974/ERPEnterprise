using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Data;
using Erp.Finance.Infrastructure.Accounting;
using Erp.Finance.Application.Settlement;
using Erp.Finance.Contracts.Settlement;
using Erp.Finance.Domain;
using Erp.Finance.Domain.Settlement;

namespace Erp.Finance.Infrastructure.Settlement;

/// <summary>Partidele, alocarile si soldurile prin procedurile fin (NET-06), in tranzactia pipeline-ului sau a consumatorului.</summary>
public sealed class SettlementStore(IDbSession session) : ISettlementStore
{
    public async Task<OpenItemCreated> CreateItemAsync(OpenItemRecord item, int userId, CancellationToken ct)
    {
        var schedules = Tvp.Create(("RowNo", typeof(int)), ("DueDate", typeof(DateTime)), ("Amount", typeof(decimal)));
        for (var i = 0; i < item.Schedules.Count; i++)
        {
            schedules.AddRow(i + 1, item.Schedules[i].DueDate, item.Schedules[i].Amount);
        }

        var row = await session.Connection.QuerySingleAsync<(long Id, bool Created, byte AutoAllocationMode, bool IsPartnerPaymentBlocked)>(session.Proc(
            "fin.usp_OpenItem_Create", new
            {
                item.CompanyId, item.PartnerId, Role = (byte)item.Role, Kind = (byte)item.Kind, item.SourceModule, item.SourceDocumentType, item.SourceDocumentId,
                item.SourceLineKey, item.DocumentNo, DocumentDate = item.DocumentDate, AccountingDate = item.AccountingDate, DueDate = item.DueDate,
                item.CurrencyCode, item.ExchangeRate, item.Amount, item.AmountRon, item.VatAmount, item.VatAmountRon, item.IsVatOnCollection, item.GlAccountCode,
                EInvoiceStatus = (byte)item.EInvoiceStatus, item.EInvoiceIndexNo, item.CostCenterId, item.ProjectId, item.ReversalOfId, item.VatOnCollectionAmountRon, item.SupplierDocNo,
                VatRates = VatRateAmountTable.Create(item.VatRates.Select(r =>
                    (r.Key.OperationTypeCode, r.Key.VatRateCode, r.Key.VatRatePercent, r.Amounts.Base, r.Amounts.Vat, r.Amounts.OnCollection))),
                Schedules = schedules.AsTableValuedParameter("fin.OpenItemScheduleList"), UserId = userId,
            }, ct)).ConfigureAwait(false);
        return new OpenItemCreated(row.Id, row.Created, (AutoAllocationMode)row.AutoAllocationMode, row.IsPartnerPaymentBlocked);
    }

    public async Task<IReadOnlyList<ProportionalNote>> ProportionalNotesAsync(int companyId, IReadOnlyCollection<long> invoiceIds, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_OpenItemVat_ProportionalNotes",
            new { CompanyId = companyId, OpenItemIds = Tvp.Ids(invoiceIds, "core.BigIdList") }, ct)).ConfigureAwait(false);
        var notes = (await grid.ReadAsync<ProportionalNote>().ConfigureAwait(false)).ToList();
        var rates = (await grid.ReadAsync<(long OpenItemId, string OperationTypeCode, string VatRateCode, decimal VatRatePercent, decimal BaseRon, decimal VatRon)>()
            .ConfigureAwait(false)).ToLookup(r => r.OpenItemId);
        return [.. notes.Select(n => n with
        {
            Rates = [.. rates[n.Id].Select(r => new VatRateAmounts(new VatRateKey(r.OperationTypeCode, r.VatRateCode, r.VatRatePercent), new VatAmounts(r.BaseRon, r.VatRon, r.VatRon)))],
        })];
    }

    public async Task<IReadOnlyList<VatCashEntryMade>> WriteCreditNoteVatAsync(int companyId, long creditNoteId, decimal baseAmountRon, decimal vatAmountRon,
        int userId, CancellationToken ct, long? undoneAllocationId = null, DateOnly? undoneOn = null) =>
        (await session.Connection.QueryAsync<VatCashEntryMade>(session.Proc("fin.usp_VatCashEntry_CreditNoteWrite", new
        {
            CompanyId = companyId, CreditNoteId = creditNoteId, BaseAmountRon = baseAmountRon, VatAmountRon = vatAmountRon, UserId = userId,
            AllocationId = undoneAllocationId, UndoneOn = undoneOn,
        }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<OpenItemCandidate>> CandidatesAsync(int companyId, int partnerId, PartnerRole role, string currencyCode, byte side,
        IReadOnlyCollection<long>? ids, CancellationToken ct) =>
        (await session.Connection.QueryAsync<CandidateRow>(session.Proc("fin.usp_OpenItem_Candidates", new
        {
            CompanyId = companyId, PartnerId = partnerId, Role = (byte)role, CurrencyCode = currencyCode, Side = side,
            Ids = ids is null ? null : System.Text.Json.JsonSerializer.Serialize(ids),
        }, ct)).ConfigureAwait(false))
        .Select(r => new OpenItemCandidate(r.Id, (OpenItemKind)r.Kind, r.DocumentNo, r.DocumentDate, r.DueDate,
            r.CurrencyCode, r.Amount, r.OpenAmount, r.IsDisputed, r.IsBlockedForPayment, (EInvoiceStatus)r.EInvoiceStatus, r.SpvExempt) { IsIndexed = r.IsIndexed })
            .ToList();

    public async Task<AllocationOutcome> AllocateAsync(int companyId, IReadOnlyList<PlannedAllocation> allocations, int userId, CancellationToken ct)
    {
        using var table = Tvp.Create(
            ("RowNo", typeof(int)), ("DebitOpenItemId", typeof(long)), ("CreditOpenItemId", typeof(long)), ("DebitAmount", typeof(decimal)),
            ("CreditAmount", typeof(decimal)), ("AmountRonDebit", typeof(decimal)), ("AmountRonCredit", typeof(decimal)), ("AllocationDate", typeof(DateTime)),
            ("Source", typeof(byte)), ("CompensationId", typeof(int)), ("WriteOffId", typeof(int)), ("CommercialPaperId", typeof(int)),
            ("CrossRate", typeof(decimal)), ("CrossRateSource", typeof(byte)), ("DifferenceRon", typeof(decimal)), ("FxOpenItemId", typeof(long)),
            ("IsIndexed", typeof(bool)), ("IndexedAmount", typeof(decimal)));

        for (var i = 0; i < allocations.Count; i++)
        {
            var (a, date, fx) = allocations[i];
            table.AddRow(i + 1, a.DebitOpenItemId, a.CreditOpenItemId, fx.DebitAmount, fx.CreditAmount, fx.AmountRonDebit, fx.AmountRonCredit, date,
                (byte)a.Source, a.CompensationId, a.WriteOffId, a.CommercialPaperId,
                fx.CrossRate, fx.CrossRateSource is { } source ? (byte)source : null, fx.DifferenceRon,
                fx.FxOpenItemId, fx.IsIndexed, fx.IndexedAmount);
        }

        var corrections = Tvp.Create(("RowNo", typeof(int)), ("OpenItemId", typeof(long)), ("RunId", typeof(int)),
            ("ForeignAmount", typeof(decimal)), ("DifferenceRon", typeof(decimal)));
        for (var i = 0; i < allocations.Count; i++)
        {
            foreach (var c in allocations[i].Fx.Corrections)
            {
                corrections.AddRow(i + 1, c.OpenItemId, c.RunId, c.ForeignAmount, c.DifferenceRon);
            }
        }

        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_Allocation_CreateBatch", new
        {
            CompanyId = companyId, Allocations = table.AsTableValuedParameter("fin.AllocationList"),
            Corrections = corrections.AsTableValuedParameter("fin.FxCorrectionList"), UserId = userId,
        }, ct)).ConfigureAwait(false);
        return await ReadOutcomeAsync(grid).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CollectionVatState>> CollectionVatStateAsync(int companyId, IReadOnlyCollection<long> openItemIds, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_OpenItemVat_State",
            new { CompanyId = companyId, OpenItemIds = Tvp.Ids(openItemIds, "core.BigIdList") }, ct)).ConfigureAwait(false);
        var items = (await grid.ReadAsync<VatItemRow>().ConfigureAwait(false)).ToLookup(i => i.RootId);
        var rates = (await grid.ReadAsync<VatRateRow>().ConfigureAwait(false)).ToList();
        var allocations = (await grid.ReadAsync<(long RootId, long Id, decimal Amount, DateOnly AllocationDate, DateTime CreatedAt, bool IsReversal)>().ConfigureAwait(false))
            .ToLookup(a => a.RootId);
        var undone = (await grid.ReadAsync<UndoneVatRow>().ConfigureAwait(false)).ToLookup(u => u.RootId);
        return [.. items.Select(root =>
        {
            var own = rates.Where(r => r.RootId == root.Key).ToList();
            CollectionVatItem Item(VatItemRow i) => new(new CollectionVatDocument(i.Id, i.CreatedAt, [.. own.Where(r => r.OpenItemId == i.Id)
                .Select(r => new VatRateAmounts(r.Key, new VatAmounts(r.BaseRon, r.VatRon, r.VatOnCollectionRon)))]), (PartnerRole)i.Role, i.PartnerId,
                i.SourceDocumentType, i.SourceDocumentId, i.AccountingDate, i.LastExigibilityDate);
            var invoice = root.Single(i => i.Id == root.Key);
            // Partida furnizorului are sumele cu semn schimbat; valoarea e in sensul documentului, ca randurile pe cote.
            return new CollectionVatState(Item(invoice), invoice.Role == (byte)PartnerRole.Customer ? invoice.Amount : -invoice.Amount,
                [.. root.Where(i => i.Id != root.Key).Select(Item)],
                [.. allocations[root.Key].Select(a => (new CollectionVatAllocation(a.Id, a.CreatedAt, a.Amount, a.IsReversal), a.AllocationDate))],
                own.ToDictionary(r => (r.OpenItemId, r.Key), r => new VatAmounts(r.ExigibleBaseRon, r.ExigibleVatRon, r.ExigibleVatOnCollectionRon)),
                [.. undone[root.Key].Select(u => (u.AllocationId, u.ExigibilityDate, new ExigibleVat(u.OpenItemId, new VatRateKey(u.OperationTypeCode, u.VatRateCode, u.VatRatePercent),
                    new VatAmounts(u.BaseRon, u.VatRon, u.VatOnCollectionRon))))]);
        })];
    }

    public Task WriteCollectionVatAsync(int companyId, IReadOnlyList<VatCashEntryMade> entries, int userId, CancellationToken ct)
    {
        var rows = Tvp.Create(("RowNo", typeof(int)), ("OpenItemId", typeof(long)), ("AllocationId", typeof(long)), ("ExigibilityDate", typeof(DateTime)), ("IsReversal", typeof(bool)),
            ("OperationTypeCode", typeof(string)), ("VatRateCode", typeof(string)), ("VatRatePercent", typeof(decimal)), ("BaseRon", typeof(decimal)), ("VatRon", typeof(decimal)),
            ("VatOnCollectionRon", typeof(decimal)));
        foreach (var (e, c) in entries.SelectMany(e => e.Components!.Select(c => (e, c))))
        {
            rows.AddRow(rows.Rows.Count + 1, e.OpenItemId, e.AllocationId, e.ExigibilityDate, e.IsReversal, c.OperationTypeCode, c.VatRateCode, c.VatRatePercent, c.BaseRon, c.VatRon,
                c.DeductibleVatRon);
        }

        return session.Connection.ExecuteAsync(session.Proc("fin.usp_VatCashEntry_Write",
            new { CompanyId = companyId, Rows = rows.AsTableValuedParameter("fin.VatCashEntryList"), UserId = userId }, ct));
    }

    public async Task<IReadOnlyList<FxLockedItem>> LockForAllocationAsync(int companyId, IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_OpenItem_LockForAllocation",
            new { CompanyId = companyId, Ids = System.Text.Json.JsonSerializer.Serialize(ids) }, ct)).ConfigureAwait(false);
        var items = (await grid.ReadAsync<LockedRow>().ConfigureAwait(false)).ToList();
        var runs = (await grid.ReadAsync<(long OpenItemId, int RunId, DateOnly RevaluationDate, decimal AppliedDifferenceRon, decimal AppliedOn)>().ConfigureAwait(false))
            .ToLookup(r => r.OpenItemId, r => new FxRunShare(r.RunId, r.RevaluationDate, r.AppliedDifferenceRon, r.AppliedOn));
        return items.Select(r => new FxLockedItem(new FxItem(r.Id, (PartnerRole)r.Role, (OpenItemKind)r.Kind, r.CurrencyCode.Trim(), r.ExchangeRate, r.OpenAmount,
            r.OpenAmountRon) { IndexCurrencyCode = r.IndexCurrencyCode?.Trim(), IndexedOpenAmount = r.IndexedOpenAmount ?? 0 }, r.PartnerId,
            r.DocumentDate, (CrossRateRule?)r.CrossCurrencyRule, r.CrossCurrencyMarkupPercent)
        {
            Runs = runs[r.Id].ToList(), IndexRate = r.IndexRate ?? 0, HasVatRates = r.HasVatRates,
        }).ToList();
    }

    public Task SetIndexAsync(int companyId, long openItemId, string indexCurrencyCode, decimal indexedAmount, CancellationToken ct) =>
        session.Connection.ExecuteAsync(session.Proc("fin.usp_OpenItem_SetIndex",
            new { CompanyId = companyId, Id = openItemId, IndexCurrencyCode = indexCurrencyCode, IndexedAmount = indexedAmount }, ct));

    public async Task<AllocationOutcome> UndoAsync(int companyId, IReadOnlyCollection<long> allocationIds, string? reason, bool allowDocumentSource, DateOnly today,
        int userId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_Allocation_Undo", new
        {
            CompanyId = companyId, AllocationIds = System.Text.Json.JsonSerializer.Serialize(allocationIds), Reason = reason, AllowDocumentSource = allowDocumentSource,
            Today = today, UserId = userId,
        }, ct)).ConfigureAwait(false);
        return await ReadOutcomeAsync(grid).ConfigureAwait(false);
    }

    public async Task<(IReadOnlyList<PaymentOpenItem> Items, IReadOnlyList<ActiveAllocation> Allocations)> PaymentItemsAsync(int companyId,
        string sourceDocumentType, long sourceDocumentId, string? sourceLineKey, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_OpenItem_PaymentItems", new
        {
            CompanyId = companyId, SourceDocumentType = sourceDocumentType, SourceDocumentId = sourceDocumentId, SourceLineKey = sourceLineKey,
        }, ct)).ConfigureAwait(false);
        var items = (await grid.ReadAsync<PaymentOpenItem>().ConfigureAwait(false)).ToList();
        var allocations = (await grid.ReadAsync<(long Id, long DebitOpenItemId, long CreditOpenItemId, DateOnly AllocationDate, byte Source)>().ConfigureAwait(false))
            .Select(a => new ActiveAllocation(a.Id, a.DebitOpenItemId, a.CreditOpenItemId, a.AllocationDate, (AllocationSource)a.Source))
            .ToList();
        return (items, allocations);
    }

    public async Task<IReadOnlyList<OpenItemListDto>> ListOpenAsync(int companyId, int partnerId, PartnerRole? role, CancellationToken ct, bool onlyOpen = true,
        DateOnly? from = null, DateOnly? to = null) =>
        (await session.Connection.QueryAsync<OpenRow>(session.Proc("fin.usp_OpenItem_ListOpen", new
        {
            CompanyId = companyId, PartnerId = partnerId, Role = (byte?)role, OnlyOpen = onlyOpen, From = from,
            To = to,
        }, ct)).ConfigureAwait(false))
        .Select(r => new OpenItemListDto(r.OpenItemId, (PartnerRole)r.Role, (OpenItemKind)r.Kind, r.SourceDocumentType, r.SourceDocumentId, r.DocumentNo,
            r.DocumentDate, r.DueDate, r.NextDueDate, r.CurrencyCode, Money.Format(r.Amount), Money.Format(r.OpenAmount), r.IsDisputed,
            r.DisputeNote, r.IsBlockedForPayment, (EInvoiceStatus)r.EInvoiceStatus, r.IsVatOnCollection, Money.Format(r.VatAmount), Money.Format(r.VatNonExigibleRon),
            r.ClosedAt, r.SupplierDocNo, r.RowVersion)).ToList();

    public async Task<PartnerBalanceListDto> ListBalancesAsync(int companyId, PartnerBalanceFilter filter, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_PartnerBalance_List", new
        {
            CompanyId = companyId, AsOf = filter.AsOf, Role = (byte?)filter.Role, filter.Search, filter.OnlyOverdue, filter.OnlyUnallocated, filter.BothRoles,
            PartnerIds = filter.PartnerIds is null ? null : System.Text.Json.JsonSerializer.Serialize(filter.PartnerIds),
        }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<BalanceListRow>().ConfigureAwait(false))
            .Select(r => new PartnerBalanceRowDto(r.PartnerId, r.PartnerCode, r.PartnerName, r.FiscalCode, (PartnerRole)r.Role, r.HasOtherRole, Money.Format(r.BalanceRon),
                Money.Format(r.OverdueRon), Money.Format(r.CurrentRon), Money.Format(r.Days30Ron), Money.Format(r.Days60Ron), Money.Format(r.Over60Ron),
                r.MaxOverdueDays, Money.Format(r.UnallocatedRon), r.UnallocatedCount)).ToList();
        var t = await grid.ReadSingleAsync<TotalsRow>().ConfigureAwait(false);
        return new PartnerBalanceListDto(filter.AsOf, new PartnerBalanceTotalsDto(Money.Format(t.ReceivablesRon), t.CustomersWithBalance,
            Money.Format(t.OverdueReceivablesRon), t.CustomersOverdue, Money.Format(t.PayablesRon), t.SuppliersWithBalance, Money.Format(t.UnallocatedRon),
            t.UnallocatedCount, Money.Format(t.VatNonExigibleCollectedRon), Money.Format(t.VatNonExigibleDeductibleRon)), rows);
    }

    public async Task<IReadOnlyList<PartnerAllocationDto>> ListAllocationsAsync(int companyId, int partnerId, PartnerRole? role, CancellationToken ct) =>
        (await session.Connection.QueryAsync<PartnerAllocationRow>(session.Proc("fin.usp_Allocation_ListForPartner",
            new { CompanyId = companyId, PartnerId = partnerId, Role = (byte?)role }, ct)).ConfigureAwait(false))
        .Select(a => new PartnerAllocationDto(a.Id, (PartnerRole)a.Role, a.AllocationDate, (AllocationSource)a.Source, a.Status,
            Money.Format(a.Amount), a.CurrencyCode, a.DebitOpenItemId, a.DebitDocumentNo, (OpenItemKind)a.DebitKind, a.CreditOpenItemId, a.CreditDocumentNo,
            (OpenItemKind)a.CreditKind, a.UndoneAt, a.UndoReason, a.CreatedAt, a.CreatedByName)).ToList();

    public async Task<IReadOnlyList<InvoiceToPay>> InvoicesToPayAsync(int companyId, IReadOnlyCollection<long> ids, IReadOnlyCollection<long> scheduleIds,
        DateOnly? dueUntil, CancellationToken ct) =>
        (await session.Connection.QueryAsync<InvoiceToPay>(session.Proc("fin.usp_OpenItem_ForPaymentOrders",
            new
            {
                CompanyId = companyId, Ids = System.Text.Json.JsonSerializer.Serialize(ids), ScheduleIds = Tvp.Ids(scheduleIds, "core.BigIdList"), DueUntil = dueUntil,
            }, ct)).ConfigureAwait(false)).ToList();

    public async Task<IReadOnlyList<DueScheduleDayDto>> DueScheduleAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        (await session.Connection.QueryAsync<(DateOnly? DueDay, int ReceivableCount, decimal ReceivableRon, int PayableCount, decimal PayableRon)>(session.Proc(
            "fin.usp_DueSchedule_Report", new { CompanyId = companyId, From = from, To = to }, ct)).ConfigureAwait(false))
        .Select(d => new DueScheduleDayDto(d.DueDay, d.ReceivableCount, Money.Format(d.ReceivableRon), d.PayableCount,
            Money.Format(d.PayableRon))).ToList();

    public async Task<IReadOnlyList<DueItemDto>> DueItemsAsync(int companyId, PartnerRole role, DateOnly? day, DateOnly? before, CancellationToken ct) =>
        (await session.Connection.QueryAsync<DueItemRow>(session.Proc("fin.usp_DueSchedule_Items", new
        {
            CompanyId = companyId, Role = (byte)role, Day = day, Before = before,
        }, ct)).ConfigureAwait(false))
        .Select(r => new DueItemDto(r.OpenItemId, r.ScheduleId, r.PartnerId, r.PartnerName, r.AnafInactive, r.DocumentNo, r.DocumentDate,
            r.DueDate, r.CurrencyCode, Money.Format(r.OpenAmount), Money.Format(r.OpenRon), r.IsDisputed, r.IsBlockedForPayment,
            r.PartnerBlocked, (EInvoiceStatus)r.EInvoiceStatus, r.SpvExempt, r.PartnerBankAccountId, r.IsOnDraftOrder)).ToList();

    public async Task<IReadOnlyList<PartnerBalanceDto>> BalanceAsync(int companyId, int partnerId, PartnerRole? role, DateOnly asOf, CancellationToken ct) =>
        (await session.Connection.QueryAsync<BalanceRow>(session.Proc("fin.usp_PartnerBalance_Get",
            new { CompanyId = companyId, PartnerId = partnerId, Role = (byte?)role, AsOf = asOf }, ct)).ConfigureAwait(false))
        .Select(r => new PartnerBalanceDto(r.CompanyId, r.PartnerId, (PartnerRole)r.Role, r.CurrencyCode, r.Balance, r.BalanceRon, r.OverdueRon, r.MaxOverdueDays,
            r.UnallocatedPaymentsRon, asOf)).ToList();

    public Task<byte[]> SetFlagsAsync(int companyId, long id, bool? isDisputed, string? disputeNote, bool? isBlockedForPayment, byte[] rowVersion, int userId,
        CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(session.Proc("fin.usp_OpenItem_SetFlags", new
        {
            CompanyId = companyId, Id = id, IsDisputed = isDisputed, DisputeNote = disputeNote, IsBlockedForPayment = isBlockedForPayment, RowVersion = rowVersion,
            UserId = userId,
        }, ct));

    public async Task<PartnerFinanceProfileDto> GetProfileAsync(int companyId, int partnerId, PartnerRole role, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<ProfileRow>(session.Proc("fin.usp_PartnerFinanceProfile_Get",
            new { CompanyId = companyId, PartnerId = partnerId, Role = (byte)role }, ct)).ConfigureAwait(false);
        return new PartnerFinanceProfileDto(r.PartnerId, (PartnerRole)r.Role, (AutoAllocationMode)r.AutoAllocationMode,
            r.PenaltyRatePerDay.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture), r.PenaltyGraceDays, r.PenaltyCapAtPrincipal,
            r.ApplyFixedRecoveryCost, r.IsPaymentBlocked, r.BlockReason, r.BalanceConfirmationEmail, r.RowVersion);
    }

    public Task<byte[]> SaveProfileAsync(int companyId, PartnerFinanceProfileRecord profile, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(session.Proc("fin.usp_PartnerFinanceProfile_Save", new
        {
            CompanyId = companyId, profile.PartnerId, Role = (byte)profile.Role, AutoAllocationMode = (byte)profile.AutoAllocationMode, profile.PenaltyRatePerDay,
            profile.PenaltyGraceDays, profile.PenaltyCapAtPrincipal, profile.ApplyFixedRecoveryCost, profile.IsPaymentBlocked, profile.BlockReason,
            profile.BalanceConfirmationEmail, profile.RowVersion, UserId = userId,
        }, ct));

    public async Task<WriteOffCreated> CreateWriteOffAsync(int companyId, long openItemId, decimal? amount, WriteOffReason reason, string? note,
        DateOnly documentDate, decimal maxAmountRon, bool allowAboveThreshold, int userId, CancellationToken ct)
    {
        var r = await session.Connection.QuerySingleAsync<(int WriteOffId, long WriteOffOpenItemId, decimal Amount, bool ItemIsDebit)>(session.Proc(
            "fin.usp_WriteOff_Create", new
            {
                CompanyId = companyId, OpenItemId = openItemId, Amount = amount, Reason = (byte)reason, Note = note, DocumentDate = documentDate,
                MaxAmountRon = maxAmountRon, AllowAboveThreshold = allowAboveThreshold, UserId = userId,
            }, ct)).ConfigureAwait(false);
        return new WriteOffCreated(r.WriteOffId, r.WriteOffOpenItemId, r.Amount, r.ItemIsDebit);
    }

    public async Task<IReadOnlyList<SourceOpenItem>> FindBySourceAsync(string sourceDocumentType, long sourceDocumentId, PartnerRole role, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(session.Proc("fin.usp_OpenItem_FindBySource",
            new { SourceDocumentType = sourceDocumentType, SourceDocumentId = sourceDocumentId, Role = (byte)role }, ct)).ConfigureAwait(false);
        var items = (await grid.ReadAsync<SourceItemRow>().ConfigureAwait(false)).ToList();
        var rates = (await grid.ReadAsync<SourceVatRow>().ConfigureAwait(false)).ToLookup(r => r.OpenItemId);
        return [.. items.Select(i => new SourceOpenItem(i.Id, i.SourceLineKey, i.IsProportional, i.Amount, i.AmountRon, i.VatAmount, i.VatAmountRon, i.VatOnCollectionAmountRon,
            [.. rates[i.Id].Select(r => new VatRateAmounts(new VatRateKey(r.OperationTypeCode, r.VatRateCode, r.VatRatePercent),
                new VatAmounts(r.BaseRon, r.VatRon, r.VatOnCollectionRon)))]))];
    }

    public Task<DateOnly?> AllocationDateAsync(int companyId, long allocationId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<DateOnly?>(session.Proc("fin.usp_Allocation_Date", new { CompanyId = companyId, AllocationId = allocationId }, ct));

    public async Task<IReadOnlyDictionary<string, (byte SettlementKind, byte Direction)>> OperationTypeKindsAsync(CancellationToken ct) =>
        (await session.Connection.QueryAsync<(string Code, byte SettlementKind, byte Direction)>(session.Proc("fin.usp_TreasuryOperationType_Kinds", new { }, ct))
            .ConfigureAwait(false)).ToDictionary(t => t.Code, t => (t.SettlementKind, t.Direction), StringComparer.Ordinal);

    private static async Task<AllocationOutcome> ReadOutcomeAsync(SqlMapper.GridReader grid)
    {
        var allocations = (await grid.ReadAsync<AllocationRow>().ConfigureAwait(false))
            .Select(a => new AllocationMade(a.AllocationId, a.PartnerId, (PartnerRole)a.Role,
                new AllocatedOpenItem(a.DebitOpenItemId, a.DebitSourceDocumentType, a.DebitSourceDocumentId, a.DebitCurrencyCode, a.DebitExchangeRate),
                new AllocatedOpenItem(a.CreditOpenItemId, a.CreditSourceDocumentType, a.CreditSourceDocumentId, a.CreditCurrencyCode, a.CreditExchangeRate),
                a.Amount, a.AmountRonDebit, a.AmountRonCredit, a.AllocationDate, (AllocationSource)a.Source) { CreditAmount = a.CreditAmount })
            .ToList();
        var changed = (await grid.ReadAsync<(long Id, int PartnerId, byte Role, byte Kind, string SourceDocumentType, long SourceDocumentId, DateOnly? ClosedAt)>()
            .ConfigureAwait(false))
            .Select(c => new ChangedOpenItem(c.Id, c.PartnerId, (PartnerRole)c.Role, (OpenItemKind)c.Kind, c.SourceDocumentType, c.SourceDocumentId,
                c.ClosedAt)).ToList();
        var vat = (await grid.ReadAsync<VatCashEntryMade>().ConfigureAwait(false)).ToList();
        var fx = (await grid.ReadAsync<FxRow>().ConfigureAwait(false))
            .Select(x => new FxDifferenceMade(x.Id, x.DifferenceDate, x.Source, x.AllocationId, x.PartnerId, (PartnerRole?)x.Role, x.OpenItemId,
                x.CurrencyCode, x.ForeignAmount, x.DifferenceRon, x.IsIndexed, x.GlAccountCode, x.IsReversal)).ToList();
        return new AllocationOutcome(allocations, changed, vat, fx);
    }

    private sealed record CandidateRow(long Id, byte Kind, string DocumentNo, DateOnly DocumentDate, DateOnly DueDate, string CurrencyCode, decimal Amount,
        decimal OpenAmount, bool IsDisputed, bool IsBlockedForPayment, byte EInvoiceStatus, bool SpvExempt, bool IsIndexed);

    private sealed record AllocationRow(long AllocationId, int RowNo, int PartnerId, byte Role, long DebitOpenItemId, string DebitSourceDocumentType,
        long DebitSourceDocumentId, string DebitCurrencyCode, decimal DebitExchangeRate, long CreditOpenItemId, string CreditSourceDocumentType,
        long CreditSourceDocumentId, string CreditCurrencyCode, decimal CreditExchangeRate, decimal Amount, decimal AmountRonDebit, decimal AmountRonCredit,
        DateOnly AllocationDate, byte Source, decimal CreditAmount);

    private sealed record FxRow(long Id, DateOnly DifferenceDate, byte Source, long? AllocationId, int? PartnerId, byte? Role, long? OpenItemId, string CurrencyCode,
        decimal ForeignAmount, decimal DifferenceRon, bool IsIndexed, string GlAccountCode, bool IsReversal);

    private sealed record LockedRow(long Id, int PartnerId, byte Role, byte Kind, string CurrencyCode, decimal ExchangeRate, decimal OpenAmount, decimal OpenAmountRon,
        DateOnly DocumentDate, byte? CrossCurrencyRule, decimal? CrossCurrencyMarkupPercent, string? IndexCurrencyCode, decimal? IndexedOpenAmount,
        decimal? IndexRate, bool HasVatRates);

    private sealed record VatItemRow(long RootId, long Id, byte Role, int PartnerId, string SourceDocumentType, long SourceDocumentId, decimal Amount,
        DateOnly AccountingDate, DateTime CreatedAt, DateOnly? LastExigibilityDate);

    private sealed record VatRateRow(long RootId, long OpenItemId, string OperationTypeCode, string VatRateCode, decimal VatRatePercent, decimal BaseRon, decimal VatRon,
        decimal VatOnCollectionRon, decimal ExigibleBaseRon, decimal ExigibleVatRon, decimal ExigibleVatOnCollectionRon)
    {
        public VatRateKey Key { get; } = new(OperationTypeCode, VatRateCode, VatRatePercent);
    }

    private sealed record UndoneVatRow(long RootId, long OpenItemId, long AllocationId, DateOnly ExigibilityDate, string OperationTypeCode, string VatRateCode,
        decimal VatRatePercent, decimal BaseRon, decimal VatRon, decimal VatOnCollectionRon);

    private sealed record SourceItemRow(long Id, string SourceLineKey, bool IsProportional, decimal Amount, decimal AmountRon, decimal VatAmount, decimal VatAmountRon,
        decimal? VatOnCollectionAmountRon);

    private sealed record SourceVatRow(long OpenItemId, string OperationTypeCode, string VatRateCode, decimal VatRatePercent, decimal BaseRon, decimal VatRon,
        decimal VatOnCollectionRon);

    private sealed record OpenRow(long OpenItemId, byte Role, byte Kind, string SourceDocumentType, long SourceDocumentId, string DocumentNo, DateOnly DocumentDate,
        DateOnly DueDate, DateOnly NextDueDate, string CurrencyCode, decimal Amount, decimal OpenAmount, bool IsDisputed, string? DisputeNote, bool IsBlockedForPayment,
        byte EInvoiceStatus, bool IsVatOnCollection, decimal VatAmount, decimal VatNonExigibleRon, DateOnly? ClosedAt, string? SupplierDocNo, byte[] RowVersion);

    private sealed record BalanceListRow(int PartnerId, string PartnerCode, string PartnerName, string? FiscalCode, byte Role, bool HasOtherRole, decimal BalanceRon,
        decimal OverdueRon, decimal CurrentRon, decimal Days30Ron, decimal Days60Ron, decimal Over60Ron, int MaxOverdueDays, decimal UnallocatedRon, int UnallocatedCount);

    private sealed record TotalsRow(decimal ReceivablesRon, int CustomersWithBalance, decimal OverdueReceivablesRon, int CustomersOverdue, decimal PayablesRon,
        int SuppliersWithBalance, decimal UnallocatedRon, int UnallocatedCount, decimal VatNonExigibleCollectedRon, decimal VatNonExigibleDeductibleRon);

    private sealed record DueItemRow(long OpenItemId, long? ScheduleId, int PartnerId, string PartnerName, bool AnafInactive, string DocumentNo, DateOnly DocumentDate,
        DateOnly DueDate, string CurrencyCode, decimal OpenAmount, decimal OpenRon, bool IsDisputed, bool IsBlockedForPayment, bool PartnerBlocked,
        byte EInvoiceStatus, bool SpvExempt, int? PartnerBankAccountId, bool IsOnDraftOrder);

    private sealed record PartnerAllocationRow(long Id, byte Role, DateOnly AllocationDate, byte Source, byte Status, decimal Amount, string CurrencyCode,
        long DebitOpenItemId, string DebitDocumentNo, byte DebitKind, long CreditOpenItemId, string CreditDocumentNo, byte CreditKind, DateTime? UndoneAt,
        string? UndoReason, DateTime CreatedAt, string? CreatedByName);

    private sealed record BalanceRow(int CompanyId, int PartnerId, byte Role, string CurrencyCode, decimal Balance, decimal BalanceRon, decimal OverdueRon,
        int MaxOverdueDays, decimal UnallocatedPaymentsRon);

    private sealed record ProfileRow(int PartnerId, byte Role, byte AutoAllocationMode, decimal PenaltyRatePerDay, int PenaltyGraceDays, bool PenaltyCapAtPrincipal,
        bool ApplyFixedRecoveryCost, bool IsPaymentBlocked, string? BlockReason, string? BalanceConfirmationEmail, byte[]? RowVersion);
}

/// <summary>Soldurile si partidele pentru celelalte module (F3 6), prin aceleasi proceduri.</summary>
public sealed class PartnerBalanceQueries(ISettlementStore store) : IPartnerBalanceQueries
{
    public Task<IReadOnlyList<PartnerBalanceDto>> GetBalanceAsync(int companyId, int partnerId, PartnerRole? role, DateOnly asOf, CancellationToken ct) =>
        store.BalanceAsync(companyId, partnerId, role, asOf, ct);

    public async Task<IReadOnlyList<OpenItemDto>> GetOpenItemsAsync(int companyId, int partnerId, PartnerRole role, CancellationToken ct) =>
        (await store.ListOpenAsync(companyId, partnerId, role, ct).ConfigureAwait(false))
        .Select(i => new OpenItemDto(i.OpenItemId, i.SourceDocumentType, i.SourceDocumentId, i.DocumentNo, i.DocumentDate, i.DueDate, i.CurrencyCode,
            Money.ParseOptional(i.Amount) ?? 0, Money.ParseOptional(i.OpenAmount) ?? 0, i.IsDisputed, i.IsBlockedForPayment, (byte)i.EInvoiceStatus)).ToList();
}

/// <summary>Partea alocata din partidele unui document sursa: |Amount| − |OpenAmount| pe toate partidele lui (F3).</summary>
public sealed class OpenItemAllocationQuery(IDbSession session) : IOpenItemAllocationQuery
{
    public Task<decimal> GetAllocatedAmountAsync(int companyId, string sourceDocumentType, long sourceDocumentId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<decimal>(session.Sql("""
            SELECT CAST(ISNULL(SUM(ABS(Amount) - ABS(OpenAmount)), 0) AS decimal(19,2))
            FROM fin.OpenItem
            WHERE CompanyId = @companyId AND SourceDocumentType = @sourceDocumentType AND SourceDocumentId = @sourceDocumentId;
            """, new { companyId, sourceDocumentType = Type(sourceDocumentType), sourceDocumentId }, ct));

    public async Task<IReadOnlyDictionary<long, decimal>> GetAllocatedAmountsAsync(int companyId, string sourceDocumentType, IReadOnlyCollection<long> sourceDocumentIds,
        CancellationToken ct) =>
        (await session.Connection.QueryAsync<(long DocumentId, decimal Allocated)>(session.Sql("""
            SELECT o.SourceDocumentId, CAST(SUM(ABS(o.Amount) - ABS(o.OpenAmount)) AS decimal(19,2))
            FROM @ids AS x JOIN fin.OpenItem AS o ON o.SourceDocumentType = @sourceDocumentType AND o.SourceDocumentId = x.Id
            WHERE o.CompanyId = @companyId
            GROUP BY o.SourceDocumentId;
            """, new { companyId, sourceDocumentType = Type(sourceDocumentType), ids = Tvp.Ids(sourceDocumentIds, "core.BigIdList") }, ct)).ConfigureAwait(false))
        .ToDictionary(r => r.DocumentId, r => r.Allocated);

    // Tipul coloanei (varchar, SP-09): ca nvarchar, serverul ar citi toate partidele tipului in loc sa caute dupa tip si document (UX_OpenItem_Source).
    private static DbString Type(string sourceDocumentType) => new() { Value = sourceDocumentType, Length = 50, IsAnsi = true };
}
