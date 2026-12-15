CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Intrarea cu liniile (fisele) si regimurile lor (02.15 M2 3.4; ecranul m2-04). Trei seturi: antetul, liniile, regimurile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id, i.TransactionTypeId, t.Code AS TransactionCode, t.Behavior, i.Number, i.DocumentDate, i.AccountingDate, i.AcquisitionModeId,
           m.Code AS AcquisitionModeCode, i.PartnerId, p.Name AS PartnerName, i.SourceDocumentRef, i.CurrencyCode, i.ExchangeRate, i.CommissionImmediately,
           i.Status, i.Notes, i.ValidatedAt, i.ReversalDate, i.ReversalReason, i.CreatedAt, i.CreatedBy, i.RowVersion
    FROM fa.AssetIntake AS i
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    JOIN fa.AcquisitionMode AS m ON m.Id = i.AcquisitionModeId
    LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId
    WHERE i.Id = @Id AND i.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.AssetId, a.InventoryNumber, a.Name, a.ItemId, a.ItemVariantId, a.AssetGroupId, g.Code AS AssetGroupCode, a.ClassificationId,
           c.Code AS ClassificationCode, l.IntakeValue, l.NonDeductibleVat, l.AdditionalCost, l.LocationId, l.ResponsibleEmployeeId, l.CostCenterId,
           l.DepartmentId, a.SerialNumber, a.ManufactureYear, a.WarrantyUntil, l.ParentLineNumber, a.SupplierPartnerId, l.SourceDocumentType,
           l.SourceDocumentId, l.SourceLineId, a.Notes, a.Status AS AssetStatus, l.OpeningIntakeDate, l.OpeningCommissioningDate, l.CustodyId
    FROM fa.AssetIntakeLine AS l
    JOIN fa.AssetIntake AS i ON i.Id = l.AssetIntakeId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.AssetClassification AS c ON c.Id = a.ClassificationId
    WHERE l.AssetIntakeId = @Id AND i.CompanyId = @CompanyId
    ORDER BY l.LineNumber;

    SELECT l.LineNumber, b.BookCode, b.DepreciationProfileId, b.UsefulLifeMonths, b.LifeReasonId, b.PriorDepreciationMonths, b.PriorAccumulatedDepreciation,
           b.SalvageValue, b.UnitsTotal, b.DepreciationStart, b.OpeningGrossValue, b.OpeningImpairment, b.OpeningRevaluationReserve
    FROM fa.AssetIntakeLine AS l
    JOIN fa.AssetIntake AS i ON i.Id = l.AssetIntakeId
    JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId
    JOIN fa.AssetBookType AS bt ON bt.Code = b.BookCode
    WHERE l.AssetIntakeId = @Id AND i.CompanyId = @CompanyId
    ORDER BY l.LineNumber, bt.SortOrder;
END;
