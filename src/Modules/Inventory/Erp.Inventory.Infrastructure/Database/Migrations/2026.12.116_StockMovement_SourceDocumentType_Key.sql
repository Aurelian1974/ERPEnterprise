-- Stocuri S2 regula 6 (precizare din Achizitii A4.3, 02.12.2026): unicitatea sursei include tipul documentului. Un modul are mai multe documente care misca stocul
-- (in Achizitii: randul de urmarire al NIR-ului si linia returului la furnizor), cu Id-uri din tabele diferite; fara tip, linia unui retur cu acelasi Id ca randul unui
-- NIR era luata drept „deja inregistrata” si primea miscarea NIR-ului.
DROP INDEX UX_StockMovement_Source ON inv.StockMovement;
CREATE UNIQUE INDEX UX_StockMovement_Source ON inv.StockMovement (SourceModule, SourceDocumentType, SourceLineId, SourceRole, ReversalKey, LotKey, SerialKey);
GO
