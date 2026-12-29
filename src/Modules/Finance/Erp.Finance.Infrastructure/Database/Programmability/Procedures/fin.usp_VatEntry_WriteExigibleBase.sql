CREATE OR ALTER PROCEDURE fin.usp_VatEntry_WriteExigibleBase
    @CompanyId           int,
    @EventId             uniqueidentifier,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint,
    @ExigibilityDate     date,
    @BaseRon             decimal(19,2),
    @Details             nvarchar(2000),
    @Components          fin.VatRateAmountList READONLY
AS
BEGIN
    -- Evenimentul care nu face exigibil TVA nu are nota contabila (C4 3.1, R209): plata dupa ce nota de credit a epuizat TVA-ul (sau cu suma prea mica), a carei
    -- baza intra in registru, si nota furnizorului care il epuizeaza exact, cu sumele 0, dupa care partea exigibila se socoteste din nou. @Components: baza pe cote
    -- (R207), ca in fin.usp_VatEntry_WriteExigible. Randul lui din
    -- „De contat”, daca exista, se inchide. In tranzactia apelantului, cu oprelistile notei (fin.usp_PostingQueue_CloseWithoutEntry): 51848 luna inchisa,
    -- 51849 randul din coada a fost deja tratat. Intoarce (ErrorCode, ErrorMessage), 0 la reusita (SP-04, exceptie: motivele de coada se intorc ca rezultat, ca acolo).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ErrorCode int, @ErrorMessage nvarchar(400);
    EXEC fin.usp_PostingQueue_CloseWithoutEntry @CompanyId = @CompanyId, @EventId = @EventId, @AccountingDate = @ExigibilityDate, @Details = @Details,
        @ErrorCode = @ErrorCode OUTPUT, @ErrorMessage = @ErrorMessage OUTPUT;
    IF @ErrorCode = 0
        EXEC fin.usp_VatEntry_WriteExigible @CompanyId = @CompanyId, @EntryId = NULL, @SourceDocumentType = @SourceDocumentType, @SourceDocumentId = @SourceDocumentId,
            @ExigibilityDate = @ExigibilityDate, @BaseRon = @BaseRon, @VatRon = 0, @Components = @Components;

    SELECT @ErrorCode AS ErrorCode, @ErrorMessage AS ErrorMessage;
END;
