CREATE OR ALTER PROCEDURE fin.usp_PostingModel_Export
AS
BEGIN
    -- SP-25, exceptie: nomenclator al instalarii, comun firmelor; tabelele pe firma sunt citite numai pentru legaturi sau folosire in orice firma.
    -- Exportul Excel al modelelor de contare (C2 3.2, macheta c2-03): fiecare linie a fiecarei variante (si a celor oprite sau inlocuite), cu
    -- modelul, jurnalul, conditiile si perioada variantei, componenta, filtrele, partea, semnul, cheia si contul implicit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.EventType, m.Name AS ModelName, j.Code AS JournalCode, v.Id AS VariantId, v.Priority, v.Name AS VariantName, v.RequiredFlags, v.ForbiddenFlags,
        v.PartnerKind, v.DocumentType, v.ValidFrom, v.ValidTo, v.IsActive, v.PreviousVariantId, l.LineNumber, l.Component, l.FilterVatCategory,
        l.FilterOperationTypeCode, l.Side, l.Sign, l.AccountKey, a.Code AS DefaultAccountCode, l.CopyDimensions, l.GroupBy, l.DescriptionTemplate
    FROM fin.PostingModel AS m
    JOIN fin.Journal AS j ON j.Id = m.JournalId
    JOIN fin.PostingModelVariant AS v ON v.ModelId = m.Id
    LEFT JOIN fin.PostingModelLine AS l ON l.VariantId = v.Id
    LEFT JOIN fin.GlAccount AS a ON a.Id = l.DefaultAccountId
    ORDER BY m.EventType, v.Priority, v.ValidFrom, l.LineNumber;
END;
