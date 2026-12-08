using Erp.Core.Contracts;

namespace Erp.Sales.Contracts;

// Vanzari V7 (02.03, V7 5, 6): contractele publice ale rapoartelor, comisioanelor si jurnalului de exceptii.

/// <summary>Codurile exceptiilor din jurnal (V7 3.7); tehnice, comparate exact.</summary>
public static class SalesExceptionCodes
{
    public const string CreditRelease = "CREDIT_RELEASE";
    public const string PriceException = "PRICE_EXCEPTION";
    public const string OrderValueApproval = "ORDER_VALUE_APPROVAL";
    public const string CreditNoteApproval = "CREDIT_NOTE_APPROVAL";
    public const string SalesReassign = "SALES_REASSIGN";
    public const string PickDifference = "PICK_DIFFERENCE";
    public const string DeliveryReversedAfterDispatch = "DELIVERY_REVERSED_AFTER_DISPATCH";
    public const string ReturnPolicyOverride = "RETURN_POLICY_OVERRIDE";
}

/// <summary>
/// O exceptie aprobata (V7 3.7), scrisa in tranzactia documentului. Details e JSON scurt. Cu Reason gol si ReasonId dat, motivul se ia din nomenclatorul
/// motivelor (cod si denumire).
/// </summary>
public sealed record SalesExceptionDto(int CompanyId, string ExceptionCode, string DocType, long DocId, long? DocLineId, int? PartnerId, int? AgentId,
    decimal? AmountRon, string? Details, int RequestedBy, int ApprovedBy, string Reason, int? ReasonId = null);

/// <summary>Scris de V1–V6, in tranzactia documentului (V7 6).</summary>
public interface ISalesExceptionWriter
{
    Task WriteAsync(SalesExceptionDto exception, CancellationToken ct);
}

/// <summary>Un extras de comision aprobat sau exportat (V7 6): citit de salarizare (02.09) si de F5.</summary>
public sealed record CommissionStatementDto(long Id, string Number, int AgentId, string AgentName, int? EmployeeId, int? AgentPartnerId, int Year, int Month,
    decimal BaseAmountRon, decimal CommissionRon, decimal BonusRon, decimal AdjustmentRon, decimal TotalRon);

public interface ICommissionQueries
{
    Task<IReadOnlyList<CommissionStatementDto>> GetApprovedAsync(int companyId, int year, int month, CancellationToken ct);
}

/// <summary>Istoricul de vanzari al unui client pe o perioada (V7 6): citit de CRM si de portalul B2B.</summary>
public sealed record CustomerSalesSummaryDto(int PartnerId, decimal NetAmountRon, decimal QtyBase, int Invoices, DateOnly? LastInvoiceDate);

public interface ICustomerSalesQueries
{
    Task<CustomerSalesSummaryDto> GetSummaryAsync(int partnerId, DateOnly from, DateOnly to, CancellationToken ct);
}

/// <summary>Aprobarea unui extras de comision (V7 5.1). Consumatori: salarizarea (element variabil), Achizitii (agentul extern), F5.</summary>
public sealed record ExtrasComisionAprobat(long StatementId, int AgentId, int? EmployeeId, int? PartnerId, int Year, int Month, decimal TotalRon) : IntegrationEvent;

/// <summary>Prima zi in care realizatul trece de tinta (V7 5.1). Consumatori: notificarile.</summary>
public sealed record TintaDepasita(int TargetId, byte Dimension, int DimensionId, byte Measure, int Year, int Month) : IntegrationEvent;
