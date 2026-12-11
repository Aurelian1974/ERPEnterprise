using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.FixedAssets.Contracts;

/// <summary>O pozitie de evidenta creata sau anulata de o dare in folosinta: articolul, primitorul, cantitatea si valoarea (02.15 M6 5).</summary>
public sealed record InUsePositionValue(long InUseRecordId, int ItemId, string ItemName, int? EmployeeId, int? LocationId, int? CostCenterId,
    string? IndividualNumber, decimal Quantity, decimal Value);

/// <summary>
/// Darea in folosinta a obiectelor de inventar (02.15 M6 5, pasul M6.1), la validarea OBF sau la stornarea ei (IsReversal, sumele cu semn opus).
/// Accounting: nota extrabilantiera „8039” debit (componenta InUseValue, partida simpla), numai la darea din bonul de consum; preluarea initiala
/// (OBF-INI) nu are nota, soldul 8039 vine din balanta de deschidere. Consumatori: C2 (nota), C3 (concordanta IN_USE).
/// </summary>
public sealed record ObiectInventarDatInFolosinta(long InUseIssueId, string Number, string TransactionCode, DateOnly DocumentDate, long? SourceStockIssueId,
    bool IsReversal, IReadOnlyList<InUsePositionValue> Positions) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}
