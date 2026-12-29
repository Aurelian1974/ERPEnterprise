CREATE OR ALTER PROCEDURE fin.usp_VatEntry_WriteExigibleBase
    @CompanyId           int,
    @EventId             uniqueidentifier,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint,
    @ExigibilityDate     date,
    @BaseRon             decimal(19,2),
    @Details             nvarchar(2000)
AS
BEGIN
    -- Evenimentul care nu face exigibil TVA nu are nota contabila (C4 3.1, R209): plata dupa ce nota de credit a epuizat TVA-ul (sau cu suma prea mica), a carei
    -- baza intra in registru, si nota furnizorului care il epuizeaza exact, cu sumele 0, dupa care partea exigibila se socoteste din nou. Randul lui din
    -- „De contat”, daca exista, se inchide. In tranzactia apelantului, cu oprelistile notei (fin.usp_JournalEntry_Insert), pe care nu le mai
    -- face nimeni altcineva: 51848 luna inchisa, 51849 randul din coada a fost deja tratat (doua reincercari deodata). Intoarce (ErrorCode, ErrorMessage), 0 la reusita.
    -- SP-04, exceptie: motivele se intorc ca rezultat, nu cu THROW, care ar compromite tranzactia consumatorului, in care evenimentul se pune in coada (C2 4.1).
    -- Cifre (SP-29): AccountingPeriod.Status 3 = inchisa, 4 = blocata; PostingQueue.Status 1 = in asteptare, 2 = rezolvat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM fin.AccountingPeriod WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND StartDate <= @ExigibilityDate AND EndDate >= @ExigibilityDate AND Status >= 3)
    BEGIN
        SELECT 51848 AS ErrorCode, N'Data contabilă e într-o lună închisă.' AS ErrorMessage;
        RETURN;
    END;

    UPDATE fin.PostingQueue SET Status = 2, Details = @Details, ModifiedAt = SYSUTCDATETIME()
    WHERE CompanyId = @CompanyId AND EventId = @EventId AND Status = 1;
    IF @@ROWCOUNT = 0 AND EXISTS (SELECT 1 FROM fin.PostingQueue WHERE CompanyId = @CompanyId AND EventId = @EventId)
    BEGIN
        SELECT 51849 AS ErrorCode, N'Evenimentul a fost deja tratat.' AS ErrorMessage;
        RETURN;
    END;

    EXEC fin.usp_VatEntry_WriteExigible @CompanyId = @CompanyId, @EntryId = NULL, @SourceDocumentType = @SourceDocumentType, @SourceDocumentId = @SourceDocumentId,
        @ExigibilityDate = @ExigibilityDate, @BaseRon = @BaseRon, @VatRon = 0;
    SELECT 0 AS ErrorCode, CAST(NULL AS nvarchar(400)) AS ErrorMessage;
END;
