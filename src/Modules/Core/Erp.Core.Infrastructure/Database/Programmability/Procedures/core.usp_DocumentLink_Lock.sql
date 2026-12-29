CREATE OR ALTER PROCEDURE core.usp_DocumentLink_Lock
    @Sources core.SourceDocumentList READONLY
AS
BEGIN
    -- Blocarea documentelor sursa (02.01, 3.6.2 „Concurenta”): sp_getapplock exclusiv pe DL:{tip}:{id}, in tranzactia documentului
    -- destinatie (SP-03), in ordinea cheilor, ca doua operatii pe aceleasi surse sa nu se blocheze reciproc. Se ia inainte de citirea
    -- liniilor sursa, ca disponibilul calculat dupa ea sa nu se schimbe pana la commit. Repetarea in aceeasi tranzactie e permisa.
    -- Refuzul e 50006, cu starea erorii: 3 = victima a unei blocari reciproce (sp_getapplock intoarce -3, fara eroarea 1205), reluata de aplicatie ca orice
    -- deadlock (SP-17; SqlServerTransientFailures); 1 = asteptarea de 15 secunde depasita (-1) sau alt refuz al blocarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'core.usp_DocumentLink_Lock se apelează doar în tranzacția documentului (3.6.2).', 1;

    DECLARE @Resource nvarchar(255);
    DECLARE @Result int;
    DECLARE sources CURSOR LOCAL FAST_FORWARD FOR
        SELECT CONCAT(N'DL:', SourceDocumentType, N':', SourceDocumentId)
        FROM @Sources
        ORDER BY SourceDocumentType, SourceDocumentId;
    OPEN sources;
    FETCH NEXT FROM sources INTO @Resource;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        EXEC @Result = sys.sp_getapplock @Resource = @Resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
        IF @Result = -3
            THROW 50006, N'Documentul sursă e folosit acum de altă operație. Reîncercați peste câteva secunde.', 3;
        IF @Result < 0
            THROW 50006, N'Documentul sursă e folosit acum de altă operație. Reîncercați peste câteva secunde.', 1;
        FETCH NEXT FROM sources INTO @Resource;
    END;
    CLOSE sources;
    DEALLOCATE sources;
END;
