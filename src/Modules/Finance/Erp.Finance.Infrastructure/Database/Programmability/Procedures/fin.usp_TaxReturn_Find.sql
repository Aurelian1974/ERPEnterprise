CREATE OR ALTER PROCEDURE fin.usp_TaxReturn_Find
    @CompanyId   int,
    @FormCode    varchar(10),
    @PeriodFrom  date
AS
BEGIN
    -- Declaratia unui formular pentru perioada care incepe la data data (ecranele c4-02, c4-04), daca exista: cea in lucru (initiala sau
    -- rectificativa, C4.2b), altfel cea depusa in vigoare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (1) Id FROM fin.TaxReturn
    WHERE CompanyId = @CompanyId AND FormCode = @FormCode AND PeriodFrom = @PeriodFrom AND Status <> 5
    ORDER BY CASE WHEN Status < 4 THEN 0 ELSE 1 END, Id DESC;
END;
