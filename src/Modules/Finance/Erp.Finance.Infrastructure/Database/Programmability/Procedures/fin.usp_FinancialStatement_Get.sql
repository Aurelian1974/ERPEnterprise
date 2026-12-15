CREATE OR ALTER PROCEDURE fin.usp_FinancialStatement_Get
    @CompanyId  int,
    @Year       smallint,
    @Kind       tinyint
AS
BEGIN
    -- Situatiile unui an (macheta c5-04): antetul, liniile formularelor (fara continutul fisierului), corelatiile ultimului calcul si valorile
    -- completate manual (F30, cu motiv).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Id int = (SELECT Id FROM fin.FinancialStatement WHERE CompanyId = @CompanyId AND Year = @Year AND Kind = @Kind);
    SELECT Id, Year, Kind, EntityCategory, CategoryConfirmed, Variant, FailedChecks, Status, IsBalanced, CalculatedAt, GeneratedAt, SubmittedAt,
        RegistrationNumber, FileName, RowVersion
    FROM fin.FinancialStatement WHERE Id = @Id;
    SELECT FormCode, RowCode, Label, IsTotal, CurrentYear, PriorYear FROM fin.FinancialStatementLine WHERE StatementId = @Id ORDER BY FormCode, SortOrder;
    SELECT Code, Description, LeftValue, RightValue, Passed FROM fin.FinancialStatementCheck WHERE StatementId = @Id ORDER BY Passed, Code;
    SELECT ElementCode, Amount, Reason FROM fin.FinancialStatementManualValue WHERE StatementId = @Id ORDER BY ElementCode;
END;
