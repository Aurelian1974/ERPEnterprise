using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Reports;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Rapoartele partii M2 (fa.usp_AssetReport_*), citiri in sesiunea curenta.</summary>
public sealed class AssetReportStore(IDbSession session) : IAssetReportStore
{
    public async Task<IReadOnlyList<AssetWithoutCommissioningRow>> WithoutCommissioningAsync(int companyId, DateOnly today, int minAgeDays, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<WithoutCommissioningRow>(Command("fa.usp_AssetReport_WithoutCommissioning",
            new { CompanyId = companyId, Today = today.ToDateTime(TimeOnly.MinValue), MinAgeDays = minAgeDays }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetWithoutCommissioningRow(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, DateOnly.FromDateTime(r.IntakeDate),
            r.AgeDays, r.IntakeId, r.IntakeNumber, r.TransactionCode, r.LocationName, r.ResponsibleName, r.BookGross))];
    }

    public async Task<IReadOnlyList<ExpiringWarrantyDto>> WarrantyExpiringAsync(int companyId, DateOnly today, int days, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<WarrantyRow>(Command("fa.usp_AssetReport_WarrantyExpiring",
            new { CompanyId = companyId, Today = today.ToDateTime(TimeOnly.MinValue), Days = days }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new ExpiringWarrantyDto(r.Id, r.InventoryNumber, r.Name, r.AssetGroupCode, r.SerialNumber, DateOnly.FromDateTime(r.WarrantyUntil),
            r.DaysLeft, r.SupplierName, r.LocationName, r.ResponsibleName))];
    }

    public async Task<IReadOnlyList<AssetIntakeSummaryRow>> IntakesAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AssetIntakeSummaryRow>(Command("fa.usp_AssetReport_Intakes", new
        {
            CompanyId = companyId, DateFrom = from.ToDateTime(TimeOnly.MinValue), DateTo = to.ToDateTime(TimeOnly.MinValue),
        }, ct)).ConfigureAwait(false)];

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record WithoutCommissioningRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, DateTime IntakeDate, int AgeDays,
        long? IntakeId, string? IntakeNumber, string? TransactionCode, string? LocationName, string? ResponsibleName, decimal? BookGross);

    private sealed record WarrantyRow(long Id, string InventoryNumber, string Name, string AssetGroupCode, string? SerialNumber, DateTime WarrantyUntil,
        int DaysLeft, string? SupplierName, string? LocationName, string? ResponsibleName);
}
