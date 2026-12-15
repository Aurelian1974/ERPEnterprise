CREATE OR ALTER PROCEDURE fa.usp_User_Employee
    @UserId  int
AS
BEGIN
    -- Angajatul utilizatorului pentru „Bunurile mele” (02.15 M6 3.4, pasul M6.5); NULL pentru utilizatorii fara angajat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT EmployeeId FROM core.[User] WHERE Id = @UserId;
END;
