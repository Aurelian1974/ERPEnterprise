using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Reports;

/// <summary>Sectiunea de active a D406 anuale (fa.usp_Saft_Assets; 02.15 M7 6; pasul M7.6), citita de generatorul SAF-T Active din Finante.</summary>
public sealed class SaftAssetsQuery(IDbSession session) : ISaftAssetsQuery
{
    public async Task<SaftAssetsDto> GetAsync(int companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("fa.usp_Saft_Assets",
            new { CompanyId = companyId, FromMonth = Month(from), ToMonth = Month(to) }, session.Transaction, 300, CommandType.StoredProcedure,
            cancellationToken: ct));
        var assets = (await grid.ReadAsync<AssetRow>()).Select(r => new SaftAssetDto(r.AssetId, r.InventoryNumber ?? r.AssetId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            r.AccountCode, r.Name, DateOnly.FromDateTime(r.IntakeDate), DateOnly.FromDateTime(r.CommissioningDate ?? r.IntakeDate), r.ValuationClass,
            r.UsefulLifeMonths ?? 0, MethodName(r.DepreciationMethod), r.GrossBegin, r.GrossEnd, r.Additions, r.Transfers, r.Disposals, r.BookValueBegin,
            r.DepreciationForPeriod, r.Appreciation, r.Impairment, r.AccumulatedDepreciation, r.BookValueEnd, Supplier(r), r.InvestmentSupport)).ToList();
        var transactions = (await grid.ReadAsync<TransactionRow>()).Select(r => new SaftAssetTransactionDto(r.Id,
            r.InventoryNumber ?? r.AssetId.ToString(System.Globalization.CultureInfo.InvariantCulture), r.TypeCode, TypeName(r.TypeCode),
            DateOnly.FromDateTime(r.TransactionDate), r.DocumentType, r.DocumentId, r.DocumentNumber, r.AcquisitionCost, r.BookValue, r.Amount)).ToList();
        return new SaftAssetsDto(assets, transactions);
    }

    /// <summary>Denumirea codului din nomenclatorul ANAF al miscarilor de active (RO_SAFT_SchemaDefCod, foaia „Nomenclator imobilizari”).</summary>
    public static string TypeName(string code) => code switch
    {
        "10" => "Achiziție",
        "20" => "Vânzare",
        "30" => "Amortizare",
        "40" => "Transfer intern",
        "50" => "Casare mijloace fixe",
        "60" => "Reevaluare negativă",
        "70" => "Reevaluare pozitivă",
        "80" => "Plus de inventar",
        "90" => "Minus de inventar",
        "100" => "Ajustare de valoare negativă",
        "110" => "Reversare ajustare de valoare",
        "120" => "Bunuri acordate cu titlu gratuit",
        _ => "Alte tranzacții",
    };

    public static string MethodName(byte? method) => method switch
    {
        2 => "degresiva",
        3 => "accelerata",
        4 => "pe unitati de productie",
        5 => "fara amortizare",
        _ => "liniara",
    };

    private static SaftAssetSupplierDto? Supplier(AssetRow r) => r.SupplierName is null ? null
        : new SaftAssetSupplierDto(r.SupplierName, string.IsNullOrWhiteSpace(r.SupplierFiscalCode) ? r.SupplierCode! : r.SupplierFiscalCode.Trim(),
            r.SupplierAddress, r.SupplierCity, r.SupplierCountryCode ?? "RO", r.SupplierIsEu);

    private static DateTime Month(DateOnly day) => new(day.Year, day.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);

    private sealed record AssetRow(long AssetId, string? InventoryNumber, string AccountCode, string Name, DateTime IntakeDate, DateTime? CommissioningDate,
        string ValuationClass, short? UsefulLifeMonths, byte? DepreciationMethod, decimal GrossBegin, decimal GrossEnd, decimal Additions, decimal Transfers,
        decimal Disposals, decimal BookValueBegin, decimal DepreciationForPeriod, decimal Appreciation, decimal Impairment, decimal AccumulatedDepreciation,
        decimal BookValueEnd, string? SupplierName, string? SupplierCode, string? SupplierFiscalCode, string? SupplierAddress, string? SupplierCity,
        string? SupplierCountryCode, decimal InvestmentSupport, bool SupplierIsEu);

    private sealed record TransactionRow(long Id, long AssetId, string? InventoryNumber, string MovementType, string TypeCode, string DocumentType,
        long DocumentId, string? DocumentNumber, DateTime TransactionDate, decimal AcquisitionCost, decimal BookValue, decimal Amount);
}
