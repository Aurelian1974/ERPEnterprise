CREATE OR ALTER PROCEDURE core.usp_Partner_Merge
    @KeepId   int,
    @RemoveId int,
    @UserId   int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Unirea a doi parteneri (02.01, 3.6 punctul 7), in tranzactia comenzii: adresele, conturile (fara IBAN-urile pe care pastratul le
    -- are deja), contactele, proprietatile (doar cele pe care pastratul nu le are), codurile articolelor la partener (fara cele care
    -- s-ar dubla) si utilizatorii externi legati trec pe partenerul pastrat. Codul fiscal ramane al fiecaruia: o persoana fizica nu se uneste
    -- cu o persoana juridica (hotararea lui Aurelian, 18.12.2026, R156), persoana fizica nu are cod fiscal, iar doua firme au coduri diferite
    -- (UX_Partner_FiscalCode). Implicitele adreselor si
    -- conturilor celui unit se scot, ca sa ramana cele ale pastratului. Dimensiunile implicite raman ale pastratului.
    -- Blocarea de pe fisa (core.PartnerBlock) trece pe pastrat (hotararea lui Aurelian, 23.12.2026, R149): masca pastratului devine
    -- reuniunea celor doua; pastratul neblocat ia motivul si data blocarii celui unit, iar cand amandoi sunt blocati si cel unit aduce
    -- un scop nou cu alt motiv, motivele se alatura (cel mult 300 de caractere). Daca cel unit nu aduce niciun scop nou, randul
    -- pastratului ramane neatins. Blocarea celui unit ramane pe randul lui (e inactiv; citirile urmeaza MergedIntoId).
    -- Partenerul unit se dezactiveaza cu MergedIntoId. Modulele isi muta documentele si datele proprii (de exemplu
    -- conditiile de vanzare, cu limita de credit: sales.usp_Partner_Merge) la evenimentul PartenerUnificat.
    -- Cifrele (SP-29): PartnerType = 4 persoana fizica (1 juridica RO, 2 juridica UE, 3 juridica non-UE).
    -- BlockedFor e o masca de biti: 1 vanzare, 2 achizitie, 4 plati (7 = tot); 0 = deblocat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @KeepId = @RemoveId
        THROW 50021, N'Alegeți doi parteneri diferiți.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Partner WITH (UPDLOCK, HOLDLOCK) WHERE Id = @KeepId AND IsActive = 1 AND MergedIntoId IS NULL)
       OR NOT EXISTS (SELECT 1 FROM core.Partner WITH (UPDLOCK, HOLDLOCK) WHERE Id = @RemoveId AND MergedIntoId IS NULL)
        THROW 50021, N'Unul dintre parteneri nu există, e inactiv sau a fost deja unit cu altul.', 1;
    IF (SELECT COUNT(DISTINCT CASE WHEN PartnerType = 4 THEN 1 ELSE 0 END) FROM core.Partner WHERE Id IN (@KeepId, @RemoveId)) > 1
        THROW 50021, N'O persoană fizică nu se poate uni cu o persoană juridică.', 1;

    UPDATE core.PartnerAddress SET PartnerId = @KeepId, IsDefault = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE PartnerId = @RemoveId;

    UPDATE b SET PartnerId = @KeepId, IsDefault = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.PartnerBankAccount AS b
    WHERE b.PartnerId = @RemoveId AND NOT EXISTS (SELECT 1 FROM core.PartnerBankAccount AS k WHERE k.PartnerId = @KeepId AND k.Iban = b.Iban);

    UPDATE core.PartnerContact SET PartnerId = @KeepId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE PartnerId = @RemoveId;

    UPDATE v SET EntityId = @KeepId
    FROM core.PropertyValue AS v
    JOIN core.PropertyDefinition AS d ON d.Id = v.PropertyDefinitionId AND d.EntityType = 'Partner'
    WHERE v.EntityId = @RemoveId
      AND NOT EXISTS (SELECT 1 FROM core.PropertyValue AS k WHERE k.EntityId = @KeepId AND k.PropertyDefinitionId = v.PropertyDefinitionId);

    UPDATE r SET PartnerId = @KeepId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM core.ItemPartnerReference AS r
    WHERE r.PartnerId = @RemoveId AND NOT EXISTS (SELECT 1 FROM core.ItemPartnerReference AS k
        WHERE k.PartnerId = @KeepId AND k.ReferenceType = r.ReferenceType AND k.CodeKey = r.CodeKey);
    UPDATE core.ItemPartnerReference SET IsActive = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE PartnerId = @RemoveId;

    UPDATE core.[User] SET ExternalPartnerId = @KeepId WHERE ExternalPartnerId = @RemoveId;

    -- @NewFor si @NewReason raman NULL cand unirea nu schimba blocarea pastratului; altfel ajung in rezultat, pentru audit.
    DECLARE @Now datetime2(3) = SYSUTCDATETIME(), @MergedFor tinyint = 0, @MergedReason nvarchar(300), @MergedAt datetime2(3),
            @KeptFor tinyint, @KeptReason nvarchar(300), @Joined nvarchar(610), @NewFor tinyint, @NewReason nvarchar(300);
    SELECT @MergedFor = BlockedFor, @MergedReason = Reason, @MergedAt = BlockedAt
    FROM core.PartnerBlock WITH (UPDLOCK, HOLDLOCK) WHERE PartnerId = @RemoveId;
    SELECT @KeptFor = BlockedFor, @KeptReason = Reason FROM core.PartnerBlock WITH (UPDLOCK, HOLDLOCK) WHERE PartnerId = @KeepId;
    IF @MergedFor > 0 AND (@KeptFor IS NULL OR (@KeptFor | @MergedFor) <> @KeptFor)
    BEGIN
        SET @NewFor = ISNULL(@KeptFor, 0) | @MergedFor;
        IF ISNULL(@KeptFor, 0) = 0
            SET @NewReason = @MergedReason;
        ELSE IF @KeptReason = @MergedReason
            SET @NewReason = @KeptReason;
        ELSE
        BEGIN
            -- LEFT si LEN numara caractere, iar coloana unitati UTF-16: o pereche surogat (de exemplu un emoji) e un caracter si doua
            -- unitati. Daca primele 300 de caractere trec de 300 de unitati, se scot de la coada atatea caractere cate unitati sunt in
            -- plus (fiecare caracter scos scade cel putin o unitate), ca rezultatul sa incapa sigur in nvarchar(300).
            SET @Joined = LEFT(CONCAT(@KeptReason, N'; ', @MergedReason), 300);
            SET @NewReason = CASE WHEN DATALENGTH(@Joined) <= 600 THEN @Joined
                                  ELSE LEFT(@Joined, LEN(@Joined + N'x') - 1 - (DATALENGTH(@Joined) / 2 - 300)) END;
        END;

        IF @KeptFor IS NULL
            INSERT INTO core.PartnerBlock (PartnerId, BlockedFor, Reason, BlockedAt, ModifiedAt, ModifiedBy)
            VALUES (@KeepId, @NewFor, @NewReason, @MergedAt, @Now, @UserId);
        ELSE
            UPDATE core.PartnerBlock
            SET BlockedFor = @NewFor, Reason = @NewReason, BlockedAt = CASE WHEN @KeptFor = 0 THEN @MergedAt ELSE BlockedAt END,
                ModifiedAt = @Now, ModifiedBy = @UserId
            WHERE PartnerId = @KeepId;
    END;

    UPDATE core.Partner SET IsActive = 0, MergedIntoId = @KeepId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @RemoveId;
    UPDATE core.Partner SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @KeepId;

    SELECT Id, RowVersion, @NewFor AS BlockedFor, @NewReason AS BlockReason FROM core.Partner WHERE Id = @KeepId;
END;
