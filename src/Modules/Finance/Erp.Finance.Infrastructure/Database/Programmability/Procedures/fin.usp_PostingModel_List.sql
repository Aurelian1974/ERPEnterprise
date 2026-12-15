CREATE OR ALTER PROCEDURE fin.usp_PostingModel_List
AS
BEGIN
    -- SP-25, exceptie: nomenclator al instalarii, comun firmelor; tabelele pe firma sunt citite numai pentru legaturi sau folosire in orice firma.
    -- Modelele de contare (C2 3.2, macheta c2-03): evenimentul, jurnalul si numarul de variante active.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.Id, m.EventType, m.Name, j.Code AS JournalCode, m.IsSystem, m.IsActive,
        (SELECT COUNT(*) FROM fin.PostingModelVariant AS v WHERE v.ModelId = m.Id AND v.IsActive = 1) AS VariantCount
    FROM fin.PostingModel AS m JOIN fin.Journal AS j ON j.Id = m.JournalId
    ORDER BY m.Name;
END;
