using Erp.Core.Contracts;

namespace Erp.Purchasing.Contracts;

// Referatele de necesitate (02.04 A2 5.1, 7).

public sealed record ReferatAprobatLine(int? ItemVariantId, string? Description, decimal ApprovedQty, int? WarehouseId, DateOnly NeededBy);

/// <summary>Referatul a fost aprobat (ultimul nivel sau automat). Consumatori: Raportare (bugete pe centre de cost), notificarile A2.</summary>
public sealed record ReferatAprobat(long RequestId, string Number, int RequesterUserId, int? CostCenterId, int? ProjectId, decimal ApprovedValueRon,
    IReadOnlyList<ReferatAprobatLine> Lines) : IntegrationEvent;

/// <summary>Referatul a fost respins la un nivel de aprobare.</summary>
public sealed record ReferatRespins(long RequestId, string Number, int RequesterUserId, byte Level, string? Comment) : IntegrationEvent;

public static class PurchaseRequestErrorCodes
{
    public const string FieldRequired = "PURCH_REQUEST_FIELD_REQUIRED";
    public const string NotEditable = "PURCH_REQUEST_NOT_EDITABLE";
    public const string ApprovedQtyInvalid = "PURCH_APPROVED_QTY_INVALID";
}
