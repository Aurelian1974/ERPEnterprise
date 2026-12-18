-- 02.02 (F3 4.9; R127): cheia unica a sursei partidei cuprinde firma. Partida unui sold initial are ca sursa partenerul (comun firmelor, SP-25),
-- deci doua firme care importa acelasi partener, cu acelasi document si acelasi rol, aveau aceeasi cheie: a doua partida era sarita.
-- SQL-16c, exceptie: CompanyId e ultima coloana, ca sa ramana cautari pe index cele dupa documentul sursa fara firma (fin.usp_OpenItem_FindBySource,
-- fin.usp_OpenItem_Create, fin.usp_Compensation_Validate, fin.usp_Compensation_Reverse).
DROP INDEX UX_OpenItem_Source ON fin.OpenItem;
CREATE UNIQUE INDEX UX_OpenItem_Source
    ON fin.OpenItem (SourceDocumentType, SourceDocumentId, SourceLineKey, Role, CompanyId);
GO
