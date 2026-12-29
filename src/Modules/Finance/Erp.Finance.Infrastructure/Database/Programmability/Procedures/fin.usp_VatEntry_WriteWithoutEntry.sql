CREATE OR ALTER PROCEDURE fin.usp_VatEntry_WriteWithoutEntry
    @CompanyId           int,
    @EventId             uniqueidentifier,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint,
    @ReversedDocumentId  bigint = NULL,
    @DocumentNumber      nvarchar(50),
    @DocumentDate        date,
    @Direction           tinyint,
    @PartnerId           int = NULL,
    @ExigibilityDate     date,
    @Details             nvarchar(2000),
    @Rows                nvarchar(max)
AS
BEGIN
    -- Documentul fara nicio suma de contat, dar cu baza de declarat (declaratia vamala scutita de TVA si fara taxe vamale; C4 3.1, R211): randurile lui din registru
    -- (@Rows, ca la fin.usp_VatEntry_Write), fara nota contabila. In tranzactia apelantului, ceruta de fin.usp_PostingQueue_CloseWithoutEntry (51865, SP-03), care
    -- face si oprelistile notei. Intoarce (ErrorCode, ErrorMessage), 0 la reusita (SP-04, exceptie: motivele de coada se intorc ca rezultat, ca acolo).
    -- @ReversedDocumentId: stornarea scrie randurile inverse numai daca documentul stornat mai are baza in registru; al celui ignorat in coada nu are.
    -- SP-07, exceptie: @Rows trece neschimbat la fin.usp_VatEntry_Write, care il primeste ca JSON; forma listelor structurate se hotaraste la R201 (b).
    -- @Direction (VatEntry.Direction): 1 vanzari, 2 cumparari.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ErrorCode int, @ErrorMessage nvarchar(400);
    EXEC fin.usp_PostingQueue_CloseWithoutEntry @CompanyId = @CompanyId, @EventId = @EventId, @AccountingDate = @ExigibilityDate, @Details = @Details,
        @ErrorCode = @ErrorCode OUTPUT, @ErrorMessage = @ErrorMessage OUTPUT;
    IF @ErrorCode = 0
       AND (@ReversedDocumentId IS NULL
            OR (SELECT SUM(v.BaseRon) FROM fin.VatEntry AS v
                WHERE v.CompanyId = @CompanyId AND v.SourceDocumentType = @SourceDocumentType AND v.SourceDocumentId = @ReversedDocumentId) <> 0)
        EXEC fin.usp_VatEntry_Write @CompanyId = @CompanyId, @EntryId = NULL, @SourceDocumentType = @SourceDocumentType, @SourceDocumentId = @SourceDocumentId,
            @DocumentNumber = @DocumentNumber, @DocumentDate = @DocumentDate, @Direction = @Direction, @PartnerId = @PartnerId, @ExigibilityDate = @ExigibilityDate,
            @Rows = @Rows;

    SELECT @ErrorCode AS ErrorCode, @ErrorMessage AS ErrorMessage;
END;
