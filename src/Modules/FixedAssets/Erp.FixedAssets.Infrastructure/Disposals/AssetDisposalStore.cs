using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Disposals;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Disposals;

/// <summary>Iesirile (fa.usp_AssetDisposal_*), in tranzactia sesiunii.</summary>
public sealed class AssetDisposalStore(IDbSession session) : IAssetDisposalStore
{
    public async Task<IReadOnlyList<AssetDisposalListItemDto>> ListAsync(int companyId, byte? status, string? kind, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_AssetDisposal_List",
            new { CompanyId = companyId, Status = status, Kind = kind }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetDisposalListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.DocumentDate), r.TransactionCode, r.DisposalKind,
            r.Status, r.ReasonName, r.PartnerName, r.ApprovedAt, r.AssetCount, FaAmounts.Money(r.GrossValue), FaAmounts.Money(r.NetValue)))];
    }

    public async Task<AssetDisposalData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetDisposal_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = await grid.ReadAsync<AssetDisposalLineData>().ConfigureAwait(false);
        var books = await grid.ReadAsync<AssetDisposalBookData>().ConfigureAwait(false);
        var members = await grid.ReadAsync<AssetDisposalMemberDto>().ConfigureAwait(false);
        var recoveries = await grid.ReadAsync<AssetDisposalRecoveryData>().ConfigureAwait(false);
        var charges = (await grid.ReadAsync<ChargeRow>().ConfigureAwait(false)).Select(c => new AssetDisposalChargeData(c.AssetId, c.Treatment, c.EmployeeId,
            c.EmployeeName, c.PartnerId, c.PartnerName, c.Amount, Date(c.DueDate), c.DecisionRef, c.IsCalamity)).ToList();
        IReadOnlyList<AssetDisposalInUseItemDto> items = [];
        InUseLinkRow? link = null;
        if (h.DisposalKind == DisposalKinds.ToInventoryObject)
        {
            using var extra = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetDisposal_InUseItems", new { CompanyId = companyId, Id = id }, ct))
                .ConfigureAwait(false);
            items = [.. await extra.ReadAsync<AssetDisposalInUseItemDto>().ConfigureAwait(false)];
            link = await extra.ReadSingleOrDefaultAsync<InUseLinkRow>().ConfigureAwait(false);
        }

        return new AssetDisposalData(h.Id, h.TransactionTypeId, h.TransactionCode, h.TransactionName, h.DisposalKind, h.Number,
            DateOnly.FromDateTime(h.DocumentDate), h.ReasonId, h.ReasonName, h.PartnerId, h.PartnerName, h.SourceDocumentType, h.SourceDocumentId,
            h.ApprovedAt, h.ApprovedByName, h.Status, h.Notes, h.ValidatedAt, Date(h.ReversalDate), h.ReversalReason, h.CreatedAt, h.CreatedBy,
            [.. lines], [.. books], [.. members], h.RecoveryWarehouseId, h.RecoveryStockDocumentId, h.RecoveryStockNumber, [.. recoveries], h.RowVersion)
        {
            ContractRef = h.ContractRef, IsSponsorship = h.IsSponsorship, InvestmentAccountCode = h.InvestmentAccountCode, ToInUseCause = h.ToInUseCause, Charges = charges,
            InUseItems = items, InUseIssueId = link?.InUseIssueId, InUseIssueNumber = link?.InUseIssueNumber,
        };
    }

    public Task SetInUseItemsAsync(int companyId, long id, IReadOnlyList<DisposalInUseItemInput> items, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fa.usp_AssetDisposal_SetInUseItems", new
        {
            CompanyId = companyId, Id = id, Items = JsonSerializer.Serialize(items.Select(i => new { a = i.AssetId, i = i.ItemId })),
        }, ct));

    public async Task<DisposalInUseContext> InUseContextAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetDisposal_InUseSources", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var lines = (await grid.ReadAsync<DisposalInUseSource>().ConfigureAwait(false)).ToList();
        var transaction = await grid.ReadSingleOrDefaultAsync<int?>().ConfigureAwait(false);
        var issue = await grid.ReadSingleOrDefaultAsync<long?>().ConfigureAwait(false);
        return new DisposalInUseContext(lines, transaction, issue);
    }

    public Task<byte[]> SetInUseIssueAsync(int companyId, long id, long inUseIssueId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_AssetDisposal_SetInUseIssue",
            new { CompanyId = companyId, Id = id, InUseIssueId = inUseIssueId }, ct));

    public async Task<SavedAssetDisposal> SaveAsync(AssetDisposalRecord record, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetDisposal_Save", new
        {
            record.Id, record.CompanyId, UserId = userId, record.TransactionTypeId, record.DisposalKind, DocumentDate = Date(record.DocumentDate),
            record.ReasonId, record.PartnerId, record.SourceDocumentType, record.SourceDocumentId, record.Notes, record.RowVersion,
            Lines = LineTable(record.Lines), Members = MemberTable(record.Members), record.RecoveryWarehouseId,
            Recoveries = RecoveryTable(record.Recoveries), record.ContractRef, record.IsSponsorship, record.InvestmentAccountCode,
            Charges = ChargeTable(record.Charges), record.ToInUseCause,
        }, ct)).ConfigureAwait(false);
        return new SavedAssetDisposal(row.Id, row.RowVersion);
    }

    public async Task<SavedAssetDisposal> ApproveAsync(int companyId, int userId, long id, byte[] rowVersion, bool approve, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetDisposal_Approve",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Approve = approve }, ct)).ConfigureAwait(false);
        return new SavedAssetDisposal(row.Id, row.RowVersion);
    }

    public Task<PostedAssetDisposal> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, CancellationToken ct) =>
        PostedAsync("fa.usp_AssetDisposal_Validate", new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number }, ct);

    public Task<PostedAssetDisposal> ReverseAsync(int companyId, int userId, long id, byte[]? rowVersion, DateOnly reversalDate, string reason,
        bool fromInvoice, CancellationToken ct, bool late = false) =>
        ReversedAsync(new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = Date(reversalDate), Reason = reason,
            FromInvoice = fromInvoice, Late = late,
        }, ct);

    private async Task<PostedAssetDisposal> ReversedAsync(object parameters, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetDisposal_Reverse", parameters, ct)).ConfigureAwait(false);
        var effects = (await grid.ReadAsync<DisposalEffect>().ConfigureAwait(false)).ToList();
        var state = await grid.ReadSingleAsync<ReversedRow>().ConfigureAwait(false);
        return new PostedAssetDisposal(effects, state.RowVersion, state.IsLate);
    }

    private sealed record ReversedRow(byte[] RowVersion, bool IsLate);

    public async Task<SavedAssetDisposal> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetDisposal_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new SavedAssetDisposal(row.Id, row.RowVersion);
    }

    public Task<byte[]> SetRecoveryAsync(int companyId, long id, int? stockDocumentId, string? stockNumber, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_AssetDisposal_SetRecovery",
            new { CompanyId = companyId, Id = id, StockDocumentId = stockDocumentId, StockNumber = stockNumber }, ct));

    public async Task<IReadOnlyList<RecoveryVariantDto>> SearchRecoveryVariantsAsync(string? search, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<RecoveryVariantDto>(Command("fa.usp_RecoveryVariant_Search", new { Search = search }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<SaleableAssetDto>> SearchSaleableAsync(int companyId, string? search, long? salesInvoiceId, DateOnly date,
        CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<SaleableAssetDto>(Command("fa.usp_AssetSale_Search",
            new { CompanyId = companyId, Search = search, SalesInvoiceId = salesInvoiceId, Date = Date(date) }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<SaleableAssetDto>> GetSaleableAsync(int companyId, IReadOnlyList<long> assetIds, DateOnly date, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<SaleableAssetDto>(Command("fa.usp_AssetSale_Get",
            new { CompanyId = companyId, Date = Date(date), Assets = AssetIds(assetIds) }, ct)).ConfigureAwait(false)];

    public async Task<IReadOnlyList<SaleableAssetDto>> ReserveForSaleAsync(int companyId, int userId, long salesInvoiceId, DateOnly date,
        IReadOnlyList<long> assetIds, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<SaleableAssetDto>(Command("fa.usp_AssetSale_Reserve", new
        {
            CompanyId = companyId, UserId = userId, SalesInvoiceId = salesInvoiceId, Date = Date(date), Assets = AssetIds(assetIds),
        }, ct)).ConfigureAwait(false)];

    private static SqlMapper.ICustomQueryParameter AssetIds(IEnumerable<long> assetIds)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(long));
        foreach (var id in assetIds.Distinct())
        {
            table.Rows.Add(id);
        }

        return table.AsTableValuedParameter("fa.AssetIdList");
    }

    public async Task<IReadOnlyList<AssetSalePreviewBook>> PreviewSaleAsync(int companyId, long assetId, DateOnly date, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AssetSalePreviewBook>(Command("fa.usp_AssetSale_Preview",
            new { CompanyId = companyId, AssetId = assetId, Date = Date(date) }, ct)).ConfigureAwait(false)];

    public Task<AssetSaleTransaction?> SaleTransactionAsync(int companyId, int partnerId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<AssetSaleTransaction?>(Command("fa.usp_AssetSale_Transaction",
            new { CompanyId = companyId, PartnerId = partnerId }, ct));

    public Task<GroupTransferIntake?> GroupTransferIntakeAsync(int companyId, long disposalId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<GroupTransferIntake?>(Command("fa.usp_GroupTransfer_Intake",
            new { CompanyId = companyId, AssetDisposalId = disposalId }, ct));

    public async Task<GroupTransferSource> GroupTransferSourceAsync(int companyId, long disposalId, int targetCompanyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_GroupTransfer_Source",
            new { CompanyId = companyId, AssetDisposalId = disposalId, TargetCompanyId = targetCompanyId }, ct)).ConfigureAwait(false);
        var head = await grid.ReadSingleAsync<GroupTransferHeadRow>().ConfigureAwait(false);
        var lines = (await grid.ReadAsync<GroupTransferLineRow>().ConfigureAwait(false)).Select(r => new GroupTransferLine(r.DisposalLineId, r.AssetId,
            r.InventoryNumber, r.Name, r.ItemId, r.ItemVariantId, r.ClassificationId, r.GroupCode, r.TargetGroupId, r.IncomeAmount, r.SerialNumber, r.ManufactureYear,
            r.WarrantyUntil is { } w ? DateOnly.FromDateTime(w) : null)).ToList();
        var books = (await grid.ReadAsync<GroupTransferBook>().ConfigureAwait(false)).ToList();
        return new GroupTransferSource(head.TransactionTypeId, head.SellerPartnerId, head.Number, DateOnly.FromDateTime(head.DocumentDate), lines, books);
    }

    public async Task<IReadOnlyList<GroupTransferRemaining>> GroupTransferRemainingAsync(int companyId, long intakeId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<GroupTransferRemaining>(Command("fa.usp_GroupTransfer_Lives",
            new { CompanyId = companyId, AssetIntakeId = intakeId }, ct)).ConfigureAwait(false)];

    private sealed record GroupTransferLineRow(long DisposalLineId, long AssetId, string InventoryNumber, string Name, int? ItemId, int? ItemVariantId,
        int? ClassificationId, string GroupCode, int TargetGroupId, decimal IncomeAmount, string? SerialNumber, short? ManufactureYear, DateTime? WarrantyUntil);

    private sealed record GroupTransferHeadRow(int TransactionTypeId, int? SellerPartnerId, string? Number, DateTime DocumentDate);

    public Task<long?> FindBySourceAsync(int companyId, string sourceDocumentType, long sourceDocumentId, CancellationToken ct) =>
        session.Connection.QuerySingleOrDefaultAsync<long?>(Command("fa.usp_AssetDisposal_FindBySource",
            new { CompanyId = companyId, SourceDocumentType = sourceDocumentType, SourceDocumentId = sourceDocumentId }, ct));

    public Task AdjustIncomeAsync(int companyId, int userId, string sourceDocumentType, long salesInvoiceId, long creditNoteId, DateOnly date,
        IReadOnlyList<AssetSaleIncomeAdjustmentLine> lines, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("CreditNoteLineId", typeof(long));
        table.Columns.Add("AssetId", typeof(long));
        table.Columns.Add("Amount", typeof(decimal));
        foreach (var l in lines)
        {
            table.Rows.Add(l.CreditNoteLineId, l.AssetId, l.AmountRon);
        }

        return session.Connection.ExecuteAsync(Command("fa.usp_AssetDisposal_AdjustIncome", new
        {
            CompanyId = companyId, SourceDocumentType = sourceDocumentType, SalesInvoiceId = salesInvoiceId, CreditNoteId = creditNoteId,
            AdjustmentDate = date.ToDateTime(TimeOnly.MinValue), Lines = table.AsTableValuedParameter("fa.AssetSaleIncomeAdjustmentList"), UserId = userId,
        }, ct));
    }

    public Task ConfirmRecoveryAsync(int companyId, int stockDocumentId, string stockNumber, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fa.usp_Recovery_Confirm",
            new { CompanyId = companyId, StockDocumentId = stockDocumentId, StockNumber = stockNumber }, ct));

    private static SqlMapper.ICustomQueryParameter RecoveryTable(IEnumerable<AssetDisposalRecoveryRecord> recoveries)
    {
        var table = new DataTable();
        table.Columns.Add("ItemVariantId", typeof(int));
        table.Columns.Add("Qty", typeof(decimal));
        table.Columns.Add("UnitPrice", typeof(decimal));
        table.Columns.Add("Amount", typeof(decimal));
        foreach (var r in recoveries)
        {
            table.Rows.Add(r.ItemVariantId, r.Qty, r.UnitPrice, r.Amount);
        }

        return table.AsTableValuedParameter("fa.AssetDisposalRecoveryList");
    }

    private static SqlMapper.ICustomQueryParameter ChargeTable(IEnumerable<AssetDisposalChargeInput> charges)
    {
        var table = new DataTable();
        table.Columns.Add("AssetId", typeof(long));
        table.Columns.Add("Treatment", typeof(byte));
        table.Columns.Add("EmployeeId", typeof(int));
        table.Columns.Add("PartnerId", typeof(int));
        table.Columns.Add("Amount", typeof(decimal));
        table.Columns.Add("DueDate", typeof(DateTime));
        table.Columns.Add("DecisionRef", typeof(string));
        table.Columns.Add("IsCalamity", typeof(bool));
        foreach (var c in charges)
        {
            table.Rows.Add(c.AssetId, c.Treatment, (object?)c.EmployeeId ?? DBNull.Value, (object?)c.PartnerId ?? DBNull.Value, (object?)c.Amount ?? DBNull.Value,
                (object?)Date(c.DueDate) ?? DBNull.Value, (object?)c.DecisionRef ?? DBNull.Value, c.IsCalamity);
        }

        return table.AsTableValuedParameter("fa.AssetDisposalChargeList");
    }

    private async Task<PostedAssetDisposal> PostedAsync(string procedure, object parameters, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command(procedure, parameters, ct)).ConfigureAwait(false);
        var effects = (await grid.ReadAsync<DisposalEffect>().ConfigureAwait(false)).ToList();
        var rowVersion = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        return new PostedAssetDisposal(effects, rowVersion);
    }

    private static SqlMapper.ICustomQueryParameter LineTable(IEnumerable<AssetDisposalLineInput> lines)
    {
        var table = new DataTable();
        table.Columns.Add("AssetId", typeof(long));
        table.Columns.Add("SourceLineId", typeof(long));
        table.Columns.Add("IncomeAmount", typeof(decimal));
        table.Columns.Add("ConditionNote", typeof(string));
        table.Columns.Add("ContractValue", typeof(decimal));
        foreach (var line in lines)
        {
            table.Rows.Add(line.AssetId, (object?)line.SourceLineId ?? DBNull.Value, (object?)line.IncomeAmount ?? DBNull.Value,
                (object?)line.ConditionNote ?? DBNull.Value, (object?)line.ContractValue ?? DBNull.Value);
        }

        return table.AsTableValuedParameter("fa.AssetDisposalLineList");
    }

    private static SqlMapper.ICustomQueryParameter MemberTable(IEnumerable<DisposalMemberInput> members)
    {
        var table = new DataTable();
        table.Columns.Add("EmployeeId", typeof(int));
        table.Columns.Add("IsChairman", typeof(bool));
        table.Columns.Add("Role", typeof(string));
        foreach (var member in members)
        {
            table.Rows.Add(member.EmployeeId, member.IsChairman, (object?)member.Role?.Trim() ?? DBNull.Value);
        }

        return table.AsTableValuedParameter("fa.AssetDisposalMemberList");
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime DocumentDate, string TransactionCode, string DisposalKind, byte Status, string? ReasonName,
        string? PartnerName, DateTime? ApprovedAt, int AssetCount, decimal? GrossValue, decimal? NetValue);

    private sealed record ChargeRow(long AssetId, byte Treatment, int? EmployeeId, string? EmployeeName, int? PartnerId, string? PartnerName, decimal? Amount,
        DateTime? DueDate, string? DecisionRef, bool IsCalamity);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string TransactionName, string DisposalKind, string? Number,
        DateTime DocumentDate, int? ReasonId, string? ReasonName, int? PartnerId, string? PartnerName, string? SourceDocumentType, long? SourceDocumentId,
        DateTime? ApprovedAt, string? ApprovedByName, byte Status, string? Notes, DateTime? ValidatedAt, DateTime? ReversalDate, string? ReversalReason,
        DateTime CreatedAt, int CreatedBy, int? RecoveryWarehouseId, int? RecoveryStockDocumentId, string? RecoveryStockNumber, byte[] RowVersion,
        string? ContractRef, bool IsSponsorship, string? InvestmentAccountCode, byte? ToInUseCause);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record InUseLinkRow(long? InUseIssueId, string? InUseIssueNumber);
}
