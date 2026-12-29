using Dapper;
using Erp.Data;

namespace Erp.Finance.Infrastructure.Accounting;

/// <summary>Randurile de TVA pe tip de operatiune si cota (R207), ca parametru fin.VatRateAmountList; fara randuri, partida sau partea exigibila e proportionala.</summary>
internal static class VatRateAmountTable
{
    public static SqlMapper.ICustomQueryParameter Create(
        IEnumerable<(string OperationTypeCode, string VatRateCode, decimal VatRatePercent, decimal BaseRon, decimal VatRon, decimal VatOnCollectionRon)> rates)
    {
        var table = Tvp.Create(("OperationTypeCode", typeof(string)), ("VatRateCode", typeof(string)), ("VatRatePercent", typeof(decimal)), ("BaseRon", typeof(decimal)),
            ("VatRon", typeof(decimal)), ("VatOnCollectionRon", typeof(decimal)));
        foreach (var r in rates)
        {
            table.AddRow(r.OperationTypeCode, r.VatRateCode, r.VatRatePercent, r.BaseRon, r.VatRon, r.VatOnCollectionRon);
        }

        return table.AsTableValuedParameter("fin.VatRateAmountList");
    }
}
