CREATE OR ALTER FUNCTION fin.fn_OpenItem_Parts (@CompanyId int, @OpenItemId bigint)
RETURNS TABLE
AS
RETURN
    -- Partida data si, la nota de credit pe mai multe facturi, celelalte partide ale ei (F3 4.1, R160): se blocheaza impreuna, ca din doua alocari simultane pe
    -- partile aceleiasi note a doua sa vada ca a inchis documentul (FacturaAchitata). Partidele unui document nu se schimba dupa inregistrare, deci cautarea
    -- lor nu cere blocare. Partida altei firme: niciun rand.
    -- Cifre (SP-29): fin.OpenItem.Kind 2 = nota de credit.
    SELECT o.Id
    FROM fin.OpenItem AS o
    WHERE o.Id = @OpenItemId AND o.CompanyId = @CompanyId
    UNION
    SELECT p.Id
    FROM fin.OpenItem AS n
    JOIN fin.OpenItem AS p ON p.SourceDocumentType = n.SourceDocumentType AND p.SourceDocumentId = n.SourceDocumentId AND p.Role = n.Role AND p.CompanyId = n.CompanyId
    WHERE n.Id = @OpenItemId AND n.CompanyId = @CompanyId AND n.Kind = 2 AND p.Kind = 2;
