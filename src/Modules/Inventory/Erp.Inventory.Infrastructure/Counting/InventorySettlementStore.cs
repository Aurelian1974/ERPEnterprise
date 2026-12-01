using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.Inventory.Application;
using Erp.Inventory.Application.Counting;
using Erp.Inventory.Domain;
using Microsoft.Data.SqlClient;

namespace Erp.Inventory.Infrastructure.Counting;

/// <summary>
/// Stabilirea diferentelor de inventar (02.05, S6 3.5–3.7): propunerea, stabilirea pe diferente, perechile, incheierea, aprobarea, normele de
/// perisabilitate si grupele de confuzie; sumele si cantitatile se formateaza ca text.
/// </summary>
public sealed class InventorySettlementStore(IDbSession session) : IInventorySettlementStore
{
    private static readonly InventorySqlErrors Errors = new();

    private static async Task<T> Translated<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (SqlException e) when (Errors.Errors.TryGetValue(e.Number, out var error))
        {
            throw new ErpException(error.Kind, error.Code, e.Message, e);
        }
    }

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    public async Task<InventorySettlementDto?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_InventoryCount_Settlement", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        if (grid.IsConsumed)
        {
            return null;
        }

        var s = await grid.ReadSingleOrDefaultAsync<SummaryRow>().ConfigureAwait(false);
        if (s is null)
        {
            return null;
        }

        var shrinkage = (await grid.ReadAsync<ShrinkageRow>().ConfigureAwait(false))
            .Select(r => new ShrinkageRowDto(r.ItemVariantId, r.VariantCode, r.VariantName, r.ShrinkageNormId, Quantity.Format(r.Percent), r.Base, r.LegalReference,
                Date(r.FromDate), Quantity.Format(r.BaseQty), Quantity.Format(r.AdmittedQty), Quantity.Format(r.MinusQty), Quantity.Format(r.ShrinkageQty)))
            .ToList();
        var pairs = (await grid.ReadAsync<PairRow>().ConfigureAwait(false))
            .Select(p => new SettlementPairDto(p.Id, p.Kind, p.MinusDifferenceId, p.MinusVariantCode, p.MinusLotCode, p.PlusDifferenceId, p.PlusVariantCode,
                p.PlusLotCode, p.ConfusableGroupCode, Quantity.Format(p.Qty), Quantity.Format(p.MinusUnitCost), Quantity.Format(p.PlusUnitCost),
                Quantity.Format(p.ValueDiff), p.IsProposed))
            .ToList();
        var imputations = (await grid.ReadAsync<ImputationRow>().ConfigureAwait(false))
            .Select(i => new ImputationDto(i.Id, i.InventoryDifferenceId, i.InventoryCompensationId, i.EmployeeId, i.PartnerId, i.PersonName,
                Quantity.Format(i.SharePct), Quantity.Format(i.Amount), Quantity.Format(i.VatPercent), Quantity.Format(i.VatAmount)))
            .ToList();
        return new InventorySettlementDto(new SettlementSummaryDto(s.Id, (InventoryCountStatus)s.Status, s.RowVersion, s.SettledAt, s.ApprovedAt,
            Quantity.Format(s.PlusValue), Quantity.Format(s.MinusValue), Quantity.Format(s.NetMinusValue), Quantity.Format(s.ShrinkageValue),
            Quantity.Format(s.CompensatedValue), Quantity.Format(s.LotCorrectionValue), Quantity.Format(s.ChargeableValue), Quantity.Format(s.NonChargeableValue),
            Quantity.Format(s.UnsettledValue), s.UnsettledLines, Quantity.Format(s.ApprovalThreshold), s.NeedsApproval), shrinkage, pairs, imputations);
    }

    public Task<SettlementProposed> ProposeAsync(int companyId, long id, int userId, CancellationToken ct) =>
        Translated(() => session.Connection.QuerySingleAsync<SettlementProposed>(Command("inv.usp_InventoryCount_ProposeSettlement",
            new { CompanyId = companyId, Id = id, UserId = userId }, ct)));

    public Task<DifferenceSettled> SettleAsync(int companyId, DifferenceSettlement settlement, int userId, CancellationToken ct)
    {
        var table = new DataTable();
        table.Columns.Add("RowNo", typeof(int));
        table.Columns.Add("EmployeeId", typeof(int));
        table.Columns.Add("PartnerId", typeof(int));
        table.Columns.Add("SharePct", typeof(decimal));
        var row = 0;
        foreach (var (employeeId, partnerId, share) in settlement.Imputations)
        {
            table.Rows.Add(++row, (object?)employeeId ?? DBNull.Value, (object?)partnerId ?? DBNull.Value, share);
        }

        return Translated(() => session.Connection.QuerySingleAsync<DifferenceSettled>(Command("inv.usp_InventoryDifference_Settle", new
        {
            CompanyId = companyId, settlement.InventoryCountId, settlement.Id, settlement.ShrinkageQty, settlement.ChargeableQty, settlement.NonChargeableQty,
            settlement.NonChargeableReason, settlement.ReplacementPrice, Imputations = table.AsTableValuedParameter("inv.tt_Imputation"), settlement.RowVersion,
            UserId = userId,
        }, ct)));
    }

    public Task<int> SavePairAsync(int companyId, long countId, byte kind, long minusId, long plusId, decimal qty, int? employeeId, int userId,
        CancellationToken ct) =>
        Translated(() => session.Connection.QuerySingleAsync<int>(Command("inv.usp_InventoryCompensation_Save", new
        {
            CompanyId = companyId, InventoryCountId = countId, Kind = kind, MinusDifferenceId = minusId, PlusDifferenceId = plusId, Qty = qty,
            EmployeeId = employeeId, UserId = userId,
        }, ct)));

    public Task DeletePairAsync(int companyId, long countId, int id, int userId, CancellationToken ct) =>
        Translated(() => session.Connection.ExecuteAsync(Command("inv.usp_InventoryCompensation_Delete",
            new { CompanyId = companyId, InventoryCountId = countId, Id = id, UserId = userId }, ct)));

    public Task<SettlementChanged> ChangeAsync(int companyId, long id, byte action, byte[] rowVersion, int userId, CancellationToken ct) =>
        Translated(async () =>
        {
            var r = await session.Connection.QuerySingleAsync<ChangedRow>(Command("inv.usp_InventoryCount_Settlement_Change",
                new { CompanyId = companyId, Id = id, Action = action, RowVersion = rowVersion, UserId = userId }, ct)).ConfigureAwait(false);
            return new SettlementChanged(r.Id, r.Number, r.RowVersion, (InventoryCountStatus)r.Status, r.NeedsApproval, r.IsApproved);
        });

    public async Task<IReadOnlyList<ShrinkageNormDto>> NormsAsync(int companyId, CancellationToken ct) =>
        (await session.Connection.QueryAsync<NormRow>(Command("inv.usp_ShrinkageNorm_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false))
        .Select(n => new ShrinkageNormDto(n.Id, n.ItemGroupId, n.ItemGroupName, n.ItemId, n.ItemCode, n.ItemName, n.WarehouseKind, Quantity.Format(n.Percent), n.Base,
            n.LegalReference, DateOnly.FromDateTime(n.ValidFrom), Date(n.ValidTo), n.RowVersion))
        .ToList();

    public Task<InventorySaved> SaveNormAsync(int companyId, SaveShrinkageNorm norm, int userId, CancellationToken ct) =>
        Translated(() => session.Connection.QuerySingleAsync<InventorySaved>(Command("inv.usp_ShrinkageNorm_Save", new
        {
            CompanyId = companyId, norm.Id, norm.ItemGroupId, norm.ItemId, norm.WarehouseKind, Percent = Quantity.ParseOptional(norm.Percent) ?? 0, norm.Base,
            LegalReference = string.IsNullOrWhiteSpace(norm.LegalReference) ? null : norm.LegalReference.Trim(), ValidFrom = Date(norm.ValidFrom),
            ValidTo = Date(norm.ValidTo), norm.RowVersion, UserId = userId,
        }, ct)));

    public async Task<IReadOnlyList<ConfusableGroupDto>> GroupsAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("inv.usp_ConfusableGroup_List", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        var groups = (await grid.ReadAsync<GroupRow>().ConfigureAwait(false)).ToList();
        var items = (await grid.ReadAsync<GroupItemRow>().ConfigureAwait(false)).ToLookup(i => i.ConfusableGroupId);
        return groups.Select(g => new ConfusableGroupDto(g.Id, g.Code, g.Name, g.DecisionNo, Date(g.DecisionDate), DateOnly.FromDateTime(g.ValidFrom), Date(g.ValidTo),
            g.RowVersion, items[g.Id].Select(i => new ConfusableGroupItemDto(i.ItemVariantId, i.VariantCode, i.VariantName)).ToList())).ToList();
    }

    public Task<InventorySaved> SaveGroupAsync(int companyId, SaveConfusableGroup group, int userId, CancellationToken ct)
    {
        var ids = new DataTable();
        ids.Columns.Add("Id", typeof(int));
        foreach (var id in group.ItemVariantIds.Distinct())
        {
            ids.Rows.Add(id);
        }

        return Translated(() => session.Connection.QuerySingleAsync<InventorySaved>(Command("inv.usp_ConfusableGroup_Save", new
        {
            CompanyId = companyId, group.Id, Code = group.Code.Trim(), Name = group.Name.Trim(),
            DecisionNo = string.IsNullOrWhiteSpace(group.DecisionNo) ? null : group.DecisionNo.Trim(), DecisionDate = Date(group.DecisionDate),
            ValidFrom = Date(group.ValidFrom), ValidTo = Date(group.ValidTo), Variants = ids.AsTableValuedParameter("inv.IdList"), group.RowVersion, UserId = userId,
        }, ct)));
    }

    private sealed record SummaryRow(long Id, byte Status, byte[] RowVersion, DateTime? SettledAt, DateTime? ApprovedAt, decimal PlusValue, decimal MinusValue,
        decimal NetMinusValue, decimal ShrinkageValue, decimal CompensatedValue, decimal LotCorrectionValue, decimal ChargeableValue, decimal NonChargeableValue,
        decimal UnsettledValue, int UnsettledLines, decimal? ApprovalThreshold, bool NeedsApproval);

    private sealed record ShrinkageRow(int ItemVariantId, string VariantCode, string VariantName, int? ShrinkageNormId, decimal? Percent, byte? Base,
        string? LegalReference, DateTime? FromDate, decimal BaseQty, decimal AdmittedQty, decimal MinusQty, decimal ShrinkageQty);

    private sealed record PairRow(int Id, byte Kind, long MinusDifferenceId, string MinusVariantCode, string? MinusLotCode, long PlusDifferenceId,
        string PlusVariantCode, string? PlusLotCode, string? ConfusableGroupCode, decimal Qty, decimal MinusUnitCost, decimal PlusUnitCost, decimal ValueDiff,
        bool IsProposed);

    private sealed record ImputationRow(int Id, long? InventoryDifferenceId, int? InventoryCompensationId, int? EmployeeId, int? PartnerId, string? PersonName,
        decimal SharePct, decimal Amount, decimal VatPercent, decimal VatAmount);

    private sealed record ChangedRow(long Id, string Number, byte[] RowVersion, byte Status, bool NeedsApproval, bool IsApproved);

    private sealed record NormRow(int Id, int? ItemGroupId, string? ItemGroupName, int? ItemId, string? ItemCode, string? ItemName, byte? WarehouseKind,
        decimal Percent, byte Base, string? LegalReference, DateTime ValidFrom, DateTime? ValidTo, byte[] RowVersion);

    private sealed record GroupRow(int Id, string Code, string Name, string? DecisionNo, DateTime? DecisionDate, DateTime ValidFrom, DateTime? ValidTo,
        byte[] RowVersion);

    private sealed record GroupItemRow(int ConfusableGroupId, int ItemVariantId, string VariantCode, string VariantName);
}
