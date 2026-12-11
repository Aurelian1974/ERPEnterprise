-- Obiectele de inventar in folosinta (02.15 M6, pasul M6.1; precizarile M6 9 pentru Nucleu): tipul de articol 9 „obiect de inventar” (stoc 303 cat
-- sta in magazie, evidenta de folosinta 8039 dupa bonul de consum) si locatia de depozitare a obiectelor folosite (IsInUseStorage), unde ajung
-- obiectele restituite, fara persoana.
ALTER TABLE core.Item DROP CONSTRAINT CK_Item_Type;
ALTER TABLE core.Item ADD CONSTRAINT CK_Item_Type CHECK (ItemType BETWEEN 1 AND 9);

ALTER TABLE core.Location ADD IsInUseStorage bit NOT NULL CONSTRAINT DF_Location_IsInUseStorage DEFAULT (0);
