CREATE OR ALTER PROCEDURE intg.usp_AnafMessage_Undownloaded
    @Before datetime2(3)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Alerta „Mesaje SPV nedescarcate” (02.14, 4.8): pe firma, mesajele P/R listate sau cu eroare la descarcare mai vechi de @Before, cu cel mai vechi
    -- moment ANAF (critic dupa 50 de zile: ANAF pastreaza mesajele 60 de zile).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.CompanyId, COUNT(*) AS Count, MIN(m.CreatedAtAnaf) AS Oldest
    FROM intg.AnafMessage AS m
    WHERE m.Kind IN ('P', 'R') AND m.Status IN (1, 4) AND m.CreatedAt < @Before
    GROUP BY m.CompanyId;
END;
