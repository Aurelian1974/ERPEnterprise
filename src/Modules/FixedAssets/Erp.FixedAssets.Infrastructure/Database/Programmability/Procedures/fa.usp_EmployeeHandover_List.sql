CREATE OR ALTER PROCEDURE fa.usp_EmployeeHandover_List
    @CompanyId  int,
    @Status     tinyint = NULL
AS
BEGIN
    -- Lista predarilor la plecare (02.15 M6 10 „Predari la plecare”; pasul M6.6): persoana, data plecarii, starea, pozitiile, cele rezolvate si suma
    -- de retinut la inchidere.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT h.Id, h.Number, h.EmployeeId, CONCAT(e.LastName, N' ', e.FirstName) AS EmployeeName, h.OpenedOn, h.LeaveDate, h.Status, h.ChargeTotal,
           (SELECT COUNT(*) FROM fa.EmployeeHandoverItem AS i WHERE i.EmployeeHandoverId = h.Id) AS Items,
           (SELECT COUNT(*) FROM fa.EmployeeHandoverItem AS i WHERE i.EmployeeHandoverId = h.Id AND i.ResolutionDocumentId IS NOT NULL) AS Resolved
    FROM fa.EmployeeHandover AS h
    JOIN core.Employee AS e ON e.Id = h.EmployeeId
    WHERE h.CompanyId = @CompanyId AND (@Status IS NULL OR h.Status = @Status)
    ORDER BY CASE WHEN h.Status = 1 THEN 0 ELSE 1 END, h.LeaveDate DESC, h.Id DESC;
END;
