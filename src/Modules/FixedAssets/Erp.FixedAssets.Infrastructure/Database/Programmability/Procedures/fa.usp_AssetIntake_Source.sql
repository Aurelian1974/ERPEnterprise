CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_Source
    @CompanyId   int,
    @Mode        tinyint,
    @Ids         nvarchar(max) = NULL,
    @Statuses    nvarchar(max) = NULL,
    @PartnerId   int = NULL
AS
BEGIN
    -- Intrarea de mijloace fixe ca document sursa (Nucleu 3.6.2; 02.15 M2.3): PIF-ul o consuma pe linie, cate o bucata pe fisa (grupul COMMISSION).
    -- @Mode 1: intrarile in starile din @Statuses (JSON) cu fise inca nepuse in functiune, pentru asistentul de generare; @Mode 2: liniile intrarilor
    -- din @Ids (JSON), doar din firma data, cu starea intrarii si cantitatea 1; 3: cate intrari folosesc o tranzactie (@Ids = identificatorul ei).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT i.Id AS DocumentId, i.Number, i.DocumentDate AS DocDate, i.Status, i.PartnerId, p.Name AS PartnerName, i.CurrencyCode
        FROM fa.AssetIntake AS i
        LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId
        WHERE i.CompanyId = @CompanyId
          AND (@Statuses IS NULL OR i.Status IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
          AND (@PartnerId IS NULL OR i.PartnerId = @PartnerId)
          AND EXISTS (SELECT 1 FROM fa.AssetIntakeLine AS l JOIN fa.Asset AS a ON a.Id = l.AssetId WHERE l.AssetIntakeId = i.Id AND a.Status = 1)
        ORDER BY i.DocumentDate DESC, i.Id DESC;
    ELSE IF @Mode = 2
        -- Fisa compusa inainte de PIF (starea 7 fara data PIF, raspunsul 10) nu se mai pune in functiune din intrare: cantitatea 0.
        SELECT l.AssetIntakeId AS DocumentId, l.Id AS LineId, i.Status AS DocumentStatus,
               CAST(CASE WHEN a.Status = 7 AND a.CommissioningDate IS NULL THEN 0 ELSE 1 END AS decimal(19,6)) AS Qty,
               CONCAT(a.InventoryNumber, N' ', a.Name) AS Label, N'buc' AS Unit
        FROM fa.AssetIntakeLine AS l
        JOIN fa.AssetIntake AS i ON i.Id = l.AssetIntakeId
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE i.CompanyId = @CompanyId AND i.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
        ORDER BY l.AssetIntakeId, l.LineNumber;
    ELSE IF @Mode = 3
        SELECT COUNT(*) AS Total FROM fa.AssetIntake WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
END;
