CREATE OR ALTER PROCEDURE fin.usp_JournalEntry_ReverseFromEvent
    @CompanyId             int,
    @OriginalDocumentType  varchar(50),
    @OriginalDocumentId    bigint,
    @SourceEventId         uniqueidentifier,
    @AccountingDate        date,
    @SourceDocumentId      bigint = NULL,
    @SourceDocumentNumber  nvarchar(50) = NULL,
    @Black                 bit,
    @UserId                int,
    @ReversedAt            datetime2(3) = NULL
AS
BEGIN
    -- Documentul stornat la sursa (C2 4.2): nota de storno a notei automate a documentului original, cu aceleasi conturi (sume negative sau
    -- parti inversate), nu o contare noua cu modelul de azi. Nu arunca pentru motivele de coada: intoarce (ErrorCode, ErrorMessage) — 0 reusita,
    -- 51849 eveniment deja contat, 51848 luna inchisa, -1 originalul nu are nota (apelantul decide), -2 nu se stie sigur care nota e cea desfacuta (coada) —
    -- apoi antetul notei. Felul notei (JournalEntry.SourceKind): 1 automata, 3 reclasificare, 6 storno; starea ei (JournalEntry.Status): 2 validata, 3 stornata.
    -- Starea lunii (AccountingPeriod.Status): 3 inchisa, 4 blocata. Randul din „De contat” (PostingQueue.Status): 1 in asteptare, 2 rezolvat. Partea liniei
    -- (JournalLine.Side): 1 debit, 2 credit, deci 3 - Side = partea opusa.
    -- @ReversedAt = momentul desfacerii, la documentul care se poate valida din nou (linia de extras, F2 3.4): se storneaza ultima nota a unei validari
    -- dinaintea lui, nu nota validarii urmatoare (R266). Momentul validarii e in contractul pastrat al notei (occurredAtUtc); nota mai veche decat el are
    -- numai ora scrierii ei: scrisa dupa desfacere, poate fi a oricareia dintre validari, deci o hotaraste contabilul. Ora scrierii e a serverului SQL, iar
    -- desfacerea a serverului aplicatiei: cu mai putin de 5 minute intre ele, ordinea nu e sigura si hotaraste tot contabilul.
    -- SP-04, exceptie: motivele de coada se intorc ca rezultat, nu cu THROW; un THROW ar compromite tranzactia consumatorului, in care nota respinsa
    -- se pune in coada de contare (C2 4.1).
    -- Nota stornata e a documentului, nu a TVA-ului la incasare devenit exigibil: acela are acelasi document sursa, dar e nota incasarii (R130).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Existing bigint = (SELECT Id FROM fin.JournalEntry WHERE SourceEventId = @SourceEventId);
    IF @Existing IS NOT NULL
    BEGIN
        SELECT 51849 AS ErrorCode, N'Evenimentul a fost deja contat.' AS ErrorMessage;
        EXEC fin.usp_JournalEntry_Header @Id = @Existing;
        RETURN;
    END;

    DECLARE @Outer int = @@TRANCOUNT;
    IF @Outer = 0 BEGIN TRANSACTION;
    DECLARE @Original bigint, @Journal int;
    SELECT TOP (1) @Original = Id, @Journal = JournalId
    FROM fin.JournalEntry AS e WITH (UPDLOCK, HOLDLOCK)
    WHERE CompanyId = @CompanyId AND SourceKind IN (1, 3) AND Status = 2 AND SourceDocumentType = @OriginalDocumentType AND SourceDocumentId = @OriginalDocumentId
      AND NOT EXISTS (SELECT 1 FROM fin.JournalEntrySource AS s WHERE s.EntryId = e.Id AND s.EventType = 'TvaLaIncasareExigibil')
      AND (@ReversedAt IS NULL
           OR @ReversedAt >= ISNULL((SELECT TRY_CONVERT(datetime2(3), JSON_VALUE(s.Payload, '$.occurredAtUtc'), 127)
                                     FROM fin.JournalEntrySource AS s WHERE s.EntryId = e.Id), DATEADD(MINUTE, 5, e.CreatedAt)))
    ORDER BY Id DESC;
    IF @Original IS NULL AND @ReversedAt IS NOT NULL
       AND EXISTS (SELECT 1 FROM fin.JournalEntry AS e
                   WHERE e.CompanyId = @CompanyId AND e.SourceKind IN (1, 3) AND e.Status = 2 AND e.SourceDocumentType = @OriginalDocumentType
                     AND e.SourceDocumentId = @OriginalDocumentId
                     AND NOT EXISTS (SELECT 1 FROM fin.JournalEntrySource AS s
                                     WHERE s.EntryId = e.Id AND (s.EventType = 'TvaLaIncasareExigibil' OR JSON_VALUE(s.Payload, '$.occurredAtUtc') IS NOT NULL)))
    BEGIN
        IF @Outer = 0 COMMIT TRANSACTION;
        SELECT -2 AS ErrorCode, N'Linia de extras desfăcută are o notă scrisă în jurul desfacerii sau după ea, care poate fi a validării următoare. Verificați '
            + N'nota: dacă e a validării desfăcute, stornați-o din Note contabile (cere dreptul de stornare a notelor automate); apoi ignorați acest rând.' AS ErrorMessage;
        RETURN;
    END;
    IF @Original IS NULL
    BEGIN
        IF @Outer = 0 COMMIT TRANSACTION;
        SELECT -1 AS ErrorCode, N'Documentul stornat nu are notă contabilă validată.' AS ErrorMessage;
        RETURN;
    END;
    IF EXISTS (SELECT 1 FROM fin.AccountingPeriod WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND StartDate <= @AccountingDate AND EndDate >= @AccountingDate AND Status >= 3)
    BEGIN
        IF @Outer = 0 COMMIT TRANSACTION;
        SELECT 51848 AS ErrorCode, N'Data stornării e într-o lună închisă.' AS ErrorMessage;
        RETURN;
    END;

    DECLARE @Number int, @Year smallint = YEAR(@AccountingDate);
    EXEC fin.usp_JournalSequence_Next @CompanyId = @CompanyId, @JournalId = @Journal, @Year = @Year, @Number = @Number OUTPUT;

    INSERT INTO fin.JournalEntry (CompanyId, JournalId, Number, EntryDate, AccountingDate, PeriodYear, PeriodMonth, SourceKind, SourceModule, SourceDocumentType,
        SourceDocumentId, SourceDocumentNumber, SourceEventId, Status, ReversalOfId, Description, TotalDebit, TotalCredit, ValidatedAt, ValidatedBy, CreatedBy)
    SELECT CompanyId, JournalId, @Number, @AccountingDate, @AccountingDate, YEAR(@AccountingDate), MONTH(@AccountingDate), 6, SourceModule, SourceDocumentType,
        ISNULL(@SourceDocumentId, SourceDocumentId), ISNULL(@SourceDocumentNumber, SourceDocumentNumber), @SourceEventId, 2, Id,
        CONCAT(N'Storno: ', Description), CASE WHEN @Black = 1 THEN TotalCredit ELSE -TotalDebit END, CASE WHEN @Black = 1 THEN TotalDebit ELSE -TotalCredit END,
        SYSUTCDATETIME(), @UserId, @UserId
    FROM fin.JournalEntry WHERE Id = @Original;
    DECLARE @NewId bigint = SCOPE_IDENTITY();

    INSERT INTO fin.JournalLine (EntryId, CompanyId, PeriodYear, PeriodMonth, LineNumber, AccountId, Side, AmountRon, CurrencyCode, AmountCurrency, PartnerId,
        EmployeeId, CostCenterId, ProjectId, WarehouseId, SiteId, ItemId, VatRateCode, VatCategory, Description, ResolvedFrom, SourceLineRef)
    SELECT @NewId, CompanyId, YEAR(@AccountingDate), MONTH(@AccountingDate), LineNumber, AccountId, CASE WHEN @Black = 1 THEN 3 - Side ELSE Side END,
        CASE WHEN @Black = 1 THEN AmountRon ELSE -AmountRon END, CurrencyCode, CASE WHEN @Black = 1 THEN AmountCurrency ELSE -AmountCurrency END, PartnerId,
        EmployeeId, CostCenterId, ProjectId, WarehouseId, SiteId, ItemId, VatRateCode, VatCategory, Description, ResolvedFrom, SourceLineRef
    FROM fin.JournalLine WHERE EntryId = @Original;

    UPDATE fin.JournalEntry SET Status = 3, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Original;
    -- Registrul de TVA: randurile documentului original, cu semn schimbat, in perioada stornarii (C4 3.1).
    INSERT INTO fin.VatEntry (CompanyId, EntryId, SourceDocumentType, SourceDocumentId, DocumentNumber, DocumentDate, Direction, PartnerId, PartnerFiscalCode,
        PartnerCountryCode, PartnerName, OperationTypeCode, VatRateCode, VatRatePercent, BaseRon, VatRon, ExigibilityDate, PeriodYear, PeriodMonth, IsVatOnCollection,
        DeductionPercent, DeductibleVatRon, IsReversal, IsProrata, EInvoiceStatus, IsSpecialRegime)
    SELECT CompanyId, @NewId, SourceDocumentType, ISNULL(@SourceDocumentId, SourceDocumentId), ISNULL(@SourceDocumentNumber, DocumentNumber), @AccountingDate, Direction,
        PartnerId, PartnerFiscalCode, PartnerCountryCode, PartnerName, OperationTypeCode, VatRateCode, VatRatePercent, -BaseRon, -VatRon,
        CASE WHEN IsVatOnCollection = 1 THEN NULL ELSE @AccountingDate END, CASE WHEN IsVatOnCollection = 1 THEN NULL ELSE YEAR(@AccountingDate) END,
        CASE WHEN IsVatOnCollection = 1 THEN NULL ELSE MONTH(@AccountingDate) END, IsVatOnCollection, DeductionPercent, -DeductibleVatRon, 1, IsProrata, EInvoiceStatus,
        IsSpecialRegime
    FROM fin.VatEntry WHERE EntryId = @Original AND ParentVatEntryId IS NULL;
    UPDATE fin.PostingQueue SET Status = 2, ResolvedEntryId = @NewId, ModifiedAt = SYSUTCDATETIME() WHERE EventId = @SourceEventId AND Status = 1;
    EXEC fin.usp_AltMapping_Apply @EntryId = @NewId;
    IF @Outer = 0 COMMIT TRANSACTION;

    SELECT 0 AS ErrorCode, CAST(NULL AS nvarchar(400)) AS ErrorMessage;
    EXEC fin.usp_JournalEntry_Header @Id = @NewId;
END;
