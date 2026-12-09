using Erp.Core.Contracts;
using Erp.Finance.Contracts.Accounting;

namespace Erp.FixedAssets.Contracts;

/// <summary>
/// Adaugarea unui cost la o investitie in curs (02.15 M2 5.1). CostKind: 1 factura (INC-FF), 2 bon de consum (INC-BC), 3 manopera si regia proprie, 4 dobanda.
/// Accounting doar pentru manopera proprie („231.INV = 722”, componenta ConstructionCost cu grupa investitiei si proiectul); factura si bonul sunt contate la sursa.
/// Consumator: C2.
/// </summary>
public sealed record InvestitieCostAdaugat(long ConstructionId, string Number, long CostId, byte CostKind, DateOnly CostDate, decimal Amount,
    string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId) : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}

/// <summary>
/// Stornarea unui cost al investitiei in curs (precizare M2.5): costul iese din acumulat; factura redevine de adaugat (legatura CIP_IN dezactivata). Accounting doar
/// pentru manopera proprie, cu IsReversal (nota de storno a notei costului). Consumator: C2.
/// </summary>
public sealed record InvestitieCostStornat(long ConstructionId, string Number, long CostId, byte CostKind, DateOnly ReversalDate, decimal Amount, string Reason)
    : IntegrationEvent, IAccountable
{
    public AccountingPayload? Accounting { get; init; }
}
