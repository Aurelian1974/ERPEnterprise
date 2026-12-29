CREATE OR ALTER PROCEDURE core.usp_DocumentLink_SetState
    @DestDocumentType          varchar(40),
    @DestDocumentId            bigint,
    @State                     tinyint,
    @UserId                    int,
    @DestLineIds               nvarchar(max) = NULL,
    @DeactivatedByDocumentType varchar(40) = NULL,
    @DeactivatedByDocumentId   bigint = NULL
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- Starea legaturilor unui document destinatie (02.01, 3.6, regula 5), in tranzactia lui (SP-03):
    -- 2 = validarea destinatiei activeaza legaturile in ciorna; 0 = anularea ciornei sau stornarea destinatiei le dezactiveaza
    -- (nu se sterg), iar cantitatea redevine disponibila pe sursa. @DestLineIds (lista JSON de id-uri) restrange dezactivarea la legaturile liniilor date
    -- (stornarea partiala a unui document destinatie). @DeactivatedByDocumentType / @DeactivatedByDocumentId: documentul care dezactiveaza, cand nu e chiar
    -- destinatia (nota de credit care elibereaza liniile unei facturi); core.usp_DocumentLink_Reactivate le readuce numai pe acestea.
    -- Starile legaturii (State): 0 inactiva, 1 ciorna (rezerva disponibilul), 2 activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'core.usp_DocumentLink_SetState se apelează doar în tranzacția documentului (3.6.2).', 1;
    IF (@DeactivatedByDocumentType IS NULL AND @DeactivatedByDocumentId IS NOT NULL) OR (@DeactivatedByDocumentType IS NOT NULL AND @DeactivatedByDocumentId IS NULL)
       OR (@DeactivatedByDocumentId IS NOT NULL AND @State <> 0)
        THROW 50021, N'Documentul care dezactivează legăturile se dă cu tipul și identificatorul lui, numai la dezactivare.', 1;

    DECLARE @Count int;
    IF @State = 2
    BEGIN
        UPDATE core.DocumentLink
        SET State = 2
        WHERE DestDocumentType = @DestDocumentType AND DestDocumentId = @DestDocumentId AND State = 1;
        SET @Count = @@ROWCOUNT;
    END
    ELSE IF @State = 0
    BEGIN
        UPDATE core.DocumentLink
        SET State = 0, DeactivatedAt = SYSUTCDATETIME(), DeactivatedBy = @UserId, DeactivatedByDocumentType = @DeactivatedByDocumentType,
            DeactivatedByDocumentId = @DeactivatedByDocumentId
        WHERE DestDocumentType = @DestDocumentType AND DestDocumentId = @DestDocumentId AND State IN (1, 2)
          AND (@DestLineIds IS NULL OR DestLineId IN (SELECT CAST(j.[value] AS bigint) FROM OPENJSON(@DestLineIds) AS j));
        SET @Count = @@ROWCOUNT;
    END
    ELSE
        THROW 50021, N'Starea cerută pentru legături trebuie să fie activă sau inactivă.', 1;

    SELECT @Count AS LinkCount;
END;
