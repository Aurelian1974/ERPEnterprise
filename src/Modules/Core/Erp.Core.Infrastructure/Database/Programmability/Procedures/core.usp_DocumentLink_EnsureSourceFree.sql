CREATE OR ALTER PROCEDURE core.usp_DocumentLink_EnsureSourceFree
    @SourceDocumentType varchar(40),
    @SourceDocumentId   bigint,
    @AllLines           bit,
    @LineIds            core.BigIdList READONLY
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- Regula 6 din 02.01, 3.6: o linie sursa preluata (legatura in ciorna sau activa) nu se mai modifica, nu se sterge, iar documentul
    -- ei nu se anuleaza (50046). Modulul sursa o apeleaza in tranzactia modificarii; blocheaza sursa, ca o preluare simultana sa astepte.
    -- @AllLines = 1: tot documentul (anulare); altfel doar liniile din @LineIds (modificare sau stergere de linii).
    -- Cifrele (SP-29): legatura (State) 1 ciorna, 2 activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'core.usp_DocumentLink_EnsureSourceFree se apelează doar în tranzacția documentului (3.6.2).', 1;

    DECLARE @Sources core.SourceDocumentList;
    INSERT INTO @Sources VALUES (@SourceDocumentType, @SourceDocumentId);
    EXEC core.usp_DocumentLink_Lock @Sources = @Sources;

    DECLARE @Line bigint, @Dest varchar(40), @DestId bigint;
    SELECT TOP (1) @Line = l.SourceLineId, @Dest = l.DestDocumentType, @DestId = l.DestDocumentId
    FROM core.DocumentLink AS l
    WHERE l.SourceDocumentType = @SourceDocumentType AND l.SourceDocumentId = @SourceDocumentId AND l.State IN (1, 2)
      AND (@AllLines = 1 OR EXISTS (SELECT 1 FROM @LineIds AS i WHERE i.Id = l.SourceLineId))
    ORDER BY l.Id;

    IF @Dest IS NOT NULL
    BEGIN
        DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(
            CASE WHEN @Line IS NULL THEN N'Documentul a fost deja preluat' ELSE CONCAT(N'Linia ', @Line, N' a fost deja preluată') END,
            N' în ', @Dest, N' ', @DestId, N'; se poate doar închide restul, cu motiv.'));
        THROW 50046, @Message, 1;
    END;
END;
