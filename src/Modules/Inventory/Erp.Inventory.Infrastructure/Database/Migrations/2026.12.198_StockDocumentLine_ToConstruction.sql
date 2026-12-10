-- Bonul de consum in investitia in curs (02.15 M2 3.5, pasul M2.5b; 02.05 S2 3.7): linia bonului de consum pe proiectul unei investitii active sau decontate
-- partial se marcheaza la validare (ToConstruction = 1, propunerea Mijloacelor fixe). Linia marcata se conteaza „231.INV = 3xx” (componenta CipPending, cu
-- proiectul), in locul cheltuielii, si devine sursa legaturii CIP_IN (INC-BC). Stornarea pastreaza marcajul liniei originale.
ALTER TABLE inv.StockDocumentLine ADD
    ToConstruction bit NOT NULL CONSTRAINT DF_StockDocumentLine_ToConstruction DEFAULT (0);
GO

-- Liniile de investitie ale bonurilor de consum (coada INC-BC): filtrate, putine.
CREATE INDEX IX_StockDocumentLine_ToConstruction ON inv.StockDocumentLine (DocumentId) INCLUDE (ProjectId, QtyBase, CostAmountPosted) WHERE ToConstruction = 1;
GO
