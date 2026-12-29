CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_VatRates
    @Date date
AS
BEGIN
    -- Cotele TVA in vigoare la data declaratiei vamale (02.04 A6 4.2, R211), dintre care linia ei isi ia codul pentru jurnalul de TVA: cele taxabile si cea scutita.
    -- Category (core.VatRate, categoria UBL): S cota taxabila, E scutit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Code, r.[Percent], r.Category
    FROM core.VatRate AS r
    WHERE r.Category IN ('S', 'E') AND r.ValidFrom <= @Date AND (r.ValidTo IS NULL OR r.ValidTo >= @Date)
    ORDER BY r.Code;
END;
