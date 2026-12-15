CREATE OR ALTER PROCEDURE fin.usp_PostingModelVariant_Get
    @Id  int
AS
BEGIN
    -- SP-25, exceptie: nomenclator al instalarii, comun firmelor; tabelele pe firma sunt citite numai pentru legaturi sau folosire in orice firma.
    -- Conditiile unei variante (fara linii): la salvarea liniilor cu data de la care se aplica, versiunea noua le copiaza (C2 3.2 „Versiuni”).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT v.Id, v.Priority, v.Name, v.RequiredFlags, v.ForbiddenFlags, v.PartnerKind, v.DocumentType, v.ValidFrom, v.ValidTo, v.IsActive, v.RowVersion,
        v.PreviousVariantId, (SELECT COUNT_BIG(*) FROM fin.JournalEntry AS e WHERE e.PostingModelVariantId = v.Id) AS EntryCount, v.CreatedAt, v.ModifiedAt
    FROM fin.PostingModelVariant AS v WHERE v.Id = @Id;
END;
