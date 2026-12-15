CREATE OR ALTER PROCEDURE fa.usp_ThirdPartyAsset_List
    @CompanyId        int,
    @Status           tinyint = NULL,
    @OwnerPartnerId   int = NULL,
    @EmployeeId       int = NULL,
    @ExpiringBy       date = NULL,
    @Id               bigint = NULL
AS
BEGIN
    -- Bunurile tertilor (02.15 M6 3.6, 10; pasul M6.7; m6-05): lista si raportul pe proprietar, contract si expirare (@ExpiringBy: contractele active care
    -- expira pana la data data), pe persoana (fisa pe persoana, predarea la plecare) sau o singura fisa (@Id).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.Kind, CASE a.Kind WHEN 1 THEN N'8031' ELSE N'8033' END AS OffBalanceAccountCode, a.InventoryNumber, a.Name, a.OwnerPartnerId,
           p.Name AS OwnerName, a.ContractNumber, a.ContractStart, a.ContractEnd, a.DeclaredValue, a.LocationId, l.Name AS LocationName, a.EmployeeId,
           CASE WHEN e.Id IS NULL THEN NULL ELSE CONCAT(e.LastName, N' ', e.FirstName) END AS EmployeeName, a.ReceivedOn, a.ReturnedOn, a.Status, a.Notes,
           a.RowVersion
    FROM fa.ThirdPartyAsset AS a
    JOIN core.Partner AS p ON p.Id = a.OwnerPartnerId
    JOIN core.Location AS l ON l.Id = a.LocationId
    LEFT JOIN core.Employee AS e ON e.Id = a.EmployeeId
    WHERE a.CompanyId = @CompanyId
      AND (@Id IS NULL OR a.Id = @Id)
      AND (@Status IS NULL OR a.Status = @Status)
      AND (@OwnerPartnerId IS NULL OR a.OwnerPartnerId = @OwnerPartnerId)
      AND (@EmployeeId IS NULL OR a.EmployeeId = @EmployeeId)
      AND (@ExpiringBy IS NULL OR (a.Status = 1 AND a.ContractEnd IS NOT NULL AND a.ContractEnd <= @ExpiringBy))
    ORDER BY p.Name, a.ContractEnd, a.Name, a.Id;
END;
