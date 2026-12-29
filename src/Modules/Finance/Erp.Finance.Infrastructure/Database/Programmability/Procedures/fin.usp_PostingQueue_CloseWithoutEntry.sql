CREATE OR ALTER PROCEDURE fin.usp_PostingQueue_CloseWithoutEntry
    @CompanyId       int,
    @EventId         uniqueidentifier,
    @AccountingDate  date,
    @Details         nvarchar(2000),
    @ErrorCode       int OUTPUT,
    @ErrorMessage    nvarchar(400) OUTPUT
AS
BEGIN
    -- Oprelistile evenimentului care scrie in registrul de TVA fara nota contabila (C4 3.1; R209, R211), pe care altfel le face fin.usp_JournalEntry_Insert:
    -- 51848 luna inchisa, 51849 randul din coada a fost deja tratat (doua reincercari deodata). Altfel, 0, iar randul lui din „De contat”, daca exista, se inchide.
    -- Se cheama in tranzactia apelantului, inaintea randurilor din registru; fara ea, randul din coada s-ar inchide chiar daca registrul nu se mai scrie, iar luna
    -- nu ar ramane blocata, deci apelul e refuzat (51865, SP-03).
    -- SP-04, exceptie: motivele se intorc ca rezultat, nu cu THROW, care ar compromite tranzactia consumatorului, in care evenimentul se pune in coada (C2 4.1).
    -- Cifre (SP-29): AccountingPeriod.Status 3 = inchisa, 4 = blocata; PostingQueue.Status 1 = in asteptare, 2 = rezolvat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 51865, N'fin.usp_PostingQueue_CloseWithoutEntry se apelează doar în tranzacția evenimentului.', 1;

    SELECT @ErrorCode = 0, @ErrorMessage = NULL;
    IF EXISTS (SELECT 1 FROM fin.AccountingPeriod WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND StartDate <= @AccountingDate AND EndDate >= @AccountingDate AND Status >= 3)
    BEGIN
        SELECT @ErrorCode = 51848, @ErrorMessage = N'Data contabilă e într-o lună închisă.';
        RETURN;
    END;

    UPDATE fin.PostingQueue SET Status = 2, Details = @Details, ModifiedAt = SYSUTCDATETIME()
    WHERE CompanyId = @CompanyId AND EventId = @EventId AND Status = 1;
    IF @@ROWCOUNT = 0 AND EXISTS (SELECT 1 FROM fin.PostingQueue WHERE CompanyId = @CompanyId AND EventId = @EventId)
        SELECT @ErrorCode = 51849, @ErrorMessage = N'Evenimentul a fost deja tratat.';
END;
