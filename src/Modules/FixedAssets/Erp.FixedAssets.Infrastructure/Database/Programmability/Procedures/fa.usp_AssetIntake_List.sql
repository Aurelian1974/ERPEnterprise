CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_List
    @CompanyId  int,
    @Status     tinyint = NULL,
    @DateFrom   date = NULL,
    @DateTo     date = NULL
AS
BEGIN
    -- Intrarile firmei (02.15 M2 3.4), cele mai noi intai, cu numarul de fise si valoarea totala de intrare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id, i.Number, i.DocumentDate, t.Code AS TransactionCode, m.Code AS AcquisitionModeCode, i.PartnerId, p.Name AS PartnerName, i.Status,
           COUNT(l.Id) AS LineCount, ISNULL(SUM(l.IntakeValue + l.NonDeductibleVat + l.AdditionalCost), 0) AS TotalValue
    FROM fa.AssetIntake AS i
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    JOIN fa.AcquisitionMode AS m ON m.Id = i.AcquisitionModeId
    LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId
    LEFT JOIN fa.AssetIntakeLine AS l ON l.AssetIntakeId = i.Id
    WHERE i.CompanyId = @CompanyId
      AND (@Status IS NULL OR i.Status = @Status)
      AND (@DateFrom IS NULL OR i.DocumentDate >= @DateFrom)
      AND (@DateTo IS NULL OR i.DocumentDate <= @DateTo)
    GROUP BY i.Id, i.Number, i.DocumentDate, t.Code, m.Code, i.PartnerId, p.Name, i.Status
    ORDER BY i.DocumentDate DESC, i.Id DESC;
END;
