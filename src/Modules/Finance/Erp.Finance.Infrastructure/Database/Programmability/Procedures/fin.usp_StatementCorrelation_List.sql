CREATE OR ALTER PROCEDURE fin.usp_StatementCorrelation_List
    @Variant  char(2),
    @OnDate   date
AS
BEGIN
    -- Corelatiile oficiale in vigoare la data (C5 3.6, C5.2b) pentru varianta formularelor: cea mai recenta versiune a fiecarui cod.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Code, Description, Expression
    FROM (SELECT Code, Description, Expression, ROW_NUMBER() OVER (PARTITION BY Code ORDER BY ValidFrom DESC) AS Rn
          FROM fin.StatementCorrelation WHERE Variant = @Variant AND ValidFrom <= @OnDate) AS c
    WHERE Rn = 1
    ORDER BY Code;
END;
