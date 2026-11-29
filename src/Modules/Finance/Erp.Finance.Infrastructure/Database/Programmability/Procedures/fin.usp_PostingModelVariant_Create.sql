CREATE OR ALTER PROCEDURE fin.usp_PostingModelVariant_Create
    @ModelId         int,
    @Priority        int,
    @Name            nvarchar(200),
    @RequiredFlags   nvarchar(200),
    @ForbiddenFlags  nvarchar(200),
    @PartnerKind     tinyint,
    @DocumentType    varchar(50),
    @ValidFrom       date,
    @ValidTo         date,
    @UserId          int
AS
BEGIN
    -- O varianta noua a unui model (C2 3.2), cu conditiile ei: flaguri cerute sau interzise, tipul partenerului, tipul documentului (de exemplu
    -- Finance.Receipt pentru chitanta), perioada. Prioritatea e unica pe model si data de inceput (51858). Liniile se scriu imediat dupa, in
    -- aceeasi tranzactie, cu fin.usp_PostingModelVariant_SaveLines. Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM fin.PostingModel WHERE Id = @ModelId)
        THROW 51855, N'Modelul nu există.', 1;

    IF EXISTS (SELECT 1 FROM fin.PostingModelVariant WITH (UPDLOCK, HOLDLOCK) WHERE ModelId = @ModelId AND Priority = @Priority AND ValidFrom = @ValidFrom)
        THROW 51858, N'Modelul are deja o variantă cu această prioritate de la aceeași dată.', 1;

    DECLARE @Out TABLE (Id int, RowVersion binary(8));
    INSERT INTO fin.PostingModelVariant (ModelId, Priority, Name, RequiredFlags, ForbiddenFlags, PartnerKind, DocumentType, ValidFrom, ValidTo, CreatedBy)
    OUTPUT inserted.Id, inserted.RowVersion INTO @Out
    VALUES (@ModelId, @Priority, @Name, NULLIF(@RequiredFlags, N''), NULLIF(@ForbiddenFlags, N''), @PartnerKind, NULLIF(@DocumentType, ''), @ValidFrom,
        @ValidTo, @UserId);

    SELECT Id, RowVersion FROM @Out;
END;
