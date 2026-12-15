CREATE OR ALTER PROCEDURE fin.usp_PostingModelVariant_Delete
    @Id          int,
    @RowVersion  binary(8),
    @UserId      int
AS
BEGIN
    -- SP-25, exceptie: nomenclator al instalarii, comun firmelor; tabelele pe firma sunt citite numai pentru legaturi sau folosire in orice firma.
    -- Stergerea unei variante (C2 3.2, macheta c2-03), numai daca nu a produs nicio nota si nu are o versiune mai noua (51861): o varianta
    -- folosita se opreste, ca auditorul sa vada regula care a produs nota. Nici ultima varianta activa a unui model activ (51860). Daca varianta
    -- stearsa e versiunea noua a alteia, versiunea anterioara isi recapata sfarsitul valabilitatii. RowVersion (51842).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;

    DECLARE @ModelId int, @Previous int, @ValidTo date, @IsActive bit;
    SELECT @ModelId = ModelId, @Previous = PreviousVariantId, @ValidTo = ValidTo, @IsActive = IsActive
    FROM fin.PostingModelVariant WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND RowVersion = @RowVersion;
    IF @ModelId IS NULL
        THROW 51842, N'Varianta a fost modificată între timp sau nu există.', 1;

    IF EXISTS (SELECT 1 FROM fin.JournalEntry WHERE PostingModelVariantId = @Id)
        OR EXISTS (SELECT 1 FROM fin.PostingModelVariant WHERE PreviousVariantId = @Id)
        THROW 51861, N'Varianta a produs note sau are o versiune mai nouă; se poate doar opri.', 1;

    IF @IsActive = 1 AND EXISTS (SELECT 1 FROM fin.PostingModel WHERE Id = @ModelId AND IsActive = 1)
        AND NOT EXISTS (SELECT 1 FROM fin.PostingModelVariant WITH (UPDLOCK, HOLDLOCK) WHERE ModelId = @ModelId AND IsActive = 1 AND Id <> @Id)
        THROW 51860, N'Este ultima variantă activă a modelului; adăugați sau porniți altă variantă înainte să o ștergeți.', 1;

    DELETE FROM fin.PostingModelVariant WHERE Id = @Id;

    IF @Previous IS NOT NULL
        UPDATE fin.PostingModelVariant SET ValidTo = @ValidTo, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Previous;

    COMMIT TRANSACTION;
END;
