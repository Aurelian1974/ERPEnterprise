CREATE OR ALTER PROCEDURE sales.usp_OrderImport_List
    @CompanyId int,
    @From      date = NULL
AS
BEGIN
    -- Importurile firmei (V3 3.10), cele mai noi primele (cel mult 200): mesajele, comenzile create, cele confirmate, dublurile, erorile si liniile de rezolvat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (200) i.Id, i.Format, i.FileName, i.ImportedAt, u.DisplayName AS ImportedByName,
           (SELECT COUNT(*) FROM sales.SalesOrderImportMessage AS m WHERE m.ImportId = i.Id) AS Messages,
           (SELECT COUNT(*) FROM sales.SalesOrderImportMessage AS m WHERE m.ImportId = i.Id AND m.[Status] IN (1, 2)) AS Orders,
           (SELECT COUNT(*) FROM sales.SalesOrderImportMessage AS m WHERE m.ImportId = i.Id AND m.[Status] = 2) AS Confirmed,
           (SELECT COUNT(*) FROM sales.SalesOrderImportMessage AS m WHERE m.ImportId = i.Id AND m.[Status] = 3) AS Duplicates,
           (SELECT COUNT(*) FROM sales.SalesOrderImportMessage AS m WHERE m.ImportId = i.Id AND m.[Status] = 4) AS Errors,
           (SELECT COUNT(*) FROM sales.SalesOrderImportLine AS l JOIN sales.SalesOrderImportMessage AS m ON m.Id = l.MessageId
            WHERE m.ImportId = i.Id AND l.MatchStatus IN (2, 3, 4)) AS Unresolved
    FROM sales.SalesOrderImport AS i JOIN core.[User] AS u ON u.Id = i.ImportedBy
    WHERE i.CompanyId = @CompanyId AND (@From IS NULL OR i.ImportedAt >= @From)
    ORDER BY i.ImportedAt DESC, i.Id DESC;
END;
