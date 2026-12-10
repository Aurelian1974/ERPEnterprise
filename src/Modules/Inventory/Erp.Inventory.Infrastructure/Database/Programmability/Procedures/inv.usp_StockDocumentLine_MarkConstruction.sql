CREATE OR ALTER PROCEDURE inv.usp_StockDocumentLine_MarkConstruction
    @CompanyId  int,
    @DocumentId int,
    @LineIds    core.BigIdList READONLY
AS
BEGIN
    -- Marcajul liniilor de investitie ale bonului de consum (02.05 S2 3.7; 02.15 M2 3.5, pasul M2.5b), la validare, in tranzactia ei: liniile date (pe proiectul
    -- unei investitii in curs, dupa propunerea Mijloacelor fixe) primesc ToConstruction = 1, celelalte 0. Doar bonul de consum in ciorna al firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM inv.StockDocument WHERE Id = @DocumentId AND CompanyId = @CompanyId AND DocumentType = 'BC' AND [Status] = 1)
        THROW 54001, N'Bonul de consum nu există în firma curentă sau nu mai este ciornă.', 1;

    UPDATE l
    SET ToConstruction = CASE WHEN EXISTS (SELECT 1 FROM @LineIds AS x WHERE x.Id = l.Id) THEN 1 ELSE 0 END
    FROM inv.StockDocumentLine AS l
    WHERE l.DocumentId = @DocumentId;
END;
